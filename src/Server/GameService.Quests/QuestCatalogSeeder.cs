using System.Globalization;
using Dapper;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Quests.Contracts;
using Mmorpg.WorldData.Quests;
using Npgsql;

namespace Mmorpg.GameService.Quests;

// Mirrors the quest catalog's revision and quest identities into PostgreSQL before quest
// traffic is accepted. Quest ids are never removed: an id that leaves the catalog must be
// listed as retired, and a retired id never returns. A structural change, or a retirement,
// of a quest that characters have active stops startup until an explicit data migration
// makes the stored progress fit, because the progress names steps and objectives. A changed
// catalog may also lower a count, which moves the quests whose step it completes on. A quest
// whose minimum level is above the highest character level could never be accepted, so it
// stops the start before the database is read.
internal sealed class QuestCatalogSeeder(
    NpgsqlDataSource dataSource,
    QuestDefinitions catalog,
    CompletedQuestSteps completedSteps,
    ICharacterProgression characterProgression,
    ILogger<QuestCatalogSeeder> logger) : IDatabaseSeeder
{
    private const long CatalogLockId = 7_104_202_611_042_200;
    private const int ReportedQuests = 5;
    private const string MigrationAdvice =
        "Apply an explicit data migration, or reset a local development database.";

    public bool ReplacesRunningCatalog => true;

    public async Task<IReadOnlyList<string>> PlanAsync(CancellationToken cancellationToken)
    {
        EnsureLevelsWithinMaximum();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var mirrored = await PostgresCatalog.TableExistsAsync(connection, "quest_catalogs", cancellationToken)
            ? await ReadRevisionAsync(connection, null, cancellationToken)
            : null;
        return string.Equals(mirrored, catalog.Revision, StringComparison.Ordinal)
            ? []
            : [$"Quest catalog {catalog.CatalogId}: mirror revision {catalog.Revision}; the database holds {mirrored ?? "none"}."];
    }

    // The revision covers every quest id, fingerprint, and retired id, so an unchanged revision
    // has nothing to check or write, and the start reads no quest log.
    public async Task<IReadOnlyList<string>> SeedAsync(CancellationToken cancellationToken)
    {
        EnsureLevelsWithinMaximum();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        string? previousRevision;
        var advanced = 0;
        try
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "select pg_advisory_xact_lock(@CatalogLockId);",
                new { CatalogLockId },
                transaction,
                cancellationToken: cancellationToken));
            previousRevision = await ReadRevisionAsync(connection, transaction, cancellationToken);
            if (string.Equals(previousRevision, catalog.Revision, StringComparison.Ordinal))
            {
                await transaction.CommitAsync(cancellationToken);
                return [];
            }

            var mirrored = (await connection.QueryAsync<MirroredQuestRow>(new CommandDefinition(
                    $"""
                    select id as "Id",
                           structural_fingerprint as "StructuralFingerprint",
                           retired_at is not null as "Retired",
                           exists (
                               select 1 from character_active_quests active
                               where active.quest_id = quest_definitions.id)
                           or exists (
                               select 1 from {CharacterPackagesSql.Definitions(QuestsPackagePart.CatalogName)} needed
                               where needed.id = quest_definitions.id and needed.fingerprint is not null) as "Active"
                    from quest_definitions;
                    """,
                    transaction: transaction,
                    cancellationToken: cancellationToken)))
                .ToArray();
            EnsureCompatible(mirrored);
            await WriteAsync(connection, transaction, cancellationToken);
            advanced = await completedSteps.AdvanceAsync(
                new PostgresTransactionScope(connection, transaction),
                characterId: null,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        logger.LogInformation(
            "Mirrored quest catalog {CatalogId} revision {CatalogRevision} with {QuestCount} quests and moved {AdvancedQuestCount} active quests past a step that it completes.",
            catalog.CatalogId,
            catalog.Revision,
            catalog.Quests.Count,
            advanced);
        return
        [
            $"Quest catalog {catalog.CatalogId}: mirrored revision {catalog.Revision}; was {previousRevision ?? "none"}; "
            + $"moved {advanced} active quests past a step that it completes."
        ];
    }

    private void EnsureLevelsWithinMaximum()
    {
        var maximumLevel = characterProgression.MaximumLevel;
        var aboveMaximum = catalog.Quests.Where(quest => quest.MinimumLevel > maximumLevel).ToArray();
        if (aboveMaximum.Length == 0)
        {
            return;
        }

        throw new QuestCatalogCompatibilityException(
            $"Quest catalog {catalog.CatalogId} requires a character level above the highest level "
            + $"{maximumLevel.ToString(CultureInfo.InvariantCulture)} of the progression rules for "
            + $"{aboveMaximum.Length.ToString(CultureInfo.InvariantCulture)} quests: "
            + string.Join(
                "; ",
                aboveMaximum.Take(ReportedQuests).Select(quest =>
                    $"{quest.Id} requires level {quest.MinimumLevel.ToString(CultureInfo.InvariantCulture)}"))
            + ". Lower the minimum level or raise maximumCharacterLevel.");
    }

    private Task<string?> ReadRevisionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        return connection.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "select revision from quest_catalogs where catalog_id = @CatalogId;",
            new { catalog.CatalogId },
            transaction,
            cancellationToken: cancellationToken));
    }

    private void EnsureCompatible(IReadOnlyList<MirroredQuestRow> mirrored)
    {
        var retired = new HashSet<string>(catalog.RetiredQuestIds, StringComparer.Ordinal);
        foreach (var row in mirrored.OrderBy(row => row.Id, StringComparer.Ordinal))
        {
            var quest = catalog.Find(row.Id);
            if (quest is not null)
            {
                if (row.Retired)
                {
                    throw new QuestCatalogCompatibilityException(
                        $"Retired quest id '{row.Id}' cannot be reused.");
                }

                if (row.Active
                    && !string.Equals(row.StructuralFingerprint, quest.StructuralFingerprint, StringComparison.Ordinal))
                {
                    throw new QuestCatalogCompatibilityException(
                        $"Quest '{row.Id}' changed its steps or objectives while characters have it active. "
                        + MigrationAdvice);
                }

                continue;
            }

            if (!retired.Contains(row.Id))
            {
                throw new QuestCatalogCompatibilityException(
                    $"Existing quest id '{row.Id}' is missing from the quest catalog. "
                    + "List it as retired instead of removing it.");
            }

            if (row.Active)
            {
                throw new QuestCatalogCompatibilityException(
                    $"Quest '{row.Id}' is retired while characters have it active. " + MigrationAdvice);
            }
        }
    }

    private async Task WriteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(new CommandDefinition(
            """
            insert into quest_catalogs (catalog_id, revision)
            values (@CatalogId, @Revision)
            on conflict (catalog_id) do update
            set revision = excluded.revision,
                mirrored_at = now()
            where quest_catalogs.revision <> excluded.revision;

            insert into quest_definitions (id, structural_fingerprint)
            select id, fingerprint
            from unnest(@QuestIds, @Fingerprints) as quests(id, fingerprint)
            on conflict (id) do update
            set structural_fingerprint = excluded.structural_fingerprint,
                mirrored_at = now()
            where quest_definitions.structural_fingerprint is distinct from excluded.structural_fingerprint;

            -- A retired id that this database never mirrored becomes a tombstone.
            insert into quest_definitions (id, structural_fingerprint, retired_at)
            select id, null, now()
            from unnest(@RetiredQuestIds) as retired(id)
            on conflict (id) do update
            set retired_at = now()
            where quest_definitions.retired_at is null;
            """,
            new
            {
                catalog.CatalogId,
                catalog.Revision,
                QuestIds = catalog.Quests.Select(quest => quest.Id).ToArray(),
                Fingerprints = catalog.Quests.Select(quest => quest.StructuralFingerprint).ToArray(),
                RetiredQuestIds = catalog.RetiredQuestIds.ToArray()
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    private sealed record MirroredQuestRow(string Id, string? StructuralFingerprint, bool Retired, bool Active);
}
