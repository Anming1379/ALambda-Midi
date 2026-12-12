using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using MidiPlayer.Services;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using Color = System.Windows.Media.Color;

namespace MidiPlayer.Controls;

/// <summary>
/// 翻页式可视化：每页展示可配置的拍数（默认 4 拍），播放头从左向右扫过。
/// 音符被播放头碰到时，以「从左向右」的擦拭动画显现，播放结束后保留；
/// 播放头扫完一页后从左侧重新开始，旧页音符以同样方向擦拭消失。
/// </summary>
public class PageRollControl : RollControlBase
{
    private const int LowNote = 21;
    private const int HighNote = 108;
    private const int NoteRange = HighNote - LowNote + 1;

    private const float PageMargin = 28f;
    private const float PageInnerPad = 16f;

    private int _beatsPerPage = 4;

    /// <summary>每页展示的拍数，范围 1–8，默认 4。</summary>
    public int BeatsPerPage
    {
        get => _beatsPerPage;
        set
        {
            int v = Math.Clamp(value, 1, 8);
            if (v == _beatsPerPage) return;
            _beatsPerPage = v;
            ResetPageState();
        }
    }

    private const float MaxRevealSeconds = 0.32f;
    private const float MaxHideSeconds = 0.28f;
    private const float RevealDurationRatio = 0.65f;
    private const float MinWipeSeconds = 0.05f;

    private static readonly Color WipeEdgeColor = Color.FromRgb(0x8B, 0x5C, 0xF6);

