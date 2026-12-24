namespace Mmorpg.GameService.Placement.Persistence;

internal static class EndedLoginTicketMigration
{
    public const string Id = "202612240940_ended_login_tickets";

    // A ticket is pending only while its login is valid, so its consume asks nothing about the
    // login. GameService from before the directory does not keep that rule: it writes a ticket for a
    // login that ended after its request began, and it marks the simulation sessions of an ended
    // login before it uses up the tickets, so the session of a consume that is under way is missed.
    // While such a process runs beside this release, or after a rollback to it, the triggers keep
    // the rule for it. A ticket of an ended login is stored as used up, and the end of a login uses
    // up its tickets first. A login of this release does both itself. A later release that cannot
    // be rolled back past this one drops the triggers, which cross the directory seam.
    //
    // The logins are locked before the tickets, as a login that runs meanwhile locks them.
    public const string Sql = """
        create function use_up_tickets_with_login() returns trigger
        language plpgsql
        as $$
        begin
            update simulation_join_tickets
            set consumed_at = now(),
                transport_key = null
            where account_session_id = new.id
              and consumed_at is null;
            return null;
        end;
        $$;

        create trigger use_up_tickets_with_login
        after update of revoked_at on account_sessions
        for each row
        when (old.revoked_at is null and new.revoked_at is not null)
        execute function use_up_tickets_with_login();

        create function use_up_ticket_of_ended_login() returns trigger
        language plpgsql
        as $$
        begin
            if exists (
                select 1 from account_sessions
                where id = new.account_session_id and revoked_at is not null)
            then
                new.consumed_at := now();
                new.transport_key := null;
            end if;
            return new;
        end;
        $$;

        create trigger use_up_ticket_of_ended_login
        before insert on simulation_join_tickets
        for each row execute function use_up_ticket_of_ended_login();
        """;
}
