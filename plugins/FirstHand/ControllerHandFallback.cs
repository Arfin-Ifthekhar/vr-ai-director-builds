using Oculus.Interaction;
using Oculus.Interaction.GrabAPI;
using Oculus.Interaction.Input;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using Finger = Oculus.Interaction.Input.HandFinger;

namespace NorthStar
{

    public class ControllerHandFallback : DataModifier<HandDataAsset>
    {
        private sealed class FallbackGrabMarker : MonoBehaviour
        {
            // Inactive interactors receive Awake only when their scene enables them.
            private void Start()
            {
                var grab = GetComponent<HandGrabAPI>();
                if (grab.Hand == null) return;
                var side = grab.Hand.Handedness;
                grab.InjectOptionalFingerPinchAPI(new SwitchingFingerAPI(new FingerPinchGrabAPI(grab.Hmd), new FingerRawPinchAPI(), side));
                grab.InjectOptionalFingerGrabAPI(new SwitchingFingerAPI(new FingerPalmGrabAPI(), new FingerRawPinchAPI(), side));
            }
        }

        private sealed class SwitchingFingerAPI : IFingerAPI
        {
            private readonly IFingerAPI m_normal;

            private readonly IFingerAPI m_raw;

            private readonly Handedness m_handedness;

            private IFingerAPI Active
            {
                get
                {
                    if (!IsSynthesizing(m_handedness) || UsesOpticalInput(m_handedness))
                    {
                        return m_normal;
                    }
                    return m_raw;
                }
            }

            public SwitchingFingerAPI(IFingerAPI normal, IFingerAPI raw, Handedness handedness)
            {
                m_normal = normal;
                m_raw = raw;
                m_handedness = handedness;
            }

            public bool GetFingerIsGrabbing(Finger finger)
            {
                return Active.GetFingerIsGrabbing(finger);
            }

            public bool GetFingerIsGrabbingChanged(Finger finger, bool targetPinchState)
            {
                return Active.GetFingerIsGrabbingChanged(finger, targetPinchState);
            }

            public float GetFingerGrabScore(Finger finger)
            {
                return Active.GetFingerGrabScore(finger);
            }

            public Vector3 GetWristOffsetLocal()
            {
                return Active.GetWristOffsetLocal();
            }

            public void Update(IHand hand)
            {
                m_normal.Update(hand);
                m_raw.Update(hand);
            }
        }

        private struct ControllerState
        {
            public Pose Pose;

            public Pose PointerPose;

            public float Grip;

            public float Trigger;

            public bool GripButton;

            public bool TriggerButton;

            public bool ThumbTouch;

            public bool IndexTouch;

            public bool IsDominant;
        }

        // Several menu and gameplay input sources can represent the same hand.
        private static readonly int[] s_synthesizing = new int[2];

        private Handedness m_handedness;

        private FromOVRControllerDataSource m_controller;

        private bool m_opticalSource;
        private OVRPlugin.HandState m_opticalFrame;

        private bool m_wasSynthesizing;

        private static readonly Vector3 s_wristOffsetRight = new Vector3(0.015f, -0.025f, -0.085f);

