using Mmorpg.GameService.Platform.Configuration;

namespace Mmorpg.GameService.Placement;

// Simulation worker service secrets. Configuration keys ignore case, but worker ids
// are case-sensitive in the database, so the original key casing is kept for an
// ordinal match. The shared secret applies only when no per-worker secret exists, and only
// the Development environment accepts it.
public sealed class SimulationWorkerCredentials
{
    public const string SectionName = "ServiceAuthentication:SimulationWorkers";
    public const string SharedSecretKey = "SIMULATION_WORKER_SERVICE_SECRET";

    private readonly KeyValuePair<string, string?>[] workerSecrets;
    private readonly string? sharedSecret;

    public SimulationWorkerCredentials(
        IEnumerable<KeyValuePair<string, string?>> workerSecrets,
        string? sharedSecret)
    {
        ArgumentNullException.ThrowIfNull(workerSecrets);
        this.workerSecrets = workerSecrets.ToArray();
        this.sharedSecret = sharedSecret;
    }

    public static SimulationWorkerCredentials FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new SimulationWorkerCredentials(
            configuration
                .GetSection(SectionName)
                .GetChildren()
                .Select(entry => new KeyValuePair<string, string?>(entry.Key, entry.Value)),
            configuration[SharedSecretKey]);
    }

    public string? FindSecret(string workerId)
    {
        var configuredSecret = workerSecrets
            .FirstOrDefault(entry => string.Equals(entry.Key, workerId, StringComparison.Ordinal))
            .Value;
        if (string.IsNullOrWhiteSpace(configuredSecret) && workerSecrets.Length == 0)
        {
            configuredSecret = sharedSecret;
        }

        return configuredSecret;
    }

    internal void Validate(ICollection<string> errors)
    {
        if (workerSecrets.Length == 0)
        {
            if (string.IsNullOrWhiteSpace(sharedSecret) || sharedSecret.Length < 32)
            {
                errors.Add(
                    $"{SharedSecretKey} must be at least 32 characters, or {SectionName}:<workerId> must give each worker its own secret.");
            }
            else if (ConfigurationValidation.IsPlaceholderSecret(sharedSecret))
            {
                errors.Add($"{SharedSecretKey} still has the .env.example placeholder value.");
            }
        }

        ValidateWorkerSecrets(errors);
    }

    // Outside Development every worker has its own secret, so one leaked secret names one
    // worker, and a secret that is set but would be ignored does not mislead anyone. A secret
    // that the repository's tooling publishes protects nothing either.
    public IReadOnlyList<string> ErrorsOutsideDevelopment()
    {
        var errors = new List<string>();
        if (!string.IsNullOrWhiteSpace(sharedSecret))
        {
            errors.Add(
                $"{SharedSecretKey} is accepted only in the Development environment; give every worker its own secret in {SectionName}:<workerId> and remove {SharedSecretKey}.");
        }

        foreach (var (workerId, secret) in workerSecrets)
        {
            if (!string.IsNullOrWhiteSpace(secret) && ConfigurationValidation.IsRepositorySecret(secret))
            {
                errors.Add(
                    $"{SectionName}:{workerId} is a secret that the repository publishes; outside the Development environment it needs a real secret.");
            }
        }

        return errors;
    }

    private void ValidateWorkerSecrets(ICollection<string> errors)
    {
        foreach (var (workerId, secret) in workerSecrets)
        {
            if (!ConfigurationValidation.IsValidIdentifier(workerId))
            {
                errors.Add($"{SectionName}:{workerId} must use a valid worker identifier.");
            }

            if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
            {
                errors.Add($"{SectionName}:{workerId} must be at least 32 characters.");
            }
            else if (ConfigurationValidation.IsPlaceholderSecret(secret))
            {
                errors.Add($"{SectionName}:{workerId} still has a placeholder value.");
            }
        }
    }
}
