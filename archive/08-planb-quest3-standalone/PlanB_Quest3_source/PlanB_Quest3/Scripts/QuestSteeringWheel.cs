using UnityEngine;
using UnityEngine.XR;

namespace PlanB.Quest3
{
    /// <summary>
    /// Quest 3 replacement for the project's SteamVR SteeringWheel. Same idea: grab the wheel with the grip
    /// button, turn it with your hands; right trigger = accelerate, left trigger (or A/B/X/Y) = brake.
    /// Easier option while NOT holding the wheel: left thumbstick steers.
    /// It feeds the same KeyboardInput component the kart already reads (turnAngle, accelerate, brake).
    /// Without a headset (Mac editor test) it falls back to the keyboard (A/D, W, S) so the scene can be tested.
    /// </summary>
    public class QuestSteeringWheel : MonoBehaviour
    {
        public KeyboardInput wheelController;
        public QuestRig rig;
        [Tooltip("The part that visually turns. Defaults to this object.")]
        public Transform wheel;
        [Tooltip("A hand must be within this distance (metres) of the wheel centre to grab it.")]
        public float grabRadius = 0.5f;
        [Tooltip("Wheel rotation axis in the wheel's local space (the original uses local Z).")]
        public Vector3 localAxis = Vector3.forward;
        public float maxWheelAngle = 360f;
        public float stickSteerSmoothing = 12f;
        [Tooltip("Allow the keyboard when no headset is present (editor test).")]
        public bool keyboardFallback = true;

        public float CurrentWheelAngle { get; private set; }
        public bool LeftGrabbing { get; private set; }
        public bool RightGrabbing { get; private set; }

        private float _leftPrev, _rightPrev;
        private float _stickSteer;

        private void Awake()
        {
            if (wheel == null) wheel = transform;
            if (wheelController == null) wheelController = GetComponentInParent<KeyboardInput>();
        }

        private Vector3 WorldAxis() { return wheel.TransformDirection(localAxis).normalized; }

        // Angle of a hand around the wheel axis, measured in the wheel's parent frame so the wheel's own turning does not feed back.
        private float HandAngle(Transform hand)
        {
            Transform frame = wheel.parent != null ? wheel.parent : wheel;
            Vector3 axis = localAxis.normalized;
            Vector3 local = frame.InverseTransformPoint(hand.position) - frame.InverseTransformPoint(wheel.position);
            // project onto plane perpendicular to the axis, then take angle from "up" (local Y of the frame)
            Vector3 proj = Vector3.ProjectOnPlane(local, axis);
            return Vector3.SignedAngle(Vector3.up, proj, axis);
        }

        private bool NearWheel(Transform hand)
        {
            return hand != null && Vector3.Distance(hand.position, wheel.position) <= grabRadius;
        }

        private void Update()
        {
            bool vr = rig != null && rig.HeadsetActive;
            bool accelerate = false, brake = false;
            Transform lh = rig != null ? rig.leftHand : null;
            Transform rh = rig != null ? rig.rightHand : null;

            if (vr)
            {
                bool lGrip = QuestInput.Button(XRNode.LeftHand, CommonUsages.gripButton);
                bool rGrip = QuestInput.Button(XRNode.RightHand, CommonUsages.gripButton);

                if (lGrip && !LeftGrabbing && NearWheel(lh)) { LeftGrabbing = true; _leftPrev = HandAngle(lh); }
                if (!lGrip) LeftGrabbing = false;
                if (rGrip && !RightGrabbing && NearWheel(rh)) { RightGrabbing = true; _rightPrev = HandAngle(rh); }
                if (!rGrip) RightGrabbing = false;

                float delta = 0f; int n = 0;
                if (LeftGrabbing) { float a = HandAngle(lh); delta += Mathf.DeltaAngle(_leftPrev, a); _leftPrev = a; n++; }
                if (RightGrabbing) { float a = HandAngle(rh); delta += Mathf.DeltaAngle(_rightPrev, a); _rightPrev = a; n++; }
                if (n > 0)
                {
                    delta /= n;
                    float before = CurrentWheelAngle;
                    CurrentWheelAngle = Mathf.Clamp(CurrentWheelAngle + delta, -maxWheelAngle, maxWheelAngle);
                    wheel.Rotate(localAxis, CurrentWheelAngle - before, Space.Self);
                }
                else
                {
                    // not holding the wheel: left thumbstick steers, wheel springs back to the stick position
                    float target = Mathf.Clamp(-QuestInput.Stick(XRNode.LeftHand).x, -1f, 1f) * maxWheelAngle * 0.5f;
                    float next = Mathf.Lerp(CurrentWheelAngle, target, 1f - Mathf.Exp(-stickSteerSmoothing * Time.deltaTime));
                    wheel.Rotate(localAxis, next - CurrentWheelAngle, Space.Self);
                    CurrentWheelAngle = next;
                }

                accelerate = QuestInput.Axis(XRNode.RightHand, CommonUsages.trigger) > 0.4f || QuestInput.Button(XRNode.RightHand, CommonUsages.primaryButton);
                brake = QuestInput.Axis(XRNode.LeftHand, CommonUsages.trigger) > 0.4f || QuestInput.Button(XRNode.LeftHand, CommonUsages.primaryButton)
                        || QuestInput.Button(XRNode.RightHand, CommonUsages.secondaryButton);
            }
            else if (keyboardFallback)
            {
                float steer = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f);
                float target = -steer * maxWheelAngle * 0.5f;
                float next = Mathf.Lerp(CurrentWheelAngle, target, 1f - Mathf.Exp(-stickSteerSmoothing * Time.deltaTime));
                wheel.Rotate(localAxis, next - CurrentWheelAngle, Space.Self);
                CurrentWheelAngle = next;
                accelerate = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow);
                brake = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow);
            }

            if (wheelController != null)
            {
                // same sign convention as the original SteeringWheel: turnAngle = -angle / 360
                wheelController.turnAngle = -CurrentWheelAngle / 360f;
                wheelController.accelerate = accelerate;
                wheelController.brake = brake;
            }
        }
    }
}
