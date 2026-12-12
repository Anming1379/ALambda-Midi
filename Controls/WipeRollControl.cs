using System;
using MidiPlayer.Services;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using Color = System.Windows.Media.Color;

namespace MidiPlayer.Controls;

/// <summary>
/// 横向擦拭可视化。
/// 音符整体从右向左滚动；碰到判定线时，用从左到右的擦拭动画显现；
/// 时值结束后，也用从左到右的擦拭动画消失。
/// </summary>
public class WipeRollControl : RollControlBase
{
    private const int LowNote = 21;
    private const int HighNote = 108;
    private const int NoteRange = HighNote - LowNote + 1;
    private const float TopPad = 24;
    private const float BottomPad = 24;
    private const float VisibleSecondsRight = 1.0f;

    /// <summary>擦拭显现 / 消失的最长时间。</summary>
    private const float MaxRevealSeconds = 0.32f;
    private const float MaxHideSeconds = 0.28f;

    /// <summary>擦拭时长最多占音符时值的比例，避免短音符还没完成擦拭就结束。</summary>
    private const float RevealDurationRatio = 0.65f;
    private const float HideDurationRatio = 0.70f;

    private const float MinWipeSeconds = 0.05f;

    /// <summary>擦拭前沿的颜色（应用主题紫），会在音符上形成一条亮边。</summary>
    private static readonly Color WipeEdgeColor = Color.FromRgb(0x8B, 0x5C, 0xF6);

