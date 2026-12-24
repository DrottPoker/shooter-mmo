using Microsoft.Extensions.DependencyInjection;
using Mmorpg.DirectoryService.Config;
using Mmorpg.DirectoryService.Database;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.DirectoryService.Tests;

// The import command on the database of a game from before the switch and an empty directory.
public sealed class GameDatabaseImportTests
{
    // Moving the last sequence aside arms a trigger that fails when the game commits. By then the
    // directory has committed.
    private const string BlockTheCommitOfTheGame = """
        create schema stopped;
        create table stopped.commits (id int);
        create function stopped.refuse() returns trigger language plpgsql as $$ begin raise exception 'stopped by the test'; end $$;
        create constraint trigger refuse after insert on stopped.commits deferrable initially deferred
            for each row execute function stopped.refuse();
        create function stopped.arm() returns event_trigger language plpgsql as $$ begin insert into stopped.commits values (1); end $$;
        create event trigger stop_the_commit on ddl_command_end when tag in ('ALTER SEQUENCE') execute function stopped.arm();
        """;
    private const string UnblockTheCommitOfTheGame = "drop event trigger stop_the_commit; drop schema stopped cascade;";

    // Fails at the last table, when every other one is copied.
    private const string BlockTheCopy = """
        create function refuse_row() returns trigger language plpgsql as $$ begin raise exception 'stopped by the test'; end $$;
        create trigger refuse_row before insert on social_account_changes for each row execute function refuse_row();
        """;
    private const string UnblockTheCopy = "drop function refuse_row() cascade;";

    [PostgresIntegrationFact]
    public async Task EveryRowComesAndTheOldTablesMoveAside()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        var directoryTables = await ReadTablesAsync(game.DataSource, "public", GameDatabaseImport.Tables);
        var groupTables = await ReadOtherTablesAsync(game.DataSource);
        Assert.All(directoryTables, table => Assert.False(table.EndsWith(": ", StringComparison.Ordinal), table));

        var (exitCode, output, error) = await directory.RunAsync("import");

        Assert.Equal((0, ""), (exitCode, error));
        Assert.Contains("account_characters: 2", output, StringComparison.Ordinal);
        Assert.EndsWith("The import is done." + Environment.NewLine, output, StringComparison.Ordinal);
        Assert.Equal(directoryTables, await ReadTablesAsync(directory.DataSource, "public", GameDatabaseImport.Tables));
        Assert.Equal(directoryTables, await ReadTablesAsync(game.DataSource, GameDatabaseImport.MovedSchema, GameDatabaseImport.Tables));
        Assert.Equal(groupTables, await ReadOtherTablesAsync(game.DataSource));
        Assert.Empty(await RemainingAsync(game));
        Assert.Equal("true", await directory.DataSource.ReadTextAsync(
            $"""
            select (count(*) = 1 and min(game_database) = '{await game.DataSource.ReadTextAsync("select current_database()::text;")}')::text
            from directory_imports;
            """));

