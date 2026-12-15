using System.Text;
using ArkRelay.Core;

namespace ArkRelay.Engine;

// A single batch may contain overlapping live pages or several local files.
// Conflicting reads are left out of the merge, never summed or last-write-wins.
internal sealed class ScanBook(Catalog catalog, ScreenText text, Counters counters, CancellationToken token)
{
    private readonly Dictionary<string, string> _names =
        catalog.Operators.ToDictionary(p => Normalize(p.Value.Name), p => p.Key, StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _stock = [];
    private readonly Dictionary<string, ArkRelay.Core.Progress> _roster = [];
    private readonly HashSet<string> _warnings = [], _conflicts = [];
    private bool _depotSeen, _rosterSeen;
    public int StockCount => _stock.Count;
    public int RosterCount => _roster.Count;

    private static string Normalize(string text) => text.Normalize(NormalizationForm.FormKC).Replace(" ", "");

    public void Add(GameScreen screen)
    {
        token.ThrowIfCancellationRequested();
        switch (screen.Page)
        {
            case Page.Depot:
                _depotSeen = true;
                foreach (var item in counters.Inventory(screen))
                {
                    var id = item.Icon.Id;
                    string name = id == "4003" ? "合成玉" : catalog.Name(id);
                    if (_conflicts.Contains(id)) continue;
                    if (item.Amount is not { } amount || (id == "4003" && amount > 60_000_000))
                    {
                        _warnings.Add($"{name}的数量不清晰，请核对。");
                        continue;
                    }
                    if (_stock.TryGetValue(id, out int before) && before != amount)
                    {
                        _stock.Remove(id);
                        _conflicts.Add(id);
                        _warnings.Add($"{name}在不同画面中的数量不一致，已跳过。");
                        continue;
                    }
                    if (item.Approximate) _warnings.Add($"{name}按“万”换算为约 {amount:N0}，请核对实际值。");
                    _stock[id] = amount;
                }
                break;
            case Page.Roster:
                _rosterSeen = true;
                Cards(screen);
                break;
            default:
                throw new InvalidDataException($"当前为“{screen.Title}”。请选用仓库或干员列表画面。");
        }
    }

    private void Cards(GameScreen screen)
    {
        // Each name is aligned to the card's right edge. Level is in the
        // round badge, two rows separated by one card height.
        var names = screen.In(126, 345, 1275, 708, .88)
            .Where(t => t.Y is >= 349 and <= 380 or >= 668 and <= 700 && _names.ContainsKey(t.Value))
            .Select(t => (Id: _names[t.Value], X: t.Box.Right - 105, Y: t.Y < 400 ? 328 : 646))
            .Where(t => t.X >= 29 && t.X <= 1175).ToArray();
        var crops = names.Select(n => new Rectangle(n.X - 20, n.Y - 13, 41, 26)).ToArray();
        var levels = text.Read(screen.Pixels, crops, token);
        foreach (var (i, card) in names.Index())
        {
            var id = card.Id;
            if (_conflicts.Contains(id)) continue;
            var op = catalog.Operators[id];
            int elite = op.Caps.Length == 1 ? 0 : Elite(screen.Pixels, card.X, card.Y);
            var level = levels[i];
            var full = screen.In(card.X - 10, card.Y - 8, card.X + 10, card.Y + 8, .96)
                .FirstOrDefault(t => int.TryParse(t.Value, out _));
            if (elite < 0 || elite >= op.Caps.Length || level.Score < .9 ||
                !int.TryParse(level.Value, out int value) || value < 1 || value > op.Caps[elite] ||
                (full != null && full.Value != level.Value))
            {
                _warnings.Add($"{op.Name}的精英阶段或等级不清晰，请人工核对。");
                continue;
            }
            if (_roster.TryGetValue(id, out var previous) && (previous.Level != value || previous.Elite != elite))
            {
                _roster.Remove(id);
                _conflicts.Add(id);
                _warnings.Add($"{op.Name}的多次识别结果不一致，已跳过。");
                continue;
            }
            _roster[id] = new() { Level = value, Elite = elite };
        }
    }

    // Measure the two diagonal arms and dark separation of each chevron.
    // Flat white artwork and partially occluded markers are ambiguous.
    internal static int Elite(Raster image, int x, int y)
    {
        double strongest = 0;
        bool single = false;
        for (int offset = -3; offset <= 3; offset++)
        {
            double Arms(int center)
            {
                int white = 0;
                for (int u = 6; u <= 23; u++)
                {
                    int v = y + center - (int)Math.Round(u * .68);
                    if (Bright(x + offset - u, v)) white++;
                    if (Bright(x + offset + u, v)) white++;
                }
                return white / 36d;
            }
            bool Bright(int px, int py)
            {
                int i = Raster.Offset(px, py);
                return image.Bgra[i] > 195 && image.Bgra[i + 1] > 195 && image.Bgra[i + 2] > 195;
            }
            for (int d = -57; d <= -50; d++)
            {
                double upper = Arms(d), lower = Arms(d + 11);
                if (upper > .83 && lower > .83 && Arms(d + 5) < .38) return 2;
                strongest = Math.Max(strongest, Math.Max(upper, lower));
            }
            for (int d = -54; d <= -41; d++)
            {
                double center = Arms(d);
                strongest = Math.Max(strongest, center);
                if (center > .86 && Arms(d - 6) < .32 && Arms(d + 6) < .32 &&
                    Arms(d - 11) < .45 && Arms(d + 11) < .45) single = true;
            }
        }
        if (single) return 1;
        return strongest < .48 ? 0 : -1;
    }

    public ScanResult Finish()
    {
        if (_rosterSeen && _roster.Count == 0) throw new InvalidDataException("未识别出有效干员，请打开干员列表并关闭遮挡。");
        if (_depotSeen && _stock.Count == 0) throw new InvalidDataException("未识别出有效库存，请切换到仓库的养成材料页。");
        int? orundum = _stock.TryGetValue("4003", out int currency) ? currency : null;
        var stock = _stock.Where(p => p.Key != "4003").ToDictionary();
        if (!_rosterSeen && !_depotSeen) throw new InvalidOperationException("没有可合并的画面。");
        return new(stock.Count == 0 ? null : stock, _rosterSeen ? _roster : null, orundum, [.. _warnings]);
    }
}