        private const float WristPitchDegrees = 20f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                SceneManager.sceneLoaded += OnSceneLoaded;
                InstallAll();
            }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            InstallAll();
        }

        public static bool IsSynthesizing(Handedness handedness)
        {
            return s_synthesizing[(int)handedness] > 0;
        }

        private static void InstallAll()
        {
            PalmBlastInput.Install();
            var hands = UnityEngine.Object.FindObjectsByType<FromOVRHandDataSource>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (hands.Length == 0) return;
            var controllers = UnityEngine.Object.FindObjectsByType<FromOVRControllerDataSource>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var modifiers = UnityEngine.Object.FindObjectsByType<DataModifier<HandDataAsset>>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var hand in hands)
            {
                if (hand.GetComponent<ControllerHandFallback>() != null) continue;
                var config = hand.GetData()?.Config;
                if (config == null) continue;
                var fallback = hand.gameObject.AddComponent<ControllerHandFallback>();
                fallback.m_handedness = config.Handedness;
                fallback.m_controller = hand.GetComponent<FromOVRControllerDataSource>();
                fallback.m_opticalSource = fallback.m_controller == null;
                if (fallback.m_controller == null)
                {
                    foreach (var controller in controllers)
                    {
                        if (controller.isActiveAndEnabled && controller.gameObject.scene == hand.gameObject.scene &&
                            controller.GetData()?.Config?.Handedness == config.Handedness)
                        {
                            fallback.m_controller = controller;
                            break;
                        }
                    }
                }
                // Controller motion must still update downstream hands when optical tracking stops sending frames.
                fallback.InjectAllDataModifier(UpdateModeFlags.AfterPreviousStep | UpdateModeFlags.UnityUpdate, hand, hand, true);
                int rewired = 0;
                foreach (var modifier in modifiers)
                {
                    if (!ReferenceEquals(modifier.ModifyDataFromSource, hand)) continue;
                    if (modifier.Started)
                        modifier.ResetSources(fallback, fallback, modifier.UpdateMode);
                    else
                    {
                        modifier.InjectModifyDataFromSource(fallback);
                        modifier.InjectUpdateAfter(fallback);
                    }
                    rewired++;
                }
                Debug.Log($"[ControllerHandFallback] Installed for {config.Handedness} on {hand.name}, connected to {rewired} hand modifier(s).");
            }
            foreach (var grab in UnityEngine.Object.FindObjectsByType<HandGrabAPI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (grab.GetComponent<FallbackGrabMarker>() == null)
                    grab.gameObject.AddComponent<FallbackGrabMarker>();
            }
        }

        protected override void Apply(HandDataAsset data)
        {
            bool hasTrackedHand = data.IsDataValid && data.IsConnected && data.IsTracked;
            bool optical = UsesOpticalInput(m_handedness);
            if (!hasTrackedHand && optical && m_opticalSource)
            {
                var hand = m_handedness == Handedness.Left ? OVRPlugin.Hand.HandLeft : OVRPlugin.Hand.HandRight;
                if (OVRPlugin.GetHandState(OVRPlugin.Step.Render, hand, ref m_opticalFrame))
                    CopyTrackedOpticalFrame(data, in m_opticalFrame);
            }
            ControllerState state = default;
            bool synthesizing = !hasTrackedHand && !optical && TryGetController(out state);
            if (synthesizing)
            {
                BuildHand(data, in state, m_handedness);
            }
            if (synthesizing != m_wasSynthesizing)
            {
                s_synthesizing[(int)m_handedness] += synthesizing ? 1 : -1;
                m_wasSynthesizing = synthesizing;
                Debug.Log($"[ControllerHandFallback] {m_handedness} controller fallback {(synthesizing ? "active" : "released")}.");
            }
        }

        internal static bool UsesOpticalInput(Handedness side)
        {
            var hand = side == Handedness.Left ? OVRInput.Hand.HandLeft : OVRInput.Hand.HandRight;
            return OpticalOwnsSide(side, OVRInput.GetActiveController(), OVRInput.GetControllerIsInHandState(hand));
        }

        internal static bool OpticalOwnsSide(Handedness side, OVRInput.Controller active, OVRInput.ControllerInHandState inHand)
        {
            if (inHand == OVRInput.ControllerInHandState.ControllerInHand) return false;
            var optical = side == Handedness.Left ? OVRInput.Controller.LHand : OVRInput.Controller.RHand;
            var touch = TouchController(side);
            return (active & optical) != 0 ||
                (inHand == OVRInput.ControllerInHandState.ControllerNotInHand && (active & touch) == 0);
        }

        internal static OVRInput.Controller TouchController(Handedness side) =>
            side == Handedness.Left ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;

        internal static bool HasTrackedTouch(OVRInput.Controller controller) =>
            (OVRInput.GetConnectedControllers() & controller) != 0 &&
            OVRInput.GetControllerPositionTracked(controller) && OVRInput.GetControllerOrientationTracked(controller);

        internal static bool TryGetXRController(Handedness side, out InputDevice device)
        {
            device = InputDevices.GetDeviceAtXRNode(side == Handedness.Left ? XRNode.LeftHand : XRNode.RightHand);
            if (!device.isValid || (device.characteristics & InputDeviceCharacteristics.Controller) == 0 ||
                (device.characteristics & InputDeviceCharacteristics.HandTracking) != 0) return false;
            return !device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || tracked;
        }

        // The SDK rejects the entire optical skeleton if the runtime omits hand scale.
        // Retain measured joints and wrist pose when they are available independently.
        internal static bool CopyTrackedOpticalFrame(HandDataAsset data, in OVRPlugin.HandState frame)
        {
            if ((frame.Status & OVRPlugin.HandStatus.HandTracked) == 0 || data.Config?.HandSkeleton == null ||
                frame.BoneRotations == null || frame.BoneRotations.Length != data.Joints.Length ||
                data.Config.HandSkeleton.joints?.Length != data.Joints.Length ||
                frame.PinchStrength?.Length != 5 || frame.FingerConfidences?.Length != 5) return false;
            if (!ValidRotation(frame.RootPose.Orientation) || !Finite(frame.RootPose.Position)) return false;
            if (!ValidRotation(frame.BoneRotations[(int)HandJointId.HandIndex1]) &&
                !ValidRotation(frame.BoneRotations[(int)HandJointId.HandMiddle1])) return false;
            for (int i = 0; i < data.Joints.Length; i++)
            {
                var rotation = frame.BoneRotations[i];
                data.Joints[i] = ValidRotation(rotation) ? rotation.FromFlippedXQuatf() : data.Config.HandSkeleton.joints[i].pose.rotation;
            }
            data.Root = new Pose(frame.RootPose.Position.FromFlippedZVector3f(), frame.RootPose.Orientation.FromFlippedZQuatf());
            data.RootPoseOrigin = PoseOrigin.RawTrackedPose;
            data.IsTracked = data.IsConnected = data.IsDataValid = true;
            data.IsHighConfidence = frame.HandConfidence == OVRPlugin.TrackingConfidence.High;
            data.IsDominantHand = (frame.Status & OVRPlugin.HandStatus.DominantHand) != 0;
            data.HandScale = frame.HandScale > 0f && !float.IsInfinity(frame.HandScale) ? frame.HandScale : 1f;
            data.PointerPoseOrigin = PoseOrigin.None;
            if ((frame.Status & OVRPlugin.HandStatus.InputStateValid) != 0 && Finite(frame.PointerPose.Position) && ValidRotation(frame.PointerPose.Orientation))
            {
                data.PointerPose = new Pose(frame.PointerPose.Position.FromFlippedZVector3f(), frame.PointerPose.Orientation.FromFlippedZQuatf());
                data.PointerPoseOrigin = PoseOrigin.RawTrackedPose;
            }
            for (int i = 0; i < 5; i++)
            {
                data.IsFingerPinching[i] = ((int)frame.Pinches & (1 << i)) != 0;
                data.FingerPinchStrength[i] = Mathf.Clamp01(frame.PinchStrength[i]);
                data.IsFingerHighConfidence[i] = frame.FingerConfidences[i] == OVRPlugin.TrackingConfidence.High;
            }
            return true;
        }

        private static bool ValidRotation(OVRPlugin.Quatf q)
        {
            float norm = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return norm > 0.9f && norm < 1.1f;
        }

        private static bool Finite(OVRPlugin.Vector3f p) =>
            !(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) ||
              float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z));

        private bool TryGetController(out ControllerState state)
        {
            state = default;
            if (m_controller != null && m_controller.isActiveAndEnabled && HasTrackedTouch(TouchController(m_handedness)))
            {
                ControllerDataAsset data = m_controller.GetData();
                if (data != null && data.IsDataValid && data.IsConnected && data.IsTracked)
                {
                    state.Pose = data.RootPose;
                    state.PointerPose = ((data.PointerPoseOrigin != PoseOrigin.None) ? data.PointerPose : data.RootPose);
                    state.Grip = data.Input.Grip;
                    state.Trigger = data.Input.Trigger;
                    state.GripButton = data.Input.GripButton;
                    state.TriggerButton = data.Input.TriggerButton;
                    state.ThumbTouch = data.Input.PrimaryTouch || data.Input.SecondaryTouch || data.Input.Primary2DAxisTouch || data.Input.Thumbrest;
                    state.IndexTouch = data.Input.TriggerButton || data.Input.Trigger > 0.05f;
                    state.IsDominant = data.IsDominantHand;
                    return true;
                }
            }
            if (!TryGetXRController(m_handedness, out var device))
            {
                return false;
            }
            if (!device.TryGetFeatureValue(CommonUsages.devicePosition, out var position))
            {
                return false;
            }
            if (!device.TryGetFeatureValue(CommonUsages.deviceRotation, out var rotation))
            {
                return false;
            }
            state.Pose = new Pose(position, rotation);
            state.PointerPose = state.Pose;
            device.TryGetFeatureValue(CommonUsages.grip, out state.Grip);
            device.TryGetFeatureValue(CommonUsages.trigger, out state.Trigger);
            device.TryGetFeatureValue(CommonUsages.gripButton, out state.GripButton);
            device.TryGetFeatureValue(CommonUsages.triggerButton, out state.TriggerButton);
            device.TryGetFeatureValue(CommonUsages.primaryTouch, out var primaryTouch);
            device.TryGetFeatureValue(CommonUsages.secondaryTouch, out var secondaryTouch);
            device.TryGetFeatureValue(CommonUsages.primary2DAxisTouch, out var thumbstickTouch);
            state.ThumbTouch = primaryTouch || secondaryTouch || thumbstickTouch;
            state.IndexTouch = state.TriggerButton || state.Trigger > 0.05f;
            state.IsDominant = m_handedness == Handedness.Right;
            return true;
        }

        internal static Quaternion WristInControllerSpace(Handedness handedness)
        {
            Quaternion quaternion = ((handedness == Handedness.Right) ? Quaternion.LookRotation(Vector3.up, Vector3.right) : Quaternion.LookRotation(Vector3.down, Vector3.right));
            return Quaternion.AngleAxis(WristPitchDegrees, Vector3.right) * quaternion;
        }

        internal static Vector3 WristOffset(Handedness handedness)
        {
            Vector3 result = s_wristOffsetRight;
            if (handedness == Handedness.Left)
            {
                result.x = -result.x;
            }
            return result;
        }

        internal static void BuildJoints(HandSkeleton skeleton, Quaternion[] joints, float thumb, float index, float middle, float ring, float pinky)
        {
            for (int i = 0; i < joints.Length && i < skeleton.joints.Length; i++)
            {
                joints[i] = skeleton.joints[i].pose.rotation;
            }
            joints[0] = FromOVRHandDataSource.WristFixupRotation;
            Curl(joints, HandJointId.HandThumb1, 5f + 20f * thumb);
            Curl(joints, HandJointId.HandThumb2, 5f + 30f * thumb);
            Curl(joints, HandJointId.HandThumb3, 5f + 35f * thumb);
            CurlFinger(joints, HandJointId.HandIndex1, index);
            CurlFinger(joints, HandJointId.HandMiddle1, middle);
            CurlFinger(joints, HandJointId.HandRing1, ring);
            CurlFinger(joints, HandJointId.HandPinky1, pinky);
        }

        private static void CurlFinger(Quaternion[] joints, HandJointId proximal, float amount)
        {
            Curl(joints, proximal, 10f + 65f * amount);
            Curl(joints, proximal + 1, 12f + 85f * amount);
            Curl(joints, proximal + 2, 8f + 55f * amount);
        }

        private static void Curl(Quaternion[] joints, HandJointId joint, float degrees)
        {
            joints[(int)joint] *= Quaternion.AngleAxis(-degrees, Vector3.forward);
        }

        private static void BuildHand(HandDataAsset data, in ControllerState c, Handedness handedness)
        {
            HandSkeleton handSkeleton = data.Config?.HandSkeleton ?? HandSkeletonOVR.CreateSkeletonData(handedness);
            if (data.Config != null && data.Config.HandSkeleton == null)
            {
                data.Config.HandSkeleton = handSkeleton;
            }
            float grip = Mathf.Clamp01(Mathf.Max(c.Grip, c.GripButton ? 1f : 0f));
            float trigger = Mathf.Clamp01(Mathf.Max(c.Trigger, c.TriggerButton ? 1f : 0f));
            float index = Mathf.Max(trigger, c.IndexTouch ? 0.2f : 0f);
            float thumb = Mathf.Max(c.ThumbTouch ? 0.5f : 0f, grip * 0.5f, trigger * 0.6f);
            BuildJoints(handSkeleton, data.Joints, thumb, index, grip, grip, grip);
            Quaternion quaternion = c.Pose.rotation * WristInControllerSpace(handedness);
            Vector3 position = c.Pose.position + c.Pose.rotation * WristOffset(handedness);
            data.Root = new Pose(position, quaternion * Quaternion.Inverse(FromOVRHandDataSource.WristFixupRotation));
            data.RootPoseOrigin = PoseOrigin.FilteredTrackedPose;
            data.HandScale = 1f;
            data.IsDataValid = true;
            data.IsConnected = true;
            data.IsTracked = true;
            data.IsHighConfidence = true;
            data.IsDominantHand = c.IsDominant;
            data.PointerPose = c.PointerPose;
            data.PointerPoseOrigin = PoseOrigin.FilteredTrackedPose;
            UpdateFingerGestures(data, trigger, grip);
        }

        private static void UpdateFingerGestures(HandDataAsset data, float trigger, float grip)
        {
            bool pinching = trigger > 0.7f;
            bool grabbing = grip > 0.7f;
            SetFinger(data, Finger.Thumb, pinching || grabbing, Mathf.Max(trigger, grip));
            SetFinger(data, Finger.Index, pinching, trigger);
            SetFinger(data, Finger.Middle, grabbing, grip);
            SetFinger(data, Finger.Ring, grabbing, grip);
            SetFinger(data, Finger.Pinky, grabbing, grip);
        }

        private static void SetFinger(HandDataAsset data, Finger finger, bool pinching, float strength)
        {
            data.IsFingerPinching[(int)finger] = pinching;
            data.FingerPinchStrength[(int)finger] = Mathf.Clamp01(strength);
            data.IsFingerHighConfidence[(int)finger] = true;
        }

        protected override void OnDisable()
        {
            if (m_wasSynthesizing)
            {
                s_synthesizing[(int)m_handedness]--;
                m_wasSynthesizing = false;
            }
            base.OnDisable();
        }
    }
}
