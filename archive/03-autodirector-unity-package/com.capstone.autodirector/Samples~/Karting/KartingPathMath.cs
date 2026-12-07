using System;

namespace Capstone.AutoDirector.KartingSupport
{
    /// <summary>
    /// Pure math for the kart autopilot (no Unity types, so it can be unit-tested outside Unity).
    /// Everything is on the ground plane: x = world X, z = world Z. Unity's "right" for heading (fx, fz) is (fz, -fx).
    /// </summary>
    public static class KartingPathMath
    {
        /// <summary>
        /// Closed Catmull-Rom spline through the given points, resampled every ~spacing metres.
        /// Returns false if fewer than 3 points are given.
        /// </summary>
        public static bool BuildClosedPath(float[] px, float[] pz, float spacing, out float[] sx, out float[] sz)
        {
            sx = sz = null;
            if (px == null || pz == null || px.Length != pz.Length || px.Length < 3) return false;
            int n = px.Length;
            var xs = new System.Collections.Generic.List<float>();
            var zs = new System.Collections.Generic.List<float>();
            for (int i = 0; i < n; i++)
            {
                int i0 = (i + n - 1) % n, i1 = i, i2 = (i + 1) % n, i3 = (i + 2) % n;
                float segLen = Dist(px[i1], pz[i1], px[i2], pz[i2]);
                int steps = Math.Max(2, (int)Math.Ceiling(segLen / Math.Max(0.5f, spacing)));
                for (int s = 0; s < steps; s++)
                {
                    float t = (float)s / steps;
                    xs.Add(CatmullRom(px[i0], px[i1], px[i2], px[i3], t));
                    zs.Add(CatmullRom(pz[i0], pz[i1], pz[i2], pz[i3], t));
                }
            }
            sx = xs.ToArray();
            sz = zs.ToArray();
            return true;
        }

        private static float CatmullRom(float p0, float p1, float p2, float p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        public static float Dist(float ax, float az, float bx, float bz)
        {
            float dx = bx - ax, dz = bz - az;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Index of the path point nearest to (x, z). Searches +-window around hint (window &lt;= 0 = search all).</summary>
        public static int NearestIndex(float[] sx, float[] sz, float x, float z, int hint, int window)
        {
            int n = sx.Length;
            int best = 0;
            float bd = float.MaxValue;
            if (window <= 0 || hint < 0)
            {
                for (int i = 0; i < n; i++)
                {
                    float d = Sq(sx[i] - x) + Sq(sz[i] - z);
                    if (d < bd) { bd = d; best = i; }
                }
                return best;
            }
            for (int k = -window; k <= window; k++)
            {
                int i = ((hint + k) % n + n) % n;
                float d = Sq(sx[i] - x) + Sq(sz[i] - z);
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        private static float Sq(float v) => v * v;

        /// <summary>Walk forward along the closed path from index `from` until `distance` metres have passed.</summary>
        public static int AdvanceByDistance(float[] sx, float[] sz, int from, float distance)
        {
            int n = sx.Length;
            int i = from;
            float acc = 0f;
            int guard = 0;
            while (acc < distance && guard++ < n)
            {
                int j = (i + 1) % n;
                acc += Dist(sx[i], sz[i], sx[j], sz[j]);
                i = j;
            }
            return i;
        }

        /// <summary>Total length of the closed path in metres.</summary>
        public static float Length(float[] sx, float[] sz)
        {
            float len = 0f;
            for (int i = 0; i < sx.Length; i++)
            {
                int j = (i + 1) % sx.Length;
                len += Dist(sx[i], sz[i], sx[j], sz[j]);
            }
            return len;
        }

        /// <summary>Signed distance of (x,z) from path point `idx` measured sideways (positive = to the right of the path direction).</summary>
        public static float CrossTrack(float[] sx, float[] sz, int idx, float x, float z)
        {
            int n = sx.Length;
            int j = (idx + 1) % n;
            float dx = sx[j] - sx[idx], dz = sz[j] - sz[idx];
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-5f) return 0f;
            dx /= len; dz /= len;
            float rx = dz, rz = -dx; // right of the path direction
            return (x - sx[idx]) * rx + (z - sz[idx]) * rz;
        }

        /// <summary>
        /// Pure pursuit steering in [-1, 1]. (px,pz) kart position, (fx,fz) kart forward (any length), (tx,tz) the lookahead point.
        /// Positive = steer right. maxSteerDeg = the angle to the target that gives full lock.
        /// </summary>
        public static float Steer(float px, float pz, float fx, float fz, float tx, float tz, float maxSteerDeg)
        {
            float fl = (float)Math.Sqrt(fx * fx + fz * fz);
            if (fl < 1e-5f) return 0f;
            fx /= fl; fz /= fl;
            float vx = tx - px, vz = tz - pz;
            float lateral = vx * fz - vz * fx;      // dot(v, right) with right = (fz, -fx)
            float forward = vx * fx + vz * fz;
            float angle = (float)Math.Atan2(lateral, forward) * 57.29578f;
            float s = angle / Math.Max(1f, maxSteerDeg);
            return s < -1f ? -1f : (s > 1f ? 1f : s);
        }

        /// <summary>
        /// How sharp the path is over the next `distance` metres: the largest heading change (degrees) between the
        /// direction at `from` and any later direction within that distance.
        /// </summary>
        public static float UpcomingTurnDegrees(float[] sx, float[] sz, int from, float distance)
        {
            int n = sx.Length;
            float baseAng = HeadingAt(sx, sz, from);
            float acc = 0f, worst = 0f;
            int i = from, guard = 0;
            while (acc < distance && guard++ < n)
            {
                int j = (i + 1) % n;
                acc += Dist(sx[i], sz[i], sx[j], sz[j]);
                i = j;
                float d = Math.Abs(AngleDiffDeg(HeadingAt(sx, sz, i), baseAng));
                if (d > worst) worst = d;
            }
            return worst;
        }

        private static float HeadingAt(float[] sx, float[] sz, int i)
        {
            int j = (i + 1) % sx.Length;
            return (float)Math.Atan2(sx[j] - sx[i], sz[j] - sz[i]) * 57.29578f; // 0 = +Z, 90 = +X
        }

        public static float AngleDiffDeg(float a, float b)
        {
            float d = (a - b) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        /// <summary>Target speed: maxSpeed on straights, down to minSpeed for turns of 90 degrees or more.</summary>
        public static float TargetSpeed(float upcomingTurnDeg, float minSpeed, float maxSpeed)
        {
            float t = Math.Min(1f, upcomingTurnDeg / 90f);
            return maxSpeed + (minSpeed - maxSpeed) * t;
        }

        /// <summary>
        /// Throttle/brake decision with a dead band. Returns throttle (true = accelerate). `brake` is only set when
        /// far above target, because in this game braking also starts a drift.
        /// </summary>
        public static void SpeedControl(float speed, float target, out bool accelerate, out bool brake)
        {
            accelerate = speed < target;
            brake = speed > target * 1.5f + 1f;
        }
    }
}
