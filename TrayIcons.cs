using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media.Imaging;

namespace SiteWidget;

/// <summary>Отрисовка значков для трея: 6 стилей × состояния (норма, медленно, сбой) + бейдж тревоги «!».</summary>
public static class TrayIcons
{
    public static readonly (string Id, string Title)[] Styles =
    {
        ("dot", "Точка"),
        ("ring", "Кольцо"),
        ("shield", "Щит"),
        ("pulse", "Пульс"),
        ("globe", "Глобус"),
        ("bars", "Уровень"),
    };

    public static Color ColorFor(Status s) => s switch
    {
        Status.Up => Color.FromArgb(76, 194, 107),
        Status.Slow => Color.FromArgb(242, 163, 58),
        Status.Down => Color.FromArgb(240, 82, 79),
        _ => Color.FromArgb(138, 138, 138),
    };

    /// <summary>Рисует значок в квадрате size×size. dim — «погашенная» фаза мигания.</summary>
    public static void Draw(Graphics g, float size, string style, Status status, bool badge, bool dim)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var saved = g.Save();
        g.ScaleTransform(size / 32f, size / 32f);

        // При тревоге значок уменьшается и уходит в левый верхний угол, а бейдж ставится в правый нижний,
        // чтобы не закрывать смысловую часть (крест щита, пик пульса, центр кольца).
        var inner = g.Save();
        if (badge) g.ScaleTransform(0.76f, 0.76f);

        var c = ColorFor(status);
        if (dim) c = Color.FromArgb(70, c);
        // неактивные части: нейтрально-серый, виден и на тёмной, и на светлой панели
        var faded = Color.FromArgb(dim ? 60 : 150, 165, 165, 165);

        using var fill = new SolidBrush(c);
        using var pen = new Pen(c, 2.6f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var glyph = new Pen(Color.White, 3f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };

        switch (style)
        {
            case "ring":
                using (var thick = new Pen(c, 5f)) g.DrawEllipse(thick, 5.5f, 5.5f, 21f, 21f);
                g.FillEllipse(fill, 11.5f, 11.5f, 9f, 9f);
                break;

            case "shield":
                using (var path = new GraphicsPath())
                {
                    path.AddLine(16, 2, 28, 6);
                    path.AddLine(28, 6, 28, 15);
                    path.AddBezier(28, 15, 28, 23, 22, 28, 16, 30);
                    path.AddBezier(16, 30, 10, 28, 4, 23, 4, 15);
                    path.AddLine(4, 15, 4, 6);
                    path.CloseFigure();
                    g.FillPath(fill, path);
                }
                if (!dim) DrawGlyph(g, status, glyph);
                break;

            case "pulse":
                using (var thick = new Pen(c, 3.6f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(thick, new PointF[]
                    {
                        new(1.5f, 17), new(8, 17), new(11.5f, 8), new(16.5f, 26),
                        new(20.5f, 11), new(23.5f, 17), new(30.5f, 17),
                    });
                break;

            case "globe":
                g.DrawEllipse(pen, 4, 4, 24, 24);
                g.DrawEllipse(pen, 10.5f, 4, 11, 24);
                g.DrawLine(pen, 4, 16, 28, 16);
                g.DrawLine(pen, 5.7f, 10, 26.3f, 10);
                g.DrawLine(pen, 5.7f, 22, 26.3f, 22);
                break;

            case "bars":
            {
                int lit = status switch { Status.Up => 3, Status.Slow => 2, Status.Down => 1, _ => 0 };
                using var off = new SolidBrush(faded);
                g.FillRectangle(lit >= 1 ? fill : off, 3.5f, 18, 7, 11);
                g.FillRectangle(lit >= 2 ? fill : off, 12.5f, 11, 7, 18);
                g.FillRectangle(lit >= 3 ? fill : off, 21.5f, 3, 7, 26);
                break;
            }

            default: // dot
                g.FillEllipse(fill, 3, 3, 26, 26);
                break;
        }

        g.Restore(inner);
        if (badge) DrawBadge(g);
        g.Restore(saved);
    }

    private static void DrawGlyph(Graphics g, Status s, Pen p)
    {
        switch (s)
        {
            case Status.Up:
                g.DrawLines(p, new PointF[] { new(10.5f, 15.5f), new(14.5f, 19.5f), new(21.5f, 11f) });
                break;
            case Status.Down:
                g.DrawLine(p, 11, 10, 21, 20);
                g.DrawLine(p, 21, 10, 11, 20);
                break;
            case Status.Slow:
                g.DrawLine(p, 10.5f, 15, 21.5f, 15);
                break;
        }
    }

    /// <summary>
    /// Бейдж тревоги: белый круг с тёмно-красной каймой и крупным «!». Белый фон держит контраст и на
    /// красном значке (красное на красном сливалось), кайма — на светлой панели задач.
    /// </summary>
    private static void DrawBadge(Graphics g)
    {
        var red = Color.FromArgb(200, 0, 24);
        using var bg = new SolidBrush(Color.White);
        using var ring = new Pen(red, 2.2f);
        g.FillEllipse(bg, 16.5f, 16.5f, 15f, 15f);
        g.DrawEllipse(ring, 16.5f, 16.5f, 15f, 15f);
        using var ink = new SolidBrush(red);
        g.FillRectangle(ink, 22.7f, 19.6f, 3.2f, 5.6f);
        g.FillRectangle(ink, 22.7f, 26.4f, 3.2f, 2.8f);
    }

    public static Icon CreateIcon(string style, Status status, bool badge, bool dim)
    {
        using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            Draw(g, 32, style, status, badge, dim);
        }
        var h = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(h).Clone(); }
        finally { Native.DestroyIcon(h); }
    }

