using Dapper;
using Npgsql;

namespace Mmorpg.DirectoryService.Tests;

internal static class DatabaseReads
{
    public static async Task<string[]> ReadTextsAsync(this NpgsqlDataSource database, string sql, object? arguments = null)
    {
        await using var connection = await database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        return [.. await connection.QueryAsync<string>(sql, arguments)];
    }

    public static async Task<string> ReadTextAsync(this NpgsqlDataSource database, string sql)
    {
        return (await database.ReadTextsAsync(sql)).Single();
    }

    public static async Task ExecuteAsync(this NpgsqlDataSource database, string sql)
    {
        await using var connection = await database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await connection.ExecuteAsync(sql);
    }
}
