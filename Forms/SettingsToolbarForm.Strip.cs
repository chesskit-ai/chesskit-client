using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace ChessKit;

public sealed partial class SettingsToolbarForm
{
    private static readonly Color StripBack = Color.FromArgb(21, 24, 29);
    private static readonly Color StripMint = Color.FromArgb(113, 226, 190);
    private static readonly Color StripInk = Color.FromArgb(204, 213, 225);
    private const int PaddingX = 9;
    private const int ToolSize = 30;
    private const int StatusSpace = 38;
    private const int MetricsSpace = 256;
    private int _displayedCooldown;
    private bool _statusInEngine;
    private ToolbarButton _engineButton = null!;
    private ToolbarButton _whiteSide = null!, _bothSides = null!;

    private void InitializeButtons()
    {
        int x = PaddingX;
        ToolbarButton Add(string key, string tip, string[]? icon, Action click, bool active = false,
            int width = 32, int gap = 2, ButtonType type = ButtonType.Toggle)
        {
            var button = new ToolbarButton
            {
                SettingKey = key, Tooltip = tip, IconPaths = icon, Action = click,
                Bounds = new Rectangle(x, (StripHeight - ToolSize) / 2, width, ToolSize),
                Type = type, IsActive = active, Gap = gap
            };
            x += width + gap;
            _buttons.Add(button);
            return button;
        }

        Add("Settings", "Settings", IconRenderer.Paths.Settings, ToggleExpanded, gap:10)
            .IconActivePaths = IconRenderer.Paths.ChevronUp;

        _whiteSide = Add("White", "White", null, ToggleAnalysisWhite, _analysisWhite, 38, 1);
        _whiteSide.IsWhiteButton = true;
        var black = Add("Black", "Black", null, ToggleAnalysisBlack, _analysisBlack, 38, 1);
        black.IsBlackButton = true;
        _bothSides = Add("Both", "Both sides", null, ToggleAnalysisBoth, _analysisBoth, 58, 6);
        _bothSides.Text = "W+B";
        Add("BoardFlipped", "Flip Board", IconRenderer.Paths.ArrowUpDown, ToggleFlipBoard, _boardFlipped, gap:14);

        Add("Markers", MarkerTooltip(), MoveSymbol,
            ToggleMarkers, _moveDisplayMode!=MoveDisplayMode.None);
        Add("AutoMove", "Auto move (Esc to stop)", AutoSymbol,
            () => SettingChanged?.Invoke("AutoMoveEnabled", !_autoMoveEnabled), _autoMoveEnabled, gap:14);

        Add("ShowEvalBar", "Evaluation", null, ToggleEvalBar, _showEvalBar);
        Add("ShowEngineLines", "Engine lines", IconRenderer.Paths.List, ToggleEngineLines, _showEngineLines);
        Add("CoachMode", "Coach mode", IconRenderer.Paths.Coach, ToggleCoachMode, _coachModeEnabled, gap:10);

        Add("AnalysisBoard", "Open Studio", null, OpenAnalysisBoardFromToolbar,
            gap:10, type:ButtonType.Button);
        _engineButton = Add("Engine", "Select engine", IconRenderer.Paths.Processor, () =>
        {
            var r = _engineButton.Bounds;
            ShowEngineDropdownMenu(new Rectangle(r.Left + _dockedContentOffsetX, r.Bottom + 4, r.Width, 0));
        }, width:36, gap:6, type:ButtonType.Dropdown);
        Add("Hud", "Toggle Debug HUD", IconRenderer.Paths.Activity, ToggleDebugHud, _debugHudVisible, gap:10);
        Add("Exit", "Exit ChessKit", IconRenderer.Paths.Power, ExitApplication, type:ButtonType.Button);
    }

    private string MarkerTooltip() => (_moveDisplayMode==MoveDisplayMode.None ? "Show " : "Hide ") +
        (_preferredMarkers==MoveDisplayMode.Pixels ? "pixel markers" : "arrows");

    private int MeasureEngine(Graphics g)
    {
        if (!_isExpanded && _strip.Preset == 0) return _engineButton.NaturalBounds.Width;
        var label = GetEngineIndicatorLabel().label;
        return Math.Clamp((int)Math.Ceiling(g.MeasureString(label, _buttonFont).Width) + 55, 140, 265);
    }

