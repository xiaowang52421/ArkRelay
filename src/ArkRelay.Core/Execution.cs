using System.Text.Json;

namespace ArkRelay.Core;

public sealed record Step(string Kind, string Title, string Parameters, string? Code = null)
{
    public static readonly Step Base = new("Custom", "基建收菜", """{"task_names":["InfrastBegin"]}""");
    public static readonly Step Friends = new("Custom", "访问好友", """{"task_names":["VisitBegin"]}""");
    public static readonly Step Depot = new("Depot", "识别仓库", "{}");
    public static readonly Step Roster = new("OperBox", "识别干员", "{}");
    public static readonly Step Home = new("Custom", "核对主界面", """{"task_names":["Home"]}""");

    public static Step Award(Daily daily) => new("Award", daily.Award ? "领取日常奖励" : "活动签到",
        Json.Write(new { award = daily.Award, mail = false, recruit = false, orundum = false,
            mining = false, specialaccess = false, signinevent = daily.SignIn }));

    public static Step Fight(string code) => new("Fight", $"代理作战 {code}",
        Json.Write(new { stage = code, times = 1, series = 1, medicine = 0, medicine_expire_days = 0, stone = 0,
            report_to_penguin = false, report_to_yituliu = false, server = "CN" }), code);
}

public sealed record ScanResult(Dictionary<string, int>? Stock, Dictionary<string, Progress>? Roster,
    int? Orundum, string[] Warnings)
{
    public Profile Merge(Profile current)
    {
        var profile = current with { StockConfirmed = false };
        if (Stock != null)
        {
            // An unrecognised cell is not evidence that a previously owned
            // material has disappeared. Flag it for the preview instead.
            var combined = new Dictionary<string, int>(current.Stock);
            foreach (var (id, quantity) in Stock) combined[id] = quantity;
            profile = profile with { Stock = combined, LastDepot = DateTimeOffset.Now };
        }
        if (Orundum.HasValue) profile = profile with { Pulls = current.Pulls with { Orundum = Orundum.Value } };
        if (Roster != null)
        {
            var combined = new Dictionary<string, Progress>(current.Roster);
            foreach (var (id, scan) in Roster)
            {
                var old = combined.GetValueOrDefault(id);
                if (old == null) combined[id] = scan;
                else if ((scan.Elite, scan.Level).CompareTo((old.Elite, old.Level)) > 0)
                    combined[id] = old with { Elite = scan.Elite, Level = scan.Level, Xp = 0 };
            }
            profile = profile with { Roster = combined, LastRoster = DateTimeOffset.Now };
        }
        return profile;
    }

    public static ScanResult Parse(JsonElement details, Step step, Catalog catalog)
    {
        if (!details.GetProperty("done").GetBoolean())
            throw new InvalidDataException("尚未识别完全部页面。");
        var warnings = new List<string>();
        if (step == Step.Depot)
        {
            var raw = Json.Read<Dictionary<string, int>>(details.GetProperty("data").GetString()!);
            if (raw.Values.Any(q => q is < 0 or > 1_000_000_000))
                throw new InvalidDataException("库存数量异常，请重新识别。");
            var relevant = raw.Where(p => catalog.Items.ContainsKey(p.Key)).ToDictionary();
            if (relevant.Count == 0) throw new InvalidDataException("未识别到规划所用的材料。");
            int? orundum = raw.TryGetValue("4003", out int amount) && amount <= 60_000_000 ? amount : null;
            return new(relevant, null, orundum, []);
        }
        if (step != Step.Roster) throw new ArgumentException("此任务不返回档案。", nameof(step));
        var roster = new Dictionary<string, Progress>();
        foreach (var item in details.GetProperty("own_opers").EnumerateArray())
        {
            var key = item.GetProperty("id").GetString()!;
            var elite = item.GetProperty("elite").GetInt32();
            var level = item.GetProperty("level").GetInt32();
            if (!catalog.Operators.TryGetValue(key, out var op) || elite < 0 || elite >= op.Caps.Length ||
                level < 1 || level > op.Caps[elite] || roster.ContainsKey(key))
            {
                warnings.Add($"无法确认 {item.GetProperty("name").GetString()} 的练度，已跳过。");
                continue;
            }
            roster.Add(key, new() { Elite = elite, Level = level });
        }
        if (roster.Count == 0) throw new InvalidDataException("没有识别到有效干员。");
        return new(null, roster, null, warnings.ToArray());
    }
}

