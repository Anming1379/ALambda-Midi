using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Navigation;
using MidiPlayer.Services;
using MediaColor = System.Windows.Media.Color;

namespace MidiPlayer.Controls;

public partial class SettingsWindow : Window
{
    private sealed record Palette(
        string Name,
        MediaColor Background,
        MediaColor Grid,
        MediaColor Note,
        MediaColor Playhead);

    // 色卡参考 OpenCode 以及 VS Code 社区主题改编：
    // One Dark Pro / Dracula / Nord / Gruvbox / Solarized Dark / Tokyo Night
    private static readonly Palette[] Palettes =
    {
        new("经典黑白",     Hex("#0A0E14"), Hex("#FFFFFF"), Hex("#FFFFFF"), Hex("#FFFFFF")),
        new("OpenCode",     Hex("#212121"), Hex("#9D7CD8"), Hex("#FAB283"), Hex("#E0E0E0")),
        new("One Dark",     Hex("#282C34"), Hex("#5C6370"), Hex("#61AFEF"), Hex("#C678DD")),
        new("Dracula",      Hex("#282A36"), Hex("#6272A4"), Hex("#BD93F9"), Hex("#FF79C6")),
        new("Nord",         Hex("#2E3440"), Hex("#4C566A"), Hex("#88C0D0"), Hex("#D8DEE9")),
        new("Gruvbox",      Hex("#282828"), Hex("#665C54"), Hex("#FABD2F"), Hex("#EBDBB2")),
        new("Solarized",    Hex("#002B36"), Hex("#586E75"), Hex("#268BD2"), Hex("#93A1A1")),
        new("Tokyo Night",  Hex("#1A1B26"), Hex("#3B4261"), Hex("#7AA2F7"), Hex("#BB9AF7"))
    };

    private ThemeSettings _theme;
    private bool _syncing;
    private int _lastTabIndex;

    public ThemeSettings Theme => _theme.Clone();
    public string? LibraryFolder { get; private set; }

    public event Action<ThemeSettings>? PreviewChanged;

    public SettingsWindow(ThemeSettings theme, string? libraryFolder)
    {
        InitializeComponent();

        _theme = theme.Clone();
        LibraryFolder = libraryFolder;
        _lastTabIndex = Tabs.SelectedIndex;

        LblVersion.Text = AppInfo.Version;
        TxtLibraryFolder.Text = libraryFolder ?? "";

        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            MidiPlayer.DwmHelper.ApplyDarkTitleBar(hwnd, 0x1B1818, 0xFAFAFA);
        };

        Loaded += (_, _) => PlayIntro();
        Tabs.SelectionChanged += OnTabChanged;

        Closing += (_, _) =>
        {
            var t = TxtLibraryFolder.Text.Trim();
            LibraryFolder = string.IsNullOrWhiteSpace(t) ? null : t;
        };

        WireEvents();
        BuildPalettes();
        SyncUiFromTheme();
        RefreshAssocButton();

