using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Opening;

// The entries of the characters, as the opening check reads and corrects them.
internal sealed class DirectoryEntries(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<Guid>> ReadIdsAsync(Guid after, int maximum, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            "select id from account_characters where id > @After and deleted_at is null order by id limit @Maximum;",
            new { After = after, Maximum = maximum },
            cancellationToken: cancellationToken))).AsList();
    }

    public async Task<IReadOnlyList<Guid>> FindUnknownAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            """
            select listed.id
            from unnest(@CharacterIds::uuid[]) as listed(id)
            where not exists (select 1 from account_characters character where character.id = listed.id)
            order by listed.id;
            """,
            new { CharacterIds = characterIds.ToArray() },
            cancellationToken: cancellationToken))).AsList();
    }

    public async Task<IReadOnlyDictionary<Guid, DirectoryEntry>> FindAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        var parameters = new { CharacterIds = characterIds.ToArray() };
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead, cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        var entries = batch.Query<EntryRow>(
            """
            select character.id as "Id",
                   character.home_group as "HomeGroup",
                   character.home_number as "HomeNumber",
                   greatest(character.home_number, coalesce(character.last_move_number, 0)) as "LastNumber",
                   preview.home_number as "PreviewNumber",
                   character.birth_look is not null and exists (
                       select 1 from character_moves birth
                       where birth.character_id = character.id
                         and birth.from_group is null
                         and birth.has_arrived
                         and birth.to_number = character.home_number) as "IsBornAtHome"
            from account_characters character
            left join account_character_previews preview on preview.character_id = character.id
            where character.id = any(@CharacterIds) and character.deleted_at is null;
            """,
            parameters);
        var moves = batch.Query<OpenMove>(OpenMove.Sql + "\n  and move.character_id = any(@CharacterIds);", parameters);
        await batch.ExecuteAsync(cancellationToken);
        var open = moves.Value.ToDictionary(move => move.CharacterId);
        return entries.Value.ToDictionary(
            entry => entry.Id,
            entry => new DirectoryEntry(
                entry.Id,
                entry.HomeGroup,
                entry.HomeNumber,
                entry.LastNumber,
                entry.PreviewNumber,
                entry.IsBornAtHome,
                open.GetValueOrDefault(entry.Id)));
    }

    // Writes the home that was found, ends the move that is over, and starts the one that brings the
    // character where it belongs, unless the entry changed since it was read. A preview of a home
    // that was lost would count as the newest for good, so it goes.
    public async Task CorrectAsync(
        DirectoryEntry entry,
        EntryCorrection correction,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var lastNumber = Math.Max(entry.LastNumber, correction.HighestNumber) + (correction.Start is null ? 0 : 1);
        var parameters = new
        {
            entry.CharacterId,
            entry.HomeGroup,
            entry.HomeNumber,
            entry.LastNumber,
            EndedMoveId = correction.Ended?.MoveId,
            correction.HasArrived,
            NewHomeGroup = correction.Home?.GroupId,
            NewHomeNumber = correction.Home?.Number ?? 0,
            NewLastNumber = lastNumber,
            correction.Start?.MoveId,
            correction.Start?.PackageMoveId,
            correction.Start?.ToGroup
        };
        var isCorrected = await connection.ExecuteAsync(new CommandDefinition(
            """
            update account_characters character
            set home_group = @NewHomeGroup,
                home_number = @NewHomeNumber,
                last_move_number = @NewLastNumber
            where character.id = @CharacterId
              and character.home_group is not distinct from @HomeGroup
              and character.home_number = @HomeNumber
              and greatest(character.home_number, coalesce(character.last_move_number, 0)) = @LastNumber
              and (select move.id from character_moves move
                   where move.character_id = character.id and move.ended_at is null)
                  is not distinct from @EndedMoveId;
            """,
            parameters,
            transaction,
            cancellationToken: cancellationToken)) == 1;
        if (!isCorrected)
        {
            return;
        }

        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        batch.Execute(
            """
            update character_moves
            set ended_at = clock_timestamp(), has_arrived = @HasArrived
            where id = @EndedMoveId and ended_at is null;
            """,
            parameters);
        batch.Execute(
            "delete from account_character_previews where character_id = @CharacterId and home_number > @NewHomeNumber;",
            parameters);
        if (correction.Start is not null)
        {
            batch.Execute(
                """
                insert into character_moves (
                    id, character_id, from_group, from_number, to_group, to_number, package_move_id)
                values (
                    @MoveId, @CharacterId, @NewHomeGroup, @NewHomeNumber, @ToGroup, @NewLastNumber, @PackageMoveId);
                """,
                parameters);
        }

        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // Takes in a character that a group reports, with the home that was found. False when its
    // account is not here, or its name belongs to another character.
    public async Task<bool> RegisterAsync(
        CharacterEvidence character,
        FoundHome home,
        long highestNumber,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(
            """
            insert into account_characters (
                id, account_id, name, normalized_name, home_group, home_number, last_move_number, created_at)
            select @CharacterId, account.id, @Name, @NormalizedName, @HomeGroup, @HomeNumber, @LastNumber, @CreatedAt
            from accounts account
            where account.id = @AccountId
            on conflict do nothing;
            """,
            new
            {
                character.CharacterId,
                character.AccountId,
                character.Name,
                character.NormalizedName,
                character.CreatedAt,
                HomeGroup = home.GroupId,
                HomeNumber = home.Number,
                LastNumber = highestNumber
            },
            cancellationToken: cancellationToken)) == 1;
    }

    private sealed record EntryRow(
        Guid Id,
        string? HomeGroup,
        long HomeNumber,
        long LastNumber,
        long? PreviewNumber,
        bool IsBornAtHome);
}
