using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Characters.Moves;
using Mmorpg.GameService.Characters.Persistence;
using Mmorpg.GameService.Characters.Retention;
using Mmorpg.GameService.Platform.Audit;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Modules;
using Mmorpg.GameService.Platform.Retention;
using Mmorpg.Server.Common.Characters;
using Mmorpg.Server.Common.Progression;

namespace Mmorpg.GameService.Characters;

// Characters: the group's part of every character, with its currency and the audit of its ledger,
// its level and experience, its look, its ability bars, and its saved place and vitals. The
// directory, which is Accounts, decides whose a character is and its name.
public sealed class CharactersModule(CharactersModuleOptions options) : IGameServiceModule
{
    public string Name => "Characters";

    public IReadOnlyList<DatabaseMigration> Migrations => CharactersSchemaMigrations.All;

    public IReadOnlyList<string> MeterNames { get; } = [CharacterProgressionMetrics.MeterName];

    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The appearance content is loaded once; a broken file stops the start.
        var appearanceCatalog = CharacterAppearanceFileLoader.Load(options.AppearancePath);

        // So are the progression rules.
        var progressionRules = ProgressionRulesFileLoader.Load(options.ProgressionRulesPath);
        services.AddSingleton(options);
        services.AddSingleton(appearanceCatalog);
        services.AddSingleton(progressionRules);
        services.AddSingleton<CharacterAppearances>();
        services.AddSingleton<ICharacterAppearances>(provider => provider.GetRequiredService<CharacterAppearances>());
        services.AddSingleton<IDatabaseSeeder, CharacterRegistration>();
        services.AddSingleton<IDatabaseSeeder, CharacterPreviewReport>();
        services.AddSingleton<IDatabaseSeeder, CharacterAppearanceVerifier>();
        services.AddSingleton<ICharacterAbilityBars, CharacterAbilityBars>();
        services.AddSingleton<ICharacterActionBars, CharacterActionBars>();
        services.AddSingleton<ICharacterLocks, CharacterLocks>();
        services.AddSingleton<ICharacterWallet, CharacterWallet>();
        services.AddSingleton<CharacterProgressionMetrics>();
        services.AddSingleton<ICharacterProgression, CharacterProgression>();
        services.AddSingleton<ICharacterSimulationStates, CharacterSimulationStates>();
        services.AddSingleton<ICharacterPreviews, CharacterPreviews>();
        services.AddSingleton<IGroupCharacters, GroupCharacters>();
        services.AddSingleton<ICharacterPackagePart, CharactersPackagePart>();
        services.AddSingleton<CharacterPackages>();
        services.AddSingleton<CharacterEvidenceReader>();
        services.AddSingleton<IGroupMoves, GroupMoves>();
        services.AddSingleton<IRetentionTask, CharacterArrivalRetentionTask>();
        services.AddSingleton<IRetentionTask, CharacterDepartureRetentionTask>();
        foreach (var check in CharactersAudit.Checks)
        {
            services.AddSingleton<IAuditCheck>(check);
        }
    }

    // Players reach characters through the directory.
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}
