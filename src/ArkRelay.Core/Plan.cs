namespace ArkRelay.Core;

public sealed record CostLine(string Id, long Needed, long Owned, long Gap, string? BestStage, double? ExpectedAp);
public sealed record Craft(string Id, long Quantity, string Room, long Lmd);
public sealed record StageChoice(string Code, int Ap, string Item, double Rate, long Samples,
    long ExpectedRuns, double Benefit, bool Open, bool Allowed, bool Affordable);
public sealed record Plan(Dictionary<string, long> Costs, CostLine[] Missing, Craft[] Crafts,
    StageChoice[] Choices, string? Next, string Reason, int Weekday, long? EstimatedAp);
public sealed record ProjectedStage(string Code, int Runs, int Spent, Dictionary<string, double> AverageDrops);
public sealed record Projection(ProjectedStage[] Stages, int Runs, int Spent, string Reason, CostLine[] Remaining);
public sealed record ProjectedDay(DateOnly Date, int Weekday, Projection Plan);

public sealed class Planner
{
    private readonly Catalog _catalog;
    private readonly Dictionary<string, Stage> _stages;
    private readonly Dictionary<string, Dictionary<string, double>> _yields = [];
    private readonly Dictionary<string, (string Code, double Unit)> _farm = [];
    private readonly Dictionary<string, int> _depth = [];

    public Planner(GameData data)
    {
        _catalog = data.Catalog;
        _stages = data.Stages;
        foreach (var (code, stage) in data.Stages)
        {
            var rates = stage.Yields.ToDictionary(x => x.Key, x => (double)x.Value[0] / x.Value[1]);
            double xp = Catalog.Records.Sum(x => rates.GetValueOrDefault(x.Key) * x.Value);
            if (xp > 0) rates[Catalog.Xp] = xp;
            if (code is "CE-6" or "CE-5") rates[Catalog.Lmd] = FixedLmd(code);
            _yields.Add(code, rates);
            // A small allowlist must never turn an incidental drop into the
            // best known source. Compare to all stages before filtering.
            foreach (var (id, rate) in rates)
            {
                if (!UsefulDrop(code, id, rate)) continue;
                double cost = stage.Ap / rate;
                if (!_farm.TryGetValue(id, out var old) || cost < old.Unit)
                    _farm[id] = (code, cost);
            }
        }
        int Depth(string id)
        {
            if (_depth.TryGetValue(id, out var level))
                return level >= 0 ? level : throw new InvalidDataException($"配方存在循环 {id}。");
            _depth[id] = -1;
            return _depth[id] = _catalog.Recipes.TryGetValue(id, out var recipe)
                ? 1 + recipe.Parts.Keys.Max(Depth) : 0;
        }
        foreach (string id in _catalog.Items.Keys) Depth(id);
    }

    public static int FixedLmd(string code) => code switch
    {
        "CE-6" => 10000,
        "CE-5" => 7500,
        _ => throw new ArgumentException("该关没有固定的货物运送奖励。", nameof(code))
    };

    public Dictionary<string, long> Costs(Profile profile)
    {
        var total = profile.MaterialGoals.Where(x => x.Value > 0).ToDictionary(x => x.Key, x => (long)x.Value);
        void Add(string id, int n)
        {
            if (n != 0) total[id] = total.GetValueOrDefault(id) + n;
        }
        void Steps(Dictionary<string, int>[] steps, int from, int to)
        {
            for (int i = from; i < to; i++)
                foreach (var (id, n) in steps[i]) Add(id, n);
        }
        foreach (var (id, goal) in profile.Goals)
        {
            var op = _catalog.Operators[id];
            var current = profile.Roster.GetValueOrDefault(id) ?? new Progress();
            for (int phase = current.Elite; phase <= goal.Elite; phase++)
            {
                int from = phase == current.Elite ? current.Level : 1;
                int to = phase == goal.Elite ? goal.Level : op.Caps[phase];
                for (int level = from; level < to; level++)
                {
                    int already = phase == current.Elite && level == from ? current.Xp : 0;
                    int exp = _catalog.Experience[phase][level - 1];
                    int lmd = _catalog.UpgradeLmd[phase][level - 1];
                    Add(Catalog.Xp, exp - already);
                    Add(Catalog.Lmd, (int)Math.Ceiling((double)lmd * (exp - already) / exp));
                }
            }
            Steps(op.Promotions, current.Elite, goal.Elite);
            Steps(op.Upgrades, current.Skill - 1, goal.Skill - 1);
            for (int i = 0; i < op.Skills.Length; i++)
                Steps(op.Skills[i].Costs, current.Mastery[i], goal.Mastery[i]);
            foreach (var module in op.Modules)
                Steps(module.Costs, current.Modules.GetValueOrDefault(module.Id), goal.Modules.GetValueOrDefault(module.Id));
        }
        return total;
    }

