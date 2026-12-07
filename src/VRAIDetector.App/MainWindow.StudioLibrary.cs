using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private async Task PickArchiveAsync()
    {
        try
        {
            var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select original game archive", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("ZIP game archives") { Patterns = ["*.zip"] }]
            });
            var path = picked.FirstOrDefault()?.TryGetLocalPath();
            if (path is not null) await PrepareGameAsync(path);
        }
        catch (Exception ex) { await ShowMessageAsync("Cannot select archive", ex.Message); }
    }

    private async Task PrepareGameAsync(string? localArchive)
    {
        if (!UiReadiness.CanPrepare(_selectedGame, developerTesting: _creator is not null)) return;
        var game = _selectedGame;
        var testing = game.Compatibility == CompatibilityStatus.Unverified;
        var source = localArchive is null ? "download from the original source" : $"use {Path.GetFileName(localArchive)}";
        var director = game.Integration == GameIntegrationKind.BuiltIn ? "VR AI Director is already built into this game" : "it will install the declared director integration";
        var warning = testing ? "\n\nThis game is Unverified. Install it to test it, then mark it Supported in Developer access if it works." : "";
        var summary = game.Integration == GameIntegrationKind.Steam
            ? $"{game.Title}\n\nThe app will find your Steam copy and add the BepInEx loader, the director plugin and a director profile to its folder. Existing game files are not replaced.{(string.IsNullOrWhiteSpace(game.CompatibilityNotes) ? "" : "\n\n" + game.CompatibilityNotes)}{warning}"
            : $"{game.Title} {game.Version}\n\nThe app will {source}, verify hashes and export to {_preferences.ExportDirectory}; {director}.{warning}";
        if (!await ConfirmAsync(testing ? "Install test build" : "Prepare game", summary)) return;
        var run = new PipelineRun(game.Title, game.Integration == GameIntegrationKind.Steam, localArchive is not null);
        _pipeline = run;
        PreparedGame? ready = null;
        await RunAsync("Prepare game", async ct =>
        {
            // A game that's already running keeps its own state; preparing another one alongside it doesn't change it.
            if (_gameSession is null) _phase = "Preparing";
            RenderPage();
            var progress = new Progress<PreparationProgress>(OnPipelineProgress);
            try
            {
                ready = await _services.Preparation.PrepareAsync(new PreparationRequest(game, _preferences.ExportDirectory, localArchive, AllowUnverifiedForTesting: testing && _creator is not null), progress, ct);
            }
            catch (OperationCanceledException) { run.Failed = "Setup was cancelled. Nothing was changed."; throw; }
            catch (Exception ex) { run.Failed = ex.Message; Notify($"Couldn't set up {game.Title}", ex.Message, error: true); throw; }
            run.Stage = PreparationStage.Complete;
            run.Finished = true;
            _prepared = await _services.Preparation.GetPreparedGamesAsync(_preferences.ExportDirectory, ct);
            if (_gameSession is null) { _selectedPrepared = ready; _phase = "Exported"; }
            Notify($"{game.Title} is ready", ready.SteamAppId is null ? "Set up with the AI director. Choose Launch to play." : "The AI director was added to your Steam copy. Choose Launch to play.");
        });
        if (ready is not null) await ShowGameReadyAsync(ready);
    }

    private async Task LaunchGameAsync(PreparedGame? game = null)
    {
        if (_gameSession is not null) { await ShowMessageAsync("A game is already running", $"Stop {_gameSession.Game.Title} in Studio before launching another game."); return; }
        if (game is not null) _selectedPrepared = game;
        if (_selectedPrepared is null) return;
        if (!await ConfirmHeadsetBeforeLaunchAsync()) return;
        await RunAsync("Launch game", async ct =>
        {
            _phase = "Launching";
            _directorHistory.Clear();
            _gameSession = await _services.Launcher.LaunchAsync(_selectedPrepared, ct);
            WatchGameProcess(_gameSession);
            _sessionRecord = new SessionRecord(Guid.NewGuid().ToString("N"), _selectedPrepared.Title, DateTimeOffset.UtcNow, null, "Launched", null, null);
            await _services.Settings.SaveSessionAsync(_sessionRecord, ct);
            QueueHistorySync();
            Navigate("studio");
            StartDirectorLink(_gameSession);
            await CaptureGameWindowAsync(_gameSession, ct);
        });
    }

    /// <summary>Captures the game's window as soon as it opens. The launch finishes here, so Go live works at once; the
    /// AI director connects separately in the background (<see cref="StartDirectorLink"/>) and only adds camera switching.
    /// Before 0.4.11 the launch waited up to 60 seconds for the director first, and Go live was refused all that time.</summary>
    private async Task CaptureGameWindowAsync(GameSession session, CancellationToken ct)
    {
        var captured = await AttachCaptureTargetAsync(session, ct, TimeSpan.FromSeconds(60));
        if (!ReferenceEquals(_gameSession, session)) return; // the game closed while its window was being looked for
        if (!captured && _telemetry is not { Connected: true }) _phase = "WaitingForCapture";
        Log.Write(captured ? LogLevel.Info : LogLevel.Error, "Capture", captured ? $"Capturing the window of {session.Game.Title}." : $"No window of {session.Game.Title} was found to capture.");
        if (!captured)
            await ShowMessageAsync("Capture window not found", "The game is still running, but its window didn't open. Keep it open (not minimized), then choose Retry connection in Studio.");
    }

    private CancellationTokenSource? _directorLinkCts;
    private Task? _directorLinkTask;

    /// <summary>How long to wait between connection attempts after one times out or fails.</summary>
    private static readonly TimeSpan DirectorRetryDelay = TimeSpan.FromSeconds(2);

    /// <summary>Connects to the game's AI director in the background and keeps trying while the game runs, so a game that
    /// starts its scripts late (VR start-up on a laptop can take minutes) still connects without the player doing anything.
    /// Nothing here blocks the player: no dialog, and Go live, Stop game and Retry connection all stay available.</summary>
    private void StartDirectorLink(GameSession session)
    {
        _directorLinkCts?.Cancel();
        var cts = new CancellationTokenSource();
        _directorLinkCts = cts;
        _directorLinkTask = DirectorLinkLoopAsync(session, cts.Token);
    }

    private async Task DirectorLinkLoopAsync(GameSession session, CancellationToken ct)
    {
        _phase = "ConnectingDirector";
        UpdateLiveText();
        Log.Info("Launch", $"{session.Game.Title} is running (process {session.ProcessId}). Waiting for its AI director…");
        string? lastProblem = null;
        var told = false;
        while (!ct.IsCancellationRequested && ReferenceEquals(_gameSession?.Game, session.Game))
        {
            try
            {
                await _services.Director.ConnectAsync(session, ct);
                Log.Info("AI director", "Connected to the game.");
                if (told) Notify($"{session.Game.Title}'s AI director connected", "The app can switch the game's cameras now.");
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
            {
                if (ct.IsCancellationRequested || !ReferenceEquals(_gameSession?.Game, session.Game)) return;
                // The same failure every minute would flood the log; it's written once, and again only if it changes.
                if (ex.Message != lastProblem) Log.Error("AI director", $"Didn't connect: {ex.Message} ({ex.GetType().Name}). Still trying in the background.");
                lastProblem = ex.Message;
                if (!_streaming && !_recording) _phase = "DirectorUnavailable";
                UpdateLiveText();
                RenderNavigation();
                if (!told)
                {
                    told = true;
                    Notify($"{session.Game.Title}'s AI director hasn't connected yet",
                        "You can go live now: the game's window is captured either way. The app keeps trying to connect, and camera switching starts when it does. " +
                        "If it never connects, send the developer the game's Player.log (in %USERPROFILE%\\AppData\\LocalLow, in the folder named after the game's company and title).", error: true);
                }
            }
            try { await Task.Delay(DirectorRetryDelay, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Stops the background connection attempts and waits for them to end, so a disconnect that follows can't
    /// race a connection that is still being made.</summary>
    private async Task StopDirectorLinkAsync()
    {
        var cts = _directorLinkCts;
        var task = _directorLinkTask;
        _directorLinkCts = null;
        _directorLinkTask = null;
        if (cts is null) return;
        cts.Cancel();
        try { if (task is not null) await task.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (Exception) { /* a loop that ended with an error has still ended */ }
        cts.Dispose();
    }

    /// <summary>Starts connecting to the AI director again and, if there's no picture, looks for the game's window again.</summary>
    private async Task RetryConnectionAsync()
    {
        if (_gameSession is not { } session) return;
        await StopDirectorLinkAsync();
        try { await _services.Director.DisconnectAsync(); }
        catch (Exception ex) { Log.Warning("AI director", "Disconnect before retrying failed: " + ex.Message); }
        if (!ReferenceEquals(_gameSession, session)) return;
        StartDirectorLink(session);
        if (_mediaStats?.PreviewReady != true)
            await RunAsync("Retry connection", ct => CaptureGameWindowAsync(session, ct));
        else RenderPage();
    }

    private async Task<bool> AttachCaptureTargetAsync(GameSession session, CancellationToken ct, TimeSpan wait)
    {
        var executableName = Path.GetFileName(session.Game.ExecutablePath);
        var deadline = DateTimeOffset.UtcNow + wait;
        while (true)
        {
            if (!ReferenceEquals(_gameSession, session)) return false; // the game closed: nothing left to capture
            _targets = await Task.Run(() => _services.Media.GetCaptureTargetsAsync(ct), ct);
            var candidates = UiReadiness.CaptureCandidates(_targets, session.ProcessId, executableName);
            if (DateTimeOffset.UtcNow >= deadline || candidates.Length > 0)
                Log.Info("Capture", $"{_targets.Count} windows found, {candidates.Length} belong to {executableName}{(candidates.Length > 0 ? ": " + string.Join(", ", candidates.Select(c => c.Title)) : "")}.");
            if (candidates.Length == 1)
            {
                // Written before the native call, so if the video engine crashes here the log says where.
                Log.Info("Capture", $"Starting window capture of \"{candidates[0].Title}\"…");
                await _services.Media.SetCaptureTargetAsync(candidates[0], ct);
                return true;
            }
            if (candidates.Length > 1)
            {
                var selected = await ChooseCaptureTargetAsync(candidates);
                if (selected is null) return false;
                Log.Info("Capture", $"Starting window capture of \"{selected.Title}\"…");
                await _services.Media.SetCaptureTargetAsync(selected, ct);
                return true;
            }
            if (DateTimeOffset.UtcNow >= deadline) return false;
            await Task.Delay(300, ct);
        }
    }

    private async Task<CaptureTarget?> ChooseCaptureTargetAsync(CaptureTarget[] matches)
    {
        var body = Ui.Stack(14);
        body.Children.Add(Ui.Subheading("Choose game window"));
        body.Children.Add(Ui.Caption("Several windows belong to the launched game. Select the window you want to capture."));
        var picker = new ComboBox
        {
            ItemsSource = matches.Select(t => t.Title).ToArray(), SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        body.Children.Add(Labeled("Window", picker));
        var dialog = Dialog("Choose game window", body);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(Ui.Button("Cancel", () => dialog.Close(null)));
        actions.Children.Add(Ui.Button("Use this window", () => dialog.Close(matches[picker.SelectedIndex < 0 ? 0 : picker.SelectedIndex]), primary: true));
        body.Children.Add(actions);
        return await dialog.ShowDialog<CaptureTarget?>(this);
    }

    private async Task StopGameAsync()
    {
        if (_gameSession is null) return;
        if (!await ConfirmAsync("Stop game", "Stop the launched game and disconnect the director? Active recording or streaming will also stop.")) return;
        await RunAsync("Stop game", async ct =>
        {
            _phase = "Stopping";
            Exception? firstError = null;
            if (_streaming)
                try { await _services.Media.StopStreamingAsync(ct); _streaming = false; }
                catch (Exception ex) { firstError ??= ex; }
            if (_recording)
                try { await _services.Media.StopRecordingAsync(ct); _recording = false; }
                catch (Exception ex) { firstError ??= ex; }
            await StopDirectorLinkAsync();
            try { await _services.Director.DisconnectAsync(ct); }
            catch (Exception ex) { firstError ??= ex; }
            await KillGameProcessAsync(ct);
            _gameSession = null; _telemetry = null; _phase = "Idle";
            await FinishSessionAsync(firstError is null ? "Stopped" : "Failed", firstError?.Message, ct);
            if (firstError is not null) throw new InvalidOperationException("The game closed, but one output or director cleanup step failed.", firstError);
        });
    }

    private async Task SendDirectorAsync(DirectorCommand command)
    {
        var sent = await RunAsync("Director command", async ct =>
        {
            await _services.Director.SendAsync(command, ct);
            if (command.Kind == DirectorCommandKind.Automatic) _autoDirector = true;
            if (command.Kind == DirectorCommandKind.LockShot) _autoDirector = false;
            if (command.Kind == DirectorCommandKind.SetStyle && command.Value is not null) _requestedStyle = command.Value;
        }, refreshPage: false);
        // Whether the command was sent, failed or had to wait, the switch and style box show what the director really does.
        if (_studioAutoToggle is not null && _studioAutoToggle.IsChecked != _autoDirector) _studioAutoToggle.IsChecked = _autoDirector;
        if (_page == "director" || !sent && _page == "studio") RenderPage();
    }

    private async Task OpenFolderAsync(string folder)
    {
        if (!Directory.Exists(folder)) { await ShowMessageAsync("Export folder missing", "The exported folder no longer exists. Prepare the game again."); return; }
        try { Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true }); }
        catch (Exception ex) { await ShowMessageAsync("Could not open export", ex.Message); }
    }

    /// <summary>The launched game's process. Kept so the app notices when the player quits the game, and so Stop game
    /// only ever stops this process, never another one that later gets the same process ID.</summary>
    private Process? _gameProcess;

    private void WatchGameProcess(GameSession session)
    {
        _gameProcess?.Dispose();
        _gameProcess = null;
        try
        {
            var process = Process.GetProcessById(session.ProcessId);
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => Dispatcher.UIThread.Post(() => _ = OnGameExitedAsync(session, process));
            _gameProcess = process;
            if (process.HasExited) Dispatcher.UIThread.Post(() => _ = OnGameExitedAsync(session, process));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Warning("Launch", $"Couldn't watch the game process {session.ProcessId}: {ex.Message}");
        }
    }

    /// <summary>The player quit the game (or it crashed). A game that restarts itself (for example through Steam) is
    /// followed to its new process instead of ending the session.</summary>
    private async Task OnGameExitedAsync(GameSession session, Process exited)
    {
        if (_shutdownStarted || !ReferenceEquals(_gameSession, session) || !ReferenceEquals(_gameProcess, exited)) return;
        var name = Path.GetFileNameWithoutExtension(session.Game.ExecutablePath);
        var restarted = Process.GetProcessesByName(name).FirstOrDefault(p => p.Id != session.ProcessId);
        if (restarted is not null)
        {
            Log.Info("Launch", $"{session.Game.Title} restarted itself (process {restarted.Id}); following it.");
            _gameSession = session with { ProcessId = restarted.Id };
            restarted.Dispose();
            WatchGameProcess(_gameSession);
            return;
        }
        Log.Info("Launch", $"{session.Game.Title} closed.");
        await StopDirectorLinkAsync();
        try { await _services.Director.DisconnectAsync(); } catch (Exception ex) { Log.Warning("AI director", "Disconnect after the game closed failed: " + ex.Message); }
        _gameProcess?.Dispose();
        _gameProcess = null;
        _gameSession = null; _telemetry = null; _phase = "Idle";
        try { await FinishSessionAsync("Ended", null, CancellationToken.None); }
        catch (Exception ex) { Log.Warning("Sessions", "Couldn't save the finished session: " + ex.Message); }
        Notify($"{session.Game.Title} closed", _streaming ? "The stream is still live with no game picture. End it in Studio." : "The session is saved in Sessions.", _streaming);
        RenderNavigation();
        RenderPage();
    }

    /// <summary>Stops the launched game: only the process this app started (or followed), never a process that merely
    /// reuses its ID.</summary>
    private async Task KillGameProcessAsync(CancellationToken ct)
    {
        var process = _gameProcess;
        _gameProcess = null;
        if (process is null) return;
        try
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(ct); }
        }
        catch (InvalidOperationException) { /* already exited */ }
        finally { process.Dispose(); }
    }

    private async Task FinishSessionAsync(string status, string? error, CancellationToken ct)
    {
        if (_sessionRecord is null) return;
        _sessionRecord = _sessionRecord with
        {
            EndedAt = DateTimeOffset.UtcNow, Status = status, Error = error, RecordingPath = _recordingPath
        };
        await _services.Settings.SaveSessionAsync(_sessionRecord, ct);
        _sessions = await _services.Settings.GetSessionsAsync(ct);
        QueueHistorySync();
        _sessionRecord = null;
    }
}
