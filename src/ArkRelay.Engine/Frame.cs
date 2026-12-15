using System.Drawing.Imaging;

namespace ArkRelay.Engine;

internal sealed record Match(string Name, double Score, int X, int Y, int Width, int Height);
internal sealed record Observation(string Scene, int Width, int Height, bool Ready, string Hint, Match[] Evidence);
internal sealed record Frame(Observation Observation, string Jpeg)
{
    public static Frame Preview(Bitmap capture, GameScreen screen)
    {
        var evidence = screen.Anchors.Select(l =>
            new Match(l.Value, l.Score, l.Box.X, l.Box.Y, l.Box.Width, l.Box.Height)).ToArray();
        var report = new Observation(screen.Title, capture.Width, capture.Height, screen.Entry, screen.Hint, evidence);
        using var view = Raster.Resize(capture, 896, 504);
        using var bytes = new MemoryStream();
        view.Save(bytes, ImageFormat.Jpeg);
        return new(report, Convert.ToBase64String(bytes.GetBuffer(), 0, (int)bytes.Length));
    }

    public static Frame Inspect(string path)
    {
        using var file = File.OpenRead(path);
        using var capture = Screens.Decode(file);
        using var reader = new ScreenText();
        return Preview(capture, GameScreen.Read(capture, reader, CancellationToken.None));
    }
}
