using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Window Dialog(string title, Control body, int width = 490, int height = 0)
    {
        // The window itself is fully transparent and borderless: only the rounded card and its shadow
        // are painted, so no rectangular window edge shows around the floating dialog.
        const int shadowRoom = 22;
        var window = new Window
        {
            Title = title, Width = width + 2 * shadowRoom, MinWidth = Math.Min(380, width) + 2 * shadowRoom,
            SizeToContent = height == 0 ? SizeToContent.Height : SizeToContent.Manual,
            Height = height == 0 ? double.NaN : height + 2 * shadowRoom,
            MaxHeight = 700 + 2 * shadowRoom, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false, SystemDecorations = SystemDecorations.None, ShowInTaskbar = false,
            Background = Brushes.Transparent,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Icon = Icon,
            Content = new Border
            {
                Child = body, Margin = new Thickness(shadowRoom, shadowRoom - 6, shadowRoom, shadowRoom + 6), Padding = new Thickness(24),
                Background = Ui.ReduceTransparency ? Ui.SurfaceSolid : new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = [new GradientStop(Color.Parse("#F3F7FC"), 0), new GradientStop(Color.Parse("#F6F4FB"), .58), new GradientStop(Color.Parse("#F1F8F9"), 1)]
                },
                BorderBrush = Brushes.White, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22),
                BoxShadow = new BoxShadows(new BoxShadow { Blur = 18, OffsetY = 6, Color = Color.FromArgb(46, 35, 51, 86) })
            }
        };
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) { window.Close(); e.Handled = true; } };
        return window;
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var stack = Ui.Stack(16);
        stack.Children.Add(Ui.Subheading(title));
        stack.Children.Add(Ui.Text(message, 13));
        var window = Dialog(title, stack);
        stack.Children.Add(Ui.Button("OK", () => window.Close(), primary: true));
        await window.ShowDialog(this);
    }

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var stack = Ui.Stack(16);
        stack.Children.Add(Ui.Subheading(title));
        stack.Children.Add(Ui.Text(message, 13));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var window = Dialog(title, stack);
        row.Children.Add(Ui.Button("Cancel", () => window.Close(false)));
        row.Children.Add(Ui.Button("Continue", () => window.Close(true), primary: true));
        stack.Children.Add(row);
        return await window.ShowDialog<bool>(this);
    }

    private async Task LoginCreatorAsync()
    {
        var form = Ui.Stack(12);
        form.Children.Add(Ui.Subheading("Developer login"));
        form.Children.Add(Ui.Caption("Use your developer username and password. They are sent only to the catalog service and are not saved on this PC."));
        var username = Ui.Input("", "Username");
        var password = Ui.SecretInput("Password");
        form.Children.Add(Labeled("Username", username));
        form.Children.Add(Labeled("Password", password));
        var error = Ui.Text("", 12, false, Ui.RedBrush);
        form.Children.Add(error);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var dialog = Dialog("Developer login", form);
        row.Children.Add(Ui.Button("Cancel", () => dialog.Close()));
        var submitting = false;
        Button? login = null;
        login = Ui.Button("Log in", async () =>
        {
            if (submitting) return;
            if (string.IsNullOrWhiteSpace(username.Text) || string.IsNullOrWhiteSpace(password.Text))
            { error.Text = "Enter both username and password."; return; }
            submitting = true;
            login!.IsEnabled = false;
            try
            {
                var session = await _services.Catalog.LoginAsync(username.Text.Trim(), password.Text);
                password.Text = "";
                if (!dialog.IsVisible) { _ = _services.Catalog.LogoutAsync(session); return; } // cancelled while signing in
                _creator = session;
                dialog.Close();
                await RefreshBuildsAsync(render: false);
                if (_builds.Any(b => !b.IsFinished)) EnsureBuildPolling();
                RenderPage();
            }
            catch (Exception ex) { error.Text = ex.Message; }
            finally { submitting = false; login!.IsEnabled = true; }
        }, primary: true);
        row.Children.Add(login); form.Children.Add(row);
        password.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            login.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        };
        dialog.Opened += (_, _) => username.Focus();
        await dialog.ShowDialog(this);
    }

    private Task LogoutCreatorAsync() => RunAsync("Developer logout", async ct =>
    {
        if (_creator is null) return;
        await _services.Catalog.LogoutAsync(_creator, ct);
        _creator = null;
        _builds = [];
        _buildPoll?.Stop();
        _buildPoll = null;
    });

    private async Task AddGameAsync()
    {
        if (_creator is null) return;
        var form = Ui.Stack(11);
        form.Children.Add(Ui.Subheading("Add game"));
        form.Children.Add(Ui.Caption("Publish a versioned manifest. The server validates authorization and every field. Only mark a build Supported after real integration validation."));
        var id = Ui.Input("", "stable-id");
        var title = Ui.Input("", "Game title");
        var version = Ui.Input("", "1.0.0");
        var description = Ui.Input("", "Description");
        var archiveUrl = Ui.Input("", "https://...");
        var archiveHash = Ui.Input("", "64-character SHA-256");
        var archiveLimit = Ui.Input("2048", "Maximum size in MiB");
        var executable = Ui.Input("", "Game.exe");
        var executableHash = Ui.Input("", "64-character SHA-256");
        var adapter = Ui.Input("", "adapter-id");
        var engine = new ComboBox { ItemsSource = new[] { "unity-mono", "unity-il2cpp" }, SelectedIndex = 0, MinWidth = 160 };
        var notes = Ui.Input("", "Compatibility notes");
        var status = new ComboBox { ItemsSource = Enum.GetNames<CompatibilityStatus>(), SelectedIndex = 0, MinWidth = 160 };
        foreach (var (label, control) in new (string, Control)[]
        {
            ("Identifier", id), ("Title", title), ("Version", version), ("Description", description),
            ("Unity runtime", engine), ("Original archive HTTPS URL", archiveUrl), ("Original archive SHA-256", archiveHash),
            ("Original archive maximum MiB", archiveLimit),
            ("Executable relative path", executable), ("Executable SHA-256", executableHash),
            ("Director adapter ID", adapter),
            ("Compatibility", status), ("Compatibility notes", notes)
        }) form.Children.Add(Labeled(label, control));
        form.Children.Add(Ui.Subheading("Integration packages"));
        form.Children.Add(Ui.Caption("Add up to eight verified packages for the loader, director plugin and profile. Each package is downloaded, hash checked and placed at its declared relative destination."));
        var packageRows = new List<(TextBox Url, TextBox Hash, TextBox Destination, TextBox Limit, Border Surface)>();
        var packageList = Ui.Stack(10);
        form.Children.Add(packageList);
        Button? addPackage = null;
        addPackage = Ui.Button("＋  Add integration package", () =>
        {
            if (packageRows.Count >= 8) return;
            var url = Ui.Input("", "https://...");
            var hash = Ui.Input("", "64-character SHA-256");
            var destination = Ui.Input("", "relative destination");
            var limit = Ui.Input("512", "Maximum size in MiB");
            var fields = Ui.Stack(8);
            fields.Children.Add(Ui.Text($"Package {packageRows.Count + 1}", 13, true));
            fields.Children.Add(Labeled("Package HTTPS URL", url));
            fields.Children.Add(Labeled("Package SHA-256", hash));
            fields.Children.Add(Labeled("Relative destination", destination));
            fields.Children.Add(Labeled("Maximum MiB", limit));
            var surface = Ui.Card(fields, solid: true);
            var row = (url, hash, destination, limit, surface);
            fields.Children.Add(Ui.Button("Remove package", () =>
            {
                packageRows.Remove(row);
                packageList.Children.Remove(surface);
                if (addPackage is not null) addPackage.IsEnabled = true;
            }));
            packageRows.Add(row);
            packageList.Children.Add(surface);
            if (addPackage is not null) addPackage.IsEnabled = packageRows.Count < 8;
        });
        form.Children.Add(addPackage);
        var error = Ui.Text("", 12, false, Ui.RedBrush); form.Children.Add(error);
        var dialog = Dialog("Add game", new ScrollViewer { Content = form, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto }, 610, 660);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(Ui.Button("Cancel", () => dialog.Close()));
        var submitting = false;
        Button? publish = null;
        publish = Ui.Button("Publish game", async () =>
        {
            if (submitting) return;
            submitting = true;
            publish!.IsEnabled = false;
            try
            {
                static string Value(TextBox field) => field.Text?.Trim() ?? "";
                static long Megabytes(TextBox field) => long.TryParse(field.Text, out var n) && n > 0 && n <= 8192
                    ? checked(n * 1024 * 1024) : throw new ArgumentException("Package size limits must be 1–8192 MiB.");
                var packages = packageRows.Select(row => new PackageAsset
                {
                    Url = Value(row.Url), Sha256 = Value(row.Hash), Destination = Value(row.Destination), MaximumBytes = Megabytes(row.Limit)
                }).ToArray();
                var manifest = new GameManifest
                {
                    Id = Value(id), Title = Value(title), Version = Value(version), Description = Value(description),
                    Engine = (string?)engine.SelectedItem ?? "unity-mono",
                    GameArchive = new PackageAsset { Url = Value(archiveUrl), Sha256 = Value(archiveHash), MaximumBytes = Megabytes(archiveLimit) },
                    ExecutablePath = Value(executable), ExecutableSha256 = Value(executableHash),
                    AdapterId = Value(adapter), IntegrationPackages = packages,
                    Compatibility = Enum.Parse<CompatibilityStatus>((string?)status.SelectedItem ?? "Unverified"),
                    CompatibilityNotes = Value(notes)
                };
                ManifestValidator.ThrowIfInvalid(manifest);
                if (_creator is null || _creator.ExpiresAt <= DateTimeOffset.UtcNow)
                    throw new InvalidOperationException("Developer session expired. Log in again.");
                await _services.Catalog.AddGameAsync(manifest, _creator);
                _catalog = await _services.Catalog.GetCatalogAsync();
                dialog.Close();
                RenderPage();
            }
            catch (Exception ex) { error.Text = ex.Message; }
            finally { submitting = false; publish!.IsEnabled = true; }
        }, primary: true);
        actions.Children.Add(publish); form.Children.Add(actions);
        await dialog.ShowDialog(this);
    }
}
