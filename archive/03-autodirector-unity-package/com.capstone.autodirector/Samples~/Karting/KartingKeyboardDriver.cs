using KartGame.KartSystems;
using UnityEngine;

namespace Capstone.AutoDirector.KartingSupport
{
    /// <summary>
    /// TEST AID for playing without a headset: drive the player's kart with the keyboard.
    /// W / Up = accelerate, S / Down = brake (also starts a drift at speed), A D / Left Right = steer.
    /// It only writes to the kart's KeyboardInput while a driving key is held, so it never fights the VR steering wheel.
    /// Put it on the player's kart (the object that has ArcadeKart + KeyboardInput).
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class KartingKeyboardDriver : MonoBehaviour
    {
        public KeyboardInput target;
        [Tooltip("How fast the steering moves toward full lock / back to centre (per second).")]
        public float steerRate = 3f;
        [Tooltip("Hold throttle without pressing W (toggle with T). Handy when one person also operates the camera director.")]
        public bool cruise;

        private float _steer;
        private bool _warned;

        private void Awake()
        {
            if (target == null) target = GetComponent<KeyboardInput>();
            if (target == null) target = GetComponentInParent<KeyboardInput>();
        }

        private void LateUpdate()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            if (target == null)
            {
                if (!_warned) { _warned = true; Debug.LogWarning("[AutoDirector] KartingKeyboardDriver: no KeyboardInput found on this kart."); }
                return;
            }
            if (Input.GetKeyDown(KeyCode.T)) cruise = !cruise;

            float want = 0f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) want -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) want += 1f;
            bool accel = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) || cruise;
            bool brake = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow);

            bool any = want != 0f || accel || brake;
            _steer = Mathf.MoveTowards(_steer, want, steerRate * Time.deltaTime);
            if (!any && Mathf.Abs(_steer) < 0.01f) return; // leave the VR wheel in control

            target.turnAngle = _steer;
            target.accelerate = accel;
            target.brake = brake;
#else
            if (!_warned) { _warned = true; Debug.LogWarning("[AutoDirector] KartingKeyboardDriver needs Active Input Handling = Both (Project Settings > Player)."); }
#endif
        }
    }
}
