using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Capstone.AutoDirector.Streaming
{
    /// <summary>
    /// Streams the AI director to any web browser on the network.
    ///
    ///   http://&lt;this-pc&gt;:8080/   the viewer page: the AI director's picture is the main screen and the
    ///                              four camera angles are in a corner panel.
    ///
    /// How it stays cheap for a VR headset: nothing is captured or encoded while nobody is watching; frames are
    /// shrunk on the GPU, read back asynchronously and compressed to JPEG on a background thread.
    /// Add the component to the AutoDirector object (Tools > AutoDirector > Add Web Stream) and press Play.
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public class WebStreamer : MonoBehaviour
    {
        [Header("References (found automatically)")]
        public CameraRig rig;
        public AutoDirectorController director;

        [Header("Network")]
        public bool startOnPlay = true;
        public int port = 8080;
        [Tooltip("On: only this computer can open the page. Off: other devices on the same network can too.")]
        public bool localOnly = false;
        [Tooltip("Optional password. If set, the page address must end in ?key=<this value>.")]
        public string accessKey = "";
        [Range(1, 32)] public int maxViewers = 12;

        [Header("Main screen (the AI director)")]
        public int programWidth = 854;
        public int programHeight = 480;
        [Range(1, 60)] public float programFps = 15f;

        [Header("Corner panel (the four angles)")]
        [Tooltip("Size of ONE tile; the panel image is 2x2 tiles.")]
        public int tileWidth = 320;
        public int tileHeight = 180;
        [Range(1, 20)] public float panelFps = 8f;
        [Tooltip("Preview cameras render at least this often while someone watches the corner panel.")]
        public float previewHzWhileWatched = 12f;

        [Header("Quality")]
        [Range(20, 95)] public int jpegQuality = 70;
        [Tooltip("Android only: encode with the system's native JPEG encoder (much faster than the managed one). Falls back automatically.")]
        public bool useNativeJpeg = true;
        [Tooltip("Keep the stream going while the Unity window is in the background (needed for VR and for testing).")]
        public bool forceRunInBackground = true;
        [Tooltip("Flip the image vertically after GPU read-back. Leave on unless the stream appears upside down.")]
        public bool flipVertical = true;
        public bool showAddressOnScreen = true;

        public bool IsRunning => _server != null && _server.Running;
        public int Port => _server != null ? _server.Port : 0;
        public int Viewers => _server != null ? _server.ClientCount : 0;
        public List<string> Urls { get; } = new List<string>();

        private sealed class Feed
        {
            public string Name;
            public MjpegFeed Hub;
            public int W, H;
            public float Fps;
            public RenderTexture Rt;
            public float Next;
            public bool InFlight;
            public Texture2D Fallback;
            // worker hand-over
            public byte[] Pending; public int PendW, PendH;
            public readonly Stack<byte[]> Pool = new Stack<byte[]>();
            public JpegEncoder Encoder;
#if UNITY_ANDROID && !UNITY_EDITOR
            public NativeJpeg Native;
#endif
            // measured
            public int Frames; public float FpsMeasured; public float FpsWindowStart;
        }

        private MjpegHttpServer _server;
        private Feed _program, _panel;
        private readonly Feed[] _cams = new Feed[4];
        private readonly List<Feed> _all = new List<Feed>();
        private Thread _worker;
        private readonly AutoResetEvent _work = new AutoResetEvent(false);
        private volatile bool _workerStop;
        private volatile string _stateJson = "{}";
        private string _viewerHtml;
        private float _nextState;
        private float _origPreviewHz;
        private bool _previewHzBoosted;
        private readonly StringBuilder _sb = new StringBuilder(512);
        private readonly Queue<string> _logQueue = new Queue<string>();
        private string _exception;
        private GUIStyle _style;

        private void Awake()
        {
            if (rig == null) rig = FindFirstObjectByType<CameraRig>();
            // The corner panel needs sharper previews than the default 256x144. Do it before the rig creates its cameras.
            if (rig != null && rig.Cameras == null)
            {
                if (rig.previewWidth < tileWidth) rig.previewWidth = tileWidth;
                if (rig.previewHeight < tileHeight) rig.previewHeight = tileHeight;
            }
            if (forceRunInBackground) Application.runInBackground = true;
        }

        private void Start()
        {
            if (rig == null) rig = FindFirstObjectByType<CameraRig>();
            if (director == null) director = FindFirstObjectByType<AutoDirectorController>();
            if (rig == null)
            {
                Debug.LogError("[AutoDirector] WebStreamer needs a CameraRig in the scene.");
                enabled = false;
                return;
            }
            if (startOnPlay) StartStreaming();
        }

        public void StartStreaming()
        {
            if (IsRunning) return;
            _viewerHtml = LoadViewerHtml();
            _server = new MjpegHttpServer
            {
                AccessKey = accessKey ?? "",
                MaxClients = maxViewers,
                IndexProvider = () => _viewerHtml,
                StateProvider = () => _stateJson,
                Log = m => { lock (_logQueue) _logQueue.Enqueue(m); },
            };

            _all.Clear();
            _program = MakeFeed("program", programWidth, programHeight, programFps);
            _panel = MakeFeed("panel", tileWidth * 2, tileHeight * 2, panelFps);
            for (int i = 0; i < 4; i++)
                _cams[i] = MakeFeed("cam" + i, tileWidth * 2, tileHeight * 2, 12f);

            if (!_server.Start(port, localOnly))
            {
                Debug.LogError("[AutoDirector] Web stream could not start (no free port near " + port + ").");
                _server = null;
                return;
            }

            _workerStop = false;
            _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "AutoDirector-Jpeg" };
            _worker.Start();

            Urls.Clear();
            string qs = string.IsNullOrEmpty(accessKey) ? "" : "/?key=" + Uri.EscapeDataString(accessKey);
            if (string.IsNullOrEmpty(qs)) qs = "/";
            Urls.Add("http://localhost:" + _server.Port + qs);
            if (!localOnly)
                foreach (var ip in MjpegHttpServer.LocalAddresses())
                    Urls.Add("http://" + ip + ":" + _server.Port + qs);
            Debug.Log("[AutoDirector] Web stream is live. Open one of these in a browser:\n  " + string.Join("\n  ", Urls));
        }

        public void StopStreaming()
        {
            _workerStop = true;
            _work.Set();
            if (_server != null) { _server.Stop(); _server = null; }
            if (rig != null) { rig.PreviewConsumers = 0; RestorePreviewHz(); }
            foreach (var f in _all)
            {
                if (f.Rt != null) { f.Rt.Release(); Destroy(f.Rt); f.Rt = null; }
                if (f.Fallback != null) { Destroy(f.Fallback); f.Fallback = null; }
            }
            _all.Clear();
        }

        private Feed MakeFeed(string name, int w, int h, float fps)
        {
            var f = new Feed
            {
                Name = name, W = Mathf.Max(16, w & ~1), H = Mathf.Max(16, h & ~1), Fps = fps,
                Hub = _server.AddFeed(name),
                Encoder = new JpegEncoder(jpegQuality),
            };
            f.Rt = new RenderTexture(f.W, f.H, 0, RenderTextureFormat.ARGB32) { name = "AutoDirector_Stream_" + name };
            f.Rt.Create();
            _all.Add(f);
            return f;
        }

        private string LoadViewerHtml()
        {
            try
            {
                string custom = Path.Combine(Application.streamingAssetsPath, "autodirector_viewer.html");
                if (File.Exists(custom)) return File.ReadAllText(custom);
            }
            catch { }
            var asset = Resources.Load<TextAsset>("AutoDirector/viewer");
            if (asset != null) return asset.text;
            return "<html><body style='font-family:sans-serif'>AutoDirector viewer page not found (Resources/AutoDirector/viewer.html).</body></html>";
        }

        private void OnDisable() { StopStreaming(); }
        private void OnDestroy() { StopStreaming(); }

        // ------------------------------------------------------------------------------------------------------------
        private void Update()
        {
            if (_server == null || !_server.Running) return;

            lock (_logQueue) { while (_logQueue.Count > 0) Debug.Log("[AutoDirector] Web stream: " + _logQueue.Dequeue()); }
            if (_exception != null) { Debug.LogError("[AutoDirector] JPEG worker: " + _exception); _exception = null; }

            float now = Time.unscaledTime;
            bool panelWatched = _panel.Hub.Subscribers > 0;
            bool anyCamWatched = false;
            for (int i = 0; i < 4; i++) if (_cams[i].Hub.Subscribers > 0) anyCamWatched = true;
            bool previewsNeeded = panelWatched || anyCamWatched;

            rig.PreviewConsumers = previewsNeeded ? 1 : 0;
            if (previewsNeeded && !_previewHzBoosted && rig.previewHz < previewHzWhileWatched)
            {
                _origPreviewHz = rig.previewHz;
                rig.previewHz = previewHzWhileWatched;
                _previewHzBoosted = true;
            }
            else if (!previewsNeeded) RestorePreviewHz();

            float scale = rig.DegradeLevel >= 3 ? 0.5f : rig.DegradeLevel >= 1 ? 0.75f : 1f;

            if (_program.Hub.Subscribers > 0 && Due(_program, now, scale)) CaptureProgram(_program, now);
            if (panelWatched && Due(_panel, now, scale)) CapturePanel(_panel, now);
            for (int i = 0; i < 4; i++)
                if (_cams[i].Hub.Subscribers > 0 && Due(_cams[i], now, scale)) CaptureCam(_cams[i], i, now);

            if (now >= _nextState)
            {
                _nextState = now + 0.1f;
                _stateJson = BuildState(now);
            }
        }

        private void RestorePreviewHz()
        {
            if (_previewHzBoosted && rig != null) rig.previewHz = _origPreviewHz;
            _previewHzBoosted = false;
        }

        private static bool Due(Feed f, float now, float scale) => !f.InFlight && now >= f.Next;

        private void CaptureProgram(Feed f, float now)
        {
            if (rig.ProgramTexture == null) return;
            Graphics.Blit(rig.ProgramTexture, f.Rt);
            Request(f, now);
        }

        private void CaptureCam(Feed f, int index, float now)
        {
            Texture src = index == (int)rig.Live ? (Texture)rig.ProgramTexture : rig.Cameras[index].PreviewTexture;
            if (src == null) return;
            Graphics.Blit(src, f.Rt);
            Request(f, now);
        }

        private void CapturePanel(Feed f, float now)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = f.Rt;
            GL.Clear(false, true, Color.black);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, f.W, f.H, 0);
            for (int i = 0; i < 4; i++)
            {
                Texture src = i == (int)rig.Live ? (Texture)rig.ProgramTexture : rig.Cameras[i].PreviewTexture;
                if (src == null) continue;
                var r = new Rect((i % 2) * tileWidth, (i / 2) * tileHeight, tileWidth, tileHeight);
                Graphics.DrawTexture(r, src);
            }
            GL.PopMatrix();
            RenderTexture.active = prev;
            Request(f, now);
        }

        private void Request(Feed f, float now)
        {
            f.Next = now + 1f / Mathf.Max(1f, f.Fps * (rig.DegradeLevel >= 3 ? 0.5f : rig.DegradeLevel >= 1 ? 0.75f : 1f));
            f.InFlight = true;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                AsyncGPUReadback.Request(f.Rt, 0, TextureFormat.RGBA32, req => OnReadback(f, req));
            }
            else
            {
                // Slow path for platforms without async read-back: synchronous, so keep the frame rate low.
                if (f.Fallback == null) f.Fallback = new Texture2D(f.W, f.H, TextureFormat.RGBA32, false);
                var prev = RenderTexture.active;
                RenderTexture.active = f.Rt;
                f.Fallback.ReadPixels(new Rect(0, 0, f.W, f.H), 0, 0);
                RenderTexture.active = prev;
                var raw = f.Fallback.GetRawTextureData<byte>();
                Hand(f, raw);
                f.InFlight = false;
            }
        }

        private void OnReadback(Feed f, AsyncGPUReadbackRequest req)
        {
            f.InFlight = false;
            if (req.hasError || _workerStop) return;
            Hand(f, req.GetData<byte>());
        }

        /// <summary>Copies the pixels into a pooled array and wakes the encoder thread (main thread).</summary>
        private void Hand(Feed f, NativeArray<byte> data)
        {
            int need = f.W * f.H * 4;
            if (data.Length < need) return;
            byte[] buf = null;
            lock (f.Pool) { if (f.Pool.Count > 0) buf = f.Pool.Pop(); }
            if (buf == null || buf.Length != need) buf = new byte[need];
            data.GetSubArray(0, need).CopyTo(buf);
            byte[] dropped;
            lock (f)
            {
                dropped = f.Pending;     // the encoder was too slow: keep only the newest frame
                f.Pending = buf; f.PendW = f.W; f.PendH = f.H;
            }
            if (dropped != null) lock (f.Pool) f.Pool.Push(dropped);
            _work.Set();
        }

        private void WorkerLoop()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (useNativeJpeg) NativeJpeg.Attach();
