using ArkRelay.Engine;
using ArkRelay.Core;
using System.Diagnostics;
using System.Text;

internal static class WindowReplay
{
    // The Desktop Window Manager may return black for entirely off-screen
    // windows. Keep this non-activating surface behind the other windows.
    private sealed class ReplaySurface(Bitmap source) : Form
    {
        internal Bitmap Frame = source;
        protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.DrawImage(Frame, ClientRectangle);
        public int DragMessages { get; private set; }
        protected override bool ShowWithoutActivation => true;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(nint handle, nint after, int x, int y, int w, int h, uint flags);
        protected override void OnShown(EventArgs e)
        {
            if (!SetWindowPos(Handle, 1, 0, 0, 0, 0, 0x13)) throw new InvalidOperationException("Cannot place test window.");
            base.OnShown(e);
        }
        protected override void WndProc(ref Message m)
        {
            // WinForms MouseEventArgs queries the physical button state,
            // while window-bound drags carry MK_LBUTTON in the message.
            if (m.Msg == 0x200 && (m.WParam & 1) != 0) DragMessages++;
            if (m.Msg is 0x317 or 0x318)
            {
                using var g = Graphics.FromHdc(m.WParam);
                g.DrawImage(Frame, ClientRectangle);
                m.Result = 1;
            }
            else base.WndProc(ref m);
        }
    }