    private readonly SKPaint _playheadPaint     = new();
    private readonly SKPaint _notePaint         = new() { IsAntialias = true };
    private readonly SKPaint _ghostPaint        = new() { IsAntialias = true };
    private readonly SKPaint _gridWeakPaint     = new();
    private readonly SKPaint _gridStrongPaint   = new();
    private readonly SKPaint _wipeEdgePaint     = new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 2
    };
    private readonly SKPaint _wipeGlowPaint = new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 9
    };

    protected override void OnPaint(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        int w = e.Info.Width;
        int h = e.Info.Height;
        canvas.Clear(ToSK(BackgroundColor));

        if (w <= 0 || h <= 0) return;

        float playheadX = w * 0.5f;
        float pps = playheadX / VisibleSecondsRight * Math.Clamp(ScrollSpeed, 0.1f, 5f);
        float laneH = (h - TopPad - BottomPad) / NoteRange;
        if (laneH <= 0) return;

        var now = CurrentTimeProvider?.Invoke() ?? TimeSpan.Zero;
        float nowSec = (float)now.TotalSeconds;

        // 1. 网格线
        if (ShowGrid)
        {
            _gridWeakPaint.Color   = ToSK(GridWeakColor);
            _gridStrongPaint.Color = ToSK(GridStrongColor);

            foreach (var beat in BeatLines)
            {
                float x = playheadX + ((float)beat.Time.TotalSeconds - nowSec) * pps;
                if (x < 0) continue;
                if (x > w) break;

                int xi = (int)MathF.Round(x);
                if (xi < 0 || xi > w) continue;

                canvas.DrawRect(xi, 0, 1, h,
                    beat.IsMeasureStart ? _gridStrongPaint : _gridWeakPaint);
            }
        }

        // 2. 音符
        _ghostPaint.Color = ToSK(NoteInactiveColor);
        _notePaint.Color  = ToSK(NoteActiveColor);

        foreach (var note in Notes)
            DrawNote(canvas, note, nowSec, playheadX, pps, laneH, w);

        // 3. 判定线
        if (ShowPlayhead)
        {
            _playheadPaint.Color = ToSK(PlayheadColor);
            canvas.DrawRect((int)playheadX - 1, 0, 2, h, _playheadPaint);
        }
    }

    private void DrawNote(SKCanvas canvas, NoteInfo note, float nowSec,
                          float playheadX, float pps, float laneH, int w)
    {
        float startSec = (float)note.Start.TotalSeconds;
        float durSec   = Math.Max((float)note.Duration.TotalSeconds, 0.001f);
        float endSec   = startSec + durSec;

        float hideSeconds = Math.Min(MaxHideSeconds,
            Math.Max(MinWipeSeconds, durSec * HideDurationRatio));

        float xStart = playheadX + (startSec - nowSec) * pps;
        float xEnd   = playheadX + (endSec   - nowSec) * pps;
        if (xEnd < 0 || xStart > w) return;

        int i = HighNote - note.NoteNumber;
        if (i < 0 || i >= NoteRange) return;

        float y = TopPad + i * laneH;
        var rect = new SKRect(xStart, y + 1, xEnd, y + laneH - 1);

        // 极短的音符也保留一点可见宽度
        if (rect.Width < 1f) rect.Right = rect.Left + 1f;

        float radius = Math.Min(3f, Math.Min(laneH * 0.3f, rect.Width * 0.25f));

        // ---- 还没到判定线：淡淡的预影，随网格一起向左移动 ----
        if (nowSec < startSec)
        {
            if (xStart < w)
                canvas.DrawRoundRect(rect, radius, radius, _ghostPaint);
            return;
        }

        // ---- 正在发声：先擦拭显现，再保持亮色 ----
        if (nowSec < endSec)
        {
            float revealSeconds = Math.Min(durSec,
                Math.Min(MaxRevealSeconds,
                    Math.Max(MinWipeSeconds, durSec * RevealDurationRatio)));
            float revealT = (nowSec - startSec) / revealSeconds;

            if (revealT < 1f)
            {
                // 五次缓出：擦拭前沿先快后慢，尾巴更陡
                revealT = EaseOutQuint(revealT);

                // 擦拭前沿从左向右推进：左侧已经显现，右侧仍是预影
                float boundary = xStart + rect.Width * revealT;

                if (boundary < xEnd - 0.5f)
                    DrawClipped(canvas, rect, radius, boundary, xEnd, _ghostPaint);

                if (boundary > xStart + 0.5f)
                {
                    DrawClipped(canvas, rect, radius, xStart, boundary, _notePaint);
                    DrawWipeEdge(canvas, boundary, rect.Top, rect.Bottom);
                }
                return;
            }

            canvas.DrawRoundRect(rect, radius, radius, _notePaint);
            return;
        }

        // ---- 时值结束：从左向右擦拭隐藏（从远端收回判定线） ----
        float hideT = (nowSec - endSec) / hideSeconds;
        if (hideT < 1f)
        {
            // 五次缓出：擦除前沿先快后慢，尾巴更陡
            hideT = EaseOutQuint(hideT);
            float hideBoundary = xStart + rect.Width * hideT;

            // 已经擦掉的左侧变回未激活预影
            if (hideBoundary > xStart + 0.5f)
                DrawClipped(canvas, rect, radius, xStart, hideBoundary, _ghostPaint);

            // 右侧还没擦掉的亮色部分
            if (hideBoundary < xEnd - 0.5f)
            {
                DrawClipped(canvas, rect, radius, hideBoundary, xEnd, _notePaint);
                DrawWipeEdge(canvas, hideBoundary, rect.Top, rect.Bottom);
            }
            return;
        }

        // 擦拭完成后，未激活音符继续留在画面上随网格向左移动
        if (xStart < w)
            canvas.DrawRoundRect(rect, radius, radius, _ghostPaint);
    }

    private static void DrawClipped(SKCanvas canvas, SKRect rect, float radius,
                                    float clipLeft, float clipRight, SKPaint paint)
    {
        canvas.Save();
        canvas.ClipRect(new SKRect(clipLeft, rect.Top - 1f, clipRight, rect.Bottom + 1f));
        canvas.DrawRoundRect(rect, radius, radius, paint);
        canvas.Restore();
    }

    /// <summary>五次缓出：t 从 0 到 1 时，进度先快后慢，尾部收得更陡。</summary>
    private static float EaseOutQuint(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float inv = 1f - t;
        float inv2 = inv * inv;
        return 1f - inv2 * inv2 * inv;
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
}
