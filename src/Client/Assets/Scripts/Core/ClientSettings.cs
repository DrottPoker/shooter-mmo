using System;

namespace Mmorpg.Client.Core
{
    // The client settings that the bootstrap reads once at start: the environment and the build
    // stamp of this client, where DirectoryService is, the request and realtime timeouts from the
    // configuration, how often the client checks the account session while it has no connection
    // that would end with it, and how long the client tries to restore a lost connection. They
    // never change afterwards.
    public sealed class ClientSettings
    {
        // Includes the initial silence before the first retry.
        public const int DefaultReconnectWindowSeconds = 60;

        // The environment of settings that come from no environment file, such as a test's.
        public const string UnnamedEnvironment = "unnamed";

        public ClientSettings(
            string directoryServiceBaseUrl,
            int requestTimeoutSeconds,
            int realtimeTimeoutSeconds,
            int sessionValidationIntervalSeconds,
            int reconnectWindowSeconds = DefaultReconnectWindowSeconds)
            : this(
                new ClientBuildInfo(Unnamed(directoryServiceBaseUrl), ClientBuildStamp.Editor),
                string.Empty,
                requestTimeoutSeconds,
                realtimeTimeoutSeconds,
                sessionValidationIntervalSeconds,
                reconnectWindowSeconds)
        {
        }

        public ClientSettings(
            ClientBuildInfo build,
            string directoryServiceOverride,
            int requestTimeoutSeconds,
            int realtimeTimeoutSeconds,
            int sessionValidationIntervalSeconds,
            int reconnectWindowSeconds = DefaultReconnectWindowSeconds)
        {
            if (build == null)
            {
                throw new ArgumentNullException(nameof(build));
            }

            var overrideAddress = string.Empty;
            if (!string.IsNullOrEmpty(directoryServiceOverride)
                && !ClientEnvironment.TryNormalizeAddress(directoryServiceOverride, out overrideAddress))
            {
                throw new ArgumentException(
                    "A DirectoryService override is an absolute http or https URL.",
                    nameof(directoryServiceOverride));
            }

            if (requestTimeoutSeconds <= 0
                || realtimeTimeoutSeconds <= 0
                || sessionValidationIntervalSeconds <= 0
                || reconnectWindowSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(requestTimeoutSeconds),
                    "Every timeout and interval must be positive.");
            }

            Environment = build.Environment;
            Build = build.Stamp;
            DirectoryServiceOverride = overrideAddress;
            DirectoryServiceBaseUrl = overrideAddress.Length > 0 ? overrideAddress : build.Environment.DirectoryServiceBaseUrl;
            RequestTimeoutSeconds = requestTimeoutSeconds;
            RealtimeTimeoutSeconds = realtimeTimeoutSeconds;
            SessionValidationIntervalSeconds = sessionValidationIntervalSeconds;
            ReconnectWindowSeconds = reconnectWindowSeconds;
        }

        // The environment this client was built for, or the Editor's local environment.
        public ClientEnvironment Environment { get; }

        // Which build this is.
        public ClientBuildStamp Build { get; }

        // The address that replaced the environment's at start, empty without an override.
        public string DirectoryServiceOverride { get; }

        public bool IsDirectoryServiceOverridden
        {
            get { return DirectoryServiceOverride.Length > 0; }
        }

        // Where the client finds the game: the override, or else the environment's address. The
        // requests to a Shard's group go to ShardGroupAddress.
        public string DirectoryServiceBaseUrl { get; }

        public int RequestTimeoutSeconds { get; }

        public int RealtimeTimeoutSeconds { get; }

        public int SessionValidationIntervalSeconds { get; }

        // Total time since the last World packet, including the realtime timeout.
        public int ReconnectWindowSeconds { get; }

        public static ClientSettings From(ClientConfig config, ClientBuildInfo build, string directoryServiceOverride)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            return new ClientSettings(
                build,
                directoryServiceOverride,
                config.RequestTimeoutSeconds,
                config.RealtimeTimeoutSeconds,
                config.SessionValidationIntervalSeconds,
                config.ReconnectWindowSeconds);
        }

        // The same settings with another DirectoryService, such as an unreachable one in a test.
        public ClientSettings WithDirectoryServiceBaseUrl(string directoryServiceBaseUrl)
        {
            return new ClientSettings(
                new ClientBuildInfo(new ClientEnvironment(Environment.Name, directoryServiceBaseUrl), Build),
                string.Empty,
                RequestTimeoutSeconds,
                RealtimeTimeoutSeconds,
                SessionValidationIntervalSeconds,
                ReconnectWindowSeconds);
        }

        private static ClientEnvironment Unnamed(string directoryServiceBaseUrl)
        {
            if (!ClientEnvironment.TryNormalizeAddress(directoryServiceBaseUrl, out _))
            {
                throw new ArgumentException("A DirectoryService base URL is required.", nameof(directoryServiceBaseUrl));
            }

            return new ClientEnvironment(UnnamedEnvironment, directoryServiceBaseUrl);
        }
    }
}
