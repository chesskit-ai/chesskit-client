using System.Drawing.Drawing2D;

namespace ChessKit
{
    public sealed partial class SettingsToolbarForm
    {
        private const int PanelWidth = 868;
        private const int TabHeight = 56;
        private const int RowHeight = 44;
        private const int HeadingHeight = 48;
        private const int Gutter = 22;
        private const int PanelFoot = 14;
        private const int TwoColumnMin = 720;
        private const int TallRow = 66;
        private int ContentWidth => Math.Max(1, GetLogicalClientRectangle().Width - 2 * _dockedContentOffsetX);
        private bool Stacked => ContentWidth < TwoColumnMin;
        private int _settingsTab;
        private static readonly (string Name, string[] Icon)[] SettingsTabs =
        [
            ("Analysis", IconRenderer.Paths.Activity), ("Overlay", IconRenderer.Paths.Layers),
            ("Auto Move", AutoSymbol), ("App", IconRenderer.Paths.Settings),
            ("Toolbar", IconRenderer.Paths.Adjust), ("HUD", IconRenderer.Paths.Monitor),
            ("Sounds", Speaker), ("Play", IconRenderer.Paths.Clock), ("Resources", IconRenderer.Paths.Cpu)
        ];

        private enum SettingKind { Heading, Toggle, Slider, Choice, Action, Note }
        private readonly record struct SettingRow(string Key, string Label, Rectangle Bounds, SettingKind Kind,
            bool Enabled = true, int Value = 0, int Min = 0, int Max = 1, string[]? Options = null, string? Text = null);

        // These rectangles are in panel coordinates. Painting and mouse dispatch
        // share the same rows, including conditional rows and narrow windows.
        private List<SettingRow> PanelRows() => LayoutRows(ContentWidth);

