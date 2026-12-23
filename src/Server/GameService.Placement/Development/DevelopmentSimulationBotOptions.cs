namespace Mmorpg.GameService.Placement.Development;

public sealed record DevelopmentSimulationBotOptions(
    bool Enabled,
    string AuthoritySecret,
    TimeSpan JoinTicketLifetime,
    TimeSpan SessionLeaseLifetime,
    string CharacterNamePrefix,
    int ReservedPlayerConnections = 8)
{
    public const string SectionName = "DevelopmentSimulationBots";
    public const string SecretEnvironmentVariable = "ACTIVE_SIMULATION_BOTS_SECRET";
    public const string AuthorityHeaderName = "X-Active-Simulation-Bots-Key";

    // The configuration defaults with the bots turned off.
    public static DevelopmentSimulationBotOptions Disabled { get; } = new(
        false,
        string.Empty,
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(30),
        "Active Bot");

    public static DevelopmentSimulationBotOptions FromConfiguration(
        IConfiguration configuration,
        bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(SectionName);
        var enabled = section.GetValue("Enabled", false);
        var secret = configuration[SecretEnvironmentVariable] ?? string.Empty;
        var joinTicketLifetimeSeconds = section.GetValue("JoinTicketLifetimeSeconds", 30);
        var sessionLeaseLifetimeSeconds = section.GetValue("SessionLeaseLifetimeSeconds", 150);
        var characterNamePrefix = section.GetValue("CharacterNamePrefix", "Active Bot")?.Trim()
            ?? string.Empty;
        var reservedPlayerConnections = section.GetValue("ReservedPlayerConnections", 8);

        var errors = new List<string>();
        if (enabled && !isDevelopment)
        {
            errors.Add($"{SectionName}:Enabled can only be true in the Development environment.");
        }

        if (enabled
            && (secret.Length < 32
                || secret.StartsWith("replace-with-", StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add($"{SecretEnvironmentVariable} must contain a non-placeholder secret of at least 32 characters when development simulation bots are enabled.");
        }

        if (joinTicketLifetimeSeconds is < 5 or > 300)
        {
            errors.Add($"{SectionName}:JoinTicketLifetimeSeconds must be between 5 and 300.");
        }

        // The worker names its bots about once a minute, so one lost comparison never ends them.
        if (sessionLeaseLifetimeSeconds is < 130 or > 300)
        {
            errors.Add($"{SectionName}:SessionLeaseLifetimeSeconds must be between 130 and 300.");
        }

        if (reservedPlayerConnections is < 0 or > 1_000)
        {
            errors.Add($"{SectionName}:ReservedPlayerConnections must be between 0 and 1000.");
        }

        if (characterNamePrefix.Length is < 1 or > 32)
        {
            errors.Add($"{SectionName}:CharacterNamePrefix must contain between 1 and 32 characters.");
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "Development simulation bot configuration is invalid:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, errors.Select(error => $"- {error}")));
        }

        return new DevelopmentSimulationBotOptions(
            enabled,
            secret,
            TimeSpan.FromSeconds(joinTicketLifetimeSeconds),
            TimeSpan.FromSeconds(sessionLeaseLifetimeSeconds),
            characterNamePrefix,
            reservedPlayerConnections);
    }
}
