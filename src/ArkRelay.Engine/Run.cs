using System.Diagnostics;
using ArkRelay.Core;

namespace ArkRelay.Engine;

internal sealed record RunRequest(string Mode, DeviceSettings Device, string[]? Files = null);
internal sealed record Notice(string Kind, string Text, string? Activity = null, Frame? Frame = null,
    ScanResult? Scan = null, Settlement? Drop = null, int Runs = 0, int Spent = 0);

internal sealed class Run(GameData data, LocalFiles files, Action<Notice> send, CancellationToken token)
{
    public void Execute(RunRequest request)
    {
        if (request.Mode is not ("preview" or "images" or "roster" or "depot" or "scan" or "daily"))
            throw new InvalidDataException("无效的操作。");
        var profile = files.ReadProfile(data);
        var planner = new Planner(data);
        if (request.Mode == "daily")
        {
            var settings = profile.Daily;
            if (settings.Mode != "off" && planner.Build(profile, DateTimeOffset.Now) is { Next: null } plan
                && (settings.Mode == "fixed" || !profile.StockConfirmed || settings.Allowed.Length == 0))
                throw new InvalidOperationException(plan.Reason);
            if (settings.Mode == "off" && !(settings.Base || settings.Friends || settings.Award || settings.SignIn))
                throw new InvalidOperationException("请至少启用一项日常任务。");
        }
        token.ThrowIfCancellationRequested();
        send(new("status", "正在加载本地中文识别模型"));
        using var text = new ScreenText();
        var icons = new ItemIndex(Path.Combine(AppContext.BaseDirectory, "data"), data.Catalog);
        var battle = new BattleReader(data, text, icons, token);
        if (request.Mode != "images" && !(request.Mode == "preview" && request.Files != null))
            request.Device.Validate();
        if (request.Mode == "preview")
        {
            bool offline = request.Files != null;
            send(new("status", offline ? "检查本地截图" : "检查连接与游戏画面"));
            using var capture = request.Files switch
            {
                null => new Screens(request.Device, token).Capture(),
                [var path] => Screenshot(path, 1),
                _ => throw new InvalidDataException("检查画面时请选择一张截图。")
            };
            var screen = GameScreen.Read(capture, text, token);
            var frame = Frame.Inspect(capture, screen, battle, planner.Build(profile, DateTimeOffset.Now).Next);
            send(new("frame", screen.Title, offline ? "images" : "preview", Frame: frame));
            send(new("done", frame.Observation.Hint));
            return;
        }
        var book = new ScanBook(data.Catalog, text, new(text, icons, token), token);
        if (request.Mode == "images")
        {
            if (request.Files is not { Length: > 0 and <= 80 })
                throw new InvalidDataException("请一次选择 1 到 80 张游戏原始截图。");
            foreach (var (i, path) in request.Files.Index())
            {
                token.ThrowIfCancellationRequested();
                send(new("status", $"识别本地截图 {i + 1} / {request.Files.Length}"));
                using var image = Screenshot(path, i + 1);
                var screen = GameScreen.Read(image, text, token);
                send(new("frame", screen.Title, "images", Frame: Frame.Preview(image, screen)));
                if (screen.Page is not (Page.Depot or Page.Roster))
                    throw new InvalidDataException($"第 {i + 1} 张为“{screen.Title}”，请只选择仓库和干员列表的完整截图。");
                book.Add(screen);
            }
            FinishBook(book);
            return;
        }

        send(new("status", "检查连接与游戏画面"));
        var play = new Play(new(request.Device, token), text, send, token);
        var first = play.Read();
        if (!first.Entry) throw new InvalidOperationException(first.Hint + " 请从游戏主页开始。");
        play.Pause(390);
        var second = play.Read();
        if (first.Page != second.Page || first.Code != second.Code)
            throw new InvalidOperationException("画面尚未稳定，请等待动画结束。");

        if (request.Mode != "daily")
        {
            if (second.Page == Page.Stage || (second.Page == Page.Depot && request.Mode == "roster") ||
                (second.Page == Page.Roster && request.Mode == "depot"))
                throw new InvalidOperationException("请从主界面或对应的列表页开始。");
            bool both = request.Mode == "scan";
            if (both && second.Page == Page.Depot) Scan(play, Step.Depot, book);
            if (both || request.Mode == "roster") Scan(play, Step.Roster, book);
            if (request.Mode == "depot" || both && second.Page != Page.Depot) Scan(play, Step.Depot, book);
            FinishBook(book);
            return;
        }

        var startAtStage = second.Page == Page.Stage;
        if (startAtStage)
        {
            var planned = planner.Build(profile, DateTimeOffset.Now).Next;
            if (planned == null || planned != second.Code)
                throw new InvalidOperationException($"当前关卡与本次计划不匹配，请回到主界面或打开计划中的 {planned ?? "关卡"}。");
        }
        else if (second.Page != Page.Home) throw new InvalidOperationException("日常托管需要从主界面或计划内的关卡详情开始。");
        var session = new Session(data, planner, profile, startAtStage);
        var chores = new Chores(play);
        while (session.Next(DateTimeOffset.Now) is { } step)
        {
            token.ThrowIfCancellationRequested();
            send(new("step", step.Title, step.Kind, Runs: session.Runs, Spent: session.Spent));
            if (step.Code is { } code)
            {
                if (!Fight(session, play, battle, step, code)) continue;
            }
            else
            {
                if (step == Step.Base) chores.CollectBase();
                else if (step == Step.Friends) chores.Visit();
                else if (step == Step.Award(profile.Daily)) chores.Awards(profile.Daily);
                else throw new InvalidOperationException($"不支持的计划步骤 {step.Kind}。");
                session.Finish(step, null);
            }
            send(new("finished", step.Title, step.Kind, Runs: session.Runs, Spent: session.Spent));
        }
        send(new("done", session.Reason, Runs: session.Runs, Spent: session.Spent));
    }

