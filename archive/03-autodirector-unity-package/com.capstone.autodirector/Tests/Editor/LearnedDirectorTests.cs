using System;
using NUnit.Framework;
using UnityEngine;

namespace Capstone.AutoDirector.Tests
{
    public class LearnedDirectorTests
    {
        // One linear layer that only cares about "this camera is CloseUp" (feature index 9).
        private static LearnedDirector CloseUpLover()
        {
            var w = new float[FeatureEncoder.Dim];
            w[9] = 10f;
            var m = new ModelData
            {
                schema = "test",
                inputDim = FeatureEncoder.Dim,
                layers = new[] { new ModelLayer { inDim = FeatureEncoder.Dim, outDim = 1, activation = "none", w = w, b = new float[1] } },
            };
            return new LearnedDirector(m);
        }

        private static DirectorContext Ctx(ShotKind current, float sinceEvent, float strength) => new DirectorContext
        {
            Features = new ShotFeatures[4],
            Current = current,
            HasEvent = true,
            TimeSinceEvent = sinceEvent,
            LastEvent = new GameEvent(GameEventType.Hit, "", Vector3.zero, 0f, strength),
        };

        [Test]
        public void ScoresAreProbabilities()
        {
            var p = new float[4];
            CloseUpLover().Score(Ctx(ShotKind.Wide, 10f, 0.5f), p, out _);
            Assert.AreEqual(1f, p[0] + p[1] + p[2] + p[3], 1e-4f);
            Assert.Greater(p[3], p[0]);
        }

        [Test]
        public void StrongFreshEventForcesCutToConfidentCamera()
        {
            var p = new float[4];
            CloseUpLover().Score(Ctx(ShotKind.Wide, 0.1f, 0.9f), p, out bool force);
            Assert.IsTrue(force);
        }

        [Test]
        public void NoForceWhenAlreadyOnBestCameraOrEventIsOld()
        {
            var p = new float[4];
            var d = CloseUpLover();
            d.Score(Ctx(ShotKind.CloseUp, 0.1f, 0.9f), p, out bool f1);
            d.Score(Ctx(ShotKind.Wide, 1.0f, 0.9f), p, out bool f2);
            Assert.IsFalse(f1);
            Assert.IsFalse(f2);
        }

        [Test]
        public void RejectsModelWithWrongInputSize()
        {
            var m = new ModelData { inputDim = FeatureEncoder.Dim - 1, layers = new[] { new ModelLayer { inDim = 1, outDim = 1, w = new float[1], b = new float[1] } } };
            Assert.Throws<ArgumentException>(() => new LearnedDirector(m));
        }
    }
}
