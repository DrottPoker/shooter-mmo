using System.Text.Json;
using Dapper;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.WorldData.Content;

namespace Mmorpg.GameService.Characters.Persistence;

// How a bar of slots is stored: the ability bar and the action bar each keep their own table and
// contract, and both store their slots in order as a JSON array of definition ids and nulls. Each
// bar passes its own SQL, so every statement names its table.
internal static class CharacterSlotBarStorage
{
    // The stored slots of an active character's bar, or null when it has no row or the character
    // does not exist or is deleted. readSql selects the slots as text for @CharacterId.
    public static async Task<string?[]?> ReadAsync(
        PostgresTransactionScope scope,
        string readSql,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var slots = await scope.Connection.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            readSql,
            new { CharacterId = characterId },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return slots is null ? null : JsonSerializer.Deserialize<string?[]>(slots) ?? [];
    }

    // Locks the active character FOR NO KEY UPDATE and stores the whole bar with upsertSql, which
    // takes @CharacterId and @Slots as JSON. The stored slots, or null when the character does not
    // exist or is deleted. The caller checked the shape first.
    public static async Task<string?[]?> SaveAsync(
        PostgresTransactionScope scope,
        string upsertSql,
        Guid characterId,
        IReadOnlyList<string?> slots,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(slots);
        if (!await LockActiveCharacterAsync(scope, characterId, cancellationToken))
        {
            return null;
        }

        var stored = slots.ToArray();
        await scope.Connection.ExecuteAsync(new CommandDefinition(
            upsertSql,
            new { CharacterId = characterId, Slots = JsonSerializer.Serialize(stored) },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return stored;
    }

    // Why a bar does not have the stored shape, or null when it does: exactly slotCount slots,
    // each null or a definition id. barName and slotContent name the bar and what a slot holds in
    // the message, such as "An ability bar" and "ability".
    public static string? ShapeError(
        IReadOnlyList<string?>? slots,
        int slotCount,
        string barName,
        string slotContent)
    {
        if (slots is null || slots.Count != slotCount)
        {
            return $"{barName} has exactly {slotCount} slots.";
        }

        for (var index = 0; index < slots.Count; index++)
        {
            var slot = slots[index];
            if (slot is not null && !ContentLayout.IsValidDefinitionId(slot))
            {
                return $"Slot {index + 1} holds no valid {slotContent} id.";
            }
        }

        return null;
    }

    private static async Task<bool> LockActiveCharacterAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var locked = await scope.Connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            $"""
            select id
            from characters
            where id = @CharacterId
              and {CharactersSql.Active}
            for no key update;
            """,
            new { CharacterId = characterId },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return locked is not null;
    }
}
