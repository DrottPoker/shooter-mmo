using Mmorpg.Tools.DeploySmokeTest;
using Mmorpg.Tools.SimulationBotClient;

namespace Mmorpg.Tools.Tests;

// The parts of the test with two Shard Groups that need no stack: what counts as the same character,
// how it walks, and how it waits for the steps of its caller.
public sealed class DeploySmokeTestGroupsTests
{
    private const string ItemState = """
        {
          "characterId": "0a", "itemStateRevision": 7, "currency": 34,
          "permanentInventory": {
            "containerId": "c1", "revision": 3,
            "slots": [
              { "slotIndex": 0, "item": { "itemInstanceId": "i1", "definitionId": "food.cooked_trout", "quantity": 3, "revision": 2 } },
              { "slotIndex": 1, "item": null }
            ]
          }
        }
        """;

    [Fact]
    public void AMoveMayOnlyChangeTheRevisionsOfAnItemState()
    {
        var here = CharacterState.ReadItems(ItemState);
        var there = CharacterState.ReadItems(ItemState
            .Replace("\"itemStateRevision\": 7", "\"itemStateRevision\": 9", StringComparison.Ordinal)
            .Replace("\"revision\": 2", "\"revision\": 5", StringComparison.Ordinal));

        Assert.Empty(CharacterState.ItemDifferences(here, there));
        Assert.Equal("3", here["permanentInventory.slots[0].item.quantity"]);
    }

    [Theory]
    [InlineData("\"quantity\": 3", "\"quantity\": 4", "quantity 3 is 4")]
    [InlineData("\"itemInstanceId\": \"i1\"", "\"itemInstanceId\": \"i2\"", "itemInstanceId i1 is i2")]
    [InlineData("\"slotIndex\": 0", "\"slotIndex\": 2", "slotIndex 0 is 2")]
    [InlineData("\"currency\": 34", "\"currency\": 35", "currency 34 is 35")]
    [InlineData("\"currency\": 34,", "", "currency 34 is missing")]
    public void EveryOtherValueOfAnItemStateCounts(string text, string changed, string difference)
    {
        var differences = CharacterState.ItemDifferences(
            CharacterState.ReadItems(ItemState),
            CharacterState.ReadItems(ItemState.Replace(text, changed, StringComparison.Ordinal)));

        Assert.EndsWith(difference, Assert.Single(differences), StringComparison.Ordinal);
    }

    [Fact]
    public void LevelExperienceBarsAndPlaceCountToo()
    {
        var state = new CharacterState(
            CharacterState.ReadItems(ItemState), 2, 40, ["a", "b"], ["", "food"], new SimulationBotPosition(1f, 0f, 2f));

        Assert.Equal("34", state.Gold);
        Assert.Empty(state.DifferencesTo(state with { Place = new SimulationBotPosition(1.05f, 0f, 2f) }));
        Assert.Equal(
            ["level 2 is 3", "experience 40 is 41", "ability bar a,b is b,a", "action bar ,food is ,", "place (1.00, 0.00, 2.00) is (0.00, 0.00, -12.00)"],
            state.DifferencesTo(state with
            {
                Level = 3,
                Experience = 41,
                AbilityBar = ["b", "a"],
                ActionBar = ["", ""],
                Place = new SimulationBotPosition(0f, 0f, -12f)
            }));
    }

    [Fact]
    public void ADirectedPlayerKeepsItsPathUntilItIsSentElsewhere()
    {
        var steering = new DirectedInputSource();
        var joined = PlayingTestWorld.Join();
        var position = new SimulationBotPosition(0f, 0.5f, 0f);

        Assert.Null(steering.SelectPath(1, joined, position));
        steering.WalkTo(3f, 4f);
        var first = steering.SelectPath(2, joined, position);
        Assert.Same(first, steering.SelectPath(3, joined, position));
        Assert.Equal((3f, 0.5f, 4f), (first!.Waypoints[0].X, first.Waypoints[0].Y, first.Waypoints[0].Z));
        steering.WalkTo(0f, 0f);
        Assert.NotEqual(first.PathId, steering.SelectPath(4, joined, position)!.PathId);
        steering.Stand();
        Assert.Null(steering.SelectPath(5, joined, position));
    }

    [Fact]
    public async Task AStepIsTakenWhenTheCallerSaysSoAndMissedWhenItDoesNot()
    {
        var directory = Directory.CreateTempSubdirectory("group-steps-");
        try
        {
            using var output = new StringWriter();
            var steps = new GroupSteps(directory.FullName, output, TimeSpan.FromMilliseconds(300));
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "stop.done"), string.Empty, TestContext.Current.CancellationToken);

            await steps.TakenAsync("stop", TestContext.Current.CancellationToken);
            var missed = await Assert.ThrowsAsync<SmokeException>(() => steps.TakenAsync("start", TestContext.Current.CancellationToken));

            Assert.Contains("start", missed.Message, StringComparison.Ordinal);
            Assert.Equal(["WAITING stop", "WAITING start"], output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
