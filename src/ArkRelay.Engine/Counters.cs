using System.Globalization;
using System.Text.RegularExpressions;

namespace ArkRelay.Engine;

internal sealed record CountedTile(Tile Icon, int? Amount, bool Approximate);

// The number box scales to fit its content. Full-frame OCR often misses a
// single digit, and a narrow crop may cut off the first digit of a larger
// quantity. Cross-check independent crop widths before accepting a number.
internal sealed class Counters(ScreenText text, ItemIndex index, CancellationToken token)
{
    public CountedTile[] Inventory(GameScreen screen)
    {
        if (screen.Page != Page.Depot) throw new InvalidOperationException("仓库标签不完整，无法读取库存。");
        var tiles = index.Depot(screen.Pixels).Where(t => t.Certain).ToArray();
        Rectangle[] Areas(Tile t) =>
        [
            new(t.X - 17, t.Y + 26, 62, 27),
            new(t.X - 11, t.Y + 28, 55, 24),
            new(t.X - 45, t.Y + 26, 90, 27),
            new(t.X + 13, t.Y + 27, 31, 25),
            new(t.X + 20, t.Y + 28, 21, 23)
        ];
        var readings = text.Read(screen.Pixels, tiles.SelectMany(Areas).ToArray(), token);
        var results = new List<CountedTile>();
        foreach (var (i, tile) in tiles.Index())
        {
            var row = readings.AsSpan(i * 5, 5);
            var full = screen.In(tile.X - 27, tile.Y + 33, tile.X + 39, tile.Y + 46, .91)
                .Where(t => t.Box.Right >= tile.X + 26 && t.Box.Right <= tile.X + 58)
                .FirstOrDefault(t => Number(t.Value));
            string? quantity = Quantity(screen.Pixels, tile, row, full);
            if (quantity == null)
            {
                results.Add(new(tile, null, false));
                continue;
            }
            bool rounded = quantity.EndsWith('万');
            int amount = rounded
                ? (int)(decimal.Parse(quantity.AsSpan(0, quantity.Length - 1), CultureInfo.InvariantCulture) * 10000m)
                : int.Parse(quantity, CultureInfo.InvariantCulture);
            results.Add(new(tile, amount, rounded));
        }
        return results.ToArray();
    }

    private static bool Number(string s) => Regex.IsMatch(s, @"\A(?:[1-9][0-9]{0,3}|[1-9][0-9]{0,4}(?:\.[0-9])?万)\z");

    private static string? Quantity(Raster image, Tile tile, ReadOnlySpan<TextLine> row, TextLine? full)
    {
        // Full-width text containing 万 has a visible suffix. Never infer the
        // order of magnitude from a cropped decimal or use a partial suffix.
        if (full != null && full.Value.EndsWith('万')) return full.Value;
        int Ink(int left, int right)
        {
            int ink = 0;
            for (int x = tile.X + left; x <= tile.X + right; x++)
            for (int y = tile.Y + 30; y < tile.Y + 48; y++)
            {
                int i = Raster.Offset(x, y);
                if (image.Bgra[i] > 145 && image.Bgra[i + 1] > 145 && image.Bgra[i + 2] > 145) ink++;
            }
            return ink;
        }
        bool single = Ink(18, 22) + Ink(38, 42) < 13;
        if (single && row[4].Score >= .92 && row[4].Value.Length == 1 &&
            row[3].Score >= .7 && row[3].Value == row[4].Value && Number(row[4].Value) &&
            (full == null || full.Value == row[4].Value)) return row[4].Value;
        var votes = new Dictionary<string, int>();
        void Add(TextLine line)
        {
            if (line.Score < .86 || !Number(line.Value)) return;
            if (!line.Value.EndsWith('万') && line.Value.Length >= 3 && Ink(4, 16) < 15) return;
            votes[line.Value] = votes.GetValueOrDefault(line.Value) + 1;
        }
        if (full != null) Add(full);
        foreach (var t in row[..3]) Add(t);
        if (row[3].Value.Length <= 2 && !votes.Keys.Any(k => k.Length > 2)) Add(row[3]);
        var candidates = votes.Where(v => v.Value >= 2).Select(v => v.Key).ToArray();
        if (candidates.Length != 1) return null;
        string value = candidates[0];
        if (full != null && full.Value.Length > value.Length) return null;
        if (!value.EndsWith('万') && votes.Keys.Any(v => v.EndsWith('万'))) return null;
        return value;
    }
}
