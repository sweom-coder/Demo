using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace WebmailNotifier;

/// <summary>봉투 모양 아이콘을 그려 만든다. 안읽은 메일이 있으면 빨간 숫자 배지를 붙인다.</summary>
public static class Icons
{
    private static readonly Color Brand = Color.FromArgb(31, 78, 121);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon Create(int badge = -1, bool warn = false, int size = 32)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float pad = size * 0.06f;
            var body = new RectangleF(pad, size * 0.2f, size - pad * 2, size * 0.62f);
            using (var fill = new SolidBrush(Brand)) g.FillRectangle(fill, body);
            using (var pen = new Pen(Color.White, Math.Max(1.5f, size / 14f)) { LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[]
                {
                    new PointF(body.Left + 1, body.Top + 1),
                    new PointF(body.Left + body.Width / 2, body.Top + body.Height * 0.55f),
                    new PointF(body.Right - 1, body.Top + 1),
                });

            if (warn)
            {
                var r = new RectangleF(size * 0.52f, 0, size * 0.48f, size * 0.48f);
                using var b = new SolidBrush(Color.FromArgb(230, 140, 0));
                g.FillEllipse(b, r);
                DrawCentered(g, "!", r, size);
            }
            else if (badge > 0)
            {
                var r = new RectangleF(size * 0.44f, 0, size * 0.56f, size * 0.56f);
                using var b = new SolidBrush(Color.FromArgb(220, 40, 40));
                g.FillEllipse(b, r);
                DrawCentered(g, badge > 99 ? "99" : badge.ToString(), r, size);
            }
        }
        var h = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(h).Clone(); }
        finally { DestroyIcon(h); }
    }

    private static void DrawCentered(Graphics g, string text, RectangleF r, int size)
    {
        float fs = text.Length > 1 ? size * 0.26f : size * 0.34f;
        using var font = new Font("Segoe UI", fs, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(text, font, Brushes.White, r, sf);
    }
}