    /// <summary>Превью для окна настроек: норма / медленно / сбой / сбой с тревогой на фоне панели задач.</summary>
    public static BitmapSource Preview(string style, bool lightTaskbar)
    {
        const int cell = 44;
        using var bmp = new Bitmap(cell * 4, cell, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            using (var bg = new SolidBrush(lightTaskbar ? Color.FromArgb(243, 243, 243) : Color.FromArgb(32, 32, 32)))
                g.FillRectangle(bg, 0, 0, bmp.Width, bmp.Height);

            var states = new (Status S, bool Badge)[]
            {
                (Status.Up, false), (Status.Slow, false), (Status.Down, false), (Status.Down, true),
            };
            for (int i = 0; i < states.Length; i++)
            {
                var st = g.Save();
                g.TranslateTransform(i * cell + 6, 6);
                Draw(g, 32, style, states[i].S, states[i].Badge, false);
                g.Restore(st);
            }
        }
        return ToBitmapSource(bmp);
    }

    private static BitmapSource ToBitmapSource(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        ms.Position = 0;
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }

    /// <summary>Лист сравнения всех стилей: крупно на тёмном и светлом фоне + реальный размер трея.</summary>
    public static void RenderSheet(string path)
    {
        const int labelW = 150, cell = 132, rowH = 100, headH = 56, footH = 150;
        int panelW = cell * 4;
        int w = labelW + panelW * 2 + 20;
        int h = headH + rowH * Styles.Length + footH;

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(245, 245, 245));
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using var title = new Font("Segoe UI", 11f, FontStyle.Bold);
        using var small = new Font("Segoe UI", 9f);
        using var ink = new SolidBrush(Color.FromArgb(30, 30, 30));
        using var darkBg = new SolidBrush(Color.FromArgb(32, 32, 32));
        using var lightBg = new SolidBrush(Color.FromArgb(235, 235, 235));

        int xDark = labelW, xLight = labelW + panelW + 20;
        g.FillRectangle(darkBg, xDark, headH, panelW, rowH * Styles.Length + footH - 6);
        g.FillRectangle(lightBg, xLight, headH, panelW, rowH * Styles.Length + footH - 6);

        var heads = new[] { "Норма", "Медленно", "Сбой", "Сбой + тревога" };
        for (int i = 0; i < 4; i++)
        {
            g.DrawString(heads[i], title, ink, xDark + i * cell + 8, 8);
            g.DrawString(heads[i], title, ink, xLight + i * cell + 8, 8);
        }
        g.DrawString("тёмная панель задач", small, ink, xDark + 8, 32);
        g.DrawString("светлая панель задач", small, ink, xLight + 8, 32);

        var states = new (Status S, bool Badge)[]
        {
            (Status.Up, false), (Status.Slow, false), (Status.Down, false), (Status.Down, true),
        };

        for (int r = 0; r < Styles.Length; r++)
        {
            int y = headH + r * rowH;
            g.DrawString($"{r + 1}. {Styles[r].Title}", title, ink, 12, y + 38);
            g.DrawString(Styles[r].Id, small, ink, 12, y + 58);

            for (int i = 0; i < 4; i++)
                foreach (var x0 in new[] { xDark, xLight })
                {
                    var st = g.Save();
                    g.TranslateTransform(x0 + i * cell + (cell - 64) / 2f, y + (rowH - 64) / 2f);
                    Draw(g, 64, Styles[r].Id, states[i].S, states[i].Badge, false);
                    g.Restore(st);
                }
        }

        int fy = headH + rowH * Styles.Length;
        g.DrawString("Реальный размер", title, ink, 12, fy + 8);
        g.DrawString("в трее (24 px):", title, ink, 12, fy + 28);
        g.DrawString("сверху вниз:", small, ink, 12, fy + 54);
        g.DrawString("норма", small, ink, 12, fy + 70);
        g.DrawString("медленно", small, ink, 12, fy + 86);
        g.DrawString("сбой + тревога", small, ink, 12, fy + 102);
        for (int r = 0; r < Styles.Length; r++)
            foreach (var x0 in new[] { xDark, xLight })
            {
                float x = x0 + 20 + r * 82;
                var rowsDef = new (Status S, bool B)[] { (Status.Up, false), (Status.Slow, false), (Status.Down, true) };
                for (int k = 0; k < rowsDef.Length; k++)
                {
                    var st = g.Save();
                    g.TranslateTransform(x, fy + 8 + k * 34);
                    Draw(g, 24, Styles[r].Id, rowsDef[k].S, rowsDef[k].B, false);
                    g.Restore(st);
                }
                using var num = new SolidBrush(x0 == xDark ? Color.White : Color.Black);
                g.DrawString((r + 1).ToString(), small, num, x + 8, fy + 114);
            }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        bmp.Save(path, ImageFormat.Png);
    }
}
