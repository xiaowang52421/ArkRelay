using ArkRelay.Engine;
using ArkRelay.Core;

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

    public static void Run(Bitmap image, string path, string logDir, Vision vision)
    {
        using var window = new ReplaySurface(image)
        {
            Text = "ArkRelay test surface",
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
                core.Run(Step.Home, (id, _) => signals.Add(id), () => timeout.Token.ThrowIfCancellationRequested(), timeout.Token);
                Console.WriteLine($"MAA read-only home detection passed: {string.Join(',', signals)}");
            });
            playback.ContinueWith(_ => window.BeginInvoke(window.Close), TaskScheduler.Default);
        };
        Application.Run(window);
        playback!.GetAwaiter().GetResult();
    }
}
