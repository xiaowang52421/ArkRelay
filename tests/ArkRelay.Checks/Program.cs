using ArkRelay.Core;
using System.Text.Json;

var data = new GameData(Path.Combine(AppContext.BaseDirectory, "data"));
var planner = new Planner(data);
var now = DateTimeOffset.Parse("2026-12-15T12:00:00+08:00");
int passed = 0;
void Check(string name, bool ok)
{
    if (!ok) throw new InvalidOperationException($"FAILED: {name}");
    passed++;
}
void Reject<T>(string name, Action action) where T : Exception
{
    try { action(); }
    catch (T) { passed++; return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}: {name}");
}

const string Exu = "char_103_angel", Amiya = "char_002_amiya", Rock = "30012";
Check("UTC+8 before reset", GameData.Weekday(DateTimeOffset.Parse("2026-12-14T19:59:59Z")) == 1);
Check("UTC+8 after reset", GameData.Weekday(DateTimeOffset.Parse("2026-12-14T20:00:00Z")) == 2);
Check("weekly resource rotation", data.Stages["CE-6"].Open(2) && !data.Stages["CE-6"].Open(1));
Check("large samples are not truncated", data.Stages["1-7"].Yields[Rock][1] > int.MaxValue);
Check("default daily does not spend", planner.Build(new(), now).Next == null);

var e2 = new Profile { Goals = new() { [Exu] = new() { Elite = 2 } } };
var bill = planner.Costs(e2);
Check("six star E2 EXP", bill[Catalog.Xp] == 361400);
Check("six star E2 LMD", bill[Catalog.Lmd] == 589841);
Check("six star E2 chip", bill["3243"] == 4 && bill["3241"] == 5 && bill[Rock] == 12);
var partiallyLeveled = e2 with { Roster = new() { [Exu] = new() { Xp = 50 } } };
Check("partial level", planner.Costs(partiallyLeveled)[Catalog.Xp] == 361350);
var skill = new Profile
{
    Roster = new() { [Amiya] = new() { Elite = 2, Level = 50, Skill = 7, Mastery = [0, 0, 2] } },
    Goals = new() { [Amiya] = new() { Elite = 2, Level = 50, Skill = 7, Mastery = [0, 0, 3],
        Modules = new() { ["uniequip_002_amiya"] = 1 } } }
};
skill.Validate(data);
var mastery = planner.Costs(skill);
Check("mastery plus module", mastery["3303"] == 10 && mastery["mod_unlock_token"] == 2 &&
    mastery[Catalog.Lmd] == 40000 && mastery["30034"] == 7);
Reject<InvalidDataException>("elite cap", () => (e2 with { Goals = new() { [Amiya] = new() { Level = 99 } } }).Validate(data));
Reject<InvalidDataException>("locked mastery", () => (e2 with { Goals = new() { [Amiya] = new() { Mastery = [1, 0, 0] } } }).Validate(data));

foreach (var (id, op) in data.Catalog.Operators)
{
    var progress = new Progress
    {
        Elite = op.Caps.Length - 1, Level = op.Caps.Last(), Skill = op.Upgrades.Length + 1,
        Mastery = op.Skills.Select(s => s.Costs.Length).Concat([0, 0, 0]).Take(3).ToArray(),
        Modules = op.Modules.ToDictionary(m => m.Id, m => m.Costs.Length)
    };
    var profile = new Profile { Goals = new() { [id] = progress } };
    profile.Validate(data);
    Check($"all upgrades {id}", planner.Costs(profile).Values.All(n => n > 0));
    Check($"already achieved {id}", planner.Costs(profile with { Roster = profile.Goals }).Count == 0);
}

