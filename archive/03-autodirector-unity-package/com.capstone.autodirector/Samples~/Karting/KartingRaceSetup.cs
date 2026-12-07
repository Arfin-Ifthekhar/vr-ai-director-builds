using System.Collections.Generic;
using System.IO;
using KartGame.KartSystems;
using UnityEngine;

namespace Capstone.AutoDirector.KartingSupport
{
    /// <summary>
    /// Makes a Karting scene into a race the director can work with, without a human or a headset:
    ///  - spawns opponent karts behind the player on the starting grid, each driven by a KartingPathDriver;
    ///  - optionally puts the player's kart on autopilot (and adds the keyboard driver for manual testing);
    ///  - can record the racing loop by driving one lap (F10 start/stop) if no waypoints were supplied.
    /// It runs before the game's own scripts (Awake, execution order -200), so GameFlowManager sees the opponents,
    /// holds them during the countdown and releases them at the start together with the player.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class KartingRaceSetup : MonoBehaviour
    {
        [Header("Opponents")]
        [Tooltip("Kart prefab for opponents, e.g. Assets/Karting/Prefabs/KartClassic/KartClassic_Player.prefab (the NON-VR one).")]
        public GameObject opponentPrefab;
        [Range(0, 7)] public int opponentCount = 3;
        public float gridSpacing = 5f;
        public float gridSideOffset = 1.8f;
        public int randomSeed = 7;
        [Tooltip("Slowest and fastest opponent pace (1 = full pace).")]
        public Vector2 skillRange = new Vector2(0.82f, 0.97f);

        [Header("Racing loop")]
        [Tooltip("World-space waypoints in driving order. Filled by Tools > AutoDirector > Karting > Set Up This Scene.")]
        public Vector3[] waypoints;
        public Vector3 waypointOffset;
        [Tooltip("F10 starts/stops recording a lap as the racing loop (fallback when the waypoints are wrong). Needs legacy input.")]
        public bool allowPathRecording = true;

        [Header("Player")]
        [Tooltip("Let the autopilot drive the player's kart (repeatable test laps).")]
        public bool autopilotPlayer;
        public bool addKeyboardDriverToPlayer = true;

        [Header("Session")]
        [Tooltip("Remove the game's time limit and lap target so a long recording session is not cut short by the Win/Lose scene.")]
        public bool endlessSession = true;

        public ArcadeKart PlayerKart { get; private set; }
        public readonly List<ArcadeKart> Opponents = new List<ArcadeKart>();
        public bool Recording { get; private set; }

        private KartingPathDriver _playerDriver;
        private readonly List<Vector3> _rec = new List<Vector3>();
        private float[] _sx, _sz;

        private string PathFile => Path.Combine(Application.persistentDataPath, "AutoDirector", "karting_path_" + gameObject.scene.name + ".json");

        [System.Serializable] private class PathData { public Vector3[] points; }

        private void Awake()
        {
            var karts = FindObjectsByType<ArcadeKart>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            PlayerKart = KartingAdapter.FindPlayerKart(karts);
            if (PlayerKart == null)
            {
                Debug.LogError("[AutoDirector] KartingRaceSetup: no ArcadeKart found in the scene.");
                return;
            }

            if (waypoints == null || waypoints.Length < 3) TryLoadSavedPath();
            ApplyOffset();
            BuildPath();
            OrientPathToPlayer();

            // Make the game's flow manager track the real player, not whichever kart Unity lists first.
            var flow = FindFirstObjectByType<GameFlowManager>();
            if (flow != null) flow.playerKart = PlayerKart;

            if (addKeyboardDriverToPlayer && PlayerKart.GetComponent<KartingKeyboardDriver>() == null)
                PlayerKart.gameObject.AddComponent<KartingKeyboardDriver>();

            if (autopilotPlayer) SetPlayerAutopilot(true);
            SpawnOpponents();
        }

        // ---- path ----------------------------------------------------------------------------------------------
        private void ApplyOffset()
        {
            if (waypoints == null || waypointOffset == Vector3.zero) return;
            for (int i = 0; i < waypoints.Length; i++) waypoints[i] += waypointOffset;
            waypointOffset = Vector3.zero;
        }

        private void BuildPath()
        {
            _sx = _sz = null;
            if (waypoints == null || waypoints.Length < 3) return;
            var x = new float[waypoints.Length];
            var z = new float[waypoints.Length];
            for (int i = 0; i < waypoints.Length; i++) { x[i] = waypoints[i].x; z[i] = waypoints[i].z; }
            KartingPathMath.BuildClosedPath(x, z, 2f, out _sx, out _sz);
        }

        /// <summary>The loop must run the way the player's kart is facing at the start; flip it if not.</summary>
        private void OrientPathToPlayer()
        {
            if (_sx == null || PlayerKart == null) return;
            Vector3 p = PlayerKart.transform.position;
            int i = KartingPathMath.NearestIndex(_sx, _sz, p.x, p.z, -1, 0);
            int j = (i + 3) % _sx.Length;
            Vector3 dir = new Vector3(_sx[j] - _sx[i], 0f, _sz[j] - _sz[i]);
            Vector3 fwd = PlayerKart.transform.forward;
            fwd.y = 0f;
            if (Vector3.Dot(dir, fwd) < 0f)
            {
                System.Array.Reverse(waypoints);
                BuildPath();
                Debug.Log("[AutoDirector] KartingRaceSetup: racing loop reversed to match the player's start direction.");
            }
        }

        // ---- player autopilot ----------------------------------------------------------------------------------
        public void SetPlayerAutopilot(bool on)
        {
            autopilotPlayer = on;
            if (PlayerKart == null) return;
            if (_playerDriver == null)
            {
                _playerDriver = PlayerKart.GetComponent<KartingPathDriver>();
                if (_playerDriver == null) _playerDriver = PlayerKart.gameObject.AddComponent<KartingPathDriver>();
                _playerDriver.kart = PlayerKart;
                _playerDriver.input = PlayerKart.GetComponent<KeyboardInput>();
                _playerDriver.skill = 0.95f;
                _playerDriver.SetWaypoints(waypoints);
            }
            _playerDriver.active = on;
        }

        // ---- opponents -----------------------------------------------------------------------------------------
        private void SpawnOpponents()
        {
            if (opponentCount <= 0) return;
            if (opponentPrefab == null)
            {
                Debug.LogWarning("[AutoDirector] KartingRaceSetup: no opponent prefab assigned, racing alone.");
                return;
            }
            if (_sx == null)
            {
                Debug.LogWarning("[AutoDirector] KartingRaceSetup: no racing loop (waypoints), so no opponents. Press F10 while driving a lap to record one.");
                return;
            }

            var rng = new System.Random(randomSeed);
            Vector3 pp = PlayerKart.transform.position;
            int pi = KartingPathMath.NearestIndex(_sx, _sz, pp.x, pp.z, -1, 0);

            for (int k = 0; k < opponentCount; k++)
            {
                // Grid slots behind the player, alternating left/right.
                int back = BackIndex(pi, gridSpacing * (k + 1));
                int fwd = (back + 3) % _sx.Length;
                Vector3 dir = new Vector3(_sx[fwd] - _sx[back], 0f, _sz[fwd] - _sz[back]).normalized;
                Vector3 right = new Vector3(dir.z, 0f, -dir.x);
                float side = (k % 2 == 0 ? 1f : -1f) * gridSideOffset;
                Vector3 pos = new Vector3(_sx[back], pp.y + 0.2f, _sz[back]) + right * side;

                var go = Instantiate(opponentPrefab, pos, Quaternion.LookRotation(dir, Vector3.up));
                go.name = "Opponent_" + (k + 1);
                MakeNonPlayer(go);

                var kart = go.GetComponent<ArcadeKart>();
                if (kart == null) { Debug.LogError("[AutoDirector] Opponent prefab has no ArcadeKart."); Destroy(go); continue; }
                Opponents.Add(kart);

                var drv = go.AddComponent<KartingPathDriver>();
                drv.kart = kart;
                drv.input = go.GetComponent<KeyboardInput>();
                drv.skill = Mathf.Lerp(skillRange.x, skillRange.y, (float)rng.NextDouble());
                drv.lateralOffset = ((float)rng.NextDouble() * 2f - 1f) * 1.5f;
                drv.SetWaypoints(waypoints);
            }
            Debug.Log("[AutoDirector] KartingRaceSetup: spawned " + Opponents.Count + " opponent karts.");
        }

        private int BackIndex(int from, float meters)
        {
            // walk backwards along the loop
            int n = _sx.Length, i = from;
            float acc = 0f;
            int guard = 0;
            while (acc < meters && guard++ < n)
            {
                int j = (i - 1 + n) % n;
                acc += KartingPathMath.Dist(_sx[i], _sz[i], _sx[j], _sz[j]);
                i = j;
            }
            return i;
        }

        /// <summary>Opponents must not trigger lap gates (they check tag "Player"), steal the audio listener or render a camera.</summary>
        private static void MakeNonPlayer(GameObject go)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.tag = "Untagged";
            foreach (var c in go.GetComponentsInChildren<Camera>(true)) c.enabled = false;
            foreach (var l in go.GetComponentsInChildren<AudioListener>(true)) l.enabled = false;
            foreach (var s in go.GetComponentsInChildren<AudioSource>(true)) s.spatialBlend = 1f;
        }

