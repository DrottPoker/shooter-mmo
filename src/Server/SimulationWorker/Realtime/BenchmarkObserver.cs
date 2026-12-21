using System.Threading.Channels;
using Mmorpg.GameProtocol;

namespace Mmorpg.SimulationWorker.Realtime;

// Only the isolated load runner sets the output file. All peer state belongs to the simulation loop.
internal sealed class BenchmarkObserver
{
    public static readonly BenchmarkObserver? Current =
        Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") == "Development" &&
        Environment.GetEnvironmentVariable("MMORPG_BENCHMARK_TRACE") is { Length: > 0 } path
            ? new BenchmarkObserver(path) : null;

    private readonly Dictionary<int, long> joins = [];
    private readonly Dictionary<int, BenchmarkPacketTrace> players = [];
    private readonly Channel<string> output = Channel.CreateBounded<string>(4096);
    private ulong fighter;
    private string stage = "";

    internal BenchmarkObserver(string path)
    {
        _ = Task.Run(async () =>
        {
            await using var file = new StreamWriter(path, append: false) { AutoFlush = true };
            await foreach (var line in output.Reader.ReadAllAsync())
            {
                await file.WriteLineAsync(line);
            }
        });
    }

    public void Receive(int peer, RealtimeMessageType type, byte[] packet)
    {
        if (type == RealtimeMessageType.JoinRequest)
        {
            players.Remove(peer);
            joins[peer] = DateTime.UtcNow.Ticks;
        }
        else if (players.TryGetValue(peer, out var trace))
        {
            stage = "received";
            trace.Request(packet);
        }
    }

    public void Send(int peer, ReadOnlySpan<byte> packet)
    {
        stage = "result";
        if (joins.ContainsKey(peer) && RealtimeProtocol.TryReadMessageType(packet, out var type)
            && type == RealtimeMessageType.JoinAccepted && joins.Remove(peer, out var received)
            && RealtimeProtocol.TryDecodeJoinAccepted(packet.ToArray(), out var join, out _))
        {
            var name = join.CharacterName.Split(' ')[0];
            if (name is not ("BenchA" or "BenchB"))
            {
                return;
            }

            var actor = join.ControlledEntityId;
            if (name == "BenchA")
            {
                fighter = actor;
            }
            output.Writer.TryWrite($"{received} {name} received login {actor}");
            output.Writer.TryWrite($"{DateTime.UtcNow.Ticks} {name} result login {actor}");
            players[peer] = new BenchmarkPacketTrace((action, key) =>
                output.Writer.TryWrite($"{DateTime.UtcNow.Ticks} {name} {stage} {action} {key}"));
        }
        else if (players.TryGetValue(peer, out var trace))
        {
            trace.Response(packet, fighter);
        }
    }
}
