using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ArkRelay.Engine;

internal sealed class Screens
{
    private readonly DeviceSettings _device;
    private readonly CancellationToken _token;
    private readonly nint _window;
    private readonly uint _pid;
    private Size _size;

    public Screens(DeviceSettings device, CancellationToken token)
    {
        _device = device;
        _token = token;
        if (device.Platform == "pc")
        {
            _window = Device.GameWindow();
            if (GetWindowThreadProcessId(_window, out _pid) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        else Device.PrepareAdb(device, token);
    }

    public static Bitmap Decode(Stream stream)
    {
        if (stream.Length is < 16 or > 32 * 1024 * 1024) throw new InvalidDataException("请使用小于 32 MB 的有效截图。");
        using var image = Image.FromStream(stream, false, true);
        if (image.Width > 12288 || image.Height > 12288 || (long)image.Width * image.Height > 40_000_000)
            throw new InvalidDataException("截图像素超过限制。");
        return new Bitmap(image);
    }

    private void Check()
    {
        _token.ThrowIfCancellationRequested();
        Device.RequireGame(_device, _window, _token);
        if (_window != 0 && (GetWindowThreadProcessId(_window, out uint current) == 0 || current != _pid))
            throw new IOException("窗口所属进程已变化，请重新识别。");
    }

    public Bitmap Capture()
    {
        Check();
        var image = _window == 0 ? Device.Snapshot(_device, _token) : WindowImage();
        if (_size != Size.Empty && _size != image.Size)
        {
            image.Dispose();
            throw new IOException("操作中画面尺寸改变，已停止。请重新识别。");
        }
        _size = image.Size;
        return image;
    }

    private Size WindowSize()
    {
        if (!GetClientRect(_window, out var area)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new(area.Right, area.Bottom);
    }

    private Bitmap WindowImage()
    {
        var size = WindowSize();
        if (size.Width < 1 || size.Height < 1 || (long)size.Width * size.Height > 40_000_000)
            throw new InvalidOperationException("请将游戏还原为正常大小的窗口。");
        var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(bmp);
        var dc = g.GetHdc();
        bool captured;
        try { captured = PrintWindow(_window, dc, 3); } // Client only, render full content.
        finally { g.ReleaseHdc(dc); }
        if (captured) return bmp;
        bmp.Dispose();
        throw new IOException("无法读取游戏客户区，请检查窗口模式和两边的权限等级。");
    }

    // A resized 16:9 window may round its client width to a whole pixel.
    public static bool Supported(Size size) => size.Width >= Raster.Width && size.Height >= Raster.Height
        && Math.Abs(9L * size.Width - 16L * size.Height) <= 9;
    internal static Point Scale(Point point, Size size)
    {
        if (!Raster.Bounds.Contains(point)) throw new ArgumentOutOfRangeException(nameof(point));
        return new(point.X * size.Width / Raster.Width, point.Y * size.Height / Raster.Height);
    }

    public void Tap(Point target) => Gesture(target, target);
    public void Gesture(Point start, Point end)
    {
        Check();
        if (!Supported(_size)) throw new InvalidOperationException("需要先取得至少 1280 × 720 的 16:9 横屏画面。");
        var from = Scale(start, _size);
        var to = Scale(end, _size);
        if (_window == 0) Device.Gesture(_device, from, to, _token);
        else WindowGesture(from, to);
    }

    // Mouse messages are always sent to the captured HWND, never to the
    // foreground window. Pointer alignment is optional for Unity clients.
    private void WindowGesture(Point from, Point to)
    {
        const uint Move = 0x0200, Down = 0x0201, Up = 0x0202;
        Point Cursor()
        {
            if (!GetCursorPos(out var pos)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return pos;
        }
        void Align(Point pos)
        {
            if (!SetCursorPos(pos.X, pos.Y)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        void Send(uint message, Point pos, bool drag)
        {
            if (GetWindowThreadProcessId(_window, out uint pid) == 0 || pid != _pid)
                throw new IOException("游戏窗口已关闭。");
            if (SendMessageTimeoutW(_window, message, drag ? 1 : 0, pos.X | (pos.Y << 16), 2, 1200, out _) == 0)
                throw new IOException("游戏窗口没有响应输入消息，请检查权限和窗口状态。");
        }
        Point original = _device.FollowPointer ? Cursor() : default, last = original;
        void Aim(Point pos, bool drag)
        {
            Check();
            if (WindowSize() != _size) throw new InvalidOperationException("窗口大小改变，请重新识别。");
            if (_device.FollowPointer)
            {
                if (Cursor() != last) throw new InvalidOperationException("检测到手动移动鼠标，已停止。");
                Point screen = pos;
                if (!ClientToScreen(_window, ref screen)) throw new Win32Exception(Marshal.GetLastWin32Error());
                Align(screen);
                last = screen;
                if (Cursor() != last) throw new InvalidOperationException("目标在可见桌面外，请将游戏移回屏幕内。");
            }
            Send(Move, pos, drag);
        }
        void Pause(int ms)
        {
            if (_token.WaitHandle.WaitOne(ms)) _token.ThrowIfCancellationRequested();
        }
        Point at = from;
        try
        {
            Aim(from, false);
            Pause(42);
            if (_device.FollowPointer && Cursor() != last) throw new InvalidOperationException("鼠标位置已改变，取消点击。");
            Check();
            Send(Down, from, true);
            try
            {
                Pause(70);
                if (from != to)
                {
                    for (int i = 1; i <= 18; i++)
                    {
                        Point next = new(from.X + (to.X - from.X) * i / 18, from.Y + (to.Y - from.Y) * i / 18);
                        Aim(next, true);
                        at = next;
                        Pause(20);
                    }
                }
            }
            finally { Send(Up, at, false); }
        }
        finally { if (_device.FollowPointer && Cursor() == last && original != last) Align(original); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Area { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetClientRect(nint window, out Area rect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PrintWindow(nint window, nint dest, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool ClientToScreen(nint window, ref Point pos);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetCursorPos(out Point pos);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SendMessageTimeoutW(nint window, uint message,
        nint keys, nint point, uint flags, uint timeout, out nint result);
}
