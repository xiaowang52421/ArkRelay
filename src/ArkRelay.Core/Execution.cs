namespace ArkRelay.Core;

public sealed record Step(string Kind, string Title, string? Code = null)
{
    public static readonly Step Base = new("Base", "基建收菜");
    public static readonly Step Friends = new("Friends", "访问好友");
    public static readonly Step Depot = new("Depot", "识别仓库");
    public static readonly Step Roster = new("Roster", "识别干员");

    public static Step Award(Daily daily) => new("Award", daily.Award ? "领取日常奖励" : "活动签到");
    public static Step Fight(string code) => new("Fight", $"代理作战 {code}", code);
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

    public static ScanResult ImportStock(string json, Catalog catalog)
    {
        var raw = Json.Read<Dictionary<string, int>>(json);
        if (raw.Values.Any(q => q is < 0 or > 1_000_000_000))
            throw new InvalidDataException("库存数量异常，请核对文件。");
        var relevant = raw.Where(p => catalog.Items.ContainsKey(p.Key)).ToDictionary();
        if (relevant.Count == 0) throw new InvalidDataException("文件中没有规划所用的材料。");
        int? orundum = raw.TryGetValue("4003", out int amount) && amount <= 60_000_000 ? amount : null;
        return new(relevant, null, orundum, []);
    }
}

public sealed record Settlement(string Stage, Dictionary<string, int> Items);

public sealed class Session(GameData data, Planner planner, Profile initial, bool startAtStage = false)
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
        if (!startAtStage && _before.Count > 0) return _pending = _before.Dequeue();
        var plan = planner.Build(Profile, now, Spent, Runs);
        Reason = _outOfSanity ? "当前理智不足，已停止作战。" : plan.Reason;
        if (plan.Next != null && !_claimed && !_outOfSanity) return _pending = Step.Fight(plan.Next);
        if (_before.Count > 0) return _pending = _before.Dequeue();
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
