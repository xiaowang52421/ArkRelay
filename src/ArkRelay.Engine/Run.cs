using System.Diagnostics;
using System.Text.Json;
using ArkRelay.Core;

namespace ArkRelay.Engine;

internal sealed record RunRequest(string Mode, DeviceSettings Device);
internal sealed record Notice(string Kind, string Text, string? Activity = null, Frame? Frame = null,
    ScanResult? Scan = null, Settlement? Drop = null, int Runs = 0, int Spent = 0);

internal sealed class Run(GameData data, LocalFiles files, Action<Notice> send, CancellationToken token)
{
    private static readonly Dictionary<string, string> Labels = new()
    {
        ["Infrast"] = "已找到基建入口", ["InfrastReward"] = "正在收取基建产物与信赖",
        ["InfrastNotification"] = "检查基建待办", ["FriendsList"] = "正在打开好友列表",
        ["VisitNext"] = "正在访问下一位好友", ["VisitLimited"] = "今日访问已达上限",
        ["Award"] = "进入任务页", ["ReceiveAward"] = "正在领取奖励", ["WeeklyTask"] = "核对周常任务",
        ["DepotMaterialTab"] = "正在扫描材料", ["OperBox"] = "正在打开干员列表",
        ["StartButton1"] = "核对代理倍率与理智", ["StartButton2"] = "开始代理作战",
        ["EndOfAction"] = "核对关卡与掉落", ["MissionCompletedFlag"] = "作战结算",
        ["SignInEventEnter"] = "进入限时签到", ["SignInEventEnterByIcon"] = "进入限时签到"
    };

    public void Execute(RunRequest request)
    {
        var device = request.Device;
        device.Validate();
        if (request.Mode is not ("preview" or "roster" or "depot" or "scan" or "daily"))
            throw new InvalidDataException("无效的操作。");
        var profile = files.ReadProfile(data);
        var planner = new Planner(data);
        var settings = profile.Daily;
        if (request.Mode == "daily" && settings.Mode != "off" && planner.Build(profile, DateTimeOffset.Now) is { Next: null } plan
            && (settings.Mode == "fixed" || !profile.StockConfirmed || settings.Allowed.Length == 0))
            throw new InvalidOperationException(plan.Reason);
        if (request.Mode == "daily" && settings.Mode == "off" && !(settings.Base || settings.Friends || settings.Award || settings.SignIn))
            throw new InvalidOperationException("请至少启用一项日常任务。");

        send(new("status", "检查设备和前台游戏"));
        nint hwnd = 0;
        if (device.Platform == "pc") hwnd = Device.GameWindow();
        else Device.PrepareAdb(device, token);
        void RequireGame() => Device.RequireGame(device, hwnd, token);
        RequireGame();

        send(new("status", "加载 MaaCore 识别资源"));
        var vision = new Vision(files.Engine);
        using var core = new MaaCore(files.Engine, files.Logs, device.Platform == "pc");
        token.ThrowIfCancellationRequested();
        if (device.Platform == "pc") core.AttachWindow(hwnd);
        else core.ConnectAdb(device.Adb, device.Address);
        RequireGame();
        Frame Observe()
        {
            var screen = core.Capture(vision, token);
            send(new("frame", screen.Observation.Scene, Frame: screen));
            return screen;
        }
        var frame = Observe();
        if (request.Mode == "preview")
        {
            send(new("done", frame.Observation.Hint));
            return;
        }
        if (!frame.Observation.Ready) throw new InvalidOperationException(frame.Observation.Hint);
        token.WaitHandle.WaitOne(450);
        RequireGame();
        if (!Observe().Observation.Ready) throw new InvalidOperationException("主页尚未稳定，请先关闭浮窗或等待动画结束。");
        core.Run(Step.Home, (_, _) => { }, RequireGame, token);
        send(new("status", "已核对游戏主界面"));

        var session = new Session(data, planner, profile);
        StepResult Perform(Step step)
        {
            RequireGame();
            send(new("step", step.Title, step.Kind, Runs: session.Runs, Spent: session.Spent));
            var signal = new StepResult(step, data, send);
            var clock = Stopwatch.StartNew();
            void Watch()
            {
                RequireGame();
                if (clock.Elapsed < TimeSpan.FromSeconds(5)) return;
                var current = core.LastFrame(vision);
                send(new("frame", current.Observation.Scene, Frame: current));
                if (current.Observation.Scene is "掉线提示" or "登录界面")
                    throw new InvalidOperationException("已离开游戏或连接中断，请手动处理。");
                clock.Restart();
            }
            core.Run(step, signal.Accept, Watch, token);
            signal.Verify();
            return signal;
        }

        if (request.Mode != "daily")
        {
            ScanResult? box = null, depot = null;
            if (request.Mode is "scan" or "roster") box = Perform(Step.Roster).Scan;
            if (request.Mode is "scan" or "depot") depot = Perform(Step.Depot).Scan;
            var scan = new ScanResult(depot?.Stock, box?.Roster, depot?.Orundum, box?.Warnings ?? []);
            send(new("scan", "识别结果等待核对，尚未写入档案。", Scan: scan));
            send(new("done", "扫描结束，请核对识别结果。"));
            return;
        }

        while (session.Next(DateTimeOffset.Now) is { } step)
        {
            token.ThrowIfCancellationRequested();
            // A native crash or a stop after the game starts a fight can
            // leave an unobserved reward. A later run must not assume this
            // inventory is still verified until the settlement is stored.
            var checkingStock = step.Code != null && session.Profile.StockConfirmed;
            if (checkingStock) files.SaveProfile(session.Profile with { StockConfirmed = false }, data);
            var result = Perform(step);
            if (result.TooLittleSanity && result.Drop == null)
            {
                session.OutOfSanity();
                if (checkingStock) files.SaveProfile(session.Profile, data);
                send(new("status", "理智不足，跳过剩余作战。"));
                continue;
            }
            session.Finish(step, result.Drop);
            if (result.Drop is { } drop)
            {
                // Commit every validated settlement before queuing another run.
                files.SaveProfile(session.Profile, data);
                var items = string.Join("、", drop.Items.Select(x => $"{data.Catalog.Name(x.Key)} ×{x.Value}"));
                string summary = items.Length > 0 ? items : "无规划内掉落";
                send(new("settled", $"{drop.Stage} 三星 · {summary}", "Fight",
                    Drop: drop, Runs: session.Runs, Spent: session.Spent));
            }
            send(new("finished", step.Title, step.Kind, Runs: session.Runs, Spent: session.Spent));
        }
        send(new("done", session.Reason, Runs: session.Runs, Spent: session.Spent));
    }

