using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Realtime;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

public sealed class BenchmarkObserverTests
{
    [Fact]
    public async Task OnlyTheBenchmarkPlayersAreTracedFromTheirOwnJoin()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "worker.trace");
            var observer = new BenchmarkObserver(path);
            var ability = Guid.NewGuid();
            byte[] intent = RealtimeProtocol.EncodeAbilityIntent(new RealtimeAbilityIntent(ability, "ability.heavy_strike", 9));
            void Join(int peer, string name, ulong actor)
            {
                observer.Receive(peer, RealtimeMessageType.JoinRequest, []);
                observer.Send(peer, RealtimeProtocol.EncodeJoinAccepted(BenchmarkJoin(name, actor)));
            }

            // A packet before the join, and a bot's packets, leave no line.
            observer.Receive(1, RealtimeMessageType.AbilityIntent, intent);
            Join(1, "BenchA Fighter", 11);
            Join(2, "Bot 0001", 12);
            observer.Receive(1, RealtimeMessageType.AbilityIntent, intent);
            observer.Receive(2, RealtimeMessageType.AbilityIntent, intent);

            string[] lines = [];
            for (int wait = 0; wait < 200 && lines.Length < 3; wait++)
            {
                await Task.Delay(25, TestContext.Current.CancellationToken);
                using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                lines = (await reader.ReadToEndAsync(TestContext.Current.CancellationToken))
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
            Assert.Equal(["BenchA received login 11", "BenchA result login 11", $"BenchA received ability {ability:N}"],
                lines.Select(line => line[(line.IndexOf(' ') + 1)..]));
        }
        finally
        {
            try
            {
                folder.Delete(true);
            }
            catch (IOException)
            {
                // The observer keeps its file open until the process ends.
            }
        }
    }

    private static RealtimeJoinAccepted BenchmarkJoin(string name, ulong actor) => new(
        Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"), name,
        "local-shard-2", "development-world-2", actor, "simulation", "collision",
        "2026-11-13T10:00:00.0000000Z", "2026-11-13T22:00:00.0000000Z", false, new RealtimeCarryState(0, 40, 200),
        new RealtimeMovementSettings(30, 15, 5f, 720f, -24f, 55f, -2f, 0f, -14f, 14f, -14f, 14f, 0.35f, 2f, 0.35f, 45f, 0.4f, 0.1f, 6),
        new RealtimePlayerState(0f, 0f, 0f, 0f, 0f, 0f, 0f, true), new RealtimeShardRules(false));
}