        private List<SettingRow> LayoutRows(int panelWidth)
        {
            var rows = new List<SettingRow>(14);
            bool stacked = panelWidth < TwoColumnMin;
            int pad = panelWidth < 420 ? 16 : Gutter;
            int width = stacked ? panelWidth - 2 * pad : (panelWidth - 4 * pad) / 2;
            int x = pad, y = TabHeight + 5;
            int rowHeight = stacked ? RowHeight : _settingsTab switch { 2 => 51, 1 or 3 => 38, _ => RowHeight };
            if (_settingsTab >= 4) rowHeight = 38;
            Rectangle Next(int height = 0)
            {
                if (height == 0) height = rowHeight;
                var rect = new Rectangle(x, y, width, height);
                y += height;
                return rect;
            }
            void Group(string title, bool right = false)
            {
                if (right && !stacked)
                {
                    x = panelWidth / 2 + pad;
                    y = TabHeight + 5;
                }
                rows.Add(new("Section:" + title, title, Next(HeadingHeight), SettingKind.Heading, false));
            }
            void Toggle(string key, string title, bool on, bool enabled = true) =>
                rows.Add(new(key, title, Next(width < 270 && title.Length > 23 ? 54 : 0), SettingKind.Toggle, enabled, on ? 1 : 0));
            void Slider(string key, string title, int value, int min, int max, bool enabled = true, string? text = null) =>
                rows.Add(new(key, title, Next(), SettingKind.Slider, enabled && max > min, value, min, max, Text: text));
            void Choice(string key, string title, int value, string[] options, bool enabled = true) =>
                rows.Add(new(key, title, Next(width < 302 ? TallRow : 0), SettingKind.Choice, enabled, value, Options: options));
            void ActionRow(string key, string title, string? value = null) =>
                rows.Add(new(key, title, Next(width < 302 && value != null ? TallRow : 0), SettingKind.Action, Text: value));
            void Timing(int index, string title, int value, bool enabled)
            {
                var spec = TimingSliders[index];
                Slider(spec.Label, title, value, spec.Min, spec.Max, enabled, $"{value} ms");
            }

            switch (_settingsTab)
            {
                case 8:
                {
                    void Note(string key,string text) => rows.Add(new(key,text,Next(width<290?80:60),SettingKind.Note,false));
                    Group("CPU budget");
                    Slider("AppCpu","CPU limit",PerformanceBudget.Cpu,10,100,text:$"{PerformanceBudget.Cpu}%");
                    Note("CpuStatus",PerformanceBudget.Error!=0
                        ? $"Windows could not apply the limit (error {PerformanceBudget.Error})."
                        : "Shared by ChessKit, local engines and their child processes.");
                    Note("CpuHelp","Set a separate share for the computer opponent in the match settings.");
                    Group("GPU capture",true);
                    Slider("DxgiRate","Capture rate",PerformanceBudget.Capture,10,100,text:$"{PerformanceBudget.Capture}%");
                    Note("GpuStatus",$"Up to {PerformanceBudget.CaptureFps} DXGI captures per second. 100% is 120 fps.");
                    Note("GpuHelp","Paces screen capture only. It cannot cap GPU use by other engines or cloud servers.");
                    break;
                }
                case 6:
                {
                    var p = PlayAudio.Options;
                    Group("Audio");
                    Toggle("Sound:mute", "Enable sounds",p.SoundsEnabled);
                    Slider("Volume","Volume",p.SoundLevel,0,100,text:$"{p.SoundLevel}%");
                    Group("Your clock");
                    Choice("Sound:alert","Warning",p.FlagSound,Voices);
                    Slider("FlagAt","Time left",p.FlagSeconds,1,120,p.FlagSound!=0,$"{p.FlagSeconds} s");
                    ActionRow("Sound:sample","Preview warning");
                    Group("Event sounds",true);
                    Choice("Sound:match","Game",p.MatchSound,Voices);
                    Choice("Sound:queue","Premove",p.QueueSound,Voices);
                    Choice("Sound:study","Analysis",p.StudySound,Voices);
                    Choice("Sound:overlay","Overlay",p.OverlaySound,Voices);
                    ActionRow("Sound:listen","Preview move");
                    break;
                }
                case 7:
                {
                    var p=PlayAudio.Options;
                    bool on=p.PremoveMode>0;
                    Group("Play against computer");
                    Choice("Play:mode","Premoves",p.PremoveMode,["Off","Single","Multi"]);
                    Slider("QueueLimit","Queue",p.PremoveMode==2?p.PremoveCount:p.PremoveMode,2,8,p.PremoveMode==2,
                        p.PremoveMode==0?"Off":p.PremoveMode==1?"1 move":$"{p.PremoveCount} moves");
                    Choice("Play:clock","Time cost",p.PremoveCost,["0 ms","50 ms","100 ms"],on);
                    Choice("Play:piece","Promote to",p.PremovePromotion,["Q","R","B","N"],on);
                    Group("Queue controls",true);
                    Toggle("Play:mark","Highlight queued moves",p.PremoveMarks,on);
                    Toggle("Play:right","Right-click to cancel",p.PremoveRightClick,on);
                    Toggle("Play:capture","Require a capture on execution",p.PremoveCapturesOnly,on);
                    break;
                }
                case 4:
                    Group("Settings bar");
                    Choice("StripPreset", "Layout", _strip.Preset, ["Minimal", "Standard", "Extended"]);
                    Slider("StripScale", "Size", _strip.Scale, 75, 140, text: $"{_strip.Scale}%");
                    Slider("StripAlpha", "Opacity", _strip.Alpha, 40, 100, text: $"{_strip.Alpha}%");
                    Choice("StripStyle", "Style", _strip.Style, ["Studio", "Flat", "Outline"]);
                    Toggle("Stats", "Network statistics", _toolbarNetworkStatsEnabled);
                    ActionRow("StripReset", "Restore toolbar defaults");
                    Group("Visible tools", true);
                    for (int i = 0; i < StripOptions.Length; i++)
                        Toggle("Tool:" + i, StripOptions[i].Label, _strip.Shows(i));
                    break;
                case 5:
                    Group("Debug HUD");
                    Toggle("ShowHud", "Show debug HUD", _debugHudVisible);
                    Choice("HudMonitor", "Monitor", HudStyle.Monitor, ["Toolbar", "Primary"]);
                    Choice("HudSide", "Side", HudStyle.Corner % 2, ["Left", "Right"]);
                    Choice("HudEdge", "Edge", HudStyle.Corner / 2, ["Top", "Bottom"]);
                    Slider("HudX", "X inset", HudStyle.X, 0, 480, text: $"{HudStyle.X} px");
                    Slider("HudY", "Y inset", HudStyle.Y, 0, 480, text: $"{HudStyle.Y} px");
                    Slider("HudWidth", "Width", HudStyle.Width, 210, 500, text: $"{HudStyle.Width} px");
                    Slider("HudSpacing", "Row height", HudStyle.Spacing, 20, 36, text: $"{HudStyle.Spacing} px");
                    Slider("HudSize", "Text size", HudStyle.Scale, 80, 145, text: $"{HudStyle.Scale}%");
                    Slider("HudAlpha", "Opacity", HudStyle.Alpha, 30, 100, text: $"{HudStyle.Alpha}%");
                    Choice("HudTheme", "Accent", HudStyle.Theme, ["Mint", "Ice", "Amber"]);
                    ActionRow("HudReset", "Restore HUD defaults");
                    Group("Visible data", true);
                    for (int i = 0; i < HudAppearance.Labels.Length; i++)
                        Toggle("Data:" + i, HudAppearance.Labels[i], HudStyle.Shows(i));
                    break;
                case 0:
                    Group("Engine settings");
                    ActionRow("Engine", "Engine", GetEngineIndicatorLabel().label);
                    Slider("MaxDepth", "Depth", GetInfiniteAnalysis() ? InfiniteDepthSliderValue : GetMaxDepth(),
                        0, GetDepthSliderMaximum(), text: GetInfiniteAnalysis() ? "\u221e" : null);
                    Slider("Threads", "Threads", GetEngineThreads(), 1, BuildLimits.MaxThreads);
                    Slider("Hash", "Hash", (int)Math.Log2(GetHashSize() / 32), 0,
                        (int)Math.Log2(BuildLimits.MaxHashMb / 32), text: $"{GetHashSize()} MB");
                    Toggle("LimitElo", "Limit strength", _eloLimitEnabled);
                    Slider("MaxElo", "Max Elo", _maxEloRating, 800, 3000, _eloLimitEnabled);
                    Group("Performance", true);
                    Toggle("Speculative", "Speculative analysis", _speculativeAnalysisEnabled);
                    Choice("SpecMode", "Prefetch", (int)_speculativeAnalysisMode, ["1 line", "2 lines", "3 lines"], _speculativeAnalysisEnabled);
                    Choice("Blitz", "Blitz mode", (int)_blitzMode, ["Auto", "On", "Off"]);
                    if (!BuildLimits.IsFreeEdition) Toggle("Bullet", "Bullet profile", _bulletProfileEnabled);
                    if (IsHumanEngineSelected())
                    {
                        Toggle("Adaptive", "Adaptive strength", _humanAdaptiveEnabled);
                        Choice("Profile", "Play style", (int)_humanPlayProfile, ["Human", "Balanced", "Hard"]);
                    }
                    break;
                case 1:
                    Group("Move display");
                    Choice("Mode", "Markers", (int)_moveDisplayMode, ["Arrows", "Pixels", "Off"], !_coachModeEnabled);
                    Slider("Arrows", "Lines", GetArrowCount(), 1, BuildLimits.MaxLines, !_coachModeEnabled);
                    ActionRow("ArrowStyle", "Arrow style", $"{ArrowStyle.Shape}   /   {ArrowStyle.Opacity}%");
                    ActionRow("PixelStyle", "Pixel style", $"{PixelStyle.Size} px   /   {PixelStyle.Opacity}%");
                    Toggle("Eval", "Evaluation", _showEvalBar);
                    Choice("EvalMode", "Score style", _evalDisplayMode == EvalDisplayMode.Bar ? 0 : 1, ["Bar", "Notch"]);
                    ActionRow("EvalStyle", "Bar style", $"{EvalStyle.Size}%   /   {EvalStyle.Opacity}%");
                    Group("Coach", true);
                    Toggle("Coach", "Coach mode", _coachModeEnabled);
                    Slider("CoachLevel", "Assistance", GetCoachLevel(), 1, 10, _coachModeEnabled);
                    Slider("CoachMarks", "Key squares", GetCoachMarkCount(), 1, 3, _coachModeEnabled);
                    Toggle("CoachCard", "Complexity card", _coachCardEnabled, _coachModeEnabled);
                    Group("Analysis");
                    Toggle("EngineLines", "Engine lines", _showEngineLines);
                    Toggle("ArrowDepth", "Depth on best arrow", ArrowStyle.ShowDepth);
                    break;
                case 2:
                    Group("Move controls");
                    Choice("AutoMode", "Mode", (int)_autoMoveMode, ["Full Auto", "Semi Auto"]);
                    ActionRow("autoKey", "Move key", HotkeyBindings.KeyDisplayName(_hotkeys.PlayAutoMove));
                    Toggle("AutoPromote", "Auto-promote", AutoPromote);
                    Choice("autoPointer", "Pointer", _autoTiming.Smooth ? 1 : 0, ["Instant", "Smooth"]);
                    Timing(0, "Travel time", _autoTiming.TravelMs, _autoTiming.Smooth);
                    Group("Full Auto timing", true);
                    bool full = _autoMoveMode == AutoMoveMode.FullAuto;
                    bool adaptive = full && _autoTiming.Adaptive;
                    Toggle("autoDelay", "Adaptive delay", _autoTiming.Adaptive, full);
                    Timing(1, "Easy", _autoTiming.EasyMs, adaptive);
                    Timing(2, "Complex", _autoTiming.ComplexMs, adaptive);
                    Timing(3, "Variation", _autoTiming.VariationMs, adaptive);
                    break;
                case 3:
                    Group("Visibility & privacy");
                    Toggle("Toolbar", "Keep settings bar visible", !_settingsToolbarHidden);
                    Toggle("Stats", "Network statistics", _toolbarNetworkStatsEnabled);
                    Toggle("Tray", "System tray icon", _showTaskbarIcon);
                    if (!BuildLimits.IsFreeEdition) Toggle("Taskbar", "Taskbar window", _showTaskbarWindow);
                    Toggle("Exclude", "Hide overlays in screen captures", _excludeOverlaysFromCapture);
                    if (AppUsageTelemetryClient.IsAvailable)
                        Toggle("Usage", "Share usage diagnostics", _usageAnalyticsConsent == UsageAnalyticsConsent.Enabled);
                    Group("Application", true);
                    ActionRow("keys", "Key bindings");
                    ActionRow("license", "License status");
                    ActionRow("hwid", "Hardware ID");
                    ActionRow("about", "About ChessKit");
                    ActionRow("website", "ChessKit website");
                    break;
            }
            return rows;
        }

