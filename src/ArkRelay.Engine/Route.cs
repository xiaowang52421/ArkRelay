using System.Text.RegularExpressions;

namespace ArkRelay.Engine;

internal sealed class Route(Play play)
{
    private static readonly string[] Episodes =
    [
        "黑暗时代·上", "黑暗时代·下", "异卵同生", "二次呼吸", "急性衰竭", "靶向药物", "局部坏死",
        "苦难摇篮", "怒号光明", "风暴瞭望", "破碎日冕", "淬火尘霾", "惊霆无声", "恶兆湍流",
        "慈悲灯塔", "离解复合", "反常光谱", "相变临界"
    ];
    private static readonly Dictionary<string, string> Resources = new()
    {
        ["LS"] = "战术演习", ["CE"] = "货物运送", ["AP"] = "粉碎防御", ["SK"] = "资源保障",
        ["CA"] = "空中威胁", ["PR-A"] = "固若金汤", ["PR-B"] = "摧枯拉朽",
        ["PR-C"] = "势不可挡", ["PR-D"] = "身先士卒"
    };

    internal static (int? Chapter, string Title) CatalogEntry(string code)
    {
        string prefix = code[..code.LastIndexOf('-')];
        if (Resources.TryGetValue(prefix, out string? name)) return (null, name);
        int chapter = int.Parse(Regex.Match(prefix, @"\d+").Value);
        return (chapter, Episodes[chapter]);
    }

    private GameScreen Screen => play.Current;
    private static InvalidOperationException Missing(string code) =>
        new($"未能定位 {code}。请在游戏中打开该关的详情页，设为代理 ×1 后重新执行。");

    public void Open(string code)
    {
        if (Screen.Page == Page.Stage && Screen.Code == code) return;
        if (Screen.Page == Page.Stage)
        {
            play.Back();
            play.Wait(s => s.Page is Page.Map or Page.Terminal or Page.Home, "关卡地图");
        }
        if (Screen.Page == Page.Map && Screen.Nodes().Any(t => t.Value == code))
        {
            OpenNode(code);
            return;
        }
        play.Enter("终端", Page.Terminal);
        if (Screen.Find(code, 1080, 550, 1277, 642) != null &&
            Screen.Find("前往上一次作战", 908, 466, 1195, 602) is { } last)
        {
            play.Status($"上次作战为 {code}，核对关卡。");
            play.Tap(new(1124, last.Y + 56));
            play.Wait(s => s.Page is Page.Stage or Page.Map, "上次作战", 25);
            if (Screen.Page == Page.Map) OpenNode(code);
            if (Screen.Code != code) throw Missing(code);
            return;
        }
        var (chapter, title) = CatalogEntry(code);
        play.Status($"定位 {title} · {code}");
        if (chapter.HasValue)
        {
            play.Tap(new(270, 672));
            play.Wait(Page.Chapters, "主题曲");
            ToChapter(code, chapter.Value);
        }
        else
        {
            play.Tap(new(816, 672));
            play.Wait(Page.Supplies, "资源收集");
            ToResource(code, title);
        }
        if (Screen.Page == Page.Map) OpenNode(code);
        if (Screen.Page != Page.Stage || Screen.Code != code) throw Missing(code);
    }

    private void ToResource(string code, string title)
    {
        bool right = true;
        for (int attempt = 0; attempt < 9; attempt++)
        {
            var before = Screen;
            var section = before.Contains(title, 53, 205, 1246, 607);
            if (section != null)
            {
                play.Tap(section.Center);
                play.Wait(s => s.Page is Page.Map or Page.Stage, title);
                return;
            }
            Scroll(right, 420, 334);
            play.Wait(Page.Supplies, "资源列表停稳", delay: 1190);
            if (Play.Difference(before.Pixels, Screen.Pixels, new(98, 156, 1036, 380)) < 6)
            {
                if (!right) break;
                right = false;
            }
        }
        throw Missing(code);
    }

    private static int Act(int chapter) => chapter switch { <= 3 => 0, <= 8 => 1, <= 14 => 2, _ => 3 };

    private static int? Selected(GameScreen screen)
    {
        foreach (var t in screen.In(0, 258, 407, 342))
        {
            var number = Regex.Match(t.Value, @"EPISODE([01][0-9])", RegexOptions.IgnoreCase);
            if (number.Success) return int.Parse(number.Groups[1].Value);
            int known = Array.FindIndex(Episodes, title => t.Value.Contains(title));
            if (known >= 0) return known;
        }
        return null;
    }

    private void ToChapter(string code, int target)
    {
        var visited = new HashSet<string>();
        for (int i = 0; i < 13; i++)
        {
            var current = Selected(Screen);
            if (current == target)
            {
                play.Tap(new(952, 388));
                play.Wait(s => s.Page is Page.Map or Page.Stage, "章节地图", 24);
                return;
            }
            var posters = Screen.In(272, 350, 1234, 493).ToArray();
            var poster = posters.FirstOrDefault(t => t.Value.Contains(Episodes[target]));
            if (poster != null)
            {
                play.Tap(poster.Center);
                play.Wait(s => s.Page is Page.Map or Page.Stage || s.Page == Page.Chapters && Selected(s) == target,
                    "选择章节", delay: 980);
                if (Screen.Page != Page.Chapters) return;
                continue;
            }
            string key = current + "/" + string.Join(',', posters.Select(t => t.Value));
            if (!visited.Add(key)) break;
            int visible = current ?? posters.Select(t => Array.FindIndex(Episodes, title => t.Value.Contains(title)))
                .FirstOrDefault(n => n >= 0, -1);
            if (visible < 0) break;
            if (Act(target) != Act(visible))
            {
                // The current act stays in the upper part of the left rail.
                int y = Act(target) < Act(visible) ? 139 : 547;
                if (!Screen.In(98, y - 44, 320, y + 48, .65).Any()) break;
                play.Tap(new(163, y));
            }
            else
            {
                // In particular chapters 00 and 01 have near-identical
                // poster titles. Scroll until the selected number is legible.
                Scroll(target > visible, 298, 382);
            }
            play.Wait(Page.Chapters, "章节列表停稳", delay: 1130);
        }
        throw Missing(code);
    }

    private void Scroll(bool right, int width, int y)
    {
        int first = 718 + width / 2, second = first - width;
        play.Move(new(right ? first : second, y), new(right ? second : first, y));
    }

    private void OpenNode(string code)
    {
        string area = code[..(code.LastIndexOf('-') + 1)];
        int goal = int.Parse(code[area.Length..]);
        bool? forward = null;
        var seen = new HashSet<string>();
        for (int i = 0; i < 15; i++)
        {
            var nodes = Screen.Nodes();
            var hits = nodes.Where(t => t.Value == code).ToArray();
            if (hits.Length == 1)
            {
                play.Tap(hits[0].Center);
                play.Wait(Page.Stage, code + " 详情");
                if (Screen.Code != code) throw Missing(code);
                return;
            }
            if (hits.Length > 1 || nodes.Length == 0) break;
            var same = nodes.Where(t => t.Value.StartsWith(area, StringComparison.Ordinal))
                .Select(t => int.Parse(t.Value[area.Length..])).ToArray();
            if (!forward.HasValue) forward = same.Length == 0 || goal > same.Average();
            string key = forward + string.Join(',', nodes.OrderBy(t => t.X).Select(t => t.Value + "@" + t.X / 70));
            if (!seen.Add(key))
            {
                if (forward == false) break;
                forward = false;
            }
            Scroll(forward.Value, 414, 549);
            play.Wait(Page.Map, "地图移动完成", delay: 1060);
        }
        throw Missing(code);
    }
}
