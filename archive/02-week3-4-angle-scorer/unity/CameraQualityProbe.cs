// CameraQualityProbe.cs
// Capstone: Automatic Spectator Cameras for VR Gameplay  |  Owner: Arfin (ML Ranking)  |  W3
//
// Logs the W3 angle-quality features (visibility, framing, motion) for EVERY candidate camera,
// not only the live one, at a fixed rate. Output is a long-format CSV (one row per camera per
// tick) that joins with NorthStarTelemetry.csv on Time and is read by angle_scorer.py --probe.
//
// Setup (NorthStar / FreeSailing scene):
//   1. Add an empty GameObject "CameraQualityProbe" to the scene and attach this script.
//   2. Cameras: drag LeftDirectorCamera, RightDirectorCamera, the player/centre-eye camera and any
//      new angles (Trailing, Wide ...) into `candidates`. Disabled cameras are still measured.
//   3. Subject Root: the "Boat" object (its children count as "the subject" for occlusion).
//   4. Keypoints: create empty children of DynamicBoat at helm, wheel, bow, stern, mast top,
//      port rail and starboard rail (names must match rig_config.json), and assign them.
//   5. Action Point: the SteeringWheel transform.
//   6. Press Play. File goes to <project>/TelemetryLogs/camera_quality_<timestamp>.csv
//
// Notes
//   * Occlusion uses Physics.Raycast, so it only "sees" objects with colliders. If the sail or
//     rigging has no collider, it will not count as an occluder; turn on measureDarkFraction to
//     also catch black / blocked frames like the PLAYER view in the 2026-10-02 recording.
//   * measureDarkFraction renders each candidate into a 64x36 texture. It is cheap but uses a
//     synchronous readback; keep darkSampleHz low (1-2 Hz). If URP complains about
//     Camera.Render(), switch it off and run video_features.py on the OBS clips instead.
//   * Not yet compiled in the team project: written against Unity 6 APIs, review before merging.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public class CameraQualityProbe : MonoBehaviour
{
    [Serializable]
    public class Keypoint
    {
        public string name = "helm";
        public Transform point;
        public float weight = 1f;
    }

    [Header("What to measure")]
    public Camera[] candidates;
    public Transform subjectRoot;            // e.g. Boat
    public Keypoint[] keypoints;              // helm (weight 3), wheel, bow, stern, mast_top, port_rail, stbd_rail
    public Transform actionPoint;             // SteeringWheel
    public string helmKeypointName = "helm";

    [Header("Sampling")]
    public float sampleHz = 10f;
    public float viewportMargin = 0.025f;     // keypoint must be this far inside the frame
    public LayerMask occluderMask = ~0;
    public float actionReferenceHeight = 1.8f; // metres, a standing player at the wheel

    [Header("Optional: dark-frame check (renders each camera at 64x36)")]
    public bool measureDarkFraction = false;
    public float darkSampleHz = 1f;
    [Range(0f, 1f)] public float darkLuminance = 0.08f;

    [Header("Output")]
    public string folder = "TelemetryLogs";

    class CamState
    {
        public bool has;
        public Quaternion rot;
        public float roll;
        public Vector2 helmVp;
        public bool helmVisible;
        public float darkFrac = -1f;
    }

    readonly Dictionary<Camera, CamState> _state = new Dictionary<Camera, CamState>();
    StreamWriter _w;
    float _next, _nextDark;
    RenderTexture _rt;
    Texture2D _tex;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    const string Header =
        "Time,Camera,IsLive,CamPosX,CamPosY,CamPosZ,CamRotX,CamRotY,CamRotZ,FOV," +
        "Visibility,OcclusionFree,SubjectHeightFrac,HelmVisible,HelmVX,HelmVY,ActionHeightFrac," +
        "CamAngSpeed,CamRoll,RollRate,SubjectScreenSpeed,LineSide,DarkFrac,BoatHeading,BoatPitch,BoatRoll";

    void Start()
    {
        string dir = Path.Combine(Application.dataPath, "..", folder);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"camera_quality_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        _w = new StreamWriter(path, false, Encoding.UTF8);
        _w.WriteLine(Header);
        Debug.Log($"[CameraQualityProbe] logging {candidates.Length} cameras at {sampleHz} Hz -> {path}");

        if (measureDarkFraction)
        {
            _rt = new RenderTexture(64, 36, 16, RenderTextureFormat.ARGB32);
            _tex = new Texture2D(64, 36, TextureFormat.RGBA32, false);
        }
    }

    void LateUpdate()
    {
        if (_w == null || Time.time < _next) return;
        float dt = 1f / Mathf.Max(0.1f, sampleHz);
        _next = Time.time + dt;

        bool doDark = measureDarkFraction && Time.time >= _nextDark;
        if (doDark) _nextDark = Time.time + 1f / Mathf.Max(0.1f, darkSampleHz);

        Bounds subjectBounds = ComputeBounds(subjectRoot);
        foreach (var cam in candidates)
        {
            if (cam == null) continue;
            if (!_state.TryGetValue(cam, out var st)) { st = new CamState(); _state[cam] = st; }
            if (doDark) st.darkFrac = DarkFraction(cam);
            _w.WriteLine(Measure(cam, st, subjectBounds, dt));
        }
    }

    string Measure(Camera cam, CamState st, Bounds subjectBounds, float dt)
    {
        Transform ct = cam.transform;
        Vector3 cpos = ct.position;

        // ---------------- VISIBILITY: weighted share of keypoints inside the frame, and unoccluded
        float wSum = 0f, wIn = 0f, wClear = 0f;
        bool helmVisible = false;
        Vector2 helmVp = Vector2.zero;
        foreach (var k in keypoints)
        {
            if (k.point == null) continue;
            wSum += k.weight;
            Vector3 vp = cam.WorldToViewportPoint(k.point.position);
            bool inside = vp.z > cam.nearClipPlane &&
                          vp.x > viewportMargin && vp.x < 1f - viewportMargin &&
                          vp.y > viewportMargin && vp.y < 1f - viewportMargin;
            if (!inside) continue;
            wIn += k.weight;
            bool clear = IsUnoccluded(cpos, k.point.position);
            if (clear) wClear += k.weight;
            if (k.name == helmKeypointName && clear) { helmVisible = true; helmVp = vp; }
        }
        float visibility = wSum > 0 ? wIn / wSum : 0f;
        float occlusionFree = wIn > 0 ? wClear / wIn : 0f;

        // ---------------- FRAMING: projected subject height (fraction of frame)
        float heightFrac = ProjectedHeight(cam, subjectBounds);

        // action salience: apparent height of a player at the wheel
        float actionFrac = 0f;
        if (actionPoint != null)
        {
            Vector3 vp = cam.WorldToViewportPoint(actionPoint.position);
            if (vp.z > cam.nearClipPlane && vp.x > 0 && vp.x < 1 && vp.y > 0 && vp.y < 1 &&
                IsUnoccluded(cpos, actionPoint.position))
            {
                float frustumH = 2f * vp.z * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                actionFrac = actionReferenceHeight / frustumH;
            }
        }

        // ---------------- MOTION
        float roll = Mathf.Atan2(ct.right.y, ct.up.y) * Mathf.Rad2Deg; // 0 = horizon level
        float angSpeed = 0f, rollRate = 0f, subjSpeed = 0f;
        if (st.has)
        {
            angSpeed = Quaternion.Angle(st.rot, ct.rotation) / dt;
            rollRate = Mathf.Abs(Mathf.DeltaAngle(st.roll, roll)) / dt;
            if (helmVisible && st.helmVisible)
                subjSpeed = Vector2.Distance(helmVp * 2f - Vector2.one, st.helmVp * 2f - Vector2.one) / dt;
        }
        st.has = true; st.rot = ct.rotation; st.roll = roll; st.helmVp = helmVp; st.helmVisible = helmVisible;

        // ---------------- 180-degree rule: which side of the boat's line of travel is the camera on
        int side = 0;
        Vector3 boatEuler = Vector3.zero;
        if (subjectRoot != null)
        {
            Vector3 rel = cpos - subjectRoot.position; rel.y = 0f;
            float s = rel.sqrMagnitude > 1e-6f ? Vector3.Dot(rel.normalized, subjectRoot.right) : 0f;
            side = Mathf.Abs(s) < Mathf.Sin(15f * Mathf.Deg2Rad) ? 0 : (s > 0 ? 1 : -1);
            boatEuler = subjectRoot.eulerAngles;
        }

        bool live = cam.isActiveAndEnabled && cam.targetTexture == null;
        Vector3 e = ct.eulerAngles;
        return string.Join(",", new[]
        {
            F(Time.time), cam.name, live ? "1" : "0",
            F(cpos.x), F(cpos.y), F(cpos.z), F(e.x), F(e.y), F(e.z), F(cam.fieldOfView),
            F(visibility), F(occlusionFree), F(heightFrac), helmVisible ? "1" : "0",
            F(helmVisible ? helmVp.x * 2f - 1f : float.NaN), F(helmVisible ? helmVp.y * 2f - 1f : float.NaN),
            F(actionFrac), F(angSpeed), F(roll), F(rollRate), F(subjSpeed), side.ToString(Inv),
            F(st.darkFrac), F(Wrap(boatEuler.y)), F(Wrap(boatEuler.x)), F(Wrap(boatEuler.z))
        });
    }

    bool IsUnoccluded(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        float dist = d.magnitude;
        if (dist < 1e-3f) return true;
        if (!Physics.Raycast(from, d / dist, out RaycastHit hit, dist - 0.05f, occluderMask,
                             QueryTriggerInteraction.Ignore))
            return true;                                            // nothing in between
        return subjectRoot != null && hit.transform.IsChildOf(subjectRoot); // hit the subject itself
    }

    static Bounds ComputeBounds(Transform root)
    {
        var b = new Bounds(root != null ? root.position : Vector3.zero, Vector3.zero);
        if (root == null) return b;
        bool first = true;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is ParticleSystemRenderer) continue;
            if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
        }
        return b;
    }

    static float ProjectedHeight(Camera cam, Bounds b)
    {
        float minY = float.MaxValue, maxY = float.MinValue;
        bool any = false;
        Vector3 c = b.center, e = b.extents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 p = c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            Vector3 vp = cam.WorldToViewportPoint(p);
            if (vp.z <= cam.nearClipPlane) continue;
            any = true;
            minY = Mathf.Min(minY, Mathf.Clamp01(vp.y));
            maxY = Mathf.Max(maxY, Mathf.Clamp01(vp.y));
        }
        return any ? maxY - minY : 0f;
    }

    float DarkFraction(Camera cam)
    {
        var prevTarget = cam.targetTexture;
        var prevActive = RenderTexture.active;
        cam.targetTexture = _rt;
        cam.Render();
        RenderTexture.active = _rt;
        _tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
        _tex.Apply(false);
        cam.targetTexture = prevTarget;
        RenderTexture.active = prevActive;

        var px = _tex.GetPixels32();
        int dark = 0;
        foreach (var p in px)
        {
            float lum = (0.2126f * p.r + 0.7152f * p.g + 0.0722f * p.b) / 255f;
            if (lum < darkLuminance) dark++;
        }
        return (float)dark / px.Length;
    }

    static float Wrap(float a) => Mathf.DeltaAngle(0f, a);
    static string F(float v) => float.IsNaN(v) ? "" : v.ToString("0.#####", Inv);

    void OnDestroy()
    {
        _w?.Flush();
        _w?.Dispose();
        _w = null;
        if (_rt != null) _rt.Release();
    }
}