    public Plan Build(Profile profile, DateTimeOffset now, int spent = 0, int runs = 0)
    {
        int day = GameData.Weekday(now);
        Daily daily = profile.Daily;
        bool allOpen = daily.AllOpenOn == GameData.GameDate(now);
        var allowed = daily.Allowed.ToHashSet();
        var costs = Costs(profile);
        var demand = new Dictionary<string, long>(costs);
        var crafts = new List<Craft>();
        var missing = new List<CostLine>();
        long Owned(string id) => id == Catalog.Xp
            ? Catalog.Records.Sum(x => Math.Max(0, profile.Stock.GetValueOrDefault(x.Key) - demand.GetValueOrDefault(x.Key)) * x.Value)
            : profile.Stock.GetValueOrDefault(id);
        double Direct(string id) => _farm.TryGetValue(id, out var best) ? best.Unit : double.PositiveInfinity;
        var value = new Dictionary<string, double>();
        foreach (var (id, _) in _depth.OrderBy(p => p.Value))
        {
            value[id] = Direct(id);
            if (_catalog.Recipes.TryGetValue(id, out var recipe))
                value[id] = Math.Min(value[id], recipe.Parts.Sum(p => p.Value * value[p.Key]) + recipe.Lmd / 277.77778);
        }
        // Expand the combined bill from high tiers downwards. A lower-tier
        // balance is reserved for all of its parents before being spent once.
        foreach (var id in _depth.Keys.Where(k => k != Catalog.Lmd).OrderByDescending(k => _depth[k])
                     .Append(Catalog.Xp).Append(Catalog.Lmd))
        {
            long needed = demand.GetValueOrDefault(id);
            if (needed == 0) continue;
            long owned = Owned(id);
            long gap = needed - owned;
            if (gap <= 0) continue;
            if (_catalog.Recipes.TryGetValue(id, out var recipe))
            {
                long count = gap;
                if (_farm.ContainsKey(id))
                {
                    // The estimated cost is piecewise linear. Check the stock
                    // breakpoints rather than looping once per missing item.
                    long Spare(string part) => Math.Max(0, Owned(part) - demand.GetValueOrDefault(part));
                    var points = recipe.Parts.SelectMany(x =>
                        new[] { Spare(x.Key) / x.Value, Spare(x.Key) / x.Value + 1 }).Append(0).Append(gap);
                    count = points.Where(n => n <= gap).OrderBy(n =>
                        (gap - n) * Direct(id) + n * recipe.Lmd / 277.77778 +
                        recipe.Parts.Sum(x =>
                        {
                            long extra = n * x.Value - Spare(x.Key);
                            return extra <= 0 ? 0 : extra * value[x.Key];
                        })).ThenByDescending(n => n).First();
                }
                if (count > 0)
                {
                    crafts.Add(new(id, count, recipe.Room, count * recipe.Lmd));
                    foreach (var (part, units) in recipe.Parts)
                        demand[part] = demand.GetValueOrDefault(part) + count * units;
                    demand[Catalog.Lmd] = demand.GetValueOrDefault(Catalog.Lmd) + count * recipe.Lmd;
                    gap -= count;
                }
            }
            if (gap > 0)
                missing.Add(new(id, gap + owned, owned, gap, _farm.GetValueOrDefault(id).Code,
                    _farm.ContainsKey(id) ? gap * Direct(id) : null));
        }
        crafts.Reverse();
        var choices = new List<StageChoice>();
        foreach (var (code, stage) in _stages)
        {
            var rates = _yields[code];
            var contributions = missing.Where(m => _farm.ContainsKey(m.Id) && rates.TryGetValue(m.Id, out var rate)
                    && UsefulDrop(code, m.Id, rate) && stage.Ap / rate <= 1.6 * Direct(m.Id))
                .Select(m => (Line: m, Score: Math.Min(m.Gap, rates[m.Id]) * Direct(m.Id) / stage.Ap))
                .OrderByDescending(x => x.Score).ToArray();
            if (contributions.Length == 0) continue;
            var main = contributions[0].Line;
            var yields = rates[main.Id];
            long samples = stage.Yields.TryGetValue(main.Id, out var pair) ? pair[1] : 0;
            choices.Add(new(code, stage.Ap, main.Id, yields, samples, (long)Math.Ceiling(main.Gap / yields),
                Math.Round(contributions.Sum(x => x.Score), 5), allOpen || stage.Open(day),
                allowed.Contains(code), stage.Ap <= daily.Budget - spent));
        }
        var ranked = choices.OrderByDescending(x => x.Allowed).ThenByDescending(x => x.Open)
            .ThenByDescending(x => x.Affordable).ThenByDescending(x => x.Benefit)
            .ThenBy(x => x.Ap).ThenBy(x => x.Code, StringComparer.Ordinal).ToArray();
        string? next = null;
        string reason;
        if (runs >= daily.MaxRuns) reason = "已达到本次作战次数上限。";
        else if (daily.Mode == "off") reason = "本次只做日常，不消耗理智。";
        else if (daily.Mode == "fixed")
        {
            var stage = _stages[daily.Stage];
            if (!allOpen && !stage.Open(day)) reason = $"{daily.Stage} 今天按常规排期关闭。";
            else if (stage.Ap > daily.Budget - spent) reason = "剩余预算不足一局。";
            else
            {
                next = daily.Stage;
                reason = $"按指定关卡执行，每局消耗 {stage.Ap} 理智。";
            }
        }
        else if (costs.Count == 0) reason = "尚无待完成的养成或材料目标。";
        else if (missing.Count == 0) reason = crafts.Count == 0 ? "材料已齐，无需作战。" : "库存足够合成，请按清单加工。";
        else if (allowed.Count == 0) reason = "请勾选已开启代理的关卡。";
        else if (!profile.StockConfirmed) reason = "请先核对仓库，确认本次计算所用的库存。";
        else if (ranked.FirstOrDefault(x => x.Allowed && x.Open && x.Affordable) is { } pick)
        {
            next = pick.Code;
            reason = $"优先补充{_catalog.Name(pick.Item)}，每局后按掉落重算。";
        }
        else if (!ranked.Any(x => x.Allowed)) reason = "剩余缺口无法通过已选关卡有效补齐，请检查关卡或手动获取。";
        else if (!ranked.Any(x => x.Allowed && x.Open)) reason = "所需关卡今天按常规排期关闭。";
        else reason = "剩余预算不足一局。";
        return new(costs, missing.ToArray(), crafts.ToArray(), ranked, next, reason, day,
            missing.Any(m => m.ExpectedAp is null) ? null : (long)Math.Ceiling(missing.Sum(m => m.ExpectedAp!.Value)));
    }