        // ---- recording a lap as the racing loop ---------------------------------------------------------------
        private System.Collections.IEnumerator Start()
        {
            if (!endlessSession) yield break;
            // The game's own objective sets the time limit in its Start (after a frame); override it afterwards.
            yield return null;
            yield return new WaitForEndOfFrame();
            yield return new WaitForEndOfFrame();
            var objectives = FindObjectsByType<Objective>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            GameMode mode = GameMode.Laps;
            foreach (var o in objectives)
            {
                mode = o.gameMode;
                var laps = o as ObjectiveCompleteLaps;
                if (laps != null) laps.lapsToComplete = 9999;
            }
            if (TimeManager.OnSetTime != null) TimeManager.OnSetTime(86400, false, mode);
            Debug.Log("[AutoDirector] Endless session: time limit and lap target removed.");
        }

        private void Update()
        {
            if (PlayerKart == null) return;
#if ENABLE_LEGACY_INPUT_MANAGER
            if (allowPathRecording && Input.GetKeyDown(KeyCode.F10)) ToggleRecording();
#endif
            if (Recording)
            {
                Vector3 p = PlayerKart.transform.position;
                if (_rec.Count == 0 || (p - _rec[_rec.Count - 1]).magnitude >= 8f) _rec.Add(p);
            }
        }

