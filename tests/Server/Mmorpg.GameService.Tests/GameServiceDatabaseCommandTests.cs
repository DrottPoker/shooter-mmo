using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mmorpg.GameService;
using Mmorpg.GameService.Database;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Modules;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Tests;

// The migrate command, its plan, and the check that a start without migrations makes.
public sealed class GameServiceDatabaseCommandTests
{
    private const string NewerRelease = "209912315959_from_a_newer_release";

    private static readonly DatabaseMigration NextMigration = new(
        "209912310000_next_release",
        "create table next_release_test (id integer primary key);");

    [Theory]
    [InlineData(new string[0], null, new string[0])]
    [InlineData(new[] { "--urls", "http://127.0.0.1:5001" }, null, new[] { "--urls", "http://127.0.0.1:5001" })]
    [InlineData(new[] { "migrate" }, ServiceDatabaseCommand.Migrate, new string[0])]
    [InlineData(new[] { "migrate", "--plan" }, ServiceDatabaseCommand.Plan, new string[0])]
    [InlineData(
        new[] { "migrate", "--plan", "--ConnectionStrings:Postgres", "Host=db" },
        ServiceDatabaseCommand.Plan,
        new[] { "--ConnectionStrings:Postgres", "Host=db" })]
    [InlineData(new[] { "migrate", "--Database:MigrationLockTimeoutMilliseconds=1000" }, ServiceDatabaseCommand.Migrate, new[] { "--Database:MigrationLockTimeoutMilliseconds=1000" })]
    [InlineData(new[] { "--plan", "migrate" }, null, new[] { "--plan", "migrate" })]
    public void TheCommandIsTheFirstArgumentAndTheRestConfigure(
        string[] args,
        ServiceDatabaseCommand? command,
        string[] configuration)
    {
        var parsed = ServiceDatabaseCommandLine.Parse(GameServiceIdentity.Value, args);

        Assert.Equal(command, parsed.Command);
        Assert.Equal(configuration, parsed.ConfigurationArguments);
    }

    // The option counts at any position after the verb. It used to count only as the second
    // argument, so a plan with a configuration argument before it ran the real migration.
    [Theory]
    [InlineData(
        new[] { "migrate", "--ConnectionStrings:Postgres=Host=db", "--plan" },
        ServiceDatabaseCommand.Plan,
        new[] { "--ConnectionStrings:Postgres=Host=db" })]
    [InlineData(
        new[] { "migrate", "--ConnectionStrings:Postgres", "Host=db", "--plan" },
        ServiceDatabaseCommand.Plan,
        new[] { "--ConnectionStrings:Postgres", "Host=db" })]
    [InlineData(
        new[] { "migrate", "/Retention:BatchSize=5", "--plan", "Retention:IntervalSeconds=9" },
        ServiceDatabaseCommand.Plan,
        new[] { "/Retention:BatchSize=5", "Retention:IntervalSeconds=9" })]
    [InlineData(
        new[] { "migrate", "--environment", "Production", "--plan", "--plan" },
        ServiceDatabaseCommand.Plan,
        new[] { "--environment", "Production" })]
    [InlineData(
        new[] { "migrate", "/Database:RunMigrationsOnStartup", "/data/state", "--urls=http://127.0.0.1:5001" },
        ServiceDatabaseCommand.Migrate,
        new[] { "/Database:RunMigrationsOnStartup", "/data/state", "--urls=http://127.0.0.1:5001" })]
    public void TheOptionCountsAtAnyPositionAfterTheVerb(
        string[] args,
        ServiceDatabaseCommand command,
        string[] configuration)
    {
        var parsed = ServiceDatabaseCommandLine.Parse(GameServiceIdentity.Value, args);

        Assert.Equal(command, parsed.Command);
        Assert.Equal(configuration, parsed.ConfigurationArguments);
    }