        private int GetExpandedContentHeight() => PanelRows().Max(r => r.Bounds.Bottom) + PanelFoot;

        private bool RowInView(SettingRow row) =>
            row.Bounds.Top >= TabHeight + _expandedScrollOffset &&
            row.Bounds.Bottom <= GetExpandedViewportHeight() + _expandedScrollOffset;

        private Rectangle TabBounds(int index)
        {
            int inset = ContentWidth < 420 ? 4 : 10;
            int w = ContentWidth - 2 * inset;
            return Rectangle.FromLTRB(inset + w * index / SettingsTabs.Length, 7,
                inset + w * (index + 1) / SettingsTabs.Length, TabHeight - 7);
        }

        private Rectangle ControlBounds(SettingRow row)
        {
            var b = row.Bounds;
            if (b.Height == TallRow)
                return new Rectangle(b.X, b.Y + 26, b.Width, 34);
            int label = Math.Min(112, Math.Max(86, b.Width - 230));
            int left = row.Kind switch
            {
                SettingKind.Toggle => b.Width - 38,
                SettingKind.Action when row.Text == null => 0,
                _ => label
            };
            return new Rectangle(b.X + left, b.Y + (b.Height - 34) / 2, Math.Max(1, b.Width - left), 34);
        }

        private Rectangle LabelBounds(SettingRow row)
        {
            var b = row.Bounds;
            if (row.Kind == SettingKind.Heading) return new Rectangle(b.X + 28, b.Y, b.Width - 28, b.Height);
            if (b.Height == TallRow) return new Rectangle(b.X, b.Y, b.Width, 26);
            if (row.Kind == SettingKind.Action && row.Text == null)
                return Rectangle.FromLTRB(b.Left + 29, b.Top, b.Right - 26, b.Bottom);
            return Rectangle.FromLTRB(b.Left, b.Top, ControlBounds(row).Left - 6, b.Bottom);
        }