    public Projection Project(Profile profile, DateTimeOffset now) =>
        Simulate(profile with { Stock = new(profile.Stock) }, now, []);

    public ProjectedDay[] ProjectWeek(Profile profile, DateTimeOffset now)
    {
        var draft = profile with { Stock = new(profile.Stock) };
        var fractions = new Dictionary<string, double>();
        var days = new ProjectedDay[7];
        for (int offset = 0; offset < days.Length; offset++)
        {
            var date = now.AddDays(offset);
            days[offset] = new(GameData.GameDate(date), GameData.Weekday(date), Simulate(draft, date, fractions));
        }
        return days;
    }

    private Projection Simulate(Profile draft, DateTimeOffset now, Dictionary<string, double> bank)
    {
        // Fractional average drops carry over between runs and days. Only
        // full units can satisfy a recipe, just as with a real settlement.
        var counts = new Dictionary<string, int>();
        int spent = 0, runs = 0;
        Plan plan = Build(draft, now);
        while (plan.Next is { } code)
        {
            foreach (var (item, rate) in _yields[code])
            {
                if (item == Catalog.Xp) continue; // Already represented by the four record items.
                double total = bank.GetValueOrDefault(item) + rate;
                int units = (int)Math.Floor(total + 1e-9);
                bank[item] = total - units;
                draft.Stock[item] = draft.Stock.GetValueOrDefault(item) + units;
            }
            counts[code] = counts.GetValueOrDefault(code) + 1;
            spent += _stages[code].Ap;
            runs++;
            plan = Build(draft, now, spent, runs);
        }
        var stages = counts.Select(pair => new ProjectedStage(pair.Key, pair.Value, _stages[pair.Key].Ap * pair.Value,
            _yields[pair.Key].Where(x => x.Key != Catalog.Xp)
                .ToDictionary(x => x.Key, x => x.Value * pair.Value))).ToArray();
        return new(stages, runs, spent, plan.Reason, plan.Missing);
    }

    // Tiny incidental drops should not turn into a recommendation to farm
    // unrelated stages, e.g. 1-7 for EXP when LS stages aren't unlocked.
    private static bool UsefulDrop(string code, string id, double rate) =>
        id == Catalog.Xp ? code.StartsWith("LS-", StringComparison.Ordinal) : rate >= 0.03;
}
