namespace Mmorpg.GameService.Placement.Persistence;

internal static class SimulationPlayMigration
{
    public const string Id = "202612251010_simulation_plays";

    // How the group's plays stand, and what the directory must still hear about them. A play names
    // a character and a Shard that the directory gave it, also when the group knows neither.
    //
    // The first trigger ends a play in the statement that releases its simulation session, whoever
    // releases it, so no release can forget it. The second gives a play to a session that
    // GameService from before the plays creates: the one of the ticket that it consumes, or a new
    // one, which the directory then takes over. Nothing needs the second once no such process can
    // run beside this release or come back.
    //
    // The sessions that are alive get their plays here. Only players who are in the World now have
    // one.
    public const string Sql = """
        create sequence simulation_play_revisions;

        create table simulation_plays (
            id uuid primary key,
            account_id uuid not null,
            character_id uuid not null,
            shard_id text not null,
            attempt integer not null,
            created_at timestamptz not null default clock_timestamp(),
            started_at timestamptz null,
            ended_at timestamptz null,
            unreported boolean not null default false,
            revision bigint not null default nextval('simulation_play_revisions')
        );

        create index ix_simulation_plays_unreported on simulation_plays (revision) where unreported;
        create index ix_simulation_plays_over on simulation_plays (coalesce(ended_at, created_at), id)
            where ended_at is not null or started_at is null;

        alter table character_simulation_sessions add column play_id uuid null;

        update character_simulation_sessions
        set play_id = gen_random_uuid()
        where released_at is null;

        insert into simulation_plays (
            id, account_id, character_id, shard_id, attempt, created_at, started_at, unreported)
        select play_id, account_id, character_id, shard_id, 0, created_at, created_at, true
        from character_simulation_sessions
        where released_at is null;

        create function follow_simulation_session() returns trigger
        language plpgsql
        as $$
        begin
            update simulation_plays
            set ended_at = case when new.released_at is not null then clock_timestamp() end,
                unreported = true,
                revision = nextval('simulation_play_revisions')
            where id = new.play_id and ended_at is null;
            return null;
        end;
        $$;

        create trigger follow_simulation_session
        after update of released_at, account_session_id on character_simulation_sessions
        for each row
        when (
            (old.released_at is null and new.released_at is not null)
            or old.account_session_id is distinct from new.account_session_id)
        execute function follow_simulation_session();

        create function give_simulation_session_a_play() returns trigger
        language plpgsql
        as $$
        begin
            update simulation_plays play
            set started_at = clock_timestamp(),
                unreported = true,
                revision = nextval('simulation_play_revisions')
            from simulation_join_tickets ticket
            where ticket.character_id = new.character_id
              and ticket.consumed_at is null
              and play.id = ticket.play_id
              and play.shard_id = new.shard_id
              and play.started_at is null
              and play.ended_at is null
            returning play.id into new.play_id;
            if new.play_id is null then
                new.play_id := gen_random_uuid();
                insert into simulation_plays (
                    id, account_id, character_id, shard_id, attempt, started_at, unreported)
                values (
                    new.play_id, new.account_id, new.character_id, new.shard_id, 0, clock_timestamp(), true);
            end if;
            return new;
        end;
        $$;

        create trigger give_simulation_session_a_play
        before insert on character_simulation_sessions
        for each row
        when (new.play_id is null and new.released_at is null)
        execute function give_simulation_session_a_play();
        """;
}
