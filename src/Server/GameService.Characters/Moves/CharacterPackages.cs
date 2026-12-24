using System.Text.Json;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Characters.Moves;

// Packs a character out of its tables and into those of another group, in the caller's transaction
// and with the character's row locked. The parts of the modules say what belongs to it.
internal sealed class CharacterPackages(
    IEnumerable<ICharacterPackagePart> parts,
    CharacterAppearances appearances)
{
    // Its text says that the Shard is being updated.
    public const string NotUpdatedCode = "shard_not_updated";

    private readonly ICharacterPackagePart[] parts = parts.ToArray();

    // Parents before children.
    public IEnumerable<PackedTable> Tables => parts.SelectMany(part => part.Tables);

    public async Task<PackageNeeds> ReadNeedsAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var batch = new PostgresBatch(scope);
        var needs = AddReadNeeds(batch, characterId);
        await batch.ExecuteAsync(cancellationToken);
        return needs();
    }

    // Why a character with these needs cannot live here, or null when it can.
    public async Task<ErrorResponse?> CheckAsync(
        PostgresTransactionScope scope,
        PackageNeeds needs,
        CancellationToken cancellationToken)
    {
        if (needs.Format != PackedCharacter.Format)
        {
            return NotUpdated($"The Shard cannot read a package of format {needs.Format}.");
        }

        if (appearances.Catalog.StorageError(
                needs.Look.BodyModel, CharacterAppearances.ToCatalog(needs.Look.Choices)) is { } lookError)
        {
            return NotUpdated(lookError);
        }

        var catalogs = parts.SelectMany(part => part.Catalogs).ToDictionary(catalog => catalog.Name, StringComparer.Ordinal);
        var batch = new PostgresBatch(scope);
        var offers = new List<(string Catalog, PostgresBatchResult<IReadOnlyList<string>> Offered)>();
        foreach (var (name, needed) in needs.Definitions)
        {
            if (!catalogs.TryGetValue(name, out var catalog))
            {
                return NotUpdated($"The Shard has no catalog {name}.");
            }

            offers.Add((name, batch.Query<string>(
                catalog.Offered,
                new { Ids = needed.Keys.ToArray(), Fingerprints = needed.Values.ToArray() })));
        }

        await batch.ExecuteAsync(cancellationToken);
        foreach (var (name, offered) in offers)
        {
            if (needs.Definitions[name].Keys.Except(offered.Value, StringComparer.Ordinal).FirstOrDefault() is { } missing)
            {
                return NotUpdated($"The Shard does not offer {missing} of {name} as the character has it.");
            }
        }

        return null;
    }

    // Takes everything out of the tables. The character's row stays, as one that moved away.
    public async Task<PackedCharacter> PackAsync(
        PostgresTransactionScope scope,
        MovingCharacter character,
        CharacterPackageRow row,
        CancellationToken cancellationToken)
    {
        var tables = Tables.ToArray();
        var read = new PostgresBatch(scope);
        var needs = AddReadNeeds(read, character.CharacterId);
        var rows = tables.Select(table => read.QuerySingleOrDefault<string>(ReadSql(table), character)).ToArray();
        await read.ExecuteAsync(cancellationToken);
        foreach (var part in parts)
        {
            await part.OnSealingAsync(scope, character, cancellationToken);
        }

        var remove = new PostgresBatch(scope);
        for (var index = tables.Length - 1; index >= 0; index--)
        {
            if (!tables[index].StaysToo)
            {
                remove.Execute(DeleteSql(tables[index]), new { Rows = rows[index].Value });
            }
        }

        var left = AddCount(remove, tables.Where(table => !table.StaysToo), character.CharacterId);
        remove.Execute(
            """
            update characters
            set moved_away_at = clock_timestamp(),
                currency = 0
            where id = @CharacterId;
            """,
            character);
        AddLedger(remove, character, CurrencySourceKinds.TransferOut, -row.Currency, balanceAfter: 0);
        await remove.ExecuteAsync(cancellationToken);
        if (left().FirstOrDefault(count => count.Rows != 0) is { Name: not null } leftover)
        {
            throw new InvalidOperationException(
                $"{leftover.Rows} rows of {leftover.Name} would have stayed behind when character {character.CharacterId} moved.");
        }

        return new PackedCharacter(
            row.Level,
            row.Experience,
            row.Currency,
            row.CreatedAt,
            needs(),
            tables.Zip(rows).ToDictionary(
                pair => pair.First.Name,
                pair => JsonSerializer.Deserialize<JsonElement>(pair.Second.Value!),
                StringComparer.Ordinal));
    }

    // Puts everything into the tables. A character that lived here before gets its row back.
    public async Task UnpackAsync(
        PostgresTransactionScope scope,
        MovingCharacter character,
        CharacterArrival arrival,
        PackedCharacter packed,
        CancellationToken cancellationToken)
    {
        var tables = Tables.ToArray();
        if (!packed.Tables.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(tables.Select(table => table.Name)))
        {
            throw new PackageRejectedException("The package holds other tables than its format says.");
        }

        var insert = new PostgresBatch(scope);
        var home = insert.Execute(
            """
            insert into characters (
                id, account_id, name, normalized_name, home_number, level, experience, currency, created_at)
            values (
                @CharacterId, @AccountId, @Name, @NormalizedName, @HomeNumber, @Level, @Experience, @Currency, @CreatedAt)
            on conflict (id) do update
            set account_id = excluded.account_id,
                name = excluded.name,
                normalized_name = excluded.normalized_name,
                home_number = excluded.home_number,
                level = excluded.level,
                experience = excluded.experience,
                currency = excluded.currency,
                created_at = excluded.created_at,
                moved_away_at = null
            where characters.moved_away_at is not null;
            """,
            new
            {
                arrival.CharacterId,
                arrival.AccountId,
                arrival.Name,
                arrival.NormalizedName,
                arrival.HomeNumber,
                packed.Level,
                packed.Experience,
                packed.Currency,
                packed.CreatedAt
            });
        AddLedger(insert, character, CurrencySourceKinds.TransferIn, packed.Currency, packed.Currency);
        foreach (var table in tables)
        {
            insert.Execute(InsertSql(table), new { Rows = packed.Tables[table.Name].GetRawText() });
        }

        var arrived = AddCount(insert, tables, character.CharacterId);
        await insert.ExecuteAsync(cancellationToken);
        if (home.Value != 1)
        {
            throw new PackageRejectedException("The character lives here already.");
        }

        foreach (var count in arrived())
        {
            var expected = packed.Tables[count.Name].GetArrayLength();
            if (count.Rows != expected)
            {
                throw new PackageRejectedException(
                    $"The character has {count.Rows} rows of {count.Name} instead of {expected}.");
            }
        }

        foreach (var part in parts)
        {
            await part.OnUnpackedAsync(scope, character, cancellationToken);
        }
    }

    public static ErrorResponse NotUpdated(string reason) => new(NotUpdatedCode, reason);

    private Func<PackageNeeds> AddReadNeeds(PostgresBatch batch, Guid characterId)
    {
        var parameters = new { CharacterId = characterId };
        var look = batch.QuerySingleOrDefault<LookRow>(
            """
            select body_model as "BodyModel", choices::text as "Choices"
            from character_appearances
            where character_id = @CharacterId;
            """,
            parameters);
        var used = parts
            .SelectMany(part => part.Catalogs)
            .Select(catalog => (catalog.Name, Rows: batch.Query<DefinitionRow>(catalog.Used, parameters)))
            .ToArray();
        return () => new PackageNeeds(
            PackedCharacter.Format,
            new CharacterLook(
                look.Value!.BodyModel,
                CharacterAppearances.ToContract(CharacterAppearances.DeserializeChoices(look.Value.Choices))),
            used.ToDictionary(
                catalog => catalog.Name,
                catalog => (IReadOnlyDictionary<string, string?>)catalog.Rows.Value.ToDictionary(
                    row => row.Id, row => row.Fingerprint, StringComparer.Ordinal),
                StringComparer.Ordinal));
    }

    private static Func<IReadOnlyList<TableCount>> AddCount(
        PostgresBatch batch,
        IEnumerable<PackedTable> tables,
        Guid characterId)
    {
        var counts = batch.Query<TableCount>(
            string.Join(
                "\nunion all\n",
                tables.Select(table => $"""
                    select '{table.Name}' as "Name", (select count(*)::integer from {table.Name} where {table.Rows}) as "Rows"
                    """)) + ";",
            new { CharacterId = characterId });
        return () => counts.Value;
    }

    // The whole balance, so a character without gold has no row.
    private static void AddLedger(
        PostgresBatch batch,
        MovingCharacter character,
        string sourceKind,
        long delta,
        long balanceAfter)
    {
        if (delta == 0)
        {
            return;
        }

        batch.Execute(
            """
            insert into character_currency_ledger (character_id, source_kind, source_id, delta, balance_after)
            values (@CharacterId, @SourceKind, @MoveId::text, @Delta, @BalanceAfter);
            """,
            new
            {
                character.CharacterId,
                character.MoveId,
                SourceKind = sourceKind,
                Delta = delta,
                BalanceAfter = balanceAfter
            });
    }

    private static string ReadSql(PackedTable table)
    {
        return $"""
            select coalesce(jsonb_agg(to_jsonb(packed) order by {Columns(table.Key, "packed.")}), '[]')::text
            from (
                select {Columns(table.Columns)}
                from {table.Name}
                where {table.Rows}
            ) packed;
            """;
    }

    // By the packed keys, because the condition finds nothing any more once a parent is gone.
    private static string DeleteSql(PackedTable table)
    {
        return $"""
            delete from {table.Name} leaving
            using jsonb_populate_recordset(null::{table.Name}, @Rows::jsonb) packed
            where {string.Join(" and ", table.Key.Select(column => $"leaving.{column} = packed.{column}"))};
            """;
    }

    private static string InsertSql(PackedTable table)
    {
        var values = string.Join(
            ", ",
            table.Columns.Select(column => table.OnArrival.TryGetValue(column, out var value) ? value : $"packed.{column}"));
        var kept = table.StaysToo
            ? $"""

              on conflict ({Columns(table.Key)}) do update
              set {string.Join(", ", table.Columns.Except(table.Key).Select(column => $"{column} = excluded.{column}"))}
              """
            : string.Empty;
        return $"""
            insert into {table.Name} ({Columns(table.Columns)})
            select {values}
            from jsonb_populate_recordset(null::{table.Name}, @Rows::jsonb) packed{kept};
            """;
    }

    private static string Columns(IEnumerable<string> columns, string prefix = "")
    {
        return string.Join(", ", columns.Select(column => prefix + column));
    }

    private sealed record DefinitionRow(string Id, string? Fingerprint);

    private sealed record LookRow(string BodyModel, string Choices);

    private sealed record TableCount(string Name, int Rows);
}

// What the row of a character itself takes along.
internal sealed record CharacterPackageRow(int Level, long Experience, long Currency, DateTime CreatedAt);
