using KartGame.KartSystems;
using UnityEngine;

namespace Capstone.AutoDirector.KartingSupport
{
    /// <summary>
    /// Simple autopilot: follows a closed loop of waypoints with pure pursuit and writes the result into the kart's
    /// KeyboardInput (the same input the VR steering wheel uses). Used for opponent karts, and optionally for the
    /// player's kart so races can be recorded without a human or a headset.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class KartingPathDriver : MonoBehaviour
    {
        public ArcadeKart kart;
        public KeyboardInput input;
        [Tooltip("World-space waypoints of the racing loop, in driving order.")]
        public Vector3[] waypoints;
        public bool active = true;

        [Header("Style")]
        [Tooltip("1 = full pace. Opponents get 0.8-0.97 so they spread out and overtake.")]
        [Range(0.3f, 1.1f)] public float skill = 0.95f;
        [Tooltip("Metres to the right (+) or left (-) of the centre line.")]
        public float lateralOffset;
        public float minSpeed = 7f;
        [Tooltip("Top speed to aim for on straights (m/s). 0 = 90% of the kart's top speed.")]
        public float maxSpeed;
        public float lookaheadMin = 6f;
        public float lookaheadPerSpeed = 0.5f;
        public float maxSteerDegrees = 35f;
        public float spacing = 2f;

        [Header("Recovery")]
        public float stuckSeconds = 4f;
        public float ignoreStuckBeforeSeconds = 10f;

        public int PathIndex { get; private set; }
        public float PathLength { get; private set; }

        private float[] _sx, _sz;
        private float _stuck, _flipped;

        private void Awake()
        {
            if (kart == null) kart = GetComponent<ArcadeKart>();
            if (input == null) input = GetComponent<KeyboardInput>();
        }

        private void Start() => BuildPath();

        public void SetWaypoints(Vector3[] w)
        {
            waypoints = w;
            BuildPath();
        }

        private void BuildPath()
        {
            if (waypoints == null || waypoints.Length < 3) return;
            var x = new float[waypoints.Length];
            var z = new float[waypoints.Length];
            for (int i = 0; i < waypoints.Length; i++) { x[i] = waypoints[i].x; z[i] = waypoints[i].z; }
            if (KartingPathMath.BuildClosedPath(x, z, spacing, out _sx, out _sz))
            {
                PathLength = KartingPathMath.Length(_sx, _sz);
                PathIndex = KartingPathMath.NearestIndex(_sx, _sz, transform.position.x, transform.position.z, -1, 0);
            }
        }

        private void LateUpdate()
        {
            if (!active || _sx == null || kart == null || input == null || kart.Rigidbody == null) return;

            Vector3 pos = transform.position;
            PathIndex = KartingPathMath.NearestIndex(_sx, _sz, pos.x, pos.z, PathIndex, 60);

            Vector3 vel = kart.Rigidbody.velocity;
            vel.y = 0f;
            float speed = vel.magnitude;

            int look = KartingPathMath.AdvanceByDistance(_sx, _sz, PathIndex, lookaheadMin + speed * lookaheadPerSpeed);
            float tx = _sx[look], tz = _sz[look];
            if (Mathf.Abs(lateralOffset) > 0.01f)
            {
                int nxt = (look + 1) % _sx.Length;
                float dx = _sx[nxt] - tx, dz = _sz[nxt] - tz;
                float len = Mathf.Sqrt(dx * dx + dz * dz);
                if (len > 1e-4f) { tx += dz / len * lateralOffset; tz += -dx / len * lateralOffset; } // right of travel
            }

            Vector3 fwd = transform.forward;
            input.turnAngle = KartingPathMath.Steer(pos.x, pos.z, fwd.x, fwd.z, tx, tz, maxSteerDegrees);

            float top = maxSpeed > 0f ? maxSpeed : kart.GetMaxSpeed() * 0.9f;
            float turn = KartingPathMath.UpcomingTurnDegrees(_sx, _sz, PathIndex, 12f + speed * 1.5f);
            float target = KartingPathMath.TargetSpeed(turn, minSpeed, top) * skill;
            KartingPathMath.SpeedControl(speed, target, out bool accel, out bool brake);
            input.accelerate = accel;
            input.brake = brake;

            CheckStuck(speed);
        }

        private void CheckStuck(float speed)
        {
            if (Time.timeSinceLevelLoad < ignoreStuckBeforeSeconds) return;
            _stuck = speed < 0.6f ? _stuck + Time.deltaTime : 0f;
            _flipped = Vector3.Dot(transform.up, Vector3.up) < 0.3f ? _flipped + Time.deltaTime : 0f;
            if (_stuck > stuckSeconds || _flipped > 2f) PutBackOnPath();
        }

        /// <summary>Teleport the kart to the nearest path point, facing along the path, and stop it.</summary>
        public void PutBackOnPath()
        {
            _stuck = _flipped = 0f;
            if (_sx == null) return;
            int i = KartingPathMath.NearestIndex(_sx, _sz, transform.position.x, transform.position.z, -1, 0);
            int j = KartingPathMath.AdvanceByDistance(_sx, _sz, i, 4f);
            Vector3 dir = new Vector3(_sx[j] - _sx[i], 0f, _sz[j] - _sz[i]);
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            Vector3 p = new Vector3(_sx[i], transform.position.y + 0.5f, _sz[i]);
            kart.Rigidbody.velocity = Vector3.zero;
            kart.Rigidbody.angularVelocity = Vector3.zero;
            transform.SetPositionAndRotation(p, Quaternion.LookRotation(dir.normalized, Vector3.up));
            Debug.Log("[AutoDirector] Autopilot put " + name + " back on the path.");
        }

        private void OnDrawGizmosSelected()
        {
            if (_sx == null) return;
            Gizmos.color = Color.cyan;
            for (int i = 0; i < _sx.Length; i++)
            {
                int j = (i + 1) % _sx.Length;
                Gizmos.DrawLine(new Vector3(_sx[i], transform.position.y + 0.3f, _sz[i]), new Vector3(_sx[j], transform.position.y + 0.3f, _sz[j]));
            }
        }
    }
}
