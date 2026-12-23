namespace Mmorpg.GameService.Placement.Persistence;

internal static class WorkerSessionLeaseMigration
{
    public const string Id = "202612231200_worker_session_lease";

    // One lease per worker runtime for all its simulation sessions. Every new lease takes the next
    // epoch of its worker, and a session lives only on the lease of its own epoch. A worker of the
    // version before has no lease until it registers, so its sessions are not live for this version.
    //
    // simulation_session_notes names the sessions with a change that their worker has not
    // confirmed, and social_account_changes the accounts with a change that SocialService has not
    // confirmed. Neither holds the change itself, which is read from the rows that own it. A new
    // change takes a new revision, so a confirmation never removes a later one.
    public const string Sql = """
        alter table simulation_workers
            add column session_lease_epoch bigint not null default 0,
            add column session_lease_expires_at timestamptz null;

        alter table character_simulation_sessions
            add column session_lease_epoch bigint not null default 0,
            add column missing_since timestamptz null;

        create table simulation_session_notes (
            simulation_session_id uuid primary key
                references character_simulation_sessions (id) on delete cascade,
            revision bigint not null generated always as identity
        );

        create table social_account_changes (
            account_id uuid primary key,
            revision bigint not null generated always as identity
        );

        create index ix_social_account_changes_revision on social_account_changes (revision);
        """;
}
