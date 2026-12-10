using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace VRAIDetector.App;

/// <summary>Keeps Windows and its display awake while a game, stream or recording is running.
///
/// The player is in the headset and never touches the PC's keyboard or mouse, so after Windows' idle time (a few
/// minutes on a laptop) Windows turned the display off, locked, or put the PC to sleep. The game's desktop window then
/// stopped presenting frames and Quest Link lost the PC, and the headset went black a few minutes into every session.
/// Each tick tells Windows the system and display are in use, which restarts its idle timers. Nothing is held between
/// ticks, so when the session ends (or the app stops or crashes) Windows' normal power settings apply again within one
/// interval.</summary>
public sealed partial class MainWindow
{
    /// <summary>Well under the shortest idle time Windows offers (1 minute).</summary>
    private static readonly TimeSpan KeepAwakeInterval = TimeSpan.FromSeconds(20);
    private DispatcherTimer? _keepAwakeTimer;
    private bool _keepingAwake;

    private void StartKeepAwake()
    {
        if (_keepAwakeTimer is not null || !OperatingSystem.IsWindows()) return;
        _keepAwakeTimer = new DispatcherTimer { Interval = KeepAwakeInterval };
        _keepAwakeTimer.Tick += (_, _) => KeepAwakeTick();
        _keepAwakeTimer.Start();
    }

    private void KeepAwakeTick()
    {
        var needed = !_shutdownStarted && (_gameSession is not null || _streaming || _recording);
        if (needed != _keepingAwake)
        {
            _keepingAwake = needed;
            Log.Info("Power", needed
                ? "Keeping this PC and its display awake while the game, stream or recording runs."
                : "Windows power settings apply again.");
        }
        if (!needed) return;
        if (SetThreadExecutionState(EsSystemRequired | EsDisplayRequired) == 0)
            Log.Warning("Power", "Windows refused the keep-awake request (error " + Marshal.GetLastWin32Error() + ").");
    }

    private const uint EsSystemRequired = 0x00000001, EsDisplayRequired = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint flags);
}
