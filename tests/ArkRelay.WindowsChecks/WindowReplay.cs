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
            if (m.Msg is 0x317 or 0x318)
            {
                using var g = Graphics.FromHdc(m.WParam);
                g.DrawImage(source, ClientRectangle);
                m.Result = 1;
            }
            else base.WndProc(ref m);
        }
    }

    public static void Run(Bitmap image, string path, string logDir, Vision vision,
        string? executable = null, bool testEntries = false)
    {
        using var window = new ReplaySurface(image)
        {
            Text = executable == null ? "ArkRelay test surface" : "明日方舟",
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(40, 40),
            ClientSize = new Size(1280, 720),
            BackgroundImage = image,
            BackgroundImageLayout = ImageLayout.Stretch,
            AutoScaleMode = AutoScaleMode.None
        };
        Task? playback = null;
        window.Shown += (_, _) =>
        {
            var hwnd = window.Handle;
            playback = Task.Run(() =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(50));
                if (executable != null)
                {
                    if (Device.GameWindow() != hwnd) throw new InvalidOperationException("Wrong test window.");
                    CheckWorker(executable, path, timeout.Token).GetAwaiter().GetResult();
                    return;
                }
                using var core = new MaaCore(path, logDir, true);
                core.AttachWindow(hwnd);
                Console.WriteLine("Attached to the local test window.");
                var screen = core.Capture(vision, timeout.Token);
                var result = screen.Observation;
                Console.WriteLine($"{result.Width}x{result.Height} {result.Scene} ({result.Evidence.Length})");
                if (!result.Ready)
                {
                    File.WriteAllBytes(Path.Combine(logDir, "failed-replay.jpg"), Convert.FromBase64String(screen.Jpeg));
                    throw new InvalidDataException("Window capture is not ready.");
                }
                var signals = new List<int>();
                for (int i = 0; i < 2; i++)
                    core.Run(Step.Home, (id, _) => signals.Add(id), () => timeout.Token.ThrowIfCancellationRequested(), timeout.Token);
                Console.WriteLine($"Successive MAA read-only home checks passed: {string.Join(',', signals)}");
                if (testEntries) CheckEntries(window, core, result, timeout.Token);
            });
            playback.ContinueWith(_ => window.BeginInvoke(window.Close), TaskScheduler.Default);
        };
        Application.Run(window);
        playback!.GetAwaiter().GetResult();
    }

    // Dispatch through the real engine only to our own form's handle.
    // Win32Controller may send a lone release after moving during a screenshot.
    // Stop at the first button-down and compare to the independent
    // matcher's location. There is no game process in this test.
    private static void CheckEntries(ReplaySurface window, MaaCore core, Observation home, CancellationToken token)
    {
        (Step Task, string Anchor)[] targets =
        [
            (Step.Base, "基建"), (Step.Friends, "好友"), (Step.Award(new()), "任务"),
            (Step.Fight("1-7"), "终端"), (Step.Roster, "干员"), (Step.Depot, "仓库")
        ];
        foreach (var (task, anchor) in targets)
        {
            var match = home.Evidence.Single(e => e.Name == anchor);
            var expected = new Rectangle(match.X, match.Y, match.Width, match.Height);
            using var pressed = CancellationTokenSource.CreateLinkedTokenSource(token);
            pressed.CancelAfter(TimeSpan.FromSeconds(7));
            Point? hit = null;
            void Clicked(object? sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) throw new InvalidDataException("Non-left click.");
                hit = e.Location;
                pressed.Cancel();
            }
            window.Invoke(() => window.MouseDown += Clicked);
            try
            {
                core.Run(task, (_, _) => { }, token.ThrowIfCancellationRequested, pressed.Token);
                throw new InvalidOperationException($"Unexpected completion before clicking {anchor}.");
            }
            catch (OperationCanceledException) when (hit.HasValue && !token.IsCancellationRequested)
            {
                if (!expected.Contains(hit.Value))
                    throw new InvalidDataException($"Wrong {anchor} click at {hit}, expected {expected}.");
                Console.WriteLine($"{anchor}: click within detected bounds.");
            }
            finally { window.Invoke(() => window.MouseDown -= Clicked); }
        }
    }

    private static async Task CheckWorker(string executable, string engine, CancellationToken token)
    {
        var home = Directory.GetParent(engine)!.FullName;
        if (new LocalFiles(home).Engine != Path.TrimEndingDirectorySeparator(engine))
            throw new InvalidOperationException("Use the original MAA-<version> folder inside a test home.");
        var start = new ProcessStartInfo(executable, "--worker")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            Environment = { ["ARKRELAY_HOME"] = home }
        };
        using var process = Process.Start(start)!;
        try
        {
            await process.StandardInput.WriteLineAsync(Json.Write(new RunRequest("preview", new() { Platform = "pc" })));
            await process.StandardInput.FlushAsync(token);
            var notices = new List<Notice>();
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
            {
                const string prefix = "@arkrelay ";
                if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var notice = Json.Read<Notice>(line[prefix.Length..]);
                if (notice.Kind == "error") throw new InvalidOperationException(notice.Text);
                notices.Add(notice);
            }
            await process.WaitForExitAsync(token);
            var match = notices.Single(x => x.Kind == "frame").Frame!.Observation;
            if (!match.Ready || process.ExitCode != 0 || notices.Last().Kind != "done" || notices.Any(x => x.Kind == "step"))
                throw new InvalidDataException("The packaged preview did not complete read-only.");
            Console.WriteLine($"Packaged read-only preview found {match.Evidence.Length} home controls.");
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
