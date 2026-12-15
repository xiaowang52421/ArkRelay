using System.Drawing.Text;

// Plain text and geometric controls exercise the actual OCR and Win32 input
// layers in a non-game window. No model outputs are substituted in these tests.
internal static class Boards
{
    private static Bitmap Panel(Action<Graphics> draw)
    {
        var image = new Bitmap(1280, 720);
        using var g = Graphics.FromImage(image);
        g.Clear(Color.FromArgb(28, 35, 39));
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        draw(g);
        return image;
    }

    private static void Label(Graphics g, string label, int x, int y, int size = 28)
    {
        using var font = new Font("Microsoft YaHei UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
        using var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(label, font, Brushes.White, x, y, centered);
    }

    private static void Back(Graphics g)
    {
        using var pen = new Pen(Color.White, 4);
        g.DrawLines(pen, [new Point(53, 23), new Point(37, 39), new Point(53, 55)]);
    }

    public static Bitmap Home() => Panel(g =>
    {
        Label(g, "终端", 970, 165);
        Label(g, "编队", 740, 330);
        Label(g, "干员", 990, 330);
        Label(g, "好友", 393, 571);
        Label(g, "任务", 757, 581);
        Label(g, "基建", 980, 606);
        Label(g, "仓库", 1194, 620);
    });

    public static Bitmap Episode() => Panel(g =>
    {
        Label(g, "主题曲", 237, 670);
        Label(g, "黑暗时代·下", 144, 292);
        Label(g, "EPISODE01", 330, 300, 22);
    });

    public static Bitmap Map() => Panel(g =>
    {
        Label(g, "OPERATION", 687, 355, 16);
        Label(g, "1-7", 687, 384, 28);
        Label(g, "OPERATION", 436, 228, 16);
        Label(g, "1-6", 436, 257, 28);
    });

    public static Bitmap Resources() => Panel(g =>
    {
        Label(g, "资源收集", 819, 670, 24);
        Label(g, "战术演习", 219, 356);
        Label(g, "货物运送", 514, 356);
        Label(g, "粉碎防御", 811, 356);
    });

    public static Bitmap Stage(bool enabled, int current, int times, string code = "1-7", int cost = 6) => Panel(g =>
    {
        Back(g);
        Label(g, $"{current}/135", 1194, 38, 28);
        Label(g, code, 948, 96, 34);
        foreach (int x in new[] { 1042, 1100, 1158 }) g.FillRectangle(Brushes.Cyan, x - 18, 99, 36, 36);
        Label(g, "敌方情报", 1020, 385, 20);
        Label(g, "演习", 994, 657, 24);
        Label(g, times.ToString(), 1020, 592, 24);
        using var gray = new SolidBrush(Color.FromArgb(167, 168, 168));
        using var blue = new SolidBrush(Color.FromArgb(16, 154, 220));
        g.FillRectangle(enabled ? blue : gray, 1043, 573, 88, 38);
        g.FillRectangle(Brushes.White, 1059, 583, 18, 18);
        Label(g, "代理指挥", 1187, 592, 22);
        g.FillRectangle(blue, 1040, 632, 90, 58);
        Label(g, "开始行动", 1183, 655, 24);
        Label(g, "-" + (cost * times), 1195, 687, 22);
    });

    public static Bitmap Dialog(string question) => Panel(g => Label(g, question, 645, 336));
    public static Bitmap Result() => Panel(g =>
    {
        Label(g, "1-7", 177, 90, 30);
        Label(g, "行动结束", 206, 218, 46);
    });
    public static Bitmap Pending() => Panel(g =>
    {
        Label(g, "待办事项", 77, 686, 24);
        Label(g, "可收获", 259, 686, 24);
    });
    public static Bitmap Base(bool active) => Panel(g =>
    {
        Back(g);
        Label(g, "进驻总览", 91, 109);
        Label(g, "建造模式", 91, 191);
        Label(g, "控制中枢", 755, 180);
        Label(g, "制造站", 257, 381);
        if (active) g.FillRectangle(Brushes.DeepSkyBlue, 1178, 74, 102, 46);
    });
    public static Bitmap Tasks(bool weekly) => Panel(g =>
    {
        Back(g);
        g.FillRectangle(Brushes.LightGray, weekly ? 502 : 700, 7, 187, 53);
        Label(g, "日常任务", 597, 33, 25);
        Label(g, "周常任务", 796, 33, 25);
        Label(g, "收集完成", 1039, 225);
    });
}
