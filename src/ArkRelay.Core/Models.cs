using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArkRelay.Core;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public static T Read<T>(string text) where T : class =>
        JsonSerializer.Deserialize<T>(text, Options) ?? throw new JsonException("文件中没有有效内容。");

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
}

public sealed record Skill(string Name, Dictionary<string, int>[] Costs);
public sealed record Module(string Id, string Name, int Level, Dictionary<string, int>[] Costs);
public sealed record Operator(string Name, int Rarity, string Job, string Branch, string Position, string[] Tags, int[] Caps,
    Dictionary<string, int>[] Promotions, Dictionary<string, int>[] Upgrades, Skill[] Skills, Module[] Modules);
public sealed record Recipe(Dictionary<string, int> Parts, int Lmd, string Room);
public sealed record DropRange(int Lower, int Upper, int[]? Exceptions = null)
{
    public bool Contains(int amount) => amount >= Lower && amount <= Upper && Exceptions?.Contains(amount) != true;
}
public sealed record Stage(string Id, int Ap, string Days, Dictionary<string, long[]> Yields, Dictionary<string, DropRange> Bounds)
{
    public bool Open(int weekday) => Days.Contains((char)('0' + weekday));

    public void VerifyDrops(IReadOnlyDictionary<string, int> amounts, Catalog catalog)
    {
        foreach (var (id, range) in Bounds)
        {
            int amount = amounts.GetValueOrDefault(id);
            if (!range.Contains(amount))
                throw new InvalidDataException($"{catalog.Name(id)}的数量 {amount} 与单局奖励不符，请核对结算。");
        }
        if (amounts.Keys.Any(id => !Bounds.ContainsKey(id)))
            throw new InvalidDataException("结算包含未确认的物品，请核对仓库。");
        if (Id.StartsWith("pro_", StringComparison.Ordinal) && amounts.Where(p => p.Key != Catalog.Lmd).Sum(p => p.Value) != 1)
            throw new InvalidDataException("芯片关应获得一枚芯片或芯片组，请核对结算。");
    }
}

public sealed record Catalog(Dictionary<string, Operator> Operators, Dictionary<string, Recipe> Recipes,
    Dictionary<string, string> Items, int[][] Experience, int[][] UpgradeLmd)
{
    public const string Xp = "EXP";
    public const string Lmd = "4001";
    public static readonly Dictionary<string, int> Records = new()
    {
        ["2001"] = 200, ["2002"] = 400, ["2003"] = 1000, ["2004"] = 2000
    };
    public string Name(string id) => id == Xp ? "作战记录经验" : Items[id];
}

public sealed class GameData
{
    public Catalog Catalog { get; }
    public Dictionary<string, Stage> Stages { get; }
    public string Snapshot { get; }

    public GameData(string directory)
    {
        string Read(string name) => File.ReadAllText(Path.Combine(directory, name + ".json"));
        Catalog = Json.Read<Catalog>(Read("catalog"));
        Stages = Json.Read<Dictionary<string, Stage>>(Read("stages"));
        using var sources = JsonDocument.Parse(Read("sources"));
        Snapshot = sources.RootElement.GetProperty("date").GetString()!;
    }

    public static DateOnly GameDate(DateTimeOffset at) =>
        DateOnly.FromDateTime(at.ToOffset(TimeSpan.FromHours(8)).AddHours(-4).DateTime);

    public static int Weekday(DateTimeOffset at) => ((int)GameDate(at).DayOfWeek + 6) % 7 + 1;
}

public sealed record Progress
{
    public int Elite { get; init; }
    public int Level { get; init; } = 1;
    public int Xp { get; init; }
    public int Skill { get; init; } = 1;
    public int[] Mastery { get; init; } = [0, 0, 0];
    public Dictionary<string, int> Modules { get; init; } = [];
}

public sealed record Daily
{
    public bool Base { get; init; } = true;
    public bool Friends { get; init; } = true;
    public bool Award { get; init; } = true;
    public string Mode { get; init; } = "off";
    public string Stage { get; init; } = "1-7";
    public int MaxRuns { get; init; } = 6;
    public int Budget { get; init; } = 120;
    public string[] Allowed { get; init; } = [];
    public DateOnly? AllOpenOn { get; init; }
    public bool SignIn { get; init; }
}

