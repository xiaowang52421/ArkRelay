using ArkRelay.Core;
using ArkRelay.Engine;
using System.Security.Cryptography;

internal static class IndexBuilder
{
    private sealed record Input(string File, string Sha256);
    private sealed record Source(string Url, Dictionary<string, Input> Files);

    public static async Task Generate(string cache)
    {
        var source = Json.Read<Source>(File.ReadAllText("tools/item-sources.json"));
        var game = new GameData("data");
        if (!source.Files.Keys.ToHashSet().SetEquals(game.Catalog.Items.Keys.Append("4003")))
            throw new InvalidDataException("Update the item list first.");
        Directory.CreateDirectory(cache);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var index = new SortedDictionary<string, IconModel>(StringComparer.Ordinal);
        foreach (var (id, entry) in source.Files)
        {
            string path = Path.Combine(cache, id + ".png");
            bool cached = File.Exists(path);
            byte[] bytes = cached ? File.ReadAllBytes(path) : await http.GetByteArrayAsync(source.Url + entry.File);
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != entry.Sha256)
                throw new InvalidDataException($"Reference digest mismatch for {id}.");
            using var memory = new MemoryStream(bytes, false);
            using var image = new Bitmap(memory);
            index.Add(id, IconModel.FromReference(id, image));
            if (!cached) File.WriteAllBytes(path, bytes);
        }
        File.WriteAllText("data/items.index.json", Json.Write(index) + "\n");
        Console.WriteLine($"Indexed {index.Count} verified items.");
        var models = new ItemIndex("data", game.Catalog);
        using var canvas = new Bitmap(Raster.Width, Raster.Height);
        int total = 0, errors = 0;
        foreach (int size in new[] { 142, 118 })
        foreach (var group in index.Keys.Chunk(32))
        {
            using (var g = Graphics.FromImage(canvas))
            {
                g.Clear(size == 142 ? Color.WhiteSmoke : Color.FromArgb(25, 25, 25));
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                for (int i = 0; i < group.Length; i++)
                {
                    using var icon = new Bitmap(Path.Combine(cache, group[i] + ".png"));
                    g.DrawImage(icon, 80 + i % 8 * 160 - size / 2, 90 + i / 8 * 180 - size / 2, size, size);
                }
            }
            var raster = new Raster(canvas);
            for (int i = 0; i < group.Length; i++)
            {
                var tile = models.Locate(raster, 81 + i % 8 * 160, 89 + i / 8 * 180, size, 2);
                total++;
                if (!tile.Certain || tile.Id != group[i])
                {
                    Console.WriteLine($"{size} {group[i]} -> {tile.Id} ({tile.Error:F1}/{tile.Margin:F1})");
                    errors++;
                }
            }
        }
        if (errors != 0) throw new InvalidDataException($"{errors}/{total} item checks failed.");
        Console.WriteLine($"{total} resized, offset reference checks passed.");
    }
}
