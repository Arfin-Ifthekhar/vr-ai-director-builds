using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VRAIDetector.Core;

namespace VRAIDetector.App;

/// <summary>Sign in with Google: the account card, the browser sign-in dialog and session history sync.</summary>
public sealed partial class MainWindow
{
    private PlayerAccount? _player;
    private bool? _accountAvailable;
    private bool _syncingHistory;
    private string? _historySyncError;
    private Button? _avatar;

    private IAccountService? Account => _services.Account;

    /// <summary>False while the saved sign-in is still being restored at start-up.</summary>
    private bool _accountRestored;

    private async Task InitializeAccountAsync()
    {
        if (Account is null) { _accountRestored = true; return; }
        try { _player = await Account.RestoreAsync(); }
        catch (Exception ex) { _serviceErrors["Account"] = ex.Message; }
        finally { _accountRestored = true; }
        UpdateAvatar();
        if (_player is null) _accountAvailable = await Account.IsAvailableAsync();
        else await SyncHistoryAsync();
        if (_page is "sessions" or "studio") RenderPage();
    }

    /// <summary>Uploads new sessions and adds sessions from the player's other PCs. Runs quietly in the background.</summary>
    private async Task SyncHistoryAsync()
    {
        if (Account is null || _player is null) return;
        // A sync asked for while one runs is run once more afterwards, so the last saved session is never left behind.
        if (_syncingHistory) { _historySyncAgain = true; return; }
        _syncingHistory = true;
        try
        {
            do
            {
                _historySyncAgain = false;
                await Account.SyncSessionsAsync();
            } while (_historySyncAgain && _player is not null);
            _sessions = await _services.Settings.GetSessionsAsync();
            _historySyncError = null;
            _serviceErrors.Remove("Account");
        }
        catch (UnauthorizedAccessException)
        {
            _player = null;
            _historySyncError = "Your Google sign-in has expired. Sign in again to keep syncing your history.";
            UpdateAvatar();
        }
        catch (Exception ex)
        {
            // Every failure is shown on Sessions and kept in the log; nothing is lost in a fire-and-forget task.
            _historySyncError = "History couldn't sync: " + ex.Message;
            Log.Warning("Account", _historySyncError);
        }
        finally { _syncingHistory = false; _historySyncAgain = false; }
        if (_page == "sessions") RenderPage();
    }

    private bool _historySyncAgain;

    private void QueueHistorySync() => _ = SyncHistoryAsync();