#endif
            WorkerLoopInner();
#if UNITY_ANDROID && !UNITY_EDITOR
            if (useNativeJpeg) NativeJpeg.Detach();
#endif
        }

        private void WorkerLoopInner()
        {
            while (!_workerStop)
            {
                _work.WaitOne(250);
                if (_workerStop) break;
                for (int i = 0; i < _all.Count; i++)
                {
                    Feed f;
                    try { f = _all[i]; } catch { break; }
                    byte[] buf; int w, h;
                    lock (f) { buf = f.Pending; w = f.PendW; h = f.PendH; f.Pending = null; }
                    if (buf == null) continue;
                    try
                    {
                        byte[] jpeg = null;
#if UNITY_ANDROID && !UNITY_EDITOR
                        if (useNativeJpeg)
                        {
                            if (f.Native == null) f.Native = new NativeJpeg(jpegQuality);
                            jpeg = f.Native.Encode(buf, w, h, flipVertical);
                        }
#endif
                        if (jpeg == null) jpeg = f.Encoder.Encode(buf, w, h, flipVertical);
                        f.Hub.Publish(jpeg);
                        f.Frames++;
                    }
                    catch (Exception ex) { _exception = ex.Message; }
                    lock (f.Pool) f.Pool.Push(buf);
                }
            }
        }

        // ------------------------------------------------------------------------------------------------------------
        private string BuildState(float now)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = _sb;
            sb.Length = 0;
            ShotKind live = director != null ? director.Live : rig.Live;
            sb.Append("{\"t\":").Append(now.ToString("0.00", inv));
            sb.Append(",\"live\":\"").Append(live).Append("\",\"liveIndex\":").Append((int)live);
            if (director != null)
            {
                sb.Append(",\"auto\":").Append(director.AutoMode ? "true" : "false");
                sb.Append(",\"brain\":\"").Append(director.brain).Append("\"");
                sb.Append(",\"timeOnShot\":").Append(director.TimeOnLive.ToString("0.0", inv));
                sb.Append(",\"scores\":[");
                for (int i = 0; i < 4; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(director.Scores[i].ToString("0.000", inv));
                }
                sb.Append(']');
                if (director.HasEvent && Time.time - director.LastEvent.Time < 30f)
                {
                    sb.Append(",\"event\":{\"type\":\"").Append(director.LastEvent.Type)
                      .Append("\",\"age\":").Append((Time.time - director.LastEvent.Time).ToString("0.0", inv))
                      .Append(",\"strength\":").Append(director.LastEvent.Strength.ToString("0.00", inv)).Append('}');
                }
            }
            sb.Append(",\"cams\":[\"Wide\",\"Follow\",\"Orbit\",\"CloseUp\"]");
            sb.Append(",\"viewers\":").Append(_server != null ? _server.ClientCount : 0);
            sb.Append(",\"degrade\":").Append(rig.DegradeLevel);
            sb.Append(",\"res\":[").Append(_program.W).Append(',').Append(_program.H).Append(']');
            sb.Append(",\"fps\":{");
            AppendFps(sb, _program, now, true);
            AppendFps(sb, _panel, now, false);
            sb.Append('}');
            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendFps(StringBuilder sb, Feed f, float now, bool first)
        {
            if (now - f.FpsWindowStart >= 2f)
            {
                f.FpsMeasured = f.Frames / Mathf.Max(0.1f, now - f.FpsWindowStart);
                f.Frames = 0;
                f.FpsWindowStart = now;
            }
            if (!first) sb.Append(',');
            sb.Append('"').Append(f.Name).Append("\":").Append(f.FpsMeasured.ToString("0.0", CultureInfo.InvariantCulture));
        }

        private void OnGUI()
        {
            if (!showAddressOnScreen || !IsRunning || Urls.Count == 0) return;
            if (director != null && !director.showOverlay) return;
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { fontSize = 13 };
                _style.normal.textColor = new Color(0.7f, 1f, 0.8f);
            }
            string text = "Web stream: " + Urls[Urls.Count > 1 ? 1 : 0] + "   viewers: " + Viewers;
            GUI.Label(new Rect(10, Screen.height - 28, Screen.width - 20, 24), text, _style);
        }
    }
}
