using System.Reflection;
using System.Text.RegularExpressions;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Testing;

namespace Mmorpg.GameService.Items.Tests.ItemTransactions;

// Guards the item transaction kernel boundary described in docs/GAME_SERVICE_MODULES.md:
// only the kernel ends transactions or touches the operation ledger, handlers are
// stateless and sequential, take locks in the documented order, reject only through
// ItemTransactionRejection, and only the listed types cross module boundaries. The handler
// rules hold for the item command handlers of every module, whose transaction code lives in the
// module's Transactions folder.
public sealed partial class ItemTransactionKernelBoundaryTests
{
    private const string TransactionsPath = "GameService.Items/Transactions/";
    private const string KernelPath = "GameService.Items/Transactions/Kernel/";
    private const string HandlersFolder = "/Transactions/Handlers/";

    // Files of every module outside the kernel that run inside an item transaction.
    private static IReadOnlyList<SourceFile> TransactionFiles { get; } = GameServiceSourceMap
        .LoadSourceFiles()
        .Where(file => ModuleTransactionsPattern().IsMatch(file.RelativePath)
            && !file.RelativePath.StartsWith(KernelPath, StringComparison.Ordinal))
        .ToArray();

    // Every item command handler of every module.
    private static IReadOnlyList<Type> HandlerTypes { get; } = GameServiceAssemblies.All
        .SelectMany(assembly => assembly.GetTypes())
        .Where(type => !type.IsNested
            && !type.IsAbstract
            && type.GetInterfaces().Any(contract => contract.IsGenericType
                && contract.GetGenericTypeDefinition() == typeof(IItemCommandHandler<>)))
        .ToArray();

