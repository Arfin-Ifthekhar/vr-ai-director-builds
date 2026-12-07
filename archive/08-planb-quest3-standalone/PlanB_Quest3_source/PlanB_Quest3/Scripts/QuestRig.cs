using UnityEngine;
using UnityEngine.XR;

namespace PlanB.Quest3
{
    /// <summary>
    /// Minimal head + two hands rig for a stand-alone Quest 3 (OpenXR). Replaces the SteamVR "Player" prefab.
    /// Put this on an empty object that is a CHILD of the kart. The camera ("head") and two empty objects
    /// ("leftHand", "rightHand") are its children. Poses come from the headset and controllers.
    /// Without a headset (Mac editor test) the head stays put and the hands sit in front of the wheel.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class QuestRig : MonoBehaviour
    {
        [Header("Parts")]
        public Transform head;
        public Transform leftHand;
        public Transform rightHand;

        [Header("Seat")]
        [Tooltip("Where the player's eyes should be, in the kart's local space (set by the scene builder).")]
        public Vector3 seatLocal = new Vector3(0f, 0.95f, -0.25f);
        [Tooltip("Press both thumbsticks at once to put yourself back in the seat.")]
        public bool recenterWithBothSticks = true;
        [Tooltip("Seconds after start before the first automatic recenter (the headset needs a moment to track).")]
        public float firstRecenterDelay = 1.0f;

        [Header("No-headset test pose (Mac editor)")]
        public Vector3 fakeLeftHandLocal = new Vector3(-0.22f, -0.2f, 0.35f);
        public Vector3 fakeRightHandLocal = new Vector3(0.22f, -0.2f, 0.35f);

        public bool HeadsetActive { get; private set; }

        private float _t;
        private bool _didFirst;
        private bool _stickHeld;

        private void Awake()
        {
            // Seated play: the origin is where the headset is when the app starts (we recenter anyway).
            var subs = new System.Collections.Generic.List<XRInputSubsystem>();
            SubsystemManager.GetInstances(subs);
            foreach (var s in subs) s.TrySetTrackingOriginMode(TrackingOriginModeFlags.Device);
        }

        private void Update()
        {
            _t += Time.unscaledDeltaTime;
            Vector3 p; Quaternion r;
            HeadsetActive = QuestInput.Pose(XRNode.CenterEye, out p, out r) || QuestInput.Pose(XRNode.Head, out p, out r);
            if (HeadsetActive && head != null) { head.localPosition = p; head.localRotation = r; }

            if (leftHand != null)
            {
                if (QuestInput.Pose(XRNode.LeftHand, out p, out r)) { leftHand.localPosition = p; leftHand.localRotation = r; }
                else if (!HeadsetActive) { leftHand.localPosition = fakeLeftHandLocal + SeatInRig(); leftHand.localRotation = Quaternion.identity; }
            }
            if (rightHand != null)
            {
                if (QuestInput.Pose(XRNode.RightHand, out p, out r)) { rightHand.localPosition = p; rightHand.localRotation = r; }
                else if (!HeadsetActive) { rightHand.localPosition = fakeRightHandLocal + SeatInRig(); rightHand.localRotation = Quaternion.identity; }
            }

            if (!_didFirst && _t >= firstRecenterDelay) { _didFirst = true; Recenter(); }

            if (recenterWithBothSticks)
            {
                bool both = QuestInput.Button(XRNode.LeftHand, CommonUsages.primary2DAxisClick) && QuestInput.Button(XRNode.RightHand, CommonUsages.primary2DAxisClick);
                if (both && !_stickHeld) Recenter();
                _stickHeld = both;
            }
        }

        // Without a headset the "tracking space" is just the rig itself, so hands are placed near the head position (0,0,0).
        private Vector3 SeatInRig() { return head != null ? head.localPosition : Vector3.zero; }

        /// <summary>Put the head at the seat and face the kart's forward direction. The rig must be a child of the kart.</summary>
        public void Recenter()
        {
            if (head == null) return;
            var parent = transform.parent;
            // 1. yaw: make the head's current heading equal to the parent's forward
            float yaw = head.localEulerAngles.y;
            transform.localRotation = Quaternion.Euler(0f, -yaw, 0f);
            // 2. position: head ends up at seatLocal (parent space)
            transform.localPosition = seatLocal - transform.localRotation * head.localPosition;
        }
    }
}