        public void ToggleRecording()
        {
            if (!Recording)
            {
                _rec.Clear();
                Recording = true;
                Debug.Log("[AutoDirector] Recording the racing loop: drive one full lap, then press F10 again.");
                return;
            }
            Recording = false;
            if (_rec.Count < 8)
            {
                Debug.LogWarning("[AutoDirector] Recorded loop too short (" + _rec.Count + " points); ignored.");
                return;
            }
            waypoints = _rec.ToArray();
            waypointOffset = Vector3.zero;
            BuildPath();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathFile));
                File.WriteAllText(PathFile, JsonUtility.ToJson(new PathData { points = waypoints }));
                Debug.Log("[AutoDirector] Racing loop saved (" + waypoints.Length + " points): " + PathFile + " . It is reloaded automatically next time.");
            }
            catch (System.Exception ex) { Debug.LogWarning("[AutoDirector] Could not save the loop: " + ex.Message); }
            if (_playerDriver != null) _playerDriver.SetWaypoints(waypoints);
            foreach (var o in Opponents)
                if (o != null) { var d = o.GetComponent<KartingPathDriver>(); if (d != null) d.SetWaypoints(waypoints); }
        }

        private void TryLoadSavedPath()
        {
            try
            {
                if (!File.Exists(PathFile)) return;
                var d = JsonUtility.FromJson<PathData>(File.ReadAllText(PathFile));
                if (d != null && d.points != null && d.points.Length >= 3)
                {
                    waypoints = d.points;
                    Debug.Log("[AutoDirector] Loaded saved racing loop: " + PathFile);
                }
            }
            catch (System.Exception ex) { Debug.LogWarning("[AutoDirector] Could not read the saved loop: " + ex.Message); }
        }

        private void OnDrawGizmosSelected()
        {
            if (waypoints == null) return;
            Gizmos.color = Color.yellow;
            for (int i = 0; i < waypoints.Length; i++)
            {
                Gizmos.DrawSphere(waypoints[i] + waypointOffset + Vector3.up * 0.5f, 0.6f);
                Gizmos.DrawLine(waypoints[i] + waypointOffset + Vector3.up * 0.5f, waypoints[(i + 1) % waypoints.Length] + waypointOffset + Vector3.up * 0.5f);
            }
        }
    }
}