    private readonly SKPaint _notePaint        = new() { IsAntialias = true };
    private readonly SKPaint _gridWeakPaint    = new();
    private readonly SKPaint _gridStrongPaint  = new();
    private readonly SKPaint _playheadPaint    = new();
    private readonly SKPaint _wipeEdgePaint    = new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 2
    };
    private readonly SKPaint _wipeGlowPaint = new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 8
    };

    private readonly record struct PageWindow(float Start, float End);

    private int _pageIndex = -1;
    private int _prevPageIndex = -1;
    private float _pageSwitchSec;
    private float _lastNowSec;
    private bool _hasLastNow;

    private int _pageCountKey = -1;
    private float _pageFirstKey;

    protected override void OnPaint(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        int w = e.Info.Width;
        int h = e.Info.Height;
        canvas.Clear(ToSK(BackgroundColor));
        if (w <= 0 || h <= 0) return;

        var pages = BuildPages();
        if (pages.Count == 0) return;

        ResetPageStateIfPageListChanged(pages);

        var now = CurrentTimeProvider?.Invoke() ?? TimeSpan.Zero;
        float nowSec = (float)now.TotalSeconds;
        int pageIndex = FindPageIndex(pages, nowSec);
        UpdatePageTransition(pages, pageIndex, nowSec);
        if (_pageIndex < 0 || _pageIndex >= pages.Count) _pageIndex = pageIndex;

        var page = pages[_pageIndex];
        float duration = Math.Max(0.001f, page.End - page.Start);

        float pageLeft = PageMargin;
        float pageTop = PageMargin;
        float pageRight = w - PageMargin;
        float pageBottom = h - PageMargin;
        float pageWidth = pageRight - pageLeft;
        float pageHeight = pageBottom - pageTop;
        if (pageWidth < 40f || pageHeight < 40f) return;

        float contentLeft = pageLeft + PageInnerPad;
        float contentTop = pageTop + PageInnerPad;
        float contentRight = pageRight - PageInnerPad;
        float contentBottom = pageBottom - PageInnerPad;
        float contentWidth = contentRight - contentLeft;
        float contentHeight = contentBottom - contentTop;
        if (contentWidth < 10f || contentHeight < 10f) return;

        float laneH = contentHeight / NoteRange;

        // 1. 静态网格
        DrawGrid(canvas, page, duration, contentLeft, contentWidth, contentTop, contentBottom);

        // 2. 当前页音符（被播放头扫到后显示，之后保持）
        canvas.Save();
        canvas.ClipRect(new SKRect(contentLeft - 1f, contentTop - 2f,
                                   contentRight + 1f, contentBottom + 2f));
        DrawCurrentPageNotes(canvas, page, nowSec, duration,
                             contentLeft, contentTop, contentWidth, laneH);
        // 3. 上一页音符的翻页擦拭
        DrawPreviousPageNotes(canvas, pages, nowSec,
                              contentLeft, contentTop, contentWidth, laneH);
        canvas.Restore();

        // 4. 播放头
        if (ShowPlayhead)
        {
            float progress = Math.Clamp((nowSec - page.Start) / duration, 0f, 1f);
            float x = contentLeft + contentWidth * progress;
            _playheadPaint.Color = ToSK(PlayheadColor);
            canvas.DrawRect((int)x - 1, (int)contentTop, 2,
                            (int)(contentBottom - contentTop), _playheadPaint);
        }
    }

    // ---------------- 分页 ----------------

    private List<PageWindow> BuildPages()
    {
        var starts = BeatLines
            .Where(b => b.Time >= TimeSpan.Zero)
            .Select(b => (float)b.Time.TotalSeconds)
            .Distinct()
            .OrderBy(t => t)
            .ToList();

        if (starts.Count == 0) starts.Add(0f);
        if (starts[0] > 0.001f) starts.Insert(0, 0f);

        float songEnd = 0f;
        foreach (var n in Notes)
            songEnd = Math.Max(songEnd, (float)(n.Start + n.Duration).TotalSeconds);

        float beatLength = 2.0f;
        if (starts.Count >= 2)
            beatLength = Math.Max(0.05f, starts[1] - starts[0]);

        var pages = new List<PageWindow>();
        for (int i = 0; i < starts.Count; i += _beatsPerPage)
        {
            float start = starts[i];
            float end;
            if (i + _beatsPerPage < starts.Count)
                end = starts[i + _beatsPerPage];
            else
                end = Math.Max(start + _beatsPerPage * beatLength, songEnd + 0.4f);

            if (end <= start) end = start + _beatsPerPage * beatLength;
            pages.Add(new PageWindow(start, end));
        }
        return pages;
    }

    private static int FindPageIndex(IReadOnlyList<PageWindow> pages, float nowSec)
    {
        for (int i = pages.Count - 1; i >= 0; i--)
            if (nowSec >= pages[i].Start) return i;
        return 0;
    }

    private void ResetPageStateIfPageListChanged(IReadOnlyList<PageWindow> pages)
    {
        int countKey = pages.Count;
        float firstKey = pages[0].Start;
        if (countKey == _pageCountKey && Math.Abs(firstKey - _pageFirstKey) < 0.001f) return;

        _pageCountKey = countKey;
        _pageFirstKey = firstKey;
        _pageIndex = -1;
        _prevPageIndex = -1;
        _hasLastNow = false;
    }

    private void UpdatePageTransition(IReadOnlyList<PageWindow> pages, int pageIndex, float nowSec)
    {
        if (_pageIndex < 0)
        {
            _pageIndex = pageIndex;
            _prevPageIndex = -1;
        }
        else if (pageIndex != _pageIndex)
        {
            bool jumped = _hasLastNow && Math.Abs(nowSec - _lastNowSec) > 0.5f;
            if (!jumped && pageIndex == _pageIndex + 1)
            {
                _prevPageIndex = _pageIndex;
                _pageSwitchSec = nowSec;
            }
            else
            {
                _prevPageIndex = -1;
            }
            _pageIndex = pageIndex;
        }

        _lastNowSec = nowSec;
        _hasLastNow = true;

        if (_prevPageIndex < 0) return;
        if (_prevPageIndex >= pages.Count || nowSec - _pageSwitchSec >= MaxHideSeconds)
            _prevPageIndex = -1;
    }

    // ---------------- 绘制 ----------------

    private void DrawGrid(SKCanvas canvas, PageWindow page, float duration,
                          float contentLeft, float contentWidth,
                          float contentTop, float contentBottom)
    {
        if (!ShowGrid) return;

        _gridWeakPaint.Color   = ToSK(GridWeakColor);
        _gridStrongPaint.Color = ToSK(GridStrongColor);
        float gridHeight = contentBottom - contentTop;

        foreach (var beat in BeatLines)
        {
            float t = (float)beat.Time.TotalSeconds;
            if (t < page.Start - 0.001f) continue;
            if (t > page.End + 0.001f) break;

            float ratio = (t - page.Start) / duration;
            int x = (int)MathF.Round(contentLeft + contentWidth * ratio);
            if (x < 0 || x > (int)(contentLeft + contentWidth)) continue;

            canvas.DrawRect(x, (int)contentTop, 1, (int)gridHeight,
                beat.IsMeasureStart ? _gridStrongPaint : _gridWeakPaint);
        }
    }

    private void DrawCurrentPageNotes(SKCanvas canvas, PageWindow page, float nowSec,
                                      float duration, float contentLeft, float contentTop,
                                      float contentWidth, float laneH)
    {
        foreach (var note in Notes)
        {
            float startSec = (float)note.Start.TotalSeconds;
            float durSec = Math.Max((float)note.Duration.TotalSeconds, 0.001f);
            float endSec = startSec + durSec;

            if (endSec <= page.Start || startSec >= page.End) continue;
            if (startSec > nowSec) continue;

            float revealT = 1f;
            if (startSec >= page.Start)
            {
                float revealSeconds = Math.Min(durSec,
                    Math.Min(MaxRevealSeconds,
                        Math.Max(MinWipeSeconds, durSec * RevealDurationRatio)));
                revealT = EaseOutQuint(Math.Clamp((nowSec - startSec) / revealSeconds, 0f, 1f));
            }
            if (revealT <= 0.001f) continue;

            if (!TryGetNoteRect(note, page, duration, contentLeft, contentTop,
                                contentWidth, laneH, out var rect, out float radius))
                continue;

            _notePaint.Color = ToSK(NoteActiveColor);

            if (revealT >= 0.999f)
            {
                canvas.DrawRoundRect(rect, radius, radius, _notePaint);
                continue;
            }

            // 与播放头同向：从音符左端向右端显现
            float boundary = rect.Left + rect.Width * revealT;
            if (boundary <= rect.Left + 0.5f) continue;

            DrawClipped(canvas, rect, radius, rect.Left, boundary, _notePaint);
            DrawWipeEdge(canvas, boundary, rect.Top, rect.Bottom);
        }
    }

    private void DrawPreviousPageNotes(SKCanvas canvas, IReadOnlyList<PageWindow> pages,
                                       float nowSec, float contentLeft, float contentTop,
                                       float contentWidth, float laneH)
    {
        if (_prevPageIndex < 0 || _prevPageIndex >= pages.Count) return;

        float hideT = (nowSec - _pageSwitchSec) / MaxHideSeconds;
        if (hideT >= 1f)
        {
            _prevPageIndex = -1;
            return;
        }
        hideT = EaseOutQuint(Math.Clamp(hideT, 0f, 1f));

        var oldPage = pages[_prevPageIndex];
        float oldDuration = Math.Max(0.001f, oldPage.End - oldPage.Start);

        foreach (var note in Notes)
        {
            float startSec = (float)note.Start.TotalSeconds;
            float durSec = Math.Max((float)note.Duration.TotalSeconds, 0.001f);
            float endSec = startSec + durSec;

            if (endSec <= oldPage.Start || startSec >= oldPage.End) continue;

            float revealAtEnd = 1f;
            if (startSec >= oldPage.Start)
            {
                float revealSeconds = Math.Min(durSec,
                    Math.Min(MaxRevealSeconds,
                        Math.Max(MinWipeSeconds, durSec * RevealDurationRatio)));
                revealAtEnd = EaseOutQuint(
                    Math.Clamp((oldPage.End - startSec) / revealSeconds, 0f, 1f));
            }
            if (revealAtEnd <= 0.001f) continue;

            if (!TryGetNoteRect(note, oldPage, oldDuration, contentLeft, contentTop,
                                contentWidth, laneH, out var rect, out float radius))
                continue;

            // 旧页显现区域（左侧）∩ 左向右隐藏区域（右侧）
            float hideBoundary = rect.Left + rect.Width * hideT;
            float revealRight = rect.Left + rect.Width * revealAtEnd;
            float leftBound = hideBoundary;
            float rightBound = revealRight;
            if (rightBound <= leftBound + 0.5f) continue;

            _notePaint.Color = ToSK(NoteActiveColor);
            DrawClipped(canvas, rect, radius, leftBound, rightBound, _notePaint);
            DrawWipeEdge(canvas, leftBound, rect.Top, rect.Bottom);
        }
    }

    private bool TryGetNoteRect(NoteInfo note, PageWindow page, float duration,
                                float contentLeft, float contentTop,
                                float contentWidth, float laneH,
                                out SKRect rect, out float radius)
    {
        rect = default;
        radius = 0f;

        int i = HighNote - note.NoteNumber;
        if (i < 0 || i >= NoteRange) return false;

        float startSec = (float)note.Start.TotalSeconds;
        float durSec = Math.Max((float)note.Duration.TotalSeconds, 0.001f);
        float endSec = startSec + durSec;

        float x0 = contentLeft + (startSec - page.Start) / duration * contentWidth;
        float x1 = contentLeft + (endSec - page.Start) / duration * contentWidth;
        if (x1 - x0 < 1f) x1 = x0 + 1f;

        float y = contentTop + i * laneH;
        rect = new SKRect(x0, y + 1f, x1, y + laneH - 1f);

        if (rect.Width < 0.75f) rect.Right = rect.Left + 0.75f;
        radius = Math.Min(3f, Math.Min(laneH * 0.3f, rect.Width * 0.25f));
        return true;
    }

    private static void DrawClipped(SKCanvas canvas, SKRect rect, float radius,
                                    float clipLeft, float clipRight, SKPaint paint)
    {
        canvas.Save();
        canvas.ClipRect(new SKRect(clipLeft, rect.Top - 1f, clipRight, rect.Bottom + 1f));
        canvas.DrawRoundRect(rect, radius, radius, paint);
        canvas.Restore();
    }

    private void DrawWipeEdge(SKCanvas canvas, float x, float top, float bottom)
    {
        float laneHeight = Math.Max(1f, bottom - top);
        _wipeGlowPaint.StrokeWidth = Math.Clamp(laneHeight * 0.9f, 4f, 9f);
        _wipeGlowPaint.Color = new SKColor(
            WipeEdgeColor.R, WipeEdgeColor.G, WipeEdgeColor.B, 80);
        _wipeEdgePaint.Color = new SKColor(
            WipeEdgeColor.R, WipeEdgeColor.G, WipeEdgeColor.B, 235);

        canvas.DrawLine(x, top + 1f, x, bottom - 1f, _wipeGlowPaint);
        canvas.DrawLine(x, top + 1f, x, bottom - 1f, _wipeEdgePaint);
    }

    private static float EaseOutQuint(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float inv = 1f - t;
        float inv2 = inv * inv;
        return 1f - inv2 * inv2 * inv;
    }

    /// <summary>加载新文件时清空翻页状态。</summary>
    public void ResetPageState()
    {
        _pageIndex = -1;
        _prevPageIndex = -1;
        _hasLastNow = false;
        _pageCountKey = -1;
    }
}