public sealed record Settlement(string Stage, Dictionary<string, int> Items)
{
    public static Settlement Read(JsonElement details, string expected, GameData data)
    {
        string? code = details.GetProperty("stage").GetProperty("stageCode").GetString();
        if (code != expected || details.GetProperty("stars").GetInt32() != 3 ||
            (details.TryGetProperty("cur_times", out var times) && times.GetInt32() != 1))
            throw new InvalidDataException($"结算与计划不符。预计 {expected} 单局三星，识别为 {code}，请核对游戏。");
        var items = new Dictionary<string, int>();
        foreach (var drop in details.GetProperty("drops").EnumerateArray())
        {
            string key = drop.GetProperty("itemId").GetString()!;
            int quantity = drop.GetProperty("quantity").GetInt32();
            if (string.IsNullOrWhiteSpace(key) || quantity is < 0 or > 1_000_000 ||
                (drop.TryGetProperty("dropType", out var type) && type.GetString() == "UNKNOWN_DROP"))
                throw new InvalidDataException("掉落物品或数量无法确认，已暂停。请核对仓库。");
            if (data.Catalog.Items.ContainsKey(key) && quantity > 0)
                items[key] = items.GetValueOrDefault(key) + quantity;
        }
        // The currency row may be omitted from the item tiles. Only completed
        // 3-star CE stages have a fixed floor that is counted here.
        if (code is "CE-5" or "CE-6") items[Catalog.Lmd] = Math.Max(items.GetValueOrDefault(Catalog.Lmd), Planner.FixedLmd(code));
        return new(code, items);
    }
}

public sealed class Session(GameData data, Planner planner, Profile initial)
{
    private readonly Queue<Step> _before = new();
    private Step? _pending;
    private bool _started;
    private bool _claimed;
    private bool _outOfSanity;
    public Profile Profile { get; private set; } = initial;
    public int Spent { get; private set; }
    public int Runs { get; private set; }
    public string Reason { get; private set; } = "";

    public Step? Next(DateTimeOffset now)
    {
        if (_pending != null) throw new InvalidOperationException("上一项任务尚未结算。");
        var daily = Profile.Daily;
        if (!_started)
        {
            _started = true;
            if (daily.Base) _before.Enqueue(Step.Base);
            if (daily.Friends) _before.Enqueue(Step.Friends);
        }
        if (_before.Count > 0) return _pending = _before.Dequeue();
        var plan = planner.Build(Profile, now, Spent, Runs);
        Reason = _outOfSanity ? "当前理智不足，已停止作战。" : plan.Reason;
        if (plan.Next != null && !_claimed && !_outOfSanity) return _pending = Step.Fight(plan.Next);
        if ((daily.Award || daily.SignIn) && !_claimed)
        {
            _claimed = true;
            return _pending = Step.Award(daily);
        }
        return null;
    }

    public void OutOfSanity()
    {
        if (_pending?.Code == null) throw new InvalidOperationException("非作战任务不能结算理智。");
        _pending = null;
        _outOfSanity = true;
    }

    public void Finish(Step step, Settlement? drop)
    {
        if (_pending != step || (step.Code != null) != (drop != null) || step.Code != drop?.Stage)
            throw new InvalidOperationException("任务与结算不匹配，停止执行。");
        if (drop != null)
        {
            var stock = new Dictionary<string, int>(Profile.Stock);
            foreach (var (id, quantity) in drop.Items)
                stock[id] = stock.GetValueOrDefault(id) + quantity;
            Profile = Profile with { Stock = stock };
            Spent += data.Stages[drop.Stage].Ap;
            Runs++;
        }
        _pending = null;
    }
}
