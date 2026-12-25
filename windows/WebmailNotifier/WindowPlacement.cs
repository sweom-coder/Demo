using System.Drawing;

namespace WebmailNotifier;

/// <summary>
/// 알리미 창 크기·위치(v0.6.9). 처음엔 화면에 맞춘 넉넉한 크기(로그인 화면 전체가 여유 있게 보이는 약 1950×1450, 화면의 95% 안),
/// 그 뒤로는 사용자가 마지막으로 둔 크기·위치를 기억한다. 순수 계산만(시험용으로 분리).
/// </summary>
public static class WindowPlacement
{
    public static readonly Size Preferred = new(1950, 1450);
    public static readonly Size Minimum = new(1000, 700);

    /// <summary>
    /// 긴 설정 창(v0.7.5): 내용 크기(content)에 창 테두리(chrome)를 더한 창이 작업 영역(work)의 95%를 넘으면 그 안으로 줄인다.
    /// 줄였으면 세로 스크롤 막대 폭(scrollBar)만큼 넓힌다. 기준 창(owner) 가운데에 두되 작업 영역 밖으로 나가지 않게. 돌려주는 값은 창 전체 자리.
    /// </summary>
    public static Rectangle FitDialog(Size content, Size chrome, int scrollBar, Rectangle work, Rectangle? owner)
    {
        int maxW = (int)(work.Width * 0.95), maxH = (int)(work.Height * 0.95);
        int h = content.Height + chrome.Height;
        bool scroll = h > maxH;
        int w = content.Width + chrome.Width + (scroll ? scrollBar : 0);
        w = Math.Min(w, maxW);
        h = Math.Min(h, maxH);
        var c = owner is { } o && o.Width > 0 ? new Point(o.Left + o.Width / 2, o.Top + o.Height / 2)
                                              : new Point(work.Left + work.Width / 2, work.Top + work.Height / 2);
        int x = Math.Clamp(c.X - w / 2, work.Left, Math.Max(work.Left, work.Right - w));
        int y = Math.Clamp(c.Y - h / 2, work.Top, Math.Max(work.Top, work.Bottom - h));
        return new Rectangle(x, y, w, h);
    }

    /// <summary>처음 크기: 바라는 크기를 작업 영역의 95% 안으로 줄이고 가운데에 둔다.</summary>
    public static Rectangle Default(Rectangle work)
    {
        int w = Math.Min(Preferred.Width, (int)(work.Width * 0.95));
        int h = Math.Min(Preferred.Height, (int)(work.Height * 0.95));
        w = Math.Max(Math.Min(Minimum.Width, work.Width), w);
        h = Math.Max(Math.Min(Minimum.Height, work.Height), h);
        return new Rectangle(work.Left + (work.Width - w) / 2, work.Top + (work.Height - h) / 2, w, h);
    }

    /// <summary>
    /// 저장된 자리를 쓸지 정한다. 저장값이 없거나 너무 작거나, 어느 화면과도 겹치는 부분이 작으면(모니터를 뗀 경우 등) null.
    /// 쓸 수 있으면 그 화면 작업 영역 안으로 끌어와 돌려준다.
    /// </summary>
    public static Rectangle? Restore(int[]? saved, IReadOnlyList<Rectangle> works)
    {
        if (saved is not { Length: 4 } || works.Count == 0) return null;
        var r = new Rectangle(saved[0], saved[1], saved[2], saved[3]);
        if (r.Width < Minimum.Width || r.Height < Minimum.Height) return null;
        Rectangle? best = null;
        long bestArea = 0;
        foreach (var w in works)
        {
            var i = Rectangle.Intersect(w, r);
            long a = (long)Math.Max(0, i.Width) * Math.Max(0, i.Height);
            if (a > bestArea) { bestArea = a; best = w; }
        }
        if (best is not { } wa || bestArea < (long)r.Width * r.Height / 4) return null;
        int width = Math.Min(r.Width, wa.Width), height = Math.Min(r.Height, wa.Height);
        int x = Math.Clamp(r.X, wa.Left, wa.Right - width), y = Math.Clamp(r.Y, wa.Top, wa.Bottom - height);
        return new Rectangle(x, y, width, height);
    }
}
