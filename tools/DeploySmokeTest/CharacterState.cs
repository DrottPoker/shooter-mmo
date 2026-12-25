using System.Globalization;
using System.Text.Json;
using Mmorpg.Tools.SimulationBotClient;

namespace Mmorpg.Tools.DeploySmokeTest;

// Everything that a move between two Shard Groups must bring along, as the player sees it: the items
// with their places and the gold, the level and experience, both bars, and where the character stands.
public sealed record CharacterState(
    IReadOnlyDictionary<string, string> Items,
    int Level,
    long Experience,
    IReadOnlyList<string> AbilityBar,
    IReadOnlyList<string> ActionBar,
    SimulationBotPosition Place)
{
    // The worker sends a position in steps, and the group stores it in its own.
    private const double PlaceTolerance = 0.1d;

    private const string CurrencyName = "currency";

    // The numbers of the bookkeeping. They rise when a character moves, and no player sees them.
    private static readonly string[] Bookkeeping = ["revision", "itemStateRevision"];

    public string Gold => Items.GetValueOrDefault(CurrencyName) ?? "unknown";

    // Every value of an item state by its path, so a comparison leaves nothing out.
    public static IReadOnlyDictionary<string, string> ReadItems(string itemState)
    {
        using var document = JsonDocument.Parse(itemState);
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Flatten(document.RootElement, string.Empty, values);
        return values;
    }

    // What is not the same here and there, or nothing.
    public IReadOnlyList<string> DifferencesTo(CharacterState other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var differences = ItemDifferences(Items, other.Items).ToList();
        AddWhenDifferent("level", Level, other.Level);
        AddWhenDifferent("experience", Experience, other.Experience);
        AddWhenDifferent("ability bar", string.Join(",", AbilityBar), string.Join(",", other.AbilityBar));
        AddWhenDifferent("action bar", string.Join(",", ActionBar), string.Join(",", other.ActionBar));
        var distance = Math.Sqrt(
            Math.Pow(Place.X - other.Place.X, 2) + Math.Pow(Place.Y - other.Place.Y, 2) + Math.Pow(Place.Z - other.Place.Z, 2));
        if (distance > PlaceTolerance)
        {
            differences.Add($"place {Text(Place)} is {Text(other.Place)}");
        }

        return differences;

        void AddWhenDifferent<T>(string name, T here, T there)
        {
            if (!EqualityComparer<T>.Default.Equals(here, there))
            {
                differences.Add($"{name} {here} is {there}");
            }
        }
    }

    public static IEnumerable<string> ItemDifferences(
        IReadOnlyDictionary<string, string> here,
        IReadOnlyDictionary<string, string> there)
    {
        ArgumentNullException.ThrowIfNull(here);
        ArgumentNullException.ThrowIfNull(there);
        return here.Keys.Union(there.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Where(path => here.GetValueOrDefault(path) != there.GetValueOrDefault(path))
            .Select(path => $"{path} {here.GetValueOrDefault(path) ?? "missing"} is {there.GetValueOrDefault(path) ?? "missing"}");
    }

    public static string Text(SimulationBotPosition place)
    {
        return string.Create(CultureInfo.InvariantCulture, $"({place.X:0.00}, {place.Y:0.00}, {place.Z:0.00})");
    }

    private static void Flatten(JsonElement element, string path, SortedDictionary<string, string> values)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject().Where(property => !Bookkeeping.Contains(property.Name)))
                {
                    Flatten(property.Value, path.Length == 0 ? property.Name : $"{path}.{property.Name}", values);
                }

                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Flatten(item, $"{path}[{index++}]", values);
                }

                break;
            default:
                values[path] = element.ToString();
                break;
        }
    }
}