        LinkAuthor.NavigateUri = new Uri(AppInfo.AuthorUrl);
        LinkAuthor.RequestNavigate += OnNavigate;
    }

    // ---------------- 动画 ----------------

    private void PlayIntro()
    {
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Shell.BeginAnimation(OpacityProperty, fade);

        var slide = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ShellShift.BeginAnimation(TranslateTransform.YProperty, slide);

        AnimateContentIn(Tabs.SelectedContent as FrameworkElement, 1);
    }

    private void OnTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;

        int index = Tabs.SelectedIndex;
        int direction = index >= _lastTabIndex ? 1 : -1;
        _lastTabIndex = index;

        AnimateContentIn(Tabs.SelectedContent as FrameworkElement, direction);
    }

    private static void AnimateContentIn(FrameworkElement? content, int direction)
    {
        if (content == null) return;

        content.BeginAnimation(OpacityProperty, null);
        content.Opacity = 0;
        var shift = new TranslateTransform(direction * 10, 0);
        content.RenderTransform = shift;

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        content.BeginAnimation(OpacityProperty, fade);

        var slide = new DoubleAnimation(direction * 10, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        shift.BeginAnimation(TranslateTransform.XProperty, slide);
    }

    // ---------------- 视觉树 ----------------

    private static bool HasAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node != null)
        {
            if (node is T) return true;
            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        return false;
    }

    // ---------------- 事件 ----------------

    private void WireEvents()
    {
        BtnBg.Click += (_, _) => PickColor(_theme.Background, "背景色", c => _theme.Background = c);
        BtnPlayhead.Click += (_, _) => PickColor(_theme.Playhead, "判定线颜色", c => _theme.Playhead = c);
        BtnGrid.Click += (_, _) => PickColor(_theme.Grid, "网格线颜色", c => _theme.Grid = c);
        BtnNote.Click += (_, _) => PickColor(_theme.Note, "音符颜色", c => _theme.Note = c);

        SldGridWeak.ValueChanged += (_, _) => UpdateOpacity(OpacityTarget.GridWeak);
        SldGridStrong.ValueChanged += (_, _) => UpdateOpacity(OpacityTarget.GridStrong);
        SldNoteInactive.ValueChanged += (_, _) => UpdateOpacity(OpacityTarget.NoteInactive);
        SldNoteActive.ValueChanged += (_, _) => UpdateOpacity(OpacityTarget.NoteActive);
        SldScrollSpeed.ValueChanged += (_, _) => UpdateScrollSpeed();
        SldPageBeats.ValueChanged += (_, _) => UpdatePageBeats();

        foreach (var slider in new[] { SldGridWeak, SldGridStrong, SldNoteInactive, SldNoteActive, SldScrollSpeed, SldPageBeats })
            slider.PreviewMouseLeftButtonDown += Slider_PreviewMouseLeftButtonDown;

        ChkShowGrid.Checked += (_, _) => SetShowGrid(true);
        ChkShowGrid.Unchecked += (_, _) => SetShowGrid(false);
        ChkShowPlayhead.Checked += (_, _) => SetShowPlayhead(true);
        ChkShowPlayhead.Unchecked += (_, _) => SetShowPlayhead(false);

        BtnBrowseLibrary.Click += OnBrowseLibrary;
        BtnAssociate.Click += OnAssociateClicked;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    private void Slider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider) return;

        // 点在滑块上时保持正常拖动
        if (HasAncestor<Thumb>(e.OriginalSource as DependencyObject)) return;

        var p = e.GetPosition(slider);
        const double thumbHalf = 8;
        double usable = Math.Max(1, slider.ActualWidth - thumbHalf * 2);
        double ratio = Math.Clamp((p.X - thumbHalf) / usable, 0, 1);
        slider.Value = slider.Minimum + (slider.Maximum - slider.Minimum) * ratio;
        e.Handled = true;
    }

    private enum OpacityTarget { GridWeak, GridStrong, NoteInactive, NoteActive }

    private void UpdateOpacity(OpacityTarget target)
    {
        if (_syncing) return;

        switch (target)
        {
            case OpacityTarget.GridWeak:
                _theme.GridWeakOpacity = (int)Math.Round(SldGridWeak.Value);
                break;
            case OpacityTarget.GridStrong:
                _theme.GridStrongOpacity = (int)Math.Round(SldGridStrong.Value);
                break;
            case OpacityTarget.NoteInactive:
                _theme.NoteInactiveOpacity = (int)Math.Round(SldNoteInactive.Value);
                break;
            case OpacityTarget.NoteActive:
                _theme.NoteActiveOpacity = (int)Math.Round(SldNoteActive.Value);
                break;
        }
        RaisePreview();
    }

    private void SetShowGrid(bool value)
    {
        if (_syncing) return;
        _theme.ShowGrid = value;
        RaisePreview();
    }

    private void SetShowPlayhead(bool value)
    {
        if (_syncing) return;
        _theme.ShowPlayhead = value;
        RaisePreview();
    }

    private void UpdateScrollSpeed()
    {
        if (_syncing) return;
        _theme.ScrollSpeed = (float)Math.Round(SldScrollSpeed.Value, 2);
        RaisePreview();
    }

    private void UpdatePageBeats()
    {
        if (_syncing) return;
        _theme.PageBeatsPerPage = (int)Math.Round(SldPageBeats.Value);
        RaisePreview();
    }

    // ---------------- 主题同步 ----------------

    private void SyncUiFromTheme()
    {
        _syncing = true;
        try
        {
            SldGridWeak.Value = _theme.GridWeakOpacity;
            SldGridStrong.Value = _theme.GridStrongOpacity;
            SldNoteInactive.Value = _theme.NoteInactiveOpacity;
            SldNoteActive.Value = _theme.NoteActiveOpacity;
            SldScrollSpeed.Value = _theme.ScrollSpeed;
            SldPageBeats.Value = _theme.PageBeatsPerPage;
            ChkShowGrid.IsChecked = _theme.ShowGrid;
            ChkShowPlayhead.IsChecked = _theme.ShowPlayhead;
        }
        finally
        {
            _syncing = false;
        }

        UpdateSwatches();
        UpdateOpacityLabels();
        UpdateEnabledStates();
    }

    private void RaisePreview()
    {
        UpdateSwatches();
        UpdateOpacityLabels();
        UpdateEnabledStates();
        PreviewChanged?.Invoke(_theme.Clone());
    }

    private void UpdateSwatches()
    {
        BtnBg.Background = new SolidColorBrush(_theme.Background);
        BtnPlayhead.Background = new SolidColorBrush(_theme.Playhead);
        BtnGrid.Background = new SolidColorBrush(_theme.Grid);
        BtnNote.Background = new SolidColorBrush(_theme.Note);
    }

    private void UpdateOpacityLabels()
    {
        LblGridWeak.Text = $"{_theme.GridWeakOpacity}%";
        LblGridStrong.Text = $"{_theme.GridStrongOpacity}%";
        LblNoteInactive.Text = $"{_theme.NoteInactiveOpacity}%";
        LblNoteActive.Text = $"{_theme.NoteActiveOpacity}%";
        LblScrollSpeed.Text = $"{_theme.ScrollSpeed:0.00}×";
        LblPageBeats.Text = $"{_theme.PageBeatsPerPage} 拍";
    }

    private void UpdateEnabledStates()
    {
        BtnGrid.IsEnabled = _theme.ShowGrid;
        SldGridWeak.IsEnabled = _theme.ShowGrid;
        SldGridStrong.IsEnabled = _theme.ShowGrid;
        BtnPlayhead.IsEnabled = _theme.ShowPlayhead;
    }

    private void PickColor(MediaColor current, string title, Action<MediaColor> apply)
    {
        var dlg = new ColorPickerWindow(current) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        apply(dlg.SelectedColor);
        RaisePreview();
    }

    // ---------------- 色卡 ----------------

    private void BuildPalettes()
    {
        foreach (var p in Palettes)
        {
            var grid = new Grid();
            for (int i = 0; i < 4; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition());

            var colors = new[] { p.Background, p.Grid, p.Note, p.Playhead };
            for (int i = 0; i < colors.Length; i++)
            {
                var chip = new Border { Background = new SolidColorBrush(colors[i]) };
                Grid.SetColumn(chip, i);
                grid.Children.Add(chip);
            }

            var btn = new Button
            {
                Style = (Style)FindResource("PaletteBlockStyle"),
                Content = grid,
                ToolTip = p.Name
            };
            btn.Click += (_, _) => ApplyPalette(p);
            PalettePanel.Children.Add(btn);
        }
    }

    private void ApplyPalette(Palette p)
    {
        _theme.Background = p.Background;
        _theme.Playhead = p.Playhead;
        _theme.Grid = p.Grid;
        _theme.Note = p.Note;

        SyncUiFromTheme();
        RaisePreview();
    }

    private static MediaColor Hex(string hex)
        => (MediaColor)ColorConverter.ConvertFromString(hex);

    // ---------------- 文件关联 ----------------

    private void OnAssociateClicked(object sender, RoutedEventArgs e)
    {
        if (FileAssociationService.IsRegistered())
        {
            var r = MessageBox.Show(
                "要取消 .mid 文件与本程序的关联吗？",
                "确认", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;

            FileAssociationService.Unregister();
            RefreshAssocButton();
            return;
        }

        var ok = FileAssociationService.Register();
        RefreshAssocButton();

        if (ok)
        {
            var r = MessageBox.Show(
                "注册成功！\n\n" +
                "如果双击 .mid 文件仍然用其他程序打开，\n" +
                "请右键 → 打开方式 → 选择其他应用，\n" +
                "找到 ALambda Midi 并勾选\"始终使用\"。\n\n" +
                "是否现在打开 Windows 的默认应用设置页？",
                "注册完成",
                MessageBoxButton.YesNo, MessageBoxImage.Information);

            if (r == MessageBoxResult.Yes)
                FileAssociationService.OpenDefaultAppsSettings();
        }
        else
        {
            MessageBox.Show("注册失败。可能是权限或系统限制。", "错误",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RefreshAssocButton()
    {
        if (FileAssociationService.IsRegistered())
        {
            BtnAssociate.Content = "取消关联";
            LblAssocHint.Text = "已关联到本程序。双击 .mid 将用 ALambda Midi 打开";
        }
        else
        {
            BtnAssociate.Content = "注册";
            LblAssocHint.Text = "注册后可在右键菜单中看到 ALambda Midi";
        }
    }

    // ---------------- 音乐库 ----------------

    private void OnBrowseLibrary(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择 MIDI 库文件夹",
            InitialDirectory = TxtLibraryFolder.Text
        };
        if (dlg.ShowDialog(this) == true)
            TxtLibraryFolder.Text = dlg.FolderName;
    }

    // ---------------- 关于页链接 ----------------

    private static void OnNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch { }
        e.Handled = true;
    }
}