    internal sealed class StepResult(Step step, GameData data, Action<Notice> send)
    {
        public ScanResult? Scan { get; private set; }
        public Settlement? Drop { get; private set; }
        public bool TooLittleSanity { get; private set; }
        private bool _sanityRead;
        private bool _singleRun;
        private int _progress;
        private string _lastLabel = "";

        public void Accept(int message, JsonElement payload)
        {
            if (message == 20000)
                throw new InvalidOperationException($"「{step.Title}」识别失败，已停止。请检查画面和游戏版本。");
            if (message == 20001 && payload.TryGetProperty("details", out var details)
                && details.TryGetProperty("task", out var task))
            {
                var name = task.GetString()!.Split('@').Last();
                if (name is "OfflineConfirm" or "MissionFailedFlag" or "StoneConfirm" or "MedicineConfirm"
                    or "ExpiringMedicineConfirm" or "StartLoginBServer")
                    throw new InvalidOperationException("遇到掉线、作战失败或补充理智提示，已停止。");
                if (Labels.TryGetValue(name, out var text) && text != _lastLabel)
                {
                    send(new("status", text));
                    _lastLabel = text;
                }
            }
            if (message != 20003 || !payload.TryGetProperty("what", out var what)) return;
            var info = payload.GetProperty("details");
            switch (what.GetString())
            {
                case "OperBoxInfo" when step == Step.Roster:
                case "DepotInfo" when step == Step.Depot:
                    if (info.GetProperty("done").GetBoolean()) Scan = ScanResult.Parse(info, step, data.Catalog);
                    else if (++_progress % 5 == 1)
                        send(new("status", $"{step.Title} · 已处理 {_progress} 页"));
                    break;
                case "SanityBeforeStage" when step.Code != null && Drop == null:
                    if (!info.TryGetProperty("current_sanity", out var sanity))
                        throw new InvalidDataException("无法确认当前理智，已暂停。");
                    int available = sanity.GetInt32();
                    _sanityRead = true;
                    TooLittleSanity = available < data.Stages[step.Code].Ap;
                    send(new("status", $"作战前理智 {available} / {info.GetProperty("max_sanity").GetInt32()}"));
                    break;
                case "FightTimes" when step.Code != null && Drop == null:
                    if (!info.TryGetProperty("series", out var count) || count.GetInt32() != 1 ||
                        !info.TryGetProperty("sanity_cost", out var cost) || cost.GetInt32() != data.Stages[step.Code].Ap)
                        throw new InvalidOperationException("游戏中的代理倍率或理智消耗与计划不符。");
                    _singleRun = true;
                    break;
                case "StageDrops" when step.Code != null:
                    if (Drop != null) throw new InvalidDataException("同一局收到重复结算，请核对仓库。");
                    if (!_sanityRead || !_singleRun || TooLittleSanity)
                        throw new InvalidDataException("结算与战前理智或代理倍率无法核对，已暂停。");
                    Drop = Settlement.Read(info, step.Code, data);
                    break;
            }
        }

        public void Verify()
        {
            if (step.Code != null && Drop == null && !TooLittleSanity)
                throw new InvalidDataException("未收到可验证的三星结算，已停止。请核对理智和仓库后重试。");
            if ((step == Step.Depot || step == Step.Roster) && Scan == null)
                throw new InvalidDataException("未收到完整的识别结果，未修改本地档案。");
        }
    }
}
