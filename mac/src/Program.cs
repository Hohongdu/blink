// 깜빡이 macOS 판 시작점
//   Mac 에서는 실제 장치(MacBackend), 그 밖의 곳이나 --demo 를 주면 가짜 장치(DemoBackend)로 화면만 띄운다.
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Kkambbagi.Core;
using Kkambbagi.Platform;
using Kkambbagi.Platform.Mac;
using Kkambbagi.Ui;

namespace Kkambbagi;

static class Program
{
    public static string[] Args = Array.Empty<string>();

    [STAThread]
    public static void Main(string[] args)
    {
        Args = args;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

    public static IDeviceBackend CreateBackend() =>
        OperatingSystem.IsMacOS() && !Args.Contains("--demo") ? new MacBackend() : new DemoBackend();
}

sealed class App : Application
{
    public App() { Name = "깜빡이"; }   // Mac 메뉴 막대에 보이는 이름

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(Program.CreateBackend());
        base.OnFrameworkInitializationCompleted();
    }
}
