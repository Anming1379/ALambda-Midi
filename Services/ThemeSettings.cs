using System;
using System.Windows.Media;

namespace MidiPlayer.Services;

/// <summary>
/// 可视化主题：网格 / 音符共用一种颜色，各自用不透明度区分强弱与激活状态。
/// </summary>
public sealed class ThemeSettings
{
    public Color Background { get; set; } = Color.FromRgb(0x0A, 0x0E, 0x14);
    public Color Playhead   { get; set; } = Color.FromRgb(0xFF, 0xFF, 0xFF);
    public bool  ShowPlayhead { get; set; } = true;

    public Color Grid       { get; set; } = Color.FromRgb(0xFF, 0xFF, 0xFF);
    public int   GridWeakOpacity   { get; set; } = 5;
    public int   GridStrongOpacity { get; set; } = 15;
    public bool  ShowGrid   { get; set; } = true;

    public Color Note       { get; set; } = Color.FromRgb(0xFF, 0xFF, 0xFF);
    public int   NoteInactiveOpacity { get; set; } = 10;
    public int   NoteActiveOpacity   { get; set; } = 100;

    public float ScrollSpeed { get; set; } = 1.0f;
    public int   PageBeatsPerPage { get; set; } = 4;

    public Color GridWeakColor     => WithOpacity(Grid, GridWeakOpacity);
    public Color GridStrongColor   => WithOpacity(Grid, GridStrongOpacity);
    public Color NoteInactiveColor => WithOpacity(Note, NoteInactiveOpacity);
    public Color NoteActiveColor   => WithOpacity(Note, NoteActiveOpacity);

    public ThemeSettings Clone() => (ThemeSettings)MemberwiseClone();

    public static ThemeSettings CreateDefault() => new();

    public static ThemeSettings FromConfig(AppConfig cfg)
    {
        var c = cfg.Colors;
        var bg = AppConfig.ParseColor(c.Background, Color.FromRgb(0x0A, 0x0E, 0x14));
        var ph = AppConfig.ParseColor(c.Playhead, Color.FromRgb(0xFF, 0xFF, 0xFF));
        var gw = AppConfig.ParseColor(c.GridWeak, Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
        var gs = AppConfig.ParseColor(c.GridStrong, Color.FromArgb(0x5A, 0xFF, 0xFF, 0xFF));
        var ni = AppConfig.ParseColor(c.NoteInactive, Color.FromArgb(0x3C, 0xFF, 0xFF, 0xFF));
        var na = AppConfig.ParseColor(c.NoteActive, Color.FromRgb(0xFF, 0xFF, 0xFF));

        // 旧版配置里网格 / 音符的两种状态可能用了不同 RGB；
        // 新规则统一取更醒目的那一个作为基色，只保留各自的不透明度。
        int gwPct = ToPercent(gw.A);
        int gsPct = ToPercent(gs.A);
        int niPct = ToPercent(ni.A);
        int naPct = ToPercent(na.A);

        // 老版本的默认不透明度是 16 / 35 / 24 / 100，升级到 5 / 15 / 10 / 100
        if (gwPct == 16 && gsPct == 35 && niPct == 24 && naPct == 100)
        {
            gwPct = 5;
            gsPct = 15;
            niPct = 10;
        }

        return new ThemeSettings
        {
            Background   = bg,
            Playhead     = ph,
            ShowPlayhead = c.ShowPlayhead,
            Grid         = Color.FromRgb(gs.R, gs.G, gs.B),
            GridWeakOpacity   = gwPct,
            GridStrongOpacity = gsPct,
            ShowGrid     = cfg.ShowGrid,
            Note         = Color.FromRgb(na.R, na.G, na.B),
            NoteInactiveOpacity = niPct,
            NoteActiveOpacity   = naPct,
            ScrollSpeed  = Math.Clamp(cfg.ScrollSpeed, 0.5f, 2.0f),
            PageBeatsPerPage = Math.Clamp(cfg.PageBeatsPerPage, 1, 8)
        };
    }

    public void WriteTo(AppConfig cfg)
    {
        cfg.ShowGrid = ShowGrid;

        var c = cfg.Colors;
        c.Background    = AppConfig.FormatColor(Background);
        c.Playhead      = AppConfig.FormatColor(Playhead);
        c.ShowPlayhead  = ShowPlayhead;
        c.GridWeak      = AppConfig.FormatColor(GridWeakColor);
        c.GridStrong    = AppConfig.FormatColor(GridStrongColor);
        c.NoteInactive  = AppConfig.FormatColor(NoteInactiveColor);
        c.NoteActive    = AppConfig.FormatColor(NoteActiveColor);

        cfg.ScrollSpeed = Math.Clamp(ScrollSpeed, 0.5f, 2.0f);
        cfg.PageBeatsPerPage = Math.Clamp(PageBeatsPerPage, 1, 8);
    }

    public static Color WithOpacity(Color color, int percent)
    {
        int alpha = (int)Math.Round(Math.Clamp(percent, 0, 100) * 255.0 / 100.0);
        return Color.FromArgb((byte)alpha, color.R, color.G, color.B);
    }

    private static int ToPercent(byte alpha) => (int)Math.Round(alpha * 100.0 / 255.0);
}
