using System.Text.Json;
using System.Text.Json.Serialization;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.Server.Common.Abilities;

// Loads the compiled ability catalog strictly and checks every rule of the ability compiler and
// the revision against its own content, so a service trusts them instead of the file.
// SimulationWorker loads it at startup for the ability system.
public static class AbilityCatalogFileLoader
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        AllowTrailingCommas = false,
        IncludeFields = true,
        PropertyNameCaseInsensitive = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static AbilityCatalogRuntimeDocument Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The compiled ability catalog does not exist.", path);
        }

        return Parse(File.ReadAllText(path));
    }

    public static AbilityCatalogRuntimeDocument Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("The compiled ability catalog is empty.");
        }

        AbilityCatalogRuntimeDocument runtime;
        try
        {
            using var document = JsonDocument.Parse(
                json,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow
                });
            RejectDuplicateProperties(document.RootElement, "$");
            runtime = JsonSerializer.Deserialize<AbilityCatalogRuntimeDocument>(json, SerializerOptions)
                ?? throw new InvalidDataException("The compiled ability catalog has no root object.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"The compiled ability catalog is malformed: {exception.Message}",
                exception);
        }

        try
        {
            AbilityCatalogCompiler.ValidateRuntime(runtime);
        }
        catch (AbilityValidationException exception)
        {
            throw new InvalidDataException(
                "The compiled ability catalog is invalid: " + string.Join(" ", exception.Errors),
                exception);
        }

        return runtime;
    }

    private static void RejectDuplicateProperties(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new InvalidDataException(
                        $"The compiled ability catalog contains duplicate property "
                        + $"'{property.Name}' at {path}.");
                }

                RejectDuplicateProperties(property.Value, $"{path}.{property.Name}");
            }

            return;
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            RejectDuplicateProperties(item, $"{path}[{index}]");
            index++;
        }
    }
}
