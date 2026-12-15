using System.Text.RegularExpressions;
using ArkRelay.Core;

namespace ArkRelay.Engine;

internal sealed record Entry(string Stage, int Sanity, int Cost, bool Enabled, Point Toggle, Point Start);

internal sealed class BattleReader(GameData data, ScreenText text, ItemIndex items, CancellationToken token)
{
    private static bool Stars(Raster image, bool result)
    {
        int[] centers = result ? [100, 174, 247] : [1042, 1100, 1158];
        int y = result ? 321 : 117;
        return centers.All(cx => image.Fraction(new(cx - 16, y - 16, 32, 32),
            (r, g, b) => b - r > 50 && g - r > 35 && b > 166 && g > 138) > (result ? .42 : .25));
    }

    public Entry Check(GameScreen screen, string requested)
    {
        if (screen.Page != Page.Stage || screen.Code != requested)
            throw new InvalidDataException($"需要 {requested} 的关卡详情，当前为“{screen.Title}”。");
        if (!data.Stages.ContainsKey(requested))
            throw new InvalidDataException($"{requested} 未收录在本次可托管关卡中。");
        var screenImage = screen.Pixels;
        var control = screen.Contains("代理指挥", 1100, 549, 1250, 623);
        if (control == null || !Stars(screenImage, false))
            throw new InvalidDataException("无法确认三星代理资格。请先通关并保存代理，关闭浮层。");
        var start = screen.Require("开始行动");
        var label = screen.In(1092, 5, 1278, 77, .81)
            .SingleOrDefault(t => Regex.IsMatch(t.Value, @"\A[0-9]{1,3}/[0-9]{1,4}\z"));
        var cost = screen.In(1110, start.Y + 14, 1278, 720, .83)
            .SingleOrDefault(t => Regex.IsMatch(t.Value, @"\A-?[0-9]{1,2}\z"));
        if (label == null || cost == null)
            throw new InvalidDataException("未读到当前理智或关卡消耗，请关闭帧率显示等遮挡。");
        int sanity = int.Parse(label.Value.Split('/')[0]);
        int ap = int.Parse(cost.Value.TrimStart('-'));
        var checks = text.Read(screenImage, [
            new(1123, 18, 146, 41), new(1003, control.Y - 16, 32, 32),
            new(1162, start.Y + 18, 76, 25)
        ], token);
        if (checks[0].Score < .75 || !checks[0].Value.StartsWith(sanity + "/", StringComparison.Ordinal))
            throw new InvalidDataException("两次读取的当前理智不一致。");
        if (ap != data.Stages[requested].Ap || checks[1].Score < .9 || checks[1].Value != "1" ||
            checks[2].Score < .8 || checks[2].Value != "-" + ap)
            throw new InvalidDataException($"请将 {requested} 设为单局 ×1。应消耗 {data.Stages[requested].Ap} 理智，画面显示 {ap}。");
        if (sanity >= ap && screenImage.Fraction(new(1051, start.Y - 18, 69, 35),
            (r, g, b) => b > 125 && g > 75 && b - r > 78) < .61)
            throw new InvalidDataException("开始行动按钮被遮挡或不可用。");

        var toggleArea = new Rectangle(1080, control.Y - 15, 43, 30);
        bool enabled = screenImage.Fraction(toggleArea, (r, g, b) => b > 150 && g > 96 && b - r > 70) > .43;
        bool off = screenImage.Fraction(toggleArea, (r, g, b) => Math.Abs(r - b) < 15 && g is > 131 and < 211) > .72 &&
            screenImage.Fraction(new(1061, control.Y - 7, 14, 14), (r, g, b) => Math.Min(Math.Min(r, g), b) > 219) > .6;
        if (!enabled && !off) throw new InvalidDataException("无法确定代理开关状态，请手动开启代理指挥。");
        return new(requested, sanity, ap, enabled, new(1068, control.Y), start);
    }

    public static Point ConfirmTeam(GameScreen screen)
    {
        if (screen.Page != Page.Team || screen.Pixels.Fraction(new(1046, 447, 111, 146),
            (r, g, b) => r > 104 && r - g > 39 && g - b > 9) < .28)
            throw new InvalidOperationException("未看到已锁定的代理编队与开始按钮。请核对游戏。");
        return new(1104, 525);
    }

    public Settlement ReadResult(GameScreen screen, string requested)
    {
        if (screen.Page != Page.Result || screen.Code != requested || !Stars(screen.Pixels, true))
            throw new InvalidDataException($"仅接受 {requested} 单局三星结算，当前为“{screen.Title}”。");
        var stage = data.Stages[requested];
        var tiles = items.Rewards(screen.Pixels).ToArray();
        var money = Array.FindIndex(tiles, t => t.Id == Catalog.Lmd && t.Certain);
        var label = screen.Contains("龙门币", 25, 625, 363, 681);
        if (money is not (0 or 1) || label == null)
            throw new InvalidDataException("结算奖励栏不完整，未找到龙门币，请核对仓库。");
        var amounts = new Dictionary<string, int>();
        for (int n = money; n < tiles.Length; n++)
        {
            var t = tiles[n];
            if (!t.Certain || (n != money && !stage.Yields.ContainsKey(t.Id)))
                throw new InvalidDataException($"第 {n + 1} 个奖励图标无法与 {requested} 的掉落表对应，请核对仓库。");
            int count;
            if (t.Id == Catalog.Lmd && requested is "CE-5" or "CE-6")
            {
                // The counter can be abbreviated to 万 in the game.
                count = Planner.FixedLmd(requested);
            }
            else
            {
                var crops = new Rectangle[]
                {
                    new(t.X - 10, 595, 46, 22), new(t.X - 5, 594, 41, 24),
                    new(t.X + 2, 595, 34, 23)
                };
                var numbers = text.Read(screen.Pixels, crops, token);
                var votes = numbers.Where(l => l.Score >= .87 && Regex.IsMatch(l.Value, @"\A[1-9][0-9]{0,3}\z"))
                    .GroupBy(l => l.Value).SingleOrDefault(g => g.Count() >= 2);
                if (votes == null) throw new InvalidDataException($"{data.Catalog.Name(t.Id)}的掉落数量不清晰，请核对仓库。");
                count = int.Parse(votes.Key);
                if (t.Id == Catalog.Lmd && count != stage.Ap * 12 ||
                    t.Id != Catalog.Lmd && count > Math.Max(10, 2 * Math.Ceiling((double)stage.Yields[t.Id][0] / stage.Yields[t.Id][1])))
                    throw new InvalidDataException($"{data.Catalog.Name(t.Id)}数量异常，请核对本次是否为单局。");
            }
            amounts[t.Id] = amounts.GetValueOrDefault(t.Id) + count;
        }
        if (tiles.Length == money + 1 && screen.In(198, 618, 1235, 690).Any(t => t.Value.Contains("掉落") || t.Value.Contains("物资")))
            throw new InvalidDataException("结算中仍有未确认的奖励栏，请核对仓库。");
        return new(requested, amounts);
    }
}
