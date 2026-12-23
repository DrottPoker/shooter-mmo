using Mmorpg.Client.Networking;
using NUnit.Framework;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class AccountSessionCheckTests
    {
        [Test]
        public void AConnectionThatIsAliveReplacesTheCheck()
        {
            var check = new AccountSessionCheck(30f);

            for (var now = 0f; now <= 600f; now += 1f)
            {
                Assert.That(check.IsDue(now, isSignedIn: true, isConnectionAlive: true), Is.False);
            }
        }

        [Test]
        public void WithoutAConnectionTheCheckRunsOncePerInterval()
        {
            var check = new AccountSessionCheck(30f);
            Assert.That(check.IsDue(100f, isSignedIn: true, isConnectionAlive: true), Is.False);

            Assert.That(check.IsDue(129f, isSignedIn: true, isConnectionAlive: false), Is.False);
            Assert.That(check.IsDue(130f, isSignedIn: true, isConnectionAlive: false), Is.True);
            Assert.That(check.IsDue(131f, isSignedIn: true, isConnectionAlive: false), Is.False);
            Assert.That(check.IsDue(160f, isSignedIn: true, isConnectionAlive: false), Is.True);
        }

        [Test]
        public void SigningInStartsTheIntervalAnew()
        {
            var check = new AccountSessionCheck(30f);
            Assert.That(check.IsDue(500f, isSignedIn: false, isConnectionAlive: false), Is.False);

            Assert.That(check.IsDue(529f, isSignedIn: true, isConnectionAlive: false), Is.False);
            Assert.That(check.IsDue(530f, isSignedIn: true, isConnectionAlive: false), Is.True);
        }
    }
}
