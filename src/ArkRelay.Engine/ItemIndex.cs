using System.Numerics;
using ArkRelay.Core;

namespace ArkRelay.Engine;

// Binary comparisons of averaged color patches, similar to BRIEF. Bits from
// flat parts of the reference carry too little information and are masked out.
// The lower right counter is outside the sampled area.
internal sealed record IconSignature(ulong[] Bits, ulong[] Mask, int[] Color)
{
    private static readonly Point[] Grid = (from y in Enumerable.Range(-5, 9)
                                             from x in Enumerable.Range(-5, 11)
                                             where x * x + y * y <= 27
                                             select new Point(x, y)).ToArray();

    public static IconSignature Sample(Raster image, double x, double y, int size, bool chip)
    {
        int radius = (int)Math.Round(size / (chip ? 120d : 44d));
        int area = (radius * 2 + 1) * (radius * 2 + 1);
        double pitch = size / (chip ? 41.0 : 14.0);
        int first = 0, second = 0;
        var color = new int[9];
        Span<int> gray = stackalloc int[Grid.Length];
        for (int i = 0; i < Grid.Length; i++)
        {
            var p = Grid[i];
            int cx = (int)Math.Floor(x + pitch * p.X);
            int cy = (int)Math.Floor(y + pitch * p.Y - (chip ? .029 * size : 0));
            int r = 0, g = 0, b = 0;
            for (int v = cy - radius; v <= cy + radius; v++)
            {
                int z = Raster.Offset(cx - radius, v);
                for (int u = 0; u <= 2 * radius; u++, z += 4)
                {
                    b += image.Bgra[z];
                    g += image.Bgra[z + 1];
                    r += image.Bgra[z + 2];
                }
            }
            gray[i] = (r + g + b) / (3 * area);
            int zone = p.Y < -1 ? 0 : p.Y <= 1 ? 3 : 6;
            if (zone == 0) first++;
            if (zone == 3) second++;
            color[zone] += r;
            color[zone + 1] += g;
            color[zone + 2] += b;
        }
        for (int c = 0; c < color.Length; c++)
            color[c] /= area * (c < 3 ? first : c < 6 ? second : Grid.Length - first - second);
        var bits = new ulong[4];
        var mask = new ulong[4];
        for (int n = 0; n < 256; n++)
        {
            int a = n % gray.Length, b = (n * 37 + 17 + n / gray.Length * 13) % gray.Length;
            int diff = gray[a] - gray[b];
            if (diff >= 0) bits[n / 64] |= 1UL << (n % 64);
            if (Math.Abs(diff) >= 14) mask[n / 64] |= 1UL << (n % 64);
        }
        return new(bits, mask, color);
    }

    public double Error(IconSignature sample)
    {
        int compared = 0, different = 0, color = 0;
        for (int i = 0; i < 4; i++)
        {
            compared += BitOperations.PopCount(Mask[i]);
            different += BitOperations.PopCount(Mask[i] & (Bits[i] ^ sample.Bits[i]));
        }
        for (int i = 0; i < Color.Length; i++) color += Math.Abs(Color[i] - sample.Color[i]);
        return 100d * different / compared + color / 27d;
    }
}

internal sealed record IconModel(IconSignature Body, IconSignature? Badge)
{
    internal static IconModel FromReference(string id, Bitmap icon)
    {
        if (icon.Width != 183 || icon.Height != 183) throw new InvalidDataException($"物品 {id} 的参考图尺寸已变化。");
        using var canvas = new Bitmap(Raster.Width, Raster.Height);
        using (var g = Graphics.FromImage(canvas)) g.DrawImageUnscaled(icon, 0, 0);
        var image = new Raster(canvas);
        IconSignature Read(bool detail) => IconSignature.Sample(image, 91.5, 91.5, 183, detail);
        return new(Read(false), id.StartsWith("32", StringComparison.Ordinal) && id.Length == 4 ? Read(true) : null);
    }
}

internal sealed record Tile(string Id, int X, int Y, double Error, double Margin)
{
    public bool Certain => Error <= 13 && Margin >= 3;
}

