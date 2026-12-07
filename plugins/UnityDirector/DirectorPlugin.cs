using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace VRAIDetector.UnityDirector
{
    [Serializable]
    public sealed class GameProfile
    {
        public string AdapterId;
        public string HeadPath;
        public bool UseActiveStereoCamera;
        public string HeadCameraNameContains;
        /// <summary>For games without a tested hierarchy: follow the active headset camera (Camera.main,
        /// CenterEyeAnchor, then any camera rendering to the headset).</summary>
        public bool AutoDetectHead;
        public string EventAdapterType;
        public string[] SubjectPaths;
        public int OcclusionMask = -1;
        public float FocusHeight = 0.1f;
        public float CollisionRadius = 0.35f;
    }

    [Serializable]
    public sealed class CommandEnvelope
    {
        public string type;
        public string token;
        public string kind;
        public string value;
        public float number;
    }

    [Serializable]
    public sealed class AckEnvelope
    {
        public string type = "hello_ack";
        public bool accepted;
    }

    [Serializable]
    public sealed class TelemetryEnvelope
    {
        public string type = "telemetry";
        public TelemetryData data;
    }

    [Serializable]
    public sealed class TelemetryData
    {
        public bool Connected;
        public bool Ready;
        public string Scene;
        public string Shot;
        public string Style;
        public long FrameId;
        public double ProgramFps;
        public int Width = 1280;
        public int Height = 720;
        public string Warning;
        public string ProgramWindowTitle;
    }

    internal struct Candidate
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public float FieldOfView;
        public float Score;
        public bool Occluded;
    }

    [BepInPlugin("com.capstone.vraidetector.director", "VR AI Director", "1.2.0")]
    public sealed class DirectorPlugin : BaseUnityPlugin
    {
        private const float DecisionInterval = 0.1f;
        private static readonly string[] ShotNames = { "Wide", "Follow", "Orbit", "CloseUp" };
        private readonly Candidate[] _candidates = new Candidate[4];
        private readonly float[] _smoothed = new float[4];
        private readonly DeadlineScheduler _renderSchedule = new DeadlineScheduler(30);
        private readonly object _telemetryGate = new object();
        private readonly object _commandGate = new object();
        private readonly Queue<string> _pendingCommands = new Queue<string>();
        private string _telemetryJson;
        private Camera _programCamera;
        private RenderTexture _programTexture;
        private GameProfile _profile;
        private Transform _head;
        private UnityEngine.Object _eventSource;
        private EventInfo _eventInfo;
        private Delegate _eventHandler;
        private string _expectedAdapter;
        private int _shot;
        private int _lockedShot = -1;
        private float _shotStart;
        private float _nextDecision;
        private float _nextAdapterScan;
        private float _nextHeadScan;
        private double _lastRender;
        private double _lastPoseUpdate;
        private int _lastCompletedUnityFrame = -1;
        private bool _renderScheduled;
        private bool _poseInitialized;
        private bool _hasSafeView;
        private int _activeShot;
        private long _frameId;
        private int _framesThisWindow;
        private double _fpsWindowStart;
        private double _nextTelemetryTime;
        private double _measuredFps;
        private bool _presented;
        private bool _sceneDirty = true;
        private string _warning = "Waiting for explicit game profile";
        private string _style = "Balanced";
        private float _smoothSeconds = 0.6f;
        private float _minimumShotSeconds = 2.5f;
        private string _lastEvent = "";
        private float _eventTime;
        private Vector3 _eventPosition;
        private string _pipeName;
        private string _sessionToken;
        private Thread _pipeThread;
        private NamedPipeServerStream _server;
        private volatile bool _stopping;
        private volatile bool _authenticated;

        private void Awake()
        {
            _pipeName = Environment.GetEnvironmentVariable("VRAIDETECTOR_PIPE");
            _sessionToken = Environment.GetEnvironmentVariable("VRAIDETECTOR_TOKEN");
            _expectedAdapter = Environment.GetEnvironmentVariable("VRAIDETECTOR_ADAPTER");
            if (string.IsNullOrEmpty(_pipeName) || string.IsNullOrEmpty(_sessionToken) || _sessionToken.Length != 64 || string.IsNullOrEmpty(_expectedAdapter))
            {
                _warning = "Launch through VR AI Detector to establish a session";
                return;
            }
            LoadProfile();
            var go = new GameObject("VRAIDetector_ProgramCamera");
            DontDestroyOnLoad(go);
            _programCamera = go.AddComponent<Camera>();
            _programCamera.enabled = false;
            _programCamera.stereoTargetEye = StereoTargetEyeMask.None;
            _programTexture = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            _programTexture.name = "VRAIDetector_Program_1280x720";
            _programTexture.Create();
            _programCamera.targetTexture = _programTexture;
            RenderPipelineManager.endCameraRendering += OnSrpCameraRendered;
            Camera.onPostRender += OnBuiltinCameraRendered;
            SceneManager.sceneLoaded += OnSceneLoaded;
            _pipeThread = new Thread(PipeLoop) { IsBackground = true, Name = "VR AI Detector pipe" };
            _pipeThread.Start();
        }

        private void LoadProfile()
        {
            try
            {
                var path = Path.Combine(Paths.ConfigPath, "vraidetector-profile.json");
                if (!File.Exists(path)) { _warning = "No explicit game profile installed"; return; }
                var profile = JsonUtility.FromJson<GameProfile>(ReadBoundedProfile(path));
                if (profile == null || profile.AdapterId != _expectedAdapter || profile.AdapterId == "generic" ||
                    (string.IsNullOrEmpty(profile.HeadPath) && !profile.AutoDetectHead &&
                     (!profile.UseActiveStereoCamera || string.IsNullOrEmpty(profile.HeadCameraNameContains))))
                {
                    _warning = "Game profile does not match the exported adapter";
                    return;
                }
                _profile = profile;
                _warning = "Finding configured game head transform";
            }
            catch (Exception ex) { _warning = "Invalid game profile: " + ex.GetType().Name; }
        }

        private static string ReadBoundedProfile(string path)
        {
            const int limit = 64 * 1024;
            var bytes = new byte[limit + 1];
            int length = 0;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                int count;
                while (length < bytes.Length && (count = file.Read(bytes, length, bytes.Length - length)) > 0) length += count;
                if (length > limit) throw new InvalidDataException("Game profile exceeds 64 KiB");
            }
            return new UTF8Encoding(false, true).GetString(bytes, 0, length);
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            UnbindEventAdapter();
            _head = null;
            _sceneDirty = true;
            _nextAdapterScan = 0;
            _nextHeadScan = 0;
            _presented = false;
            _hasSafeView = false;
            _renderScheduled = false;
            _poseInitialized = false;
            _renderSchedule.Reset();
            if (_programCamera != null) _programCamera.enabled = false;
            _warning = "Recovering scene camera";
        }

        private void Update()
        {
            while (true)
            {
                string command;
                lock (_commandGate) { command = _pendingCommands.Count > 0 ? _pendingCommands.Dequeue() : null; }
                if (command == null) break;
                ApplyCommand(command);
            }
        }

        private void LateUpdate()
        {
            if (_programCamera == null || _profile == null) { UpdateTelemetry(); return; }
            float now = Time.realtimeSinceStartup;
            if (_eventSource == null && !string.IsNullOrEmpty(_profile.EventAdapterType) && now >= _nextAdapterScan)
            {
                _nextAdapterScan = now + 1f;
                TryBindEventAdapter();
            }
            if (_head == null || !_head.gameObject.activeInHierarchy || _sceneDirty)
            {
                if (now < _nextHeadScan)
                {
                    _programCamera.enabled = false;
                    _hasSafeView = false;
                    _renderScheduled = false;
                    UpdateTelemetry();
                    return;
                }
                _nextHeadScan = now + 0.25f;
                _head = ResolveHead();
                _sceneDirty = false;
                if (_head == null)
                {
                    _programCamera.enabled = false;
                    _hasSafeView = false;
                    _renderScheduled = false;
                    _warning = "Configured head transform not found in this scene";
                    UpdateTelemetry();
                    return;
                }
            }
            if (now >= _nextDecision)
            {
                _nextDecision = now + DecisionInterval;
                EvaluateCandidates(now);
                SelectShot(now);
            }
            if (_renderSchedule.Due(Time.realtimeSinceStartupAsDouble))
            {
                _hasSafeView = ApplyProgramPose(Time.realtimeSinceStartupAsDouble);
                _renderScheduled = _hasSafeView;
                _programCamera.enabled = _hasSafeView;
            }
            else { _programCamera.enabled = false; _renderScheduled = false; }
            if (!_hasSafeView) { _warning = "No safe spectator view"; UpdateTelemetry(); return; }
            _warning = !_presented ? "Waiting for program presentation" :
                !string.IsNullOrEmpty(_profile.EventAdapterType) && _eventSource == null ? "Configured game event adapter not found" :
                _measuredFps > 0 && _measuredFps < 29.5 ? "Measured program rate below 30 fps" : "";
            UpdateTelemetry();
        }

        private bool ApplyProgramPose(double now)
        {
            int selected = _shot;
            if (_candidates[selected].Occluded)
            {
                selected = -1;
                for (int i = 0; i < 4; i++) if (!_candidates[i].Occluded && (selected < 0 || _candidates[i].Score > _candidates[selected].Score)) selected = i;
                if (selected < 0) return false;
            }
            _activeShot = selected;
            var chosen = _candidates[selected];
            var cameraTransform = _programCamera.transform;
            var delta = _poseInitialized ? Math.Max(0, now - _lastPoseUpdate) : 0;
            var poseSmoothingSeconds = Math.Min(0.2, _smoothSeconds * 0.2);
            var blend = !_poseInitialized || poseSmoothingSeconds <= 0 ? 1f : 1f - (float)Math.Exp(-delta / poseSmoothingSeconds);
            var desired = _poseInitialized ? Vector3.Lerp(cameraTransform.position, chosen.Position, blend) : chosen.Position;
            var focus = _head.position + Vector3.up * _profile.FocusHeight;
            var route = desired - focus;
            RaycastHit collision;
            if (route.magnitude > 0.5f && Physics.SphereCast(focus, Math.Max(0.1f, _profile.CollisionRadius), route.normalized,
                out collision, route.magnitude, _profile.OcclusionMask, QueryTriggerInteraction.Ignore))
                desired = focus + route.normalized * Math.Max(0.5f, collision.distance - 0.15f);
            if (Physics.CheckSphere(desired, Math.Max(0.1f, _profile.CollisionRadius), _profile.OcclusionMask, QueryTriggerInteraction.Ignore) ||
                Physics.Linecast(desired, focus, _profile.OcclusionMask, QueryTriggerInteraction.Ignore)) return false;
            var rotation = _poseInitialized ? Quaternion.Slerp(cameraTransform.rotation, chosen.Rotation, blend) : chosen.Rotation;
            cameraTransform.SetPositionAndRotation(desired, rotation);
            _programCamera.fieldOfView = _poseInitialized ? Mathf.Lerp(_programCamera.fieldOfView, chosen.FieldOfView, blend) : chosen.FieldOfView;
            _lastPoseUpdate = now;
            _poseInitialized = true;
            return true;
        }

        private void OnSrpCameraRendered(ScriptableRenderContext context, Camera camera) => OnCameraRendered(camera);
        private void OnBuiltinCameraRendered(Camera camera) => OnCameraRendered(camera);
        private void OnCameraRendered(Camera camera)
        {
            if (camera != _programCamera || !_renderScheduled || _lastCompletedUnityFrame == Time.frameCount) return;
            _renderScheduled = false;
            _lastCompletedUnityFrame = Time.frameCount;
            _lastRender = Time.realtimeSinceStartupAsDouble;
            _frameId++;
            _framesThisWindow++;
            if (_fpsWindowStart == 0) _fpsWindowStart = _lastRender;
            if (_lastRender - _fpsWindowStart >= 1.0)
            {
                _measuredFps = _framesThisWindow / Math.Max(0.001, _lastRender - _fpsWindowStart);
                _fpsWindowStart = _lastRender;
                _framesThisWindow = 0;
            }
        }

        private void TryBindEventAdapter()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(_profile.EventAdapterType, false);
                if (type == null || !typeof(MonoBehaviour).IsAssignableFrom(type)) continue;
                var source = FindObjectOfType(type);
                var eventInfo = type.GetEvent("EventRaised", BindingFlags.Instance | BindingFlags.Public);
                if (source == null || eventInfo == null || eventInfo.EventHandlerType == null) continue;
                try
                {
                    var invoke = eventInfo.EventHandlerType.GetMethod("Invoke");
                    var parameters = invoke.GetParameters();
                    if (parameters.Length != 1) continue;
                    var method = GetType().GetMethod("OnExternalEvent", BindingFlags.Instance | BindingFlags.NonPublic).MakeGenericMethod(parameters[0].ParameterType);
                    var handler = Delegate.CreateDelegate(eventInfo.EventHandlerType, this, method);
                    eventInfo.AddEventHandler(source, handler);
                    _eventSource = source;
                    _eventInfo = eventInfo;
                    _eventHandler = handler;
                    return;
                }
                catch (Exception ex) { _warning = "Game event binding failed: " + ex.GetType().Name; }
            }
        }

        private void OnExternalEvent<T>(T gameEvent)
        {
            if (gameEvent == null) return;
            var type = typeof(T);
            var eventType = type.GetField("Type")?.GetValue(gameEvent)?.ToString();
            var position = type.GetField("Position")?.GetValue(gameEvent);
            if (string.IsNullOrEmpty(eventType) || !(position is Vector3)) return;
            ReportGameEvent(eventType, (Vector3)position);
        }

        private void UnbindEventAdapter()
        {
            if (_eventSource != null && _eventInfo != null && _eventHandler != null)
                try { _eventInfo.RemoveEventHandler(_eventSource, _eventHandler); } catch (Exception) { }
            _eventSource = null;
            _eventInfo = null;
            _eventHandler = null;
        }

        private Transform ResolveHead()
        {
            if (!string.IsNullOrEmpty(_profile.HeadPath))
            {
                var go = GameObject.Find(_profile.HeadPath);
                if (go != null && go.activeInHierarchy) return go.transform;
            }
            if (_profile.UseActiveStereoCamera && !string.IsNullOrEmpty(_profile.HeadCameraNameContains))
            {
                foreach (var camera in Camera.allCameras)
                {
                    if (camera == null || camera == _programCamera || !camera.enabled || !camera.gameObject.activeInHierarchy ||
                        camera.stereoTargetEye == StereoTargetEyeMask.None) continue;
                    if (camera.name.IndexOf(_profile.HeadCameraNameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                        return camera.transform;
                }
            }
            if (_profile.AutoDetectHead)
            {
                var main = Camera.main;
                if (IsHeadsetCamera(main)) return main.transform;
                Camera anyHeadset = null;
                foreach (var camera in Camera.allCameras)
                {
                    if (!IsHeadsetCamera(camera)) continue;
                    if (camera.name.IndexOf("CenterEye", StringComparison.OrdinalIgnoreCase) >= 0) return camera.transform;
                    if (anyHeadset == null) anyHeadset = camera;
                }
                if (anyHeadset != null) return anyHeadset.transform;
            }
            return null;
        }

        private bool IsHeadsetCamera(Camera camera) => camera != null && camera != _programCamera && camera.enabled &&
            camera.gameObject.activeInHierarchy && camera.stereoEnabled && camera.targetTexture == null;

        private void OnGUI()
        {
            if (_programTexture == null || Event.current.type != EventType.Repaint) return;
            if (Screen.width <= 0 || Screen.height <= 0) { _presented = false; return; }
            var viewport = new Rect(0, 0, Screen.width, Screen.height);
            GUI.DrawTexture(viewport, Texture2D.blackTexture, ScaleMode.StretchToFill);
            bool current = _hasSafeView && _head != null && _frameId > 0 && Time.realtimeSinceStartupAsDouble - _lastRender < 0.5;
            if (!current) { _presented = false; return; }
            // Aspect-fit the native 1280x720 frame in the desktop mirror; leave the headset camera untouched.
            var scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            var width = 1280f * scale;
            var height = 720f * scale;
            GUI.DrawTexture(new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height),
                _programTexture, ScaleMode.StretchToFill);
            _presented = true;
        }

        private void EvaluateCandidates(float now)
        {
            var focus = _head.position + Vector3.up * _profile.FocusHeight;
            bool recentEvent = now - _eventTime < 4f && _lastEvent.Length > 0;
            if (recentEvent) focus = _eventPosition;
            var forward = Vector3.ProjectOnPlane(_head.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            var right = Vector3.Cross(Vector3.up, forward);
            float orbitAngle = now * 0.25f;
            Vector3[] positions =
            {
                focus - forward * 7f + Vector3.up * 3.5f,
                focus - forward * 3.2f + right * 1.2f + Vector3.up * 1.1f,
                focus + new Vector3((float)Math.Cos(orbitAngle) * 3f, 1.7f, (float)Math.Sin(orbitAngle) * 3f),
                focus + forward * 1.8f + right * 0.4f + Vector3.up * 0.4f
            };
            float[] fovs = { 60f, 70f, 55f, 45f };
            for (int i = 0; i < 4; i++)
            {
                var desired = positions[i];
                var ray = desired - focus;
                RaycastHit hit;
                if (ray.magnitude > 0.5f && Physics.SphereCast(focus, Math.Max(0.1f, _profile.CollisionRadius), ray.normalized, out hit, ray.magnitude, _profile.OcclusionMask, QueryTriggerInteraction.Ignore))
                    desired = focus + ray.normalized * Math.Max(0.5f, hit.distance - 0.15f);
                var direction = focus - desired;
                var occluded = direction.magnitude > 0.5f && Physics.Linecast(desired, focus, _profile.OcclusionMask, QueryTriggerInteraction.Ignore);
                _candidates[i].Position = desired;
                _candidates[i].Rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                _candidates[i].FieldOfView = fovs[i];
                _candidates[i].Occluded = occluded;
                float score = 0.55f + (i == 0 ? 0.08f : 0f) - (occluded ? 0.65f : 0f);
                if (recentEvent) score += EventAffinity(_lastEvent, i) * 0.55f * (1f - (now - _eventTime) / 4f);
                if (_style == "Action") score += (i == 1 || i == 2 ? 0.15f : 0f);
                if (_style == "Calm") score += (i == 0 || i == 3 ? 0.12f : 0f);
                _candidates[i].Score = score;
                var alpha = _smoothSeconds <= 0 ? 1f : 1f - (float)Math.Exp(-DecisionInterval / _smoothSeconds);
                _smoothed[i] += (_candidates[i].Score - _smoothed[i]) * alpha;
            }
        }

        private static float EventAffinity(string kind, int shot)
        {
            if (kind == "Teleport") return shot == 0 ? 1f : 0f;
            if (kind == "SpeakerChanged" || kind == "Interaction") return shot == 3 ? 1f : 0.15f;
            if (kind == "Hit") return shot == 2 ? 1f : 0.25f;
            if (kind == "Lap" || kind == "Overtake") return shot == 0 || shot == 1 ? 1f : 0.2f;
            return 0.25f;
        }

        private void SelectShot(float now)
        {
            if (_lockedShot >= 0) { _shot = _lockedShot; return; }
            if (now - _shotStart < _minimumShotSeconds && !_candidates[_shot].Occluded) return;
            int best = _shot;
            for (int i = 0; i < 4; i++) if (_smoothed[i] > _smoothed[best]) best = i;
            if (best != _shot && (_candidates[_shot].Occluded || _smoothed[best] > _smoothed[_shot] + 0.12f))
            { _shot = best; _shotStart = now; }
        }

        private void ApplyCommand(string json)
        {
            try
            {
                var command = JsonUtility.FromJson<CommandEnvelope>(json);
                if (command == null || command.type != "command") return;
                switch (command.kind)
                {
                    case "SetStyle": if (command.value == "Balanced" || command.value == "Action" || command.value == "Calm") _style = command.value; break;
                    case "LockShot": for (int i = 0; i < 4; i++) if (ShotNames[i] == command.value) { _lockedShot = i; _shot = i; _shotStart = Time.realtimeSinceStartup; } break;
                    case "Automatic": _lockedShot = -1; break;
                    case "SafeView": _lockedShot = 0; _shot = 0; break;
                    case "SetSmoothing": if (command.number >= 0f && command.number <= 10f) _smoothSeconds = command.number; break;
                    case "SetMinimumShotSeconds": if (command.number >= 0f && command.number <= 30f) _minimumShotSeconds = command.number; break;
                }
            }
            catch (Exception) { }
        }

        // Per-game adapters may call this after verifying an in-game event. No events are fabricated by discovery.
        public static void ReportGameEvent(string kind, Vector3 position)
        {
            var instance = FindObjectOfType<DirectorPlugin>();
            if (instance == null || string.IsNullOrEmpty(kind)) return;
            instance._lastEvent = kind;
            instance._eventPosition = position;
            instance._eventTime = Time.realtimeSinceStartup;
        }

        private void UpdateTelemetry()
        {
            if (!_authenticated) return;
            var now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextTelemetryTime) return;
            _nextTelemetryTime = now + 0.125;
            var data = new TelemetryData
            {
                Connected = true,
                Ready = _profile != null && _head != null && _hasSafeView && _frameId > 0 && _presented && now - _lastRender < 0.5 &&
                    (string.IsNullOrEmpty(_profile.EventAdapterType) || _eventSource != null),
                Scene = SceneManager.GetActiveScene().name,
                Shot = ShotNames[_activeShot], Style = _style, FrameId = _frameId,
                ProgramFps = now - _lastRender > 1.0 ? 0 : _measuredFps,
                Width = 1280, Height = 720, Warning = _warning,
                ProgramWindowTitle = null
            };
            var json = JsonUtility.ToJson(new TelemetryEnvelope { data = data });
            lock (_telemetryGate) _telemetryJson = json;
        }

        private void PipeLoop()
        {
            while (!_stopping)
            {
                try
                {
                    using (var server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None))
                    {
                        _server = server;
                        server.WaitForConnection();
                        using (var reader = new StreamReader(server, new UTF8Encoding(false), false, 1024, true))
                        using (var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, true) { AutoFlush = true })
                        {
                            var line = ReadBoundedLine(reader, 4096);
                            var hello = line != null ? JsonUtility.FromJson<CommandEnvelope>(line) : null;
                            bool accepted = hello != null && hello.type == "hello" && ConstantTimeEqual(hello.token, _sessionToken);
                            writer.WriteLine(JsonUtility.ToJson(new AckEnvelope { accepted = accepted }));
                            if (!accepted) { Thread.Sleep(200); continue; } // a wrong token can't make this loop spin
                            _authenticated = true;
                            if (Environment.OSVersion.Platform == PlatformID.Win32NT) ServeOnOneThread(server, writer);
                            else ServeOnTwoThreads(server, reader, writer);
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!_stopping) Logger.LogWarning("Director pipe reconnecting after " + ex.GetType().Name);
                    Thread.Sleep(100);
                }
                finally { _authenticated = false; _server = null; }
            }
        }

        /// <summary>Windows: the pipe is opened for synchronous I/O, and Windows runs only one synchronous request at a time
        /// on it. A thread waiting in a read would hold back every telemetry write until a command arrived, so one thread
        /// does both: it reads only the bytes PeekNamedPipe says are waiting (never blocking) and writes telemetry.</summary>
        private void ServeOnOneThread(NamedPipeServerStream server, StreamWriter writer)
        {
            var bytes = new byte[4096];
            var chars = new char[4096];
            var decoder = new UTF8Encoding(false).GetDecoder();
            var line = new StringBuilder();
            string lastTelemetry = null;
            while (!_stopping && server.IsConnected)
            {
                uint available;
                if (!PeekNamedPipe(server.SafePipeHandle, IntPtr.Zero, 0, IntPtr.Zero, out available, IntPtr.Zero)) break; // app disconnected
                while (available > 0)
                {
                    var read = server.Read(bytes, 0, (int)Math.Min(available, (uint)bytes.Length));
                    if (read <= 0) return;
                    available -= (uint)read;
                    var count = decoder.GetChars(bytes, 0, read, chars, 0);
                    for (var i = 0; i < count; i++)
                    {
                        if (chars[i] == '\n')
                        {
                            var text = line.ToString().TrimEnd('\r');
                            line.Length = 0;
                            lock (_commandGate) { if (_pendingCommands.Count < 32) _pendingCommands.Enqueue(text); }
                        }
                        else if (line.Length >= 4096) throw new InvalidDataException("Command line exceeded limit.");
                        else line.Append(chars[i]);
                    }
                }
                string telemetry;
                lock (_telemetryGate) telemetry = _telemetryJson;
                if (telemetry != null && telemetry != lastTelemetry) { writer.WriteLine(telemetry); lastTelemetry = telemetry; }
                Thread.Sleep(50);
            }
        }

        /// <summary>Other platforms: pipes are sockets there, so reading and writing on separate threads works.</summary>
        private void ServeOnTwoThreads(NamedPipeServerStream server, StreamReader reader, StreamWriter writer)
        {
            string lastTelemetry = null;
            var commandReader = new Thread(() => ReadCommands(reader, server)) { IsBackground = true, Name = "VR AI Detector commands" };
            commandReader.Start();
            while (!_stopping && server.IsConnected)
            {
                string telemetry;
                lock (_telemetryGate) telemetry = _telemetryJson;
                if (telemetry != null && telemetry != lastTelemetry) { writer.WriteLine(telemetry); lastTelemetry = telemetry; }
                Thread.Sleep(100);
            }
            server.Dispose();
            commandReader.Join(1000);
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool PeekNamedPipe(SafeHandle pipe, IntPtr buffer, uint bufferSize, IntPtr bytesRead, out uint totalBytesAvailable, IntPtr bytesLeftThisMessage);

        private void ReadCommands(StreamReader reader, NamedPipeServerStream server)
        {
            try
            {
                while (!_stopping && server.IsConnected)
                {
                    var line = ReadBoundedLine(reader, 4096);
                    if (line == null) break;
                    lock (_commandGate) { if (_pendingCommands.Count < 32) _pendingCommands.Enqueue(line); }
                }
            }
            catch (Exception) { }
            finally { try { server.Dispose(); } catch (ObjectDisposedException) { } }
        }

        private static string ReadBoundedLine(TextReader reader, int limit)
        {
            var line = new StringBuilder();
            while (true)
            {
                int value = reader.Read();
                if (value < 0) return line.Length == 0 ? null : throw new InvalidDataException("Partial director message");
                if (value == '\n') return line.ToString().TrimEnd('\r');
                if (line.Length >= limit) throw new InvalidDataException("Director command too long");
                line.Append((char)value);
            }
        }

        private static bool ConstantTimeEqual(string a, string b)
        {
            if (a == null || b == null) return false;
            int difference = a.Length ^ b.Length;
            int length = Math.Min(a.Length, b.Length);
            for (int i = 0; i < length; i++) difference |= a[i] ^ b[i];
            return difference == 0;
        }

        private void OnDestroy()
        {
            _stopping = true;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            RenderPipelineManager.endCameraRendering -= OnSrpCameraRendered;
            Camera.onPostRender -= OnBuiltinCameraRendered;
            UnbindEventAdapter();
            if (_server != null) _server.Dispose();
            if (_programTexture != null) { _programTexture.Release(); Destroy(_programTexture); }
            if (_programCamera != null) Destroy(_programCamera.gameObject);
        }
    }
}
