using Avalonia;
using Avalonia.Headless;
using LoxEditor.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace LoxEditor.Tests;

public static class TestApp
{
    // Real Skia rendering (not headless drawing) so windows can be captured as images.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
}
