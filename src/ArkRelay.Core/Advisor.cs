namespace ArkRelay.Core;

public sealed record PullRequest
{
    public string Target { get; init; } = "";
    public string Pool { get; init; } = "single";
    public int Orundum { get; init; }
    public int Tickets { get; init; }
    public int Reserve { get; init; }
    public int Pity { get; init; }
    public int Misses { get; init; }
    public int Share { get; init; } = 35;

    public void Validate(Catalog catalog)
    {
        if (Target != "" && (!catalog.Operators.TryGetValue(Target, out var op) || op.Rarity != 6))
            throw new InvalidDataException("请选择目标六星干员。");
        if (Pool is not ("single" or "custom") || Share is < 1 or > 100 ||
            Pity is < 0 or > 98 || Misses is < 0 or > 248 ||
            (Pool == "single" && Misses > 150 && Pity < Misses - 150))
            throw new InvalidDataException("请核对寻访类型、垫抽数和本池未获得目标的次数。");
        if (Orundum is < 0 or > 60_000_000 || Tickets is < 0 or > 100_000 || Reserve is < 0 or > 200_000)
            throw new InvalidDataException("合成玉、可用寻访券或预留数量超出范围。");
    }

    public PullForecast Forecast()
    {
        int total = Orundum / 600 + Tickets;
        int available = Math.Max(0, total - Reserve);
        double[] mass = new double[99];
        mass[Pity] = 1;
        double noSix = 1, targetAtBudget = 0, sixAtBudget = 0;
        int? median = null, high = null;
        var points = new List<Probability>();
        // Hold only probability mass on paths which have not got the target.
        // A different 6-star resets pity, but keeps the single-UP miss count.
        for (int n = 1; n <= 600; n++)
        {
            var next = new double[99];
            double share = Pool == "single" ? (Misses + n - 1 >= 150 ? 1 : 0.5) : Share / 100d;
            for (int p = 0; p < mass.Length; p++)
            {
                double six = SixRate(p);
                next[0] += mass[p] * six * (1 - share);
                if (p < 98) next[p + 1] += mass[p] * (1 - six);
            }
            mass = next;
            noSix *= 1 - SixRate(Pity + n - 1);
            double target = Math.Clamp(1 - mass.Sum(), 0, 1);
            if (target >= 0.5) median ??= n;
            if (target >= 0.9) high ??= n;
            if (n == Math.Min(600, available))
            {
                targetAtBudget = target;
                sixAtBudget = 1 - noSix;
            }
            if (n <= 300 && (n % 5 == 0 || n == available)) points.Add(new(n, target, 1 - noSix));
        }
        return new(total, available, Math.Min(available, 600), targetAtBudget, sixAtBudget, median, high, points.ToArray());
    }

    private static double SixRate(int failed) => Math.Min(1, 0.02 * (1 + Math.Max(0, failed - 49)));
}

public sealed record Probability(int Pulls, double Target, double AnySix);
public sealed record PullForecast(int Total, int Available, int Modeled, double Target, double AnySix,
    int? Median, int? High, Probability[] Curve);
public sealed record RoleCheck(string Job, int Desired, int Ready, string[] Members);
public sealed record Capability(string Tag, string[] Ready, string[] Other);
public sealed record TargetFit(string[] SameBranch, string[] NewTags);
public sealed record Recommendation(string Id, string Reason, Progress Target);
public sealed record Advice(RoleCheck[] Roles, string[] Squad, Recommendation[] Suggestions,
    PullForecast Forecast, string PullAdvice, Capability[] Capabilities, TargetFit? Fit);

public static class Advisor
{
    // Baseline for a balanced early story squad. Specialist/support slots
    // are flexible, e.g. a map that needs displacement overrides this list.
    private static readonly (string Job, int Count)[] Slots =
    [
        ("先锋", 2), ("重装", 2), ("医疗", 2), ("狙击", 2), ("术师", 1), ("近卫", 1), ("辅助", 1), ("特种", 1)
    ];