    [Fact]
    public void OnlyTheKernelEndsTransactionsAndTouchesTheOperationLedger()
    {
        var violations = TransactionFiles
            .SelectMany(file => KernelOnlyPattern().Matches(file.Text)
                .Select(match => $"{file.RelativePath} -> {match.Value}"))
            .ToArray();

        Assert.True(
            violations.Length == 0,
            "Only Transactions/Kernel may begin, commit, or roll back a transaction, use the mutation savepoint, set timeouts, or touch item_operations:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
        Assert.NotEmpty(TransactionFiles);
    }

    [Fact]
    public void HandlersHoldOnlyReadonlyInjectedState()
    {
        var mutableFields = HandlerTypes
            .SelectMany(type => type
                .GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(field => !field.IsInitOnly && !field.IsLiteral)
                .Select(field => $"{type.Name}.{field.Name}"))
            .ToArray();

        Assert.Equal(26, HandlerTypes.Count);
        Assert.Equal(
            new[] { "Mmorpg.GameService.Economy", "Mmorpg.GameService.Items", "Mmorpg.GameService.Operators", "Mmorpg.GameService.Quests" },
            HandlerTypes.Select(type => type.Assembly.GetName().Name!).Distinct().Order(StringComparer.Ordinal));
        Assert.True(
            mutableFields.Length == 0,
            "Item command handlers are shared across concurrent transactions and may hold only readonly injected fields:"
            + Environment.NewLine + string.Join(Environment.NewLine, mutableFields));
    }

    [Fact]
    public void TransactionCodeRunsItsCommandsSequentially()
    {
        var violations = TransactionFiles
            .Where(file => file.Text.Contains("Task.WhenAll", StringComparison.Ordinal)
                || file.Text.Contains("Task.WhenAny", StringComparison.Ordinal)
                || file.Text.Contains("Parallel.", StringComparison.Ordinal))
            .Select(file => file.RelativePath)
            .ToArray();

        Assert.True(
            violations.Length == 0,
            "One transaction uses one connection, so its commands must run one after another:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void HandlersTakeLocksInTheDocumentedOrder()
    {
        var violations = new List<string>();
        var orderedPairs = 0;
        foreach (var file in TransactionFiles.Where(file =>
                     file.RelativePath.Contains(HandlersFolder, StringComparison.Ordinal)))
        {
            foreach (var method in MethodPattern().Split(file.Text).Skip(1))
            {
                var ranks = LockCallPattern().Matches(method)
                    .Select(match => (match.Value, Ranks: LockRanks(match.Value)))
                    .ToArray();
                for (var index = 1; index < ranks.Length; index++)
                {
                    orderedPairs++;
                    if (ranks[index].Ranks.First < ranks[index - 1].Ranks.Last)
                    {
                        violations.Add(
                            $"{file.RelativePath}: {ranks[index].Value} after {ranks[index - 1].Value}");
                    }
                }
            }
        }

        Assert.True(orderedPairs >= 20, $"Only {orderedPairs} lock call pairs were checked.");
        Assert.True(
            violations.Count == 0,
            "Handlers lock the advisory key, then character states, then the corpse row, then the mutation scope:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    // The source rules above see a handler only in a Transactions/Handlers folder of its module.
    [Fact]
    public void EveryHandlerLivesInAHandlersFolder()
    {
        var files = GameServiceSourceMap.LoadSourceFiles();
        var misplaced = HandlerTypes
            .SelectMany(type =>
            {
                var declaring = files
                    .Where(file => Regex.IsMatch(file.Text, $@"\bclass {type.Name}\b"))
                    .Select(file => file.RelativePath)
                    .ToArray();
                return declaring.Length == 0
                    ? [$"{type.FullName} -> no source file"]
                    : declaring
                        .Where(path => !ModuleTransactionsPattern().IsMatch(path)
                            || !path.Contains(HandlersFolder, StringComparison.Ordinal))
                        .Select(path => $"{type.FullName} -> {path}");
            })
            .ToArray();

        Assert.True(
            misplaced.Length == 0,
            "Item command handlers live in their module's Transactions/Handlers folder:"
            + Environment.NewLine + string.Join(Environment.NewLine, misplaced));
    }

    [Fact]
    public void HandlersRejectOnlyThroughReject()
    {
        var violations = GameServiceSourceMap.LoadSourceFiles()
            .Where(file => file.Text.Contains("new ItemTransactionRejectedException(", StringComparison.Ordinal)
                && !string.Equals(file.RelativePath, RejectionOwner, StringComparison.Ordinal))
            .Select(file => file.RelativePath)
            .ToArray();

        Assert.True(
            violations.Length == 0,
            "Item transaction code rejects through ItemTransactionRejection.Reject only:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void TransactionCodeRejectsOnlyWithTransactionErrorCodes()
    {
        var violations = GameServiceSourceMap.LoadSourceFiles()
            .Where(file => ModuleTransactionsPattern().IsMatch(file.RelativePath)
                && file.Text.Contains("ItemApiErrorCodes", StringComparison.Ordinal))
            .Select(file => file.RelativePath)
            .ToArray();

        Assert.True(
            violations.Length == 0,
            "The transaction kernel owns its error codes and never uses the HTTP API codes:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void CrossModuleStatementsStayInTheirTransactionTypes()
    {
        var transactionFiles = GameServiceSourceMap.LoadSourceFiles()
            .Where(file => file.RelativePath.StartsWith(TransactionsPath, StringComparison.Ordinal))
            .ToArray();
        var users = transactionFiles
            .Where(file => CrossModulePattern().IsMatch(file.Text))
            .Select(file => file.RelativePath)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(CrossModuleOwners.Order(StringComparer.Ordinal), users);
    }

    // The only Items transaction types that use another module's contracts or SQL
    // fragments, with the cross-module statements of docs/GAME_SERVICE_MODULES.md.
    private static readonly string[] CrossModuleOwners =
    [
        // Composition only: the command sources pass the contracts to the handlers they build.
        "GameService.Items/Transactions/Handlers/RecoveryAndPolicyCommandSource.cs",
        // S32: the operation claim references the actor account and character.
        "GameService.Items/Transactions/Kernel/ItemOperationLedger.cs",
        // S22 to S25 and S29: live session and worker lease authority.
        "GameService.Items/Transactions/Context/ItemSimulationAuthority.cs",
        // S26 to S28: character locks and offline presence.
        "GameService.Items/Transactions/Context/CharacterItemStateLocks.cs",
        // S30: insurance charges the character wallet.
        "GameService.Items/Transactions/Handlers/ItemPolicyCommandHandler.cs",
        // S33: the dead character's name and Shard.
        "GameService.Items/Transactions/Handlers/PlayerDeath/PlayerDeathCommandHandler.cs",
        // S41: equipment reads the character level for its level requirement.
        "GameService.Items/Transactions/Context/ItemSlotPlacement.cs",
        // S51: the result reports each touched character's balance.
        "GameService.Items/Transactions/Context/ItemTransactionFinalizer.cs"
    ];

    // The file that defines the single rejection throw, ItemTransactionRejection.
    private const string RejectionOwner = "GameService.Items/Transactions/ItemTransactionErrors.cs";

    // The first and the last rank that a call locks.
    private static (int First, int Last) LockRanks(string call)
    {
        return call switch
        {
            "LockDeathEventKeyAsync" or "pg_advisory_xact_lock" => (0, 0),
            "LockCharacterStatesAsync" or "LockCharacterStateForIdempotentEventAsync" => (1, 1),
            "LockOpenCorpseAsync" => (2, 2),
            "LockMutationScopeAsync" => (3, 3),
            "LockCharacterStatesAndScopeAsync" => (1, 3),
            _ => throw new InvalidOperationException($"Unknown lock call '{call}'.")
        };
    }

    [GeneratedRegex(@"^GameService\.[A-Za-z]+/Transactions/")]
    private static partial Regex ModuleTransactionsPattern();

    [GeneratedRegex(@"\b(?:BeginTransactionAsync|CommitAsync|RollbackAsync|set_config|savepoint|item_operations)\b", RegexOptions.IgnoreCase)]
    private static partial Regex KernelOnlyPattern();

    [GeneratedRegex(@"\n    (?:public|internal|private)[^\n]*\(")]
    private static partial Regex MethodPattern();

    [GeneratedRegex(@"\b(?:LockDeathEventKeyAsync|pg_advisory_xact_lock|LockCharacterStatesAsync|LockCharacterStatesAndScopeAsync|LockCharacterStateForIdempotentEventAsync|LockOpenCorpseAsync|LockMutationScopeAsync)\b")]
    private static partial Regex LockCallPattern();

    [GeneratedRegex(@"\b(?:ICharacterLocks|ICharacterWallet|ICharacterProgression|ISimulationSessionAuthority|ISimulationWorkerAuthority|ISimulationPresence|CharactersSql|PlacementSql)\b|Mmorpg\.GameService\.(?:Accounts|Characters|Placement)\.Contracts")]
    private static partial Regex CrossModulePattern();
}
