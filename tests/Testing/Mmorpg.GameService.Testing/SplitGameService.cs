using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Accounts.Plays;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Testing;

// The directory and two Shard Groups with a database each, as docs/SCALING_DESIGN.md plans them.
// Each database has only the tables of its side, so a statement that crosses the seam fails. Every
// call between the sides goes over a ServiceLine and then over HTTP to a SplitServiceHost, with the
// routes, the clients and the credentials of the live game. Background services do not run, so a test decides when each side does its rounds.
internal sealed class SplitGameService : IAsyncDisposable
{
    // The tables of the directory. DirectorySeamTests compares them with the owners of the tables.
    public static readonly string[] DirectoryTables =
    [
        "account_character_previews",
        "account_characters",
        "account_notes",
        "account_plays",
        "account_sessions",
        "accounts",
        "character_holds",
        "character_moves",
        "closed_databases",
        "shard_group_contacts",
        "shard_group_reports",
        "social_account_changes",
        "social_block_filters",
        "social_tickets"
    ];

    // The functions that write to the other side for GameService from before the directory. No such
    // process can run on separate databases.
    private const string DropCrossingFunctions = """
        drop function register_account_character() cascade;
        drop function use_up_tickets_with_login() cascade;
        drop function use_up_ticket_of_ended_login() cascade;
        """;

    private static readonly PostgresTestTemplate DirectoryTemplate = new(
        "directory",
        connectionString => InitializeSideAsync(connectionString, keepDirectory: true));

    private static readonly PostgresTestTemplate GroupTemplate = new(
        "shardgroup",
        connectionString => InitializeSideAsync(connectionString, keepDirectory: false));

    private readonly SplitServiceHost directoryHost;

    private SplitGameService(
        PostgresIntegrationTestContext directory,
        SplitServiceHost directoryHost,
        SplitShardGroup first,
        SplitShardGroup second)
    {
        this.directoryHost = directoryHost;
        Directory = directory;
        First = first;
        Second = second;
    }

    public PostgresIntegrationTestContext Directory { get; }

    public SplitShardGroup First { get; }

    public SplitShardGroup Second { get; }

    public IReadOnlyList<SplitShardGroup> Groups => [First, Second];

    public AccountPlays Plays => Directory.Services.GetRequiredService<AccountPlays>();

    public CharacterMoves Moves => Directory.Services.GetRequiredService<CharacterMoves>();

    public ClosedDatabases Databases => Directory.Services.GetRequiredService<ClosedDatabases>();

    public CharacterHolds Holds => Directory.Services.GetRequiredService<CharacterHolds>();

    public OpeningCheck Opening => Directory.Services.GetRequiredService<OpeningCheck>();

    public ShardGroups Shards => Directory.Services.GetRequiredService<ShardGroups>();

