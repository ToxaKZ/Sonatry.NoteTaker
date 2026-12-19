using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Sonatry.NoteTaker.Tests.EditorTestAppBuilder))]

namespace Sonatry.NoteTaker.Tests;

public static class EditorTestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>().WithInterFont().UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
