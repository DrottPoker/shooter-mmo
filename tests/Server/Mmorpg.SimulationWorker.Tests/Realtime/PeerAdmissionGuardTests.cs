using System.Net;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Realtime;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

public sealed class PeerAdmissionGuardTests
{
    private static readonly IPAddress RemoteAddress = IPAddress.Parse("203.0.113.10");
    private static readonly IPAddress OtherRemoteAddress = IPAddress.Parse("203.0.113.20");

    private readonly SteppedTimeProvider time = new(DateTimeOffset.UnixEpoch);

    [Fact]
    public void OneRemoteAddressCannotHoldMoreThanItsPendingPeerLimit()
    {
        var guard = CreateGuard(new AdmissionConfig(256, 2, 100, 100, 1024));

        Assert.Null(guard.TryAdmit(RemoteAddress, out _));
        Connect(guard, 1, RemoteAddress);
        Assert.Null(guard.TryAdmit(RemoteAddress, out _));
        Connect(guard, 2, RemoteAddress);

        Assert.Equal(PeerRefusal.TooManyPeersOfAddress, guard.TryAdmit(RemoteAddress, out _));
        Assert.Null(guard.TryAdmit(OtherRemoteAddress, out _));

        // A peer that joins no longer counts as pending.
        guard.OnPeerAuthenticated(1);
        Assert.Null(guard.TryAdmit(RemoteAddress, out _));
    }

    [Fact]
    public void PendingRemotePeersHaveAGlobalLimit()
    {
        var guard = CreateGuard(new AdmissionConfig(1, 8, 100, 100, 1024));
        var pending = Connect(guard, 1, RemoteAddress);

        Assert.Equal(PeerRefusal.TooManyPeers, guard.TryAdmit(OtherRemoteAddress, out _));

        guard.Release(pending);
        Assert.Null(guard.TryAdmit(OtherRemoteAddress, out _));
    }

    // Forged addresses never send a join, so they cannot keep every place until the join times out.
    [Fact]
    public void AFullGuardGivesThePlaceOfTheOldestSilentPeerToANewOne()
    {
        var guard = CreateGuard(new AdmissionConfig(3, 8, 100, 100, 1024));
        Connect(guard, 1, RemoteAddress);
        guard.OnJoinStarted(1);
        var second = Connect(guard, 2, RemoteAddress);
        var third = Connect(guard, 3, RemoteAddress);
        time.Advance(PeerAdmissionGuard.SilentPeerGrace);

        Assert.Null(guard.TryAdmit(OtherRemoteAddress, out var displaced));
        Assert.Same(second, displaced);
        Connect(guard, 4, OtherRemoteAddress);
        guard.Release(second);
        Assert.Equal(3, guard.UnauthenticatedRemotePeerCount);

        Assert.Null(guard.TryAdmit(OtherRemoteAddress, out displaced));
        Assert.Same(third, displaced);
        Connect(guard, 5, OtherRemoteAddress);

        // The silent peers left are new, and the first peer sent its join.
        Assert.Equal(PeerRefusal.TooManyPeers, guard.TryAdmit(OtherRemoteAddress, out displaced));
        Assert.Null(displaced);
    }

    // Silent peers can take the last slots of a busy worker while the guard has places left.
    [Fact]
    public void AFullWorkerGivesTheSlotOfTheOldestSilentPeerToANewOne()
    {
        var guard = CreateGuard(new AdmissionConfig(256, 8, 100, 100, 1024));
        Assert.Equal(PeerRefusal.WorkerFull, guard.TryAdmit(OtherRemoteAddress, out _, isWorkerFull: true));
        Assert.Equal(PeerRefusal.WorkerFull, guard.TryAdmit(IPAddress.Loopback, out _, isWorkerFull: true));
        var silent = Connect(guard, 1, RemoteAddress);
        Assert.Equal(PeerRefusal.WorkerFull, guard.TryAdmit(OtherRemoteAddress, out _, isWorkerFull: true));

        time.Advance(PeerAdmissionGuard.SilentPeerGrace);

        Assert.Null(guard.TryAdmit(OtherRemoteAddress, out var displaced, isWorkerFull: true));
        Assert.Same(silent, displaced);
    }

