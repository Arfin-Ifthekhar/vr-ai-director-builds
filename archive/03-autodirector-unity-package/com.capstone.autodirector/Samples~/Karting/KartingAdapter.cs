// AutoDirector adapter for VTXraiLab/VR_Karting_Microgame (Unity 2022.3, SteamVR/OpenXR).
// Import via Package Manager > AutoDirector > Samples > Karting (or copy this folder into the game's Assets).
// It does not modify any game file; it only reads game state and subscribes to the game's static pickup event.
using System.Collections.Generic;
using KartGame.KartSystems;
using UnityEngine;

namespace Capstone.AutoDirector.KartingSupport
{
    /// <summary>
    /// Tells the director what is going on in a Karting race: every kart is a Subject, and these moments become events:
    /// Lap (start/finish gate), Overtake (two karts swap places alongside), Hit (wall bounce), Interaction (crash object /
    /// pickup knocked), Custom (drift start, big air).
    /// </summary>
    public class KartingAdapter : GameAdapterBase
    {
        [Header("Who is the 'player'")]
        [Tooltip("Optional: the player's kart. If empty it is found automatically (tag Player, then GameFlowManager, then nearest to the camera).")]
        public ArcadeKart playerKart;

        [Header("Head (what the Follow camera trails)")]
        [Tooltip("ON: use the kart as the 'head' (steady chase camera, recommended for a driving game). OFF: use the headset camera.")]
        public bool useKartAsHead = true;
        [Tooltip("Only used when 'useKartAsHead' is off. Defaults to Camera.main.")]
        public Transform head;
        public Transform leftHand;
        public Transform rightHand;
        [Tooltip("Height of the head anchor above the kart's origin when useKartAsHead is on.")]
        public float headHeight = 1.0f;

        [Header("Detection")]
        public float scanInterval = 2f;
        [Tooltip("Seconds in the air before a jump event is raised.")]
        public float minAirSeconds = 0.4f;
        public float minDriftSpeed = 3f;

        private class Racer
        {
            public ArcadeKart Kart;
            public Subject Subject;
            public KartBounce Bounce;
            public float LastLocalZ;
            public bool HasLast;
            public bool WasDrifting;
            public float AirTime;
            public bool AirReported;
            public float NextOvertakeOk;
            public float NextBounceOk;
        }

        private readonly List<Racer> _racers = new List<Racer>();
        private Transform _anchor;
        private float _nextScan;
        private int _nextId = 1;

        public ArcadeKart Player => playerKart;
        public int RacerCount => _racers.Count;

        public override Transform Head => (useKartAsHead && _anchor != null && playerKart != null) ? _anchor : ResolveHeadset();
        public override Transform LeftHand => leftHand;
        public override Transform RightHand => rightHand;

        private Transform ResolveHeadset()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            return head != null ? head : transform;
        }

        private void Awake()
        {
            var go = new GameObject("AutoDirector_KartHeadAnchor");
            go.transform.SetParent(transform, false);
            _anchor = go.transform;
        }

        private void OnEnable() => Objective.OnUnregisterPickup += OnPickup;
        private void OnDisable() => Objective.OnUnregisterPickup -= OnPickup;

        private void Start() => Scan();

        private void Update()
        {
            if (Time.time >= _nextScan)
            {
                _nextScan = Time.time + scanInterval;
                Scan();
            }
            DetectOvertakes();
            DetectDriftAndAir();
        }

        private void LateUpdate()
        {
            if (_anchor != null && playerKart != null)
            {
                Vector3 f = playerKart.transform.forward;
                f.y = 0f;
                if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
                _anchor.SetPositionAndRotation(playerKart.transform.position + Vector3.up * headHeight, Quaternion.LookRotation(f.normalized, Vector3.up));
            }
            DetectBounces();
        }

        // ---- finding karts --------------------------------------------------------------------------------------
        /// <summary>Finds the player's kart: tag Player (on the kart or a child collider), then GameFlowManager.playerKart, then nearest to the main camera.</summary>
        public static ArcadeKart FindPlayerKart(ArcadeKart[] karts, ICollection<ArcadeKart> exclude = null)
        {
            ArcadeKart candidate = null;
            foreach (var k in karts)
            {
                if (k == null || (exclude != null && exclude.Contains(k))) continue;
                if (HasPlayerTag(k)) return k;
                if (candidate == null) candidate = k;
            }
            var flow = FindFirstObjectByType<GameFlowManager>();
            if (flow != null && flow.playerKart != null && (exclude == null || !exclude.Contains(flow.playerKart)))
                return flow.playerKart;
            if (Camera.main != null)
            {
                float bd = float.MaxValue;
                foreach (var k in karts)
                {
                    if (k == null || (exclude != null && exclude.Contains(k))) continue;
                    float d = (k.transform.position - Camera.main.transform.position).sqrMagnitude;
                    if (d < bd) { bd = d; candidate = k; }
                }
            }
            return candidate;
        }

