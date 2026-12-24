namespace Mmorpg.DirectoryService.Database.Migrations;

// The first migration of the directory's own database: its tables as GameService's history left them
// when the directory moved out. GameDatabaseImport copies the rows of an existing game into them.
internal static class DirectoryBaselineMigration
{
    public const string Id = "202612260900_directory_baseline";

    public const string Sql = """
        create sequence account_facts_revisions;

        create table accounts (
            id uuid primary key,
            email text not null,
            normalized_email text not null unique,
            username text not null,
            normalized_username text not null unique,
            password_hash text not null,
            created_at timestamptz not null default now(),
            chat_muted_until timestamptz null,
            chat_mute_reason text null,
            facts_revision bigint not null default 0,
            constraint ck_accounts_chat_mute check (
                (chat_muted_until is null and chat_mute_reason is null)
                or (chat_muted_until is not null and chat_mute_reason is not null
                    and chat_mute_reason ~ '^[a-z0-9_]{1,48}$'))
        );

        create table account_sessions (
            id uuid primary key,
            account_id uuid not null references accounts(id) on delete cascade,
            token_hash text not null unique,
            created_at timestamptz not null default now(),
            expires_at timestamptz not null,
            revoked_at timestamptz null,
            revocation_reason text null,
            constraint ck_account_sessions_revocation_reason check (
                (revoked_at is null and revocation_reason is null)
                or (revoked_at is not null and revocation_reason in (
                    'logout', 'manual_revoke', 'session_replaced', 'legacy_revocation')))
        );

        create index ix_account_sessions_account_id on account_sessions (account_id);
        create index ix_account_sessions_token_hash on account_sessions (token_hash) where revoked_at is null;
        create unique index ux_account_sessions_active_account on account_sessions (account_id) where revoked_at is null;
        create index ix_account_sessions_retention on account_sessions (expires_at, id);

        create table account_characters (
            id uuid primary key,
            account_id uuid not null references accounts(id) on delete cascade,
            name text not null,
            normalized_name text not null unique,
            home_group text null,
            home_number bigint not null,
            created_at timestamptz not null default now(),
            deleted_at timestamptz null,
            birth_look jsonb null,
            last_move_number bigint null,
            constraint ck_account_characters_home check (
                home_number >= 0 and (home_group is null) = (home_number = 0) and home_group <> '')
        );

        create index ix_account_characters_account_id on account_characters (account_id);
        create index ix_account_characters_without_home on account_characters (created_at) where home_number = 0;

        create table account_character_previews (
            character_id uuid primary key references account_characters(id) on delete cascade,
            home_number bigint not null,
            read_at timestamptz not null,
            preview jsonb not null
        );

        create table account_notes (
            id uuid primary key,
            group_id text not null,
            account_id uuid not null references accounts(id) on delete cascade,
            account_session_id uuid null,
            end_reason text null,
            noted_at timestamptz not null default clock_timestamp(),
            constraint ck_account_notes_group check (group_id <> ''),
            constraint ck_account_notes_ended_login check ((account_session_id is null) = (end_reason is null))
        );

        create index ix_account_notes_group on account_notes (group_id, noted_at, id);
        create index ix_account_notes_account_id on account_notes (account_id);

        create table account_plays (
            id uuid primary key,
            account_id uuid not null references accounts(id) on delete cascade,
            character_id uuid not null references account_characters(id) on delete cascade,
            account_session_id uuid null,
            group_id text not null,
            shard_id text not null,
            shard_name text null,
            attempt integer not null,
            opened_at timestamptz not null default clock_timestamp(),
            attempted_at timestamptz not null default clock_timestamp(),
            started_at timestamptz null,
            ended_at timestamptz null,
            left_behind_at timestamptz null,
            constraint ck_account_plays_group check (group_id <> ''),
            constraint ck_account_plays_shard check (shard_id <> '')
        );

        create unique index ux_account_plays_open_character on account_plays (character_id) where ended_at is null;
        create unique index ux_account_plays_open_account on account_plays (account_id)
            where ended_at is null and left_behind_at is null;
        create index ix_account_plays_account_id on account_plays (account_id);
        create index ix_account_plays_character_id on account_plays (character_id);
        create index ix_account_plays_unsettled on account_plays (group_id, attempted_at)
            where ended_at is null and (started_at is null or left_behind_at is not null);
        create index ix_account_plays_ended_at on account_plays (ended_at, id) where ended_at is not null;

        create table character_moves (
            id uuid primary key,
            character_id uuid not null references account_characters(id) on delete cascade,
            from_group text null,
            from_number bigint not null,
            to_group text not null,
            to_number bigint not null,
            started_at timestamptz not null default clock_timestamp(),
            ended_at timestamptz null,
            has_arrived boolean null,
            package_move_id uuid null,
            refusal_code text null,
            confirmed_at timestamptz null,
            constraint ck_character_moves_numbers check (to_number > from_number),
            constraint ck_character_moves_end check ((ended_at is null) = (has_arrived is null))
        );

        create unique index ux_character_moves_open on character_moves (character_id) where ended_at is null;
        create index ix_character_moves_character_id on character_moves (character_id);
        create index ix_character_moves_unfinished on character_moves (started_at, id) where ended_at is null;
        create index ix_character_moves_ended_at on character_moves (ended_at, id) where ended_at is not null;
        create index ix_character_moves_unconfirmed on character_moves (from_group, ended_at, id)
            where has_arrived and confirmed_at is null and from_group is not null;

        create table character_holds (
            character_id uuid not null,
            source_id uuid not null,
            reason text not null,
            details jsonb not null,
            normalized_name text null,
            held_at timestamptz not null default clock_timestamp(),
            released_at timestamptz null,
            release_note text null,
            constraint pk_character_holds primary key (character_id, source_id),
            constraint ck_character_holds_release check ((released_at is null) = (release_note is null))
        );

        create index ix_character_holds_name on character_holds (normalized_name)
            where released_at is null and normalized_name is not null;

        create table closed_databases (
            name text primary key,
            closing_id uuid not null default gen_random_uuid(),
            closed_at timestamptz not null default clock_timestamp(),
            constraint ck_closed_databases_name check (name <> '')
        );

        create table shard_group_contacts (
            group_id text primary key,
            heard_at timestamptz not null
        );

        create table shard_group_reports (
            group_id text primary key,
            shards jsonb not null,
            session_lease_seconds integer not null,
            reported_at timestamptz not null,
            constraint ck_shard_group_reports_lease check (session_lease_seconds > 0)
        );

        create table social_tickets (
            account_id uuid primary key,
            session_id uuid not null,
            generation bigint generated always as identity,
            ticket_hash text not null unique,
            expires_at timestamptz not null
        );

        create index ix_social_tickets_expiry on social_tickets (expires_at);

        create table social_block_filters (
            account_id uuid primary key,
            revision bigint not null check (revision > 0),
            blocked uuid[] not null check (cardinality(blocked) <= 200)
        );

        create table social_account_changes (
            account_id uuid primary key,
            revision bigint generated always as identity
        );

        create index ix_social_account_changes_revision on social_account_changes (revision);
        """;
}
