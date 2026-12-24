using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Api;

namespace Mmorpg.Client.Core
{
    // Where the client reaches the service of a Shard's group. The directory, which the client is
    // configured with, names it for each Shard. The client never builds it from the Shard.
    public static class ShardGroupAddress
    {
        // An address of its own, or a path below the configured address. A Shard that names none,
        // or one that cannot be used, is reached at the configured address.
        public static string Of(ShardResponse shard, string configuredAddress)
        {
            var named = shard?.gameServiceAddress?.Trim() ?? string.Empty;
            var isPath = named.StartsWith("/", StringComparison.Ordinal)
                && !named.StartsWith("//", StringComparison.Ordinal);
            return ClientEnvironment.TryNormalizeAddress(isPath ? configuredAddress + named : named, out var address)
                ? address
                : configuredAddress;
        }

        // The group whose content the client starts with: one that runs, before one that does not.
        // Empty while the directory knows no Shard.
        public static string ForContent(IReadOnlyList<ShardResponse> shards, string configuredAddress)
        {
            var shard = shards?.FirstOrDefault(candidate => candidate.isOnline) ?? shards?.FirstOrDefault();
            return shard != null ? Of(shard, configuredAddress) : string.Empty;
        }
    }
}
