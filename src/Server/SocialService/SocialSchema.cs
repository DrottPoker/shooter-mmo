using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.SocialService;

internal static class SocialSchema
{
    public static readonly DatabaseMigration Initial = new("202612161500_social_foundation", """
        create table preferences (
            account_id uuid primary key,
            visibility text not null default 'visible' check (visibility in ('visible', 'dnd', 'invisible')),
            last_visible timestamptz,
            revision bigint not null default 0,
            acknowledged bigint not null default 0 check (acknowledged <= revision)
        );
        create index pending_filters on preferences (account_id) where acknowledged < revision;

        -- A request becomes a friendship in place. Only one edge may exist in either direction.
        create table contacts (
            id uuid primary key,
            sender uuid not null,
            recipient uuid not null check (recipient <> sender),
            sender_name text not null,
            recipient_name text not null,
            expires_at timestamptz default now() + interval '30 days',
            friends_since timestamptz,
            check ((friends_since is null) <> (expires_at is null))
        );
        create unique index contact_pair on contacts (least(sender, recipient), greatest(sender, recipient));
        create index contacts_sent on contacts (sender);
        create index contacts_received on contacts (recipient);
        create index expiring_requests on contacts (expires_at) where expires_at is not null;

        create table blocks (
            id uuid primary key,
            owner uuid not null,
            target uuid not null check (owner <> target),
            name text not null,
            unique (owner, target)
        );
        """);

    public static readonly DatabaseMigration Mail = new("202612161900_private_messages", """
        alter table preferences add column everyone boolean not null default false;
        alter table preferences add column next_send timestamptz;

        create table conversations (
            id uuid primary key default gen_random_uuid(),
            a uuid not null,
            b uuid not null check (a < b),
            actor_a uuid,
            actor_b uuid,
            name_a text not null,
            name_b text not null,
            muted_a boolean not null default false,
            muted_b boolean not null default false,
            latest bigint not null,
            updated timestamptz not null default now(),
            check ((actor_a is null) = (actor_b is null)),
            unique nulls not distinct (a, b, actor_a, actor_b)
        );
        create index inbox_a on conversations (a, latest desc);
        create index inbox_b on conversations (b, latest desc);
        create index inactive_threads on conversations (updated);

        create sequence mail_order;
        create table private_messages (
            id uuid primary key default gen_random_uuid(),
            position bigint not null unique,
            conversation uuid not null references conversations(id),
            sender uuid not null,
            recipient uuid not null check (sender <> recipient),
            send_id uuid not null,
            address text not null,
            author text not null,
            body text not null check (length(body) between 1 and 500),
            sent timestamptz not null default now(),
            receipt smallint not null default 0 check (receipt between 0 and 2),
            published smallint not null default 0 check (published between 0 and receipt),
            unique (sender, send_id)
        );
        create index conversation_page on private_messages (conversation, position desc);
        create index incoming_unread on private_messages (recipient, conversation, sent) where receipt < 2;
        create index awaiting_delivery on private_messages (recipient, position) where receipt = 0;
        create index outgoing_recent on private_messages (sender, sent desc);
        create index message_expiry on private_messages (sent);

        create view mailboxes as
            select id, a as owner, b as other, actor_a as actor, actor_b as target,
                   name_a as own, name_b as name, muted_a as muted, latest, updated from conversations
            union all
            select id, b, a, actor_b, actor_a, name_b, name_a, muted_b, latest, updated from conversations;
        """);

    // How several instances work together. Every row describes what runs now, so none is worth a backup.
    public static readonly DatabaseMigration Instances = new("202612260100_social_instances", """
        create table instances (
            id uuid primary key,
            beat bigint not null default 0,
            seen timestamptz not null default now(),
            dead boolean not null default false,
            lost boolean not null default false
        );

        -- The account's one connection. Only presence changes in place, so no index holds it.
        create table connections (
            account_id uuid primary key,
            id uuid not null,
            instance uuid not null,
            session uuid not null,
            generation bigint not null,
            version smallint not null,
            away boolean not null default false,
            known boolean not null default true,
            character text,
            shard text,
            shard_id text
        ) with (fillfactor = 70);
        create index connections_of_instance on connections (instance);

        -- What an instance has to look at. A note never says what is true, only where to look.
        create table notes (
            id bigint generated always as identity primary key,
            instance uuid not null,
            kind smallint not null,
            accounts uuid[] not null,
            revisions bigint[],
            about uuid
        ) with (autovacuum_vacuum_scale_factor = 0, autovacuum_vacuum_threshold = 5000);
        create index notes_of_instance on notes (instance, id);

        -- A closed offer stays for its minute, because the limits count it.
        create table shard_offers (
            id uuid primary key default gen_random_uuid(),
            friendship uuid not null,
            source uuid not null,
            target uuid not null,
            source_connection uuid not null,
            target_connection uuid not null,
            character text not null,
            shard text not null,
            shard_id text not null,
            created timestamptz not null default now(),
            open boolean not null default true
        );
        create index offers_sent on shard_offers (source, created);
        create index offers_received on shard_offers (target) where open;
        create index offer_expiry on shard_offers (created);
        """);

    public static IReadOnlyList<DatabaseMigration> All { get; } = [Initial, Mail, Instances];
}