        private Rectangle SliderTrack(SettingRow row)
        {
            var r = ControlBounds(row);
            return new Rectangle(r.Left + 8, r.Top + 15, Math.Max(1, r.Width - 96), 4);
        }

        private Rectangle Segment(SettingRow row, int i)
        {
            var r = ControlBounds(row);
            int count = row.Options!.Length;
            return Rectangle.FromLTRB(r.X + i * r.Width / count + 3, r.Top + 3,
                r.X + (i + 1) * r.Width / count - 3, r.Bottom - 3);
        }

        private string? PanelHover(Point viewport, Point content)
        {
            if (viewport.Y >= GetExpandedViewportHeight()) return null;
            if (viewport.Y < TabHeight)
            {
                for (int i = 0; i < SettingsTabs.Length; i++)
                    if (TabBounds(i).Contains(viewport)) return SettingsTabs[i].Name;
                return null;
            }
            return PanelRows().FirstOrDefault(r => r.Enabled && RowInView(r) && r.Bounds.Contains(content)).Key;
        }

        private void HandlePanelClick(Point viewport, Point content)
        {
            if (viewport.Y >= GetExpandedViewportHeight()) return;
            if (viewport.Y < TabHeight)
            {
                for (int i = 0; i < SettingsTabs.Length; i++)
                {
                    if (!TabBounds(i).Contains(viewport) || i == _settingsTab) continue;
                    _settingsTab = i;
                    _expandedScrollOffset = 0;
                    _hoveredAppAction = null;
                    _buttonToolTip.Hide(this);
                    _visibleTooltipText = "";
                    ResizeToolbarForCurrentDpi();
                    break;
                }
                return;
            }

            var row = PanelRows().FirstOrDefault(r => r.Enabled && RowInView(r) && r.Bounds.Contains(content));
            if (!row.Enabled) return;
            var bounds = ControlBounds(row);
            if (row.Kind is SettingKind.Slider or SettingKind.Choice && !bounds.Contains(content)) return;
            if (row.Kind == SettingKind.Slider)
            {
                var track = SliderTrack(row);
                if (content.X > track.Right + 10) return;
                _isDragging = true;
                _draggingSlider = row.Key;
                Capture = true;
                UpdateSliderValue(row.Key, content.X);
                return;
            }
            int choice = 0;
            if (row.Options is { } options)
            {
                choice = Math.Clamp((content.X - bounds.X) * options.Length / bounds.Width, 0, options.Length - 1);
                if (choice == row.Value) return;
            }
            if (HandlePlayChoice(row.Key,choice) || HandleDisplayChoice(row.Key, choice)) return;
            switch (row.Key)
            {
                case "Engine":
                    var anchor = new Rectangle(bounds.X + _dockedContentOffsetX,
                        bounds.Bottom - _expandedScrollOffset, bounds.Width, 0);
                    BeginInvoke(new Action(() => { if (!IsDisposed && _isExpanded) ShowEngineDropdownMenu(anchor); }));
                    break;
                case "LimitElo":
                    _eloLimitEnabled = !_eloLimitEnabled;
                    SaveAppSettings();
                    SettingChanged?.Invoke("EloLimitEnabled", _eloLimitEnabled);
                    if (_eloLimitEnabled) SettingChanged?.Invoke("MaxEloRating", _maxEloRating);
                    break;
                case "Speculative": ToggleSpeculativeAnalysis(); break;
                case "SpecMode": SetSpeculativeMode((SpeculativeAnalysisMode)choice); break;
                case "Blitz": SetBlitzMode((BlitzModeSetting)choice); break;
                case "Bullet": ToggleBulletProfile(); break;
                case "Adaptive": ToggleHumanAdaptive(); break;
                case "Profile": SetHumanPlayProfile((HumanPlayProfile)choice); break;
                case "Mode": SelectMoveDisplayMode((MoveDisplayMode)choice); break;
                case "ArrowStyle": EditArrowStyle(); break;
                case "PixelStyle" or "EvalStyle": EditOverlayStyle(row.Key); break;
                case "Eval": ToggleEvalBar(); break;
                case "EvalMode": CycleEvalDisplayMode(); break;
                case "EngineLines": ToggleEngineLines(); break;
                case "ArrowDepth":
                    ArrowStyle = ArrowStyle with { ShowDepth = !ArrowStyle.ShowDepth };
                    if (!SaveAppSettings()) ShowTransientStatus("Overlay settings could not be saved", 4000);
                    SettingChanged?.Invoke("ArrowStyle", ArrowStyle);
                    Invalidate();
                    break;
                case "Coach": ToggleCoachMode(); break;
                case "CoachCard": ToggleCoachCard(); break;
                case "AutoMode":
                    _autoMoveMode = (AutoMoveMode)choice;
                    SaveAppSettings();
                    SettingChanged?.Invoke("AutoMoveMode", _autoMoveMode);
                    break;
                case "autoKey": OpenAutoMoveKeyBinding(); break;
                case "AutoPromote":
                    AutoPromote = !AutoPromote;
                    SaveAppSettings();
                    SettingChanged?.Invoke("AutoPromote", AutoPromote);
                    break;
                case "autoPointer":
                case "autoDelay":
                    _autoTiming = row.Key == "autoPointer" ? _autoTiming with { Smooth = choice == 1 }
                        : _autoTiming with { Adaptive = !_autoTiming.Adaptive };
                    SaveAppSettings();
                    SettingChanged?.Invoke("AutoMoveTiming", _autoTiming);
                    break;
                case "Toolbar": ToggleSettingsToolbarVisibilitySetting(); break;
                case "Stats": ToggleToolbarNetworkStatsSetting(); break;
                case "Tray": ToggleTaskbarIconSetting(); break;
                case "Taskbar": ToggleShowTaskbarWindowSetting(); break;
                case "Exclude": ToggleExcludeOverlaysFromCaptureSetting(); break;
                case "Usage": ToggleUsageAnalyticsSetting(); break;
                case "keys": OpenKeyBindingsDialog(); break;
                case "license": SettingChanged?.Invoke("ShowLicenseStatus", true); break;
                case "hwid": SettingChanged?.Invoke("ShowHardwareId", true); break;
                case "about": SettingChanged?.Invoke("ShowAbout", true); break;
                case "website": SettingChanged?.Invoke("VisitWebsite", true); break;
            }
        }

