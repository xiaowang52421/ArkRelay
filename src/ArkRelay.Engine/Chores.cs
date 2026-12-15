using ArkRelay.Core;

namespace ArkRelay.Engine;

internal sealed class Chores(Play play)
{
    private GameScreen Screen => play.Current;

    private void CloseReceipt()
    {
        if (Screen.Page != Page.Received) throw new InvalidOperationException("未确认获得物资界面。");
        play.Tap(new(118, 589));
    }

    private static int? Bell(Raster image)
    {
        for (int y = 75; y < 173; y += 6)
        {
            var region = new Rectangle(1184, y - 10, 90, 20);
            if (image.Fraction(region, (r, g, b) => b > 171 && g > 114 && b - r > 73 && g - r > 30) > .42)
                return y + 6;
        }
        return null;
    }

    public void CollectBase()
    {
        play.Enter("基建", Page.Base);
        play.Wait(Page.Base, "基建总览稳定", delay: 1050);
        var actions = new HashSet<string>();
        for (int i = 0; i < 12; i++)
        {
            if (Screen.Page == Page.Base)
            {
                int? bell = Bell(Screen.Pixels);
                if (bell == null) break;
                play.Tap(new(1204, bell.Value));
                play.Wait(Page.BaseTray, "基建待办");
            }
            var target = Screen.BaseActions().FirstOrDefault();
            if (target == null)
            {
                // Dismiss the tray through the bell, never a room or staff slot.
                play.Tap(new(1204, Bell(Screen.Pixels) ??
                    throw new InvalidOperationException("请手动关闭基建待办。")));
                play.Wait(Page.Base, "基建总览");
                break;
            }
            if (!actions.Add(target.Value))
                throw new InvalidOperationException($"基建“{target.Value}”仍在待办中，请核对收取结果。");
            play.Status("基建 · " + target.Value);
            play.Tap(target.Center);
            play.Wait(s => s.Page is Page.Received or Page.Base ||
                (s.Page == Page.BaseTray && s.BaseActions().All(t => t.Value != target.Value)), "基建收取结果", 22);
            if (Screen.Page == Page.Received)
            {
                CloseReceipt();
                play.Wait(s => s.Page is Page.Base or Page.BaseTray, "基建总览");
            }
        }
        if (Screen.Page != Page.Base) throw new InvalidOperationException("基建待办仍未关闭，已停止。");
        play.Status(actions.Count == 0 ? "未发现可收取的基建待办。" : "已处理基建待办 · " + string.Join("、", actions));
        play.Home();
    }

    public void Visit()
    {
        play.Enter("好友", Page.Friends);
        if (Screen.Find("最近登录", 283, 91, 599, 292) == null)
        {
            play.Tap(Screen.Require("好友列表"));
            play.Wait(s => s.Page == Page.Friends &&
                (s.Find("最近登录", 283, 91, 599, 292) != null || s.Contains("好友0/", 0, 598, 310, 720) != null), "好友列表");
        }
        if (Screen.Contains("好友0/", 0, 598, 310, 720) != null)
        {
            play.Status("当前好友列表为空。");
            play.Home();
            return;
        }
        var row = Screen.Find("最近登录", 283, 91, 599, 292)!;
        var visit = new Point(1085, row.Y - 40);
        if (Screen.Pixels.Fraction(new(visit.X - 16, visit.Y - 13, 32, 27),
            (r, g, b) => Math.Min(Math.Min(r, g), b) > 179) < .12)
            throw new InvalidOperationException("第一位好友的基建入口不清晰，未点击。");
        play.Tap(visit);
        play.Wait(Page.Visiting, "好友会客室", 35);
        for (int count = 1; count <= 10; count++)
        {
            var previous = Screen;
            play.Status($"访问好友 · {count} / 10");
            if (previous.Contains("已达上限", 872, 43, 1280, 205) != null || count == 10) break;
            if (previous.Pixels.Fraction(new(1103, 592, 164, 76),
                (r, g, b) => r > 170 && r - g > 38 && g - b > 27) < .32)
            {
                play.Status("没有可继续访问的好友。");
                break;
            }
            play.Tap(previous.Require("访问下位"));
            string? owner = previous.Contains("的基建", 330, 0, 921, 82)?.Value;
            play.Wait(s => s.Page == Page.Visiting &&
                (s.Contains("已达上限", 872, 43, 1280, 205) != null ||
                 (s.Contains("的基建", 330, 0, 921, 82) is { } next && owner != null && owner != next.Value) ||
                 Play.Difference(previous.Pixels, s.Pixels, new(28, 570, 369, 95)) > 19),
                "下一位好友的会客室", 30, 1400);
        }
        play.Home();
    }

