using System.Data.Common;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Tests.Architecture;

// Guards the seam between the directory, which is Accounts, and the Shard Group, which is every
// module that knows about play. docs/GAME_SERVICE_MODULES.md describes it under The Directory Seam.
// The two sides must be able to live in a process and a database each, so nothing crosses the seam
// except the triggers that the list here names, with the delivery step of docs/SCALING_DESIGN.md
// that removes them.
public sealed partial class DirectorySeamTests
{
    private const string Directory = "directory";
    private const string Group = "group";

    // Platform and the host of the live game serve both sides, so they are on neither. The host of
    // the directory alone holds nothing of its own but the import, which reads both.
    private static readonly IReadOnlyDictionary<string, string> SideOfModule =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [GameServiceSourceMap.Accounts] = Directory,
            [GameServiceSourceMap.Characters] = Group,
            [GameServiceSourceMap.Placement] = Group,
            [GameServiceSourceMap.Items] = Group,
            [GameServiceSourceMap.Quests] = Group,
            [GameServiceSourceMap.Economy] = Group,
            [GameServiceSourceMap.Content] = Group
        };

    // The database functions that write to the other side, by the table whose trigger runs them.
    private static readonly IReadOnlyDictionary<string, string> CrossingTriggers =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["characters: register_account_character"] =
                "Step 5 at the latest: enters a character in the directory for a GameService from before the "
                + "directory, which runs beside this release while it is rolled out and after a rollback.",
            ["account_sessions: use_up_tickets_with_login"] =
                "Step 5 at the latest: the end of a login in such a GameService uses up its tickets before it marks "
                + "the sessions, as this release does.",
            ["simulation_join_tickets: use_up_ticket_of_ended_login"] =
                "Step 5 at the latest: such a GameService issues a ticket without asking whether the login ended."
        };

    // Every route is on one side. These are the directory's, and every other route is the group's
    // or belongs to the process, which both sides will have one of.
    private static readonly string[] DirectoryRoutes =
    [
        "DELETE /api/accounts/sessions/{sessionId:guid}",
        "GET /api/accounts/me",
        "GET /api/accounts/session",
        "GET /api/character-appearance",
        "GET /api/characters/",
        "GET /api/shards",
        "POST /api/accounts/login",
        "POST /api/accounts/logout",
        "POST /api/accounts/register",
        "POST /api/characters/",
        "POST /api/shards/{shardId}/join",
        "POST /api/social/tickets",
        "POST /internal/social/changes",
        "POST /internal/social/consume",
        "POST /internal/social/filters",
        "POST /internal/social/lookup",
        "POST /internal/social/sessions"
    ];

    private static readonly string[] ProcessRoutes =
    [
        "GET /",
        "GET /health/live",
        "GET /health/ready"
    ];

    [Fact]
    public void EveryModuleButPlatformAndTheHostsIsOnOneSide()
    {
        var modules = GameServiceSourceMap.DependencyOrder
            .Except([GameServiceSourceMap.Platform, GameServiceSourceMap.Host, GameServiceSourceMap.DirectoryHost]);

        Assert.Equal(modules.Order(StringComparer.Ordinal), SideOfModule.Keys.Order(StringComparer.Ordinal));
    }

    [PostgresIntegrationFact]
    public async Task EveryTableIsOnOneSide()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var tables = await ReadAsync(
            context,
            "select tablename::text from pg_tables where schemaname = 'public' order by 1;",
            reader => reader.GetString(0));

        var without = tables
            .Where(table => table != "schema_migrations" && SideOfTable(table) is null)
            .ToArray();

        Assert.True(
            without.Length == 0,
            "Give each of these tables to a module of the directory or of the group in "
            + "TableOwnershipTests.TableOwners: " + string.Join(", ", without));
    }

    // The databases of the split tests hold what this says.
    [Fact]
    public void TheSplitTestsGiveTheDirectoryItsOwnTables()
    {
        Assert.Equal(
            TableOwnershipTests.TableOwners.Keys
                .Where(table => SideOfTable(table) == Directory)
                .Order(StringComparer.Ordinal),
            SplitGameService.DirectoryTables);
    }

    [PostgresIntegrationFact]
    public async Task NoForeignKeyCrossesTheSeam()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var keys = await ReadAsync(
            context,
            """
            select conname::text, conrelid::regclass::text, confrelid::regclass::text
            from pg_constraint
            where contype = 'f' and connamespace = 'public'::regnamespace;
            """,
            reader => (Name: reader.GetString(0), Table: reader.GetString(1), Parent: reader.GetString(2)));

        Assert.NotEmpty(keys);
        var crossing = keys
            .Where(key => SideOfTable(key.Table) != SideOfTable(key.Parent))
            .Select(key => $"{key.Name}: {key.Table} -> {key.Parent}")
            .ToArray();

        Assert.True(
            crossing.Length == 0,
            "The directory and a group get a database each, so an id of the other side has no foreign key:"
            + Environment.NewLine + string.Join(Environment.NewLine, crossing));
    }

    [PostgresIntegrationFact]
    public async Task OnlyTheListedTriggersCrossTheSeam()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var triggers = await ReadAsync(
            context,
            """
            select trigger_row.tgrelid::regclass::text, function_row.proname::text, function_row.prosrc
            from pg_trigger trigger_row
            join pg_proc function_row on function_row.oid = trigger_row.tgfoid
            where not trigger_row.tgisinternal
              and function_row.pronamespace = 'public'::regnamespace;
            """,
            reader => (Table: reader.GetString(0), Function: reader.GetString(1), Source: reader.GetString(2)));
        var views = await ReadAsync(
            context,
            "select viewname::text, definition from pg_views where schemaname = 'public';",
            reader => (Name: reader.GetString(0), Definition: reader.GetString(1)));

        var crossing = triggers
            .Where(trigger => SidesNamedIn(trigger.Source).Append(SideOfTable(trigger.Table)!).Distinct().Count() > 1)
            .Select(trigger => $"{trigger.Table}: {trigger.Function}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        Assert.Equal(CrossingTriggers.Keys.Order(StringComparer.Ordinal), crossing);
        Assert.All(views, view => Assert.True(
            SidesNamedIn(view.Definition).Count <= 1,
            $"The view {view.Name} reads tables of both sides."));

        // The trigger gives a character the same home as the directory's own code.
        var home = triggers.Single(trigger => trigger.Function == "register_account_character").Source;
        Assert.Contains($"'{ShardGroups.First}', {CharacterHome.HomeNumber},", home, StringComparison.Ordinal);
    }

    // Stricter than TableOwnershipTests, which reads what follows from, join, into and update: here
    // no name of a table of the other side stands anywhere in a statement or a fragment. The
    // contracts hold no SQL at all, so no fragment crosses inside a string either. Migrations are
    // history, and the tests above judge the schema that they leave.
    [Fact]
    public void NoSourceFileNamesATableOfTheOtherSide()
    {
        var found = GameServiceSourceMap.LoadSourceFiles()
            .Where(file => SideOfModule.ContainsKey(file.Module)
                && !file.RelativePath.Contains("/Persistence/", StringComparison.Ordinal))
            .SelectMany(file =>
            {
                var code = CommentPattern().Replace(file.Text, string.Empty);
                var isContract = file.RelativePath.StartsWith("GameService.Accounts.Contracts/", StringComparison.Ordinal);
                return TableOwnershipTests.TableOwners.Keys
                    .Where(table => isContract || SideOfTable(table) != SideOfModule[file.Module])
                    .Where(table => NamesTable(code, table))
                    .Select(table => $"{file.RelativePath} -> {table}");
            })
            .ToArray();

        Assert.True(
            found.Length == 0,
            "Ask the other side through a contract in GameService.Accounts.Contracts instead:"
            + Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    // Platform and the host serve both sides, so SQL of theirs that names a table of either would
    // carry a statement across without a word in a module. The import of a game is what brings the
    // tables from one side to the other.
    [Fact]
    public void PlatformAndTheHostsNameNoTableOfEitherSide()
    {
        var found = GameServiceSourceMap.LoadSourceFiles()
            .Where(file => !SideOfModule.ContainsKey(file.Module)
                && file.RelativePath != TableOwnershipTests.ImportFile
                && !file.RelativePath.Contains("/Migrations/", StringComparison.Ordinal))
            .SelectMany(file => TableOwnershipTests.TableOwners.Keys
                .Where(table => SideOfTable(table) is not null
                    && NamesTable(CommentPattern().Replace(file.Text, string.Empty), table))
                .Select(table => $"{file.RelativePath} -> {table}"))
            .ToArray();

        Assert.True(
            found.Length == 0,
            "Move this SQL to the module that owns the table:"
            + Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    // An interface of Platform that one side implements and the other asks for would be a contract
    // of the seam that no list names.
    [Fact]
    public void NoPlatformInterfaceConnectsTheTwoSides()
    {
        var types = SideOfModule.ToDictionary(
            pair => pair.Key,
            pair => GameServiceAssemblies.All
                .Single(assembly => assembly.GetName().Name == $"Mmorpg.GameService.{pair.Key}")
                .GetTypes());
        var connecting = GameServiceAssemblies.Platform.GetTypes()
            .Where(type => type.IsInterface)
            .Where(contract =>
            {
                var implementing = SidesWhere(type => type.IsClass && contract.IsAssignableFrom(type));
                var asking = SidesWhere(type => type
                    .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .SelectMany(constructor => constructor.GetParameters())
                    .Any(parameter => Mentions(parameter.ParameterType, contract)));
                return asking.Any(side => implementing.Any(other => other != side));
            })
            .Select(contract => contract.Name)
            .ToArray();

        Assert.True(
            connecting.Length == 0,
            "Move each of these to GameService.Accounts.Contracts: " + string.Join(", ", connecting));

        HashSet<string> SidesWhere(Func<Type, bool> condition) => types
            .Where(pair => pair.Value.Any(condition))
            .Select(pair => SideOfModule[pair.Key])
            .ToHashSet(StringComparer.Ordinal);

        static bool Mentions(Type type, Type contract) => type == contract
            || (type.IsGenericType && type.GetGenericArguments().Any(argument => Mentions(argument, contract)));
    }

    [Fact]
    public void NoProjectOfOneSideReachesTheOther()
    {
        var references = System.IO.Directory
            .EnumerateFiles(GameServiceSourceMap.ServerRoot, "*.csproj", SearchOption.AllDirectories)
            .ToDictionary(
                path => Path.GetFileNameWithoutExtension(path),
                path => XDocument.Load(path).Descendants("ProjectReference")
                    .Select(reference => Path.GetFileNameWithoutExtension(
                        reference.Attribute("Include")!.Value.Replace('\\', '/')))
                    .ToArray(),
                StringComparer.Ordinal);

        const string directory = "Mmorpg.GameService.Accounts";
        const string contracts = "Mmorpg.GameService.Accounts.Contracts";
        const string calls = "Mmorpg.GameService.Accounts.Calls";
        var group = SideOfModule
            .Where(pair => pair.Value == Group)
            .Select(pair => $"Mmorpg.GameService.{pair.Key}")
            .ToArray();

        Assert.Empty(Reached(directory).Intersect(group, StringComparer.Ordinal));
        Assert.Empty(Reached(contracts).Intersect([directory, .. group], StringComparer.Ordinal));
        Assert.All(group, project => Assert.DoesNotContain(directory, Reached(project)));

        // Only a host decides that the other side runs in another process.
        Assert.Empty(Reached(calls).Intersect([directory, .. group], StringComparer.Ordinal));
        Assert.All([directory, contracts, .. group], project => Assert.DoesNotContain(calls, Reached(project)));

        // The directory's own host knows nothing of a group, nor of the host that has both sides.
        Assert.Equal(
            [directory, calls, contracts, "Mmorpg.GameService.Platform"],
            Reached("Mmorpg.DirectoryService")
                .Where(project => project.StartsWith("Mmorpg.GameService", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal));

        HashSet<string> Reached(string project)
        {
            var reached = new HashSet<string>(StringComparer.Ordinal);
            var waiting = new Queue<string>([project]);
            while (waiting.TryDequeue(out var next))
            {
                foreach (var reference in references.GetValueOrDefault(next, []))
                {
                    if (reached.Add(reference))
                    {
                        waiting.Enqueue(reference);
                    }
                }
            }

            return reached;
        }
    }

    // Two databases cannot share one.
    [Fact]
    public void NoContractSharesATransaction()
    {
        var shared = GameServiceAssemblies.AccountsContracts.GetTypes()
            .Where(type => type.Namespace?.StartsWith("Mmorpg.", StringComparison.Ordinal) == true)
            .SelectMany(type => type
                .GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                    | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(member => TypesOf(member).Any(SharesATransaction))
                .Select(member => $"{type.Name}.{member.Name}"))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(shared);
        Assert.All(CrossingTriggers.Values, reason => Assert.Matches("^Step 5\\b", reason));
    }

    [Fact]
    public async Task EveryRouteIsServedByItsOwnSide()
    {
        var routes = (await GameServiceRoutes.LoadAsync())
            .Select(route => (
                Name: string.Join(',', route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [])
                    + ' ' + route.RoutePattern.RawText,
                Side: SideOfHandler(route)))
            .ToArray();

        Assert.Equal(DirectoryRoutes, NamesOf(Directory));
        Assert.Equal(ProcessRoutes, NamesOf(null));
        Assert.NotEmpty(NamesOf(Group));

        IEnumerable<string> NamesOf(string? side) => routes
            .Where(route => route.Side == side)
            .Select(route => route.Name)
            .Order(StringComparer.Ordinal);
    }

    // The directory knows a login and a group has to ask it, so neither can use the other's check.
    [Fact]
    public async Task EveryRouteWithALoginUsesTheCheckOfItsOwnSide()
    {
        var checks = (await GameServiceRoutes.LoadAsync())
            .SelectMany(route => route.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Select(authorize => (Side: SideOfHandler(route), authorize.Policy)))
            .ToArray();

        Assert.Contains((Group, AuthenticationConstants.GroupAccountSessionPolicy), checks);
        Assert.Contains((Directory, AuthenticationConstants.AccountSessionPolicy), checks);
        Assert.DoesNotContain((Group, AuthenticationConstants.AccountSessionPolicy), checks);
        Assert.DoesNotContain((Directory, AuthenticationConstants.GroupAccountSessionPolicy), checks);
    }

    private static string? SideOfTable(string table)
    {
        return TableOwnershipTests.TableOwners.TryGetValue(table, out var owner)
            ? SideOfModule.GetValueOrDefault(owner)
            : null;
    }

    private static HashSet<string> SidesNamedIn(string sql)
    {
        return TableOwnershipTests.TableOwners.Keys
            .Where(table => SideOfTable(table) is not null && NamesTable(sql, table))
            .Select(table => SideOfTable(table)!)
            .ToHashSet(StringComparer.Ordinal);
    }

    // A name with an underscore is a table wherever it stands. A plain word, such as accounts or
    // corpses, is one after a keyword that takes a table, or later in the list of a from.
    private static bool NamesTable(string text, string table)
    {
        return table.Contains('_', StringComparison.Ordinal)
            ? Regex.IsMatch(text, $@"\b{table}\b")
            : Regex.IsMatch(
                text,
                $@"\b(?:(?:from|join|into|update|table|only|using)\s+|from\s[^;()""=]*,\s*)(?:public\.)?""*{table}\b");
    }

    private static string? SideOfHandler(RouteEndpoint route)
    {
        var handler = route.Metadata.GetMetadata<MethodInfo>();
        var assembly = handler?.DeclaringType?.Assembly.GetName().Name;
        return assembly is not null
            && assembly.StartsWith("Mmorpg.GameService.", StringComparison.Ordinal)
                ? SideOfModule.GetValueOrDefault(assembly["Mmorpg.GameService.".Length..])
                : null;
    }

    private static IEnumerable<Type> TypesOf(MemberInfo member)
    {
        return member switch
        {
            MethodBase method => method.GetParameters().Select(parameter => parameter.ParameterType)
                .Append((method as MethodInfo)?.ReturnType ?? typeof(void)),
            PropertyInfo property => [property.PropertyType],
            FieldInfo field => [field.FieldType],
            _ => []
        };
    }

    private static bool SharesATransaction(Type type)
    {
        return type == typeof(PostgresTransactionScope)
            || type == typeof(PostgresBatch)
            || typeof(DbConnection).IsAssignableFrom(type)
            || typeof(DbTransaction).IsAssignableFrom(type)
            || typeof(DbBatch).IsAssignableFrom(type)
            || typeof(DbCommand).IsAssignableFrom(type)
            || (type.IsGenericType && type.GetGenericArguments().Any(SharesATransaction));
    }

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(
        PostgresIntegrationTestContext context,
        string sql,
        Func<DbDataReader, T> map)
    {
        var rows = new List<T>();
        await using var command = context.DataSource.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    [GeneratedRegex(@"//[^\n]*")]
    private static partial Regex CommentPattern();
}
