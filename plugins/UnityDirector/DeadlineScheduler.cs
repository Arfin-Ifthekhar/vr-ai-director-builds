using System;

namespace VRAIDetector.UnityDirector
{
    /// <summary>Monotonic 30 Hz deadlines. Missed deadlines are skipped without shifting the phase.</summary>
    public sealed class DeadlineScheduler
    {
        private readonly double _interval;
        private bool _started;
        private double _next;
        public DeadlineScheduler(double hertz)
        {
            if (hertz <= 0 || double.IsNaN(hertz) || double.IsInfinity(hertz)) throw new ArgumentOutOfRangeException(nameof(hertz));
            _interval = 1.0 / hertz;
        }
        public bool Due(double now)
        {
            if (double.IsNaN(now) || double.IsInfinity(now)) throw new ArgumentOutOfRangeException(nameof(now));
            if (!_started) { _next = now; _started = true; }
            if (now + 1e-7 < _next) return false;
            do { _next += _interval; } while (_next <= now + 1e-7);
            return true;
        }
        public void Reset() { _started = false; _next = 0; }
    }
}