        private static readonly Color PanelText = Color.FromArgb(237, 241, 245);
        private static readonly Color PanelMuted = Color.FromArgb(170, 182, 198);
        private static readonly Color PanelDisabled = Color.FromArgb(134, 144, 158);
        private static readonly Color PanelLine = Color.FromArgb(53, 60, 71);
        private static readonly Color Field = Color.FromArgb(43, 48, 56);
        private static readonly Color PanelSurface = Color.FromArgb(27, 31, 38);
        private static readonly Color HoverSurface = Color.FromArgb(37, 43, 52);
        private static readonly Color SelectedSurface = Color.FromArgb(36, 74, 65);

        private static string[] SectionIcon(string name) => name switch
        {
            "Engine settings" => IconRenderer.Paths.Processor,
            "Audio" or "Event sounds" => Speaker,
            "Your clock" or "Play against computer" => IconRenderer.Paths.Clock,
            "Performance" => IconRenderer.Paths.Gauge,
            "CPU budget" => IconRenderer.Paths.Cpu,
            "GPU capture" => IconRenderer.Paths.Monitor,
            "Move display" => IconRenderer.Paths.Monitor,
            "Coach" => IconRenderer.Paths.Coach,
            "Analysis" => IconRenderer.Paths.List,
            "Move controls" => IconRenderer.Paths.MousePointer,
            "Full Auto timing" => IconRenderer.Paths.Clock,
            "Visibility & privacy" or "Preferences" => IconRenderer.Paths.ShieldCheck,
            _ => IconRenderer.Paths.Adjust
        };

