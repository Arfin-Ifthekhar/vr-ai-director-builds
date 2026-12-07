using System.Collections.Generic;
using Oculus.Interaction;
using Oculus.Interaction.ComprehensiveSample;
using Oculus.Interaction.Input;
using Oculus.Interaction.PoseDetection;
using UnityEngine;
using UnityEngine.XR;
using Finger = Oculus.Interaction.Input.HandFinger;

namespace NorthStar
{
    public sealed class PalmBlastInput : MonoBehaviour, IActiveState
    {
        private ConfigurableActiveState open;
        private TransformRecognizerActiveState forward;
        private HandRef hand;
        private Handedness side;

        public bool Active
        {
            get
            {
                bool facingTarget = forward.Active;
                if (facingTarget && open.Active) return true;
                if (ControllerHandFallback.UsesOpticalInput(side))
                    return IsMeasuredPalmBlast(facingTarget, hand.Hand);
                var touch = ControllerHandFallback.TouchController(side);
                if (ControllerHandFallback.HasTrackedTouch(touch))
                    return OVRInput.Get(side == Handedness.Left ? OVRInput.RawButton.X : OVRInput.RawButton.A, touch);
                return ControllerHandFallback.TryGetXRController(side, out var device) &&
                    device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 _) &&
                    device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion _) &&
                    device.TryGetFeatureValue(CommonUsages.primaryButton, out bool pressed) && pressed;
            }
        }

        internal static bool IsMeasuredPalmBlast(bool facingTarget, IHand hand)
        {
            if (!facingTarget || hand == null || !hand.IsTrackedDataValid) return false;
            // The palm still has to face away from the headset with fingers up.
            // Allow one occluded finger when evaluating the open-hand shape.
            int extended = 0;
            if (Extended(hand, Finger.Index, HandJointId.HandIndex1, HandJointId.HandIndexTip)) extended++;
            if (Extended(hand, Finger.Middle, HandJointId.HandMiddle1, HandJointId.HandMiddleTip)) extended++;
            if (Extended(hand, Finger.Ring, HandJointId.HandRing1, HandJointId.HandRingTip)) extended++;
            if (Extended(hand, Finger.Pinky, HandJointId.HandPinky1, HandJointId.HandPinkyTip)) extended++;
            return extended >= 3;
        }

        private static bool Extended(IHand hand, Finger finger, HandJointId baseJoint, HandJointId tipJoint) =>
            hand.GetFingerIsHighConfidence(finger) &&
            hand.GetJointPose(baseJoint, out Pose knuckle) &&
            hand.GetJointPose(baseJoint + 1, out Pose middle) &&
            hand.GetJointPose(tipJoint, out Pose tip) &&
            IsStraight(knuckle.position, middle.position, tip.position);

        internal static bool IsStraight(Vector3 knuckle, Vector3 middle, Vector3 tip)
        {
            var proximal = middle - knuckle;
            var distal = tip - middle;
            float dot = Vector3.Dot(proximal, distal);
            float lengths = proximal.sqrMagnitude * distal.sqrMagnitude;
            return lengths > 1e-12f && dot > 0f && dot * dot >= 0.75f * lengths;
        }

        internal static void Install()
        {
            foreach (var group in Object.FindObjectsByType<ActiveStateGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var poses = group.transform.parent;
                if (poses == null || poses.name != "BlastPoses" || poses.parent == null || poses.parent.name != "PlayerSuperpowers") continue;
                if (group.GetComponent<PalmBlastInput>() != null) continue;
                Handedness side;
                if (group.name == "LeftHandOpenAndForward") side = Handedness.Left;
                else if (group.name == "RightHandOpenAndForward") side = Handedness.Right;
                else continue;

                var open = group.transform.Find(side + "HandOpen")?.GetComponent<ConfigurableActiveState>();
                var forward = group.transform.Find(side + "HandForward")?.GetComponent<TransformRecognizerActiveState>();
                var hand = group.GetComponent<HandRef>();
                if (open == null || forward == null || hand == null) continue;
                var input = group.gameObject.AddComponent<PalmBlastInput>();
                input.side = side;
                input.open = open;
                input.forward = forward;
                input.hand = hand;
                // Both the aiming indicator and the beam animator already reference this pose group.
                group.InjectActiveStates(new List<IActiveState> { input });
            }
        }
    }
}
