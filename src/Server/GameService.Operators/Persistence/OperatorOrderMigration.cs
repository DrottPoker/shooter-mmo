namespace Mmorpg.GameService.Operators.Persistence;

internal static class OperatorOrderMigration
{
    public const string Id = "202612280910_operator_orders";

    // What operators ordered for a character, and what became of it. The id is the operation id of
    // the request and of the item operation that carries the order out.
    public const string Sql = """
        create table operator_orders (
            id uuid primary key,
            character_id uuid not null references characters(id) on delete cascade,
            kind text not null check (kind <> ''),
            amount bigint not null check (amount > 0),
            item_definition_id text null,
            reason text not null check (reason <> ''),
            status text not null default 'open',
            failure text null,
            created_at timestamptz not null default now(),
            ended_at timestamptz null,
            constraint ck_operator_orders_status check (status in ('open', 'done', 'failed', 'cancelled')),
            constraint ck_operator_orders_end check ((status = 'open') = (ended_at is null))
        );

        create index ix_operator_orders_character_id on operator_orders (character_id, created_at desc);

        create index ix_operator_orders_open on operator_orders (created_at) where status = 'open';
        """;
}