        private static void PanelLabel(Graphics g, string label, Font font, Rectangle rect, Color color,
            StringAlignment align = StringAlignment.Near, bool wrap = false)
        {
            if (rect.Width < 1) return;
            using var brush = new SolidBrush(color);
            using var format = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter, FormatFlags = wrap ? 0 : StringFormatFlags.NoWrap };
            g.DrawString(label, font, brush, rect, format);
        }

        // Measure the icon and text as one unit so unequal labels stay centered.
        private static void OptionLabel(Graphics g, string text, Font font, Rectangle box, Color color,
            string[]? paths = null, EvalDisplayMode? score = null, int size = 17)
        {
            if (paths != null || score != null)
            {
                int w = (int)Math.Ceiling(g.MeasureString(text, font).Width) + 2;
                if (w + size + 10 <= box.Width)
                {
                    var pair = Center(box, w + size + 6, box.Height);
                    var icon = new Rectangle(pair.Left, pair.Y + (pair.Height - size) / 2, size, size);
                    if (score.HasValue) DrawEvaluationSymbol(g, icon, color, score.Value);
                    else IconRenderer.Draw(g, paths!, icon, color);
                    box = new Rectangle(icon.Right + 6, box.Y, w, box.Height);
                }
            }
            PanelLabel(g, text, font, box, color, StringAlignment.Center);
        }

