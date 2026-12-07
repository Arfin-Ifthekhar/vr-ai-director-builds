using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace PlanB.Quest3
{
    /// <summary>
    /// Thin wrapper around UnityEngine.XR.InputDevices (works with the OpenXR plug-in on Quest 3).
    /// No SteamVR. Every call is safe when no headset or controller is present (it just returns false/zero).
    /// </summary>
    public static class QuestInput
    {
        private static readonly List<InputDevice> Tmp = new List<InputDevice>(4);

        public static InputDevice Device(XRNode node)
        {
            return InputDevices.GetDeviceAtXRNode(node);
        }

        public static bool Pose(XRNode node, out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero; rot = Quaternion.identity;
            var d = Device(node);
            if (!d.isValid) return false;
            bool okP, okR;
            if (node == XRNode.CenterEye || node == XRNode.Head)
            {
                okP = d.TryGetFeatureValue(CommonUsages.centerEyePosition, out pos) || d.TryGetFeatureValue(CommonUsages.devicePosition, out pos);
                okR = d.TryGetFeatureValue(CommonUsages.centerEyeRotation, out rot) || d.TryGetFeatureValue(CommonUsages.deviceRotation, out rot);
            }
            else
            {
                okP = d.TryGetFeatureValue(CommonUsages.devicePosition, out pos);
                okR = d.TryGetFeatureValue(CommonUsages.deviceRotation, out rot);
            }
            return okP && okR;
        }

        public static bool Button(XRNode node, InputFeatureUsage<bool> usage)
        {
            var d = Device(node);
            return d.isValid && d.TryGetFeatureValue(usage, out bool v) && v;
        }

        public static float Axis(XRNode node, InputFeatureUsage<float> usage)
        {
            var d = Device(node);
            return d.isValid && d.TryGetFeatureValue(usage, out float v) ? v : 0f;
        }

        public static Vector2 Stick(XRNode node)
        {
            var d = Device(node);
            return d.isValid && d.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 v) ? v : Vector2.zero;
        }

        public static bool HeadsetPresent()
        {
            var d = Device(XRNode.CenterEye);
            if (!d.isValid) d = Device(XRNode.Head);
            return d.isValid;
        }
    }
}
