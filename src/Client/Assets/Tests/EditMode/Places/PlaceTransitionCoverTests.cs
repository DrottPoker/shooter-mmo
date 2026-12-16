using Mmorpg.Client.Gameplay;
using NUnit.Framework;

namespace Mmorpg.Client.Tests.EditMode
{
    // The rules of the cover over the World while the local player changes place, frame by frame:
    // what covers it, how fast, what releases it, and the turn of the camera.
    public sealed class PlaceTransitionCoverTests
    {
        private const int Surface = 0;
        private const int Cellar = 1;
        private const float Frame = 0.05f;

        private PlaceTransitionCover cover;

        [Test]
        public void LoadingHoldsTheFirstPlaceAndCorrectionsPastTheNetworkTimeout()
        {
            foreach (var place in new[] { Cellar, Surface, Cellar })
            {
                Assert.That(cover.Advance(Frame, place, false, true), Is.True);
                cover.Advance(PlaceTransitionCover.GiveUpSeconds + Frame, place, false, true);
                cover.Advance(PlaceTransitionCover.FadeInSeconds + Frame, place, false, true);
                Assert.That(cover.Alpha, Is.EqualTo(1f));
                cover.Advance(PlaceTransitionCover.FadeInSeconds + Frame, place, false);
                Assert.That(cover.IsCovered, Is.False);
            }
        }

        [SetUp]
        public void SetUp()
        {
            cover = new PlaceTransitionCover();
        }

        [Test]
        public void TheFirstPlaceIsTakenWithoutACover()
        {
            Assert.That(cover.HasPlace, Is.False);
            Assert.That(cover.Place, Is.EqualTo(-1));

            Assert.That(cover.Advance(Frame, Surface, false), Is.True);
            Assert.That(cover.HasPlace, Is.True);
            Assert.That(cover.Place, Is.EqualTo(Surface));
            Assert.That(cover.Alpha, Is.Zero);
            Assert.That(cover.Advance(Frame, Surface, false), Is.False);
            Assert.That(cover.IsCovered, Is.False);

            // A new local player starts again without a cover, also in the cellar.
            cover.Reset();
            Assert.That(cover.Advance(Frame, Cellar, false), Is.True);
            Assert.That(cover.Alpha, Is.Zero);
        }

        // Rule 1: the predicted position enters a volume, and the cover rises over FadeOutSeconds,
        // from the frame after.
        [Test]
        public void EnteringAVolumeFadesTheWorldOut()
        {
            cover.Advance(Frame, Surface, false);

            cover.Advance(0.1f, Surface, true);
            Assert.That(cover.Alpha, Is.Zero);
            cover.Advance(0.1f, Surface, true);
            Assert.That(cover.Alpha, Is.EqualTo(0.1f / PlaceTransitionCover.FadeOutSeconds).Within(0.0001f));
            cover.Advance(0.1f, Surface, true);
            cover.Advance(0.1f, Surface, true);
            Assert.That(cover.Alpha, Is.EqualTo(1f));
        }

        // Rules 2 and 4: the message covers at once, and the cover releases a frame after an owner
        // snapshot reached the message's tick, so the snap is on the transform under the black.
        [Test]
        public void TheMessageCoversAtOnceAndReleasesAFrameAfterItsSnapshot()
        {
            cover.Advance(Frame, Surface, false);
            cover.NoteSnapshot(99);

            cover.ReceiveMessage(100);
            Assert.That(cover.Alpha, Is.EqualTo(1f));
            Assert.That(cover.IsMessagePending, Is.True);
            cover.Advance(Frame, Surface, true);
            Assert.That(cover.Alpha, Is.EqualTo(1f));

            // The snapshot of the message's tick arrives; the character shows in the cellar the
            // frame after, still under the cover.
            cover.NoteSnapshot(100);
            cover.Advance(Frame, Surface, true);
            Assert.That(cover.Alpha, Is.EqualTo(1f));
            Assert.That(cover.Advance(Frame, Cellar, false), Is.True);
            Assert.That(cover.Alpha, Is.EqualTo(1f));
            Assert.That(cover.IsMessagePending, Is.False);

            cover.Advance(0.1f, Cellar, false);
            Assert.That(cover.Alpha, Is.EqualTo(1f - (0.1f / PlaceTransitionCover.FadeInSeconds)).Within(0.0001f));
            AdvanceFor(PlaceTransitionCover.FadeInSeconds, Cellar, false);
            Assert.That(cover.Alpha, Is.Zero);
            Assert.That(cover.IsCovered, Is.False);
        }

