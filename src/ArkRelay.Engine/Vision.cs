using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ArkRelay.Engine;

internal sealed record Match(string Name, double Score, int X, int Y, int Width, int Height);
internal sealed record Observation(string Scene, int Width, int Height, bool Ready, string Hint, Match[] Evidence);
internal sealed record Frame(Observation Observation, string Jpeg);

// Read-only gate. No screen coordinates flow from this matcher to an input API.
internal sealed class Vision
{
    private const int W = 1280, H = 720;
    private readonly List<Pattern> _home = [], _other = [];
    private readonly record struct Pattern(string Name, Rectangle Roi, double Threshold, int Width, int Height,
        int[] Offsets, int[] Centered, double Norm, double Mean);
    private const int Samples = 192;

    public Vision(string engine)
    {
        string root = Path.Combine(engine, "resource", "template");
        void Add(List<Pattern> bank, string label, string file, int x, int y, int w, int h, double threshold)
        {
            using var template = new Bitmap(Path.Combine(root, file + ".png"));
            int tw = template.Width, th = template.Height;
            var gray = Gray(template, tw, th);
            var offsets = new int[Samples];
            var pixels = new int[Samples];
            // Sampling every stratum keeps repeated scans deterministic and
            // caps work for large templates without resizing away thin text.
            var random = new Random(817);
            for (int i = 0; i < Samples; i++)
            {
                int index = random.Next(i * gray.Length / Samples, (i + 1) * gray.Length / Samples);
                offsets[i] = index / tw * W + index % tw;
                pixels[i] = gray[index];
            }
            int sum = pixels.Sum();
            int[] centered = pixels.Select(p => p * Samples - sum).ToArray();
            double norm = Math.Sqrt(centered.Sum(c => (double)c * c));
            if (norm == 0 || w < tw || h < th) throw new InvalidDataException($"无效的识别模板 {file}");
            bank.Add(new(label, new(x, y, w, h), threshold, tw, th, offsets, centered, norm, sum / (double)Samples));
        }
        foreach (string suffix in new[] { "", "-90" })
        {
            Add(_home, "终端", "UiTheme/Default/Terminal" + suffix, 844, 58, 268, 272, .68);
            Add(_home, "干员", "UiTheme/Default/OperBoxEnter" + suffix, 935, 300, 265, 110, .68);
            Add(_home, "任务", "UiTheme/Default/Task" + suffix, 700, 530, 230, 190, .68);
            Add(_home, "基建", "UiTheme/Default/EnterInfrast" + suffix, 930, 540, 230, 180, .68);
            Add(_home, "仓库", "UiTheme/Default/DepotEnter" + suffix, 1109, 560, 171, 160, .68);
            Add(_home, "好友", "UiTheme/Default/Friends" + suffix, 250, 500, 200, 200, .68);
        }
        foreach (string suffix in new[] { "", "-v2" })
            Add(_home, "助理菜单", "UiTheme/SwitchTheme/SwitchTheme@ToggleSettingsMenu" + suffix, 227, 327, 159, 152, .74);
        Add(_other, "掉线提示", "OfflineConfirm", 310, 409, 648, 165, .83);
        Add(_other, "登录界面", "WakeUp/StartToWakeUp", 520, 460, 240, 100, .78);
        Add(_other, "任务界面", "Award/WeeklyTask", 400, 0, 880, 100, .78);
        Add(_other, "任务界面", "Award/ReceiveAward", 950, 50, 330, 150, .78);
        Add(_other, "基建总览", "InfrastPic/InfrastOverview", 0, 100, 300, 150, .86);
        Add(_other, "基建总览", "InfrastPic/Notification/InfrastNotification", 1100, 0, 180, 300, .85);
        Add(_other, "好友列表", "Credit/Friend/FriendsList", 0, 150, 250, 150, .80);
        Add(_other, "访问好友", "Credit/Friend/VisitNext", 1080, 570, 200, 130, .80);
        Add(_other, "作战终端", "StageNavigation/Resource/StageResource", 400, 600, 202, 120, .80);
        Add(_other, "作战编队", "Battle/StartButton/StartButton2", 1000, 350, 220, 340, .83);
        Add(_other, "三星结算", "Battle/StageDrops/StageDrops-Stars-3", 50, 270, 250, 100, .83);
        Add(_other, "仓库界面", "Depot/DepotMaterialTab", 945, 0, 300, 138, .80);
        Add(_other, "仓库界面", "Depot/DepotAllTab", 450, 0, 300, 138, .80);
        Add(_other, "干员列表", "Battle/Formation/BattleQuickFormation/BattleQuickFormationExpandRole", 1152, 0, 128, 138, .82);
    }

