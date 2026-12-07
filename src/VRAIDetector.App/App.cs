using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;
using VRAIDetector.Services;

namespace VRAIDetector.App;

public sealed class App : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
        // Disabled buttons keep their pearl surface and fade, instead of Fluent's flat grey fill.
        Styles.Add(new Style(x => x.OfType<Avalonia.Controls.Button>().Class(":disabled"))
        {
            Setters = { new Setter(Avalonia.Visual.OpacityProperty, 0.5) }
        });
        Styles.Add(new Style(x => x.OfType<Avalonia.Controls.Button>().Class(":disabled").Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters =
            {
                new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(153, 255, 255, 255))),
                new Setter(Avalonia.Controls.Presenters.ContentPresenter.BorderBrushProperty, new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#D8E1EB")))
            }
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = AppBootstrap.Create();
            // Crashes and errors nobody waited for still reach Settings → Log history.
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                services.Log.Error("App", "Crashed: " + (e.ExceptionObject as Exception)?.ToString());
            TaskScheduler.UnobservedTaskException += (_, e) =>
                services.Log.Error("App", "Background task failed: " + e.Exception.GetBaseException().Message);
            var window = new MainWindow(services);
            desktop.MainWindow = window;
            // An error in drawing the UI used to close the app (Windows refusing the preview's child window did, every
            // time a game launched). It is logged and the app carries on, unless errors repeat in a tight loop.
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                try { e.Handled = window.RecoverFromUiError(e.Exception); }
                catch { /* the crash handler above records it */ }
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