    private int GetCollapsedToolbarWidth()
    {
        using var g = CreateMeasureGraphics(out var surface);
        using (surface)
        {
            int tools = PackTools() + MeasureEngine(g) - _engineButton.NaturalBounds.Width;
            return tools + (_strip.Preset == 0 ? 116 : StatusSpace) + MeasureActiveFreeClusterWidth(g) + PaddingX +
                (_toolbarNetworkStatsEnabled ? MetricsSpace : 0);
        }
    }

    private string StatusMessage => DateTime.UtcNow <= _transientStatusUntilUtc &&
        !string.IsNullOrWhiteSpace(_transientStatusText) ? _transientStatusText : _analysisStatusHint;

    // Countdown and message expiry are the only visual changes without UI events.
    private void RefreshTimedStatus(DateTime now, int cooldown)
    {
        bool expired = _transientStatusText.Length != 0 && now > _transientStatusUntilUtc;
        if (!expired && _displayedCooldown == cooldown) return;
        if (expired) _transientStatusText = "";
        _displayedCooldown = cooldown;
        Invalidate();
    }

    private void DrawStrip(Graphics g, Rectangle rect)
    {
        int natural = PackTools();
        int cluster = SignalBarsContentWidth + (_isFreeLimited ? ClusterGapPx + MeasureFreeChipWidth(g) : 0);
        int right = rect.Width - PaddingX;
        int status = cluster + StatusSpace + (_toolbarNetworkStatsEnabled ? 64 : 0);
        // Keep a useful hit box for every command. Degrade the readout in
        // stages, shrinking the buttons only after collapsing the engine name.
        if (right - status < natural * .82) status = cluster + StatusSpace;
        if (right - status < natural * .75) status = 0;
        int available = Math.Max(1, right - status);
        float fit = Math.Min(1f, available / (float)natural);
        int extra = Math.Min(MeasureEngine(g) - _engineButton.NaturalBounds.Width, available - natural);
        if (!_isExpanded && _strip.Preset == 0) extra = 0;
        else if (extra < 86 && available - natural >= 35)
        {
            // Reserve room for a useful label before reducing to the processor icon alone.
            extra = 88;
            fit = (available - extra) / (float)natural;
        }
        else if (extra < 86) extra = 0;
        int shift = 0;
        foreach (var b in _buttons)
        {
            var r = b.Packed;
            if (r.IsEmpty) continue;
            int left = (int)Math.Round(r.X * fit) + shift;
            if (b == _engineButton) shift += extra;
            int end = (int)Math.Round(r.Right * fit) + shift;
            b.Bounds = new Rectangle(left, rect.Height - StripHeight + r.Top, Math.Max(1,end - left), r.Height);
        }

        // Borrow the label, not the button's hit area, for alerts on a narrow strip.
        int messageRoom = right - _buttons[^1].Bounds.Right - 14;
        _statusInEngine = !string.IsNullOrEmpty(StatusMessage) && _engineButton.Bounds.Width - 48 > messageRoom &&
            g.MeasureString(StatusMessage, _metricsFont).Width > messageRoom;
        var sides = Rectangle.Union(_whiteSide.Bounds, _bothSides.Bounds);
        FillTool(g, Rectangle.Inflate(sides, 2, 1), Color.FromArgb(44, 49, 58), 8);
        using var rule = new Pen(Color.FromArgb(62, 69, 80));
        int last = 0;
        foreach (var button in _buttons)
        {
            var b = button.Bounds;
            if (b.IsEmpty) continue;
            if (last > 0 && b.Left - last >= 9 && button.SettingKey is "Markers" or "ShowEvalBar" or "Exit")
            {
                int x = (b.Left + last) / 2;
                g.DrawLine(rule, x, b.Top + 5, x, b.Bottom - 5);
            }
            DrawTool(g, button);
            last = b.Right;
        }
        DrawPerformanceMetrics(g,rect);
    }

