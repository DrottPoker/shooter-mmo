namespace Mmorpg.GameService.Accounts.Persistence;

internal static class ChatMuteMigration
{
    public const string Id = "202612160900_account_chat_mute";

    public const string Sql = """
        alter table accounts
            add column chat_muted_until timestamptz,
            add column chat_mute_reason text,
            add constraint ck_accounts_chat_mute check (
                (chat_muted_until is null and chat_mute_reason is null)
                or (chat_muted_until is not null and chat_mute_reason is not null
                    and chat_mute_reason ~ '^[a-z0-9_]{1,48}$'));
        """;
}