    // With one connection each side has a pool of one, and a call over a line fails when its caller
    // holds that connection meanwhile.
    public static async Task<SplitGameService> CreateAsync(bool withOneConnection = false)
    {
        PostgresIntegrationTestContext? directory = null;
        SplitServiceHost? directoryHost = null;
        var groups = new List<SplitShardGroup>();
        try
        {
            foreach (var (groupId, shardId) in new[] { (ShardGroups.First, "first-shard-1"), ("group-2", "second-shard-1") })
            {
                var toDirectory = new ServiceLine(DirectoryClient.Unavailable);
                DirectoryClient? client = null;
                DirectoryClient ToDirectory() => client ??= directoryHost!.CreateDirectoryClient(groupId);
                var context = await PostgresIntegrationTestContext.CreateAsync(
                    GroupTemplate,
                    configuration => configuration with
                    {
                        Placement = configuration.Placement with { ShardGroupId = groupId }
                    },
                    services =>
                    {
                        Connect<IAccountDirectory>(services, toDirectory, ToDirectory);
                        Connect<IDirectoryNotes>(services, toDirectory, ToDirectory);
                        Connect<IDirectoryPlays>(services, toDirectory, ToDirectory);
                        Connect<IDirectoryShards>(services, toDirectory, ToDirectory);
                        Connect<IAccountLogins>(services, toDirectory, ToDirectory);
                    },
                    withOneConnection);
                groups.Add(new SplitShardGroup(
                    groupId,
                    shardId,
                    context,
                    await SplitServiceHost.StartGroupAsync(groupId, context.Services),
                    new ServiceLine(GroupClient.Unavailable),
                    toDirectory));
                await context.AddShardAsync(shardId);
            }

            directory = await PostgresIntegrationTestContext.CreateAsync(
                DirectoryTemplate,
                configuration => configuration,
                services => services.Replace(ServiceDescriptor.Singleton(new ShardGroups(
                    groups.Select(group => group.AsSeenByTheDirectory()).ToArray()))),
                withOneConnection);
            directoryHost = await SplitServiceHost.StartDirectoryAsync(
                groups.Select(group => group.Id).ToArray(), directory.Services);
            if (withOneConnection)
            {
                foreach (var group in groups)
                {
                    group.FromDirectory.OnTheWay = _ => directory.ExecuteAsync("select 1;");
                    group.ToDirectory.OnTheWay = _ => group.Context.ExecuteAsync("select 1;");
                }
            }

            // The first test of a run also builds the databases that the others copy, which can take
            // longer than a worker may be silent. The directory finds the group of a Shard in the
            // report of the group.
            foreach (var group in groups)
            {
                await group.Context.HeartbeatShardAsync(group.ShardId);
                await group.Context.ReportShardsAsync();
            }

            return new SplitGameService(directory, directoryHost, groups[0], groups[1]);
        }
        catch
        {
            if (directoryHost is not null)
            {
                await directoryHost.DisposeAsync();
            }

            if (directory is not null)
            {
                await directory.DisposeAsync();
            }

            foreach (var group in groups)
            {
                await group.DisposeAsync();
            }

            throw;
        }
    }

    // Registers an account that has no character yet.
    public async Task<AuthenticatedAccount> RegisterAsync(string name)
    {
        var registration = await Directory.AccountService.RegisterAsync(
            new RegisterAccountRequest($"{name}@example.com", $"{name}_player", "TestPass123!"),
            CancellationToken.None);
        Assert.True(registration.Succeeded, registration.Error?.Message);
        return await AuthenticateAsync(registration.Value!);
    }

    // Logs the account in from somewhere else, which ends the login that it had.
    public async Task<AuthenticatedAccount> LogInAsync(string name)
    {
        var login = await Directory.AccountService.LoginAsync(
            new LoginAccountRequest($"{name}@example.com", "TestPass123!"),
            CancellationToken.None);
        Assert.True(login.Succeeded, login.Error?.Message);
        return await AuthenticateAsync(login.Value!);
    }

    // A new character, which has no home before its first join, because there are two groups.
    public async Task<Guid> CreateCharacterAsync(AuthenticatedAccount account, string name)
    {
        var created = await Directory.CharacterService.CreateAsync(
            account.AccountId, new CreateCharacterRequest(name), CancellationToken.None);
        Assert.True(created.Succeeded, created.Error?.Message);
        return created.Value!.Id;
    }

    // A character whose home is the group.
    public async Task<Guid> CreateCharacterAsync(AuthenticatedAccount account, SplitShardGroup home, string name)
    {
        var characterId = await CreateCharacterAsync(account, name);
        var move = await Moves.BringAsync(characterId, Shards.Find(home.Id)!, playId: null, CancellationToken.None);
        Assert.True(move.HasArrived, move.Refusal?.Message);
        return characterId;
    }

    public Task<ServiceResult<JoinShardResponse>> JoinAsync(
        AuthenticatedAccount account,
        SplitShardGroup group,
        Guid characterId)
    {
        return Directory.PlayService.JoinAsync(
            account,
            group.ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(characterId),
            CancellationToken.None);
    }

    // The join up to the World, with the group's report to the directory.
    public async Task<ConsumedSimulationJoinTicketResponse> EnterAsync(
        AuthenticatedAccount account,
        SplitShardGroup group,
        Guid characterId)
    {
        var ticket = await JoinAsync(account, group, characterId);
        Assert.True(ticket.Succeeded, ticket.Error?.Message);
        var session = await group.ConsumeAsync(ticket.Value!);
        Assert.True(session.Succeeded, session.Error?.Message);
        await group.Context.ReportPlaysAsync();
        return session.Value!;
    }