    private void DrawPerformanceMetrics(Graphics g, Rectangle rect)
    {
        _signalBarsHitRect = _dotHitRect = _freeChipHitRect = _freeReadMoreHitRect = Rectangle.Empty;
        int start = _buttons[^1].Bounds.Right + 14;
        int right = rect.Width - PaddingX;
        int room = right - start;
        if (room < SignalBarsContentWidth) return;
        int mid = rect.Height - Math.Min(StripHeight,rect.Height) / 2;
        using var format = new StringFormat { LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var separator = new Pen(Color.FromArgb(62, 69, 80));
        g.DrawLine(separator, start - 8, mid - 10, start - 8, mid + 10);
        var message = StatusMessage;
        if (!_statusInEngine && !string.IsNullOrWhiteSpace(message))
        {
            using var brush = new SolidBrush(Color.FromArgb(150, 203, 255));
            g.DrawString(message, _metricsFont, brush, new Rectangle(start, mid - 14, room, 28), format);
            return;
        }

        int cluster = SignalBarsContentWidth + (_isFreeLimited ? ClusterGapPx + MeasureFreeChipWidth(g) : 0);
        if (room < cluster + 6) return;
        int spare = room - cluster - 24;
        string text = BuildMetricsText();
        int WidthOf(string t) => t.Length == 0 ? 0 : (int)Math.Ceiling(g.MeasureString(t, _metricsFont).Width) + 6;
        int width = WidthOf(text);
        if (width > spare && _toolbarNetworkStatsEnabled)
        {
            text = PingText();
            width = WidthOf(text);
        }
        if (width > 0 && width <= spare)
        {
            using var brush = new SolidBrush(_lastLatencyMs > 0 ? SignalBarColor(_signalBars) : PanelMuted);
            g.DrawString(text, _metricsFont, brush, new Rectangle(start,mid - 14,width,28),format);
            start += width;
        }
        if (right - start >= cluster + 24)
        {
            _dotHitRect = new Rectangle(start, mid - 10, 16, 20);
            using var brush = new SolidBrush(GetVisionConnectionColor());
            g.FillEllipse(brush, start + 5, mid - 3, 6, 6);
            start += 24;
        }
        DrawFreeConnectionCluster(g, mid - 13, 26, right, start);
    }

    private static void FillTool(Graphics g, Rectangle r, Color color, int radius = 6)
    {
        using var path = GetRoundedRectangle(r, Math.Max(1, Math.Min(radius, Math.Min(r.Width, r.Height)/2)));
        using var fill = new SolidBrush(color);
        g.FillPath(fill,path);
    }

    private static Rectangle Center(Rectangle r, int width, int height) =>
        new(r.X + (r.Width - width) / 2, r.Y + (r.Height - height) / 2, width, height);

    private void DrawTool(Graphics g, ToolbarButton button)
    {
        var r = button.Bounds;
        string? key = button.SettingKey;
        bool hover = button == _hoveredButton;
        bool active = key == "Settings" ? _isExpanded : button.IsActive;
        bool side = key is "White" or "Black" or "Both";
        bool muted = _coachModeEnabled && key=="Markers";
        if (muted) active = false;
        Color ink = active ? StripMint : hover ? PanelText : StripInk;
        if (key == "Engine")
        {
            DrawEngine(g,r,hover || _engineDropdownMenu?.Visible == true);
            return;
        }

        if (active && _strip.Style == 2)
        {
            using var outline = new Pen(StripMint, 1.4f);
            using var path = GetRoundedRectangle(Rectangle.Inflate(r, -1, -1), 5);
            g.DrawPath(outline, path);
        }
        else if (active && _strip.Style == 1)
        {
            using var marker = new Pen(StripMint, 2);
            g.DrawLine(marker, r.Left + 4, r.Bottom, r.Right - 4, r.Bottom);
        }
        else if (side && active)
        {
            FillTool(g,r,hover ? Color.FromArgb(146, 242, 211) : StripMint);
            ink = StripBack;
        }
        else if (active) FillTool(g,r, hover ? Color.FromArgb(42, 84, 74) : Color.FromArgb(32, 63, 56));
        else if (hover) FillTool(g,r,key == "Exit" ? Color.FromArgb(88, 42, 49) : Field);
        if (muted) ink = PanelDisabled;
        if (key == "Exit" && hover) ink = Color.FromArgb(255, 164, 170);
        if (side)
        {
            DrawSide(g,r,key!,ink);
            return;
        }
        if (key == "AnalysisBoard")
        {
            DrawBoardSymbol(g, r, hover ? StripMint : ink);
            return;
        }
        if (key == "ShowEvalBar")
        {
            DrawEvaluationSymbol(g,r,ink, _evalDisplayMode);
            return;
        }
        var paths = active && button.IconActivePaths != null ? button.IconActivePaths : button.IconPaths;
        if (paths == null) return;
        int icon = Math.Min(r.Width - 2, key == "Markers" ? 26 : key == "Exit" ? 20 : 22);
        if (icon > 0) IconRenderer.Draw(g, paths, Center(r,icon,icon), ink);
    }

    private void DrawSide(Graphics g, Rectangle r, string key, Color ink)
    {
        string label = key switch { "White" => "W", "Black" => "B", _ => "Both" };
        bool compact = _bothSides.Bounds.Width < 57 || _whiteSide.Bounds.Width < 37;
        int left = r.Left + (compact ? (r.Width - 12) / 2 : 6);
        var disc = new Rectangle(left,r.Y + 9,12,12);
        g.FillEllipse(key == "White" ? Brushes.White : Brushes.Black, disc);
        if (key == "Both") g.FillPie(Brushes.White,disc,90,180);
        using var edge = new Pen(Color.FromArgb(156, 169, 180));
        g.DrawEllipse(edge,disc);
        if (compact) return;
        using var brush = new SolidBrush(ink);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(label, _buttonFont, brush, Rectangle.FromLTRB(disc.Right, r.Top, r.Right - 2, r.Bottom),fmt);
    }

    private void DrawEngine(Graphics g, Rectangle r, bool hover)
    {
        var (label, color) = GetEngineIndicatorLabel();
        FillTool(g,r,hover ? Color.FromArgb(53,61,72) : Field);
        bool compact = r.Width < 110;
        int size = Math.Min(20,r.Width-2);
        if (size < 1) return;
        var icon = compact ? Center(r,size,size) : new Rectangle(r.Left + 7, r.Top + 5,20,20);
        IconRenderer.Draw(g,IconRenderer.Paths.Processor,icon,color);
        if (compact) return;
        using var brush = new SolidBrush(PanelText);
        using var format = new StringFormat { LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        var slot = Rectangle.FromLTRB(icon.Right+4,r.Y,r.Right-20,r.Bottom);
        if (_statusInEngine)
        {
            label = StatusMessage;
            brush.Color = Color.FromArgb(150, 203, 255);
        }
        else if (_engineManager?.CurrentEngine is { } current && g.MeasureString(label, _buttonFont).Width + 1 > slot.Width)
        {
            label = current.DisplayName;
            if (current.Source == EngineSource.Remote && label.EndsWith(" (server)", StringComparison.OrdinalIgnoreCase))
                label = label[..^9];
            if (label == "Stockfish Universal" && g.MeasureString(label, _buttonFont).Width > slot.Width)
                label = "Stockfish";
        }
        g.DrawString(label, _statusInEngine ? _metricsFont : _buttonFont, brush, slot, format);
        IconRenderer.Draw(g,IconRenderer.Paths.ChevronDown,new Rectangle(r.Right-20,r.Top+7,16,16),StripInk);
    }

    // Miniatures of the actual score overlays, rather than a statistics chart.
    private static void DrawEvaluationSymbol(Graphics g, Rectangle r, Color ink, EvalDisplayMode mode)
    {
        bool notch = mode == EvalDisplayMode.Notch;
        int h = Math.Min(20, r.Height-2);
        var outline = Center(r, Math.Min(r.Width-2, notch ? h : h/2), h);
        if (outline.Width < 4 || h < 6) return;
        var saved=g.Save();
        g.SmoothingMode=SmoothingMode.None;
        using var pen = new Pen(ink, 1f);
        using var fill = new SolidBrush(ink);
        g.FillRectangle(Brushes.Black, outline);
        if (notch)
            g.FillRectangle(fill, outline.X + outline.Width/5, outline.Top, outline.Width*3/5, h/3);
        else
        {
            int mid=outline.Top+h/2;
            g.FillRectangle(fill,outline.Left,mid+2,outline.Width,outline.Bottom-mid-2);
            int overhang=Math.Min(3,(r.Width-outline.Width)/2);
            g.FillRectangle(fill,outline.Left-overhang,mid-1,outline.Width+2*overhang,2);
        }
        g.DrawRectangle(pen,outline.Left,outline.Top,outline.Width-1,h-1);
        g.Restore(saved);
    }

    private sealed class EngineMenuRenderer : ToolStripProfessionalRenderer
    {
        public EngineMenuRenderer() => RoundedEdges = false;

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            using var back = new SolidBrush(StripBack);
            e.Graphics.FillRectangle(back, new Rectangle(Point.Empty, e.Item.Size));
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            FillTool(e.Graphics, new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2), Field);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.ForeColor;
            e.TextFormat |= TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.TextColor, e.TextFormat);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = PanelMuted;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(PanelLine);
            e.Graphics.DrawLine(pen, 8, e.Item.Height/2, e.Item.Width-8, e.Item.Height/2);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(PanelLine);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoveredButton = null;
        _hoveredAppAction = null;
        _hoveredFreeReadMore = false;
        _buttonToolTip?.Hide(this);
        _visibleTooltipText = "";
        Invalidate();
    }
}
