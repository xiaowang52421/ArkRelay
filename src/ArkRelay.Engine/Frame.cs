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

    public static Frame Inspect(Bitmap image, GameScreen screen, BattleReader battle, string? next)
    {
        var frame = Preview(image, screen);
        Frame Report(bool ready, string hint) =>
            frame with { Observation = frame.Observation with { Ready = ready, Hint = hint } };
        if (screen.Page == Page.Result)
        {
            try
            {
                var drop = battle.ReadResult(screen, screen.Code!);
                return Report(false, battle.Summary(drop) + "。单张预览不会写入库存。");
            }
            catch (InvalidDataException error) { return Report(false, error.Message); }
        }
        if (screen.Page != Page.Stage) return frame;
        Entry entry;
        try { entry = battle.Check(screen, screen.Code!); }
        catch (InvalidDataException error) { return Report(false, error.Message); }

        string state = entry.Enabled ? "已开启" : "未开启，执行时会尝试打开";
        string info = $"当前理智 {entry.Sanity}，单局消耗 {entry.Cost}。代理 ×1 {state}。";
        if (entry.Sanity < entry.Cost) return Report(false, info + "理智不足，暂时无法开打。");
        if (next == null) return Report(false, info + "今日计划没有可执行的作战。");
        if (entry.Stage != next) return Report(false, info + $"计划第一关为 {next}，请切换到该关。");
        return Report(true, info + "与今日计划一致，可直接从此页开始托管。");
    }
}
