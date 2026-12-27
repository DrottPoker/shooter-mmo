using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Mmorpg.SimulationWorker.Config;

namespace Mmorpg.SimulationWorker.Realtime;

// Why a connection was refused. The peer is not told, so these are no codes with a text.
public enum PeerRefusal
{
    WorkerFull,
    TooManyAddresses,
    ConnectionRateLimited,
    TooManyPeersOfAddress,
    TooManyPeers
}

// Limits remote peers that have not joined yet, so one host cannot fill every slot or
// reset its per-peer quotas by reconnecting. The source address of a connection request
// proves nothing, so a full guard or worker gives the place of its oldest silent peer to a new
// one: a real client sends its join within a round trip. Whoever forges a join as well keeps the
// place until GameService refused the ticket; only a change of the protocol could prove an address
// before that. Loopback peers are local development bots and stress tools and are exempt. Used
// only from the simulation loop thread.
public sealed class PeerAdmissionGuard
{
    // More addresses than a real rush brings within the time that one is remembered.
    internal const int MaximumTrackedAddresses = 65_536;

    // How long a silent peer keeps its place at least, which is longer than a round trip.
    internal static readonly TimeSpan SilentPeerGrace = TimeSpan.FromSeconds(1);

    private const int IPv6NetworkBytes = 8;
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromSeconds(1);

    private readonly AdmissionConfig config;
    private readonly TimeProvider timeProvider;

    // An address whose attempts have refilled is the same as one that was never seen.
    private readonly TimeSpan addressRetention;

    private readonly Dictionary<int, IPAddress> unauthenticatedPeers = [];
    private readonly LinkedList<SilentPeer> silentPeers = [];
    private readonly Dictionary<int, LinkedListNode<SilentPeer>> silentPeerNodes = [];
    private readonly Dictionary<IPAddress, AddressState> addresses = [];
    private long? lastCleanupTimestamp;

    public PeerAdmissionGuard(AdmissionConfig config, TimeProvider? timeProvider = null)
    {
        this.config = config;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        addressRetention = TimeSpan.FromSeconds(
            config.ConnectionAttemptBurstPerAddress / (double)config.ConnectionAttemptsPerAddressPerSecond);
    }

    public int UnauthenticatedRemotePeerCount => unauthenticatedPeers.Count;

    internal int TrackedAddressCount => addresses.Count;

    // A test counts the peers of its own computer.
    internal bool ExemptsLoopback { get; init; } = true;

    // The reason of a refusal, or null. An admission may take the place of a silent peer, which
    // the caller then disconnects. When the worker has no free connection slot it always does.
    public PeerRefusal? TryAdmit(IPAddress address, out int? displacedPeerId, bool isWorkerFull = false)
    {
        displacedPeerId = null;
        if (IsExempt(address))
        {
            return isWorkerFull ? PeerRefusal.WorkerFull : null;
        }

        RemoveIdleAddresses();
        if (GetState(NetworkOf(address)) is not { } state)
        {
            return PeerRefusal.TooManyAddresses;
        }

        state.LastSeenTimestamp = timeProvider.GetTimestamp();
        if (!state.ConnectionAttempts.TryConsume(1d))
        {
            return PeerRefusal.ConnectionRateLimited;
        }

        if (state.UnauthenticatedPeers >= config.MaxUnauthenticatedPeersPerAddress)
        {
            return PeerRefusal.TooManyPeersOfAddress;
        }

        if (!isWorkerFull && unauthenticatedPeers.Count < config.MaxUnauthenticatedPeers)
        {
            return null;
        }

        if (silentPeers.First is not { } oldest
            || timeProvider.GetElapsedTime(oldest.Value.AcceptedTimestamp) < SilentPeerGrace)
        {
            return isWorkerFull ? PeerRefusal.WorkerFull : PeerRefusal.TooManyPeers;
        }

        displacedPeerId = oldest.Value.PeerId;
        Release(oldest.Value.PeerId);
        return null;
    }

    // Counts the peer from the moment its request was accepted, not from its connect event, so
    // requests that arrive together cannot pass the limits together.
    public void OnPeerAccepted(int peerId, IPAddress address)
    {
        if (IsExempt(address))
        {
            return;
        }

        // LiteNetLib can use the id of a lost peer again before its disconnect event is handled.
        Release(peerId);
        var network = NetworkOf(address);
        unauthenticatedPeers.Add(peerId, network);
        silentPeerNodes.Add(peerId, silentPeers.AddLast(new SilentPeer(peerId, timeProvider.GetTimestamp())));
        if (GetState(network) is { } state)
        {
            state.UnauthenticatedPeers++;
        }
    }

    // The peer sent its join request, so it is not silent and keeps its place until the answer.
    public void OnJoinStarted(int peerId)
    {
        if (silentPeerNodes.Remove(peerId, out var node))
        {
            silentPeers.Remove(node);
        }
    }

    public void OnPeerAuthenticated(int peerId)
    {
        Release(peerId);
    }

    public void OnPeerDisconnected(int peerId)
    {
        Release(peerId);
    }

    private void Release(int peerId)
    {
        OnJoinStarted(peerId);
        if (unauthenticatedPeers.Remove(peerId, out var network)
            && addresses.TryGetValue(network, out var state))
        {
            state.UnauthenticatedPeers = Math.Max(0, state.UnauthenticatedPeers - 1);
            state.LastSeenTimestamp = timeProvider.GetTimestamp();
        }
    }

    private bool IsExempt(IPAddress address) => ExemptsLoopback && IPAddress.IsLoopback(address);

    // One IPv6 host commonly owns a whole /64 network, so that counts as one address.
    private static IPAddress NetworkOf(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address;
        }

        var bytes = address.GetAddressBytes();
        bytes.AsSpan(IPv6NetworkBytes).Clear();
        return new IPAddress(bytes);
    }

    private AddressState? GetState(IPAddress network)
    {
        if (addresses.TryGetValue(network, out var state))
        {
            return state;
        }

        if (addresses.Count >= MaximumTrackedAddresses)
        {
            return null;
        }

        state = new AddressState(
            new TokenBucket(
                config.ConnectionAttemptsPerAddressPerSecond,
                config.ConnectionAttemptBurstPerAddress,
                timeProvider),
            timeProvider.GetTimestamp());
        addresses.Add(network, state);
        return state;
    }

    private void RemoveIdleAddresses()
    {
        var now = timeProvider.GetTimestamp();
        if (lastCleanupTimestamp is { } last && timeProvider.GetElapsedTime(last, now) < CleanupInterval)
        {
            return;
        }

        lastCleanupTimestamp = now;
        foreach (var (network, state) in addresses)
        {
            if (state.UnauthenticatedPeers == 0
                && timeProvider.GetElapsedTime(state.LastSeenTimestamp, now) >= addressRetention)
            {
                addresses.Remove(network);
            }
        }
    }

    private readonly record struct SilentPeer(int PeerId, long AcceptedTimestamp);

    private sealed class AddressState(TokenBucket connectionAttempts, long seenTimestamp)
    {
        public TokenBucket ConnectionAttempts { get; } = connectionAttempts;

        public int UnauthenticatedPeers { get; set; }

        public long LastSeenTimestamp { get; set; } = seenTimestamp;
    }
}