var planProfile = new Profile
{
    MaterialGoals = new() { ["30013"] = 2, [Rock] = 1 },
    Stock = new() { [Rock] = 4, ["30013"] = 1, [Catalog.Lmd] = 200 },
    Daily = new() { Mode = "goal", Allowed = ["1-7"], MaxRuns = 5, Budget = 30 },
    StockConfirmed = true
};
var plan = planner.Build(planProfile, now);
Check("combine direct and crafted demand", plan.Missing.Single() is { Id: Rock, Gap: 2 });
Check("crafting charged once", plan.Crafts.Single() is { Id: "30013", Quantity: 1, Lmd: 200 });
Check("allowed farming", plan.Next == "1-7" && plan.Choices[0].Rate > 1);
var sugar = planProfile with { MaterialGoals = new() { ["30021"] = 10 } };
var sugarPlan = planner.Build(sugar, now);
Check("never farm 1-7 just for sugar", sugarPlan.Next == null && sugarPlan.Choices.All(c => c.Code != "1-7"));
Check("suggest useful locked stages", sugarPlan.Choices.Length > 0 && !sugarPlan.Choices[0].Allowed);
var mixed = sugar with { MaterialGoals = new() { [Rock] = 6, ["30021"] = 10 } };
var rockThenStop = planner.Build(mixed, now);
Check("prioritize useful yield", rockThenStop.Next == "1-7" && rockThenStop.Choices[0].Item == Rock);
Check("stop for unselected gaps", planner.Build(mixed with { Stock = new() { [Rock] = 6 } }, now).Next == null);
Check("stock estimates unaffected by permissions",
    rockThenStop.Missing.SequenceEqual(planner.Build(mixed with { Daily = new() }, now).Missing));
var expected = planner.Project(planProfile, now);
Check("preflight estimated crafting", expected is { Runs: 2, Spent: 12, Remaining.Length: 0 });
Check("preflight includes secondary drops", expected.Stages.Single().AverageDrops[Rock] is > 2 and < 3);
Check("preflight leaves inventory unchanged", planProfile.Stock[Rock] == 4 && planProfile.Stock.Count == 3);
var fixedCost = planner.Project(new() { Daily = new() { Mode = "fixed", Budget = 20, MaxRuns = 8 } }, now);
Check("fixed stage leaves unspendable AP", fixedCost is { Runs: 3, Spent: 18 });
Check("projection honors permission", planner.Project(sugar, now).Runs == 0);
var walkthrough = new Profile
{
    MaterialGoals = new() { [Rock] = 12 }, Stock = new() { [Rock] = 3 }, StockConfirmed = true,
    Daily = new() { Mode = "goal", Allowed = ["1-7"] }
};
Check("offline walkthrough starts with nine rocks missing", planner.Build(walkthrough, now).Missing.Single() is { Id: Rock, Gap: 9 });
Check("offline walkthrough respects six runs", planner.Project(walkthrough, now) is
    { Runs: 6, Spent: 36, Stages.Length: 1 } && walkthrough.Stock[Rock] == 3);
var pairPlan = new Profile
{
    StockConfirmed = true,
    MaterialGoals = new() { [Rock] = 2, [Catalog.Lmd] = 10000 },
    Daily = new() { Mode = "goal", Allowed = ["CE-6", "1-7"], MaxRuns = 8, Budget = 100 }
};
Check("project switches stage after covering a gap", planner.Project(pairPlan, now) is
    { Stages.Length: 2, Runs: 3, Spent: 48, Remaining.Length: 0 });
Check("project respects the weekday", planner.Project(pairPlan, now.AddDays(-1)) is
    { Stages.Length: 1, Runs: 2, Spent: 12, Remaining.Length: 1 });
var week = planner.ProjectWeek(pairPlan, now.AddDays(-1));
Check("week uses CN game dates", week.Length == 7 && week[0].Date == new DateOnly(2026,12,14) && week[6].Weekday == 7);
Check("farm available material then wait for open day",
    week[0].Plan.Stages.Single().Code == "1-7" && week[1].Plan.Stages.Single().Code == "CE-6");
Check("stop when all needs are covered", week[1].Plan.Remaining.Length == 0 && week.Skip(2).All(d => d.Plan.Runs == 0));
Check("no mutation across week", pairPlan.Stock.Count == 0);
var onePerDay = walkthrough with { Daily = walkthrough.Daily with { Budget = 6 } };
var trickle = planner.ProjectWeek(onePerDay, now);
Check("weekly budgets reset, fractional items accumulate", trickle.All(d => d.Plan.Spent == 6)
    && trickle.Last().Plan.Remaining.Single() is { Id: Rock, Gap: 1 } && walkthrough.Stock[Rock] == 3);
