using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Items.Transactions;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Items.Tests.ItemTransactions;

// White-box tests of the change journal rules and the finalizer's audit requirement.
public sealed class ItemChangeJournalTests
{
    [PostgresIntegrationFact]
    public async Task JournalRejectsEmptyAuditsAndLimitsOverflowToPlayerDeath()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var grant = Journal(connection, transaction, ItemOperationKinds.Grant);

        Assert.Equal(
            "An item audit change requires before or after state.",
            Assert.Throws<InvalidOperationException>(
                () => grant.AddItemAudit("item_granted", Guid.NewGuid(), null, null)).Message);
        Assert.Equal(
            "A metadata audit change requires before or after state.",
            Assert.Throws<InvalidOperationException>(
                () => grant.AddMetadataAudit("metadata", null, null)).Message);
        Assert.Equal(
            "Only player death may permit involuntary carry overflow.",
            Assert.Throws<InvalidOperationException>(grant.AllowInvoluntaryDeathHardCapOverflow).Message);
        Assert.False(grant.AllowsInvoluntaryHardCapOverflow);

        var removedItemId = Guid.NewGuid();
        grant.AddItemAudit("item_destroyed", removedItemId, "{}", null);
        grant.AddMetadataAudit("metadata", new { Value = 1 }, null);
        grant.TouchContainer(null);
        grant.TouchContainer(removedItemId);
        grant.TouchContainer(removedItemId);
        // A removal still names its item; only a metadata change names none.
        var changes = grant.BuildAuditChanges();
        Assert.Equal(removedItemId, changes[0].ItemInstanceId);
        Assert.Null(changes[1].ItemInstanceId);
        Assert.Equal("""{"value":1}""", changes[1].BeforeState);
        Assert.Single(grant.TouchedContainerIds);

        var death = Journal(connection, transaction, ItemOperationKinds.ProcessPlayerDeath);
        death.AllowInvoluntaryDeathHardCapOverflow();
        Assert.True(death.AllowsInvoluntaryHardCapOverflow);
        await transaction.RollbackAsync();
    }

    // The audit of a pending write names its item at once and reads its states once the write's
    // batch ran. A write that leaves no state on either side is still refused.
    [PostgresIntegrationFact]
    public async Task APendingAuditTakesItsStatesFromTheBatchOfItsWrite()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var writes = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        var journal = Journal(connection, transaction, ItemOperationKinds.Relocate);
        var itemId = Guid.NewGuid();
        journal.AddPendingItemAudit(
            "item_relocated",
            itemId,
            writes.QuerySingleOrDefault<string>("select 'before';"),
            writes.QuerySingleOrDefault<string>("select 'after';"));

        Assert.True(journal.HasAuditChanges);
        Assert.Equal(itemId, Assert.Single(journal.ChangedItemIds));
        Assert.Throws<InvalidOperationException>(journal.BuildAuditChanges);

        await writes.ExecuteAsync(CancellationToken.None);
        var change = Assert.Single(journal.BuildAuditChanges());
        Assert.Equal(("item_relocated", (Guid?)itemId), (change.ChangeKind, change.ItemInstanceId));
        Assert.Equal(("before", "after"), (change.BeforeState, change.AfterState));

        journal.AddPendingItemAudit(
            "item_relocated",
            itemId,
            null,
            writes.QuerySingleOrDefault<string>("select null::text;"));
        await writes.ExecuteAsync(CancellationToken.None);
        Assert.Equal(
            "An item audit change requires before or after state.",
            Assert.Throws<InvalidOperationException>(journal.BuildAuditChanges).Message);
        await transaction.RollbackAsync();
    }

    [PostgresIntegrationFact]
    public async Task FinalizerRejectsAJournalWithoutAuditChanges()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var session = Session(connection, transaction, ItemOperationKinds.Grant);
        var journal = new ItemChangeJournal(
            session,
            new ItemStateReader(session, new ItemActorAuthority(session.Actor)));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ItemTransactionFinalizer(session, journal).FinalizeAsync(
                new PostgresBatch(session.Scope),
                CancellationToken.None));

        Assert.Equal("Item operation 'grant' produced no audit changes.", exception.Message);
        await transaction.RollbackAsync();
    }

    // A read past a pending write would see the state before it.
    [PostgresIntegrationFact]
    public async Task APendingWriteRunsBeforeAnyOtherStatementOfItsSession()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var session = Session(connection, transaction, ItemOperationKinds.Grant);
        Assert.Same(connection, session.Connection);

        session.Writes.Execute("set local application_name = 'pending';");

        const string Refusal = "Item operation 'grant' must run its pending writes before another statement.";
        Assert.Equal(Refusal, Assert.Throws<InvalidOperationException>(() => session.Connection).Message);
        Assert.Equal(Refusal, Assert.Throws<InvalidOperationException>(() => session.Scope).Message);

        await session.Writes.ExecuteAsync(CancellationToken.None);
        Assert.Same(connection, session.Connection);
        Assert.Same(connection, session.Scope.Connection);
        await transaction.RollbackAsync();
    }

    // A section is a top-level key of the stored result, and stored results are read without
    // regard to case, so no section may take the name of a result property.
    [PostgresIntegrationFact]
    public async Task JournalRefusesResultPropertyNamesAndKeepsSectionsInTheirOrder()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var journal = Journal(connection, transaction, ItemOperationKinds.Grant);

        foreach (var name in new[] { "operationId", "OperationKind", "ITEMCHANGES", "recoveryDeliveryIds", "sections" })
        {
            var refused = Assert.Throws<ArgumentException>(() => journal.SetSection(name, 1));
            Assert.Equal(
                $"The result section name '{name}' is a property of the item transaction result. (Parameter 'name')",
                refused.Message);
        }

        Assert.Throws<ArgumentException>(() => journal.SetSection(" ", 1));
        Assert.Null(journal.BuildSections());

        journal.SetSection("first", new { Value = 1 });
        journal.SetSection("second", new[] { "a" });
        journal.SetSection("first", new { Value = 3, Name = "later" });
        var sections = journal.BuildSections()!;

        Assert.Equal(["first", "second"], sections.Keys);
        Assert.Equal("""{"value":3,"name":"later"}""", sections["first"].GetRawText());
        Assert.Equal("""["a"]""", sections["second"].GetRawText());
        await transaction.RollbackAsync();
    }

    private static ItemChangeJournal Journal(
        Npgsql.NpgsqlConnection connection,
        Npgsql.NpgsqlTransaction transaction,
        string operationKind)
    {
        var session = Session(connection, transaction, operationKind);
        return new ItemChangeJournal(
            session,
            new ItemStateReader(session, new ItemActorAuthority(session.Actor)));
    }

    private static ItemTransactionSession Session(
        Npgsql.NpgsqlConnection connection,
        Npgsql.NpgsqlTransaction transaction,
        string operationKind)
    {
        return new ItemTransactionSession(
            connection,
            transaction,
            Guid.NewGuid(),
            operationKind,
            ItemTransactionActor.ForSystem());
    }
}
