#if AUTODIRECTOR_LINK
using System.IO.Pipes;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Capstone.AutoDirector;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

/// <summary>Runs the real VRAIDirectorLink.cs from the AutoDirector package (the file First Hand, North Star and VGun
/// build in) inside a simulated Unity scene, and drives it with the app's real DirectorPipeClient: the same handshake,
/// telemetry and commands as a launched game on Windows, minus the GPU.</summary>
[Collection("Simulated Unity")]
public sealed class AutoDirectorLinkSimulationTests
{
    private sealed class Game : IDisposable
    {
        public readonly string Pipe = "vraid-sim-" + Guid.NewGuid().ToString("N");
        public readonly string Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        public readonly AutoDirectorController Director;
        public readonly ProgramOutput Output;
        public readonly MonoBehaviour Link;
        private readonly CancellationTokenSource _stop = new();
        private readonly Thread _frames;

        public Game()
        {
            SimulatedWorld.Objects.Clear();
            Environment.SetEnvironmentVariable("VRAIDETECTOR_PIPE", Pipe);
            Environment.SetEnvironmentVariable("VRAIDETECTOR_TOKEN", Token);
            Environment.SetEnvironmentVariable("VRAIDETECTOR_ADAPTER", "firsthand");
            // The scene as AutoDirector sets it up: a director, its camera rig and the program output on display 2.
            Director = new GameObject("AutoDirector").AddComponent<AutoDirectorController>();
            var rig = new GameObject("CameraRig").AddComponent<CameraRig>();
            Director.rig = rig;
            Output = rig.gameObject.AddComponent<ProgramOutput>();
            Output.rig = rig;
            // Unity runs the link's [RuntimeInitializeOnLoadMethod] before the first scene loads, then loads the scene.
            typeof(VRAIDirectorLink).GetMethod("Bootstrap", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
            Link = SimulatedWorld.Objects.OfType<VRAIDirectorLink>().Single();
            SceneManager.LoadScene("Arena");
            Director.Start();
            var update = typeof(VRAIDirectorLink).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!;
            // The game's main thread: about 60 frames a second.
            _frames = new Thread(() =>
            {
                while (!_stop.IsCancellationRequested)
                {
                    Time.unscaledTime += Time.unscaledDeltaTime;
                    update.Invoke(Link, null);
                    Thread.Sleep(16);
                }
            }) { IsBackground = true };
            _frames.Start();
        }

        public void Dispose()
        {
            _stop.Cancel();
            _frames.Join(2000);
            typeof(VRAIDirectorLink).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Link, null);
            foreach (var name in new[] { "VRAIDETECTOR_PIPE", "VRAIDETECTOR_TOKEN", "VRAIDETECTOR_ADAPTER" }) Environment.SetEnvironmentVariable(name, null);
        }
    }

    private static GameSession Session(Game game) =>
        new(Environment.ProcessId, game.Pipe, game.Token, new PreparedGame("firsthand", "First Hand", Path.GetTempPath(), Path.Combine(Path.GetTempPath(), "FirstHand.exe"), "firsthand", DateTimeOffset.UtcNow));

    private static async Task<DirectorTelemetry> WaitFor(List<DirectorTelemetry> seen, Func<DirectorTelemetry, bool> condition, string what)
    {
        for (var i = 0; i < 300; i++)
        {
            lock (seen) if (seen.LastOrDefault(condition) is { } match) return match;
            await Task.Delay(20);
        }
        lock (seen) throw new TimeoutException($"No telemetry with {what}. Last: {seen.LastOrDefault()}");
    }

    [Fact]
    public async Task The_app_controls_the_real_AutoDirector_link_through_its_pipe()
    {
        using var game = new Game();
        // Launched by the app, the program camera moves to the game's main window so it can be captured.
        Assert.Equal(0, game.Output.targetDisplay);
        Assert.True(Application.runInBackground);

        await using var client = new DirectorPipeClient();
        var seen = new List<DirectorTelemetry>();
        client.TelemetryChanged += (_, t) => { lock (seen) seen.Add(t); };
        await client.ConnectAsync(Session(game));

        var ready = await WaitFor(seen, t => t.Ready, "Ready");
        Assert.True(ready.Connected);
        Assert.Equal("Arena", ready.Scene);
        Assert.Equal("Wide", ready.Shot);
        Assert.Equal("Balanced", ready.Style);
        Assert.Equal((1280, 720), (ready.Width, ready.Height));
        Assert.Equal("Simulated AutoDirector Game", ready.ProgramWindowTitle);
        Assert.InRange(ready.ProgramFps, 1, 30.0001);

        // Lock a camera from the AI director page: the game cuts to it and reports manual control.
        await client.SendAsync(new DirectorCommand(DirectorCommandKind.LockShot, "Orbit"));
        var locked = await WaitFor(seen, t => t.Shot == "Orbit", "Shot Orbit");
        Assert.Equal("Manual camera", locked.Warning);
        Assert.False(game.Director.AutoMode);

        // Styles change AutoDirector's anti-flicker timing on the controller and its switcher.
        await client.SendAsync(new DirectorCommand(DirectorCommandKind.SetStyle, "Action"));
        await WaitFor(seen, t => t.Style == "Action", "Style Action");
        Assert.Equal(1.5f, game.Director.minShotSeconds);
        Assert.Equal(1.5f, game.Director.Switcher!.MinShotSeconds);
        await client.SendAsync(new DirectorCommand(DirectorCommandKind.SetSmoothing, Number: 2));
        await client.SendAsync(new DirectorCommand(DirectorCommandKind.SetMinimumShotSeconds, Number: 6));
        for (var i = 0; i < 100 && game.Director.minShotSeconds != 6f; i++) await Task.Delay(20);
        Assert.Equal(2f, game.Director.smoothingSeconds);
        Assert.Equal(6f, game.Director.Switcher.MinShotSeconds);

        // Safe view cuts to the wide shot; Automatic hands control back to the director.
        await client.SendAsync(new DirectorCommand(DirectorCommandKind.SafeView));
        await WaitFor(seen, t => t.Shot == "Wide", "Shot Wide");
        await client.SendAsync(new DirectorCommand(DirectorCommandKind.Automatic));
        var automatic = await WaitFor(seen, t => t.Shot == "Follow" && t.Warning == "", "automatic control");
        Assert.True(game.Director.AutoMode);
        Assert.True(automatic.Ready);
        lock (UnityEngine.Debug.Warnings) Assert.Empty(UnityEngine.Debug.Warnings.Where(w => w.Contains("reconnecting")));
    }

    [Fact]
    public async Task The_link_refuses_a_connection_with_the_wrong_session_token()
    {
        using var game = new Game();
        await using var pipe = new NamedPipeClientStream(".", game.Pipe, PipeDirection.InOut);
        await pipe.ConnectAsync(5000);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, true);
        await writer.WriteLineAsync("{\"type\":\"hello\",\"token\":\"" + new string('0', 64) + "\"}");
        Assert.Equal("{\"type\":\"hello_ack\",\"accepted\":false}", await reader.ReadLineAsync());
        // Nothing from a rejected client reaches the director.
        Assert.True(game.Director.AutoMode);
    }

    [Fact]
    public void Started_on_its_own_the_game_is_untouched()
    {
        SimulatedWorld.Objects.Clear();
        Environment.SetEnvironmentVariable("VRAIDETECTOR_PIPE", null);
        typeof(VRAIDirectorLink).GetMethod("Bootstrap", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
        Assert.Empty(SimulatedWorld.Objects.OfType<VRAIDirectorLink>());
    }
}
#endif
