using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;
using Npgsql;

namespace Mmorpg.GameService.Characters.Moves;

// What the group knows of its characters, for the opening check. Every character that was ever here
// has its row, also one that moved away.
internal sealed class CharacterEvidenceReader(NpgsqlDataSource dataSource, RetentionOptions retention)
{
    // One snapshot, so a character is never seen between its rows and its package.
    public async Task<IReadOnlyList<CharacterEvidence>> FindAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(characterIds);
        var parameters = new
        {
            CharacterIds = characterIds.ToArray(),
            WindowSeconds = retention.ItemHistory.TotalSeconds
        };
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead, cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        var characters = batch.Query<CharacterRow>(
            $"""
            select id as "Id",
                   account_id as "AccountId",
                   name as "Name",
                   normalized_name as "NormalizedName",
                   created_at as "CreatedAt",
                   home_number as "HomeNumber",
                   {CharactersSql.Active} as "LivesHere"
            from characters
            where id = any(@CharacterIds)
            order by id;
            """,
            parameters);

        // A row without a checksum has a home number and no package that somebody sealed.
        var packages = batch.Query<PackageRow>(
            """
            select move_id as "MoveId",
                   character_id as "CharacterId",
                   is_set_aside as "IsSetAside",
                   false as "HasArrived",
                   settled_at is not null as "IsSettled",
                   home_number as "HomeNumber",
                   to_group as "ToGroup",
                   checksum as "Checksum"
            from character_departures
            where character_id = any(@CharacterIds)
            union all
            select move_id, character_id, false, true, true, home_number, null,
                   case
                       when kind = 'full' and arrived_at > now() - make_interval(secs => @WindowSeconds) then checksum
                   end
            from character_arrivals
            where character_id = any(@CharacterIds);
            """,
            parameters);
        await batch.ExecuteAsync(cancellationToken);

        var ofCharacter = packages.Value.ToLookup(package => package.CharacterId);
        return characters.Value
            .Select(character => new CharacterEvidence(
                character.Id,
                character.AccountId,
                character.Name,
                character.NormalizedName,
                character.CreatedAt,
                character.LivesHere ? character.HomeNumber : null,
                ofCharacter[character.Id].Select(package => package.HomeNumber).Append(character.HomeNumber).Max(),
                ofCharacter[character.Id]
                    .Where(package => package.Checksum is not null)
                    .Select(package => new PackageEvidence(
                        package.MoveId,
                        package.Role,
                        package.HomeNumber,
                        package.ToGroup,
                        package.Checksum!,
                        package.IsSettled))
                    .ToArray()))
            .ToArray();
    }

    private sealed record CharacterRow(
        Guid Id,
        Guid AccountId,
        string Name,
        string NormalizedName,
        DateTime CreatedAt,
        long HomeNumber,
        bool LivesHere);

    private sealed record PackageRow(
        Guid MoveId,
        Guid CharacterId,
        bool IsSetAside,
        bool HasArrived,
        bool IsSettled,
        long HomeNumber,
        string? ToGroup,
        string? Checksum)
    {
        public PackageRole Role => HasArrived ? PackageRole.Arrived
            : IsSetAside ? PackageRole.SetAside
            : PackageRole.Sealed;
    }
}
