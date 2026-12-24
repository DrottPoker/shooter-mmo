namespace Mmorpg.GameService.Placement.Persistence;

internal static class EndedLoginMigration
{
    public const string Id = "202612250910_simulation_ended_logins";

    // The logins that the directory told the group are over. A join that is on its way with one is
    // refused, also when the note came first. The copy of an account keeps the revision of the
    // facts that it holds, so a note or an answer that comes late never takes it back.
    public const string Sql = """
        create table simulation_ended_logins (
            account_session_id uuid primary key,
            account_id uuid not null,
            end_reason text not null,
            noted_at timestamptz not null default now()
        );

        create index ix_simulation_ended_logins_retention on simulation_ended_logins (noted_at, account_session_id);

        alter table simulation_accounts add column facts_revision bigint not null default 0;
        """;
}