    public static Advice Evaluate(Profile profile, Catalog catalog)
    {
        var roster = profile.Roster;
        var ops = catalog.Operators;
        var team = new List<string>();
        var suggestions = new List<Recommendation>();
        var checks = new List<RoleCheck>();
        bool Ready(string id) => roster[id] is { Elite: >= 1, Skill: >= 4 };
        int Prepared(string id)
        {
            var p = roster[id];
            return p.Elite * 120 + p.Level + p.Skill * 6 + p.Mastery.Max() * 6 + ops[id].Rarity;
        }
        var sorted = roster.Keys.OrderByDescending(Prepared).ThenBy(x => x, StringComparer.Ordinal).ToArray();
        foreach (var (job, count) in Slots)
        {
            var members = sorted.Where(id => ops[id].Job == job).ToArray();
            int ready = members.Count(Ready);
            checks.Add(new(job, count, ready, members));
            team.AddRange(members.Take(count));
            if (ready >= count) continue;
            var pick = members.Where(id => !Ready(id) && ops[id].Caps.Length >= 2)
                .OrderByDescending(id => Prepared(id) - Math.Max(0, ops[id].Rarity - 4) * 8).FirstOrDefault();
            if (pick == null) continue;
            var current = roster[pick];
            var target = current with
            {
                Elite = Math.Max(1, current.Elite),
                Level = current.Elite > 1 ? current.Level : Math.Max(30, current.Elite == 0 ? 1 : current.Level),
                Skill = Math.Max(current.Skill, 4), Xp = 0
            };
            suggestions.Add(new(pick, $"已达精一且技能 4 级的{job}有 {ready}/{count} 名，先补齐常规队伍。", target));
        }
        team.AddRange(sorted.Except(team).Take(12 - team.Count).ToArray());
        string[] tags = ["费用回复", "防护", "治疗", "群攻", "控场", "削弱", "快速复活", "位移", "元素"];
        var skills = tags.Select(tag =>
        {
            var members = sorted.Where(id => ops[id].Tags.Contains(tag)).ToArray();
            return new Capability(tag, members.Where(Ready).ToArray(), members.Where(id => !Ready(id)).ToArray());
        }).ToArray();
        var forecast = profile.Pulls.Forecast();
        string name = profile.Pulls.Target;
        TargetFit? fit = null;
        if (name.Length > 0)
        {
            var target = ops[name];
            var sameBranch = sorted.Where(id => id != name && ops[id].Branch == target.Branch).ToArray();
            var covered = sorted.Where(Ready).SelectMany(id => ops[id].Tags).ToHashSet();
            fit = new(sameBranch, target.Tags.Where(tag => tag != "新手" && !covered.Contains(tag)).ToArray());
        }
        string note;
        if (forecast.Available == 0) note = "扣除预留后没有可用抽数，建议保留资源。";
        else if (name == "") note = "选定想抽的六星后，可以结合已有职业覆盖评估补强价值。";
        else if (roster.ContainsKey(name)) note = $"已持有{ops[name].Name}。若以补齐队伍为目标，建议优先留给未拥有的干员。";
        else if (roster.Count == 0) note = "尚无干员档案，暂只能评估预算和概率。";
        else
        {
            var role = checks.Single(x => x.Job == ops[name].Job);
            note = role.Ready >= role.Desired
                ? $"{role.Job}已有 {role.Ready} 名达到基础练度，常规队伍不缺这个职业。先比较技能机制，再考虑投入。"
                : $"{role.Job}达到基础练度的有 {role.Ready}/{role.Desired} 名。{ops[name].Name}可作为补强候选，先比较已有低练干员。";
        }
        if (forecast is { Available: > 0, Target: < 0.5 }) note += " 当前预算下抽不到目标的概率更高。";
        return new(checks.ToArray(), team.ToArray(), suggestions.Take(4).ToArray(), forecast, note, skills, fit);
    }
}