var expired = planner.ProjectWeek(new() { Daily = new() { Mode = "fixed", Stage = "CE-6",
    AllOpenOn = GameData.GameDate(now.AddDays(-1)), MaxRuns = 1 } }, now.AddDays(-1));
Check("all-open confirmation only on first day", expired[0].Plan.Runs == 1 && expired[1].Plan.Runs == 1 && expired[2].Plan.Runs == 0);
Check("insufficient budget", planner.Build(planProfile, now, spent: 25).Next == null);
Check("run limit", planner.Build(planProfile, now, runs: 5).Next == null);
Check("unverified stock", planner.Build(planProfile with { StockConfirmed = false }, now).Next == null);
Check("no allowlist", planner.Build(planProfile with { Daily = new() { Mode = "goal" } }, now).Next == null);
Check("closed fixed stage", planner.Build(new() { Daily = new() { Stage = "CE-6", Mode = "fixed" } }, now.AddDays(-1)).Next == null);
var eventOverride = new Profile { Daily = new() { Stage = "CE-6", Mode = "fixed", AllOpenOn = GameData.GameDate(now.AddDays(-1)) } };
Check("allowed event override", planner.Build(eventOverride, now.AddDays(-1)).Next == "CE-6");
Check("event override expires at reset", planner.Build(eventOverride, now.AddDays(1)).Next == null);
Reject<JsonException>("empty file is not a profile", () => Json.Read<Profile>("{}"));
Reject<JsonException>("duplicate dictionary key", () => Json.Read<Dictionary<string,int>>("""{"30012":1,"30012":27}"""));
Reject<InvalidDataException>("unknown stage", () => new Profile { Daily = new() { Stage = "???", Mode = "fixed" } }.Validate(data));
Reject<InvalidDataException>("negative stock", () => new Profile { Stock = new() { [Rock] = -1 } }.Validate(data));

var session = new Session(data, planner, planProfile);
Check("base first", session.Next(now) == Step.Base);
Reject<InvalidOperationException>("do not duplicate", () => session.Next(now));
session.Finish(Step.Base, null);
Check("friends second", session.Next(now) == Step.Friends);
session.Finish(Step.Friends, null);
var fight = session.Next(now)!;
Check("fight after friends", fight == Step.Fight("1-7"));
using (var doc = JsonDocument.Parse(fight.Parameters))
{
    var p = doc.RootElement;
    Check("no refills", p.GetProperty("stone").GetInt32() == 0 && p.GetProperty("medicine").GetInt32() == 0
        && p.GetProperty("medicine_expire_days").GetInt32() == 0);
    Check("single run", p.GetProperty("times").GetInt32() == 1 && p.GetProperty("series").GetInt32() == 1);
}
Reject<InvalidOperationException>("no settlement", () => session.Finish(fight, null));
JsonElement Parse(string json) => JsonSerializer.Deserialize<JsonElement>(json);
var result = Parse("""{"stars":3,"cur_times":1,"stage":{"stageCode":"1-7"},"drops":[{"itemId":"30012","quantity":2}]}""");
var drop = Settlement.Read(result, "1-7", data);
Reject<InvalidDataException>("wrong stage", () => Settlement.Read(result, "1-6", data));
Reject<InvalidDataException>("partial clear", () => Settlement.Read(Parse("""{"stars":2,"stage":{"stageCode":"1-7"},"drops":[]}"""),"1-7",data));
Reject<InvalidDataException>("unexpected series", () => Settlement.Read(Parse("""{"stars":3,"cur_times":2,"stage":{"stageCode":"1-7"},"drops":[]}"""),"1-7",data));
Reject<InvalidDataException>("unidentified drop", () => Settlement.Read(Parse("""{"stars":3,"stage":{"stageCode":"1-7"},"drops":[{"itemId":"","quantity":1}]}"""),"1-7",data));
Reject<InvalidDataException>("unknown drop type", () => Settlement.Read(Parse("""{"stars":3,"stage":{"stageCode":"1-7"},"drops":[{"itemId":"30012","quantity":1,"dropType":"UNKNOWN_DROP"}]}"""),"1-7",data));
session.Finish(fight, drop);
Check("goal reached after one fight", session.Spent == 6 && session.Runs == 1 && session.Profile.Stock[Rock] == 6);
Check("preserve input snapshot", planProfile.Stock[Rock] == 4);
Check("claim last", session.Next(now)?.Kind == "Award");
session.Finish(Step.Award(planProfile.Daily), null);
Check("stop when ready", session.Next(now) == null);
Reject<InvalidOperationException>("replayed settlement", () => session.Finish(fight, drop));
var shortSession = new Session(data, planner, planProfile with { Daily = planProfile.Daily with { Base = false, Friends = false } });
Check("attempt on stocked profile", shortSession.Next(now) == Step.Fight("1-7"));
shortSession.OutOfSanity();
Check("insufficient sanity still permits awards", shortSession.Next(now)?.Kind == "Award");
shortSession.Finish(Step.Award(planProfile.Daily), null);
Check("do not recharge", shortSession.Next(now) == null && shortSession.Spent == 0 && shortSession.Runs == 0);

