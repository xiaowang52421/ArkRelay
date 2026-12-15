using System.Text.RegularExpressions;

namespace ArkRelay.Engine;

internal enum Page
{
    Unknown, WrongSize, Blocked, Home, Terminal, Chapters, Supplies, Map,
    Stage, Team, Result, LevelUp, HomeMenu, Depot, Roster, Tasks, Claiming,
    Received, Friends, Visiting, Base, BaseTray, LeaveBase, SignIn
}

// OCR strings alone are not buttons. Restrict each lookup to its UI region,
// require independent anchors for a page, and give blocking dialogs priority.
internal sealed class GameScreen(Raster pixels, TextLine[] lines)
{
    public Raster Pixels { get; } = pixels;
    public TextLine[] Lines { get; } = lines;
    public Page Page { get; private set; }
    public string Title { get; private set; } = "";
    public string Hint { get; private set; } = "";
    public TextLine[] Anchors { get; private set; } = [];
    public string? Code { get; private set; }
    public bool Entry => Page is Page.Home or Page.Stage or Page.Depot or Page.Roster;

    public static GameScreen Read(Bitmap capture, ScreenText text, CancellationToken token)
    {
        var image = new Raster(capture);
        if (!Screens.Supported(capture.Size))
            return new GameScreen(image, []).Mark(Page.WrongSize, "画幅不符",
                "请使用 16:9 横屏，至少 1280 × 720，去掉边框和导航栏。");
        return new GameScreen(image, text.Find(image, token)).Identify();
    }

    public IEnumerable<TextLine> In(int x, int y, int right, int bottom, double score = .78) =>
        Lines.Where(t => t.Score >= score && t.X >= x && t.Y >= y && t.X < right && t.Y < bottom);

    public TextLine? Find(string value, int x, int y, int right, int bottom) =>
        In(x, y, right, bottom).FirstOrDefault(t => t.Value == value);

    public TextLine? Contains(string value, int x, int y, int right, int bottom) =>
        In(x, y, right, bottom).FirstOrDefault(t => t.Value.Contains(value, StringComparison.Ordinal));

    public Point Require(string label) => Anchors.SingleOrDefault(t => t.Value == label)?.Center ??
        throw new InvalidOperationException($"在{Title}没有确认“{label}”入口，已停止。");

    public bool BackArrow()
    {
        for (int y = 33; y <= 42; y++)
        for (int x = 31; x <= 41; x++)
        {
            int bright = 0;
            for (int d = 1; d <= 13; d++)
            {
                if (Pixels.Gray(x + d, y - d) > 153) bright++;
                if (Pixels.Gray(x + d, y + d) > 153) bright++;
            }
            if (bright >= 20 && Pixels.Gray(x + 13, y) < 130 && Pixels.Gray(x + 25, y) < 130) return true;
        }
        return false;
    }

    public TextLine[] BaseActions() => In(153, 628, 1279, 720)
        .Where(t => t.Value is "可收获" or "订单交付" or "干员信赖" or "信赖收取").ToArray();

    private GameScreen Mark(Page page, string title, string hint, params TextLine?[] anchors)
    {
        Page = page;
        Title = title;
        Hint = hint;
        Anchors = anchors.OfType<TextLine>().Distinct().ToArray();
        return this;
    }

    public static bool LooksLikeStage(string value) =>
        Regex.IsMatch(value, @"\A(?:[A-Z]{0,3}\d{1,2}|[A-Z]{2,3}|PR-[A-D])-\d{1,2}\z");

    public TextLine[] Nodes() => In(26, 88, 1255, 630, .88)
        .Where(t => LooksLikeStage(t.Value) && In(t.X - 65, t.Y - 39, t.X + 65, t.Y, .67)
            .Any(u => u.Value.Contains("PERATION", StringComparison.OrdinalIgnoreCase))).ToArray();

