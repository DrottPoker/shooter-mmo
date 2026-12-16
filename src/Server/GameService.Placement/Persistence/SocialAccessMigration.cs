namespace Mmorpg.GameService.Placement.Persistence;

internal static class SocialAccessMigration
{
    public const string Id = "202612161500_social_access";

    public const string Sql = """
        create table social_tickets (
            account_id uuid primary key,
            session_id uuid not null,
            generation bigint generated always as identity,
            ticket_hash text unique not null,
            expires_at timestamptz not null
        );

        create index ix_social_tickets_expiry on social_tickets (expires_at);

        create table social_block_filters (
            account_id uuid primary key,
            revision bigint not null check (revision > 0),
            blocked uuid[] not null check (cardinality(blocked) <= 200)
        );
        """;
}
