using Dapper;
using Mmorpg.GameService.Items.Persistence;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Items.Tests;

// The Iron Sword fits the off hand too, so its stored fingerprint is restamped and it gains the
// off-hand slot row that the catalog seeder writes for it. The fixture catalog has no Iron Sword,
// so each test stores one as the content catalog left it before, copied from the fixture sword.
public sealed class IronSwordOffHandMigrationTests
{
    private const string IronSword = "weapon.iron_sword";
    private const string OldFingerprint = "5ef67777a6bf9e234523ec5548fcc519ab9c225e15ae2fdf6e708dbc74d0c12e";
    private const string NewFingerprint = "1912b15f64d69968657c164a779d83fd243796972c4504a54891b44bcd8b7859";

    [PostgresIntegrationFact]
    public async Task RestampsTheIronSwordAndAddsItsOffHandSlotWithoutMovingAnItem()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await StoreIronSwordAsync(connection, OldFingerprint);
        var world = new ItemScenarioWorld(context);
        var owner = (await world.RegisterAsync("iron_sword_owner")).Character.Id;
        var inventoryId = (await world.LoadStateAsync(owner)).PermanentInventoryContainerId;
        var swordId = Guid.NewGuid();
        await connection.ExecuteAsync(
            """
            insert into item_instances (id, definition_id, quantity, container_id, container_slot_index)
            values (@ItemId, @DefinitionId, 1, @ContainerId, 0);
            """,
            new { ItemId = swordId, DefinitionId = IronSword, ContainerId = inventoryId });

        await world.ExecuteSqlAsync(IronSwordOffHandMigration.Sql);

        Assert.Equal(NewFingerprint, await FingerprintAsync(connection));
        Assert.Equal(["main_hand", "off_hand"], await EquipmentSlotsAsync(connection));
        Assert.Equal(
            (inventoryId, 0),
            await connection.QuerySingleAsync<(Guid, int)>(
                "select container_id, container_slot_index from item_instances where id = @ItemId;",
                new { ItemId = swordId }));

        // A second run finds the new fingerprint and changes nothing.
        await world.ExecuteSqlAsync(IronSwordOffHandMigration.Sql);

        Assert.Equal(NewFingerprint, await FingerprintAsync(connection));
        Assert.Equal(["main_hand", "off_hand"], await EquipmentSlotsAsync(connection));
    }

    // A definition stored with any other fingerprint is left to the catalog seeder's check.
    [PostgresIntegrationFact]
    public async Task KeepsAnIronSwordWithAnotherFingerprint()
    {
        const string Other = "0000000000000000000000000000000000000000000000000000000000000000";
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await StoreIronSwordAsync(connection, Other);

        await connection.ExecuteAsync(IronSwordOffHandMigration.Sql);

        Assert.Equal(Other, await FingerprintAsync(connection));
        Assert.Equal(["main_hand"], await EquipmentSlotsAsync(connection));
    }

    // A database without an Iron Sword gains no row.
    [PostgresIntegrationFact]
    public async Task ChangesNothingWithoutAnIronSword()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();

        await connection.ExecuteAsync(IronSwordOffHandMigration.Sql);

        Assert.Empty(await EquipmentSlotsAsync(connection));
        Assert.Null(await FingerprintAsync(connection));
    }

    // The Iron Sword as the content catalog stored it before: a main-hand weapon.
    private static async Task StoreIronSwordAsync(NpgsqlConnection connection, string fingerprint)
    {
        await connection.ExecuteAsync(
            """
            create temporary table iron_sword as
            select * from item_definitions where id = 'fixture.sword';
            update iron_sword set id = @DefinitionId, structural_fingerprint = @Fingerprint;
            insert into item_definitions select * from iron_sword;
            drop table iron_sword;
            insert into item_definition_equipment_slots (definition_id, equipment_slot_id)
            values (@DefinitionId, 'main_hand');
            """,
            new { DefinitionId = IronSword, Fingerprint = fingerprint });
    }

    private static Task<string?> FingerprintAsync(NpgsqlConnection connection)
    {
        return connection.QuerySingleOrDefaultAsync<string>(
            "select structural_fingerprint from item_definitions where id = @DefinitionId;",
            new { DefinitionId = IronSword });
    }

    private static async Task<string[]> EquipmentSlotsAsync(NpgsqlConnection connection)
    {
        return (await connection.QueryAsync<string>(
            """
            select equipment_slot_id
            from item_definition_equipment_slots
            where definition_id = @DefinitionId
            order by equipment_slot_id;
            """,
            new { DefinitionId = IronSword })).ToArray();
    }
}
