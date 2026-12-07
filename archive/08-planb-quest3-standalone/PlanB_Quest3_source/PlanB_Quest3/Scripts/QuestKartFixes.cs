using System.Collections;
using KartGame.KartSystems;
using UnityEngine;

namespace PlanB.Quest3
{
    /// <summary>
    /// Some kart variants in this game have wheel-animation scripts whose WheelColliders are missing, which throws an
    /// error every frame (slow on a headset). This checks every kart now and then and switches off only the broken
    /// wheel animations. The karts still drive; only the wheels' visual spin/steer is skipped for them.
    /// </summary>
    public class QuestKartFixes : MonoBehaviour
    {
        public float checkInterval = 2f;
        private IEnumerator Start()
        {
            var wait = new WaitForSeconds(checkInterval);
            yield return new WaitForSeconds(0.2f);
            while (true)
            {
                foreach (var ka in FindObjectsOfType<KartAnimation>())
                {
                    if (!ka.enabled) continue;
                    if (!WheelOk(ka.frontLeftWheel) || !WheelOk(ka.frontRightWheel) || !WheelOk(ka.rearLeftWheel) || !WheelOk(ka.rearRightWheel))
                        ka.enabled = false;
                }
                yield return wait;
            }
        }

        private static bool WheelOk(KartAnimation.Wheel w)
        {
            if (w == null || w.wheelCollider == null || w.wheelTransform == null) return false;
            try { w.wheelCollider.GetWorldPose(out _, out _); return true; }
            catch { return false; }
        }
    }
}
