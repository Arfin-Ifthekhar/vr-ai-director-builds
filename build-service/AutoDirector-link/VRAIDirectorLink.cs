using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Capstone.AutoDirector
{
    /// <summary>
    /// Connects AutoDirector to the VR AI Director desktop app. It only runs when the app launched the game
    /// (the app sets VRAIDETECTOR_PIPE, VRAIDETECTOR_TOKEN and VRAIDETECTOR_ADAPTER); otherwise the game is untouched.
    ///
    /// When it runs it:
    ///  - shows AutoDirector's program camera in the game's main window (display 0), which the app captures and streams;
    ///  - hosts the app's control pipe: the app's AI director page can lock a camera, return to automatic, pick a style
    ///    and change the timing, and the app shows the live camera, scene and frame rate.
    /// No scene changes are needed: it finds the AutoDirectorController and CameraRig already in the scene. It is one
    /// self-contained file that works with the AutoDirector package as it is.
    /// </summary>
    public sealed class VRAIDirectorLink : MonoBehaviour
    {
        [Serializable] private sealed class Envelope { public string type; public string token; public string kind; public string value; public float number; }
        [Serializable] private sealed class Ack { public string type = "hello_ack"; public bool accepted; }
        [Serializable] private sealed class TelemetryEnvelope { public string type = "telemetry"; public TelemetryData data; }
        [Serializable]
        private sealed class TelemetryData
        {
            public bool Connected;
            public bool Ready;
            public string Scene;
            public string Shot;
            public string Style;
            public long FrameId;
            public double ProgramFps;
            public int Width;
            public int Height;
            public string Warning;
            public string ProgramWindowTitle;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VRAIDETECTOR_PIPE"))) return;
            var host = new GameObject("VRAIDirectorLink");
            DontDestroyOnLoad(host);
            host.AddComponent<VRAIDirectorLink>();
        }

        private readonly object _telemetryGate = new object();
        private readonly object _commandGate = new object();
        private readonly Queue<string> _commands = new Queue<string>();
        private string _telemetryJson;
        private string _pipeName, _token;
        private Thread _pipeThread;
        private VRAIDirectorPipe _server;
        private volatile bool _stopping;
        private volatile bool _connected;
        // AutoDirectorController keeps its SwitchController private; the timing is changed on it directly.
        private static readonly FieldInfo SwitcherField = typeof(AutoDirectorController).GetField("_switcher", BindingFlags.Instance | BindingFlags.NonPublic);
        private AutoDirectorController _director;
        private CameraRig _rig;
        private string _style = "Balanced";
        private long _frameId;
        private float _fps;
        private float _nextTelemetry;

        private void Awake()
        {
            _pipeName = Environment.GetEnvironmentVariable("VRAIDETECTOR_PIPE");
            _token = Environment.GetEnvironmentVariable("VRAIDETECTOR_TOKEN");
            if (string.IsNullOrEmpty(_pipeName) || _token == null || _token.Length != 64) { enabled = false; return; }
            // The app captures the game window, so the program image must not wait for the window to be in front.
            Application.runInBackground = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
            _pipeThread = new Thread(PipeLoop) { IsBackground = true, Name = "VR AI Director link" };
            _pipeThread.Start();
        }

        // sceneLoaded runs after Awake/OnEnable and before Start, so ProgramOutput still picks up the new display.
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _director = FindFirstObjectByType<AutoDirectorController>();
            _rig = _director != null && _director.rig != null ? _director.rig : FindFirstObjectByType<CameraRig>();
            if (_rig == null) return;
            var outputs = FindObjectsByType<ProgramOutput>(FindObjectsSortMode.None);
            foreach (var output in outputs) output.targetDisplay = 0;
            if (outputs.Length == 0)
            {
                var output = _rig.gameObject.AddComponent<ProgramOutput>();
                output.rig = _rig;
                output.targetDisplay = 0;
            }
        }

        private void Update()
        {
            _frameId++;
            _fps = Mathf.Lerp(_fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.1f);
            ApplyCommands();
            if (Time.unscaledTime < _nextTelemetry) return;
            _nextTelemetry = Time.unscaledTime + 0.125f;
            var running = Running && _rig != null && _rig.ProgramTexture != null;
            var programHz = _rig != null ? _rig.EffectiveProgramHz : 0f;
            var data = new TelemetryData
            {
                Connected = _connected,
                Ready = running,
                Scene = SceneManager.GetActiveScene().name,
                Shot = running ? _director.Live.ToString() : "",
                Style = _style,
                FrameId = _frameId,
                // The program camera renders at most programHz, and never faster than the game itself.
                ProgramFps = running ? Math.Round(programHz > 0f ? Mathf.Min(_fps, programHz) : _fps, 1) : 0,
                Width = _rig != null ? _rig.programWidth : 0,
                Height = _rig != null ? _rig.programHeight : 0,
                Warning = _director == null ? "AutoDirector is not in this scene" : !running ? "AutoDirector is starting" :
                    !_director.AutoMode ? "Manual camera" : "",
                ProgramWindowTitle = Application.productName,
            };
            var json = JsonUtility.ToJson(new TelemetryEnvelope { data = data });
            lock (_telemetryGate) _telemetryJson = json;
        }

        private void ApplyCommands()
        {
            while (true)
            {
                string line;
                lock (_commandGate) { if (_commands.Count == 0) return; line = _commands.Dequeue(); }
                Envelope command;
                try { command = JsonUtility.FromJson<Envelope>(line); }
                catch (Exception) { continue; }
                if (command == null || command.type != "command" || !Running) continue;
                switch (command.kind)
                {
                    case "LockShot":
                        if (Enum.TryParse(command.value, false, out ShotKind shot) && Enum.IsDefined(typeof(ShotKind), shot)) _director.ForceShot(shot);
                        break;
                    case "SafeView": _director.ForceShot(ShotKind.Wide); break;
                    case "Automatic": _director.SetAuto(true); break;
                    case "SetStyle":
                        // Styles map to AutoDirector's anti-flicker timing: calmer styles hold shots longer.
                        if (command.value == "Action") { _style = "Action"; SetTiming(1.5f, 0.35f); }
                        else if (command.value == "Calm") { _style = "Calm"; SetTiming(4f, 1f); }
                        else if (command.value == "Balanced") { _style = "Balanced"; SetTiming(2.5f, 0.6f); }
                        break;
                    case "SetSmoothing":
                        if (command.number >= 0f && command.number <= 10f) SetTiming(_director.minShotSeconds, command.number);
                        break;
                    case "SetMinimumShotSeconds":
                        if (command.number >= 0.5f && command.number <= 30f) SetTiming(command.number, _director.smoothingSeconds);
                        break;
                }
            }
        }

        /// <summary>The controller has finished Start (it creates its switcher there), so ForceShot is safe to call.</summary>
        private bool Running => _director != null && _director.isActiveAndEnabled && (SwitcherField == null || SwitcherField.GetValue(_director) != null);

        private void SetTiming(float minShot, float smoothing)
        {
            _director.minShotSeconds = Mathf.Clamp(minShot, 0.5f, 30f);
            _director.smoothingSeconds = Mathf.Clamp(smoothing, 0f, 10f);
            if (SwitcherField?.GetValue(_director) is SwitchController switcher)
            {
                switcher.MinShotSeconds = _director.minShotSeconds;
                switcher.SmoothingSeconds = _director.smoothingSeconds;
            }
        }

        private void PipeLoop()
        {
            while (!_stopping)
            {
                try
                {
                    using (var server = new VRAIDirectorPipe(_pipeName))
                    {
                        _server = server;
                        server.WaitForConnection();
                        using (var reader = new StreamReader(server, new UTF8Encoding(false), false, 1024, true))
                        using (var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, true) { AutoFlush = true })
                        {
                            var hello = JsonUtility.FromJson<Envelope>(ReadLine(reader) ?? "{}");
                            var accepted = hello != null && hello.type == "hello" && SameToken(hello.token, _token);
                            writer.WriteLine(JsonUtility.ToJson(new Ack { accepted = accepted }));
                            if (!accepted) { Thread.Sleep(200); continue; } // a wrong token can't make this loop spin
                            _connected = true;
                            if (Environment.OSVersion.Platform == PlatformID.Win32NT) ServeOnOneThread(server, writer);
                            else ServeOnTwoThreads(server, reader, writer);
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!_stopping) Debug.LogWarning("[AutoDirector] VR AI Director link reconnecting after " + ex.GetType().Name);
                    Thread.Sleep(200);
                }
                finally { _connected = false; _server = null; }
            }
        }

        /// <summary>Windows: the pipe is opened for synchronous I/O, and Windows runs only one synchronous request at a time
        /// on it. A thread waiting in a read would hold back every telemetry write until a command arrived, so one thread
        /// does both: it reads only the bytes PeekNamedPipe says are waiting (never blocking) and writes telemetry.</summary>
        private void ServeOnOneThread(VRAIDirectorPipe server, StreamWriter writer)
        {
            var bytes = new byte[4096];
            var chars = new char[4096];
            var decoder = new UTF8Encoding(false).GetDecoder();
            var line = new StringBuilder();
            string last = null;
            while (!_stopping && server.IsConnected)
            {
                uint available;
                if (!PeekNamedPipe(server.PipeHandle, IntPtr.Zero, 0, IntPtr.Zero, out available, IntPtr.Zero)) break; // app disconnected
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
                            lock (_commandGate) { if (_commands.Count < 32) _commands.Enqueue(text); }
                        }
                        else if (line.Length >= 4096) throw new InvalidDataException("Message too long");
                        else line.Append(chars[i]);
                    }
                }
                string telemetry;
                lock (_telemetryGate) telemetry = _telemetryJson;
                if (telemetry != null && telemetry != last) { writer.WriteLine(telemetry); last = telemetry; }
                Thread.Sleep(50);
            }
        }

        /// <summary>Other platforms (the editor on a Mac, and the tests): pipes are sockets there, so reading and writing on
        /// separate threads works.</summary>
        private void ServeOnTwoThreads(VRAIDirectorPipe server, StreamReader reader, StreamWriter writer)
        {
            var commandThread = new Thread(() => ReadCommands(reader, server)) { IsBackground = true, Name = "VR AI Director commands" };
            commandThread.Start();
            string last = null;
            while (!_stopping && server.IsConnected)
            {
                string telemetry;
                lock (_telemetryGate) telemetry = _telemetryJson;
                if (telemetry != null && telemetry != last) { writer.WriteLine(telemetry); last = telemetry; }
                Thread.Sleep(100);
            }
            commandThread.Join(1000);
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool PeekNamedPipe(SafeHandle pipe, IntPtr buffer, uint bufferSize, IntPtr bytesRead, out uint totalBytesAvailable, IntPtr bytesLeftThisMessage);

        private void ReadCommands(StreamReader reader, VRAIDirectorPipe server)
        {
            try
            {
                while (!_stopping && server.IsConnected)
                {
                    var line = ReadLine(reader);
                    if (line == null) break;
                    lock (_commandGate) { if (_commands.Count < 32) _commands.Enqueue(line); }
                }
            }
            catch (Exception) { }
            finally { try { server.Dispose(); } catch (ObjectDisposedException) { } }
        }

        private static string ReadLine(TextReader reader)
        {
            var line = new StringBuilder();
            while (true)
            {
                var value = reader.Read();
                if (value < 0) return line.Length == 0 ? null : throw new InvalidDataException("Partial message");
                if (value == '\n') return line.ToString().TrimEnd('\r');
                if (line.Length >= 4096) throw new InvalidDataException("Message too long");
                line.Append((char)value);
            }
        }

        private static bool SameToken(string a, string b)
        {
            if (a == null || b == null) return false;
            var difference = a.Length ^ b.Length;
            for (var i = 0; i < Math.Min(a.Length, b.Length); i++) difference |= a[i] ^ b[i];
            return difference == 0;
        }

        private void OnDestroy()
        {
            _stopping = true;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            try { _server?.Dispose(); } catch (ObjectDisposedException) { }
        }
    }
    // <vraidirector-pipe> The Game Builder compiles this class on its own to patch builds made before it existed, so it
    // must only use System, System.IO, System.IO.Pipes, System.Runtime.InteropServices and Microsoft.Win32.SafeHandles.
    /// <summary>
    /// The link's end of the app's control pipe. It uses NamedPipeServerStream where that works. Unity 2020.3 and older
    /// ship a Mono library whose NamedPipeServerStream constructor only throws NotImplementedException, so a link built
    /// with those versions never opened its pipe and the app waited for it in vain (VGun, 2026-11-27). On Windows this
    /// class then makes the pipe itself with the Win32 pipe functions, with the same settings: one instance, byte mode,
    /// synchronous I/O, the default security of the user running the game, and no clients from other computers.
    /// </summary>
    public sealed class VRAIDirectorPipe : Stream
    {
        private const uint PipeAccessDuplex = 0x3, FirstPipeInstance = 0x80000, RejectRemoteClients = 0x8;
        private const int ErrorBrokenPipe = 109, ErrorNoData = 232, ErrorPipeNotConnected = 233, ErrorPipeConnected = 535;
        private readonly NamedPipeServerStream _managed;
        private readonly SafeFileHandle _handle;
        private volatile bool _connected;

        public VRAIDirectorPipe(string pipeName)
        {
            if (string.IsNullOrEmpty(pipeName)) throw new ArgumentException("Pipe name is required.", nameof(pipeName));
            try
            {
                _managed = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None);
                return;
            }
            catch (NotImplementedException) when (IsWindows) { }
            catch (PlatformNotSupportedException) when (IsWindows) { }
            _handle = CreateNamedPipe(@"\\.\pipe\" + pipeName, PipeAccessDuplex | FirstPipeInstance, RejectRemoteClients, 1, 0, 0, 0, IntPtr.Zero);
            if (_handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                _handle.Dispose();
                throw new IOException("Couldn't create the VR AI Director pipe (Windows error " + error + ").", error);
            }
        }

        /// <summary>True when this pipe was made with the Win32 functions because NamedPipeServerStream isn't implemented.</summary>
        public bool UsesWin32 => _managed == null;

        private static bool IsWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

        public SafeHandle PipeHandle => _managed != null ? (SafeHandle)_managed.SafePipeHandle : _handle;

        public bool IsConnected => _managed != null ? _managed.IsConnected : _connected;

        public void WaitForConnection()
        {
            if (_managed != null) { _managed.WaitForConnection(); return; }
            if (!ConnectNamedPipe(_handle, IntPtr.Zero))
            {
                var error = Marshal.GetLastWin32Error();
                if (error != ErrorPipeConnected) throw new IOException("Waiting for VR AI Director failed (Windows error " + error + ").", error);
            }
            _connected = true;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_managed != null) return _managed.Read(buffer, offset, count);
            CheckRange(buffer, offset, count);
            if (count == 0) return 0;
            int read;
            bool ok;
            var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try { ok = ReadFile(_handle, IntPtr.Add(pin.AddrOfPinnedObject(), offset), count, out read, IntPtr.Zero); }
            finally { pin.Free(); }
            if (!ok)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorBrokenPipe || error == ErrorPipeNotConnected) { _connected = false; return 0; }
                throw new IOException("Reading from VR AI Director failed (Windows error " + error + ").", error);
            }
            if (read == 0) _connected = false; // the app closed its end
            return read;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_managed != null) { _managed.Write(buffer, offset, count); return; }
            CheckRange(buffer, offset, count);
            var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                while (count > 0)
                {
                    int written;
                    if (!WriteFile(_handle, IntPtr.Add(pin.AddrOfPinnedObject(), offset), count, out written, IntPtr.Zero))
                    {
                        var error = Marshal.GetLastWin32Error();
                        if (error == ErrorBrokenPipe || error == ErrorNoData || error == ErrorPipeNotConnected) _connected = false;
                        throw new IOException("Writing to VR AI Director failed (Windows error " + error + ").", error);
                    }
                    offset += written;
                    count -= written;
                }
            }
            finally { pin.Free(); }
        }

        public override void Flush() { if (_managed != null) _managed.Flush(); }
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _connected = false;
                if (_managed != null) _managed.Dispose();
                if (_handle != null) _handle.Dispose();
            }
            base.Dispose(disposing);
        }

        private static void CheckRange(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (offset < 0 || count < 0 || offset > buffer.Length - count) throw new ArgumentOutOfRangeException(nameof(count));
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateNamedPipe(string name, uint openMode, uint pipeMode, uint maxInstances, uint outBufferSize, uint inBufferSize, uint defaultTimeout, IntPtr securityAttributes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ConnectNamedPipe(SafeFileHandle pipe, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle file, IntPtr buffer, int count, out int read, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(SafeFileHandle file, IntPtr buffer, int count, out int written, IntPtr overlapped);
    }
    // </vraidirector-pipe>
}
