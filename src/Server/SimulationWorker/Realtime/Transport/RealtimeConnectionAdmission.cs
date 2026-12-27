using System.Net;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Registry;

namespace Mmorpg.SimulationWorker.Realtime;

// Decides whether a UDP connection request may complete. Without a valid registration
// lease it is refused, and with every slot taken it needs the place of a silent peer. An
// admission guard refusal, and a silent peer that loses its place, are counted as a rejected
// connection. Loop-confined, like the guard.
internal sealed class RealtimeConnectionAdmission(
    SimulationWorkerConfig config,
    SimulationWorkerRegistrationLease? registrationLease,
    PeerAdmissionGuard admissionGuard,
    RealtimeNetworkMetrics networkMetrics)
{
    public bool TryAdmit(IPAddress address, int connectedPeersCount, out int? displacedPeerId)
    {
        displacedPeerId = null;
        if (registrationLease is not null && !registrationLease.IsValid)
        {
            return false;
        }

        var admissionRejection = admissionGuard.TryAdmit(
            address,
            out displacedPeerId,
            isWorkerFull: connectedPeersCount >= config.MaxConnections);
        if (admissionRejection is not null || displacedPeerId is not null)
        {
            networkMetrics.RecordConnectionRejected();
        }

        return admissionRejection is null;
    }

    // Counts the accepted peer at once, so requests of one poll cannot pass the limits together.
    public void Accepted(int peerId, IPAddress address)
    {
        admissionGuard.OnPeerAccepted(peerId, address);
    }
}