    private static Bitmap Screenshot(string path, int number)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".bmp"))
            throw new InvalidDataException($"第 {number} 个文件需要是游戏截图。");
        using var file = File.OpenRead(path);
        return Screens.Decode(file);
    }

    private void FinishBook(ScanBook book)
    {
        var scan = book.Finish();
        send(new("scan", "已读取可确认的记录，尚未写入档案。", Scan: scan));
        send(new("done", "扫描结束，请核对识别结果。"));
    }

    private void Scan(Play play, Step step, ScanBook book)
    {
        send(new("step", step.Title, step.Kind));
        bool depot = step == Step.Depot;
        var page = depot ? Page.Depot : Page.Roster;
        play.Enter(depot ? "仓库" : "干员", page);
        if (depot)
        {
            var all = play.Current.Anchors.FirstOrDefault(t => t.Value.Contains("全部"));
            if (all != null)
            {
                play.Tap(all.Center);
                play.Wait(Page.Depot, "仓库全部物品", delay: 950);
                book.Add(play.Current);
            }
            play.Tap(play.Current.Require("养成材料"));
            play.Wait(Page.Depot, "养成材料", delay: 960);
        }
        int initial = depot ? book.StockCount : book.RosterCount;
        int limit = depot ? 16 : 66;
        for (int pageNumber = 1; pageNumber <= limit; pageNumber++)
        {
            var screen = play.Current;
            book.Add(screen);
            int count = depot ? book.StockCount : book.RosterCount;
            play.Status($"{step.Title} · 第 {pageNumber} 屏 · 已识别 {count} 项");
            play.Move(new(992, 494), new(494, 494));
            var after = play.Wait(page, "列表滑动结束", delay: 1120);
            var area = new Rectangle(128, 143, 975, 501);
            if (Play.Difference(screen.Pixels, after.Pixels, area) < 4)
            {
                if (count == initial)
                    throw new InvalidOperationException($"{step.Title}没有发现可读条目，请核对所在分页。");
                send(new("finished", $"{step.Title} · {count} 项", step.Kind));
                return;
            }
        }
        throw new InvalidOperationException($"{step.Title}超过 {limit} 屏，未确认列表末端。");
    }

    private bool Fight(Session session, Play play, BattleReader battle, Step step, string code)
    {
        new Route(play).Open(code);
        var before = battle.Check(play.Current, code);
        if (before.Sanity < before.Cost)
        {
            session.OutOfSanity();
            play.Status("理智不足，跳过剩余作战。");
            return false;
        }
        if (!before.Enabled)
        {
            play.Status("开启游戏内代理指挥");
            play.Tap(before.Toggle);
            play.Wait(Page.Stage, "代理指挥开启", delay: 810);
        }
        else
        {
            play.Pause(360);
            play.Read();
        }
        var entry = battle.Check(play.Current, code);
        if (!entry.Enabled || entry.Cost != before.Cost || entry.Sanity < entry.Cost)
            throw new InvalidOperationException("无法确认代理指挥已开启或理智不足。");
        if (new Planner(data).Build(session.Profile, DateTimeOffset.Now, session.Spent, session.Runs).Next != code)
            throw new InvalidOperationException("游戏日期或计划已变化，请重新核对。");
        play.Status($"{code} · 代理 ×1 · 当前理智 {entry.Sanity} · 本局消耗 {entry.Cost}");
        play.Tap(entry.Start);
        play.Wait(Page.Team, "锁定的代理编队", 24);
        var confirm = BattleReader.ConfirmTeam(play.Current);

        // Persist a pending verification *before* the only action which can
        // spend sanity. Interruption cannot leave a falsely verified profile.
        if (session.Profile.StockConfirmed) files.SaveProfile(session.Profile with { StockConfirmed = false }, data);
        play.Tap(confirm);
        play.Status($"等待 {code} 结算。停止任务不会中断游戏内的作战。");
        var watch = Stopwatch.StartNew();
        bool levelUp = false;
        while (true)
        {
            play.Pause(3200);
            var page = play.Read().Page;
            if (page == Page.Result) break;
            if (page == Page.LevelUp && !levelUp)
            {
                levelUp = true;
                play.Status("等级提升，继续等待本局奖励。");
                play.Tap(new(640, 566));
            }
            if (page is Page.Home or Page.Terminal or Page.Map or Page.Stage ||
                (page == Page.Team && watch.Elapsed.TotalSeconds > 23) || watch.Elapsed.TotalMinutes >= 18)
                throw new InvalidOperationException("未确认本局结算，已停止。请手动核对游戏和库存。");
        }
        play.Status("核对单局三星与实际掉落");
        play.Pause(1800);
        var drop = battle.ReadResult(play.Read(), code);
        play.Pause(410);
        var repeated = battle.ReadResult(play.Read(), code);
        if (drop.Items.Count != repeated.Items.Count || drop.Items.Any(p => repeated.Items.GetValueOrDefault(p.Key) != p.Value))
            throw new InvalidDataException("两次读取的掉落不一致，已停止。请核对仓库。");

        session.Finish(step, drop);
        files.SaveProfile(session.Profile, data);
        string list = string.Join("、", drop.Items.Select(x => $"{data.Catalog.Name(x.Key)} ×{x.Value}"));
        send(new("settled", $"{code} 三星 · {list}", "Fight", Drop: drop, Runs: session.Runs, Spent: session.Spent));
        play.Tap(new(661, 441));
        play.Wait(s => s.Page is Page.Stage or Page.Map or Page.Home or Page.Terminal, "退出结算", 30);
        return true;
    }
}