var scan = ScanResult.Parse(Parse("""{"done":true,"data":"{\"30012\":34,\"4003\":1800,\"not_planned\":6}"}"""), Step.Depot, data.Catalog);
var merged = scan.Merge(planProfile);
Check("scan merges known inventory", merged.Stock[Rock] == 34 && merged.Stock[Catalog.Lmd] == 200 &&
    !merged.StockConfirmed && merged.Pulls.Orundum == 1800 && !merged.Stock.ContainsKey("not_planned"));
Reject<InvalidDataException>("partial scan", () => ScanResult.Parse(Parse("""{"done":false}"""), Step.Depot, data.Catalog));
var roster = ScanResult.Parse(Parse("""{"done":true,"own_opers":[{"id":"char_002_amiya","elite":2,"level":55}]}"""), Step.Roster, data.Catalog);
Check("preserve manually confirmed mastery", roster.Merge(skill).Roster[Amiya] is { Level: 55, Mastery: [0, 0, 2] });
Check("profile roundtrip", Json.Write(Json.Read<Profile>(Json.Write(merged))) == Json.Write(merged));
Check("reserve pulls", new PullRequest { Orundum = 1200, Tickets = 3, Reserve = 5 }.Forecast().Available == 0);
Check("single-up first pull", Math.Abs(new PullRequest { Tickets = 1 }.Forecast().Target - 0.01) < 1e-10);
Check("soft pity", Math.Abs(new PullRequest { Tickets = 1, Pity = 50 }.Forecast().AnySix - 0.04) < 1e-10);
Check("hard pity off-banner", new PullRequest { Tickets = 1, Pity = 98 }.Forecast().Target == 0.5);
Check("directional guarantee", new PullRequest { Tickets = 1, Pity = 98, Misses = 150 }.Forecast().Target == 1);
Check("guaranteed by 249", new PullRequest { Tickets = 249 }.Forecast().Target == 1);
Check("custom pool", new PullRequest { Tickets = 1, Pool = "custom", Share = 35, Pity = 98 }.Forecast().Target == 0.35);
Check("team without duplicates", Advisor.Evaluate(skill, data.Catalog).Squad.SequenceEqual([Amiya]));
var archer = new Profile
{
    Roster = new() { ["char_124_kroos"] = new() { Elite = 1, Skill = 4 }, ["char_102_texas"] = new() },
    Pulls = new() { Target = Exu, Tickets = 20 }
};
var archerAdvice = Advisor.Evaluate(archer, data.Catalog);
Check("same branch shown", archerAdvice.Fit!.SameBranch.SequenceEqual(["char_124_kroos"]));
Check("tag overlap", archerAdvice.Fit.NewTags.Length == 0);
Check("untapped abilities", archerAdvice.Capabilities.Single(t => t.Tag == "费用回复") is { Ready.Length: 0, Other.Length: 1 });
Check("new ability identified", Advisor.Evaluate(archer with { Pulls = new() { Target = "char_147_shining" } },
    data.Catalog).Fit!.NewTags.Contains("治疗"));
Console.WriteLine($"{passed} checks passed. {data.Catalog.Operators.Count} operators, {data.Stages.Count} stages.");