    // Exercise the actual Windows input path. This window is the only
    // permitted recipient, and pointer alignment is never used in tests.
    public static void Transport()
    {
        using var source = new Bitmap(1600, 900);
        using (var drawing = Graphics.FromImage(source))
        using (var font = new Font("Microsoft YaHei UI", 42, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            drawing.Clear(Color.FromArgb(26, 34, 41));
            drawing.DrawString("开始行动", font, Brushes.White, 571, 346);
        }
        using var surface = new ReplaySurface(source)
        {
            Text = "明日方舟", StartPosition = FormStartPosition.Manual, Location = new Point(10, 10),
            ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, AutoScaleMode = AutoScaleMode.None,
            BackgroundImage = source, ClientSize = source.Size
        };
        Point pressed = default, released = default;
        surface.MouseDown += (_, e) => pressed = e.Location;
        surface.MouseUp += (_, e) => released = e.Location;
        Task? playback = null;
        surface.Shown += (_, _) =>
        {
            var hwnd = surface.Handle;
            playback = Task.Run(() =>
            {
                if (Device.GameWindow() != hwnd) throw new InvalidOperationException("Unexpected game window.");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var link = new Screens(new() { Platform = "pc", FollowPointer = false }, timeout.Token);
                using var frame = link.Capture();
                if (frame.Size != source.Size) throw new InvalidDataException("Incorrect client size.");
                using var reader = new ScreenText();
                var hit = reader.Find(new Raster(frame), timeout.Token).Single(l => l.Value == "开始行动");
                link.Tap(hit.Center);
                if (pressed != released || !new Rectangle(570, 345, 180, 64).Contains(pressed))
                    throw new InvalidDataException($"Tap missed the detected text at {pressed}.");
                link.Gesture(new(864, 352), new(176, 352));
                if (pressed != new Point(1080, 440) || released != new Point(220, 440) || surface.DragMessages != 18)
                    throw new InvalidDataException($"Incorrect drag {pressed} -> {released} ({surface.DragMessages}).");
                timeout.Cancel();
                try { link.Tap(hit.Center); throw new InvalidDataException("Input after cancel."); }
                catch (OperationCanceledException) { }
                Console.WriteLine("Window capture, OCR, scaled tap, drag and cancellation passed.");
            });
            playback.ContinueWith(_ => surface.BeginInvoke(surface.Close), TaskScheduler.Default);
        };
        Application.Run(surface);
        playback!.GetAwaiter().GetResult();
    }

    private sealed record Cue(Bitmap Image, Rectangle Target);
    private static Cue Click(Bitmap image, int x, int y, int radius = 32) =>
        new(image, new(x - radius, y - radius, 2 * radius + 1, 2 * radius + 1));
    private static Cue Done(Bitmap image) => new(image, Rectangle.Empty);
    private static readonly DeviceSettings Pc = new() { Platform = "pc", FollowPointer = false };

    public static void Preview(string executable)
    {
        var game = new GameData(Path.Combine(AppContext.BaseDirectory, "data"));
        VerifyWindow(executable, game, new("preview", Pc), new(), [Done(Boards.Home())], "preview");
        var home = Directory.CreateTempSubdirectory("ArkRelay-Inspect-");
        try
        {
            var files = new LocalFiles(home.FullName);
            var path = Path.Combine(home.FullName, "关卡详情.png");
            using var image = Boards.Stage(true, 122, 1);
            image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var result = Worker(executable, files, new("preview", new() { Platform = "adb" }, [path]), timeout.Token)
                .GetAwaiter().GetResult();
            var frame = result.Single(n => n.Kind == "frame");
            if (frame.Activity != "images" || frame.Frame!.Observation.Ready ||
                !frame.Frame.Observation.Hint.Contains("单局消耗 6") || result.Last().Kind != "done" ||
                File.Exists(files.Account) || File.Exists(files.Settings))
                throw new InvalidDataException("Offline stage inspection failed.");
            Console.WriteLine("Verified offline preflight without a connected device or profile.");
        }
        finally { home.Delete(true); }
    }

    public static void Replay(GameData data, string executable, string directory, string kind)
    {
        if (kind == "imports")
        {
            var home = Directory.CreateTempSubdirectory("ArkRelay-Import-");
            try
            {
                var files = new LocalFiles(home.FullName);
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                string[] shots = ["depot", "stock", "stock2", "roster", "roster2"];
                var request = new RunRequest("images", new() { Platform = "adb" },
                    shots.Select(id => Path.Combine(directory, id + ".png")).ToArray());
                var result = Worker(executable, files, request, timeout.Token).GetAwaiter().GetResult();
                if (result.Last().Kind != "done" || result.Count(n => n.Kind == "frame" && n.Activity == "images") != shots.Length ||
                    result.Any(n => n.Kind == "step") || File.Exists(files.Settings) || File.Exists(files.Account))
                    throw new InvalidDataException("Offline scan must never use a device or save unconfirmed results.");
                CheckScan(result.Single(x => x.Kind == "scan").Scan!);
                Console.WriteLine("Verified a five-image offline import without profile changes.");
                foreach (var (name, text) in new[] { ("result", "固源岩 ×1"), ("ce-result", "龙门币 ×10000") })
                {
                    var preview = request with { Mode = "preview", Files = [Path.Combine(directory, name + ".png")] };
                    var read = Worker(executable, files, preview, timeout.Token).GetAwaiter().GetResult();
                    var report = read.Single(n => n.Kind == "frame").Frame!.Observation;
                    if (read.Last().Kind != "done" || report.Ready || !report.Hint.Contains(text) ||
                        read.Any(n => n.Kind is "settled" or "step" or "scan") || File.Exists(files.Account))
                        throw new InvalidDataException("Settlement preview failed: " + report.Hint);
                }
                Console.WriteLine("Verified two read-only reward inspections.");
            }
            finally { home.Delete(true); }
            return;
        }
        Bitmap Shot(string name) => new(Path.Combine(directory, name + ".png"));
        Bitmap Home() => Shot("home");
        Cue[] frames = kind switch
        {
            "daily" =>
            [
                Click(Home(), 980, 606),
                Click(Boards.Base(true), 1204, 90),
                Click(Boards.Pending(), 259, 686),
                Click(Shot("base"), 45, 38),
                Click(Shot("leave"), 854, 487),
                Click(Home(), 394, 573),
                Click(Shot("friends"), 1085, 171),
                Click(Shot("limit"), 45, 38),
                Click(Shot("friends"), 45, 38),
                Click(Home(), 970, 162),
                Click(Shot("terminal"), 1124, 598),
                Click(Boards.Stage(false, 122, 1), 1068, 592),
                Click(Boards.Stage(true, 122, 1), 1183, 655),
                Click(Shot("team"), 1104, 525),
                Click(Shot("result"), 661, 441),
                Click(Boards.Stage(true, 116, 1), 45, 38),
                Click(Shot("terminal"), 45, 38),
                Click(Home(), 757, 583),
                Click(Shot("tasks"), 1057, 120),
                Click(Shot("received"), 118, 589),
                Click(Boards.Tasks(false), 796, 33),
                Click(Boards.Tasks(true), 45, 38),
                Done(Home())
            ],
            "scan" =>
            [
                Click(Home(), 992, 337),
                Click(Shot("roster"), 494, 494),
                Click(Shot("roster2"), 494, 494),
                Click(Shot("roster2"), 45, 38),
                Click(Home(), 1196, 622),
                Click(Shot("depot"), 556, 40),
                Click(Shot("depot"), 1023, 40),
                Click(Shot("stock"), 494, 494),
                Click(Shot("stock2"), 494, 494),
                Done(Shot("stock2"))
            ],
            "fixed" =>
            [
                Click(Home(), 970, 162),
                Click(Shot("other"), 270, 672),
                Click(Shot("chapter"), 867, 382),
                Click(Boards.Episode(), 952, 388),
                Click(Boards.Map(), 687, 384),
                Click(Boards.Stage(true, 122, 1), 1183, 655),
                Click(Shot("team"), 1104, 525),
                Click(Shot("result"), 661, 441),
                Click(Boards.Stage(true, 116, 1), 1183, 655),
                Click(Shot("team"), 1104, 525),
                Click(Shot("result2"), 661, 441),
                Done(Boards.Stage(true, 110, 1))
            ],
            "supplies" =>
            [
                Click(Home(), 970, 162),
                Click(Shot("other"), 816, 672),
                Click(Boards.Resources(), 514, 356),
                Click(Shot("ce-map"), 1035, 176),
                Click(Boards.Stage(true, 122, 1, "CE-6", 36), 1183, 655),
                Click(Shot("team"), 1104, 525),
                Click(Shot("ce-result"), 661, 441),
                Done(Boards.Stage(true, 86, 1, "CE-6", 36))
            ],
            "short" => [Done(Boards.Stage(true, 2, 1))],
            "stop" =>
            [
                Click(Boards.Stage(true, 122, 1), 1183, 655),
                Click(Shot("team"), 1104, 525),
                Done(Boards.Dialog("网络连接失败，请重新登录"))
            ],
            _ => throw new ArgumentException("Use daily, fixed, supplies, scan, imports, short or stop.")
        };
        var profile = new Profile
        {
            StockConfirmed = true,
            MaterialGoals = new() { ["30012"] = 1 },
            Daily = new()
            {
                Mode = "goal", Allowed = ["1-7"], Budget = 24, MaxRuns = 4,
                Base = kind == "daily", Friends = kind == "daily", Award = kind == "daily"
            }
        };
        if (kind == "fixed")
            profile = profile with { Daily = profile.Daily with { Mode = "fixed", Stage = "1-7", Budget = 12 } };
        if (kind == "supplies")
            profile = profile with
            {
                MaterialGoals = new() { [Catalog.Lmd] = 9200 },
                Daily = profile.Daily with
                {
                    Allowed = ["CE-6"], Budget = 72, AllOpenOn = GameData.GameDate(DateTimeOffset.Now)
                }
            };
        VerifyWindow(executable, data, new(kind == "scan" ? "scan" : "daily", Pc), profile, frames, kind);
    }

    private static void CheckScan(ScanResult scan)
    {
        if (scan.Roster is not { Count: >= 15 } || scan.Stock?["30012"] != 39 || scan.Orundum != 98000)
            throw new InvalidDataException("Unexpected roster or depot scan.");
    }

    private static void VerifyWindow(string executable, GameData data, RunRequest request, Profile initial, Cue[] frames, string kind)
    {
        using var surface = new ReplaySurface(frames[0].Image)
        {
            Text = "明日方舟", FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(35, 35),
            ClientSize = new Size(1280, 720), AutoScaleMode = AutoScaleMode.None
        };
        int current = 0;
        string? badClick = null;
        surface.MouseUp += (_, e) =>
        {
            var cue = frames[current];
            Console.WriteLine($"Input {current + 1} at {e.X}, {e.Y}");
            if (!cue.Target.Contains(e.Location))
            {
                badClick = $"Unexpected input {current + 1} at {e.Location}, expected {cue.Target}.";
                return;
            }
            surface.Frame = frames[++current].Image;
            surface.Refresh();
        };
        Task? playback = null;
        var home = Directory.CreateTempSubdirectory("ArkRelay-Replay-");
        try
        {
            var files = new LocalFiles(home.FullName);
            files.SaveProfile(initial, data);
            surface.Shown += (_, _) =>
            {
                nint hwnd = surface.Handle;
                playback = Task.Run(async () =>
                {
                    if (Device.GameWindow() != hwnd) throw new InvalidOperationException("Unexpected game window.");
                    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
                    var notices = await Worker(executable, files, request, timeout.Token);
                    if (badClick != null) throw new InvalidDataException(badClick);
                    if (current != frames.Length - 1) throw new InvalidDataException($"Stopped at input {current + 1}.");
                    var profile = files.ReadProfile(data);
                    var last = notices.Last();
                    if (kind == "stop")
                    {
                        if (last.Kind != "error" || !last.Text.Contains("手动处理") || profile.StockConfirmed)
                            throw new InvalidDataException("Interrupted fight incorrectly accounted.");
                    }
                    else if (last.Kind != "done") throw new InvalidDataException(last.Text);
                    else if (kind == "preview")
                    {
                        var obs = notices.Single(x => x.Kind == "frame").Frame!.Observation;
                        if (!obs.Ready || obs.Evidence.Length != 7 || notices.Any(x => x.Kind == "step"))
                            throw new InvalidDataException("Packaged preview failed.");
                    }
                    else if (kind == "scan")
                    {
                        CheckScan(notices.Single(x => x.Kind == "scan").Scan!);
                        if (profile.Stock.Count != 0 || profile.Roster.Count != 0)
                            throw new InvalidDataException("Unconfirmed scan persisted.");
                    }
                    else if (kind == "daily")
                    {
                        if (last.Runs != 1 || last.Spent != 6 || profile.Stock.GetValueOrDefault("30012") != 1 ||
                            !profile.StockConfirmed || notices.Count(n => n.Kind == "settled") != 1 ||
                            notices.Count(n => n.Kind == "finished") != 4)
                            throw new InvalidDataException("Unexpected daily plan or settlement.");
                    }
                    else if (kind == "fixed")
                    {
                        if (last.Runs != 2 || last.Spent != 12 || !profile.StockConfirmed ||
                            profile.Stock["30012"] != 2 || profile.Stock["2001"] != 3 || profile.Stock[Catalog.Lmd] != 144 ||
                            notices.Count(n => n.Kind == "settled") != 2)
                            throw new InvalidDataException("Fixed runs did not respect budget or actual drop counts.");
                    }
                    else if (kind == "supplies")
                    {
                        if (last.Runs != 1 || last.Spent != 36 || !profile.StockConfirmed ||
                            profile.Stock[Catalog.Lmd] != 10000 || notices.Single(n => n.Kind == "settled").Drop!.Stage != "CE-6")
                            throw new InvalidDataException("Unexpected supply route or reward.");
                    }
                    else if (kind == "short" && (last.Runs != 0 || last.Spent != 0 || !profile.StockConfirmed))
                        throw new InvalidDataException("Incorrect low-sanity stop.");
                    Console.WriteLine($"Verified {kind}: {current} inputs to the test window.");
                });
                playback.ContinueWith(_ => surface.BeginInvoke(surface.Close), TaskScheduler.Default);
            };
            Application.Run(surface);
            playback!.GetAwaiter().GetResult();
        }
        finally
        {
            foreach (var cue in frames) cue.Image.Dispose();
            home.Delete(true);
        }
    }

    private static async Task<List<Notice>> Worker(string executable, LocalFiles files, RunRequest command, CancellationToken token)
    {
        var start = new ProcessStartInfo(executable, "--worker")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            Environment = { ["ARKRELAY_HOME"] = files.Home }
        };
        using var process = Process.Start(start)!;
        try
        {
            await process.StandardInput.WriteLineAsync(Json.Write(command));
            await process.StandardInput.FlushAsync(token);
            var notices = new List<Notice>();
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
            {
                const string prefix = "@arkrelay ";
                if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var notice = Json.Read<Notice>(line[prefix.Length..]);
                Console.WriteLine($"{notice.Kind}: {notice.Text}");
                notices.Add(notice);
            }
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0 && notices.LastOrDefault()?.Kind != "error")
                throw new InvalidDataException($"Worker exit {process.ExitCode}.");
            return notices;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync();
            }
        }
    }
}
