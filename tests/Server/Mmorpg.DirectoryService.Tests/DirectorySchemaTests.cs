using System.Security.Cryptography;
using System.Text;
using Dapper;
using Mmorpg.DirectoryService.Database;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.DirectoryService.Tests;

public sealed class DirectorySchemaTests
{
    // Writes to a table of a group, for GameService from before the directory, so it stays behind.
    private const string TriggerOfTheOldRelease = "use_up_tickets_with_login";

    private static readonly ServiceSchema Schema =
        DirectorySchema.Create(new AccountsModule(DirectoryInOneDatabase.CreateOptions()));

    // Tables that every service has.
    private static readonly string[] PlatformTables = ["schema_migrations"];

    // Tables that no game from before the directory has.
    private static readonly string[] NewerThanTheImport = ["account_bans", "operator_actions", "retiring_shard_groups"];

    // A database that has a migration keeps it forever, so its text never changes.
    [Theory]
    [InlineData("202612260900_directory_baseline", "5bf658a806b6d83141e94b0c90cd583e87ee60a836c9672deb5caf249748c6b3")]
    [InlineData("202612260910_directory_imports", "9bd8f1a7d350c8739b82c74eecdf71ec3e7e4ad53997b25e7c9bacedbc5397ed")]
    [InlineData("202612260920_directory_import_contents", "9c7d93fee52c886eb30cf3d65e8d99bf91568504664e33e6a8a7ae123619f9a2")]
    [InlineData("202612261010_retiring_shard_groups", "1fd78c9c90e239c8d8fc45730a7c90cc674fde8605f13cf5b4a294639bc05d5e")]
    [InlineData("202612280900_operator_moderation", "8c51968b102db5ab4ef0347876c19a9a2944593b2e33812277373ebe70c1752b")]
    public void AShippedMigrationNeverChanges(string id, string expected)
    {
        var migration = Schema.Migrations.Single(migration => migration.Id == id);

        var text = migration.Sql.ReplaceLineEndings("\n");
        Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
    }

    [Fact]
    public void TheHistoryIsTheOneThatShipped()
    {
        Assert.Equal(DirectorySchema.FrozenHistory, Schema.Migrations.Select(migration => migration.Id));
    }

    // Whatever GameService's migrations made of the directory's tables is what the baseline makes,
    // down to the name of each constraint, or the import could not take them over row by row.
    [PostgresIntegrationFact]
    public async Task TheBaselineMakesTheTablesThatTheHistoryOfTheGameLeft()
    {
        await using var game = await PostgresIntegrationTestContext.CreateOldGameAsync();
        await using var directory = await DirectoryTestService.CreateAsync();

        var tables = await directory.DataSource.ReadTextsAsync(
            "select tablename::text from pg_tables where schemaname = 'public' order by tablename collate \"C\";");
        Assert.Equal(
            SplitGameService.DirectoryTables.Concat(PlatformTables).Append("directory_imports").Order(StringComparer.Ordinal),
            tables);
        Assert.Equal(
            SplitGameService.DirectoryTables.Except(NewerThanTheImport), GameDatabaseImport.Tables.Order(StringComparer.Ordinal));
        var expected = await DescribeAsync(game.DataSource);
        var trigger = Assert.Single(expected, line => line.Contains(TriggerOfTheOldRelease, StringComparison.Ordinal));
        Assert.Equal(expected.Except([trigger]), await DescribeAsync(directory.DataSource));
        Assert.All(
            ["column ", "constraint ", "index ", "sequence ", "table "],
            kind => Assert.Contains(expected, line => line.StartsWith(kind, StringComparison.Ordinal)));
    }

    [PostgresIntegrationFact]
    public async Task TheImportsTableIsFilledByTheDatabase()
    {
        await using var directory = await DirectoryTestService.CreateAsync();

        await using var connection = await directory.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        var (id, isNow) = await connection.QuerySingleAsync<(long, bool)>(
            """
            insert into directory_imports (game_database, game_database_began_at)
            values ('a_game', now())
            returning id, imported_at between now() and clock_timestamp();
            """);

        Assert.Equal((1L, true), (id, isNow));
    }

    // One line for everything that the catalog knows about the tables and sequences of the
    // directory.
    private static Task<string[]> DescribeAsync(NpgsqlDataSource database)
    {
        return database.ReadTextsAsync(
            """
            with directory as (
                select oid, relname, relkind, relpersistence, reloptions, relrowsecurity
                from pg_class
                where relnamespace = 'public'::regnamespace and relkind = 'r' and relname = any(@Tables))
            select 'table ' || concat_ws(' | ', relname, relpersistence, reloptions::text, relrowsecurity,
                       obj_description(oid))
            from directory
            union all
            select 'column ' || concat_ws(' | ', directory.relname, attribute.attname,
                       format_type(attribute.atttypid, attribute.atttypmod),
                       case when attribute.attnotnull then 'not null' else 'null' end,
                       'identity ' || attribute.attidentity::text, 'generated ' || attribute.attgenerated::text,
                       'collation ' || attribute.attcollation::text,
                       'default ' || pg_get_expr(preset.adbin, preset.adrelid))
            from directory
            join pg_attribute attribute on attribute.attrelid = directory.oid
                and attribute.attnum > 0 and not attribute.attisdropped
            left join pg_attrdef preset on preset.adrelid = directory.oid and preset.adnum = attribute.attnum
            union all
            select 'constraint ' || concat_ws(' | ', directory.relname, found.conname, pg_get_constraintdef(found.oid))
            from directory join pg_constraint found on found.conrelid = directory.oid
            union all
            select 'index ' || pg_get_indexdef(found.indexrelid)
            from directory join pg_index found on found.indrelid = directory.oid
            union all
            select 'trigger ' || pg_get_triggerdef(found.oid)
            from directory join pg_trigger found on found.tgrelid = directory.oid and not found.tgisinternal
            union all
            select 'sequence ' || concat_ws(' | ', sequencename, data_type, start_value, min_value, max_value,
                       increment_by, cycle, cache_size, owner.refobjid::regclass::text, owner.deptype)
            from pg_sequences
            left join pg_depend owner on owner.objid = ('public.' || sequencename)::regclass
                and owner.classid = 'pg_class'::regclass and owner.refclassid = 'pg_class'::regclass
                and owner.refobjsubid > 0
            where schemaname = 'public'
              and (sequencename = any(@Sequences) or owner.refobjid in (select oid from directory))
            order by 1;
            """,
            new
            {
                Tables = GameDatabaseImport.Tables.ToArray(),
                Sequences = GameDatabaseImport.Sequences.ToArray()
            });
    }
}