        // The snapshot may come before the message: the message then releases a frame later.
        [Test]
        public void TheSnapshotMayArriveBeforeTheMessage()
        {
            cover.Advance(Frame, Surface, false);
            cover.NoteSnapshot(100);
            Assert.That(cover.Advance(Frame, Cellar, false), Is.True);
            Assert.That(cover.Alpha, Is.EqualTo(1f), "rule 3");

            cover.ReceiveMessage(100);
            cover.Advance(Frame, Cellar, false);
            Assert.That(cover.Alpha, Is.EqualTo(1f));
            Assert.That(cover.IsMessagePending, Is.True);
            cover.Advance(Frame, Cellar, false);
            Assert.That(cover.IsMessagePending, Is.False);
            Assert.That(cover.Alpha, Is.EqualTo(1f));
            cover.Advance(Frame, Cellar, false);
            Assert.That(cover.Alpha, Is.LessThan(1f));
        }

        // A pending message waits for its snapshot, also past the grace of a change of place.
        [Test]
        public void APendingMessageWaitsForItsSnapshot()
        {
            cover.Advance(Frame, Surface, false);
            cover.ReceiveMessage(200);
            cover.Advance(Frame, Cellar, false);
            AdvanceFor(PlaceTransitionCover.MessageGraceSeconds * 3f, Cellar, false);
            Assert.That(cover.Alpha, Is.EqualTo(1f));

            cover.NoteSnapshot(199);
            cover.Advance(Frame, Cellar, false);
            cover.Advance(Frame, Cellar, false);
            Assert.That(cover.Alpha, Is.EqualTo(1f), "an older snapshot does not release");

            cover.NoteSnapshot(201);
            cover.Advance(Frame, Cellar, false);
            cover.Advance(Frame, Cellar, false);
            cover.Advance(Frame, Cellar, false);
            Assert.That(cover.Alpha, Is.LessThan(1f));
        }

        // Rule 3: the place changes without a message, as after an admin teleport: the cover is
        // black at once and releases after MessageGraceSeconds.
        [Test]
        public void AChangeOfPlaceWithoutAMessageCoversAndReleasesAfterTheGrace()
        {
            cover.Advance(Frame, Surface, false);

            Assert.That(cover.Advance(0.2f, Cellar, false), Is.True);
            Assert.That(cover.Alpha, Is.EqualTo(1f));
            Assert.That(cover.Place, Is.EqualTo(Cellar));
            cover.Advance(0.2f, Cellar, false);
            Assert.That(cover.Alpha, Is.EqualTo(1f), "0.2 s of the grace passed");
            cover.Advance(0.2f, Cellar, false);
            Assert.That(cover.Alpha, Is.EqualTo(1f), "released, fading from the next frame");
            cover.Advance(0.2f, Cellar, false);
            Assert.That(cover.Alpha, Is.EqualTo(1f - (0.2f / PlaceTransitionCover.FadeInSeconds)).Within(0.0001f));

            // Back to the surface the same way.
            AdvanceFor(1f, Cellar, false);
            Assert.That(cover.Advance(Frame, Surface, false), Is.True);
            Assert.That(cover.Alpha, Is.EqualTo(1f));
        }

        // Rule 4: without a message and without a change of place the cover gives up after
        // GiveUpSeconds, and rule 1 waits until the predicted position left every volume.
        [Test]
        public void TheCoverGivesUpAndWaitsUntilThePredictionLeavesTheVolumes()
        {
            cover.Advance(0.5f, Surface, false);
            for (var frame = 0; frame < 6; frame++)
            {
                cover.Advance(0.5f, Surface, true);
            }

            Assert.That(cover.Alpha, Is.EqualTo(1f), "2.5 s of the cover passed");
            cover.Advance(0.5f, Surface, true);
            Assert.That(cover.Alpha, Is.EqualTo(1f), "given up, fading from the next frame");
            cover.Advance(0.5f, Surface, true);
            Assert.That(cover.Alpha, Is.Zero);
            cover.Advance(0.5f, Surface, true);
            cover.Advance(0.5f, Surface, true);
            Assert.That(cover.Alpha, Is.Zero, "still in the volume");

            cover.Advance(0.5f, Surface, false);
            cover.Advance(0.1f, Surface, true);
            cover.Advance(0.1f, Surface, true);
            Assert.That(cover.Alpha, Is.GreaterThan(0f), "a new entry covers again");
        }

