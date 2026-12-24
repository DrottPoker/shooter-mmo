using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Items.Persistence;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Mmorpg.WorldData.Items;
using Npgsql;

namespace Mmorpg.GameService.Items.Tests;

public sealed class ItemPersistenceIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task CatalogMirrorIsCompleteTransactionalAndIdempotent()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var catalog = await ItemCatalogRuntimeLoader.LoadAsync(
            context.CatalogSource.RuntimeCatalogPath,
            CancellationToken.None);

        await using var connection = await context.DataSource.OpenConnectionAsync();

        Assert.Equal(
            catalog.Revision,
            await connection.ExecuteScalarAsync<string>(
                "select revision from item_catalog_revisions where is_current;"));
        Assert.Equal(
            catalog.Categories.Length,
            await connection.ExecuteScalarAsync<int>("select count(*) from item_categories;"));
        Assert.Equal(
            catalog.Tags.Length,
            await connection.ExecuteScalarAsync<int>("select count(*) from item_tags;"));
        Assert.Equal(
            catalog.EquipmentSlots.Length,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from equipment_slots where is_active;"));
        // The schema seeds the original slots; the catalog retires the ones it no longer uses.
        Assert.Equal(
            catalog.Retired.EquipmentSlots,
            (await connection.QueryAsync<string>(
                "select id from equipment_slots where not is_active order by id;")).ToArray());
        Assert.Equal(
            catalog.EquipmentSlots.Select(slot => slot.Id),
            await connection.QueryAsync<string>(
                "select id from equipment_slots where is_active order by display_order;"));
        Assert.Equal(
            catalog.Definitions.Length,
            await connection.ExecuteScalarAsync<int>("select count(*) from item_definitions;"));
        Assert.Equal(
            catalog.Definitions.Sum(definition => definition.Tags.Length),
            await connection.ExecuteScalarAsync<int>("select count(*) from item_definition_tags;"));
        Assert.Equal(
            catalog.Definitions.Sum(definition => definition.EquipmentSlots.Length),
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from item_definition_equipment_slots;"));
        Assert.Equal(
            catalog.Definitions.Sum(definition => definition.BlockedEquipmentSlots.Length),
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from item_definition_blocked_equipment_slots;"));
        Assert.Equal(
            catalog.Definitions.Sum(definition => definition.DefaultPolicies.Length),
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from item_definition_default_policies;"));
        Assert.Equal(
            catalog.Definitions.Count(definition => definition.Bag is not null),
            await connection.ExecuteScalarAsync<int>("select count(*) from bag_definitions;"));
        Assert.Equal(
            catalog.Definitions.Sum(definition => definition.Bag?.Slots.Length ?? 0),
            await connection.ExecuteScalarAsync<int>("select count(*) from bag_definition_slots;"));
        Assert.Equal(
            catalog.Definitions.Sum(definition =>
                definition.Bag?.Slots.Sum(slot => slot.AcceptedTags.Length) ?? 0),
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from bag_definition_slot_tags;"));

        await connection.ExecuteAsync(
            """
            delete from item_definition_tags
            where definition_id = 'fixture.ore'
              and tag_id = 'material';
            """);
        await context.ItemCatalogSeeder.SeedAsync(CancellationToken.None);

        Assert.Equal(
            1,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from item_catalog_revisions;"));
        Assert.Equal(
            1,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from item_catalog_revisions where is_current;"));
        Assert.Equal(
            catalog.Definitions.Sum(definition => definition.Tags.Length),
            await connection.ExecuteScalarAsync<int>("select count(*) from item_definition_tags;"));
    }

    // A character from before the item foundation has no item state. The backfill migration
    // creates it once, after the catalog it needs was mirrored, and a start no longer looks.
    [PostgresIntegrationFact]
    public async Task TheBackfillMigrationCreatesCompleteItemStateOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        var schema = context.Services.GetRequiredService<ServiceSchema>();
        var runner = context.Services.GetRequiredService<DatabaseMigrationRunner>();
        var accountId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        await runner.ApplyAsync(
            schema.Migrations.Where(migration =>
                string.CompareOrdinal(migration.Id, CharacterItemStateBackfillMigration.Id) < 0),
            CancellationToken.None);

        // Today's seeder asks the packages of moved characters, which this database has no tables for
        // yet.
        await context.ExecuteAsync(
            """
            create table character_departures (content text, needs jsonb, is_set_aside boolean);
            create table character_arrivals (content text, needs jsonb);
            """);
        await context.ItemCatalogSeeder.SeedAsync(CancellationToken.None);
        await context.ExecuteAsync("drop table character_departures; drop table character_arrivals;");

        await using (var connection = await context.DataSource.OpenConnectionAsync())
        {
            await connection.ExecuteAsync(
                """
                insert into accounts (
                    id,
                    email,
                    normalized_email,
                    username,
                    normalized_username,
                    password_hash)
                values (
                    @AccountId,
                    'legacy@example.com',
                    'LEGACY@EXAMPLE.COM',
                    'legacy_player',
                    'LEGACY_PLAYER',
                    'legacy-hash');

                insert into characters (id, account_id, name, normalized_name)
                values (@CharacterId, @AccountId, 'Legacy Hero', 'LEGACY HERO');
                """,
                new { AccountId = accountId, CharacterId = characterId });
        }

        // The import of DirectoryService takes the accounts away before the last migration.
        var applied = (await runner.ApplyAsync(
            DirectoryInOneDatabase.SchemaOfAnOldGame().Migrations, CancellationToken.None)).Applied;
        await context.ExecuteAsync("truncate accounts cascade;");
        var first = await LoadBootstrapSnapshotAsync(context, characterId);

        Assert.Equal(0, first.Revision);
        Assert.Equal(0, first.CarriedWeight);
        Assert.Equal(200, first.BaseCarryCapacity);
        Assert.Equal(200, first.CarryCapacity);
        Assert.Equal(20, first.PermanentInventoryCapacity);
        Assert.Equal(40, first.BankCapacity);
        Assert.Null(first.RecoveryStorageCapacity);
        Assert.Equal(20, first.PermanentInventorySlots);
        Assert.Equal(40, first.BankSlots);
        Assert.Equal(0, first.RecoveryStorageSlots);
        Assert.Contains(CharacterItemStateBackfillMigration.Id, applied);

        await context.DatabaseInitializer.InitializeAsync(CancellationToken.None);
        var second = await LoadBootstrapSnapshotAsync(context, characterId);

        Assert.Equal(first, second);

        await using var verificationConnection = await context.DataSource.OpenConnectionAsync();
        Assert.Equal(
            3,
            await verificationConnection.ExecuteScalarAsync<int>(
                """
                select count(*)
                from item_containers
                where owner_character_id = @CharacterId
                  and lifecycle = 'active'
                  and container_type in (
                      'permanent_inventory',
                      'bank',
                      'recovery_storage');
                """,
                new { CharacterId = characterId }));
        Assert.Equal(
            0,
            await verificationConnection.ExecuteScalarAsync<int>(
                """
                select count(*)
                from (
                    select owner_character_id, container_type
                    from item_containers
                    where owner_character_id is not null
                      and lifecycle = 'active'
                    group by owner_character_id, container_type
                    having count(*) <> 1
                ) duplicates;
                """));
        Assert.Equal(
            0,
            await verificationConnection.ExecuteScalarAsync<int>(
                """
                select count(*)
                from characters character
                left join character_item_states state on state.character_id = character.id
                where character.deleted_at is null
                  and state.character_id is null;
                """));
    }

    // The catalog decides item weights, so the carry recompute runs only for a catalog revision
    // that it has not completed for: a start with unchanged content leaves even a stale weight.
    [PostgresIntegrationFact]
    public async Task TheCarryRecomputeRunsOnlyForANewCatalogRevisionAndRecordsIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync(
            "legacy-equipped-weight@example.com",
            "legacy_equipped_weight",
            "Legacy Equipped Weight");
        var snapshotResult = await context.ItemQueryService.GetCharacterInventoryAsync(
            player.Registration.AccountId,
            player.Character.Id,
            CancellationToken.None);
        Assert.True(snapshotResult.Succeeded, snapshotResult.Error?.Message);
        var snapshot = snapshotResult.Value!;
        var grant = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForAccount(player.Registration.AccountId),
                new GrantItemCommand(
                    player.Character.Id,
                    snapshot.ItemStateRevision,
                    "fixture.sword",
                    1,
                    snapshot.PermanentInventory.ContainerId,
                    0)),
            CancellationToken.None);
        Assert.True(grant.Succeeded, grant.Error?.Message);
        var sword = Assert.Single(grant.ItemRevisions);
        var equip = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<EquipItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForAccount(player.Registration.AccountId),
                new EquipItemCommand(
                    player.Character.Id,
                    Assert.Single(grant.CharacterRevisions).Revision,
                    sword.ItemInstanceId,
                    sword.Revision,
                    "main_hand")),
            CancellationToken.None);
        Assert.True(equip.Succeeded, equip.Error?.Message);
        Assert.Equal(0, Assert.Single(equip.CharacterRevisions).CarriedWeight);

        await context.ExecuteAsync(
            $"""
            update character_item_states
            set carried_weight = 25
            where character_id = '{player.Character.Id}';
            """);
        var stale = await LoadBootstrapSnapshotAsync(context, player.Character.Id);
        Assert.Equal(25, stale.CarriedWeight);

        var unchanged = await context.DatabaseInitializer.InitializeAsync(CancellationToken.None);
        Assert.Equal(stale, await LoadBootstrapSnapshotAsync(context, player.Character.Id));
        Assert.Empty(unchanged.SeedChanges);

        // The recompute last ran for another catalog revision, as after a catalog change.
        await context.ExecuteAsync(
            "update item_data_steps set revision = 'an-older-catalog-revision' where id = 'carry_state_recompute';");
        var recomputed = await context.DatabaseInitializer.InitializeAsync(CancellationToken.None);
        var reconciled = await LoadBootstrapSnapshotAsync(context, player.Character.Id);
        Assert.Equal(0, reconciled.CarriedWeight);
        Assert.Equal(stale.Revision + 1, reconciled.Revision);
        Assert.Equal(
            [$"Carry state: recomputed every character for item catalog revision {PostgresIntegrationTestContext.FixtureItemCatalogRevision}; 1 changed."],
            recomputed.SeedChanges);
        Assert.Equal(
            PostgresIntegrationTestContext.FixtureItemCatalogRevision,
            await context.ExecuteScalarStringAsync(
                "select revision from item_data_steps where id = 'carry_state_recompute';"));

        await context.DatabaseInitializer.InitializeAsync(CancellationToken.None);
        Assert.Equal(reconciled, await LoadBootstrapSnapshotAsync(context, player.Character.Id));
    }

    [PostgresIntegrationFact]
    public async Task CharacterCreationCommitsCharacterAndCompleteItemStateTogether()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();

        var snapshot = await LoadBootstrapSnapshotAsync(context, player.Character.Id);

        Assert.Equal(200, snapshot.BaseCarryCapacity);
        Assert.Equal(200, snapshot.CarryCapacity);
        Assert.Equal(20, snapshot.PermanentInventorySlots);
        Assert.Equal(40, snapshot.BankSlots);
        Assert.Equal(0, snapshot.RecoveryStorageSlots);
    }

    [PostgresIntegrationFact]
    public async Task ACharacterWhoseItemsCannotBeCreatedWaitsForItsHome()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var registration = await context.AccountService.RegisterAsync(
            new RegisterAccountRequest(
                "waiting@example.com",
                "waiting_player",
                "TestPass123!"),
            CancellationToken.None);
        Assert.True(registration.Succeeded, registration.Error?.Message);

        var revision = await context.ExecuteScalarStringAsync(
            "update item_catalog_revisions set is_current = false where is_current returning revision;");

        var created = await context.CharacterService.CreateAsync(
            registration.Value!.AccountId,
            new CreateCharacterRequest("Waiting Hero"),
            CancellationToken.None);

        // The group keeps nothing of the character, and the directory keeps its name and look.
        Assert.True(created.Succeeded, created.Error?.Message);
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from characters where name = 'Waiting Hero';"));
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from item_containers;"));

        await context.ExecuteAsync(
            $"""
            update item_catalog_revisions set is_current = true where revision = '{revision}';
            update character_moves set started_at = started_at - interval '1 minute';
            """);
        Assert.Equal(1, await context.Services.GetRequiredService<CharacterMoves>().ResumeAsync(CancellationToken.None));

        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from character_item_states where character_id = '{created.Value!.Id}';"));
    }

    [PostgresIntegrationFact]
    public async Task DuplicateEquipmentSlotContainerSlotBagBindingAndOperationIdAreRejected()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var inventoryId = await connection.ExecuteScalarAsync<Guid>(
            """
            select permanent_inventory_container_id
            from character_item_states
            where character_id = @CharacterId;
            """,
            new { CharacterId = player.Character.Id });

        await connection.ExecuteAsync(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                equipped_character_id,
                equipment_slot_id)
            values (
                @ItemId,
                'fixture.sword',
                1,
                @CharacterId,
                'main_hand');
            """,
            new { ItemId = Guid.NewGuid(), CharacterId = player.Character.Id });
        var duplicateEquipment = await Assert.ThrowsAsync<PostgresException>(() =>
            connection.ExecuteAsync(
                """
                insert into item_instances (
                    id,
                    definition_id,
                    quantity,
                    equipped_character_id,
                    equipment_slot_id)
                values (
                    @ItemId,
                    'fixture.sword',
                    1,
                    @CharacterId,
                    'main_hand');
                """,
                new { ItemId = Guid.NewGuid(), CharacterId = player.Character.Id }));
        AssertConstraint(duplicateEquipment, "ux_item_instances_equipment_slot");

        await connection.ExecuteAsync(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@ItemId, 'fixture.ore', 1, @ContainerId, 0);
            """,
            new { ItemId = Guid.NewGuid(), ContainerId = inventoryId });
        var duplicateContainerSlot = await Assert.ThrowsAsync<PostgresException>(() =>
            connection.ExecuteAsync(
                """
                insert into item_instances (
                    id,
                    definition_id,
                    quantity,
                    container_id,
                    container_slot_index)
                values (@ItemId, 'fixture.potion', 1, @ContainerId, 0);
                """,
                new { ItemId = Guid.NewGuid(), ContainerId = inventoryId }));
        AssertConstraint(duplicateContainerSlot, "ux_item_instances_container_slot");

        var bagItemId = Guid.NewGuid();
        await connection.ExecuteAsync(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@ItemId, 'fixture.pack', 1, @ContainerId, 1);
            """,
            new { ItemId = bagItemId, ContainerId = inventoryId });
        await connection.ExecuteAsync(
            """
            insert into item_containers (
                id,
                container_type,
                bound_bag_item_instance_id,
                slot_capacity)
            values (@ContainerId, 'bag_contents', @BagItemId, 7);
            """,
            new { ContainerId = Guid.NewGuid(), BagItemId = bagItemId });
        var duplicateBagBinding = await Assert.ThrowsAsync<PostgresException>(() =>
            connection.ExecuteAsync(
                """
                insert into item_containers (
                    id,
                    container_type,
                    bound_bag_item_instance_id,
                    slot_capacity)
                values (@ContainerId, 'bag_contents', @BagItemId, 7);
                """,
                new { ContainerId = Guid.NewGuid(), BagItemId = bagItemId }));
        AssertConstraint(duplicateBagBinding, "ux_item_containers_bound_bag");

        var operationId = Guid.NewGuid();
        await connection.ExecuteAsync(
            """
            insert into item_operations (
                operation_id,
                actor_account_id,
                actor_character_id,
                operation_kind,
                request_hash,
                request_payload)
            values (
                @OperationId,
                @AccountId,
                @CharacterId,
                'test',
                @RequestHash,
                '{}'::jsonb);
            """,
            new
            {
                OperationId = operationId,
                AccountId = player.Registration.AccountId,
                CharacterId = player.Character.Id,
                RequestHash = new string('0', 64)
            });
        var duplicateOperation = await Assert.ThrowsAsync<PostgresException>(() =>
            connection.ExecuteAsync(
                """
                insert into item_operations (
                    operation_id,
                    operation_kind,
                    request_hash,
                    request_payload)
                values (@OperationId, 'test', @RequestHash, '{}'::jsonb);
                """,
                new
                {
                    OperationId = operationId,
                    RequestHash = new string('1', 64)
                }));
        AssertConstraint(duplicateOperation, "item_operations_pkey");
    }

    [PostgresIntegrationFact]
    public async Task DeferrableOccupancyConstraintsSupportAtomicSlotAndEquipmentSwaps()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var inventoryId = await connection.ExecuteScalarAsync<Guid>(
            """
            select permanent_inventory_container_id
            from character_item_states
            where character_id = @CharacterId;
            """,
            new { CharacterId = player.Character.Id });
        var firstContainerItemId = Guid.NewGuid();
        var secondContainerItemId = Guid.NewGuid();
        var firstEquipmentItemId = Guid.NewGuid();
        var secondEquipmentItemId = Guid.NewGuid();

        await connection.ExecuteAsync(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values
                (@FirstContainerItemId, 'fixture.ore', 1, @ContainerId, 0),
                (@SecondContainerItemId, 'fixture.potion', 1, @ContainerId, 1);

            insert into item_instances (
                id,
                definition_id,
                quantity,
                equipped_character_id,
                equipment_slot_id)
            values
                (@FirstEquipmentItemId, 'fixture.sword', 1, @CharacterId, 'main_hand'),
                (@SecondEquipmentItemId, 'fixture.sword', 1, @CharacterId, 'off_hand');
            """,
            new
            {
                FirstContainerItemId = firstContainerItemId,
                SecondContainerItemId = secondContainerItemId,
                FirstEquipmentItemId = firstEquipmentItemId,
                SecondEquipmentItemId = secondEquipmentItemId,
                ContainerId = inventoryId,
                CharacterId = player.Character.Id
            });

        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await connection.ExecuteAsync(
                """
                set constraints
                    ux_item_instances_container_slot,
                    ux_item_instances_equipment_slot
                deferred;
                """,
                transaction: transaction);
            await connection.ExecuteAsync(
                """
                update item_instances
                set container_slot_index = 1
                where id = @FirstItemId;

                update item_instances
                set container_slot_index = 0
                where id = @SecondItemId;

                update item_instances
                set equipment_slot_id = 'off_hand'
                where id = @FirstEquipmentItemId;

                update item_instances
                set equipment_slot_id = 'main_hand'
                where id = @SecondEquipmentItemId;
                """,
                new
                {
                    FirstItemId = firstContainerItemId,
                    SecondItemId = secondContainerItemId,
                    FirstEquipmentItemId = firstEquipmentItemId,
                    SecondEquipmentItemId = secondEquipmentItemId
                },
                transaction);
            await transaction.CommitAsync();
        }

        Assert.Equal(
            1,
            await connection.ExecuteScalarAsync<int>(
                "select container_slot_index from item_instances where id = @ItemId;",
                new { ItemId = firstContainerItemId }));
        Assert.Equal(
            0,
            await connection.ExecuteScalarAsync<int>(
                "select container_slot_index from item_instances where id = @ItemId;",
                new { ItemId = secondContainerItemId }));
        Assert.Equal(
            "off_hand",
            await connection.ExecuteScalarAsync<string>(
                "select equipment_slot_id from item_instances where id = @ItemId;",
                new { ItemId = firstEquipmentItemId }));
        Assert.Equal(
            "main_hand",
            await connection.ExecuteScalarAsync<string>(
                "select equipment_slot_id from item_instances where id = @ItemId;",
                new { ItemId = secondEquipmentItemId }));
    }

    [PostgresIntegrationFact]
    public async Task InvalidLocationUnionAndNegativeRevisionsAreRejected()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var inventoryId = await connection.ExecuteScalarAsync<Guid>(
            """
            select permanent_inventory_container_id
            from character_item_states
            where character_id = @CharacterId;
            """,
            new { CharacterId = player.Character.Id });

        var missingLocation = await Assert.ThrowsAsync<PostgresException>(() =>
            connection.ExecuteAsync(
                """
                insert into item_instances (id, definition_id, quantity)
                values (@ItemId, 'fixture.ore', 1);
                """,
                new { ItemId = Guid.NewGuid() }));
        AssertCheckConstraint(missingLocation, "ck_item_instances_location_union");

        var duplicateLocation = await Assert.ThrowsAsync<PostgresException>(() =>
            connection.ExecuteAsync(
                """
                insert into item_instances (
                    id,
                    definition_id,
                    quantity,
                    container_id,
                    container_slot_index,
                    equipped_character_id,
                    equipment_slot_id)
                values (
                    @ItemId,
                    'fixture.sword',
                    1,
                    @ContainerId,
                    0,
                    @CharacterId,
                    'main_hand');
                """,
                new
                {
                    ItemId = Guid.NewGuid(),
                    ContainerId = inventoryId,
                    CharacterId = player.Character.Id
                }));
        AssertCheckConstraint(duplicateLocation, "ck_item_instances_location_union");

        var negativeItemRevision = await Assert.ThrowsAsync<PostgresException>(() =>
            connection.ExecuteAsync(
                """
                insert into item_instances (
                    id,
                    definition_id,
                    quantity,
                    revision,
                    container_id,
                    container_slot_index)
                values (@ItemId, 'fixture.ore', 1, -1, @ContainerId, 0);
                """,
                new { ItemId = Guid.NewGuid(), ContainerId = inventoryId }));
        AssertCheckConstraint(negativeItemRevision, "ck_item_instances_revision");

        var negativeStateRevision = await Assert.ThrowsAsync<PostgresException>(() =>
            connection.ExecuteAsync(
                """
                update character_item_states
                set revision = -1
                where character_id = @CharacterId;
                """,
                new { CharacterId = player.Character.Id }));
        AssertCheckConstraint(negativeStateRevision, "ck_character_item_states_revision");
    }

    [PostgresIntegrationFact]
    public async Task SchemaRepresentsCharacterBagRecoveryEquipmentAndCorpseCustody()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var containers = await connection.QuerySingleAsync<CharacterContainerIds>(
            """
            select
                permanent_inventory_container_id as "PermanentInventoryId",
                recovery_storage_container_id as "RecoveryStorageId"
            from character_item_states
            where character_id = @CharacterId;
            """,
            new { CharacterId = player.Character.Id });

        var bagItemId = Guid.NewGuid();
        await connection.ExecuteAsync(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@BagItemId, 'fixture.pack', 1, @InventoryId, 0);
            """,
            new { BagItemId = bagItemId, InventoryId = containers.PermanentInventoryId });
        var bagContainerId = Guid.NewGuid();
        await connection.ExecuteAsync(
            """
            insert into item_containers (
                id,
                container_type,
                bound_bag_item_instance_id,
                slot_capacity)
            values (@ContainerId, 'bag_contents', @BagItemId, 7);

            insert into item_container_slots (container_id, slot_index, slot_kind)
            values (@ContainerId, 0, 'general');

            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@ChildItemId, 'fixture.potion', 1, @ContainerId, 0);
            """,
            new
            {
                ContainerId = bagContainerId,
                BagItemId = bagItemId,
                ChildItemId = Guid.NewGuid()
            });

        var recoveryItemId = Guid.NewGuid();
        var deliveryId = Guid.NewGuid();
        await connection.ExecuteAsync(
            """
            insert into item_container_slots (container_id, slot_index, slot_kind)
            values (@RecoveryContainerId, 0, 'general');

            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@RecoveryItemId, 'fixture.letter', 1, @RecoveryContainerId, 0);

            insert into recovery_deliveries (
                id,
                character_id,
                recovery_storage_container_id,
                source_kind,
                source_event_id)
            values (
                @DeliveryId,
                @CharacterId,
                @RecoveryContainerId,
                'system_restoration',
                'representation-test');

            insert into recovery_delivery_items (
                recovery_delivery_id,
                item_instance_id,
                item_order)
            values (@DeliveryId, @RecoveryItemId, 0);
            """,
            new
            {
                RecoveryContainerId = containers.RecoveryStorageId,
                RecoveryItemId = recoveryItemId,
                DeliveryId = deliveryId,
                CharacterId = player.Character.Id
            });

        await connection.ExecuteAsync(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                equipped_character_id,
                equipment_slot_id)
            values (@ItemId, 'fixture.pickaxe', 1, @CharacterId, 'tool');
            """,
            new { ItemId = Guid.NewGuid(), CharacterId = player.Character.Id });

        var corpseContainerId = Guid.NewGuid();
        await connection.ExecuteAsync(
            """
            insert into item_containers (id, container_type, slot_capacity)
            values (@ContainerId, 'corpse_inventory', 1);

            insert into item_container_slots (container_id, slot_index, slot_kind)
            values (@ContainerId, 0, 'general');

            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@ItemId, 'fixture.ore', 1, @ContainerId, 0);
            """,
            new { ContainerId = corpseContainerId, ItemId = Guid.NewGuid() });

        Assert.Equal(
            5,
            await connection.ExecuteScalarAsync<int>("select count(*) from item_instances;"));
        Assert.Equal(
            0,
            await connection.ExecuteScalarAsync<int>(
                """
                select count(*)
                from item_instances
                where not (
                    (container_id is not null
                     and container_slot_index is not null
                     and equipped_character_id is null
                     and equipment_slot_id is null)
                    or
                    (container_id is null
                     and container_slot_index is null
                     and equipped_character_id is not null
                     and equipment_slot_id is not null));
                """));
    }

    [PostgresIntegrationFact]
    public async Task CharacterAndAccountDeletionFollowExplicitForeignKeyRules()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var containers = await connection.QuerySingleAsync<CharacterContainerIds>(
            """
            select
                permanent_inventory_container_id as "PermanentInventoryId",
                recovery_storage_container_id as "RecoveryStorageId"
            from character_item_states
            where character_id = @CharacterId;
            """,
            new { CharacterId = player.Character.Id });
        var itemId = Guid.NewGuid();
        var recoveryItemId = Guid.NewGuid();
        var bagItemId = Guid.NewGuid();
        var bagContainerId = Guid.NewGuid();
        var deliveryId = Guid.NewGuid();
        var operationId = Guid.NewGuid();

        await connection.ExecuteAsync(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@ItemId, 'fixture.ore', 1, @InventoryId, 0);

            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@BagItemId, 'fixture.pack', 1, @InventoryId, 1);

            insert into item_containers (
                id,
                container_type,
                bound_bag_item_instance_id,
                slot_capacity)
            values (@BagContainerId, 'bag_contents', @BagItemId, 7);

            insert into item_container_slots (container_id, slot_index, slot_kind)
            values (@BagContainerId, 0, 'general');

            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@BagChildItemId, 'fixture.arrow', 1, @BagContainerId, 0);

            insert into item_instances (
                id,
                definition_id,
                quantity,
                equipped_character_id,
                equipment_slot_id)
            values (@EquippedItemId, 'fixture.pickaxe', 1, @CharacterId, 'tool');

            insert into item_container_slots (container_id, slot_index, slot_kind)
            values (@RecoveryId, 0, 'general');

            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@RecoveryItemId, 'fixture.potion', 1, @RecoveryId, 0);

            insert into recovery_deliveries (
                id,
                character_id,
                recovery_storage_container_id,
                source_kind,
                source_event_id)
            values (
                @DeliveryId,
                @CharacterId,
                @RecoveryId,
                'system_restoration',
                'delete-test');

            insert into recovery_delivery_items (
                recovery_delivery_id,
                item_instance_id,
                item_order)
            values (@DeliveryId, @RecoveryItemId, 0);

            insert into item_operations (
                operation_id,
                actor_account_id,
                actor_character_id,
                operation_kind,
                request_hash,
                request_payload)
            values (
                @OperationId,
                @AccountId,
                @CharacterId,
                'delete_test',
                @RequestHash,
                '{}'::jsonb);

            insert into item_operation_changes (
                operation_id,
                change_index,
                item_instance_id,
                change_kind,
                before_state)
            values (
                @OperationId,
                0,
                @ItemId,
                'delete_test',
                '{}'::jsonb);
            """,
            new
            {
                ItemId = itemId,
                RecoveryItemId = recoveryItemId,
                BagItemId = bagItemId,
                BagContainerId = bagContainerId,
                BagChildItemId = Guid.NewGuid(),
                EquippedItemId = Guid.NewGuid(),
                InventoryId = containers.PermanentInventoryId,
                RecoveryId = containers.RecoveryStorageId,
                DeliveryId = deliveryId,
                CharacterId = player.Character.Id,
                AccountId = player.Registration.AccountId,
                OperationId = operationId,
                RequestHash = new string('a', 64)
            });

        await connection.ExecuteAsync(
            "delete from characters where id = @CharacterId;",
            new { CharacterId = player.Character.Id });

        Assert.Equal(
            0,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from character_item_states where character_id = @CharacterId;",
                new { CharacterId = player.Character.Id }));
        Assert.Equal(
            0,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from item_containers;"));
        Assert.Equal(
            0,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from item_instances;"));
        Assert.Equal(
            0,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from recovery_deliveries where id = @DeliveryId;",
                new { DeliveryId = deliveryId }));

        var afterCharacterDelete = await connection.QuerySingleAsync<OperationActorRow>(
            """
            select
                actor_account_id as "AccountId",
                actor_character_id as "CharacterId"
            from item_operations
            where operation_id = @OperationId;
            """,
            new { OperationId = operationId });
        Assert.Equal(player.Registration.AccountId, afterCharacterDelete.AccountId);
        Assert.Null(afterCharacterDelete.CharacterId);
        Assert.Equal(
            1,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from item_operation_changes where operation_id = @OperationId;",
                new { OperationId = operationId }));
        // The journal's item id has no foreign key, so it still names the deleted item.
        Assert.Equal(itemId, await connection.ExecuteScalarAsync<Guid?>(
            """
            select item_instance_id
            from item_operation_changes
            where operation_id = @OperationId;
            """,
            new { OperationId = operationId }));

        await connection.ExecuteAsync(
            "delete from accounts where id = @AccountId;",
            new { AccountId = player.Registration.AccountId });

        var afterAccountDelete = await connection.QuerySingleAsync<OperationActorRow>(
            """
            select
                actor_account_id as "AccountId",
                actor_character_id as "CharacterId"
            from item_operations
            where operation_id = @OperationId;
            """,
            new { OperationId = operationId });
        // The account is the directory's, so the operation keeps its id.
        Assert.Equal(player.Registration.AccountId, afterAccountDelete.AccountId);
        Assert.Null(afterAccountDelete.CharacterId);
    }

    [PostgresIntegrationFact]
    public async Task StructuralCatalogChangeWithLiveDataFailsWithoutChangingCurrentMirror()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var catalog = await ItemCatalogRuntimeLoader.LoadAsync(
            context.CatalogSource.RuntimeCatalogPath,
            CancellationToken.None);
        var sourceDefinition = catalog.Definitions.Single(
            definition => definition.Id == "fixture.ore");
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var inventoryId = await connection.ExecuteScalarAsync<Guid>(
            """
            select permanent_inventory_container_id
            from character_item_states
            where character_id = @CharacterId;
            """,
            new { CharacterId = player.Character.Id });
        await connection.ExecuteAsync(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (@ItemId, @DefinitionId, 1, @ContainerId, 0);
            """,
            new
            {
                ItemId = Guid.NewGuid(),
                DefinitionId = sourceDefinition.Id,
                ContainerId = inventoryId
            });

        // A new value changes the catalog but not what a stored item is, so it seeds.
        var repricedCatalog = CompileCatalogVariant(
            catalog,
            sourceDefinition.Id,
            sourceDefinition.Value + 1,
            sourceDefinition.UnitWeight);
        var repricedDefinition = repricedCatalog.Definitions.Single(
            definition => definition.Id == sourceDefinition.Id);
        Assert.NotEqual(catalog.Revision, repricedCatalog.Revision);
        Assert.Equal(
            sourceDefinition.StructuralFingerprint,
            repricedDefinition.StructuralFingerprint);

        await context.ItemCatalogSeeder.SeedAsync(repricedCatalog, CancellationToken.None);
        Assert.Equal(
            repricedCatalog.Revision,
            await connection.ExecuteScalarAsync<string>(
                "select revision from item_catalog_revisions where is_current;"));

        var structuralCatalog = CompileCatalogVariant(
            repricedCatalog,
            sourceDefinition.Id,
            repricedDefinition.Value,
            sourceDefinition.UnitWeight + 1);
        var exception = await Assert.ThrowsAsync<ItemCatalogCompatibilityException>(() =>
            context.ItemCatalogSeeder.SeedAsync(structuralCatalog, CancellationToken.None));

        Assert.Contains(sourceDefinition.Id, exception.Message, StringComparison.Ordinal);
        Assert.Contains("explicit data migration", exception.Message, StringComparison.Ordinal);
        Assert.Equal(
            repricedCatalog.Revision,
            await connection.ExecuteScalarAsync<string>(
                "select revision from item_catalog_revisions where is_current;"));
        Assert.Equal(
            sourceDefinition.UnitWeight,
            await connection.ExecuteScalarAsync<long>(
                "select unit_weight from item_definitions where id = @DefinitionId;",
                new { DefinitionId = sourceDefinition.Id }));
        Assert.Equal(
            0,
            await connection.ExecuteScalarAsync<int>(
                """
                select count(*)
                from item_catalog_revisions
                where revision = @Revision;
                """,
                new { structuralCatalog.Revision }));
    }

    // The character may come back with its package, so the group keeps offering what is in it.
    [PostgresIntegrationFact]
    public async Task ACatalogThatAPackageDoesNotFitStopsTheStart()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var world = new ItemScenarioWorld(context);
        var state = await world.LoadStateAsync(player.Character.Id);
        await world.GrantAsync(player.Character.Id, "fixture.ore", 3, state.PermanentInventoryContainerId, 0);
        await world.EquipAsync(player.Character.Id, await world.GrantAsync(
            player.Character.Id, "fixture.arrow", 40, state.PermanentInventoryContainerId, 1), "ammunition");
        var package = await MovedCharacters.LeaveAsync(context, player);
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from item_instances;"));
        var catalog = await ItemCatalogRuntimeLoader.LoadAsync(
            context.CatalogSource.RuntimeCatalogPath, CancellationToken.None);
        var heavier = ItemCatalogCompiler.CompileCompiled(Changed(document =>
            document.Definitions.Single(definition => definition.Id == "fixture.ore").UnitWeight++));
        (string Reason, ItemCatalogRuntimeDocument Catalog)[] breaking =
        [
            ("'fixture.ore' changed structurally", heavier),
            ("'ammunition' holds stacks above", ItemCatalogCompiler.CompileCompiled(Changed(document =>
                document.EquipmentSlots.Single(slot => slot.Id == "ammunition").MaximumQuantity = 39))),
            ("character settings changed", ItemCatalogCompiler.CompileCompiled(Changed(document =>
                document.Character.BankSlotCount++)))
        ];
        foreach (var (reason, changed) in breaking)
        {
            var exception = await Assert.ThrowsAsync<ItemCatalogCompatibilityException>(() =>
                context.ItemCatalogSeeder.SeedAsync(changed, CancellationToken.None));
            Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
        }

        await MovedCharacters.ComeBackAsync(context, player, package);
        Assert.Equal(2, await context.ExecuteScalarIntAsync("select count(*) from item_instances;"));
        await MovedCharacters.LeaveAsync(context, player);
        await MovedCharacters.ForgetPackagesAsync(context);
        await context.ItemCatalogSeeder.SeedAsync(heavier, CancellationToken.None);

        ItemCatalogAuthoringDocument Changed(Action<ItemCatalogAuthoringDocument> change)
        {
            var document = ItemCatalogRuntimeVerifier.ToAuthoring(catalog);
            change(document);
            return document;
        }
    }

    private static async Task<BootstrapSnapshot> LoadBootstrapSnapshotAsync(
        PostgresIntegrationTestContext context,
        Guid characterId)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        return await connection.QuerySingleAsync<BootstrapSnapshot>(
            """
            select
                state.revision as "Revision",
                state.carried_weight as "CarriedWeight",
                state.base_carry_capacity as "BaseCarryCapacity",
                state.carry_capacity as "CarryCapacity",
                inventory.id as "PermanentInventoryId",
                bank.id as "BankId",
                recovery.id as "RecoveryStorageId",
                inventory.slot_capacity as "PermanentInventoryCapacity",
                bank.slot_capacity as "BankCapacity",
                recovery.slot_capacity as "RecoveryStorageCapacity",
                (select count(*) from item_container_slots where container_id = inventory.id)
                    as "PermanentInventorySlots",
                (select count(*) from item_container_slots where container_id = bank.id)
                    as "BankSlots",
                (select count(*) from item_container_slots where container_id = recovery.id)
                    as "RecoveryStorageSlots"
            from character_item_states state
            join item_containers inventory
              on inventory.id = state.permanent_inventory_container_id
            join item_containers bank on bank.id = state.bank_container_id
            join item_containers recovery on recovery.id = state.recovery_storage_container_id
            where state.character_id = @CharacterId;
            """,
            new { CharacterId = characterId });
    }

    private static ItemCatalogRuntimeDocument CompileCatalogVariant(
        ItemCatalogRuntimeDocument source,
        string changedDefinitionId,
        long value,
        long unitWeight)
    {
        // A compiled catalog carries no text, so it compiles again as a compiled catalog.
        var compiled = ItemCatalogRuntimeVerifier.ToAuthoring(source);
        var changed = compiled.Definitions.Single(definition => definition.Id == changedDefinitionId);
        changed.Value = value;
        changed.UnitWeight = unitWeight;
        return ItemCatalogCompiler.CompileCompiled(compiled);
    }

    private static void AssertConstraint(PostgresException exception, string constraintName)
    {
        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
        Assert.Equal(constraintName, exception.ConstraintName);
    }

    private static void AssertCheckConstraint(PostgresException exception, string constraintName)
    {
        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Equal(constraintName, exception.ConstraintName);
    }

    private sealed record BootstrapSnapshot
    {
        public long Revision { get; init; }

        public long CarriedWeight { get; init; }

        public long BaseCarryCapacity { get; init; }

        public long CarryCapacity { get; init; }

        public Guid PermanentInventoryId { get; init; }

        public Guid BankId { get; init; }

        public Guid RecoveryStorageId { get; init; }

        public int PermanentInventoryCapacity { get; init; }

        public int BankCapacity { get; init; }

        public int? RecoveryStorageCapacity { get; init; }

        public long PermanentInventorySlots { get; init; }

        public long BankSlots { get; init; }

        public long RecoveryStorageSlots { get; init; }
    }

    private sealed record CharacterContainerIds(
        Guid PermanentInventoryId,
        Guid RecoveryStorageId);

    private sealed record OperationActorRow(Guid? AccountId, Guid? CharacterId);
}