        // The numbers go on where the game stopped, or a client would take a new one for an old one.
        var next = await NextNumbersAsync(directory.DataSource);
        Assert.Equal(await NextNumbersAsync(game.DataSource), next);
        Assert.All(next, number => Assert.True(long.Parse(number) > 1));
    }

    [PostgresIntegrationFact]
    public async Task ASecondImportFindsNothingToDo()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        Assert.Equal(0, (await directory.RunAsync("import")).ExitCode);
        var before = await ReadEverythingAsync(game, directory);

        var (exitCode, output, error) = await directory.RunAsync("import");

        Assert.Equal((0, ""), (exitCode, error));
        Assert.Contains("nothing to import", output, StringComparison.Ordinal);
        Assert.Equal(0, (await directory.RunAsync("import", "--plan")).ExitCode);
        Assert.Equal(before, await ReadEverythingAsync(game, directory));

        // GameService's next migration drops the old tables, and the directory still knows the game.
        await game.ExecuteAsync($"drop schema {GameDatabaseImport.MovedSchema} cascade;");
        Assert.Equal(0, (await directory.RunAsync("import")).ExitCode);
        await using var other = await DirectoryForAsync(game);
        await AssertRefusedAsync(game, other, "this directory has taken nothing in from it");
    }

    // An operator who names the wrong database must not hear that everything is done.
    [PostgresIntegrationFact]
    public async Task ADatabaseWithoutTheTablesOfTheDirectoryIsRefused()
    {
        await using var game = await PostgresIntegrationTestContext.CreateShardGroupAsync();
        await using var directory = await DirectoryForAsync(game);

        await AssertRefusedAsync(game, directory, "this directory has taken nothing in from it");
        var plan = await directory.RunAsync("import", "--plan");

        Assert.Equal((1, ""), (plan.ExitCode, plan.Output));
        Assert.Contains("this directory has taken nothing in from it", plan.Error, StringComparison.Ordinal);
    }

    // A game that never ran the release that gave every character its entry.
    [PostgresIntegrationFact]
    public async Task ACharacterWithoutAnEntryGetsOneWithTheFirstGroupAsItsHome()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        var characterId = await RemoveAnEntryAsync(game);

        var (exitCode, output, _) = await directory.RunAsync("import");

        Assert.Equal(0, exitCode);
        Assert.Contains("that get an entry: 1", output, StringComparison.Ordinal);
        const string entry = "select concat_ws(' ', id, account_id, name, normalized_name, created_at, deleted_at)";
        Assert.Equal(
            await game.DataSource.ReadTextAsync($"{entry} from characters where id = '{characterId}';"),
            await directory.DataSource.ReadTextAsync($"{entry} from account_characters where id = '{characterId}';"));
        Assert.Equal("group-1 1", await directory.DataSource.ReadTextAsync(
            $"select home_group || ' ' || home_number from account_characters where id = '{characterId}';"));
    }

    [PostgresIntegrationFact]
    public async Task APlanSaysWhatWouldComeAndChangesNothing()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await RemoveAnEntryAsync(game);
        var before = await ReadEverythingAsync(game, directory);

        var (exitCode, output, error) = await directory.RunAsync("import", "--plan");

        Assert.Equal((0, ""), (exitCode, error));
        Assert.All(GameDatabaseImport.Tables, table => Assert.Contains($"{table}: ", output, StringComparison.Ordinal));
        Assert.Contains("that get an entry: 1", output, StringComparison.Ordinal);
        Assert.EndsWith("This was the plan. Nothing was changed." + Environment.NewLine, output, StringComparison.Ordinal);
        Assert.Equal(before, await ReadEverythingAsync(game, directory));
    }

    [PostgresIntegrationFact]
    public async Task AStopBeforeTheCommitLeavesBothSidesAsTheyWere()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await RemoveAnEntryAsync(game);
        var before = await ReadEverythingAsync(game, directory);
        await directory.DataSource.ExecuteAsync(BlockTheCopy);

        var (exitCode, _, error) = await directory.RunAsync("import");

        Assert.Equal(1, exitCode);
        Assert.StartsWith("import failed: ", error, StringComparison.Ordinal);
        await directory.DataSource.ExecuteAsync(UnblockTheCopy);
        Assert.Equal(before, await ReadEverythingAsync(game, directory));
        await AssertImportsAsync(game, directory);
    }

    // The sequence is the last thing that moves aside, and somebody still reads it.
    [PostgresIntegrationFact]
    public async Task AMoveThatHasToWaitLeavesBothSidesAsTheyWere()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await using var connection = await ConnectAsync(game.ConnectionString, "somebody");
        await using (var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            await using var command = new NpgsqlCommand(
                "select last_value from account_facts_revisions;", connection, transaction);
            await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);

            await AssertRefusedAsync(game, directory, "somebody still uses the directory's tables or their sequences");
        }

        await AssertImportsAsync(game, directory);
    }

    // It owns every table, so nothing but the new schema is out of its reach.
    [PostgresIntegrationFact]
    public async Task ARoleThatMayNotCreateASchemaIsRefusedBeforeAnythingIsCopied()
    {
        await using var game = await GameWithEveryTableAsync();
        var role = $"import_{Guid.NewGuid():N}";
        await game.ExecuteAsync(
            $"""
            create role {role} login password '{role}';
            grant usage on schema public to {role};
            do $$
            declare owned text;
            begin
                for owned in select format('%I', tablename) from pg_tables where schemaname = 'public' loop
                    execute 'alter table ' || owned || ' owner to {role}';
                end loop;
            end $$;
            alter sequence account_facts_revisions owner to {role};
            """);
        try
        {
            await using var directory = await DirectoryTestService.CreateAsync(new()
            {
                [ImportSettings.GameDatabaseKey] = new NpgsqlConnectionStringBuilder(game.ConnectionString)
                {
                    Username = role,
                    Password = role
                }.ConnectionString
            });

            await AssertRefusedAsync(game, directory, "may not create a schema in the game database");
            var plan = await directory.RunAsync("import", "--plan");

            Assert.Equal((1, ""), (plan.ExitCode, plan.Output));
            Assert.Contains("may not create a schema", plan.Error, StringComparison.Ordinal);
        }
        finally
        {
            await game.ExecuteAsync($"reassign owned by {role} to current_user; drop owned by {role}; drop role {role};");
        }
    }

    // The next one drops what the import moved aside, so a game that has it was imported.
    [Fact]
    public void TheLastSharedMigrationIsTheOneBeforeTheDirectoryMovedOut()
    {
        using var game = GameServiceTestComposition.BuildServiceProvider(NpgsqlDataSource.Create("Host=127.0.0.1"));

        var migrations = game.GetRequiredService<ServiceSchema>().Migrations.Select(migration => migration.Id).ToArray();

        Assert.Equal(
            GameDatabaseImport.LastSharedMigration,
            migrations[Array.IndexOf(migrations, "202612260800_directory_moved_out") - 1]);
    }

    // The directory has every row and the game still has its tables. The entries that the import made
    // for characters without one are only in the directory, so the next run has to make them again.
    [PostgresIntegrationFact]
    public async Task AStopBetweenTheTwoCommitsIsFinishedByTheNextImport()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await RemoveAnEntryAsync(game);
        await StopBetweenTheCommitsAsync(game, directory);
        var copied = await ReadTablesAsync(directory.DataSource, "public", GameDatabaseImport.Tables);

        var plan = await directory.RunAsync("import", "--plan");
        var next = await directory.RunAsync("import");

        Assert.Equal(0, plan.ExitCode);
        Assert.Contains("Only the old tables are left", plan.Output, StringComparison.Ordinal);
        Assert.Equal((0, ""), (next.ExitCode, next.Error));
        Assert.Contains("the game has not changed since", next.Output, StringComparison.Ordinal);
        Assert.Equal(copied, await ReadTablesAsync(directory.DataSource, "public", GameDatabaseImport.Tables));
        Assert.Equal(copied, await ReadTablesAsync(game.DataSource, GameDatabaseImport.MovedSchema, GameDatabaseImport.Tables));
        Assert.Empty(await RemainingAsync(game));
        Assert.Equal("1", await directory.DataSource.ReadTextAsync("select count(*)::text from directory_imports;"));
    }

    // Moving the old tables aside now would hide what a player did there after the copy.
    [PostgresIntegrationFact]
    public async Task AGameThatRanBetweenTheTwoCommitsIsNotOverlooked()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await StopBetweenTheCommitsAsync(game, directory);

        await game.ExecuteAsync("update accounts set password_hash = password_hash || 'x';");
        await AssertRefusedAsync(game, directory, "accounts of the game database is not what came then");
        await game.ExecuteAsync("update accounts set password_hash = left(password_hash, -1);");

        Assert.Equal(0, (await directory.RunAsync("import")).ExitCode);
    }

    // A restart policy starts DirectoryService after an import that stopped between its commits, and
    // from then on its rows change by themselves.
    [PostgresIntegrationFact]
    public async Task ADirectoryThatWentOnBetweenTheTwoCommitsKeepsWhatItHas()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await StopBetweenTheCommitsAsync(game, directory);
        await directory.DataSource.ExecuteAsync(
            "delete from account_plays; update accounts set password_hash = password_hash || 'x';");
        var kept = await ReadTablesAsync(directory.DataSource, "public", GameDatabaseImport.Tables);

        var (exitCode, _, error) = await directory.RunAsync("import");

        Assert.Equal((0, ""), (exitCode, error));
        Assert.Equal(kept, await ReadTablesAsync(directory.DataSource, "public", GameDatabaseImport.Tables));
        Assert.Empty(await RemainingAsync(game));
    }

    // The game goes back to a backup from before the import, and the directory stays.
    [PostgresIntegrationFact]
    public async Task AGameFromABackupBeforeTheImportGetsRidOfItsOldTables()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await AssertRefusedAsync(game, directory, "has not taken this game in", "--keep-directory");
        await StopBetweenTheCommitsAsync(game, directory);
        await game.ExecuteAsync("delete from account_notes;");
        var kept = await ReadTablesAsync(directory.DataSource, "public", GameDatabaseImport.Tables);
        await AssertRefusedAsync(game, directory, "import --keep-directory moves the old tables aside");

        var (exitCode, output, error) = await directory.RunAsync("import", "--keep-directory");

        Assert.Equal((0, ""), (exitCode, error));
        Assert.Contains("The directory keeps what it has.", output, StringComparison.Ordinal);
        Assert.Equal(kept, await ReadTablesAsync(directory.DataSource, "public", GameDatabaseImport.Tables));
        Assert.Empty(await RemainingAsync(game));
        Assert.Contains("nothing to import", (await directory.RunAsync("import")).Output, StringComparison.Ordinal);
    }

    [PostgresIntegrationFact]
    public async Task AGameFromBeforeTheLastSharedMigrationIsRefused()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await game.ExecuteAsync($"delete from schema_migrations where id = '{GameDatabaseImport.LastSharedMigration}';");

        await AssertRefusedAsync(game, directory, $"older than {GameDatabaseImport.LastSharedMigration}");
    }

    [PostgresIntegrationFact]
    public async Task ATableThatIsNotAlikeOnBothSidesIsRefused()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await game.ExecuteAsync("alter table social_tickets add column another text;");

        await AssertRefusedAsync(game, directory, "social_tickets has another column another text");
    }

    [PostgresIntegrationFact]
    public async Task AServiceThatStillUsesOneOfTheDatabasesIsNamed()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);

        await using (await ConnectAsync(game.ConnectionString, "Mmorpg.SocialService/1/abcd1234"))
        {
            await AssertRefusedAsync(
                game, directory, "these services still use the game database: Mmorpg.SocialService/1/abcd1234");
            Assert.Equal(1, (await directory.RunAsync("import", "--plan")).ExitCode);
        }

        await using (await ConnectAsync(directory.ConnectionString, "Mmorpg.DirectoryService/1/abcd1234"))
        {
            await AssertRefusedAsync(game, directory, "abcd1234");
        }

        await AssertImportsAsync(game, directory);
    }

    // Somebody with a connection that names no service, such as an operator with an open transaction.
    [PostgresIntegrationFact]
    public async Task AnImportDoesNotWaitLongForSomebodyWhoUsesATable()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await using var connection = await ConnectAsync(game.ConnectionString, "somebody");
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("lock table accounts in row share mode;", connection, transaction);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        await AssertRefusedAsync(game, directory, "somebody still uses the directory's tables");
    }

    // The game starts again after the import looked for services and before it has the tables.
    [PostgresIntegrationFact]
    public async Task AServiceThatComesWhileTheImportWaitsForTheTablesIsFound()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await using var connection = await ConnectAsync(game.ConnectionString, "somebody");
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("lock table accounts in row share mode;", connection, transaction);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        var import = directory.RunAsync("import");
        await WaitUntilAsync(() => game.DataSource.ReadTextAsync(
            "select exists (select 1 from pg_locks where relation = 'accounts'::regclass and not granted)::text;"));
        await using var service = await ConnectAsync(game.ConnectionString, "Mmorpg.GameService/1/abcd1234");
        await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        var (exitCode, _, error) = await import;

        Assert.Equal(1, exitCode);
        Assert.Contains("still use the game database: Mmorpg.GameService/1/abcd1234", error, StringComparison.Ordinal);
        Assert.Equal(GameDatabaseImport.Tables.Order(StringComparer.Ordinal), await RemainingAsync(game));
    }

    // A start of DirectoryService and a second import both hold this lock while they work.
    [PostgresIntegrationFact]
    public async Task AnImportWaitsForWhoeverPreparesTheDirectorysDatabase()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        var preparing = await directory.Services.GetRequiredService<DatabaseMigrationRunner>()
            .HoldOperationLockAsync(TestContext.Current.CancellationToken);

        var import = directory.RunAsync("import");
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        Assert.False(import.IsCompleted);
        Assert.Equal("0", await directory.DataSource.ReadTextAsync("select count(*)::text from accounts;"));
        await preparing.DisposeAsync();

        Assert.Equal(0, (await import).ExitCode);
        Assert.Equal("1", await directory.DataSource.ReadTextAsync("select count(*)::text from accounts;"));
    }

    [PostgresIntegrationFact]
    public async Task TheDirectorysOwnDatabaseIsNoGame()
    {
        await using var directory = await DirectoryTestService.CreateAsync(importsItself: true);

        var (exitCode, _, error) = await directory.RunAsync("import");

        Assert.Equal(1, exitCode);
        Assert.Contains("are the same one", error, StringComparison.Ordinal);
    }

    [PostgresIntegrationFact]
    public async Task ADatabaseWithoutAHistoryIsNoGame()
    {
        await using var game = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        await using var directory = await DirectoryForAsync(game);

        await AssertRefusedAsync(game, directory, "has no migration history");
    }

    [PostgresIntegrationFact]
    public async Task ADirectoryNeverMixesTwoGames()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var directory = await DirectoryForAsync(game);
        await directory.DataSource.ExecuteAsync("insert into shard_group_contacts (group_id, heard_at) values ('group-1', now());");
        await AssertRefusedAsync(game, directory, "already has rows in shard_group_contacts");

        // Nothing is left of the other game but the record that it was here.
        await directory.DataSource.ExecuteAsync(
            """
            delete from shard_group_contacts;
            insert into directory_imports (game_database, game_database_began_at) values ('another_game', now());
            """);
        await AssertRefusedAsync(game, directory, "already took in the game database another_game");
    }

    // An operator who points a new and empty directory at a game that was taken in must not hear
    // that everything is done.
    [PostgresIntegrationFact]
    public async Task AGameBelongsToTheDirectoryThatTookItIn()
    {
        await using var game = await GameWithEveryTableAsync();
        await using var first = await DirectoryForAsync(game);
        await using var second = await DirectoryForAsync(game);
        Assert.Equal(0, (await first.RunAsync("import")).ExitCode);

        await AssertRefusedAsync(game, second, "already taken in by a directory with another database");
    }

    // A game with a row in every table of the directory, and with values that a copy could bend.
    private static async Task<PostgresIntegrationTestContext> GameWithEveryTableAsync()
    {
        var game = await PostgresIntegrationTestContext.CreateOldGameAsync();
        try
        {
            var player = await game.RegisterPlayerAsync();
            var second = await game.CharacterService.CreateAsync(
                player.Registration.AccountId, new CreateCharacterRequest("Second Hero"), CancellationToken.None);
            Assert.True(second.Succeeded, second.Error?.Message);
            var account = player.Registration.AccountId;
            var hero = player.Character.Id;
            await game.ExecuteAsync(
                $$"""
                update accounts
                set username = E'Zo\u00eb "\\t, \u732b', chat_muted_until = 'infinity', chat_mute_reason = 'spam',
                    facts_revision = nextval('account_facts_revisions');
                select setval('account_facts_revisions', 41);
                insert into account_character_previews (character_id, home_number, read_at, preview)
                values ('{{hero}}', 1, '2026-01-02 03:04:05.678901+02', '{"b": [1.50, null], "a": "\u00e5"}')
                on conflict (character_id) do update set preview = excluded.preview, read_at = excluded.read_at;
                insert into account_notes (id, group_id, account_id, account_session_id, end_reason)
                values (gen_random_uuid(), 'group-1', '{{account}}', gen_random_uuid(), ''),
                       (gen_random_uuid(), 'group-1', '{{account}}', null, null);
                insert into account_plays (id, account_id, character_id, group_id, shard_id, attempt, started_at, ended_at)
                values (gen_random_uuid(), '{{account}}', '{{hero}}', 'group-1', 'local-shard-1', 2, now(), now());
                insert into character_moves (id, character_id, from_number, to_group, to_number, ended_at, has_arrived)
                values (gen_random_uuid(), '{{hero}}', 0, 'group-1', 1, now(), true);
                insert into character_holds (character_id, source_id, reason, details)
                values ('{{hero}}', gen_random_uuid(), 'amounts_differ', '{"currency": [1, 2]}');
                insert into closed_databases (name) values ('group-1');
                insert into shard_group_contacts (group_id, heard_at) values ('group-1', now())
                on conflict (group_id) do nothing;
                insert into shard_group_reports (group_id, shards, session_lease_seconds, reported_at)
                values ('group-1', '[]', 60, now())
                on conflict (group_id) do nothing;
                select nextval('social_tickets_generation_seq') from generate_series(1, 6);
                insert into social_tickets (account_id, session_id, ticket_hash, expires_at)
                values ('{{account}}', gen_random_uuid(), 'hash', now());
                insert into social_block_filters (account_id, revision, blocked)
                values ('{{account}}', 3, array[gen_random_uuid(), gen_random_uuid()]);
                select nextval('social_account_changes_revision_seq') from generate_series(1, 8);
                insert into social_account_changes (account_id) values ('{{account}}')
                on conflict (account_id) do nothing;
                """);
            return game;
        }
        catch
        {
            await game.DisposeAsync();
            throw;
        }
    }

    private static async Task<string> RemoveAnEntryAsync(PostgresIntegrationTestContext game)
    {
        return await game.DataSource.ReadTextAsync(
            "delete from account_characters where name = 'Second Hero' returning id::text;");
    }

    private static Task<DirectoryTestService> DirectoryForAsync(PostgresIntegrationTestContext game)
    {
        return DirectoryTestService.CreateAsync(new() { [ImportSettings.GameDatabaseKey] = game.ConnectionString });
    }

    private static async Task StopBetweenTheCommitsAsync(PostgresIntegrationTestContext game, DirectoryTestService directory)
    {
        await game.ExecuteAsync(BlockTheCommitOfTheGame);
        var (exitCode, _, error) = await directory.RunAsync("import");
        Assert.Equal(1, exitCode);
        Assert.Contains("stopped by the test", error, StringComparison.Ordinal);
        await game.ExecuteAsync(UnblockTheCommitOfTheGame);
        Assert.Equal("1", await directory.DataSource.ReadTextAsync("select count(*)::text from directory_imports;"));
        Assert.Equal(GameDatabaseImport.Tables.Order(StringComparer.Ordinal), await RemainingAsync(game));
    }

    private static async Task AssertImportsAsync(PostgresIntegrationTestContext game, DirectoryTestService directory)
    {
        var (exitCode, _, error) = await directory.RunAsync("import");
        Assert.Equal((0, ""), (exitCode, error));
        Assert.Empty(await RemainingAsync(game));
        Assert.Equal(
            await ReadTablesAsync(game.DataSource, GameDatabaseImport.MovedSchema, GameDatabaseImport.Tables),
            await ReadTablesAsync(directory.DataSource, "public", GameDatabaseImport.Tables));
    }

    // It says why, never shows a connection string, and changes neither side.
    private static async Task AssertRefusedAsync(
        PostgresIntegrationTestContext game,
        DirectoryTestService directory,
        string reason,
        params string[] options)
    {
        var before = await ReadEverythingAsync(game, directory);

        var (exitCode, output, error) = await directory.RunAsync(["import", .. options]);

        Assert.Equal((1, ""), (exitCode, output));
        Assert.StartsWith("import did nothing: ", error, StringComparison.Ordinal);
        Assert.Contains(reason, error, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, await ReadEverythingAsync(game, directory));
    }

    private static async Task<NpgsqlConnection> ConnectAsync(string connectionString, string applicationName)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString)
        {
            ApplicationName = applicationName,
            Pooling = false
        }.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }

    private static async Task WaitUntilAsync(Func<Task<string>> isTrue)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (await isTrue() == "true")
            {
                return;
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Fail("What the test waits for did not happen within four seconds.");
    }

    // The tables of the directory that the game still has where GameService looks for them.
    private static Task<string[]> RemainingAsync(PostgresIntegrationTestContext game)
    {
        return game.DataSource.ReadTextsAsync(
            "select tablename::text from pg_tables where schemaname = 'public' and tablename = any(@Tables) order by tablename collate \"C\";",
            new { Tables = GameDatabaseImport.Tables.ToArray() });
    }

    private static Task<string[]> NextNumbersAsync(NpgsqlDataSource database)
    {
        return database.ReadTextsAsync(string.Join(
            " union all ", GameDatabaseImport.Sequences.Select(sequence =>
                $"select nextval(oid)::text from pg_class where relkind = 'S' and relname = '{sequence}'")));
    }

    private static async Task<string[]> ReadEverythingAsync(
        PostgresIntegrationTestContext game,
        DirectoryTestService directory)
    {
        var contents = new List<string>();
        foreach (var database in new[] { game.DataSource, directory.DataSource })
        {
            foreach (var table in await database.ReadTextsAsync(
                """
                select schemaname || '.' || tablename from pg_tables
                where schemaname not in ('pg_catalog', 'information_schema') order by 1;
                """))
            {
                contents.Add(await ReadTableAsync(database, table));
            }

            contents.AddRange(await database.ReadTextsAsync(
                "select concat_ws(' ', schemaname, sequencename, last_value) from pg_sequences order by 1;"));
        }

        return [.. contents];
    }

    private static async Task<string[]> ReadOtherTablesAsync(NpgsqlDataSource game)
    {
        var tables = await game.ReadTextsAsync(
            "select tablename::text from pg_tables where schemaname = 'public' and tablename <> all(@Tables) order by 1;",
            new { Tables = GameDatabaseImport.Tables.ToArray() });
        Assert.Contains("characters", tables);
        return await ReadTablesAsync(game, "public", tables);
    }

    private static async Task<string[]> ReadTablesAsync(NpgsqlDataSource database, string schema, IReadOnlyList<string> tables)
    {
        var contents = new List<string>();
        foreach (var table in tables)
        {
            var content = await ReadTableAsync(database, $"{schema}.{table}");
            contents.Add(content[(schema.Length + 1)..]);
        }

        return [.. contents];
    }

    // The columns by their names, because the two sides may have them in another order.
    private static async Task<string> ReadTableAsync(NpgsqlDataSource database, string table)
    {
        return $"{table}: " + await database.ReadTextAsync(
            $"select coalesce(string_agg(to_jsonb(content)::text, ' ' order by to_jsonb(content)::text), '') from {table} content;");
    }
}