        private static bool HasPlayerTag(ArcadeKart k)
        {
            if (k.gameObject.CompareTag("Player")) return true;
            foreach (var c in k.GetComponentsInChildren<Collider>(true))
                if (c.gameObject.CompareTag("Player")) return true;
            return false;
        }

        private void Scan()
        {
            var karts = FindObjectsByType<ArcadeKart>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            for (int i = _racers.Count - 1; i >= 0; i--)
            {
                if (_racers[i].Kart == null)
                {
                    Unregister(_racers[i].Subject);
                    _racers.RemoveAt(i);
                }
            }

            if (playerKart == null) playerKart = FindPlayerKart(karts);

            foreach (var kart in karts)
            {
                if (_racers.Exists(r => r.Kart == kart)) continue;
                bool isPlayer = kart == playerKart;
                var subject = Register(new Subject
                {
                    Id = isPlayer ? "player" : "kart_" + (_nextId++),
                    Transform = kart.transform,
                    Tag = isPlayer ? SubjectTag.Player : SubjectTag.Vehicle,
                    Importance = isPlayer ? 1f : 0.7f,
                    AimHeight = 0.6f,
                });
                _racers.Add(new Racer { Kart = kart, Subject = subject, Bounce = kart.GetComponent<KartBounce>() });
            }
        }

        private Racer RacerFor(ArcadeKart k) => _racers.Find(r => r.Kart == k);

        // ---- events ---------------------------------------------------------------------------------------------
        private void OnPickup(TargetObject t)
        {
            if (t == null) return;
            string id = RacerFor(playerKart)?.Subject.Id ?? "player";
            if (t is LapObject lap)
                Raise(GameEventType.Lap, id, t.transform.position, lap.finishLap ? 0.9f : 0.4f);
            else
                Raise(GameEventType.Interaction, id, t.transform.position, t is CrashObject ? 0.55f : 0.6f);
        }

        // An overtake: another kart swaps front/back order with the player's kart while close alongside.
        private void DetectOvertakes()
        {
            if (playerKart == null) return;
            Transform pt = playerKart.transform;
            foreach (var r in _racers)
            {
                if (r.Kart == null || r.Kart == playerKart) continue;
                Vector3 local = pt.InverseTransformPoint(r.Kart.transform.position);
                if (r.HasLast && Time.time >= r.NextOvertakeOk
                    && Mathf.Abs(local.x) < 4f && Mathf.Abs(local.z) < 6f
                    && Mathf.Sign(local.z) != Mathf.Sign(r.LastLocalZ))
                {
                    Raise(GameEventType.Overtake, r.Subject.Id, r.Kart.transform.position, 0.75f);
                    r.NextOvertakeOk = Time.time + 4f;
                }
                r.LastLocalZ = local.z;
                r.HasLast = true;
            }
        }

        private void DetectDriftAndAir()
        {
            float dt = Time.deltaTime;
            foreach (var r in _racers)
            {
                var k = r.Kart;
                if (k == null || k.Rigidbody == null) continue;
                bool isPlayer = k == playerKart;

                bool drifting = k.IsDrifting;
                if (drifting && !r.WasDrifting && k.Rigidbody.velocity.magnitude > minDriftSpeed)
                    Raise(GameEventType.Custom, r.Subject.Id, k.transform.position, isPlayer ? 0.55f : 0.35f);
                r.WasDrifting = drifting;

                if (k.AirPercent >= 0.99f)
                {
                    r.AirTime += dt;
                    if (!r.AirReported && r.AirTime >= minAirSeconds)
                    {
                        r.AirReported = true;
                        Raise(GameEventType.Custom, r.Subject.Id, k.transform.position, isPlayer ? 0.5f : 0.3f);
                    }
                }
                else
                {
                    r.AirTime = 0f;
                    r.AirReported = false;
                }
            }
        }

        // KartBounce.BounceFlag is true for a single frame (set in its Update, cleared in its next Update), so read it in LateUpdate.
        private void DetectBounces()
        {
            foreach (var r in _racers)
            {
                if (r.Kart == null || r.Bounce == null) continue;
                if (r.Bounce.BounceFlag && Time.time >= r.NextBounceOk)
                {
                    r.NextBounceOk = Time.time + 0.5f;
                    Raise(GameEventType.Hit, r.Subject.Id, r.Kart.transform.position, r.Kart == playerKart ? 0.7f : 0.45f);
                }
            }
        }
    }
}