    private GameScreen Identify()
    {
        var dialog = In(140, 65, 1190, 590).FirstOrDefault(t =>
            Regex.IsMatch(t.Value, "网络连接|连接已断开|登录失效|重新登录|重新连接|连接失败|登录过期|账号在其他|登录游戏|退出游戏|请重新启动|开始唤醒|验证码|用户协议"));
        if (dialog != null)
            return Mark(Page.Blocked, "需要手动处理", "请检查网络与登录状态，关闭提示后再开始。");
        var leave = Contains("是否确认离开罗德岛基建", 460, 236, 825, 408);
        if (leave != null)
            return Mark(Page.LeaveBase, "离开基建", "已确认这是离开基建的提示。", leave);
        var warning = In(120, 80, 1230, 683).FirstOrDefault(t =>
            Regex.IsMatch(t.Value, "理智不足|恢复理智|理智恢复|使用药剂恢复|使用至纯源石|未兑付订单|是否使用|购买确认|确认购买|是否消耗|是否花费|是否放弃|是否撤退|作战失败|行动失败|代理指挥失误|接管作战|保存为代理指挥|是否将此阵容|是否确认"));
        if (warning != null)
            return Mark(Page.Blocked, "需要手动确认", "遇到资源补充、失败或确认提示。舟策不会处理该弹窗。");
        if (Contains("连续代理作战", 50, 340, 500, 452) != null)
            return Mark(Page.Blocked, "连续作战结算", "多局结算不能按单局入账，请核对库存。");
        if (Find("等级提升", 210, 220, 660, 465) is { } level &&
            Find("理智已恢复", 470, 210, 1100, 507) is { } recovered)
            return Mark(Page.LevelUp, "等级提升", "本次理智预算保持不变。", level, recovered);
        if (Find("获得物资", 510, 44, 780, 262) is { } received)
            return Mark(Page.Received, "获得物资", "已看到领取结果。", received);
        var lootLabels = In(140, 180, 1150, 702)
            .Where(t => t.Value is "龙门币" or "合成玉" or "招聘许可" or "加急许可" or "初级作战记录" or "中级作战记录").ToArray();
        if (lootLabels.Length >= 4 && lootLabels.Select(t => t.Value).Distinct().Count() >= 3 &&
            Pixels.Fraction(new(0, 100, 126, 500), (r, g, b) => Math.Max(r, Math.Max(g, b)) < 105) > .65)
            return Mark(Page.Received, "获得物资", "已看到多行奖励。", lootLabels.Take(5).ToArray());
        if (Contains("报酬已领取", 505, 238, 1030, 550) is { } claiming)
            return Mark(Page.Claiming, "领取动画", "等候任务列表恢复。", claiming);

        var heading = In(123, 55, 307, 124, .88).FirstOrDefault(t => LooksLikeStage(t.Value));
        if (Find("行动结束", 61, 145, 385, 287) is { } result && heading != null)
        {
            Code = heading.Value;
            return Mark(Page.Result, $"作战结算 · {Code}", "等待核对三星、关卡和实际掉落。", heading, result);
        }
        var start = Find("开始行动", 1070, 622, 1261, 694);
        var drill = Find("演习", 882, 610, 1044, 705);
        var stageCode = In(910, 65, 1091, 125, .88).FirstOrDefault(t => LooksLikeStage(t.Value));
        var auto = Contains("代理指挥", 1100, 549, 1250, 623);
        var intel = Find("敌方情报", 918, 322, 1085, 466);
        if (start != null && stageCode != null && (drill != null || intel != null))
        {
            Code = stageCode.Value;
            return Mark(Page.Stage, $"关卡详情 · {Code}", "可从此页开始指定关卡，执行前还会核对代理状态和理智。",
                stageCode, auto, start, drill, intel);
        }
        var team = Find("本次行动配置不可更改", 300, 630, 910, 720);
        var begin = Find("开始", 999, 400, 1225, 547);
        var action = Find("行动", 999, 496, 1225, 606);
        var teamStart = Find("开始行动", 967, 400, 1246, 607);
        if (team != null && (teamStart != null || (begin != null && action != null)))
            return Mark(Page.Team, "代理编队", "已确认编队不可更改。", team, begin, action, teamStart);

        var homeButton = Find("首页", 0, 76, 370, 370);
        var nav = In(0, 70, 1280, 405).Where(t => t.Value is "终端" or "编队" or "干员" or "基建" or "任务" or "仓库").ToArray();
        if (homeButton != null && nav.Length >= 3)
            return Mark(Page.HomeMenu, "快捷导航", "可返回首页。", [homeButton, .. nav]);

        var terminal = Find("终端", 755, 65, 1133, 248);
        var home = new[]
        {
            Find("编队", 623, 272, 923, 423), Find("干员", 882, 268, 1125, 414),
            Find("好友", 210, 457, 576, 664), Find("任务", 624, 490, 904, 685),
            Find("基建", 853, 483, 1117, 696), Find("仓库", 1100, 482, 1280, 720)
        };
        if (terminal != null && home.Count(t => t != null) >= 4)
            return Mark(Page.Home, "主界面", "可开始扫描或执行今日计划。", [terminal, .. home,
                Contains("限时签到", 0, 58, 260, 225)]);
        var last = Find("前往上一次作战", 908, 466, 1195, 602);
        if (Find("终端", 0, 622, 217, 720) is { } tab && (last != null || Contains("MAINTHEME", 0, 72, 1147, 650) != null))
            return Mark(Page.Terminal, "作战终端", "从上次作战或关卡目录定位。", tab, last,
                In(1080, 550, 1277, 642).FirstOrDefault(t => LooksLikeStage(t.Value)));
        if (Find("主题曲", 110, 622, 392, 720) is { } main)
            return Mark(Page.Chapters, "主题曲", "选择主线章节。", main);
        if (Find("资源收集", 575, 620, 1005, 720) is { } supplies)
            return Mark(Page.Supplies, "资源收集", "选择资源或芯片关卡。", supplies);
        var material = Find("养成材料", 898, 0, 1278, 86);
        var basic = Find("基础物品", 711, 0, 1115, 86);
        var consumable = Find("消耗物品", 571, 0, 928, 86);
        if (material != null && (basic != null || consumable != null))
            return Mark(Page.Depot, "仓库", "可读取当前可见库存，数量需核对。", material, basic, consumable,
                Contains("全部", 413, 0, 717, 86));
        if (Find("稀有度", 570, 0, 1260, 80) is { } rarity &&
            (Find("悖论模拟", 670, 0, 1260, 80) ?? Contains("职业", 770, 0, 1280, 80)) is { } sort)
            return Mark(Page.Roster, "干员列表", "可读取卡片上的姓名、精英阶段和等级。", rarity, sort);
        var daily = Find("日常任务", 390, 0, 1035, 78);
        var weekly = Find("周常任务", 520, 0, 1101, 78);
        if (daily != null && weekly != null)
            return Mark(Page.Tasks, "任务列表", "已找到日常和周常。", daily, weekly,
                Find("收集全部", 885, 86, 1267, 207), Find("点击领取", 899, 78, 1267, 701));
        if (Find("好友列表", 16, 147, 282, 309) is { } friends &&
            Find("个人名片", 16, 79, 273, 180) is { } card)
            return Mark(Page.Friends, "好友", "已找到好友列表入口。", friends, card, Find("最近登录", 283, 91, 599, 681));
        var next = Find("访问下位", 1030, 537, 1280, 720);
        if (next != null && (Contains("的基建", 330, 0, 921, 82) != null || Find("线索传递", 0, 130, 259, 350) != null))
            return Mark(Page.Visiting, "好友会客室", "检查今日访问上限。", next, Contains("已达上限", 872, 43, 1280, 205));
        var baseTab = Find("进驻总览", 0, 58, 239, 200);
        var build = Find("建造模式", 0, 125, 237, 320);
        var pending = Contains("待办事项", 0, 628, 185, 720);
        var actions = BaseActions();
        if (pending != null || (actions.Length > 0 && In(0, 48, 1280, 625)
                .Any(t => t.Value is "控制中枢" or "制造站" or "贸易站" or "宿舍")))
            return Mark(Page.BaseTray, "基建待办", "只领取产物、交付订单和收取信赖。", [pending, .. actions]);
        if (baseTab != null && build != null && In(0, 55, 1280, 700).Any(t => t.Value is "控制中枢" or "制造站" or "贸易站" or "宿舍"))
            return Mark(Page.Base, "基建总览", "只检查并收取基建待办。", baseTab, build, Find("控制中枢", 0, 65, 1280, 600));
        if (Contains("签到", 0, 1, 900, 314) is { } eventName && Find("签到", 215, 278, 1266, 709) is { } sign)
            return Mark(Page.SignIn, "活动签到", "只识别明确标有签到的领取入口。", eventName, sign);
        var nodes = Nodes();
        if (nodes.Length >= 2 || (nodes.Length == 1 && auto == null && start == null && stageCode == null && drill == null))
            return Mark(Page.Map, "关卡地图", "按关卡编号匹配地图节点。", nodes);
        return Mark(Page.Unknown, "未识别", "请等待画面稳定，关闭弹窗并回到游戏主界面。");
    }
}
