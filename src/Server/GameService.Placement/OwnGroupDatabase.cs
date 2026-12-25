using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Ties the database to one Shard Group. The first migrate writes the group of its settings down, and
// a service of another group is refused from then on. Without it two groups whose connection strings
// were swapped would play on with each other's characters.
internal sealed class OwnGroupDatabase(NpgsqlDataSource dataSource, OwnShardGroup group)
    : IDatabaseOwnerCheck, IDatabaseSeeder
{
    private const string Table = "shard_group_identity";

    public async Task EnsureOwnAsync(CancellationToken cancellationToken)
    {
        if (await ReadOwnerAsync(cancellationToken) is { } owner
            && !string.Equals(owner, group.Id, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The database in ConnectionStrings:Postgres belongs to the Shard Group {owner}, and Directory:ShardGroupId is {group.Id}. "
                + "Correct the one that is wrong. GameService changes nothing there.");
        }
    }

    public async Task<IReadOnlyList<string>> PlanAsync(CancellationToken cancellationToken)
    {
        return await ReadOwnerAsync(cancellationToken) is null ? [Claim()] : [];
    }

    public async Task<IReadOnlyList<string>> SeedAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var claimed = await connection.ExecuteAsync(new CommandDefinition(
            $"insert into {Table} (group_id) values (@Id) on conflict do nothing;",
            new { group.Id },
            cancellationToken: cancellationToken));
        return claimed == 1 ? [Claim()] : [];
    }

    private string Claim()
    {
        return $"Shard Group: the database belongs to {group.Id} from now on.";
    }

    private async Task<string?> ReadOwnerAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await PostgresCatalog.TableExistsAsync(connection, Table, cancellationToken)
            ? await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
                $"select group_id from {Table};", cancellationToken: cancellationToken))
            : null;
    }
}
