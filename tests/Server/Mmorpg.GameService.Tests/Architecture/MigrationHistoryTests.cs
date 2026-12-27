using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Database;
using Mmorpg.GameService.Database.Migrations;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Modules;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Tests.Architecture;

// The migration runner stores only ids, so an edited historic migration would never
// run again on existing databases. These hashes freeze the applied history.
public sealed partial class MigrationHistoryTests
{
    // Append new migrations here when they ship. Never edit an existing line. A migration
    // outside a transaction carries its index after the hash, so its kind is frozen too.
    private static readonly string[] FrozenHistory =
    [
        "202607071600_auth_character_world_join d1eb62244850632328c7550c24c834736690f96569b40252a631ae554b0abc42",
        "202607101200_character_world_sessions 21b1f5cd1f1556d0542cbf7e49333a697f0f76700a3fbdcdbc49e851a6109132",
        "202607121200_session_ticket_ownership 9dd32fafc7a28a13fb771ad9b20b8454726c801dc71fd383243a48c6c14f97d6",
        "202607121500_world_session_ownership 2c6fd34acd51ff0e1817178f6781d108a33f6cb3fdd8ddb06a1558ebbe1fea95",
        "202607131000_world_registry_heartbeat 3063019da6e3b05fb456569f603a0ea6729ea8cd8b964a8d4586b9e761bee441",
        "202607131900_single_active_account_session 1fb93d4a8177ad3dd2f330baf9c15e06b08504dbbb51a1fc271bc9b57a0fe4e0",
        "202607132100_world_runtime_registration fc2efb8c2565b36844678cf5caa9a28d7824b80a8ef636c20fbc10a8d05fd5be",
        "202607141200_simulation_topology 4d488e883b860b10c98a03c2f7d8541bc83cd978399387e54f1de2ffd31683a4",
        "202607141300_single_active_account_simulation_session 3f883aedf503f6aa72df9977ffd10944450c87dd54e260e78e8d2cd62d25152f",
        "202607151200_item_persistence_foundation 849d5e9f59c2e7581ee649eeee0755d718c674a4858ea28f2d039b7974abd900",
        "202607171200_player_corpse_persistence c9bdd00c595ed32c2a5716ee872c724212bf5122997b824e0de8154a2c57ef4e",
        "202607171210_player_death_carry_overflow b599f789e0cb81dc62131d77e1f5531b1d3d9fcf747b4be7b991059f351548d8",
        "202607181800_item_operations_hardening 7513030620d9f3c3a9fb4fd7822c74124048f1702529c67d5cea671d182fd18e",
        "202607182100_development_world_identity 20958769fb34a9836274bcbe6adb96016685607e87037d9f91c8d49621255faf",
        "202607191200_worker_selected_world_binding 20f65dda3a97d4db94ed127fd14c1f80ee72319d93783caedbd7b5a6f5b0687c",
        "202610141800_release_retryable_operation_claims 0ecee7b2a4475cac259fc125da2f72abcdb12520f9f4feb97aad9f78ba49645d",
        "202610151000_equipped_item_lookup_index ffeb417381fc8724882fac85037dc70206a5adff3432cf9a14a6674362e70ee1",
        "202610171200_item_catalog_alignment ada94ee92d8df429ac434a2c06a306ec37cc1243db15061d8d0721ec4f02d633",
        "202610181200_character_level e903273fcb99ff7378667d0b6d17894830507f289f8e97c50857c13f6b2342f4",
        "202610181210_item_level_requirement 97bf5a84be3e7ff03e447f64adb3de7ae4749c22d6b7831921ece2504efb2568",
        "202610181220_death_event_killer 09fb4d69cc355228ee97913167e229a61980866fcb1f7d28c355d82cd2ff4023",
        "202610181230_worker_item_catalog_revision 7a4e0382848e0e09f7b5a5b3551c18938c19a9db004ea5134258852c3f0917c8",
        "202610181240_character_currency_ledger 9d092d7b4f1c7c0c7c67bf16ed59ee8f1604084fbc898c1a06f528d44b208856",
        "202610181250_item_economy b9120a4bd9f1db4e920a4b7ecece2a23de9fa7d1ba851a4cbd725f295cf2be98",
        "202610251200_character_appearance 17d6ebdb9a9e5050d742da7656b81794accf4c59c27acf111f03fcb083538870",
        "202610261800_live_mob_loot_grants 09934b64934bbb04831075c84fa360d570392277b774c741293c382788fd4f87",
        "202611011200_remove_secure_container 891d194dcf27f0812e1bcd3242347a07fde33807e5759d3672b85b4b13eb2f4a",
        "202611021200_remove_cloak_equipment ef7117c99b3036e8d6c13b0a77acd9288e6c48b66a475d2e7cf56bd7db571bd1",
        "202611021300_expand_permanent_inventory 473ae7002a820d3b7930e486569754e52960fca2eeeaa15416bf2d6da2195e1c",
        "202611021700_reduce_permanent_inventory 8adf70388be6ba9201c8ca9bf963aa01ba382f22e81c2db66525285e49c5e0e1",
        "202611041800_mob_corpse_ownership 81caf0d88f2a9d455fcd1c1b91edff964910c1875137d345db65dedd999e7a8d",
        "202611042200_quest_log 3cbc04bd2a97fc8d53f4732a4764a198691de145f94bf3bacf3dba9e24d3cbb7",
        "202611050900_quest_reward_currency f8e5efb4a110fa4d3a12b1653116bf179a7f2ef8a0d047b7bdc566ec9ab8eca1",
        "202611051200_worker_quest_catalog_revision d6d02b43741186c8b57089c9ae0ac8e1f099f0ff221afa1e388b3e25d859fca2",
        "202611051300_remove_placeholder_quest_items 579417250d718f1df2223a87fcecfd28a92447d2e53a2280d4a93a4323d12b62",
        "202611101200_corpse_source_character_name 8b67f89ae92aa25e07cd2f96e91a950edc69194a2dbe1f28bc5caa8b3d3ff79f",
        "202611101300_item_catalog_names_removal 3a65e429cb43ed6847328f57a5cef8c3fa3503309a38ecf75a56f0b8ab7755bb",
        "202611121200_character_simulation_states 14e62140337a4f4f0a80de1af045e1282d526f5e767d6ca35c9a1d9d095197ef",
        "202611131200_simulation_session_account_end 45fd584b3e6100e2dcc1647942735c3984949a9343def3e37cc0e3a75a8c3fb9",
        "202611141200_character_foreign_key_indexes 7336f9e35bff0a759b8451f47c4946ce4a82e8524fc5aa31dfae6e8c2a8bd021",
        "202611141210_placement_foreign_key_indexes 748c87c97c8cbc17b39fa5fea297dc6f16019a0395c97dd3d1d841e444129975",
        "202611141220_item_foreign_keys_and_indexes f655dc6aec6c9262957404a6d42298f25f7c868a92c40e2a6c32009f52233458",
        "202611141300_item_retention_indexes cb8587e5ddef83c8820fd1398c84a5a6be74d8c9b7048855039370468fe44f2d",
        "202611141310_placement_retention_indexes 4745c186a25c63c76ca4c96214df3a7696bdc65cb267eb525c1aa4a706bc98a4",
        "202611141320_account_session_retention_index 707f8234ab6387214a6d6cf7a3327a53cf32204df8a8d317e25f79b09e97ef67",
        "202611141400_character_data_steps adc96e22961ed540b2958da7486fd408f7ea57de0b2b6c417d043d8260dcfe19",
        "202611141410_item_data_steps daf051bd68062ff80e27e594b563f75172486e456a166fe2bf018286d85155cf",
        "202611141420_character_item_state_backfill 1b5bb0b2dd2b19193eb302758451e00f1263318e4de9f31341feb7e504dcf78a",
        "202611171400_join_ticket_transport_key c3336a50ace449753b0b9cccb9f7bbc586b5b8477521943c4a2d006b4fd665e9",
        "202611181200_simulation_session_generation a85552a0c9caf2b81e50a592b554fe2c1ef4669893618c1a3e5a8a07a0932612",
        "202611281200_character_experience 2228ae4b10381e63d89d70822f358e16a2279e4942b759d0ff3e689b7b5026d4",
        "202612111200_iron_sword_off_hand 98e511adde9b9e5ac4ce30e241f84e2ee69911066681ef299df8fea476188592",
        "202612131200_admin_grant_currency 40342c82808b046fdd747f05f6437ff0bb0b17020e7197ccadd77b66dcb4a08a",
        "202612131300_character_ability_bars bef28fc389f529615691675664a3cc0d155e6a1d606e723848f82fa46f2d2070",
        "202612141200_character_action_bars c622a5bff9c7f32290b3a94024c00e5f5b08c06af13d1f4fe35da6379d52b028",
        "202612151200_mob_kill_currency 249e697c9176509e1855828fb868204c2755cbdb40a4ffc1de007b52b92a96b4",
        "202612160900_account_chat_mute 34531cd77e04441cdc5df68097b3e1cff56125d639124d4ad00d810afa6596e3",
        "202612161500_social_access 33cb1e88b5babfbebd574f74b6dba5ed3c7cfa9d689174ce5a9e8c6f0ed16303",
        "202612181200_worker_ability_catalog_revision 24fb5e6f2c307c0ca1c90a34731e5903c87d80ddc56acc7c9213d7037d295357",
        "202612181800_join_ticket_protocol 5071bb21c02d07b947fc3e5d684d5405583260117ce9b4eccd3f8f8863fe0e4d",
        "202612231200_worker_session_lease 90ceed5fcd55cdd14d47676c1860ae3156c98854cf6eac1799a89ab1c60a8e2d",
        "202612240900_account_characters 4f2c19ebb7cf81eda3a336e72f9d19730599204efc3f53ef851cec163137c257",
        "202612240910_character_directory_entries b2d065928ee102307569845d1cbd33264b11116ec2cfa71ddcc2ed84f3c0439c",
        "202612240920_simulation_accounts b49ffb0cdc3e7791b0334b21a6a9e4ec1c0b8c938b6b1f106895d6d91fef5835",
        "202612240930_item_operation_actor_account 584d40083a71f509c312a9b7f6f79b953d5e00a82a5c8b731421299dcf297a2a",
        "202612240940_ended_login_tickets 0846f2b0557b9f88371a9de7a424b0f7cefd473adb6b9a6b64205cf22eebe982",
        "202612250900_account_notes 4c1ff61f6bc4069b1673f13d19bbb2c7bc772390ab8996d48f33b9c0f018f6df",
        "202612250910_simulation_ended_logins 3b66182d1b54eacf71d60a92b1d5a7d761aef387d29337322c1d46f86b8dd039",
        "202612251000_account_plays 14b4082f00c87fa640dcc528bcb8c6a8620ba08567c4432cbd2f0c419960d7ef",
        "202612251005_join_ticket_plays e47bb30459a3e8fb9a91666eefcc3d31667152ec58c64c281d8d0c4ee20f7ee1",
        "202612251010_simulation_plays 8ae9217d5e91862aaa73482f283d60141394f188de1c95c0e0501c58e2270090",
        "202612251100_character_births b08c1d3d5b4321fc85469f19d12a333d3e510576e58444e1e97de5b70eb12d2b",
        "202612251110_character_homes ca60f2bf16e07d55440ea8f3bfc072e050e27b09ff399b310563ecdeb608dc92",
        "202612251120_play_reservations c3bbfa28236f9fc1c30e893a1bdad732bca71d4072ebc03ea56b56ca7d78c8a5",
        "202612251200_item_ends 6df4b8e18017568fcece0d2b8eaa70c6878752eb7715c1ef81cc37390383e628",
        "202612251300_character_departures 4bd5411b1cdd365119d819003c0f3af90cc095a235ebceeb91b2fcf029d91e70",
        "202612251305_currency_transfer_kinds 45c7e7bc100b4b3e247276021b06f0adc10a2a4a5a2b2357c3964aaab7e31af9",
        "202612251310_character_move_confirmations 315809afcd5413272aa0c7d22dfb7d5bfa9d951bd2fbf513d6d13dfc5b737860",
        "202612251320_open_play_characters 53d69ac102167a7a67dfe475d194721ffab9c747a13ee6a8831af40f167cefe8",
        "202612251400_opening_checks b9bd97f38128dc3547084c2f66eb89de91e94648708ffa67f2e7e4252993065f",
        "202612251410_set_aside_departures 568f6d1476110924729051a1added6b67764a50b2fd7dc77868a5a381d43d0af",
        "202612251420_set_aside_items 9d92890626f7d267f5725fb83ba69708bc88dd6efcce6e9050db7c281e986fb6",
        "202612251421_moved_item_index d99d629b4c089167172458d85b9123a319b069cbfb3e5156e05fae1c0abb939b outside-transaction ix_item_instances_moved",
        "202612251422_moved_item_end_index 59503126cc8700508d997fe908f6c7e0cf7e46d6e4b90416b72bf6c9641666d8 outside-transaction ix_item_destructions_moved",
        "202612251500_shard_group_reports 0ac119429010daf7d52d986616743f9f4ec4defedd1218d55150fca29dddcdeb",
        "202612251510_play_logins 04ff5350709da7297a95ff847dce9b5d453dda6d79caba7b1e4b36f257b7e55e",
        "202612251511_play_login_index 80e2803afd93cd0a1de54d1461fd5d8ff187023799cf2975ba3a67b176ad9ec1 outside-transaction ix_simulation_plays_login",
        "202612260800_directory_moved_out b96e516ffc255a042551daa502a416c7b04293313b0f327c6c394989149aadd9",
        "202612261000_shard_group_identity 595cf167adba20772add953cf634866593883f3abf1fc98bfc068d8189c0cbce",
        "202612261020_unused_first_shard 590a23bd4dc7e6081489490b76df9f3332bedf657c02616f54865c9dcafa8348",
        "202612271000_item_operation_results 865a7e82c8c4f7b4e5b11e5fa7ed587c0f06a5b93c1a99eb664030226a1dc23a",
        "202612271001_item_operation_result_check afd10e305c1ee8a89ec24d06054409835a265261e05701fb5403a999d20e5eba",
        "202612271002_item_operation_result_index 968ac9b3b08fca6e2a121987f25049670cc5fe5810be57feb5603ff56f12a7c1 outside-transaction ix_item_operations_kept_result"
    ];