    private async Task SignInWithGoogleAsync()
    {
        if (Account is null) { await ShowMessageAsync("Sign-in unavailable", "This copy of VR AI Director has no account service."); return; }
        if (!OperatingSystem.IsWindows())
        {
            await ShowMessageAsync("Windows PC required", "Signing in is available in VR AI Director on Windows, where your sign-in is stored protected for your Windows account.");
            return;
        }
        using var cancel = new CancellationTokenSource();
        var body = Ui.Stack(14);
        body.Children.Add(Ui.Subheading("Sign in with Google"));
        body.Children.Add(Ui.Text("Continue in your browser", 15, true));
        body.Children.Add(Ui.Caption("Google's sign-in page is open in your browser. Choose your Google account there, then come back to VR AI Director."));
        body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4, MinHeight = 4 });
        body.Children.Add(Ui.Caption("VR AI Director receives only your name and email address from Google. Your Google password is never shared with the app."));
        var dialog = Dialog("Sign in with Google", body, 470);
        var cancelButton = Ui.Button("Cancel", () => { cancel.Cancel(); dialog.Close(); });
        cancelButton.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(cancelButton);
        dialog.Closed += (_, _) => { if (!cancel.IsCancellationRequested) cancel.Cancel(); };

        Exception? failure = null;
        var signIn = Task.Run(async () =>
        {
            try { return await Account.SignInWithGoogleAsync(cancel.Token); }
            catch (Exception ex) { failure = ex; return null; }
        });
        _ = signIn.ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (dialog.IsVisible) dialog.Close(); }), TaskScheduler.Default);
        await dialog.ShowDialog(this);
        var player = await signIn;
        if (player is null)
        {
            if (failure is not null and not OperationCanceledException) await ShowMessageAsync("Couldn't sign in", failure.Message);
            return;
        }
        _player = player;
        _accountAvailable = true;
        _historySyncError = null;
        UpdateAvatar();
        RenderPage();
        await SyncHistoryAsync();
        await ShowMessageAsync("Signed in", $"Signed in as {DisplayName(player)}.\n\nYour session history is saved to your account, so it's there on any PC where you sign in.");
    }

    private async Task SignOutAsync()
    {
        if (Account is null || _player is null) return;
        await RunAsync("Sign out", async ct =>
        {
            await Account.SignOutAsync(ct);
            _player = null;
            _historySyncError = null;
            UpdateAvatar();
        });
    }

    private async Task DeleteAccountAsync()
    {
        if (Account is null || _player is null) return;
        if (!await ConfirmAsync("Delete account and history",
            $"Delete the VR AI Director account for {DisplayName(_player)}?\n\nYour saved session history is removed from the server for every PC. Sessions on this PC stay in Sessions until you delete them. This can't be undone.")) return;
        var deleted = await RunAsync("Delete account", async ct =>
        {
            await Account.DeleteAccountAsync(ct);
            _player = null;
            _historySyncError = null;
            UpdateAvatar();
        });
        if (deleted) await ShowMessageAsync("Account deleted", "Your account and its saved history were deleted from the VR AI Director server.");
    }

    private static string DisplayName(PlayerAccount player) =>
        !string.IsNullOrWhiteSpace(player.Name) ? player.Name : !string.IsNullOrWhiteSpace(player.Email) ? player.Email : "your Google account";

    private static string Initial(PlayerAccount player)
    {
        var source = !string.IsNullOrWhiteSpace(player.Name) ? player.Name : player.Email;
        var first = source.Trim().FirstOrDefault(char.IsLetterOrDigit);
        return first == default ? "?" : char.ToUpperInvariant(first).ToString();
    }

    private void UpdateAvatar()
    {
        if (_avatar is null) return;
        if (_player is null)
        {
            _avatar.Content = Ui.Icon("profile", Ui.InkBrush, 17);
            _avatar.Background = new SolidColorBrush(Color.Parse("#D7E3F2"));
            ToolTip.SetTip(_avatar, "Account · not signed in");
            AutomationProperties.SetName(_avatar, "Account");
            return;
        }
        _avatar.Content = new TextBlock { Text = Initial(_player), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _avatar.Background = new SolidColorBrush(Color.Parse("#426CE9"));
        ToolTip.SetTip(_avatar, $"Account · {DisplayName(_player)}");
        AutomationProperties.SetName(_avatar, $"Account, signed in as {DisplayName(_player)}");
    }

    /// <summary>The Google account card used in the Account dialog and in Settings.</summary>
    private Control GoogleAccountCard(Action? beforeAction = null)
    {
        var card = Ui.Stack(8);
        card.Children.Add(Ui.Text("Google account", 13, true));
        if (_player is { } player)
        {
            var who = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            who.Children.Add(new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = new SolidColorBrush(Color.Parse("#426CE9")),
                Child = new TextBlock { Text = Initial(player), Foreground = Brushes.White, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
            var names = Ui.Stack(1);
            names.Children.Add(Ui.Text(DisplayName(player), 13, true));
            if (!string.IsNullOrWhiteSpace(player.Email) && player.Email != DisplayName(player)) names.Children.Add(Ui.Caption(player.Email));
            who.Children.Add(names);
            card.Children.Add(who);
            card.Children.Add(Ui.Caption(SyncStatusText()));
            if (_historySyncError is not null) card.Children.Add(Ui.Text(_historySyncError, 12, false, Ui.RedBrush));
            var buttons = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
            buttons.Children.Add(Ui.Button("Sync now", () => { beforeAction?.Invoke(); _ = SyncNowAsync(); }));
            buttons.Children.Add(Ui.Button("Sign out", () => { beforeAction?.Invoke(); _ = SignOutAsync(); }));
            buttons.Children.Add(Ui.Button("Delete account…", () => { beforeAction?.Invoke(); _ = DeleteAccountAsync(); }, danger: true));
            card.Children.Add(buttons);
        }
        else
        {
            card.Children.Add(Ui.Caption("Sign in to save your session history to your Google account and see it on any PC."));
            if (_historySyncError is not null) card.Children.Add(Ui.Text(_historySyncError, 12, false, Ui.RedBrush));
            if (_accountAvailable == false) card.Children.Add(Ui.Caption("Google sign-in isn't available right now. The server may not have it set up yet, or this PC is offline."));
            var signIn = Ui.Button("Sign in with Google", () => { beforeAction?.Invoke(); _ = SignInWithGoogleAsync(); }, primary: true);
            signIn.HorizontalAlignment = HorizontalAlignment.Left;
            card.Children.Add(signIn);
        }
        var privacy = Ui.Button("Privacy ↗", () => OpenInBrowser(PrivacyUrl()));
        privacy.HorizontalAlignment = HorizontalAlignment.Left;
        card.Children.Add(privacy);
        return card;
    }

    private async Task SyncNowAsync()
    {
        await SyncHistoryAsync();
        if (_historySyncError is not null) await ShowMessageAsync("History sync", _historySyncError);
    }

    private string SyncStatusText() => _syncingHistory ? "Syncing your session history…"
        : Account?.LastSyncedAt is { } synced ? $"Session history synced {synced.ToLocalTime():g}" : "Session history syncs automatically.";

    private string PrivacyUrl()
    {
        var server = string.IsNullOrWhiteSpace(_preferences.CatalogUrl) ? "https://download.vr-ai-director.workers.dev" : _preferences.CatalogUrl.TrimEnd('/');
        return server + "/privacy";
    }

    /// <summary>One line above the Sessions list: where the history is saved, with the matching action.</summary>
    private Control HistorySyncStrip()
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        Ui.Place(row, Ui.Icon("profile", Ui.MutedBrush, 17), 0);
        var text = Ui.Stack(2);
        if (_player is { } player)
        {
            text.Children.Add(Ui.Text($"Saved to {(!string.IsNullOrWhiteSpace(player.Email) ? player.Email : DisplayName(player))}", 13, true));
            text.Children.Add(Ui.Caption(_historySyncError ?? SyncStatusText()));
            Ui.Place(row, Ui.Button("Sync now", () => _ = SyncNowAsync()), 2);
        }
        else
        {
            text.Children.Add(Ui.Text("Saved on this PC only", 13, true));
            text.Children.Add(Ui.Caption(_historySyncError ?? "Sign in with Google to keep your session history on every PC."));
            Ui.Place(row, Ui.Button("Sign in with Google", () => _ = SignInWithGoogleAsync(), primary: true), 2);
        }
        Ui.Place(row, text, 1);
        row.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Card(row, new Thickness(14, 12), solid: _preferences.ReduceTransparency);
    }
}
