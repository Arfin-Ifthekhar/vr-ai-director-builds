using Avalonia;

namespace VRAIDetector.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // The headset check runs in a short-lived copy of the app, so the VR runtime's DLL never loads into the app itself.
        if (args.Length == 2 && args[0] == VRAIDetector.GameIntegration.OpenXrProbe.Argument)
        {
            Console.Out.WriteLine(VRAIDetector.GameIntegration.OpenXrProbe.Run(args[1]).Serialize());
            Console.Out.Flush();
            return;
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .LogToTrace();
}