    [Fact]
    public void HistoricMigrationsKeepTheirIdsOrderAndSql()
    {
        var actual = Migrations()
            .Take(FrozenHistory.Length)
            .Select(Describe)
            .ToArray();

        Assert.Equal(
            string.Join(Environment.NewLine, FrozenHistory),
            string.Join(Environment.NewLine, actual));
    }

    // The prefix test above compares only what is frozen, so a migration that has no frozen hash
    // would pass it. A migration is added to the history before it merges.
    [Fact]
    public void EveryRegisteredMigrationIsInTheFrozenHistory()
    {
        var registered = Migrations().Select(migration => migration.Id).ToArray();
        var frozen = FrozenHistory.Select(IdOf).ToArray();

        var unfrozen = registered.Except(frozen, StringComparer.Ordinal).ToArray();
        Assert.True(
            unfrozen.Length == 0,
            "Append the id and the SQL hash of each new migration to FrozenHistory here, its id to "
            + "GameServiceSchema.FrozenHistory, and a row to the migration table in "
            + "docs/GAME_SERVICE_MODULES.md: " + string.Join(", ", unfrozen));
        Assert.Equal(frozen, registered);
    }

    // The history lives in three places that a test can read: GameServiceSchema, this test, and
    // the table of docs/GAME_SERVICE_MODULES.md, which also names each migration's owner.
    [Fact]
    public void TheThreeCopiesOfTheHistoryAgree()
    {
        var frozen = FrozenHistory.Select(IdOf).ToArray();
        var documented = DocumentedMigrations();

        Assert.Equal(frozen, GameServiceSchema.FrozenHistory);
        Assert.Equal(frozen, documented.Select(row => row.Id));
        Assert.Equal(Enumerable.Range(1, frozen.Length), documented.Select(row => row.Number));
        var owners = MigrationOwners();
        Assert.All(documented, row => Assert.Equal(owners[row.Id], row.Owner));
    }

