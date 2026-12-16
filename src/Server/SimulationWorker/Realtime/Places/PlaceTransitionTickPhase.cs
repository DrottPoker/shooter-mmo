using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.SimulationWorker.Realtime;

// Moves every living player that stands in the volume of a transition end to the arrival of the
// other end, facing the arrival's yaw, in the tick it stepped in. The move goes through the
// player relocation and always leaves the place: the player leaves the fights of its old place,
// every viewer but the owner loses it with one despawn, the viewers at the arrival get it through
// the next interest refresh, and the owner gets an OwnerPlaceTransition in the same tick. The
// worker checks the ground of every arrival before it starts; should an arrival still have none,
// the phase moves nobody to it, counts each try, and logs once per transition end. A lingering
// body and a dead player stay. The arrivals are copied into an array once, so a tick without a
// move allocates nothing. Loop-confined.
internal sealed class PlaceTransitionTickPhase
{
    public const string Name = "place transitions";

    // The reason of the despawn that the viewers of a player get when it goes through a transition.
    public const string DespawnReason = "transition";

    private readonly SimulationWorkerConfig config;
    private readonly ICollisionWorld collisionWorld;
    private readonly CollisionChunkGate collisionChunks;
    private readonly LingeringBodies bodies;
    private readonly CombatSystem combat;
    private readonly PlayerRelocation relocation;
    private readonly ConnectionEntityBindingRegistry connectionBindings;
    private readonly RealtimePeerRegistry peers;
    private readonly RealtimePeerSender sender;
    private readonly RealtimePerformanceMetrics performanceMetrics;
    private readonly RealtimeFailureIsolation isolation;
    private readonly ILogger logger;
    private readonly string[] transitionIds;

    // Per transition end, at index transition * 2 + end: where its arrival is, and whether a
    // failed move to it was logged.
    private readonly WorldPlaceArrival[] arrivals;
    private readonly bool[] arrivalFailureLogged;

    public PlaceTransitionTickPhase(
        SimulationWorkerConfig config,
        ICollisionWorld collisionWorld,
        CollisionChunkGate collisionChunks,
        LingeringBodies bodies,
        CombatSystem combat,
        PlayerRelocation relocation,
        ConnectionEntityBindingRegistry connectionBindings,
        RealtimePeerRegistry peers,
        RealtimePeerSender sender,
        RealtimePerformanceMetrics performanceMetrics,
        RealtimeFailureIsolation isolation,
        ILogger logger)
    {
        this.config = config;
        this.collisionWorld = collisionWorld;
        this.collisionChunks = collisionChunks;
        this.bodies = bodies;
        this.combat = combat;
        this.relocation = relocation;
        this.connectionBindings = connectionBindings;
        this.peers = peers;
        this.sender = sender;
        this.performanceMetrics = performanceMetrics;
        this.isolation = isolation;
        this.logger = logger;
        var places = config.Places;
        transitionIds = new string[places.TransitionCount];
        arrivals = new WorldPlaceArrival[places.TransitionCount * 2];
        arrivalFailureLogged = new bool[arrivals.Length];
        for (var transition = 0; transition < transitionIds.Length; transition++)
        {
            transitionIds[transition] = places.TransitionId(transition);
            arrivals[transition * 2] = places.Arrival(transition, 0);
            arrivals[(transition * 2) + 1] = places.Arrival(transition, 1);
        }
    }

    public void AddTickPhase(SimulationTickPhases phases)
    {
        phases.Add(SimulationTickOrder.PlaceTransitions, Name, Run);
    }

    private void Run(in SimulationTick tick)
    {
        foreach (var entity in tick.Players)
        {
            entity.WaitingForTransitionGround = false;
            var position = entity.Movement.State.Position;
            if (!config.Places.TryFindTransitionEnd(position.X, position.Y, position.Z, out var transition, out var end)
                || bodies.IsBody(entity.NetworkEntityId)
                || combat.IsMovementBlocked(entity))
            {
                continue;
            }

            try
            {
                Move(entity, transition, WorldPlaces.OtherEnd(end), tick.ServerTick);
            }
            catch (Exception exception)
            {
                isolation.RemovePlayer(Name, entity, exception);
            }
        }
    }

    private void Move(PlayerSimulationEntity entity, int transition, int arrivalEnd, uint serverTick)
    {
        var arrivalIndex = (transition * 2) + arrivalEnd;
        var arrival = arrivals[arrivalIndex];
        // A late load must not let a queued path walk through the volume before the move.
        if (!collisionChunks.IsLoadedAround(new SimulationVector3(arrival.X, arrival.Y, arrival.Z)))
        {
            entity.WaitingForTransitionGround = true;
            return;
        }

        var state = PlayerMovementSimulation.CreateInitialState(
            config.MovementSimulation,
            collisionWorld,
            arrival.X,
            arrival.Y,
            arrival.Z,
            arrival.YawDegrees);
        if (!state.IsGrounded)
        {
            performanceMetrics.RecordPlaceTransitionFailed();
            if (!arrivalFailureLogged[arrivalIndex])
            {
                arrivalFailureLogged[arrivalIndex] = true;
                logger.LogWarning(
                    "[SIMULATION] Transition {TransitionId} has no walkable ground at the arrival of end {ArrivalEnd}, so no player goes through it to that end.",
                    transitionIds[transition],
                    arrivalEnd);
            }

            return;
        }

        relocation.Move(entity, state, DespawnReason, throughTransition: true);
        if (connectionBindings.TryGetConnectionId(entity.NetworkEntityId, out var connectionId)
            && peers.TryGetAuthenticatedPeer(connectionId, out _, out var peer))
        {
            sender.SendControl(peer, RealtimeProtocol.EncodeOwnerPlaceTransition(new RealtimeOwnerPlaceTransition(
                transitionIds[transition],
                (byte)arrivalEnd,
                serverTick)));
        }

        performanceMetrics.RecordPlaceTransitionMoved();
    }
}
