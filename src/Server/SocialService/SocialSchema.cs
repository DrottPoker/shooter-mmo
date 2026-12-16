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
}