    // The configuration's command line provider ignores a bare word and a trailing switch, so each
    // of these would have run the real migration. They are refused before anything connects.
    [Theory]
    [InlineData(new[] { "migrate", "--Plan" }, "--Plan")]
    [InlineData(new[] { "migrate", "--PLAN" }, "--PLAN")]
    [InlineData(new[] { "migrate", "--plan=true" }, "--plan=true")]
    [InlineData(new[] { "migrate", "--plan", "true" }, "'true'")]
    [InlineData(new[] { "migrate", "-plan" }, "-plan")]
    [InlineData(new[] { "migrate", "/plan" }, "/plan")]
    [InlineData(new[] { "migrate", "plan" }, "'plan'")]
    [InlineData(new[] { "migrate", "plan=true" }, "plan=true")]
    [InlineData(new[] { "migrate", "--dry-run" }, "--dry-run")]
    [InlineData(new[] { "migrate", "--Foo", "--plan" }, "'--Foo'")]
    [InlineData(new[] { "migrate", "--dry-run", "--Database:MigrationLockTimeoutMilliseconds=1000" }, "--dry-run")]
    [InlineData(new[] { "migrate", "--dry-run", "/Database:MaximumPoolSize=5" }, "--dry-run")]
    [InlineData(new[] { "migrate", "--ConnectionStrings:Postgres=Host=db", "--dry-run" }, "--dry-run")]
    [InlineData(new[] { "migrate", "--json" }, "'--json'")]
    [InlineData(new[] { "migrate", "-p" }, "'-p'")]
    [InlineData(new[] { "migrate", "-k=v" }, "'-k=v'")]
    [InlineData(new[] { "migrate", "" }, "''")]
    [InlineData(new[] { "migrate", "--=value" }, "'--=value'")]
    [InlineData(new[] { "audit", "--plan" }, "'--plan'")]
    [InlineData(new[] { "audit", "--Json" }, "--Json")]
    [InlineData(new[] { "audit", "--json=true" }, "--json=true")]
    [InlineData(new[] { "audit", "--jsno" }, "--jsno")]
    public void ALineThatTheConfigurationWouldReadWrongIsRefusedBeforeItRuns(string[] args, string named)
    {
        var exception = Assert.Throws<ServiceDatabaseCommandLineException>(
            () => ServiceDatabaseCommandLine.Parse(GameServiceIdentity.Value, args));

        Assert.Contains(named, exception.Message, StringComparison.Ordinal);
        Assert.Contains($"{args[0]} did not run", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"Usage: Mmorpg.GameService {args[0]}", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", exception.Message, StringComparison.Ordinal);
    }

    // The service would start instead, and an operator who mutes somebody would not notice.
    [Theory]
    [InlineData("chat-mute 6f1c5f0e-6a0e-4a52-9b5e-1f1f0b0f9a11 60 spam", "command of DirectoryService")]
    [InlineData("chat-unmute 6f1c5f0e-6a0e-4a52-9b5e-1f1f0b0f9a11", "command of DirectoryService")]
    [InlineData("import", "GameService has no command 'import'. Commands: migrate [--plan], audit [--json]")]
    [InlineData("Migrate --plan", "GameService has no command 'Migrate'")]
    public void AWordThatNamesNoCommandIsRefused(string line, string expected)
    {
        var refused = Assert.Throws<ServiceDatabaseCommandLineException>(() => GameServiceCommandLine.Parse(line.Split(' ')));

        Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("--urls http://127.0.0.1:5020")]
    [InlineData("/Retention:BatchSize=5")]
    [InlineData("Retention:BatchSize=5")]
    [InlineData("--dev-items-list 6f1c5f0e-6a0e-4a52-9b5e-1f1f0b0f9a11")]
    public void ALineWithoutACommandStartsTheService(string line)
    {
        var args = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var (command, configuration) = GameServiceCommandLine.Parse(args);

        Assert.Null(command);
        Assert.Equal(args, configuration);
    }

    [PostgresIntegrationFact]
    public async Task APlanOnAFreshDatabaseListsEverythingAndAMigrateRunAppliesIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        var schema = context.Services.GetRequiredService<ServiceSchema>();

        var (planExit, plan, planError) = await RunAsync(context, ServiceDatabaseCommand.Plan);
        var tablesAfterPlan = await context.ExecuteScalarIntAsync(
            "select count(*) from information_schema.tables where table_schema = 'public';");
        var (migrateExit, migrate, migrateError) = await RunAsync(context, ServiceDatabaseCommand.Migrate);
        var (currentExit, current, _) = await RunAsync(context, ServiceDatabaseCommand.Plan);
        var (againExit, again, _) = await RunAsync(context, ServiceDatabaseCommand.Migrate);

        Assert.Equal(0, planExit);
        Assert.Empty(planError);
        Assert.Contains($"Pending migrations: {schema.Migrations.Count}", plan, StringComparison.Ordinal);
        Assert.All(schema.Migrations, migration => Assert.Contains(migration.Id, plan, StringComparison.Ordinal));
        Assert.Contains(
            $"Item catalog core: mirror revision {PostgresIntegrationTestContext.FixtureItemCatalogRevision}; the database holds none.",
            plan,
            StringComparison.Ordinal);
        Assert.Contains("Carry state: recompute every character", plan, StringComparison.Ordinal);
        Assert.Contains(
            $"Quest catalog core: mirror revision {PostgresIntegrationTestContext.FixtureQuestCatalogRevision}; the database holds none.",
            plan,
            StringComparison.Ordinal);
        Assert.Contains("Character looks: check every stored look", plan, StringComparison.Ordinal);
        Assert.Contains("Topology: add Shard local-shard-1 as configured.", plan, StringComparison.Ordinal);
        Assert.Contains("Shard Group: the database belongs to group-1 from now on.", plan, StringComparison.Ordinal);
        Assert.Contains("Run migrate without --plan to apply them.", plan, StringComparison.Ordinal);
        Assert.Equal(0, tablesAfterPlan);

        Assert.Equal(0, migrateExit);
        Assert.Empty(migrateError);
        Assert.Contains($"Applied migrations: {schema.Migrations.Count}", migrate, StringComparison.Ordinal);
        Assert.Contains("Item catalog core: mirrored revision", migrate, StringComparison.Ordinal);
        TestContext.Current.TestOutputHelper?.WriteLine(plan);
        TestContext.Current.TestOutputHelper?.WriteLine(migrate);
        Assert.EndsWith("The database is current." + Environment.NewLine, migrate, StringComparison.Ordinal);

        Assert.Equal(0, currentExit);
        Assert.Equal(
            "Pending migrations: none" + Environment.NewLine
            + "Pending seed changes: none" + Environment.NewLine
            + "The database is current; migrate would change nothing." + Environment.NewLine,
            current);
        Assert.Equal(0, againExit);
        Assert.StartsWith("Applied migrations: none" + Environment.NewLine + "Seed changes: none", again, StringComparison.Ordinal);
        await context.DatabaseInitializer.EnsureCurrentAsync(CancellationToken.None);
    }

