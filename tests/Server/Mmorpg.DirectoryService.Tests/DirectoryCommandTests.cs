using Mmorpg.DirectoryService.Commands;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.DirectoryService.Tests;

public sealed class DirectoryCommandTests
{
    private const string Character = "0f7b0a0e-3f0c-4a53-9d0e-6a1b8a1c2d01";
    private const string Source = "0f7b0a0e-3f0c-4a53-9d0e-6a1b8a1c2d02";

    [Theory]
    [InlineData("migrate")]
    [InlineData("migrate --plan")]
    [InlineData("import")]
    [InlineData("import --plan")]
    [InlineData("import --keep-directory")]
    [InlineData("opening-check")]
    [InlineData("opening-check --audit")]
    [InlineData("close directory")]
    [InlineData("close directory group-1")]
    [InlineData("holds")]
    [InlineData($"release-character {Character} {Source} checked")]
    [InlineData("empty-group group-2 group-1 group-3")]
    [InlineData("keep-group group-2")]
    [InlineData("remove-group group-2")]
    [InlineData($"chat-mute {Character} 60 spam")]
    [InlineData($"chat-unmute {Character}")]
    public void ACommandIsKnownByItsFirstWord(string line)
    {
        var args = line.Split(' ');

        var (command, configurationArguments) = DirectoryCommandLine.Parse(args);

        Assert.Equal(args[0], command!.Verb);
        Assert.Empty(configurationArguments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("--AllowedHosts=localhost")]
    [InlineData("--urls http://127.0.0.1:5000")]
    [InlineData("/urls http://127.0.0.1:5000")]
    [InlineData("urls=http://127.0.0.1:5000")]
    [InlineData("--Audit:Enabled=false")]
    [InlineData("--Audit:Enabled false --urls http://127.0.0.1:5000")]
    [InlineData("--environment audit")]
    [InlineData("/environment close")]
    public void SettingsStartTheService(string line)
    {
        var args = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var (command, configurationArguments) = DirectoryCommandLine.Parse(args);

        Assert.Null(command);
        Assert.Equal(args, configurationArguments);
    }

    [Theory]
    [InlineData("migrate --now", "migrate")]
    [InlineData("import --now", "import [--plan | --keep-directory]")]
    [InlineData("import Host=db;Password=hidden-word", "import [--plan | --keep-directory]")]
    [InlineData("import --plan --plan", "import [--plan | --keep-directory]")]
    [InlineData("opening-check --fix", "opening-check [--audit]")]
    [InlineData("opening-check --audit group-1", "opening-check [--audit]")]
    [InlineData("close", "close <name>...")]
    [InlineData("holds all", "holds")]
    [InlineData("release-character", "release-character <character-id> <source-id> <note>")]
    [InlineData($"release-character {Character} {Source}", "release-character <character-id> <source-id> <note>")]
    [InlineData($"release-character hero {Source} checked", "release-character <character-id> <source-id> <note>")]
    [InlineData($"release-character {Character} move checked", "release-character <character-id> <source-id> <note>")]
    [InlineData($"release-character {Character} {Source} checked twice", "release-character <character-id> <source-id> <note>")]
    [InlineData("empty-group group-2", "empty-group <group-id> <target-group-id>...")]
    [InlineData("keep-group", "keep-group <group-id>")]
    [InlineData("remove-group group-1 group-2", "remove-group <group-id>")]
    [InlineData("audit", "opening-check [--audit]")]
    [InlineData("imprt --plan", "import [--plan | --keep-directory]")]
    public void AnyOtherLineIsRefusedWithItsUsage(string line, string usage)
    {
        var refusal = Assert.Throws<DirectoryCommandLineException>(() => DirectoryCommandLine.Parse(line.Split(' ')));

        Assert.Contains(usage, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden-word", refusal.Message, StringComparison.Ordinal);
    }

    // The service would start with these, and open or migrate what somebody wanted to close or see.
    [Theory]
    [InlineData("--close directory", "close")]
    [InlineData("--plan import", "plan")]
    [InlineData("-opening-check", "opening-check")]
    [InlineData("/holds", "holds")]
    [InlineData("--Migrate=true", "Migrate")]
    [InlineData("audit=hidden-word", "audit")]
    [InlineData("--urls http://127.0.0.1:5000 --import", "import")]
    [InlineData("--urls=http://127.0.0.1:5000 close directory", "close")]
    [InlineData("-x chat-mute", "chat-mute")]
    [InlineData("---release-character", "release-character")]
    [InlineData("--chat-unmute", "chat-unmute")]
    public void ACommandThatIsWrittenLikeASettingIsRefused(string line, string word)
    {
        var refusal = Assert.Throws<DirectoryCommandLineException>(() => DirectoryCommandLine.Parse(line.Split(' ')));

        Assert.StartsWith($"'{word}' is no setting.", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("close <name>...", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden-word", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ANoteOfOnlySpaceIsNoNote()
    {
        Assert.Throws<DirectoryCommandLineException>(
            () => DirectoryCommandLine.Parse(["release-character", Character, Source, " "]));
    }

    [PostgresIntegrationFact]
    public async Task MigrateMakesTheDatabaseAndItsPlanChangesNothing()
    {
        await using var directory = await DirectoryTestService.CreateAsync(template: PostgresTestTemplate.Empty);
        const string tables = "select count(*)::text from pg_tables where schemaname = 'public';";

        var plan = await directory.RunAsync("migrate", "--plan");
        Assert.Equal("0", await directory.DataSource.ReadTextAsync(tables));
        var migrate = await directory.RunAsync("migrate");

        Assert.Equal((0, 0), (plan.ExitCode, migrate.ExitCode));
        Assert.Contains("202612260900_directory_baseline", plan.Output, StringComparison.Ordinal);
        Assert.Contains("202612260910_directory_imports", plan.Output, StringComparison.Ordinal);
        Assert.NotEqual("0", await directory.DataSource.ReadTextAsync(tables));
        Assert.Equal(0, (await directory.RunAsync("holds")).ExitCode);
    }

    // A connection string that names the game's database. A start with migrations would fill it with
    // the directory's tables.
    [PostgresIntegrationFact]
    public async Task TheDatabaseOfAGameIsRefusedBeforeAnythingChanges()
    {
        await using var game = await PostgresIntegrationTestContext.CreateShardGroupAsync();
        const string state = """
            select string_agg(relname::text, ',' order by oid)
                || (select string_agg(id || applied_at, ',' order by id) from schema_migrations)
            from pg_class;
            """;
        var before = await game.DataSource.ReadTextAsync(state);

        foreach (var runsMigrations in new[] { "true", "false" })
        {
            await using var directory = await DirectoryTestService.CreateAsync(new()
            {
                ["ConnectionStrings:Directory"] = game.ConnectionString,
                ["Database:RunMigrationsOnStartup"] = runsMigrations
            });
            var start = await Assert.ThrowsAsync<DatabaseOfAnotherServiceException>(directory.StartAsync);
            List<string> refusals = [start.Message];
            foreach (var line in new[] { "migrate", "migrate --plan", "holds", "close directory" })
            {
                var (exitCode, output, error) = await directory.RunAsync(line.Split(' '));
                Assert.Equal((1, ""), (exitCode, output));
                refusals.Add(error);
            }

            Assert.All(refusals, refusal =>
            {
                Assert.Contains("ConnectionStrings:Directory belongs to another service", refusal, StringComparison.Ordinal);
                Assert.DoesNotContain("Password", refusal, StringComparison.OrdinalIgnoreCase);
            });
        }

        Assert.Equal(before, await game.DataSource.ReadTextAsync(state));
    }

    [PostgresIntegrationFact]
    public async Task NoOtherCommandMigrates()
    {
        await using var directory = await DirectoryTestService.CreateAsync(
            template: PostgresTestTemplate.Empty, importsItself: true);
        string[] lines =
        [
            "import",
            "import --plan",
            "import --keep-directory",
            "opening-check",
            "opening-check --audit",
            "close directory",
            "holds",
            "empty-group group-1 group-1",
            "keep-group group-1",
            "remove-group group-2",
            $"release-character {Character} {Source} checked",
            $"chat-mute {Character} 60 spam",
            $"chat-unmute {Character}"
        ];

        foreach (var line in lines.Select(line => line.Split(' ')))
        {
            var (exitCode, output, error) = await directory.RunAsync(line);

            Assert.Equal((1, ""), (exitCode, output));
            Assert.StartsWith(
                $"{line[0]} did not run: the directory's database is not current. Run the migrate command",
                error,
                StringComparison.Ordinal);
            Assert.Contains("202612260900_directory_baseline", error, StringComparison.Ordinal);
        }

        Assert.Equal("0", await directory.DataSource.ReadTextAsync(
            "select count(*)::text from pg_tables where schemaname = 'public';"));
    }

    // Neither needs an answer of the database, and this one gives none.
    [Theory]
    [InlineData("import", "Import__GameDatabase")]
    [InlineData("close directory group-3", "'group-3'")]
    [InlineData("close Directory", "'Directory'")]
    public async Task WhatTheConfigurationDoesNotKnowIsRefusedBeforeTheDatabaseIsAsked(string line, string expected)
    {
        await using var application = DirectoryTestService.Build(DirectoryTestService.Settings());
        await using var output = new StringWriter();
        await using var error = new StringWriter();

        var exitCode = await DirectoryCommandLine.RunAsync(
            DirectoryCommandLine.Parse(line.Split(' ')).Command!,
            application.Services,
            output,
            error,
            TestContext.Current.CancellationToken);

        Assert.Equal((1, ""), (exitCode, output.ToString()));
        Assert.Contains(expected, error.ToString(), StringComparison.Ordinal);
        Assert.Contains("Usage: Mmorpg.DirectoryService ", error.ToString(), StringComparison.Ordinal);
    }

    // The import writes that every character lives in the first group.
    [Fact]
    public async Task AnImportNeedsTheGroupThatTheCharactersLiveIn()
    {
        var settings = DirectoryTestService.Settings();
        foreach (var key in settings.Keys.Where(key => key.Contains("group-1", StringComparison.Ordinal)).ToArray())
        {
            settings.Remove(key);
        }

        DirectoryTestService.AddShardGroup(settings, "group-2", "http://127.0.0.1:1");
        settings["Import:GameDatabase"] = "Host=127.0.0.1;Port=1;Database=game;Username=game;Password=a-real-postgres-secret";
        await using var application = DirectoryTestService.Build(settings);
        await using var error = new StringWriter();

        var exitCode = await DirectoryCommandLine.RunAsync(
            DirectoryCommandLine.Parse(["import"]).Command!,
            application.Services,
            TextWriter.Null,
            error,
            TestContext.Current.CancellationToken);

        Assert.Equal(1, exitCode);
        Assert.Contains("get their home in group-1", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADatabaseThatDoesNotAnswerIsAFailureWithoutItsSecret()
    {
        await using var application = DirectoryTestService.Build(DirectoryTestService.Settings());
        await using var output = new StringWriter();
        await using var error = new StringWriter();

        var exitCode = await DirectoryCommandLine.RunAsync(
            DirectoryCommandLine.Parse(["holds"]).Command!,
            application.Services,
            output,
            error,
            TestContext.Current.CancellationToken);

        Assert.Equal(1, exitCode);
        Assert.StartsWith("holds failed: ", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("a-real-postgres-secret", error.ToString(), StringComparison.Ordinal);
    }

    // The restore of the directory: closed first, then checked with its group over the real calls.
    [PostgresIntegrationFact]
    public async Task AClosedDirectoryOpensWhenItsGroupAnswersTheCheck()
    {
        await using var group = await TestShardGroup.StartAsync();
        await using var directory = await DirectoryTestService.CreateAsync(group.DirectorySettings);
        await directory.StartAsync();
        await group.ReportToAsync(directory);
        const string closed = "select coalesce(string_agg(name, ' ' order by name), '') from closed_databases;";

        var close = await directory.RunAsync("close", "directory", "group-1", "directory");
        Assert.Equal((0, "directory group-1"), (close.ExitCode, await directory.DataSource.ReadTextAsync(closed)));
        Assert.Contains("directory, group-1", close.Output, StringComparison.Ordinal);
        var audit = await directory.RunAsync("opening-check", "--audit");
        Assert.Equal((0, "directory group-1"), (audit.ExitCode, await directory.DataSource.ReadTextAsync(closed)));
        var open = await directory.RunAsync("opening-check");

        Assert.Equal((0, "", ""), (open.ExitCode, open.Error, await directory.DataSource.ReadTextAsync(closed)));
        Assert.Contains("The databases are open.", open.Output, StringComparison.Ordinal);
    }

    [PostgresIntegrationFact]
    public async Task AGroupIsEmptiedOnlyIntoGroupsOfTheSettings()
    {
        await using var group = await TestShardGroup.StartAsync();
        await using var directory = await DirectoryTestService.CreateAsync(group.DirectorySettings);
        const string retiring = "select count(*)::text from retiring_shard_groups;";

        foreach (var line in new[] { "empty-group group-9 group-1", "empty-group group-1 group-9", "keep-group group-9" })
        {
            var refused = await directory.RunAsync(line.Split(' '));
            Assert.Equal((1, ""), (refused.ExitCode, refused.Output));
            Assert.Contains("The settings have no Shard Group 'group-9'.", refused.Error, StringComparison.Ordinal);
        }

        var itself = await directory.RunAsync("empty-group", "group-1", "group-1");
        Assert.Equal((1, "0"), (itself.ExitCode, await directory.DataSource.ReadTextAsync(retiring)));
        Assert.Contains("empty-group did nothing: ", itself.Error, StringComparison.Ordinal);
        Assert.Equal(1, (await directory.RunAsync("keep-group", "group-1")).ExitCode);
        Assert.Equal(1, (await directory.RunAsync("remove-group", "group-1")).ExitCode);

        await directory.DataSource.ExecuteAsync(
            """
            insert into retiring_shard_groups (group_id, retiring_since)
            values ('group-1', now()), ('group-9', now() - interval '30 days');
            """);
        Assert.Equal(0, (await directory.RunAsync("keep-group", "group-1")).ExitCode);
        var removed = await directory.RunAsync("remove-group", "group-9");
        Assert.Equal((0, "0"), (removed.ExitCode, await directory.DataSource.ReadTextAsync(retiring)));
        Assert.Contains("has forgotten group-9", removed.Output, StringComparison.Ordinal);
    }

    [PostgresIntegrationFact]
    public async Task ADirectoryStaysClosedWhileItsGroupDoesNotAnswer()
    {
        await using var directory = await DirectoryTestService.CreateAsync();
        Assert.Equal(0, (await directory.RunAsync("close", "directory")).ExitCode);

        var check = await directory.RunAsync("opening-check");
        var audit = await directory.RunAsync("opening-check", "--audit");

        Assert.Equal((1, 1), (check.ExitCode, audit.ExitCode));
        Assert.Contains("did not answer", check.Output, StringComparison.Ordinal);
        Assert.Contains("The databases stay closed.", check.Output, StringComparison.Ordinal);
        Assert.Contains("Findings: ", audit.Output, StringComparison.Ordinal);
        Assert.Equal("directory", await directory.DataSource.ReadTextAsync("select name from closed_databases;"));
    }

    // Everything that names a Shard Group in the directory's database, with one that the settings lack.
    // The group that they have answers, so nothing else keeps the databases closed.
    [PostgresIntegrationFact]
    public async Task AGroupThatTheSettingsLackStopsTheCheckBeforeItDoesAnything()
    {
        await using var group = await TestShardGroup.StartAsync();
        await using var directory = await DirectoryTestService.CreateAsync(group.DirectorySettings);
        await directory.StartAsync();
        await group.ReportToAsync(directory);
        await directory.DataSource.ExecuteAsync(
            $"""
            insert into accounts (id, email, normalized_email, username, normalized_username, password_hash)
            values ('{Source}', 'a', 'a', 'a', 'a', 'a');
            """);
        const string character = $"""
            insert into account_characters (id, account_id, name, normalized_name, home_group, home_number)
            values ('{Character}', '{Source}', 'Hero', 'HERO',
            """;
        (string Names, string Setup)[] cases =
        [
            ("group-2", "insert into closed_databases (name) values ('group-2');"),
            ("group-2", $"{character} 'group-2', 1);"),
            ("group-2", $"{character} null, 0); insert into character_moves (id, character_id, from_number, to_group, to_number) values (gen_random_uuid(), '{Character}', 0, 'group-2', 1);"),
            ("group-2", $"{character} null, 0); insert into character_moves (id, character_id, from_group, from_number, to_group, to_number) values (gen_random_uuid(), '{Character}', 'group-2', 1, 'group-1', 2);"),
            ("group-2", $"{character} null, 0); insert into account_plays (id, account_id, character_id, group_id, shard_id, attempt) values (gen_random_uuid(), '{Source}', '{Character}', 'group-2', 'another-shard', 1);"),
            ("group-2 group-3", "insert into shard_group_contacts (group_id, heard_at) values ('group-3', now()), ('group-2', now());")
        ];

        foreach (var (names, setup) in cases)
        {
            await directory.DataSource.ExecuteAsync(
                "delete from account_characters; delete from closed_databases; delete from shard_group_contacts where group_id <> 'group-1';"
                + "insert into closed_databases (name) values ('directory');" + setup);
            var before = await ReadAsync(directory);

            var audit = await directory.RunAsync("opening-check", "--audit");
            var check = await directory.RunAsync("opening-check");

            Assert.Equal((1, 1, ""), (audit.ExitCode, check.ExitCode, check.Error));
            var expected = string.Concat(names.Split(' ').Select(name =>
                $"The directory's database names the Shard Group {name}, and the settings of this service do not, so nothing was checked."
                    + Environment.NewLine));
            Assert.Equal(expected + $"Findings: {names.Split(' ').Length}" + Environment.NewLine, audit.Output);
            Assert.StartsWith(expected + "The databases stay closed.", check.Output, StringComparison.Ordinal);
            Assert.Equal(before, await ReadAsync(directory));
            Assert.Equal("0", await directory.DataSource.ReadTextAsync("select count(*)::text from character_holds;"));
        }
    }

    private static Task<string[]> ReadAsync(DirectoryTestService directory)
    {
        return directory.DataSource.ReadTextsAsync(
            """
            select 'closed ' || closed::text from closed_databases closed
            union all select 'character ' || entry::text from account_characters entry
            union all select 'move ' || move::text from character_moves move
            union all select 'play ' || play::text from account_plays play
            order by 1;
            """);
    }

    [PostgresIntegrationFact]
    public async Task AHeldCharacterIsListedUntilItIsReleased()
    {
        await using var directory = await DirectoryTestService.CreateAsync();
        const string unknown = "0f7b0a0e-3f0c-4a53-9d0e-6a1b8a1c2d03";
        await directory.DataSource.ExecuteAsync(
            $$"""
            insert into accounts (id, email, normalized_email, username, normalized_username, password_hash)
            values ('{{Source}}', 'a', 'a', 'a', 'a', 'a');
            insert into account_characters (id, account_id, name, normalized_name, home_number)
            values ('{{Character}}', '{{Source}}', 'Held Hero', 'HELD HERO', 0);
            insert into character_holds (character_id, source_id, reason, details, normalized_name, held_at)
            values ('{{Character}}', '{{Source}}', 'amounts_differ', '{"currency": 7}', null, now()),
                   ('{{unknown}}', '{{Source}}', 'character_unknown', '{}', 'LOST HERO', now() + interval '1 second');
            """);

        var before = await directory.RunAsync("holds");
        var release = await directory.RunAsync("release-character", Character, Source, "given back by hand");
        var again = await directory.RunAsync("release-character", Character, Source, "given back by hand");
        var after = await directory.RunAsync("holds");

        Assert.Equal(
            $$"""
            {{Character}}	Held Hero	amounts_differ	{{Source}}	{"currency": 7}
            {{unknown}}	LOST HERO	character_unknown	{{Source}}	{}

            """.ReplaceLineEndings(),
            before.Output);
        Assert.Equal((0, 1, 0), (release.ExitCode, again.ExitCode, after.ExitCode));
        Assert.Contains("has no hold", again.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(Character, after.Output, StringComparison.Ordinal);
        Assert.Equal("given back by hand", await directory.DataSource.ReadTextAsync(
            $"select release_note from character_holds where character_id = '{Character}';"));
    }

    [PostgresIntegrationFact]
    public async Task ChatIsMutedAndUnmuted()
    {
        await using var directory = await DirectoryTestService.CreateAsync();
        await directory.DataSource.ExecuteAsync(
            $"""
            insert into accounts (id, email, normalized_email, username, normalized_username, password_hash)
            values ('{Source}', 'a', 'a', 'a', 'a', 'a');
            """);
        const string reason = "select coalesce(chat_mute_reason, 'none') from accounts;";

        Assert.Equal(1, (await directory.RunAsync("chat-mute", Source)).ExitCode);
        Assert.Equal(1, (await directory.RunAsync("chat-mute", Character, "60", "spam")).ExitCode);
        Assert.Equal("none", await directory.DataSource.ReadTextAsync(reason));
        Assert.Equal(0, (await directory.RunAsync("chat-mute", Source, "60", "spam")).ExitCode);
        Assert.Equal("spam", await directory.DataSource.ReadTextAsync(reason));
        Assert.Equal(0, (await directory.RunAsync("chat-unmute", Source)).ExitCode);
        Assert.Equal("none", await directory.DataSource.ReadTextAsync(reason));
    }
}