    private static bool Selected(GameScreen screen, string tab)
    {
        var button = screen.Require(tab);
        return screen.Pixels.Fraction(new(button.X - 48, button.Y - 18, 96, 36),
            (r, g, b) => Math.Max(r, Math.Max(g, b)) < 140) > .52;
    }

    private static TextLine? Claim(GameScreen screen) =>
        screen.In(885, 77, 1260, 699).Where(t => t.Value is "收集全部" or "点击领取")
            .OrderByDescending(t => t.Value == "收集全部").FirstOrDefault(t =>
                screen.Pixels.Fraction(new(t.X - 48, t.Y - 17, 96, 34),
                    (r, g, b) => b > 161 && g > 91 && b - r > 85) > .44);

    private void AwardTab(string tab)
    {
        if (!Selected(Screen, tab))
        {
            play.Tap(Screen.Require(tab));
            play.Wait(s => s.Page == Page.Tasks && Selected(s, tab), tab);
        }
        int collected = 0;
        for (int i = 0; i < 20; i++)
        {
            var before = Screen;
            var next = Claim(before);
            if (next == null)
            {
                if (before.In(885, 77, 1260, 699).Any(t => t.Value is "收集全部" or "点击领取"))
                    throw new InvalidOperationException($"{tab}领取按钮被遮挡，未继续。");
                play.Status(collected > 0 ? $"{tab}已领取。" : $"{tab}暂未发现可领取奖励。");
                return;
            }
            play.Status($"{tab} · {next.Value}");
            play.Tap(next.Center);
            play.Wait(s => s.Page == Page.Received || (s.Page == Page.Tasks && Selected(s, tab) &&
                (Claim(s) == null || Play.Difference(before.Pixels, s.Pixels, new(402, 80, 819, 585)) > 24)),
                "任务领取结果", 25, 920);
            if (Screen.Page == Page.Received)
            {
                CloseReceipt();
                play.Wait(s => s.Page == Page.Tasks && Selected(s, tab), "任务列表恢复", delay: 850);
            }
            if (Claim(Screen) is { } after && next.Value == after.Value && Math.Abs(next.Y - after.Y) < 10 &&
                Play.Difference(before.Pixels, Screen.Pixels, new(402, 80, 819, 585)) < 6)
                throw new InvalidOperationException("奖励领取后页面未变化，已停止重复点击。");
            collected++;
        }
        throw new InvalidOperationException("任务领取次数达到本次安全上限，请手动核对。");
    }

    public void Awards(Daily daily)
    {
        play.Home();
        if (daily.SignIn)
        {
            if (Screen.Contains("限时签到", 0, 58, 260, 225) is { } sign)
            {
                play.Tap(sign.Center);
                play.Wait(s => s.Page is Page.SignIn or Page.Received, "活动签到页面");
                if (Screen.Page == Page.SignIn)
                {
                    play.Tap(Screen.Find("签到", 215, 278, 1266, 709)!.Center);
                    play.Wait(Page.Received, "签到奖励");
                }
                CloseReceipt();
                play.Wait(s => s.Page is Page.Home or Page.SignIn, "活动签到结果");
                play.Home();
            }
            else play.Status("首页没有显示限时签到入口，已跳过。");
        }
        if (daily.Award)
        {
            play.Enter("任务", Page.Tasks);
            AwardTab("日常任务");
            AwardTab("周常任务");
            play.Home();
        }
    }
}
