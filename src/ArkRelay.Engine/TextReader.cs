using Microsoft.ML.OnnxRuntime;
using System.Text;

namespace ArkRelay.Engine;

internal sealed record TextLine(string Value, double Score, Rectangle Box)
{
    public int X => Box.Left + Box.Width / 2;
    public int Y => Box.Top + Box.Height / 2;
    public Point Center => new(X, Y);
    public bool Inside(Rectangle area) => area.Contains(Center);
}

internal sealed class ScreenText : IDisposable
{
    private readonly InferenceSession _detect;
    private readonly InferenceSession _read;
    private readonly string[] _alphabet;
    private readonly RunOptions _options;
    private const int LineHeight = 48;
    private const int Batch = 6;

    public ScreenText()
    {
        // Windows can resolve another onnxruntime.dll from the system if
        // the distributed copy is missing. It can expose a different ABI.
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "onnxruntime.dll")))
            throw new FileNotFoundException("缺少 onnxruntime.dll。请完整解压舟策发行包，保留程序旁的运行库。");
        try { OrtEnv.Instance().DisableTelemetryEvents(); }
        catch (Exception e) when (e.GetBaseException() is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new InvalidOperationException("无法加载本地识别组件。请完整解压舟策，并安装 Microsoft Visual C++ x64 运行库。", e);
        }
        _options = new();
        using var config = new SessionOptions
        {
            IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount),
            InterOpNumThreads = 1, EnableMemoryPattern = false,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        config.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        InferenceSession Load(string purpose)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "models", $"ch_PP-OCRv4_{purpose}_infer.onnx");
            if (!File.Exists(path))
                throw new FileNotFoundException($"缺少识别模型 {Path.GetFileName(path)}。请完整解压舟策发行包。");
            return new(path, config);
        }
        _detect = Load("det");
        _read = Load("rec");
        _alphabet = ["", .. _read.ModelMetadata.CustomMetadataMap["character"].Split('\n'), " "];
        if (_read.OutputMetadata.Values.Single().Dimensions[2] != _alphabet.Length)
            throw new InvalidDataException("本地识字模型与字符表不匹配，请重新解压完整的舟策发行包。");
    }

    public TextLine[] Find(Raster image, CancellationToken token)
    {
        const int width = Raster.Width, height = 736; // Detection requires multiples of 32.
        token.ThrowIfCancellationRequested();
        var pixels = new float[width * height * 3];
        image.Input(Raster.Bounds, width, height, width, pixels);
        using var tensor = OrtValue.CreateTensorValueFromMemory(pixels, [1, 3, height, width]);
        using var result = _detect.Run(_options, [ _detect.InputNames[0] ], [tensor], _detect.OutputNames);
        var map = result[0].GetTensorDataAsSpan<float>();
        Rectangle[] crops = Boxes(map, width, height);
        return Read(image, crops, token).Where(x => x.Value.Length > 0 && x.Score >= .52)
            .OrderBy(x => x.Y).ThenBy(x => x.X).ToArray();
    }

    // The segmentation map describes text cores. Expand by a fraction of
    // area/perimeter to recover the stroke edges and inter-character space.
    private static Rectangle[] Boxes(ReadOnlySpan<float> score, int w, int h)
    {
        var seen = new bool[score.Length];
        var queue = new int[score.Length];
        var areas = new List<Rectangle>();
        for (int start = 0; start < score.Length; start++)
        {
            if (score[start] < .30f || seen[start]) continue;
            seen[start] = true;
            queue[0] = start;
            int n = 1, minX = w, minY = h, maxX = 0, maxY = 0;
            float confidence = 0;
            for (int cursor = 0; cursor < n; cursor++)
            {
                int index = queue[cursor], x = index % w, y = index / w;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
                confidence += score[index];
                for (int row = Math.Max(0, y - 1); row <= Math.Min(h - 1, y + 1); row++)
                for (int col = Math.Max(0, x - 1); col <= Math.Min(w - 1, x + 1); col++)
                {
                    int next = row * w + col;
                    if (seen[next] || score[next] < .30f) continue;
                    seen[next] = true;
                    queue[n++] = next;
                }
            }
            int dx = maxX - minX + 1, dy = maxY - minY + 1;
            if (n < 20 || dx < 5 || dy < 4 || confidence / n < .54 || dy > 3 * dx || dy > 144) continue;
            int pad = Math.Max(3, (int)Math.Round(.78 * dx * dy / (dx + dy)));
            var box = Rectangle.FromLTRB(minX - pad, (minY - pad) * Raster.Height / h,
                maxX + 1 + pad, (maxY + 1 + pad) * Raster.Height / h);
            areas.Add(Rectangle.Intersect(Raster.Bounds, box));
            if (areas.Count > 320) throw new InvalidDataException("画面包含过多文字，无法判断当前场景。");
        }
        return areas.ToArray();
    }

    public TextLine[] Read(Raster image, IReadOnlyList<Rectangle> fields, CancellationToken token)
    {
        var results = new TextLine[fields.Count];
        int Width(int index) => Math.Clamp((int)Math.Ceiling((double)fields[index].Width * LineHeight / fields[index].Height), 8, 768);
        foreach (var group in Enumerable.Range(0, fields.Count).OrderBy(Width).Chunk(Batch))
        {
            token.ThrowIfCancellationRequested();
            int stride = Math.Max(64, (Width(group[^1]) + 7) / 8 * 8);
            int plane = stride * LineHeight * 3;
            var input = new float[plane * group.Length];
            for (int i = 0; i < group.Length; i++)
                image.Input(fields[group[i]], Width(group[i]), LineHeight, stride, input.AsSpan(plane * i, plane));
            using var tensor = OrtValue.CreateTensorValueFromMemory(input, [group.Length, 3, LineHeight, stride]);
            using var output = _read.Run(_options, [_read.InputNames[0]], [tensor], _read.OutputNames);
            var scores = output[0].GetTensorDataAsSpan<float>();
            int rows = scores.Length / _alphabet.Length / group.Length;
            for (int i = 0; i < group.Length; i++)
            {
                int previous = -1, count = 0;
                double sum = 0;
                var words = new StringBuilder();
                for (int j = 0; j < rows; j++)
                {
                    var row = scores.Slice((i * rows + j) * _alphabet.Length, _alphabet.Length);
                    int best = 0;
                    for (int k = 1; k < row.Length; k++) if (row[k] > row[best]) best = k;
                    if (best != 0 && previous != best)
                    {
                        words.Append(_alphabet[best]);
                        sum += row[best];
                        count++;
                    }
                    previous = best;
                }
                string value = words.ToString().Normalize(NormalizationForm.FormKC).Replace(" ", "").Trim();
                results[group[i]] = new(value, count == 0 ? 0 : Math.Round(sum / count, 3), fields[group[i]]);
            }
        }
        return results;
    }

    public void Dispose()
    {
        _read.Dispose();
        _detect.Dispose();
        _options.Dispose();
    }
}