internal sealed class ItemIndex
{
    private readonly Dictionary<string, IconModel> _models;
    private static readonly (Point Inner, Point Outer)[] DepotCircle = Circle(58, 64), ResultCircle = Circle(48, 55);
    private static (Point Inner, Point Outer)[] Circle(int small, int large) => Enumerable.Range(0, 64).Select(i =>
    {
        double a = i * Math.PI / 32;
        Point At(int r) => new((int)Math.Round(Math.Cos(a) * r), (int)Math.Round(Math.Sin(a) * r));
        return (At(small), At(large));
    }).ToArray();

    public ItemIndex(string directory, Catalog catalog)
    {
        _models = Json.Read<Dictionary<string, IconModel>>(File.ReadAllText(Path.Combine(directory, "items.index.json")));
        if (!_models.Keys.ToHashSet().SetEquals(catalog.Items.Keys.Append("4003")))
            throw new InvalidDataException("物品识别索引与养成数据不一致，请重新解压舟策。");
        foreach (var item in _models.Values)
        {
            Check(item.Body);
            if (item.Badge != null) Check(item.Badge);
        }
        static void Check(IconSignature s)
        {
            if (s.Bits.Length != 4 || s.Mask.Length != 4 || s.Color.Length != 9 ||
                s.Color.Any(x => x is < 0 or > 255) || !s.Mask.Any(x => x != 0))
                throw new InvalidDataException("物品特征损坏。");
        }
    }

    // Score against all known items, even for a stage with only one possible
    // drop. Restricting candidates by the goal would bias a partial match.
    public Tile Locate(Raster image, int x, int y, int size, int range)
    {
        var best = new Tile("", x, y, double.PositiveInfinity, 0);
        var scores = new Dictionary<string, double>(_models.Count);
        int dy = range > 0 ? 1 : 0;
        for (int v = y - dy; v <= y + dy; v++)
        for (int u = x - range; u <= x + range; u++)
        {
            var body = IconSignature.Sample(image, u, v, size, false);
            IconSignature? badge = null;
            foreach (var (id, model) in _models)
            {
                double error = model.Body.Error(body);
                if (model.Badge != null && error < 28)
                {
                    badge ??= IconSignature.Sample(image, u, v, size, true);
                    error = .64 * error + .36 * model.Badge.Error(badge);
                }
                if (error < scores.GetValueOrDefault(id, double.PositiveInfinity)) scores[id] = error;
                if (error < best.Error) best = new(id, u, v, error, 0);
            }
        }
        double margin = scores.Where(p => p.Key != best.Id).Min(p => p.Value) - best.Error;
        return best with { Margin = margin };
    }

    // Find the common horizontal phase of three rows after a swipe. Partial
    // tiles at the edges are ignored until they appear fully on the next page.
    public static int[] Columns(Raster image)
    {
        const double step = 1400d / 9;
        var edges = new double[Raster.Width];
        for (int x = 64; x < Raster.Width - 64; x++)
        for (int y = 190; y <= 570; y += 190)
        {
            edges[x] += Edge(image, x, y, DepotCircle);
        }
        int[] Positions(int start) => Enumerable.Range(0, 8).Select(i => start + (int)Math.Round(step * i))
            .Where(x => x < Raster.Width - 64).ToArray();
        int phase = Enumerable.Range(64, 156).MaxBy(t => Positions(t).Sum(x => Math.Max(0, edges[x] - 65)));
        return Positions(phase).Where(x => edges[x] >= 40).ToArray();
    }

    public IEnumerable<Tile> Depot(Raster image)
    {
        var columns = Columns(image);
        for (int y = 190; y <= 570; y += 190)
            foreach (int x in columns) yield return Locate(image, x, y, 142, 2);
    }

    private static double Edge(Raster image, int x, int y, (Point Inner, Point Outer)[] circle)
    {
        int sum = 0;
        foreach (var (inside, outside) in circle)
            sum += Math.Abs(image.Gray(x + inside.X, y + inside.Y) - image.Gray(x + outside.X, y + outside.Y));
        return sum / (double)circle.Length;
    }

    public IEnumerable<Tile> Rewards(Raster image)
    {
        // Group gaps are slightly wider than gaps within a category.
        // Seek the circular edge first, then refine with the item itself.
        for (int predicted = 128; predicted < 1200;)
        {
            int x = Enumerable.Range(predicted - 19, 39).MaxBy(i => Edge(image, i, 574, ResultCircle));
            if (Edge(image, x, 574, ResultCircle) < 41) yield break;
            var tile = Locate(image, x, 574, 118, 7);
            yield return tile;
            predicted = x + 146;
        }
    }
}