    // LiteNetLib can use the id of a lost peer again before its disconnect event is handled. What is
    // still to come from the lost peer does not touch the place of the new one.
    [Fact]
    public void ALatePeerWithTheSameIdLeavesThePlaceOfTheNewOneAlone()
    {
        var guard = CreateGuard(new AdmissionConfig(2, 8, 100, 100, 1024));
        var lost = Connect(guard, 1, RemoteAddress);
        var next = guard.OnPeerAccepted(1, OtherRemoteAddress)!;
        guard.OnJoinStarted(1);
        guard.Release(lost);
        guard.Release(lost);
        guard.OnPeerConnected(next);

        Assert.Equal(1, guard.UnauthenticatedRemotePeerCount);
        time.Advance(PeerAdmissionGuard.SilentPeerGrace);
        Assert.Null(guard.TryAdmit(RemoteAddress, out var displaced, isWorkerFull: true));
        Assert.Same(next, displaced);
        Assert.Equal(0, guard.UnauthenticatedRemotePeerCount);
    }

    [Fact]
    public void ReconnectingQuicklyIsRateLimitedPerAddress()
    {
        var guard = CreateGuard(new AdmissionConfig(256, 8, 1, 2, 1024));

        Assert.Null(guard.TryAdmit(RemoteAddress, out _));
        Assert.Null(guard.TryAdmit(RemoteAddress, out _));
        Assert.Equal(PeerRefusal.ConnectionRateLimited, guard.TryAdmit(RemoteAddress, out _));
    }

    [Fact]
    public void OneIPv6NetworkCountsAsOneAddress()
    {
        var guard = CreateGuard(new AdmissionConfig(256, 8, 1, 2, 1024));

        Assert.Null(guard.TryAdmit(IPAddress.Parse("2001:db8:1:2::1"), out _));
        Assert.Null(guard.TryAdmit(IPAddress.Parse("2001:db8:1:2:ffff::2"), out _));
        Assert.Equal(PeerRefusal.ConnectionRateLimited, guard.TryAdmit(IPAddress.Parse("2001:db8:1:2::3"), out _));
        Assert.Null(guard.TryAdmit(IPAddress.Parse("2001:db8:1:3::1"), out _));

        // An IPv4 address is the same address in either form, and never a whole network.
        Assert.Null(guard.TryAdmit(RemoteAddress, out _));
        Assert.Null(guard.TryAdmit(RemoteAddress.MapToIPv6(), out _));
        Assert.Equal(PeerRefusal.ConnectionRateLimited, guard.TryAdmit(RemoteAddress, out _));
        Assert.Null(guard.TryAdmit(OtherRemoteAddress.MapToIPv6(), out _));
    }

    [Fact]
    public void AnAddressIsForgottenOnceItsAttemptsRefilledAndItHoldsNoPeer()
    {
        var guard = CreateGuard(new AdmissionConfig(256, 8, 5, 20, 1024));
        Assert.Null(guard.TryAdmit(RemoteAddress, out _));
        Connect(guard, 1, RemoteAddress);
        for (var index = 0; index < 100; index++)
        {
            Assert.Null(guard.TryAdmit(new IPAddress([198, 51, 100, (byte)index]), out _));
        }

        Assert.Equal(101, guard.TrackedAddressCount);
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Null(guard.TryAdmit(OtherRemoteAddress, out _));

        Assert.Equal(2, guard.TrackedAddressCount);
    }

    [Fact]
    public void AFloodOfAddressesCannotGrowTheTableWithoutBound()
    {
        var guard = CreateGuard(new AdmissionConfig(256, 8, 5, 20, 1024));
        for (var index = 0; index < PeerAdmissionGuard.MaximumTrackedAddresses; index++)
        {
            Assert.Null(guard.TryAdmit(new IPAddress([10, (byte)(index >> 16), (byte)(index >> 8), (byte)index]), out _));
        }

        Assert.Equal(PeerRefusal.TooManyAddresses, guard.TryAdmit(RemoteAddress, out _));
        Assert.Equal(PeerAdmissionGuard.MaximumTrackedAddresses, guard.TrackedAddressCount);

        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Null(guard.TryAdmit(RemoteAddress, out _));
    }

    [Fact]
    public void LoopbackDevelopmentClientsAreExempt()
    {
        var guard = CreateGuard(new AdmissionConfig(1, 1, 1, 1, 1024));
        for (var peerId = 0; peerId < 10; peerId++)
        {
            Assert.Null(guard.TryAdmit(IPAddress.Loopback, out _));
            Assert.Null(guard.OnPeerAccepted(peerId, IPAddress.Loopback));
        }

        Assert.Equal(0, guard.UnauthenticatedRemotePeerCount);
    }

    private static PeerReservation Connect(PeerAdmissionGuard guard, int peerId, IPAddress address)
    {
        var reservation = guard.OnPeerAccepted(peerId, address);
        Assert.NotNull(reservation);
        guard.OnPeerConnected(reservation);
        return reservation;
    }

    private PeerAdmissionGuard CreateGuard(AdmissionConfig config)
    {
        return new PeerAdmissionGuard(config, time);
    }
}
