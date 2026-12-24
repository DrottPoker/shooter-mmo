using Mmorpg.DirectoryService.Commands;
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
    [InlineData("opening-check")]
    [InlineData("opening-check --audit")]
    [InlineData("close directory")]
    [InlineData("close directory group-1")]
    [InlineData("holds")]
    [InlineData($"release-character {Character} {Source} checked")]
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
    public void SettingsStartTheService(string line)
    {
        var args = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var (command, configurationArguments) = DirectoryCommandLine.Parse(args);

        Assert.Null(command);
        Assert.Equal(args, configurationArguments);
    }

    [Theory]
    [InlineData("migrate --now", "migrate")]
    [InlineData("import --now", "import [--plan]")]
    [InlineData("import Host=db;Password=hidden-word", "import [--plan]")]
    [InlineData("import --plan --plan", "import [--plan]")]
    [InlineData("opening-check --fix", "opening-check [--audit]")]
    [InlineData("opening-check --audit group-1", "opening-check [--audit]")]
    [InlineData("close", "close <name>...")]
    [InlineData("holds all", "holds")]
    [InlineData("release-character", "release-character <character-id> <source-id> <note>")]
    [InlineData($"release-character {Character} {Source}", "release-character <character-id> <source-id> <note>")]
    [InlineData($"release-character hero {Source} checked", "release-character <character-id> <source-id> <note>")]
    [InlineData($"release-character {Character} move checked", "release-character <character-id> <source-id> <note>")]
    [InlineData($"release-character {Character} {Source} checked twice", "release-character <character-id> <source-id> <note>")]
    [InlineData("audit", "opening-check [--audit]")]
    [InlineData("imprt --plan", "import [--plan]")]
    public void AnyOtherLineIsRefusedWithItsUsage(string line, string usage)
    {
        var refusal = Assert.Throws<DirectoryCommandLineException>(() => DirectoryCommandLine.Parse(line.Split(' ')));

        Assert.Contains(usage, refusal.Message, StringComparison.Ordinal);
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

    [PostgresIntegrationFact]
    public async Task NoOtherCommandMigrates()
    {
        await using var directory = await DirectoryTestService.CreateAsync(
            template: PostgresTestTemplate.Empty, importsItself: true);
        string[] lines =
        [
            "import",
            "import --plan",
            "opening-check",
            "opening-check --audit",
            "close directory",
            "holds",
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
