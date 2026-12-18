using System.IO;
using System.Text;
using Mmorpg.Client.Core;
using Mmorpg.WorldData.Content;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class AssetReleaseTests
    {
        private static AssetReleaseFile File(string name)
        {
            return new AssetReleaseFile { name = name, sha256 = new string('a', 64), size = 123 };
        }

        private static AssetRelease Example()
        {
            return new AssetRelease
            {
                formatVersion = AssetRelease.Format,
                platform = AssetRelease.Platform,
                unityVersion = Application.unityVersion,
                catalog = File("catalog.bin"),
                bundles = new[] { File("world.bundle"), File("audio.bundle") }
            };
        }

        [Test]
        public void TheDigestCoversTheIndexAndOnlyAValidDigestCanMakeAFileName()
        {
            var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(Example()));
            var digest = AssetRelease.Digest(new MemoryStream(bytes));
            Assert.That(ClientAssetRelease.TryReadIndex(bytes, digest, out var release), Is.True);
            Assert.That(release.catalog.FileName, Is.EqualTo(new string('a', 64) + ".bin"));
            bytes[0] ^= 1;
            Assert.That(ClientAssetRelease.TryReadIndex(bytes, digest, out _), Is.False);
            release.catalog.sha256 = "../file";
            Assert.That(release.IsValid(), Is.False);
        }

        [Test]
        public void MissingAudioUnderAnAddressableFolderReportsAnError()
        {
            Assert.That(ClientAssets.TryLoadNow<AudioClip>(ClientAddresses.AudioPrefix + "delivery-probe.wav",
                out _, out var error), Is.False);
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void AssetReleaseUrlsArePinnedAndPlainHttpIsLocalOnly()
        {
            var file = new string('0', 64) + ".json";
            Assert.That(ContentRevision.TryAssetRevision("http://127.0.0.1:8080/" + file, out _), Is.True);
            Assert.That(ContentRevision.TryAssetRevision("http://cdn.test/" + file, out _), Is.False);
            Assert.That(ContentRevision.TryAssetRevision("https://cdn.test/" + file + "?other", out _), Is.False);
            Assert.That(ContentRevision.TryAssetRevision("https://cdn.test/latest.json", out _), Is.False);
        }

        [Test]
        public void APartialDuplicateOversizedOrForeignReleaseCannotActivate()
        {
            var release = Example();
            release.unityVersion = "another";
            Assert.That(release.IsCompatible(), Is.False);
            release = Example();
            release.bundles = new[] { File("one.bundle"), File("ONE.bundle") };
            Assert.That(release.IsValid(), Is.False);
            release.bundles = new[] { File("../two.bundle") };
            Assert.That(release.IsValid(), Is.False);
            release.bundles = new[] { File("one.bundle") };
            release.bundles[0].size = long.MaxValue;
            Assert.That(release.IsValid(), Is.False);
            release.bundles = null;
            Assert.That(release.IsValid(), Is.False);
        }
    }
}
