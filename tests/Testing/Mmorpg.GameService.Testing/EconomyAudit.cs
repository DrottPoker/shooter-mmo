using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Platform.Audit;

namespace Mmorpg.GameService.Testing;

// Runs the economy audit with every module's checks over a test's database, as the service's
// schedule and the audit command do. Scenario tests end with AssertCleanAsync; the tests that
// plant a violation read which checks report it.
internal static class EconomyAudit
{
    // A scenario has ended when it audits, so no item operation may be pending at all.
    public static AuditOptions Options { get; } = AuditOptions.Default with
    {
        PendingOperationAge = TimeSpan.Zero,
        ExampleLimit = 10
    };

    public static Task<AuditReport> RunAsync(
        PostgresIntegrationTestContext context,
        AuditOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AuditRunner.RunAsync(
            context.DataSource,
            context.Services.GetServices<IAuditCheck>(),
            options ?? Options,
            CancellationToken.None);
    }

    public static async Task AssertCleanAsync(PostgresIntegrationTestContext context)
    {
        var report = await RunAsync(context);
        Assert.True(report.Outcome == AuditOutcome.Clean, AuditReportWriter.ToText(report));
        await AssertEveryEndIsRecordedAsync(context);
    }

    // An item that the journal knows and that is gone has an end record, went to another Shard Group
    // last, or was set aside by the opening check. The service's own audit cannot check it yet, because the version before stored
    // none for a used up or merged item.
    private static async Task AssertEveryEndIsRecordedAsync(PostgresIntegrationTestContext context)
    {
        Assert.Null(await context.ExecuteScalarStringAsync(
            """
            select string_agg(distinct change.change_kind || ' ' || change.item_instance_id, ', ')
            from item_operation_changes change
            where change.item_instance_id is not null
              and not exists (select 1 from item_instances item where item.id = change.item_instance_id)
              and not exists (
                  select 1 from item_destructions ended where ended.item_instance_id = change.item_instance_id)
              and (
                  select last.change_kind
                  from item_operation_changes last
                  where last.item_instance_id = change.item_instance_id
                  order by last.id desc
                  limit 1) not in ('transfer_out', 'set_aside');
            """));
    }

    // Requires that every check ran and that exactly the named check found violations, and
    // returns its report.
    public static async Task<AuditCheckReport> AssertOnlyViolationAsync(
        PostgresIntegrationTestContext context,
        string checkId,
        AuditOptions? options = null)
    {
        var report = await RunAsync(context, options);
        Assert.True(report.FailedChecks.Count == 0 && report.Error is null, AuditReportWriter.ToText(report));
        Assert.True(
            report.ViolatedChecks.Select(check => check.Id).SequenceEqual([checkId]),
            AuditReportWriter.ToText(report));
        return report.ViolatedChecks[0];
    }
}