    [PostgresIntegrationFact]
    public async Task AStartWithoutMigrationsRefusesAPendingMigrationAndNamesTheCommand()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var initializer = InitializerWith(context, NextMigration);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => initializer.EnsureCurrentAsync(CancellationToken.None));

        Assert.Contains("Database:RunMigrationsOnStartup is false", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Pending migrations: 1" + Environment.NewLine + "  " + NextMigration.Id, exception.Message, StringComparison.Ordinal);
        Assert.Contains("Pending seed changes: none", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Mmorpg.GameService migrate", exception.Message, StringComparison.Ordinal);
    }

    [PostgresIntegrationFact]
    public async Task AStartWithoutMigrationsRefusesAMirroredCatalogThatDiffersFromTheBundledOne()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var older = new string('a', 64);
        await context.ExecuteAsync($"update quest_catalogs set revision = '{older}' where catalog_id = 'core';");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.DatabaseInitializer.EnsureCurrentAsync(CancellationToken.None));

        Assert.Contains("Pending migrations: none", exception.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"Quest catalog core: mirror revision {PostgresIntegrationTestContext.FixtureQuestCatalogRevision}; the database holds {older}.",
            exception.Message,
            StringComparison.Ordinal);
    }

    // A newer release migrated the database and the older build is started against it, which a
    // rollback of the code does. The migrate command must not mirror the older catalogs over the
    // newer release's, so it and its plan refuse before they apply or seed anything.
    [PostgresIntegrationFact]
    public async Task ADatabaseThatANewerReleaseMigratedIsRefusedByMigrateAndItsPlan()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var older = new string('a', 64);
        await context.ExecuteAsync($"update quest_catalogs set revision = '{older}' where catalog_id = 'core';");
        await context.ExecuteAsync($"insert into schema_migrations (id) values ('{NewerRelease}');");
        var initializer = InitializerWith(context, NextMigration);

        var migrate = await RunAsync(initializer, ServiceDatabaseCommand.Migrate);
        var plan = await RunAsync(initializer, ServiceDatabaseCommand.Plan);

        Assert.Equal(1, migrate.ExitCode);
        Assert.Empty(migrate.Output);
        Assert.StartsWith("migrate failed: ", migrate.Error, StringComparison.Ordinal);
        Assert.Contains(NewerRelease, migrate.Error, StringComparison.Ordinal);
        Assert.Contains("newer than this build", migrate.Error, StringComparison.Ordinal);
        Assert.Equal(1, plan.ExitCode);
        Assert.Empty(plan.Output);
        Assert.StartsWith("migrate --plan failed: ", plan.Error, StringComparison.Ordinal);
        Assert.Contains(NewerRelease, plan.Error, StringComparison.Ordinal);
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from schema_migrations where id = '{NextMigration.Id}';"));
        Assert.Equal(
            older,
            await context.ExecuteScalarStringAsync("select revision from quest_catalogs where catalog_id = 'core';"));
    }

    // A connection string that names the database of DirectoryService. Its history has none of this
    // service's migrations, so it is not the database of a newer release either.
    [PostgresIntegrationFact]
    public async Task TheDatabaseOfAnotherServiceIsRefusedBeforeAnythingChanges()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        await context.ExecuteAsync(
            """
            create table schema_migrations (id text primary key, applied_at timestamptz not null default now());
            insert into schema_migrations (id) values ('202612260900_directory_baseline');
            """);

        var migrate = await RunAsync(context, ServiceDatabaseCommand.Migrate);
        var plan = await RunAsync(context, ServiceDatabaseCommand.Plan);
        var starts = new List<string>();
        foreach (var runsMigrations in new[] { true, false })
        {
            starts.Add((await Assert.ThrowsAsync<DatabaseOfAnotherServiceException>(
                () => context.DatabaseInitializer.PrepareForStartAsync(
                    runsMigrations, new RecordingLogger(), CancellationToken.None))).Message);
        }

        var auditError = new StringWriter();
        Assert.Equal(2, await ServiceDatabaseCommandLine.RunAsync(
            ServiceDatabaseCommand.Audit, context.Services, new StringWriter(), auditError, CancellationToken.None));
        Assert.Equal((1, "", 1, ""), (migrate.ExitCode, migrate.Output, plan.ExitCode, plan.Output));
        Assert.All([migrate.Error, plan.Error, auditError.ToString(), .. starts], refusal =>
        {
            Assert.Contains("ConnectionStrings:Postgres belongs to another service", refusal, StringComparison.Ordinal);
            Assert.Contains("GameService has none of them", refusal, StringComparison.Ordinal);
            Assert.DoesNotContain("Password", refusal, StringComparison.OrdinalIgnoreCase);
        });
        Assert.Equal(1, await context.ExecuteScalarIntAsync("select count(*) from pg_tables where schemaname = 'public';"));
        Assert.Equal(1, await context.ExecuteScalarIntAsync("select count(*) from schema_migrations;"));
    }

    // The legacy baseline adds local-shard-1 to every new database. The Shards of a new group are
    // those of its settings, so it reports none of another group.
    [PostgresIntegrationFact]
    public async Task ANewDatabaseHasOnlyTheShardsOfItsSettings()
    {
        await using var context = await PostgresIntegrationTestContext.CreateShardGroupAsync(
            configuration => configuration with
            {
                Placement = configuration.Placement with
                {
                    Topology = configuration.Placement.Topology with
                    {
                        Shards =
                        [
                            configuration.Placement.Topology.Shards.First() with { Id = "group-2-shard-1" }
                        ]
                    }
                }
            },
            isInitialized: false);
        await context.DatabaseInitializer.InitializeAsync(CancellationToken.None);

        Assert.Equal("group-2-shard-1", await context.ExecuteScalarStringAsync("select string_agg(id, ' ' order by id) from shards;"));
    }

    // Two groups whose connection strings were swapped. The database here is one migration behind, and
    // even that is not applied.
    [PostgresIntegrationFact]
    public async Task TheDatabaseOfAnotherShardGroupIsRefusedBeforeAnythingChanges()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await context.ExecuteAsync("update shard_group_identity set group_id = 'group-2';");
        await context.ExecuteAsync("update shards set display_name = 'Of group-2';");
        var initializer = InitializerWith(context, NextMigration);

        var migrate = await RunAsync(initializer, ServiceDatabaseCommand.Migrate);
        var plan = await RunAsync(initializer, ServiceDatabaseCommand.Plan);
        var refusals = new List<string> { migrate.Error, plan.Error };
        foreach (var runsMigrations in new[] { true, false })
        {
            refusals.Add((await Assert.ThrowsAsync<InvalidOperationException>(
                () => initializer.PrepareForStartAsync(
                    runsMigrations, new RecordingLogger(), CancellationToken.None))).Message);
        }

        Assert.Equal((1, "", 1, ""), (migrate.ExitCode, migrate.Output, plan.ExitCode, plan.Output));
        Assert.All(refusals, refusal => Assert.Contains(
            "belongs to the Shard Group group-2, and Directory:ShardGroupId is group-1", refusal, StringComparison.Ordinal));
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from shards where display_name <> 'Of group-2';"));
        Assert.Equal(0, await context.ExecuteScalarIntAsync(
            $"select count(*) from schema_migrations where id = '{NextMigration.Id}';"));
    }

    // Two releases migrate at once: the older build must not seed after the newer one finished.
    // A migrate-and-seed holds the operation lock, so the older build waits for the newer release
    // and then reads its ids, instead of deciding from a read it made before.
    [PostgresIntegrationFact]
    public async Task AMigrateThatWaitedForANewerReleaseSeesItsMigrationsAndRefuses()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var older = new string('a', 64);
        var runner = context.Services.GetRequiredService<DatabaseMigrationRunner>();
        var initializer = InitializerWith(context, NextMigration);

        Task<(int ExitCode, string Output, string Error)> migrate;
        await using (await runner.HoldOperationLockAsync(TestContext.Current.CancellationToken))
        {
            // The newer release is in the middle of its migrate-and-seed.
            migrate = Task.Run(() => RunAsync(initializer, ServiceDatabaseCommand.Migrate), TestContext.Current.CancellationToken);
            await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);
            Assert.False(migrate.IsCompleted, "The older build's migrate waits while another migrate-and-seed runs.");
            await context.ExecuteAsync($"update quest_catalogs set revision = '{older}' where catalog_id = 'core';");
            await context.ExecuteAsync($"insert into schema_migrations (id) values ('{NewerRelease}');");
        }

        var result = await migrate;

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(NewerRelease, result.Error, StringComparison.Ordinal);
        Assert.Contains("newer than this build", result.Error, StringComparison.Ordinal);
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from schema_migrations where id = '{NextMigration.Id}';"));
        Assert.Equal(
            older,
            await context.ExecuteScalarStringAsync("select revision from quest_catalogs where catalog_id = 'core';"));
    }

    // The expand rule promises that the version before runs on the next schema, so a start without
    // migrations goes on while nothing else is pending, and says so once.
    [PostgresIntegrationFact]
    public async Task AStartWithoutMigrationsRunsOnADatabaseThatANewerReleaseMigratedAndWarnsOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await context.ExecuteAsync($"insert into schema_migrations (id) values ('{NewerRelease}');");
        var logger = new RecordingLogger();

        var unknown = await context.DatabaseInitializer.EnsureCurrentAsync(CancellationToken.None);
        await context.DatabaseInitializer.PrepareForStartAsync(false, logger, CancellationToken.None);

        Assert.Equal([NewerRelease], unknown);
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains(NewerRelease, warning, StringComparison.Ordinal);
        Assert.Contains("newer than this build", warning, StringComparison.Ordinal);
    }

    // The Development convenience keeps its behavior on such a database, where a developer
    // switches branches: it migrates and seeds as before, and logs the same warning.
    [PostgresIntegrationFact]
    public async Task AStartWithMigrationsStillMigratesADatabaseThatANewerReleaseMigratedAndWarnsOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await context.ExecuteAsync($"insert into schema_migrations (id) values ('{NewerRelease}');");
        var initializer = InitializerWith(context, NextMigration);
        var logger = new RecordingLogger();

        await initializer.PrepareForStartAsync(true, logger, CancellationToken.None);

        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from schema_migrations where id = '{NextMigration.Id}';"));
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains(NewerRelease, warning, StringComparison.Ordinal);
    }

    [PostgresIntegrationFact]
    public async Task ACurrentDatabaseStartsWithoutAWarning()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var logger = new RecordingLogger();

        await context.DatabaseInitializer.PrepareForStartAsync(false, logger, CancellationToken.None);
        await context.DatabaseInitializer.PrepareForStartAsync(true, logger, CancellationToken.None);

        Assert.Empty(logger.Warnings);
    }

    // When such a database also has a pending migration or a seed difference, the start refuses,
    // and the migrate command that the usual message advises would refuse it too.
    [PostgresIntegrationFact]
    public async Task AStartThatRefusesADatabaseThatANewerReleaseMigratedDoesNotAdviseMigrate()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await context.ExecuteAsync($"insert into schema_migrations (id) values ('{NewerRelease}');");
        var older = new string('a', 64);

        var pending = await Assert.ThrowsAsync<InvalidOperationException>(
            () => InitializerWith(context, NextMigration).EnsureCurrentAsync(CancellationToken.None));
        await context.ExecuteAsync($"update quest_catalogs set revision = '{older}' where catalog_id = 'core';");
        var seedDifference = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.DatabaseInitializer.EnsureCurrentAsync(CancellationToken.None));

        Assert.Contains("Pending migrations: 1" + Environment.NewLine + "  " + NextMigration.Id, pending.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"Quest catalog core: mirror revision {PostgresIntegrationTestContext.FixtureQuestCatalogRevision}; the database holds {older}.",
            seedDifference.Message,
            StringComparison.Ordinal);
        foreach (var message in new[] { pending.Message, seedDifference.Message })
        {
            Assert.Contains("newer than this build", message, StringComparison.Ordinal);
            Assert.Contains(NewerRelease, message, StringComparison.Ordinal);
            Assert.DoesNotContain("Run the migrate command", message, StringComparison.Ordinal);
            Assert.DoesNotContain("Mmorpg.GameService migrate", message, StringComparison.Ordinal);
            Assert.DoesNotContain("migrate --plan", message, StringComparison.Ordinal);
        }
    }

    // The audit checks this build's schema and catalog against the data, so it does not judge a
    // database that a newer release migrated.
    [PostgresIntegrationFact]
    public async Task TheAuditDoesNotJudgeADatabaseThatANewerReleaseMigrated()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await context.ExecuteAsync($"insert into schema_migrations (id) values ('{NewerRelease}');");
        var output = new StringWriter();
        var error = new StringWriter();

        var exitCode = await ServiceDatabaseCommandLine.RunAsync(
            ServiceDatabaseCommand.Audit,
            context.Services,
            output,
            error,
            CancellationToken.None);

        Assert.Equal(2, exitCode);
        Assert.Contains("audit failed: ", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("newer than this build", error.ToString(), StringComparison.Ordinal);
        Assert.Contains(NewerRelease, error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("VIOLATED", output.ToString(), StringComparison.Ordinal);
    }

    [PostgresIntegrationFact]
    public async Task AFailedMigrationPrintsTheFailureAndExitsWithOne()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var broken = new DatabaseMigration("209912310000_broken", "alter table no_such_table add column x integer;");
        var output = new StringWriter();
        var error = new StringWriter();

        var exitCode = await ServiceDatabaseCommandLine.RunAsync(
            ServiceDatabaseCommand.Migrate,
            InitializerWith(context, broken),
            output,
            error,
            CancellationToken.None);

        Assert.Equal(1, exitCode);
        Assert.Empty(output.ToString());
        Assert.StartsWith("migrate failed: 42P01", error.ToString(), StringComparison.Ordinal);
        Assert.Equal([broken.Id], (await InitializerWith(context, broken).PlanAsync(CancellationToken.None)).Migrations);
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        PostgresIntegrationTestContext context,
        ServiceDatabaseCommand command)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exitCode = await ServiceDatabaseCommandLine.RunAsync(
            command,
            context.DatabaseInitializer,
            output,
            error,
            CancellationToken.None);
        return (exitCode, output.ToString(), error.ToString());
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        ServiceDatabaseInitializer initializer,
        ServiceDatabaseCommand command)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exitCode = await ServiceDatabaseCommandLine.RunAsync(
            command,
            initializer,
            output,
            error,
            CancellationToken.None);
        return (exitCode, output.ToString(), error.ToString());
    }

    // The production schema and seeders with one migration of a later release.
    private static ServiceDatabaseInitializer InitializerWith(
        PostgresIntegrationTestContext context,
        DatabaseMigration migration)
    {
        var schema = ServiceSchema.Create(
            GameServiceIdentity.Value,
            GameServiceSchema.FrozenHistory,
            GameServiceComposition.HostMigrations,
            [.. GameServiceComposition.CreateModules(context.GameServiceConfiguration), new TestModule(migration)]);
        return new ServiceDatabaseInitializer(
            schema,
            context.Services.GetRequiredService<DatabaseMigrationRunner>(),
            context.Services.GetServices<IDatabaseOwnerCheck>(),
            context.Services.GetServices<IDatabaseSeeder>(),
            context.Services.GetServices<IRunningCatalogCheck>(),
            context.Services.GetRequiredService<ServicePeers>(),
            context.GameServiceConfiguration.Platform);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class TestModule(DatabaseMigration migration) : IGameServiceModule
    {
        public string Name => "Test";

        public IReadOnlyList<DatabaseMigration> Migrations { get; } = [migration];

        public IReadOnlyList<string> MeterNames { get; } = [];

        public void AddServices(IServiceCollection services)
        {
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
        }
    }
}
