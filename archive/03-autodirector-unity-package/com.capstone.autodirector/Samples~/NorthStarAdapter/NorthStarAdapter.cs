// AutoDirector adapter for Meta's Unity-NorthStar (MIT).
// Copy this file into the game project's Assets folder (NorthStar has no asmdefs, so it compiles into Assembly-CSharp
// and can see NorthStar.* and OVRCameraRig). It does not modify any game file.
using System.Collections.Generic;
using System.Reflection;
using Capstone.AutoDirector;
using NorthStar;
using UnityEngine;

public class NorthStarAdapter : GameAdapterBase
{
    [Tooltip("Vertical offset from the subtitle anchor to the point cameras should aim at (anchor sits above the head).")]
    public float npcAimOffset = -0.3f;
    [Tooltip("How often to look for new characters/targets/harpoons (s). Scenes are loaded per story beat.")]
    public float scanInterval = 1f;

    private Transform _head, _left, _right;
    private Subject _player;

    private class Speaker { public Subtitle Subtitle; public CanvasGroup Group; public Subject Subject; public bool WasSpeaking; }
    private readonly List<Speaker> _speakers = new List<Speaker>();
    private readonly HashSet<int> _hooked = new HashSet<int>();
    private float _nextScan;

    private static readonly FieldInfo TargetField =
        typeof(FloatingText).GetField("m_targetPosition", BindingFlags.NonPublic | BindingFlags.Instance);

    public override Transform Head => _head;
    public override Transform LeftHand => _left;
    public override Transform RightHand => _right;

    private void Start()
    {
        BindRig();
        Scan();
    }

    private void Update()
    {
        if (_head == null) BindRig();

        if (Time.time >= _nextScan)
        {
            _nextScan = Time.time + scanInterval;
            Scan();
        }
        PollSpeakers();
    }

    private void BindRig()
    {
        var rig = FindFirstObjectByType<OVRCameraRig>();
        if (rig != null)
        {
            _head = rig.centerEyeAnchor;
            _left = rig.leftHandAnchor;
            _right = rig.rightHandAnchor;
        }
        else if (Camera.main != null)
        {
            _head = Camera.main.transform; // e.g. when running with the simulator
        }

        if (_head != null && _player == null)
            _player = Register(new Subject { Id = "player", Transform = _head, Tag = SubjectTag.Player, Importance = 1f });
    }

    private void Scan()
    {
        // Characters (anything that can show subtitles).
        foreach (var sub in FindObjectsByType<Subtitle>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (_speakers.Exists(s => s.Subtitle == sub)) continue;
            Transform anchor = sub.transform;
            var ft = sub.GetComponent<FloatingText>();
            if (ft != null && TargetField != null && TargetField.GetValue(ft) is Transform t && t != null) anchor = t;

            var subject = Register(new Subject
            {
                Id = sub.Id,
                Transform = anchor,
                Tag = SubjectTag.Npc,
                Importance = 0.7f,
                AimHeight = npcAimOffset,
            });
            _speakers.Add(new Speaker { Subtitle = sub, Group = sub.GetComponent<CanvasGroup>(), Subject = subject });
        }

        // Harpoon + targets.
        foreach (var h in FindObjectsByType<Harpoon>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!_hooked.Add(h.GetInstanceID())) continue;
            string id = "harpoon_" + h.GetInstanceID();
            Register(new Subject { Id = id, Transform = h.transform, Tag = SubjectTag.Object, Importance = 0.6f });
            h.OnFire.AddListener(() => Raise(GameEventType.Interaction, id, h.transform.position, 0.6f));
            h.OnGrabbed.AddListener(() => Raise(GameEventType.Interaction, id, h.transform.position, 0.5f));
        }
        foreach (var target in FindObjectsByType<HarpoonTarget>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!_hooked.Add(target.GetInstanceID())) continue;
            string id = "target_" + target.GetInstanceID();
            Register(new Subject { Id = id, Transform = target.transform, Tag = SubjectTag.Target, Importance = 0.4f });
            target.OnHit.AddListener(() => Raise(GameEventType.Hit, id, target.transform.position, 0.9f));
        }

        // Teleports between ship locations.
        foreach (var tp in FindObjectsByType<GrabTeleport>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!_hooked.Add(tp.GetInstanceID())) continue;
            tp.OnTeleport.AddListener(wp =>
                Raise(GameEventType.Teleport, "player", wp != null ? wp.transform.position : (_head != null ? _head.position : Vector3.zero), 0.8f));
        }

        // Drop subjects whose objects were destroyed when a beat scene unloaded.
        _speakers.RemoveAll(s => s.Subtitle == null);
    }

    // The game shows a speaker's subtitle by fading a CanvasGroup in. We watch that instead of editing game code.
    // (If the player disables captions in settings, no speaker events are produced.)
    private void PollSpeakers()
    {
        for (int i = 0; i < _speakers.Count; i++)
        {
            var s = _speakers[i];
            if (s.Subtitle == null || s.Group == null) continue;
            bool speaking = s.Group.alpha > 0.5f;
            if (speaking && !s.WasSpeaking && s.Subject != null && s.Subject.IsAlive)
                Raise(GameEventType.SpeakerChanged, s.Subject.Id, s.Subject.AimPoint, 0.8f);
            s.WasSpeaking = speaking;
        }
    }
}