public sealed record Profile
{
    [JsonRequired] public int Schema { get; init; } = 1;
    [JsonRequired] public Dictionary<string, Progress> Roster { get; init; } = [];
    [JsonRequired] public Dictionary<string, Progress> Goals { get; init; } = [];
    [JsonRequired] public Dictionary<string, int> Stock { get; init; } = [];
    [JsonRequired] public Dictionary<string, int> MaterialGoals { get; init; } = [];
    [JsonRequired] public Daily Daily { get; init; } = new();
    public DateTimeOffset? LastDepot { get; init; }
    public DateTimeOffset? LastRoster { get; init; }
    public bool StockConfirmed { get; init; }
    [JsonRequired] public PullRequest Pulls { get; init; } = new();

    public void Validate(GameData data)
    {
        if (Schema != 1)
            throw new InvalidDataException("无法读取此版本的档案。");
        foreach (var (id, progress) in Roster)
            ValidateProgress(data.Catalog, id, progress, false);
        foreach (var (id, progress) in Goals)
            ValidateProgress(data.Catalog, id, progress, true);
        foreach (var (id, value) in Stock.Concat(MaterialGoals))
            if (!data.Catalog.Items.ContainsKey(id) || value is < 0 or > 1_000_000_000)
                throw new InvalidDataException($"物品 {id} 不存在或数量超出范围。");
        foreach (var (id, value) in MaterialGoals)
            if (id != Catalog.Lmd && value > 100_000)
                throw new InvalidDataException("单种材料目标不能超过 100000。");
        if (Daily.Mode is not ("off" or "fixed" or "goal") ||
            Daily.MaxRuns is < 1 or > 100 || Daily.Budget is < 0 or > 999)
            throw new InvalidDataException("请选择作战方式、1–100 次的上限和 0–999 的理智预算。");
        if (!data.Stages.ContainsKey(Daily.Stage) || Daily.Allowed.Any(x => x is null || !data.Stages.ContainsKey(x))
            || Daily.Allowed.Distinct().Count() != Daily.Allowed.Length)
            throw new InvalidDataException("关卡编号不受支持或已重复添加。");
        Pulls.Validate(data.Catalog);
    }

    private static void ValidateProgress(Catalog data, string id, Progress? p, bool target)
    {
        if (!data.Operators.TryGetValue(id, out var op) || p == null)
            throw new InvalidDataException($"无法识别档案中的干员 {id}。");
        if (p.Elite < 0 || p.Elite >= op.Caps.Length || p.Level < 1 || p.Level > op.Caps[p.Elite])
            throw new InvalidDataException($"{op.Name} 的精英阶段或等级不正确。");
        if (p.Xp < 0 || (target || p.Level == op.Caps[p.Elite] ? p.Xp != 0 : p.Xp >= data.Experience[p.Elite][p.Level - 1]))
            throw new InvalidDataException($"{op.Name} 的当前经验值无效。");
        if (p.Skill < 1 || p.Skill > op.Upgrades.Length + 1 || (p.Elite == 0 && p.Skill > 4))
            throw new InvalidDataException($"{op.Name} 的技能等级超出当前精英阶段。");
        if (p.Mastery.Length != 3)
            throw new InvalidDataException($"{op.Name} 的专精记录不完整。");
        for (int i = 0; i < 3; i++)
            if (p.Mastery[i] < 0 || (p.Mastery[i] > 0 &&
                (i >= op.Skills.Length || p.Elite < 2 || p.Skill != 7 || p.Mastery[i] > op.Skills[i].Costs.Length)))
                throw new InvalidDataException($"{op.Name} 的技能专精需要精二、技能七级和对应技能。");
        foreach (var (key, rank) in p.Modules)
        {
            var module = op.Modules.FirstOrDefault(x => x.Id == key);
            if (module == null || rank < 1 || rank > module.Costs.Length || p.Elite != 2 || p.Level < module.Level)
                throw new InvalidDataException($"{op.Name} 的模组或解锁等级不正确。");
        }
    }
}
