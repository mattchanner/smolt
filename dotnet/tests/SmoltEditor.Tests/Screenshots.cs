using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;

namespace SmoltEditor.Tests;

internal static class Screenshots
{
    /// <summary>Saves the window as a PNG for visual review, in SMOLT_SCREENSHOT_DIR or the test folder.</summary>
    public static void SaveScreenshotForReview(this Window window, string fileName)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        WriteableBitmap? frame = window.CaptureRenderedFrame();
        if (frame == null)
            return;

        string directory = Environment.GetEnvironmentVariable("SMOLT_SCREENSHOT_DIR")
            ?? AppContext.BaseDirectory;
        using FileStream file = File.Create(Path.Combine(directory, fileName));
        frame.Save(file, PngBitmapEncoderOptions.Default);
    }
}
