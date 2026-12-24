using Mmorpg.Client.Api;
using Mmorpg.Client.Core;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The directory names where a Shard's group answers, and the client goes there and nowhere else.
    public sealed class ShardGroupAddressTests
    {
        private const string Configured = "https://game.test";

        [TestCase("http://localhost:5020/", "http://localhost:5020")]
        [TestCase("/groups/group-1", "https://game.test/groups/group-1")]
        [TestCase(null, Configured)]
        [TestCase("", Configured)]
        [TestCase("//elsewhere.test", Configured)]
        [TestCase("ftp://elsewhere.test", Configured)]
        [TestCase("group-1", Configured)]
        public void AGroupIsReachedWhereTheDirectorySaysSo(string named, string expected)
        {
            Assert.That(ShardGroupAddress.Of(Shard(true, named), Configured), Is.EqualTo(expected));
        }

        [Test]
        public void TheFirstContentComesFromAGroupThatRuns()
        {
            var shards = new[] { Shard(false, "/groups/group-1"), Shard(true, "/groups/group-2") };

            Assert.That(ShardGroupAddress.ForContent(shards, Configured), Is.EqualTo("https://game.test/groups/group-2"));
            shards[1].isOnline = false;
            Assert.That(ShardGroupAddress.ForContent(shards, Configured), Is.EqualTo("https://game.test/groups/group-1"));
            Assert.That(ShardGroupAddress.ForContent(new ShardResponse[0], Configured), Is.Empty);
            Assert.That(ShardGroupAddress.ForContent(null, Configured), Is.Empty);
        }

        // The selected Shard decides, and a server from before the directory names no address.
        [Test]
        public void TheSessionKnowsTheGroupOfItsShard()
        {
            var session = new ClientSession(new ClientSettings(Configured, 10, 10, 5));
            session.SignIn(new AuthResponse());
            Assert.That(session.GroupAddress, Is.EqualTo(Configured));

            var named = JsonUtility.FromJson<ShardResponse>("{\"id\":\"s\",\"gameServiceAddress\":\"/groups/group-1\"}");
            session.Select(new CharacterResponse(), named);
            Assert.That(session.GroupAddress, Is.EqualTo("https://game.test/groups/group-1"));

            var unnamed = JsonUtility.FromJson<ShardResponse>("{\"id\":\"s\",\"gameServiceAddress\":null}");
            session.Select(new CharacterResponse(), unnamed);
            Assert.That(session.GroupAddress, Is.EqualTo(Configured));
        }

        private static ShardResponse Shard(bool isOnline, string address)
        {
            return new ShardResponse { isOnline = isOnline, gameServiceAddress = address };
        }
    }
}
