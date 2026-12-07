using NUnit.Framework;

namespace Capstone.AutoDirector.Tests
{
    public class SwitchControllerTests
    {
        private static readonly float[] WideBest = { 0.9f, 0.3f, 0.2f, 0.1f };
        private static readonly float[] FollowBest = { 0.3f, 0.9f, 0.2f, 0.1f };

        [Test]
        public void NoCutBeforeMinShotLength()
        {
            var s = new SwitchController(ShotKind.Wide, 0f);
            Assert.IsFalse(s.Update(1.0f, FollowBest, false, out _));
        }

        [Test]
        public void CutsAfterMinShotLengthWhenMarginExceeded()
        {
            var s = new SwitchController(ShotKind.Wide, 0f);
            s.Update(1.0f, FollowBest, false, out _);
            Assert.IsTrue(s.Update(3.0f, FollowBest, false, out var next));
            Assert.AreEqual(ShotKind.Follow, next);
        }

        [Test]
        public void SmallAdvantageDoesNotCut()
        {
            var s = new SwitchController(ShotKind.Wide, 0f);
            Assert.IsFalse(s.Update(10f, new[] { 0.50f, 0.55f, 0.2f, 0.1f }, false, out _));
        }

        [Test]
        public void ForcedCutNeedsOnlyForcedMinimum()
        {
            var s = new SwitchController(ShotKind.Wide, 0f);
            var closeUp = new[] { 0.5f, 0.5f, 0.5f, 0.9f };
            Assert.IsFalse(s.Update(0.5f, closeUp, true, out _));
            Assert.IsTrue(s.Update(1.0f, closeUp, true, out var next));
            Assert.AreEqual(ShotKind.CloseUp, next);
        }

        [Test]
        public void BrokenShotCutsEarly()
        {
            var s = new SwitchController(ShotKind.Wide, 0f);
            Assert.IsTrue(s.Update(1.0f, new[] { 0.05f, 0.12f, 0.1f, 0.1f }, false, out var next));
            Assert.AreEqual(ShotKind.Follow, next);
        }

        [Test]
        public void SingleTickSpikeIsIgnored()
        {
            var s = new SwitchController(ShotKind.Wide, 0f);
            for (int i = 1; i <= 40; i++) s.Update(i * 0.1f, new[] { 0.6f, 0.3f, 0.3f, 0.3f }, false, out _);
            Assert.IsFalse(s.Update(4.1f, new[] { 0.6f, 0.3f, 1.0f, 0.3f }, false, out _));
        }

        [Test]
        public void SustainedBetterCameraEventuallyCuts()
        {
            var s = new SwitchController(ShotKind.Wide, 0f);
            for (int i = 1; i <= 40; i++) s.Update(i * 0.1f, new[] { 0.6f, 0.3f, 0.3f, 0.3f }, false, out _);
            bool cut = false;
            ShotKind next = ShotKind.Wide;
            for (int i = 41; i <= 80 && !cut; i++)
                cut = s.Update(i * 0.1f, new[] { 0.3f, 0.3f, 0.9f, 0.3f }, false, out next);
            Assert.IsTrue(cut);
            Assert.AreEqual(ShotKind.Orbit, next);
        }

        [Test]
        public void RuleDirectorPrefersCloseUpForSpeakerEvent()
        {
            // Affinity table sanity check (no scene needed).
            Assert.Greater(RuleBasedDirector.Affinity(GameEventType.SpeakerChanged, ShotKind.CloseUp),
                           RuleBasedDirector.Affinity(GameEventType.SpeakerChanged, ShotKind.Wide));
            Assert.Greater(RuleBasedDirector.Affinity(GameEventType.Teleport, ShotKind.Wide),
                           RuleBasedDirector.Affinity(GameEventType.Teleport, ShotKind.CloseUp));
        }
    }
}