        // A message whose snapshot never comes is given up as well.
        [Test]
        public void AMessageWithoutItsSnapshotIsGivenUp()
        {
            cover.Advance(Frame, Surface, false);
            cover.ReceiveMessage(300);
            AdvanceFor(PlaceTransitionCover.GiveUpSeconds + Frame, Surface, false);
            cover.Advance(Frame, Surface, false);
            Assert.That(cover.Alpha, Is.LessThan(1f));
            Assert.That(cover.IsMessagePending, Is.False);
        }

        // Rule 5: a new trigger during the fade covers again by the rule that fired.
        [Test]
        public void ANewTriggerDuringTheFadeCoversAgain()
        {
            cover.Advance(Frame, Surface, false);
            cover.Advance(0.2f, Cellar, false);
            AdvanceFor(0.4f, Cellar, false);
            cover.Advance(0.1f, Cellar, false);
            var fading = cover.Alpha;
            Assert.That(fading, Is.InRange(0.01f, 0.99f));

            cover.ReceiveMessage(400);
            Assert.That(cover.Alpha, Is.EqualTo(1f), "the message is black at once");

            var entering = new PlaceTransitionCover();
            entering.Advance(Frame, Surface, false);
            entering.Advance(0.2f, Cellar, false);
            AdvanceFor(entering, 0.4f, Cellar, false);
            entering.Advance(0.1f, Cellar, false);
            var before = entering.Alpha;
            entering.Advance(0.05f, Cellar, true);
            entering.Advance(0.05f, Cellar, true);
            Assert.That(entering.Alpha, Is.GreaterThan(before), "a volume fades it out again");
        }

        // A new movement session counts its ticks anew, so its message no longer waits.
        [Test]
        public void ANewSessionForgetsThePendingMessage()
        {
            cover.Advance(Frame, Surface, false);
            cover.ReceiveMessage(500);
            cover.Advance(Frame, Cellar, false);
            cover.ForgetSession();
            Assert.That(cover.IsMessagePending, Is.False);
            AdvanceFor(PlaceTransitionCover.MessageGraceSeconds + Frame, Cellar, false);
            cover.Advance(Frame, Cellar, false);
            Assert.That(cover.Alpha, Is.LessThan(1f));
        }

        [Test]
        public void TicksCompareAcrossTheirWrap()
        {
            Assert.That(PlaceTransitionCover.IsAtOrAfter(5, 5), Is.True);
            Assert.That(PlaceTransitionCover.IsAtOrAfter(6, 5), Is.True);
            Assert.That(PlaceTransitionCover.IsAtOrAfter(4, 5), Is.False);
            Assert.That(PlaceTransitionCover.IsAtOrAfter(2, uint.MaxValue - 2), Is.True);
            Assert.That(PlaceTransitionCover.IsAtOrAfter(uint.MaxValue - 2, 2), Is.False);
        }

        // The camera keeps its angle to the direction of travel: walking into an end faces the
        // opposite of its arrival yaw, and the character comes out facing the other end's.
        [TestCase(180f, 0f, 0f)]
        [TestCase(0f, 180f, 0f)]
        [TestCase(90f, 0f, -90f)]
        [TestCase(0f, 90f, 90f)]
        [TestCase(0f, 0f, 180f)]
        public void TheCameraTurnsByTheDifferenceOfTheDirections(float arrivalYaw, float enteredEndArrivalYaw, float expected)
        {
            var turn = PlaceTransitionPresenter.TurnDegrees(arrivalYaw, enteredEndArrivalYaw);
            Assert.That(UnityEngine.Mathf.Abs(UnityEngine.Mathf.DeltaAngle(turn, expected)), Is.LessThan(0.001f));
            Assert.That(turn, Is.InRange(-180f, 180f));
        }

        [Test]
        public void AdvancingAllocatesNothing()
        {
            void Frames()
            {
                cover.Advance(Frame, Surface, false);
                cover.Advance(Frame, Surface, true);
                cover.ReceiveMessage(7);
                cover.NoteSnapshot(7);
                cover.Advance(Frame, Cellar, false);
                cover.Advance(Frame, Cellar, false);
                cover.Advance(Frame, Cellar, false);
            }

            Assert.That(ManagedAllocations.Of(Frames), Is.Zero);
        }

        private void AdvanceFor(float seconds, int place, bool inVolume)
        {
            AdvanceFor(cover, seconds, place, inVolume);
        }

        private static void AdvanceFor(PlaceTransitionCover target, float seconds, int place, bool inVolume)
        {
            for (var passed = 0f; passed < seconds - 0.0001f; passed += Frame)
            {
                target.Advance(Frame, place, inVolume);
            }
        }
    }
}