    [Fact]
    public void MigrationIdsAreUniqueAndOrdinallyAscending()
    {
        var ids = Migrations().Select(migration => migration.Id).ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
    }

    [PostgresIntegrationFact]
    public async Task FreshDatabaseRecordsExactlyTheMigrationHistory()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);

        await using var command = context.DataSource.CreateCommand(
            "select id from schema_migrations order by id;");
        var applied = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            applied.Add(reader.GetString(0));
        }

        Assert.Equal(Migrations().Select(migration => migration.Id), applied);
    }

    [Fact]
    public void SchemaRejectsDuplicateAndRewrittenHistory()
    {
        var duplicate = new TestModule(
            [new DatabaseMigration("202607151200_item_persistence_foundation", "select 1;")]);
        var beforeLastShipped = new TestModule(
            [new DatabaseMigration("202610141900_inserted_into_history", "select 1;")]);

        var duplicateError = Assert.Throws<InvalidOperationException>(
            () => ServiceSchema.Create(
                GameServiceIdentity.Value,
                GameServiceSchema.FrozenHistory,
                GameServiceComposition.HostMigrations,
                [.. ProductionModules(), duplicate]));
        var insertedError = Assert.Throws<InvalidOperationException>(
            () => ServiceSchema.Create(
                GameServiceIdentity.Value,
                GameServiceSchema.FrozenHistory,
                GameServiceComposition.HostMigrations,
                [.. ProductionModules(), beforeLastShipped]));

        Assert.Contains("defined more than once", duplicateError.Message, StringComparison.Ordinal);
        Assert.Contains("cannot change", insertedError.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SchemaAcceptsMigrationsAfterTheShippedHistory()
    {
        var newer = new TestModule(
            [new DatabaseMigration("209912310000_newer_than_history", "select 1;")]);

        var schema = ServiceSchema.Create(
            GameServiceIdentity.Value,
            GameServiceSchema.FrozenHistory,
            GameServiceComposition.HostMigrations,
            [.. ProductionModules(), newer]);

        Assert.Equal("209912310000_newer_than_history", schema.Migrations[^1].Id);
    }

    [Fact]
    public void AMigrationOutsideATransactionIsPinnedWithItsIndex()
    {
        var inTransaction = new DatabaseMigration("209912310000_index", "create index ix_test on test(id);");
        var outside = DatabaseMigration.CreateIndexConcurrently(
            "209912310000_index",
            "ix_test",
            "create index concurrently ix_test on test(id);");

        Assert.EndsWith(Sha256(inTransaction.Sql), Describe(inTransaction), StringComparison.Ordinal);
        Assert.EndsWith(" outside-transaction ix_test", Describe(outside), StringComparison.Ordinal);
    }

    private static string IdOf(string frozenLine)
    {
        return frozenLine[..frozenLine.IndexOf(' ', StringComparison.Ordinal)];
    }

    // The rows of the migration table under the Migrations heading of the modules document.
    private static IReadOnlyList<(int Number, string Id, string Owner)> DocumentedMigrations()
    {
        var lines = File.ReadAllLines(Path.Combine(RepositoryPaths.Root, "docs", "GAME_SERVICE_MODULES.md"));
        var start = Array.IndexOf(lines, "## Migrations");
        Assert.True(start >= 0, "docs/GAME_SERVICE_MODULES.md has no Migrations heading.");
        var rows = new List<(int Number, string Id, string Owner)>();
        foreach (var line in lines.Skip(start + 1).TakeWhile(line => !line.StartsWith("###", StringComparison.Ordinal)))
        {
            var match = MigrationRow().Match(line);
            if (match.Success)
            {
                rows.Add((int.Parse(match.Groups["number"].Value, System.Globalization.CultureInfo.InvariantCulture), match.Groups["id"].Value, match.Groups["owner"].Value));
            }
        }

        return rows;
    }

    // The owner column of the table: the host baseline, the directory that moved out, or the module that lists the migration.
    private static Dictionary<string, string> MigrationOwners()
    {
        var owners = LegacyBaselineMigrations.All.ToDictionary(
            migration => migration.Id,
            _ => "host baseline",
            StringComparer.Ordinal);
        foreach (var migration in DirectoryMigrations.All)
        {
            owners[migration.Id] = "host directory";
        }

        foreach (var module in ProductionModules())
        {
            foreach (var migration in module.Migrations)
            {
                owners[migration.Id] = module.Name;
            }
        }

        return owners;
    }

    [GeneratedRegex(@"^\| (?<number>\d+) \| `(?<id>[0-9]{12}_[a-z0-9_]+)` \| (?<owner>[^|]+?) \|\s*$")]
    private static partial Regex MigrationRow();

    private static string Describe(DatabaseMigration migration)
    {
        var line = $"{migration.Id} {Sha256(migration.Sql)}";
        return migration.RunsOutsideTransaction
            ? $"{line} outside-transaction {migration.ConcurrentIndex}"
            : line;
    }

    private static IReadOnlyList<DatabaseMigration> Migrations()
    {
        return GameServiceComposition.CreateSchema(TestConfiguration()).Migrations;
    }

    private static IReadOnlyList<IGameServiceModule> ProductionModules()
    {
        return GameServiceComposition.CreateModules(TestConfiguration());
    }

    private static GameServiceConfiguration TestConfiguration()
    {
        return GameServiceTestComposition.CreateConfiguration(
            "Host=localhost;Database=migration_history_test;Username=test;Password=test");
    }

    private sealed class TestModule(IReadOnlyList<DatabaseMigration> migrations) : IGameServiceModule
    {
        public string Name => "Test";

        public IReadOnlyList<DatabaseMigration> Migrations { get; } = migrations;

        public IReadOnlyList<string> MeterNames { get; } = [];

        public void AddServices(IServiceCollection services)
        {
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
        }
    }

    private static string Sha256(string value)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
