using System.Diagnostics;

namespace ArkRelay.Engine;

// Every gesture is consumed once. A new screen observation is required before
// the next one, including after a timeout or a view that does not change.
internal sealed class Play(Screens link, ScreenText text, Action<Notice> send, CancellationToken token)
{
    private readonly Stopwatch _sinceFrame = Stopwatch.StartNew();
    private GameScreen? _current;
    private Page? _lastSent;
    private long _captured;
    public GameScreen Current => _current ?? throw new InvalidOperationException("操作前必须先核对画面。");
    public void Status(string message) => send(new("status", message));

    public void Pause(int ms)
    {
        if (token.WaitHandle.WaitOne(ms)) token.ThrowIfCancellationRequested();
    }

    public GameScreen Read(bool preview = false)
    {
        using var image = link.Capture();
        _captured = Stopwatch.GetTimestamp();
        _current = GameScreen.Read(image, text, token);
        if (preview || _lastSent != Current.Page || _sinceFrame.Elapsed.TotalSeconds >= 5)
        {
            send(new("frame", Current.Title, Frame: Frame.Preview(image, Current)));
            _sinceFrame.Restart();
            _lastSent = Current.Page;
        }
        if (!preview && Current.Page is Page.WrongSize or Page.Blocked)
            throw new InvalidOperationException($"{Current.Title}。{Current.Hint}");
        return Current;
    }

    public GameScreen Wait(Func<GameScreen, bool> ready, string expected, int seconds = 15, int delay = 580)
    {
        var clock = Stopwatch.StartNew();
        Pause(delay);
        do
        {
            var screen = Read();
            if (ready(screen)) return screen;
            Pause(480);
        } while (clock.Elapsed.TotalSeconds < seconds);
        throw new TimeoutException($"等待{expected}超时，当前为“{Current.Title}”。请检查画面后重新开始。");
    }

    public GameScreen Wait(Page page, string expected, int seconds = 15, int delay = 580) =>
        Wait(s => s.Page == page, expected, seconds, delay);

    public static double Difference(Raster a, Raster b, Rectangle region)
    {
        int sum = 0, count = 0;
        for (int y = region.Top; y < region.Bottom; y += 7)
        for (int x = region.Left; x < region.Right; x += 7)
        {
            sum += Math.Abs(a.Gray(x, y) - b.Gray(x, y));
            count++;
        }
        return (double)sum / count;
    }

    public void Tap(Point point) => Move(point, point);

    public void Move(Point from, Point to)
    {
        var authorized = Current;
        if (authorized.Page is Page.Blocked or Page.Unknown or Page.WrongSize or Page.Claiming)
            throw new InvalidOperationException($"无法在“{authorized.Title}”操作。");
        if (Stopwatch.GetElapsedTime(_captured).TotalSeconds > 12)
            throw new InvalidOperationException("画面已过期，请重新识别。");
        using var fresh = link.Capture();
        var check = new Raster(fresh);
        var around = Rectangle.Intersect(Raster.Bounds, new(from.X - 55, from.Y - 25, 110, 50));
        if (Difference(authorized.Pixels, check, around) > 27 ||
            Difference(authorized.Pixels, check, new(5, 12, 1236, 55)) > 36)
            throw new InvalidOperationException("操作前画面发生变化，已取消本次点击。");
        _current = null;
        link.Gesture(from, to);
    }

    public void Back()
    {
        if (!Current.BackArrow()) throw new InvalidOperationException($"未找到“{Current.Title}”的返回箭头。");
        Tap(new(45, 38));
    }

    public void Home()
    {
        for (int depth = 0; depth < 8; depth++)
        {
            var last = Current.Page;
            if (last == Page.Home) return;
            if (last == Page.HomeMenu) Tap(Current.Require("首页"));
            else if (last is Page.Friends or Page.Visiting or Page.Tasks or Page.Depot or Page.Roster or
                Page.Stage or Page.Map or Page.Chapters or Page.Supplies or Page.Terminal or Page.Base or Page.SignIn)
                Back();
            else throw new InvalidOperationException($"“{Current.Title}”不能安全返回首页。");
            Wait(s => s.Page != Page.Unknown && s.Page != last, "返回上一页");
            if (last == Page.Base && Current.Page == Page.LeaveBase)
            {
                if (Current.Pixels.Fraction(new(785, 464, 143, 52), (r, g, b) => r - g > 48 && r - b > 48) < .35)
                    throw new InvalidOperationException("离开基建的确认按钮不清晰。");
                Tap(new(854, 487));
                Wait(Page.Home, "主界面");
            }
        }
        if (Current.Page != Page.Home) throw new InvalidOperationException("未能回到首页，请手动返回。");
    }

    public void Enter(string label, Page page)
    {
        if (Current.Page == page) return;
        Home();
        Tap(Current.Require(label));
        Wait(page, label, 25);
    }
}