        private void DrawSettingsPanel(Graphics g)
        {
            int width = ContentWidth, height = GetExpandedViewportHeight();
            if (height < TabHeight) return;
            using var rule = new Pen(PanelLine);
            using var heading = new Font("Segoe UI Semibold", 16, FontStyle.Regular, GraphicsUnit.Pixel);
            using var tabFont = new Font("Segoe UI Semibold", 14, FontStyle.Regular, GraphicsUnit.Pixel);
            using var background = new SolidBrush(PanelSurface);
            g.FillRectangle(background, 1, TabHeight, width - 2, height - TabHeight);
            g.DrawLine(rule, 0, TabHeight, width, TabHeight);
            g.DrawLine(rule, 0, height - 1, width, height - 1);
            for (int i = 0; i < SettingsTabs.Length; i++)
            {
                var tab = TabBounds(i);
                var (name, icon) = SettingsTabs[i];
                bool selected = i == _settingsTab, hover = _hoveredAppAction == name;
                var box = Rectangle.Inflate(tab, -2, -2);
                if (selected || hover) FillTool(g, box, selected ? StripMint : Field, 7);
                var ink = selected ? StripBack : hover ? PanelText : StripInk;
                if (box.Width < 73)
                    IconRenderer.Draw(g, icon, Center(box, 21, 21), ink);
                else
                    OptionLabel(g, name, tab.Width < 115 ? _metricsFont : tabFont, box, ink,
                        tab.Width < 101 ? null : icon, size: tab.Width < 115 ? 17 : 20);
            }

            var state = g.Save();
            g.SetClip(new Rectangle(0, TabHeight + 1, width, height - TabHeight - 2), CombineMode.Intersect);
            // Keep the divider fixed between the two scrolling columns.
            if (!Stacked) g.DrawLine(rule, width / 2, TabHeight + 18, width / 2, height - 16);
            g.TranslateTransform(0, -_expandedScrollOffset);
            foreach (var row in PanelRows())
            {
                var b = row.Bounds;
                if (!RowInView(row)) continue;
                if (row.Kind == SettingKind.Note)
                {
                    PanelLabel(g,row.Label,_labelFont,b,row.Key=="CpuStatus" && PerformanceBudget.Error!=0?Color.Salmon:StripInk,wrap:true);
                    continue;
                }
                var label = LabelBounds(row);
                if (row.Kind == SettingKind.Heading)
                {
                    var icon = new Rectangle(b.X, b.Y + (b.Height - 20) / 2, 20, 20);
                    IconRenderer.Draw(g, SectionIcon(row.Label), icon, StripMint);
                    PanelLabel(g, row.Label, heading, label, PanelText);
                    int start = label.X + (int)Math.Ceiling(g.MeasureString(row.Label,heading).Width) + 10;
                    if (start + 18 <= b.Right) g.DrawLine(rule, start, icon.Y + 10, b.Right, icon.Y + 10);
                    continue;
                }

                bool hover = row.Enabled && (_hoveredAppAction == row.Key || _draggingSlider == row.Key);
                var ink = row.Enabled ? PanelText : PanelDisabled;
                var control = ControlBounds(row);
                if (hover) FillTool(g, Rectangle.Inflate(b, 7, -1), HoverSurface, 7);
                PanelLabel(g, row.Label, _labelFont, label, ink, wrap: row.Kind == SettingKind.Toggle);
                switch (row.Kind)
                {
                    case SettingKind.Toggle:
                        bool on = row.Value == 1;
                        var pill = Center(control, 38, 22);
                        FillTool(g, pill, !row.Enabled ? PanelLine : on ? StripMint : Color.FromArgb(79, 89, 104), 11);
                        using (var knob = new SolidBrush(!row.Enabled ? PanelDisabled : on ? StripBack : PanelText))
                            g.FillEllipse(knob, pill.Left + (on ? 19 : 3), pill.Top + 3, 16, 16);
                        break;
                    case SettingKind.Choice:
                        FillTool(g, control, row.Enabled ? StripBack : Color.FromArgb(24, 27, 33), 7);
                        for (int i = 0; i < row.Options!.Length; i++)
                        {
                            var segment = Segment(row, i);
                            bool active = row.Value == i;
                            if (active) FillTool(g, segment, row.Enabled ? SelectedSurface : Field, 5);
                            var paths = (row.Key, i) switch
                            {
                                ("Mode", 0) when control.Width >= 258 => IconRenderer.Paths.ArrowUpRight,
                                ("Mode", 1) when control.Width >= 258 => IconRenderer.Paths.SquareDot,
                                _ => null
                            };
                            OptionLabel(g, row.Options[i], _buttonFont, segment,
                                !row.Enabled ? PanelDisabled : active ? StripMint : PanelMuted, paths,
                                row.Key == "EvalMode" ? (EvalDisplayMode)i : null);
                        }
                        break;
                    case SettingKind.Slider:
                        var track = SliderTrack(row);
                        int level = (int)Math.Round(track.Width * Math.Clamp(
                            (row.Value - row.Min) / (double)Math.Max(1, row.Max - row.Min), 0, 1));
                        FillTool(g, track, row.Enabled ? Color.FromArgb(69, 79, 93) : PanelLine, 2);
                        if (level > 1)
                            FillTool(g, new Rectangle(track.X, track.Y, level, track.Height),
                                row.Enabled ? StripMint : Color.FromArgb(72, 81, 93), 2);
                        int thumb = hover ? 16 : 14;
                        using (var brush = new SolidBrush(row.Enabled ? PanelText : PanelDisabled))
                            g.FillEllipse(brush, track.X + level - thumb / 2, track.Y + 2 - thumb / 2, thumb, thumb);
                        string text = row.Text ?? row.Value.ToString();
                        var readout = new Rectangle(b.Right - 69, control.Top + 4, 69, 26);
                        FillTool(g, readout, row.Enabled ? Color.FromArgb(34, 52, 52) : HoverSurface, 5);
                        PanelLabel(g, text, _buttonFont, readout, row.Enabled ? StripMint : PanelDisabled, StringAlignment.Center);
                        break;
                    case SettingKind.Action:
                        if (row.Text != null)
                        {
                            FillTool(g, control, hover ? PanelLine : Field);
                            var suffix = row.Key switch
                            {
                                "ArrowStyle" or "PixelStyle" or "EvalStyle" => IconRenderer.Paths.Adjust,
                                "Engine" => IconRenderer.Paths.ChevronDown,
                                "autoKey" => IconRenderer.Paths.Keyboard,
                                _ => IconRenderer.Paths.SquarePen
                            };
                            int indent = 9;
                            if (row.Key is "ArrowStyle" or "PixelStyle" or "EvalStyle")
                            {
                                var sample = new Rectangle(control.Left + 8,control.Top + 8,18,18);
                                var colors = row.Key=="ArrowStyle" ? ArrowStyle.Colors : PixelStyle.Colors;
                                using var border = new Pen(Color.FromArgb(110, Color.White));
                                using var path = GetRoundedRectangle(sample,5);
                                var saved=g.Save();
                                g.SetClip(path,CombineMode.Intersect);
                                g.SmoothingMode=SmoothingMode.None;
                                for(int i=0;i<3;i++)
                                {
                                    var color=row.Key=="EvalStyle" ? (i==0 ? EvalStyle.Colors.Dark : EvalStyle.Colors.Light)
                                        : RankColors.Ink(colors[i+1]);
                                    using var strip=new SolidBrush(color);
                                    g.FillRectangle(strip,sample.Left+i*6,sample.Top,7,18);
                                }
                                g.Restore(saved);
                                g.DrawPath(border,path);
                                indent = 33;
                            }
                            PanelLabel(g, row.Text, _buttonFont,
                                Rectangle.FromLTRB(control.X + indent, control.Top, control.Right - 30, control.Bottom), ink);
                            IconRenderer.Draw(g, suffix, new Rectangle(control.Right - 25, control.Top + 8, 18, 18),
                                hover ? StripMint : StripInk);
                            break;
                        }
                        var glyph = row.Key switch
                        {
                            "Sound:sample" or "Sound:listen" => Speaker,
                            "keys" => IconRenderer.Paths.Keyboard,
                            "license" => IconRenderer.Paths.ShieldCheck,
                            "hwid" => IconRenderer.Paths.Processor,
                            "website" => IconRenderer.Paths.Globe,
                            _ => IconRenderer.Paths.Info
                        };
                        var tone = hover ? StripMint : PanelMuted;
                        IconRenderer.Draw(g, glyph, new Rectangle(b.X, control.Top + 8, 18, 18), tone);
                        IconRenderer.Draw(g, row.Key == "website" ? IconRenderer.Paths.ArrowUpRight : IconRenderer.Paths.ChevronRight,
                            new Rectangle(b.Right - 19, control.Top + 8, 18, 18), tone);
                        break;
                }
            }
            g.Restore(state);
            DrawExpandedScrollbar(g);
        }
    }
}