    // The database that the directory calls by this name.
    public PostgresIntegrationTestContext ContextOf(string database)
    {
        return Groups.FirstOrDefault(group => group.Id == database)?.Context ?? Directory;
    }

    // Puts one database back to when it was saved, as DEPLOYMENT.md describes: a directory is closed
    // in the database that came back, and a group before its database goes back.
    public async Task RestoreAsync(string database)
    {
        if (database != ClosedDatabases.Directory)
        {
            await Databases.CloseAsync([database], CancellationToken.None);
        }

        await ContextOf(database).RestoreDatabaseAsync();
        await Databases.CloseAsync([database], CancellationToken.None);
        foreach (var group in Groups)
        {
            await group.Context.HeartbeatShardAsync(group.ShardId);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await directoryHost.DisposeAsync();
        await Directory.DisposeAsync();
        await First.DisposeAsync();
        await Second.DisposeAsync();
    }

    private async Task<AuthenticatedAccount> AuthenticateAsync(AuthResponse login)
    {
        var account = await Directory.SessionService.AuthenticateTokenAsync(login.SessionToken, CancellationToken.None);
        Assert.NotNull(account);
        return account;
    }

    private static void Connect<T>(
        IServiceCollection services,
        ServiceLine line,
        Func<T> client)
        where T : class
    {
        services.Replace(ServiceDescriptor.Singleton(line.Connect(client)));
    }

    // Every migration, and then without the tables of the other side.
    private static async Task InitializeSideAsync(string connectionString, bool keepDirectory)
    {
        await PostgresIntegrationTestContext.InitializeTemplateAsync(connectionString);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var tables = await connection.QueryAsync<string>(
            "select tablename::text from pg_tables where schemaname = 'public' and tablename <> 'schema_migrations';");
        var otherSide = tables.Where(table => DirectoryTables.Contains(table) != keepDirectory).ToArray();
        await connection.ExecuteAsync(
            $"drop table {string.Join(", ", otherSide)} cascade;{Environment.NewLine}{DropCrossingFunctions}");
    }
}

// One Shard Group with its Shard, its worker, and the lines to and from the directory.
internal sealed class SplitShardGroup(
    string id,
    string shardId,
    PostgresIntegrationTestContext context,
    SplitServiceHost host,
    ServiceLine fromDirectory,
    ServiceLine toDirectory) : IAsyncDisposable
{
    public string Id => id;

    public string ShardId => shardId;

    public string WorkerId => $"worker-{shardId}";

    public string RuntimeId => $"runtime-{shardId}";

    public PostgresIntegrationTestContext Context => context;

    public ServiceLine FromDirectory => fromDirectory;

    public ServiceLine ToDirectory => toDirectory;

    public async ValueTask DisposeAsync()
    {
        await host.DisposeAsync();
        await context.DisposeAsync();
    }

    public ShardGroup AsSeenByTheDirectory()
    {
        var client = host.CreateGroupClient(id);
        return new ShardGroup(
            id,
            fromDirectory.Connect<IGroupNotes>(() => client),
            fromDirectory.Connect<IGroupPlays>(() => client),
            fromDirectory.Connect<IGroupCharacters>(() => client),
            fromDirectory.Connect<IGroupMoves>(() => client),
            fromDirectory.Connect<IGroupItems>(() => client),
            fromDirectory.Connect<IGroupShards>(() => client))
        {
            PublicAddress = $"http://127.0.0.1/groups/{id}"
        };
    }

    public Task<ServiceResult<ConsumedSimulationJoinTicketResponse>> ConsumeAsync(JoinShardResponse ticket)
    {
        return context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(ticket, WorkerId, RuntimeId, shardId),
            CancellationToken.None);
    }

    // Takes the character's body out of the World, without a report.
    public async Task ReleaseAsync(ConsumedSimulationJoinTicketResponse session)
    {
        var release = await context.SimulationSessionService.ReleaseAsync(
            session.SimulationSessionId,
            WorkerId,
            new SimulationSessionReleaseRequest(RuntimeId, session.SimulationSessionToken),
            CancellationToken.None);
        Assert.True(release.Succeeded, release.Error?.Message);
    }
}
