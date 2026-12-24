using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Mmorpg.DirectoryService.Config;
using Mmorpg.GameService.Testing;

namespace Mmorpg.DirectoryService.Tests;

public sealed class DirectoryServiceConfigurationTests
{
    private const string Secret = "a-secret-that-only-this-test-knows-of";
    private const string SecretKey = "ServiceAuthentication:ShardGroups:group-1";
    private const string AddressesKey = "ShardGroups:group-1:ServiceAddresses";
    private const string PublicAddressKey = "ShardGroups:group-1:PublicAddress";

    [Fact]
    public void TheGroupsComeInTheOrderOfTheirIdsWithWhatTheirKeysSay()
    {
        var settings = DirectoryTestService.Settings();
        settings["ServiceAuthentication:ShardGroups:group-2"] = Secret;
        settings["ShardGroups:group-2:ServiceAddresses"] = "http://10.0.0.1:5020; http://10.0.0.2:5020";
        settings["ShardGroups:group-2:PublicAddress"] = "/groups/group-2";
        settings["ServiceAuthentication:ShardGroups:Group-3"] = Secret + "-3";
        settings["ShardGroups:Group-3:ServiceAddresses"] = "https://three.internal";
        settings["ShardGroups:Group-3:PublicAddress"] = "https://three.example.com";

        var groups = DirectoryTestService.Load(settings).ShardGroups;

        Assert.Equal(["Group-3", "group-1", "group-2"], groups.Select(group => group.Id));
        Assert.Equal("/groups/group-1", groups[1].PublicAddress);
        Assert.Equal(Secret, groups[2].Secret);
        Assert.Equal(
            [new Uri("http://10.0.0.1:5020"), new Uri("http://10.0.0.2:5020")],
            groups[2].ServiceAddresses);
        Assert.Equal("/groups/group-2", groups[2].PublicAddress);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/groups/one")]
    [InlineData("https://one.example.com")]
    [InlineData("http://one.example.com:8080/play")]
    public void APublicAddressIsAUrlOrAPath(string value)
    {
        Assert.Equal(value, LoadWith(PublicAddressKey, value).ShardGroups.Single().PublicAddress);
    }

    // A group without one would send every client to the directory for its content.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void AGroupWithoutAPublicAddressIsRefused(string? value)
    {
        Assert.Contains(
            $"- {PublicAddressKey} is required for the Shard Group group-1",
            RefusalWith(hidden: null, (PublicAddressKey, value)),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("groups/one")]
    [InlineData("//other.example.com")]
    [InlineData("/\\other.example.com")]
    [InlineData("/groups?x=1")]
    [InlineData("/groups#x")]
    [InlineData("ftp://one.example.com")]
    [InlineData("https://one.example.com/?")]
    [InlineData("https://one.example.com/?x=1")]
    [InlineData("https://one.example.com/#x")]
    [InlineData("https://somebody:hidden@one.example.com")]
    public void AnyOtherPublicAddressIsRefusedWithoutItsValue(string value)
    {
        Assert.Contains($"- {PublicAddressKey} must be", RefusalWith(value, (PublicAddressKey, value)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "ServiceAuthentication:ShardGroups:group-1 is required, because ShardGroups:group-1 is configured.")]
    [InlineData("", "ServiceAuthentication:ShardGroups:group-1 must be at least 32 characters.")]
    [InlineData("a-short-secret-of-a-group", "ServiceAuthentication:ShardGroups:group-1 must be at least 32 characters.")]
    [InlineData("replace-with-a-random-secret-of-32-characters", "ServiceAuthentication:ShardGroups:group-1 still has a placeholder value.")]
    [InlineData("stack-stress-local-worker-secret-2026", "ServiceAuthentication:ShardGroups:group-1 is a secret that the repository publishes")]
    public void ASecretThatProtectsNothingIsRefusedWithoutItsValue(string? secret, string expected)
    {
        Assert.Contains(expected, RefusalWith(secret, (SecretKey, secret)), StringComparison.Ordinal);
    }

    // A header takes nothing else, so the service would start and never reach the group.
    [Theory]
    [InlineData(Secret + "\n")]
    [InlineData(Secret + " ")]
    [InlineData(" " + Secret)]
    [InlineData(Secret + "\u007f")]
    [InlineData(Secret + "\u00e5")]
    public void ASecretThatCannotBeSentIsRefusedWithoutItsValue(string secret)
    {
        Assert.Contains(
            $"- {SecretKey} may hold only printable ASCII characters without white space.",
            RefusalWith(Secret, (SecretKey, secret)),
            StringComparison.Ordinal);
    }

    [Fact]
    public void EveryPrintableCharacterMayBeInASecret()
    {
        var secret = string.Concat(Enumerable.Range('!', '~' - '!' + 1).Select(code => (char)code));

        Assert.Equal(secret, LoadWith(SecretKey, secret).ShardGroups.Single().Secret);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public void TwoGroupsNeverHaveTheSameSecret(string environment)
    {
        var settings = DirectoryTestService.Settings();
        settings[SecretKey] = Secret;
        settings["ServiceAuthentication:ShardGroups:group-2"] = Secret;
        settings["ShardGroups:group-2:ServiceAddresses"] = "http://two";

        var refusal = Assert.Throws<InvalidOperationException>(
            () => DirectoryTestService.Load(settings, environment)).Message;

        Assert.Contains(
            $"- {SecretKey} and ServiceAuthentication:ShardGroups:group-2 have the same secret.",
            refusal,
            StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void DevelopmentAcceptsASecretOfTheRepository()
    {
        var settings = DirectoryTestService.Settings();
        settings[SecretKey] = "stack-stress-local-worker-secret-2026";

        Assert.Single(DirectoryTestService.Load(settings, Environments.Development).ShardGroups);
    }

    [Theory]
    [InlineData(null, "is required for the Shard Group group-1.")]
    [InlineData("", "is required for the Shard Group group-1.")]
    [InlineData("localhost:5020", "must be an absolute HTTP or HTTPS URL")]
    [InlineData("http://one;http://one", "must not name the same address twice.")]
    public void AGroupNeedsAddressesThatACallCanGoTo(string? addresses, string expected)
    {
        Assert.Contains($"- {AddressesKey} {expected}", RefusalWith(null, (AddressesKey, addresses)), StringComparison.Ordinal);
    }

    // The id is compared with its case everywhere, so two spellings are two groups.
    [Fact]
    public void ASecretUnderAnotherSpellingIsNotTheSecretOfTheGroup()
    {
        var refusal = RefusalWith(Secret, (SecretKey, null), ("ServiceAuthentication:ShardGroups:Group-1", Secret));

        Assert.Contains("- ServiceAuthentication:ShardGroups:group-1 is required", refusal, StringComparison.Ordinal);
        Assert.Contains("- ShardGroups:Group-1:ServiceAddresses is required", refusal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("group.1", "ShardGroups:group.1 must use a valid Shard Group identifier.")]
    [InlineData("directory", "ShardGroups:directory is the name of the directory's own database")]
    public void AGroupHasAnIdOfItsOwn(string id, string expected)
    {
        Assert.Contains(expected, RefusalWith(
            Secret,
            ($"ServiceAuthentication:ShardGroups:{id}", Secret),
            ($"ShardGroups:{id}:ServiceAddresses", "http://one")), StringComparison.Ordinal);
    }

    [Fact]
    public void ADirectoryWithoutAGroupIsRefused()
    {
        Assert.Contains(
            "must name at least one Shard Group.",
            RefusalWith(null, (SecretKey, null), (AddressesKey, null), (PublicAddressKey, null)),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Host=db;Database=shooter;Username=game;Password=hidden-word;Port=hidden-port")]
    [InlineData("Host=db;Username=game;Password=hidden-word")]
    [InlineData("hidden-word")]
    public void AGameDatabaseThatNamesNoneIsRefusedWithoutItsValue(string value)
    {
        var refusal = RefusalWith("hidden", (ImportSettings.GameDatabaseKey, value));

        Assert.Contains("- Import:GameDatabase must be a PostgreSQL connection string", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void OneErrorListsWhatEveryPartRefuses()
    {
        var refusal = RefusalWith(
            Secret,
            ("ConnectionStrings:Directory", null),
            ("AllowedHosts", "*"),
            ("Auth:SessionIdleLifetimeDays", "0"),
            ("RateLimiting:AccountReads:PermitLimit", "none"),
            ("RedisAcceleration:MetricsIntervalSeconds", "0"),
            ("Telemetry:OtlpEndpoint", "nowhere"),
            (AddressesKey, null),
            ("ServiceAuthentication:ShardGroups:group-2", Secret));

        Assert.StartsWith("DirectoryService configuration is invalid:", refusal, StringComparison.Ordinal);
        Assert.All(
            [
                "- ConnectionStrings:Directory is required.",
                "- AllowedHosts must name the host names of DirectoryService",
                "- Auth:SessionIdleLifetimeDays",
                "- RateLimiting:AccountReads:PermitLimit",
                "- RedisAcceleration:MetricsIntervalSeconds",
                "- Telemetry:OtlpEndpoint",
                $"- {AddressesKey} is required",
                "- ShardGroups:group-2:ServiceAddresses is required"
            ],
            expected => Assert.Contains(expected, refusal, StringComparison.Ordinal));
    }

    // What a developer adds to the shipped files is the databases and the secret of the group.
    [Fact]
    public void TheShippedDevelopmentSettingsNeedOnlySecretsAndDatabases()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration.Sources.Clear();
        builder.Configuration
            .AddJsonFile(DirectoryTestService.ConfigurationFile("appsettings.json"))
            .AddJsonFile(DirectoryTestService.ConfigurationFile("appsettings.Development.json"))
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Directory"] =
                    "Host=127.0.0.1;Port=5432;Database=shooter_directory;Username=shooter_mmo;Password=stack_stress_local_only",
                ["ConnectionStrings:Redis"] = "127.0.0.1:6379",
                [SecretKey] = Secret
            });

        var configuration = DirectoryServiceConfiguration.Load(builder.Configuration, builder.Environment);

        var group = Assert.Single(configuration.ShardGroups);
        Assert.Equal(
            ("group-1", new Uri("http://localhost:5020"), "http://localhost:5020"),
            (group.Id, group.ServiceAddresses.Single(), group.PublicAddress));
        Assert.Null(configuration.Import.GameDatabase);
        Assert.True(configuration.Platform.RunMigrationsOnStartup);
        Assert.DoesNotContain("SECRET", File.ReadAllText(DirectoryTestService.ConfigurationFile("appsettings.json")).ToUpperInvariant());
    }

    [Fact]
    public void ThePrintedConfigurationHasNoSecretOfAGroup()
    {
        var settings = DirectoryTestService.Settings();
        settings[SecretKey] = Secret;
        settings[ImportSettings.GameDatabaseKey] = "Host=db;Database=shooter;Username=game;Password=hidden-word";

        var printed = DirectoryTestService.Load(settings).ToString();

        Assert.DoesNotContain(Secret, printed, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden-word", printed, StringComparison.Ordinal);
    }

    private static DirectoryServiceConfiguration LoadWith(string key, string? value)
    {
        var settings = DirectoryTestService.Settings();
        settings[key] = value;
        return DirectoryTestService.Load(settings);
    }

    private static string RefusalWith(string? hidden, params (string Key, string? Value)[] changes)
    {
        var settings = DirectoryTestService.Settings();
        foreach (var (key, value) in changes)
        {
            settings.Remove(key);
            if (value is not null)
            {
                settings[key] = value;
            }
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => DirectoryTestService.Load(settings)).Message;
        if (!string.IsNullOrEmpty(hidden))
        {
            Assert.DoesNotContain(hidden, refusal, StringComparison.Ordinal);
        }

        return refusal;
    }
}
