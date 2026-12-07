using System.Text;
using UnityEngine;
using Capstone.AutoDirector.Streaming;

namespace PlanB.Quest3
{
    /// <summary>
    /// A small floating text, parented to the player's head, that shows the web address of the stream
    /// (and how many viewers are connected) so you can read it inside the headset. Fades out after a while;
    /// look down-left and press nothing: it simply stays visible for "visibleSeconds" after start and
    /// reappears whenever the viewer count changes.
    /// </summary>
    public class QuestAddressBoard : MonoBehaviour
    {
        public WebStreamer streamer;
        public Transform head;
        public Vector3 localOffset = new Vector3(-0.35f, -0.28f, 0.8f);
        public float visibleSeconds = 90f;
        public float characterSize = 0.012f;

        private TextMesh _text;
        private float _show;
        private int _lastViewers = -1;
        private string _lastUrls = "";

        private void Awake()
        {
            var go = new GameObject("AddressText");
            go.transform.SetParent(transform, false);
            _text = go.AddComponent<TextMesh>();
            _text.fontSize = 64;
            _text.characterSize = characterSize;
            _text.anchor = TextAnchor.UpperLeft;
            _text.color = new Color(1f, 1f, 1f, 0.95f);
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = _text.font != null ? _text.font.material : null;
            _show = visibleSeconds;
        }

        private void LateUpdate()
        {
            if (streamer == null) streamer = FindObjectOfType<WebStreamer>();
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (head != null)
            {
                transform.position = head.TransformPoint(localOffset);
                transform.rotation = head.rotation;
            }
            if (streamer == null || _text == null) return;

            var sb = new StringBuilder();
            if (streamer.IsRunning)
            {
                sb.AppendLine("AI DIRECTOR LIVE STREAM  (open on any device on this Wi-Fi)");
                foreach (var u in streamer.Urls) sb.AppendLine(u);
                sb.Append("viewers: ").Append(streamer.Viewers);
            }
            else sb.Append("web stream not running");
            string s = sb.ToString();
            if (streamer.Viewers != _lastViewers) { _lastViewers = streamer.Viewers; _show = visibleSeconds; }
            if (s != _lastUrls) { _text.text = s; _lastUrls = s; }
            _show -= Time.unscaledDeltaTime;
            _text.gameObject.SetActive(_show > 0f);
        }
    }
}