    private static byte[] Gray(Bitmap input, int width, int height)
    {
        using var image = Scale(input, width, height);
        var area = new Rectangle(0, 0, width, height);
        var pixels = image.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        byte[] colors = new byte[width * height * 4];
        Marshal.Copy(pixels.Scan0, colors, 0, colors.Length);
        image.UnlockBits(pixels);
        var gray = new byte[width * height];
        for (int i = 0, j = 0; i < gray.Length; i++, j += 4)
            gray[i] = (byte)((colors[j + 2] * 77 + colors[j + 1] * 150 + colors[j] * 29) >> 8);
        return gray;
    }

    private static Bitmap Scale(Bitmap source, int width, int height)
    {
        var target = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(target);
        graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
        return target;
    }

    private static Match Find(Pattern pattern, byte[] pixels)
    {
        double best = 0;
        int found = 0;
        int[] offsets = pattern.Offsets, weights = pattern.Centered;
        for (int y = pattern.Roi.Top; y <= pattern.Roi.Bottom - pattern.Height; y++)
        {
            int end = y * W + pattern.Roi.Right - pattern.Width;
            for (int start = y * W + pattern.Roi.Left; start <= end; start++)
            {
                int sum = 0, squares = 0;
                long dot = 0;
                // Bound per term is 255 * 255 * Samples. Correlation uses a
                // 64-bit dot product so high contrast matches don't overflow.
                unchecked
                {
                    for (int i = 0; i < Samples; i++)
                    {
                        int v = pixels[start + offsets[i]];
                        sum += v;
                        squares += v * v;
                        dot += v * weights[i];
                    }
                }
                if (dot <= 0 || sum < .70 * pattern.Mean * Samples) continue;
                double variance = squares - (double)sum * sum / Samples;
                if (variance < Samples * 12 * 12) continue;
                double score = dot / (pattern.Norm * Math.Sqrt(variance));
                if (score > best) { best = score; found = start; }
            }
        }
        return new(pattern.Name, Math.Round(best, 3), found % W, found / W, pattern.Width, pattern.Height);
    }

    public Frame Detect(Bitmap input)
    {
        int w = input.Width, h = input.Height;
        using var preview = Scale(input, 800, Math.Clamp(h * 800 / w, 1, 1200));
        using var stream = new MemoryStream();
        preview.Save(stream, ImageFormat.Jpeg);
        Frame Result(string scene, bool ready, string hint, Match[] markers) =>
            new(new(scene, w, h, ready, hint, markers), Convert.ToBase64String(stream.ToArray()));
        if (Math.Abs(w / (double)h - 16d / 9) > .025 || h < 720)
            return Result("画幅不符", false, "请使用 16:9 横屏，至少 1280 × 720，去掉边框和导航栏。", []);
        var pixels = Gray(input, W, H);
        Match[] Matches(List<Pattern> bank) => bank.AsParallel().WithDegreeOfParallelism(Math.Min(4, Environment.ProcessorCount))
            .Select(p => (Hit: Find(p, pixels), p.Threshold)).Where(x => x.Hit.Score >= x.Threshold)
            .Select(x => x.Hit).GroupBy(x => x.Name).Select(g => g.MaxBy(m => m.Score)!)
            .OrderByDescending(m => m.Score).ToArray();
        var other = Matches(_other);
        if (other.Length > 0) return Result(other[0].Name, false, "请先返回主界面，再开始托管。", other);
        var home = Matches(_home);
        if (home.Length >= 3 && home.Any(x => x.Name == "助理菜单"))
            return Result("游戏主界面", true, "已定位助理菜单与多个功能入口。", home);
        if (home.Length > 0)
            return Result("疑似主界面", false, "请切到日间主题，设置 UI 缩放 100%，关闭弹窗。", home);
        return Result("画面未识别", false, "请检查游戏窗口、日间主题、分辨率和遮挡。", []);
    }
}
