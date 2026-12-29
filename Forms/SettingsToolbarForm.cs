using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace ChessKit
{
    public sealed partial class SettingsToolbarForm : Form
    {
        private readonly object _lock = new();
        private Rectangle _toolbarRect;
        private Rectangle _currentDisplayRect;
        private bool _enabled = false;
        private bool _shouldBeVisible = false;
        private readonly WinFormsTimer _updateTimer;
        private bool _isExpanded = false;
        // True when the toolbar is currently positioned attached to a tracked
        // window (top edge flush with the window's top edge). False when in
        // fallback position (top-of-screen) or anchored to a board rect. When
        // docked, the paint code uses flat top corners and rounded bottom
        // corners so the toolbar reads as merged with the window.
        private bool _isDockedToWindow = false;
        // When docked, the form's bounds are wider than the visible toolbar
        // to make room for the concave corners that overflow the visible
        // area. All button positions and hit-tests need to be shifted right
        // by this amount so the buttons sit inside the visible area, not
        // the overflow zones. Set to 0 when not docked.
        private int _dockedContentOffsetX = 0;
        // The toolbar is owner-drawn, so WinForms cannot scale it for us.
        // Keep all layout rectangles in 96-DPI logical units and scale the
        // form bounds / paint surface / mouse coordinates at the edge.
        // Keep the collapsed overlay at its original physical size. The open
        // panel, including its footer, uses a single logical coordinate space.
        private float _panelScale = 1f;
        private float _uiScale => _isExpanded ? _panelScale : _strip.Scale / 100f;
        private bool _regionSignatureValid = false;
        private Size _lastRegionClientSize = Size.Empty;
        private bool _lastRegionDocked = false;
        private int _lastRegionContentOffsetX = 0;
        private float _lastRegionUiScale = 0f;

        // Engine management fields
        private EngineManager? _engineManager;
        private string _selectedEngineName = "Stockfish";
        private AppSettingsManager? _appSettingsManager;

        // UI Controls
        private readonly List<ToolbarButton> _buttons = new();
        private readonly Dictionary<string, object> _settings = new();
        private readonly ToolTip _buttonToolTip;
        private ContextMenuStrip? _engineDropdownMenu;
        private DateTime _engineDropdownClosedAtUtc = DateTime.MinValue;

        // Fonts and brushes
        private Font _buttonFont;
        private Font _labelFont;
        private Font _metricsFont;
        // Bottom-strip free-cluster fonts. Held as fields (not created per-paint)
        // so the layout MEASUREMENT and the actual DRAW use byte-identical fonts -
        // that exact-match is what keeps the engine-name slot sized correctly.
        private Font _freeChipFont;
        private Font _freeLinkFont;
        private readonly Brush _backgroundBrush;
        private readonly Pen _borderPen;

        // Settings values - match main program defaults
        private bool _boardFlipped = false;
        private int _initialDepth = 6;
        private int _maxDepth = 12;
        private bool _infiniteAnalysis = false;
        private int _engineThreads = 8;
        private int _arrowCount = 3;
        private bool _coachModeEnabled = false;
        private int _coachLevel = 5;
        private int _coachMarkCount = 1;
        private bool _coachCardEnabled = true;
        private int _hashSize = 128;
        private bool _showEvalBar = false;
        private bool _showEngineLines = false;
        private bool _analysisWhite = false;
        private bool _analysisBlack = false;
        private bool _analysisBoth = false;
        private bool _eloLimitEnabled = false;
        private int _maxEloRating = 2000;
        private bool _speculativeAnalysisEnabled = true;
        private SpeculativeAnalysisMode _speculativeAnalysisMode = SpeculativeAnalysisMode.Balanced;
        private BlitzModeSetting _blitzMode = BlitzModeSetting.On;
        private bool _bulletProfileEnabled = false;
        private bool _humanAdaptiveEnabled = true;
        private HumanPlayProfile _humanPlayProfile = HumanPlayProfile.Balanced;
        private EvalDisplayMode _evalDisplayMode = EvalDisplayMode.Bar;
        private MoveDisplayMode _moveDisplayMode = MoveDisplayMode.Arrows;
        internal ArrowAppearance ArrowStyle { get; private set; } = ArrowAppearance.Default;
        internal PixelAppearance PixelStyle { get; private set; } = PixelAppearance.Default;
        internal EvaluationAppearance EvalStyle { get; private set; } = EvaluationAppearance.Default;
        private MoveDisplayMode _preferredMarkers = MoveDisplayMode.Arrows;
        private bool _autoMoveEnabled;
        private AutoMoveMode _autoMoveMode;
        private AutoMoveTiming _autoTiming = new();
        internal bool AutoPromote { get; private set; } = true;
        private bool _autoMoveKeyCaptureOpen;
        private bool _showTaskbarIcon = true;
        private bool _showTaskbarWindow = true;
        private bool _settingsToolbarHidden = false;
        private bool _toolbarNetworkStatsEnabled = false;
        private bool _excludeOverlaysFromCapture = true;
        private UsageAnalyticsConsent _usageAnalyticsConsent = UsageAnalyticsConsent.Unknown;
        private HotkeyBindings _hotkeys = new();

        private const int StripHeight = 40;
        private const int ExpandedBottomToolbarHeight = StripHeight;
        private const int ExpandedScreenMargin = 8;
        private const int ExpandedMaxWindowHeight = 720;
        private const int ExpandedScrollStep = 72;
        private const int TwoColumnHeight = TabHeight + 5 + HeadingHeight + 7 * 38 + PanelFoot + ExpandedBottomToolbarHeight;
        private const int ExpandedScrollbarWidth = 6;
        private const int ExpandedScrollbarRightPad = 4;
        private const int InfiniteDepthSliderValue = 31;

        // Performance metrics
        private double _currentFps = 0;
        private double _currentFenPerSec = 0;
        private BoardVisionDetector.NetworkMetricsSnapshot _networkMetrics = BoardVisionDetector.NetworkMetricsSnapshot.Empty;
        private string _transientStatusText = "";
        private DateTime _transientStatusUntilUtc = DateTime.MinValue;
        // A PERSISTENT analysis-status hint (e.g. "Connecting to engine…",
        // "Engine unavailable — retrying", "Engine rejected this device") shown in
        // the bottom-strip FPS slot whenever live analysis can't currently produce
        // arrows, so the overlay is never silently blank. Set from Program's
        // per-second metrics tick off the real engine/analysis state; "" means
        // nothing to say (arrows are flowing or analysis is off) and the slot
        // shows FPS as usual. A transient status (ShowTransientStatus) still wins
        // briefly when one is active.
        private string _analysisStatusHint = "";
        private BoardVisionConnectionState _visionConnectionState = BoardVisionConnectionState.Disconnected;

        // Free / connection-quality state, driven from the latest vision + engine
        // responses (see UpdatePerformanceMetrics). _isFreeLimited reflects the build OR a
        // server free tag; _freeReason is the server's rate_capped/busy code (if
        // any) that unlocks the "Free limit · Read more" affordance. _signalBars is
        // derived purely from round-trip latency and is shown for EVERYONE -- it is
        // connection health, never the free cap.
        private bool _isFreeLimited = BuildLimits.IsFreeEdition;
        private string? _freeReason;
        private int _signalBars = -1;       // 0..4, -1 = no measurement yet
        private long _lastLatencyMs;
        // Server-driven Free remaining-moves count, pushed from the latest analysis
        // response via UpdatePerformanceMetrics. The cooldown countdown itself is
        // read LIVE from FreeTierServerState at paint time so it ticks down on the
        // 16ms repaint timer and stays visible for the whole cooldown.
        private int _freeMovesRemaining;
        // The last layout-affecting bottom-strip signature we sized the collapsed
        // toolbar for: the free-limited flag + the amber chip label + the engine
        // label. When any of these change (e.g. the chip appears/changes from
        // "FREE" to "SUSPENDED", or the selected engine name changes) the reserved
        // engine slot / cluster width can change, so the collapsed width must be
        // recomputed and re-laid-out - otherwise the engine label and the chip
        // briefly overlap until some unrelated event happens to re-layout. Seeded
        // empty so the first metrics push always re-measures.
        private string _lastCollapsedLayoutSignature = "";
        // Hit regions (content-rect coords) of the bottom-strip free/connection
        // cluster: the signal bars (hover -> connection-quality tooltip), the amber
        // FREE chip (hover -> free explainer), and the "Free limit · Read more"
        // link (hover + click -> upsell dialog).
        private Rectangle _freeReadMoreHitRect = Rectangle.Empty;
        private Rectangle _freeChipHitRect = Rectangle.Empty;
        private Rectangle _signalBarsHitRect = Rectangle.Empty;
        private bool _hoveredFreeReadMore;

        // Hover tracking
        private ToolbarButton? _hoveredButton = null;
        private string? _hoveredAppAction = null;
        private Point _lastMousePos = Point.Empty;
        private string _visibleTooltipText = "";
        // Hover region of the vision/server connection dot in the metrics strip
        // (content-rect coords), used to show an explanatory tooltip over it.
        private Rectangle _dotHitRect = Rectangle.Empty;

        // Slider dragging
        private string? _draggingSlider = null;
        private bool _isDragging = false;
        private bool _engineSettingsDirty = false;
        private int _expandedScrollOffset = 0;
        private bool _scrollbarDragging = false;
        private int _scrollbarDragStartY = 0;
        private int _scrollbarDragStartOffset = 0;

        public event Action<string, object>? SettingChanged;

        public SettingsToolbarForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            ShowIcon = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;

            Size = new Size(PanelWidth, StripHeight);
            // Plain opaque BackColor. The form's shape is set via Region
            // (see UpdateFormRegion), so we don't need transparency tricks
            // - pixels outside the region simply aren't drawn or composited.
            BackColor = StripBack;
            DoubleBuffered = true;

            // Initialize drawing resources
            _buttonFont = new Font("Segoe UI Semibold", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
            _labelFont = new Font("Segoe UI", 13.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            _metricsFont = new Font("Segoe UI Semibold", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            _freeChipFont = new Font("Segoe UI Semibold", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
            _freeLinkFont = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            _backgroundBrush = new SolidBrush(StripBack);
            _borderPen = new Pen(Color.FromArgb(58, 64, 73));
            _buttonToolTip = new ToolTip
            {
                ShowAlways = true,
                InitialDelay = 150,
                ReshowDelay = 50,
                AutoPopDelay = 4000
            };

            // Initialize engine manager
            InitializeEngineManager();
            InitializeAppSettings();

            InitializeButtons();
            RefreshHotkeyTooltips();
            Size = ScaleToDevice(new Size(GetCollapsedToolbarWidth(), StripHeight));

            // Timer for visibility control
            _updateTimer = new WinFormsTimer { Interval = 16 };
            _updateTimer.Tick += (s, e) =>
            {
                bool shouldShow = _shouldBeVisible && _enabled;

                if (shouldShow && !Visible)
                {
                    Show();
                    TopMost = true;
                }
                else if (!shouldShow && Visible)
                {
                    Hide();
                }

                if (Visible)
                {
                    EnsureTopMostZOrder();
                    RefreshTimedStatus(DateTime.UtcNow, _isFreeLimited ? FreeTierServerState.CooldownRemainingSeconds : 0);
                }
            };
            _updateTimer.Start();
        }

        // Initialize engine manager
        private void InitializeEngineManager()
        {
            try
            {
                var enginesPath = Path.Combine(AppContext.BaseDirectory, "engines");
                _engineManager = new EngineManager(enginesPath);
                _engineManager.ScanForEngines();
                _engineManager.LoadSettings();

                if (_engineManager.CurrentEngine != null)
                {
                    _selectedEngineName = _engineManager.CurrentEngine.DisplayName;
                    DebugRuntime.WriteLine($"[Settings] Loaded engine: {_selectedEngineName}");
                }
                else
                {
                    DebugRuntime.WriteLine("[Settings] No engines found");
                }

                _engineManager.EngineChanged += (engine) =>
                {
                    _selectedEngineName = engine.Name;
                    DebugRuntime.WriteLine($"[Settings] Engine changed to: {_selectedEngineName}");
                };
            }
            catch (Exception ex)
            {
                DebugRuntime.WriteLine($"[Settings] Failed to initialize engine manager: {ex.Message}");
                _engineManager = null;
            }
        }

        private void InitializeAppSettings()
        {
            try
            {
                var settingsPath = Path.Combine(AppContext.BaseDirectory, "settings.ini");
                _appSettingsManager = new AppSettingsManager(settingsPath);
                var settings = _appSettingsManager.Load();
                _speculativeAnalysisEnabled = settings.SpeculativeAnalysisEnabled;
                _speculativeAnalysisMode = settings.SpeculativeAnalysisMode;
                _blitzMode = settings.BlitzMode;
                _bulletProfileEnabled = settings.ToolbarBulletProfileEnabled;
                _humanAdaptiveEnabled = settings.HumanAdaptiveEnabled;
                _humanPlayProfile = settings.HumanPlayProfile;
                _evalDisplayMode = settings.EvalDisplayMode;
                _moveDisplayMode = settings.MoveDisplayMode;
                ArrowStyle = ArrowAppearance.Read(settings);
                PlayAudio.Apply(settings);
                PixelStyle = PixelAppearance.Read(settings);
                EvalStyle = EvaluationAppearance.Read(settings);
                _preferredMarkers = _moveDisplayMode == MoveDisplayMode.Pixels ||
                    _moveDisplayMode == MoveDisplayMode.None && settings.PreferredMarkers == MoveDisplayMode.Pixels
                    ? MoveDisplayMode.Pixels : MoveDisplayMode.Arrows;
                _maxDepth = BuildLimits.ClampDepth(settings.ToolbarDepth);
                _infiniteAnalysis = BuildLimits.AllowInfiniteAnalysis && settings.ToolbarInfiniteAnalysis;
                _initialDepth = GetEffectiveInitialDepth();
                _engineThreads = BuildLimits.ClampThreads(settings.ToolbarThreads);
                _arrowCount = BuildLimits.ClampLines(settings.ToolbarArrowCount);
                _coachModeEnabled = settings.ToolbarCoachModeEnabled;
                _coachLevel = Math.Clamp(settings.ToolbarCoachLevel, 1, 10);
                _coachMarkCount = Math.Clamp(settings.ToolbarCoachMarkCount, 1, 3);
                _coachCardEnabled = settings.ToolbarCoachCardEnabled;
                _hashSize = ClampHashSize(settings.ToolbarHashMb);
                _eloLimitEnabled = settings.ToolbarEloLimitEnabled;
                _maxEloRating = Math.Clamp(settings.ToolbarMaxEloRating, 800, 3000);
                _showTaskbarIcon = settings.ShowTaskbarIcon;
                _showTaskbarWindow = settings.ShowTaskbarWindow;
                _settingsToolbarHidden = settings.SettingsToolbarHidden;
                _toolbarNetworkStatsEnabled = settings.ToolbarNetworkStatsEnabled;
                _strip = StripAppearance.Read(settings);
                HudStyle = HudAppearance.Read(settings);
                _excludeOverlaysFromCapture = settings.ExcludeOverlaysFromCapture;
                _usageAnalyticsConsent = settings.UsageAnalyticsConsent;
                _hotkeys = settings.Hotkeys?.Clone() ?? new HotkeyBindings();
                _hotkeys.Normalize();
                _autoMoveMode = settings.AutoMoveMode;
                AutoPromote = settings.AutoPromote;
                _autoTiming = new AutoMoveTiming(settings.AutoMoveSmooth, settings.AutoMoveTravelMs,
                    settings.AutoMoveAdaptive, settings.AutoMoveEasyMs, settings.AutoMoveComplexMs,
                    settings.AutoMoveVariationMs).Normalized();
            }
            catch (Exception ex)
            {
                DebugRuntime.WriteLine($"[Settings] Failed to initialize app settings: {ex.Message}");
            }
        }

        private bool SaveAppSettings()
        {
            if (_appSettingsManager == null)
            {
                return false;
            }

            var settings = _appSettingsManager.Load();
            settings.SpeculativeAnalysisEnabled = _speculativeAnalysisEnabled;
            settings.SpeculativeAnalysisMode = _speculativeAnalysisMode;
            settings.BlitzMode = _blitzMode;
            settings.ToolbarBulletProfileEnabled = _bulletProfileEnabled;
            settings.HumanAdaptiveEnabled = _humanAdaptiveEnabled;
            settings.HumanPlayProfile = _humanPlayProfile;
            settings.EvalDisplayMode = _evalDisplayMode;
            settings.MoveDisplayMode = _moveDisplayMode;
            ArrowStyle.Write(settings);
            CopyPlaySettings(PlayAudio.Options,settings);
            settings.CpuLimitPercent=PerformanceBudget.Cpu;
            settings.GpuCapturePercent=PerformanceBudget.Capture;
            PixelStyle.Write(settings);
            EvalStyle.Write(settings);
            settings.PreferredMarkers = _preferredMarkers;
            settings.AutoMoveMode = _autoMoveMode;
            settings.AutoPromote = AutoPromote;
            settings.AutoMoveSmooth = _autoTiming.Smooth;
            settings.AutoMoveTravelMs = _autoTiming.TravelMs;
            settings.AutoMoveAdaptive = _autoTiming.Adaptive;
            settings.AutoMoveEasyMs = _autoTiming.EasyMs;
            settings.AutoMoveComplexMs = _autoTiming.ComplexMs;
            settings.AutoMoveVariationMs = _autoTiming.VariationMs;
            settings.ToolbarInitialDepth = GetEffectiveInitialDepth();
            settings.ToolbarDepth = _maxDepth;
            settings.ToolbarInfiniteAnalysis = BuildLimits.AllowInfiniteAnalysis && _infiniteAnalysis;
            settings.ToolbarThreads = BuildLimits.ClampThreads(_engineThreads);
            settings.ToolbarArrowCount = BuildLimits.ClampLines(_arrowCount);
            settings.ToolbarCoachModeEnabled = _coachModeEnabled;
            settings.ToolbarCoachLevel = Math.Clamp(_coachLevel, 1, 10);
            settings.ToolbarCoachMarkCount = Math.Clamp(_coachMarkCount, 1, 3);
            settings.ToolbarCoachCardEnabled = _coachCardEnabled;
            settings.ToolbarHashMb = ClampHashSize(_hashSize);
            settings.ToolbarEloLimitEnabled = _eloLimitEnabled;
            settings.ToolbarMaxEloRating = _maxEloRating;
            settings.ShowTaskbarIcon = _showTaskbarIcon;
            settings.ShowTaskbarWindow = _showTaskbarWindow;
            settings.SettingsToolbarHidden = _settingsToolbarHidden;
            settings.ToolbarNetworkStatsEnabled = _toolbarNetworkStatsEnabled;
            _strip.Save(settings);
            HudStyle.Save(settings);
            settings.ExcludeOverlaysFromCapture = _excludeOverlaysFromCapture;
            // The toolbar is constructed before first-run onboarding. Until the
            // startup flow synchronizes its resolved choice below, never let the
            // stale Unknown value overwrite an affirmative/negative choice that
            // was just persisted by the consent dialog.
            if (_usageAnalyticsConsent != UsageAnalyticsConsent.Unknown ||
                settings.UsageAnalyticsConsent == UsageAnalyticsConsent.Unknown)
            {
                settings.UsageAnalyticsConsent = _usageAnalyticsConsent;
                if (_usageAnalyticsConsent != UsageAnalyticsConsent.Unknown)
                    settings.UsageAnalyticsConsentVersion = UsageAnalyticsConsentNotice.CurrentVersion;
            }
            settings.Hotkeys = _hotkeys.Clone();
            return _appSettingsManager.Save(settings);
        }

        internal void SyncUsageAnalyticsConsent(UsageAnalyticsConsent consent)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncUsageAnalyticsConsent(consent)));
                return;
            }

            _usageAnalyticsConsent = consent;
            Invalidate();
        }

        // Push live metrics + free/connection state from the capture loop. Internal
        // (not public) because RemoteEngineClient.FreeStateSnapshot is an internal
        // type; the only caller is Program, in this same assembly.
        internal void UpdatePerformanceMetrics(
            double fps,
            double fenPerSec,
            BoardVisionDetector.NetworkMetricsSnapshot? networkMetrics = null,
            RemoteEngineClient.FreeStateSnapshot engineFree = default)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => UpdatePerformanceMetrics(fps, fenPerSec, networkMetrics, engineFree)));
                return;
            }

            _currentFps = fps;
            _currentFenPerSec = fenPerSec;
            _networkMetrics = networkMetrics ?? BoardVisionDetector.NetworkMetricsSnapshot.Empty;

            // Free flag: this build is a free OR the server tagged either the
            // vision or the engine response free:true. A paid build only flips
            // here if the server itself says so.
            bool serverFreeLimited = _networkMetrics.IsFreeLimited || engineFree.IsFreeLimited;
            _isFreeLimited = BuildLimits.IsFreeEdition || serverFreeLimited;

            // Free-limit reason that unlocks "Read more". The engine's explicit
            // rate_capped/busy code wins (it is the cap the upsell describes);
            // otherwise fall back to the vision response's FreeReason. Cleared
            // for paid users so the affordance never shows for them.
            string? reason = engineFree.ErrorCode;
            if (string.IsNullOrEmpty(reason))
                reason = _networkMetrics.FreeReason;
            _freeReason = _isFreeLimited ? NormalizeFreeReason(reason) : null;

            // Server-reported moves left in the current Free window (the cooldown
            // countdown is read live from FreeTierServerState at paint). Only the
            // server can set this; a Licensed session reports 0 and shows nothing.
            _freeMovesRemaining = _isFreeLimited ? Math.Max(0, engineFree.FreeMovesRemaining) : 0;

            // Connection quality (signal bars) from round-trip latency. Vision
            // runs every frame so its latency is the steadiest health signal;
            // fall back to the engine round-trip when no vision sample exists.
            long latency = _networkMetrics.LatencyMs > 0
                ? _networkMetrics.LatencyMs
                : (engineFree.HasResult ? engineFree.RoundTripMs : 0);
            _lastLatencyMs = latency;
            _signalBars = LatencyToSignalBars(latency);

            // If a layout-affecting bottom-strip element changed (the chip
            // appeared/changed, or the engine label changed) re-measure and
            // re-lay-out the COLLAPSED bar so the engine label and the free
            // cluster don't overlap in steady state. The draw-time hard-clip
            // already prevents the one-frame transient overlap; this fixes the
            // steady state so the label gets its full width back once the bar is
            // resized. Skip while expanded (the expanded bounds aren't driven by
            // the collapsed width) - it re-measures on the next collapse.
            string layoutSignature = BuildCollapsedLayoutSignature();
            if (!string.Equals(layoutSignature, _lastCollapsedLayoutSignature, StringComparison.Ordinal))
            {
                _lastCollapsedLayoutSignature = layoutSignature;
                if (!_isExpanded && _toolbarRect != Rectangle.Empty)
                {
                    ResizeToolbarForCurrentDpi();
                    return; // ResizeToolbarForCurrentDpi already invalidated.
                }
            }

            Invalidate();
        }

        // The layout-affecting fingerprint of the bottom strip: whether the free
        // cluster is showing, the exact amber chip label (its width varies -
        // "FREE" vs "SUSPENDED"), and the engine indicator label. Changing any of
        // these can change the reserved engine slot / cluster width, so the
        // collapsed toolbar must be re-measured (see UpdatePerformanceMetrics).
        private string BuildCollapsedLayoutSignature()
        {
            string chip = _isFreeLimited ? GetFreeChipLabel() : "";
            (string engineLabel, _) = GetEngineIndicatorLabel();
            return $"{(_isFreeLimited ? 1 : 0)}|{chip}|{engineLabel}";
        }

        // Map round-trip latency (ms) to a 0..5 cellphone-style signal level.
        // -1 means "no measurement yet" (drawn as dim/empty bars, no claim made).
        // This is the FULL cloud round-trip — network PLUS server-side board
        // detection and engine inference — not a raw network ping. Even on a great
        // line (gigabit, fast PC) the floor is ~200 ms because the server has to
        // think, so the thresholds are deliberately generous: ~250 ms is excellent
        // here, and only a genuinely struggling link climbs past half a second.
        private static int LatencyToSignalBars(long latencyMs)
        {
            if (latencyMs <= 0) return -1;
            if (latencyMs < 260) return 5;    // excellent (at/near the inference floor)
            if (latencyMs < 380) return 4;    // very good
            if (latencyMs < 550) return 3;    // good
            if (latencyMs < 850) return 2;    // fair
            if (latencyMs < 1300) return 1;   // weak
            return 0;                          // very poor
        }

        private static string? NormalizeFreeReason(string? reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                return null;
            return reason.Trim().ToLowerInvariant() switch
            {
                "rate_capped" => "rate_capped",
                "busy" => "busy",
                _ => null
            };
        }

        public void ShowTransientStatus(string message, int durationMs = 3500)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => ShowTransientStatus(message, durationMs)));
                return;
            }

            _transientStatusText = string.IsNullOrWhiteSpace(message) ? "" : message.Trim();
            _transientStatusUntilUtc = string.IsNullOrEmpty(_transientStatusText)
                ? DateTime.MinValue
                : DateTime.UtcNow.AddMilliseconds(Math.Max(750, durationMs));
            Invalidate();
        }

        // Sets (or clears, with null/empty) the persistent analysis-status hint
        // shown in the FPS slot while live analysis can't produce arrows. Cheap:
        // only repaints when the text actually changes, so the per-second tick can
        // call it unconditionally. The hint is purely informational - it never
        // gates analysis - and is overridden briefly by an active transient status.
        public void SetAnalysisStatusHint(string? hint)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetAnalysisStatusHint(hint)));
                return;
            }

            string next = string.IsNullOrWhiteSpace(hint) ? "" : hint.Trim();
            if (string.Equals(next, _analysisStatusHint, StringComparison.Ordinal))
                return;
            _analysisStatusHint = next;
            Invalidate();
        }

        public void SyncVisionConnectionState(BoardVisionConnectionState state)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncVisionConnectionState(state)));
                return;
            }

            _visionConnectionState = state;
            Invalidate();
        }

        public void SyncAnalysisState(string mode)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncAnalysisState(mode)));
                return;
            }

            _analysisWhite = string.Equals(mode, "WHITE", StringComparison.OrdinalIgnoreCase);
            _analysisBlack = string.Equals(mode, "BLACK", StringComparison.OrdinalIgnoreCase);
            _analysisBoth = string.Equals(mode, "BOTH", StringComparison.OrdinalIgnoreCase);

            var whiteButton = _buttons.FirstOrDefault(b => b.IsWhiteButton);
            var blackButton = _buttons.FirstOrDefault(b => b.IsBlackButton);
            var bothButton = _buttons.FirstOrDefault(b => b.Text == "W+B");

            if (whiteButton != null) whiteButton.IsActive = _analysisWhite;
            if (blackButton != null) blackButton.IsActive = _analysisBlack;
            if (bothButton != null) bothButton.IsActive = _analysisBoth;

            Invalidate();
        }

        public void SyncEvalBarState(bool enabled)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncEvalBarState(enabled)));
                return;
            }

            _showEvalBar = enabled;
            var button = _buttons.FirstOrDefault(b => b.SettingKey == "ShowEvalBar");
            if (button != null)
            {
                button.IsActive = enabled;
            }
            Invalidate();
        }

        public void SyncEngineLinesState(bool enabled)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncEngineLinesState(enabled)));
                return;
            }

            _showEngineLines = enabled;
            var button = _buttons.FirstOrDefault(b => b.SettingKey == "ShowEngineLines");
            if (button != null)
            {
                button.IsActive = enabled;
            }
            Invalidate();
        }

        public void SyncBoardFlippedState(bool flipped)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncBoardFlippedState(flipped)));
                return;
            }

            _boardFlipped = flipped;
            var button = _buttons.FirstOrDefault(b => b.Tooltip == "Flip Board");
            if (button != null)
            {
                button.IsActive = flipped;
            }
            Invalidate();
        }

        public void SyncCoachModeState(bool enabled)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncCoachModeState(enabled)));
                return;
            }

            _coachModeEnabled = enabled;
            var button = _buttons.FirstOrDefault(b => b.SettingKey == "CoachMode");
            if (button != null)
            {
                button.IsActive = enabled;
            }
            Invalidate();
        }

        public void SyncTaskbarIconState(bool enabled)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncTaskbarIconState(enabled)));
                return;
            }

            _showTaskbarIcon = enabled;
            SaveAppSettings();
            Invalidate();
        }

        public void SyncSettingsToolbarHiddenState(bool hidden)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncSettingsToolbarHiddenState(hidden)));
                return;
            }

            _settingsToolbarHidden = hidden;
            SaveAppSettings();
            Invalidate();
        }

        private int GetEffectiveInitialDepth() => _maxDepth <= 0 ? 0 : Math.Min(BuildLimits.ClampDepth(_maxDepth), 6);
        private static int GetDepthSliderMaximum() => BuildLimits.AllowInfiniteAnalysis ? InfiniteDepthSliderValue : BuildLimits.MaxDepth;

        public int GetInitialDepth() => GetEffectiveInitialDepth();
        public int GetMaxDepth() => BuildLimits.ClampDepth(_maxDepth);
        public bool GetInfiniteAnalysis() => BuildLimits.AllowInfiniteAnalysis && _infiniteAnalysis;
        public int GetEngineThreads() => BuildLimits.ClampThreads(_engineThreads);
        public int GetArrowCount() => BuildLimits.ClampLines(_arrowCount);
        public bool GetCoachModeEnabled() => _coachModeEnabled;
        public int GetCoachLevel() => Math.Clamp(_coachLevel, 1, 10);
        public int GetCoachMarkCount() => Math.Clamp(_coachMarkCount, 1, 3);
        public bool GetCoachCardEnabled() => _coachCardEnabled;
        public int GetHashSize() => ClampHashSize(_hashSize);
        public int GetMaxEloRating() => _maxEloRating;
        public bool GetEloLimitEnabled() => _eloLimitEnabled;
        public bool GetSpeculativeAnalysisEnabled() => _speculativeAnalysisEnabled;
        public SpeculativeAnalysisMode GetSpeculativeAnalysisMode() => _speculativeAnalysisMode;
        public BlitzModeSetting GetBlitzMode() => _blitzMode;
        public bool GetBulletProfileEnabled() => _bulletProfileEnabled;
        public bool GetHumanAdaptiveEnabled() => _humanAdaptiveEnabled;
        public HumanPlayProfile GetHumanPlayProfile() => _humanPlayProfile;
        public EvalDisplayMode GetEvalDisplayMode() => _evalDisplayMode;
        public MoveDisplayMode GetMoveDisplayMode() => _moveDisplayMode;
        public AutoMoveMode GetAutoMoveMode() => _autoMoveMode;
        internal AutoMoveTiming GetAutoMoveTiming() => _autoTiming;
        internal bool AutoMoveSettingsOpen => _isExpanded || _autoMoveKeyCaptureOpen;

        public void SyncAutoMoveState(bool enabled)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => SyncAutoMoveState(enabled))); return; }
            _autoMoveEnabled = enabled;
            var button = _buttons.FirstOrDefault(b => b.SettingKey == "AutoMove");
            if (button != null)
            {
                button.IsActive = enabled;
                button.Tooltip = enabled ? "Auto move ON (Esc to stop)" : "Auto move (Esc to stop)";
            }
            Invalidate();
        }
        public bool GetShowTaskbarIcon() => _showTaskbarIcon;
        public bool GetShowTaskbarWindowEnabled() => _showTaskbarWindow;

        public bool GetExcludeOverlaysFromCaptureEnabled() => _excludeOverlaysFromCapture;
        public bool GetSettingsToolbarHidden() => _settingsToolbarHidden;
        public bool GetToolbarNetworkStatsEnabled() => _toolbarNetworkStatsEnabled;
        internal HotkeyBindings GetHotkeyBindings() => _hotkeys.Clone();
        public bool IsHumanEngineSelected() => IsHumanEngineName(_selectedEngineName);
        public int GetCurrentToolbarHeight() => _isExpanded
            ? Math.Max(ScaleToDevice(StripHeight), Height)
            : ScaleToDevice(StripHeight);

        private void RefreshDpiScale()
        {
            int dpi = 96;
            try
            {
                dpi = Math.Max(96, DeviceDpi);
            }
            catch
            {
                dpi = 96;
            }

            _panelScale = PanelScale(dpi, Screen.FromControl(this).WorkingArea.Size);
        }

        private static float PanelScale(int dpi, Size screen) =>
            Math.Max(1f, Math.Min(dpi / 96f, Math.Min(screen.Width / 360f, screen.Height / 224f)));

        private int ScaleToDevice(int logical) => (int)Math.Round(logical * _uiScale, MidpointRounding.AwayFromZero);
        private int ScaleToLogical(int device) => (int)Math.Round(device / _uiScale, MidpointRounding.AwayFromZero);

        private Size ScaleToDevice(Size logical) => new(
            Math.Max(1, ScaleToDevice(logical.Width)),
            Math.Max(1, ScaleToDevice(logical.Height)));

        private Point ScaleToDevice(Point logical) => new(ScaleToDevice(logical.X), ScaleToDevice(logical.Y));
        private Point ScaleToLogical(Point device) => new(ScaleToLogical(device.X), ScaleToLogical(device.Y));

        private Rectangle GetLogicalClientRectangle() => new(
            0,
            0,
            Math.Max(1, ScaleToLogical(ClientSize.Width)),
            Math.Max(1, ScaleToLogical(ClientSize.Height)));


        private int GetExpandedViewportHeight()
        {
            return Math.Max(0, GetLogicalClientRectangle().Height - ExpandedBottomToolbarHeight);
        }

        private int GetMaxExpandedScrollOffset()
        {
            return Math.Max(0, GetExpandedContentHeight() - GetExpandedViewportHeight());
        }

        private bool IsExpandedScrollNeeded()
        {
            return _isExpanded && GetMaxExpandedScrollOffset() > 0;
        }

        private void ClampExpandedScrollOffset()
        {
            if (!_isExpanded)
            {
                _expandedScrollOffset = 0;
                _scrollbarDragging = false;
                return;
            }

            int maxOffset = GetMaxExpandedScrollOffset();
            _expandedScrollOffset = Math.Clamp(_expandedScrollOffset, 0, maxOffset);
            if (maxOffset == 0)
            {
                _scrollbarDragging = false;
            }
        }

        private bool ScrollExpandedContent(int logicalDelta)
        {
            if (!_isExpanded)
                return false;

            int oldOffset = _expandedScrollOffset;
            // Even the shortest viewport must not skip a complete control.
            int step = Math.Max(1, GetExpandedViewportHeight() - TabHeight - TallRow);
            _expandedScrollOffset = Math.Clamp(oldOffset + Math.Clamp(logicalDelta, -step, step), 0, GetMaxExpandedScrollOffset());
            if (_expandedScrollOffset == oldOffset)
                return false;

            _hoveredAppAction = null;
            _buttonToolTip.Hide(this);
            _visibleTooltipText = "";
            Invalidate();
            return true;
        }

        private Point GetToolbarHitTestPoint(Point rawClientPoint)
        {
            Point logicalPoint = ScaleToLogical(rawClientPoint);
            return new Point(logicalPoint.X - _dockedContentOffsetX, logicalPoint.Y);
        }

        private Point GetExpandedContentHitTestPoint(Point rawClientPoint)
        {
            Point hitTestPoint = GetToolbarHitTestPoint(rawClientPoint);
            if (_isExpanded && hitTestPoint.Y >= TabHeight && hitTestPoint.Y < GetExpandedViewportHeight())
            {
                hitTestPoint.Y += _expandedScrollOffset;
            }
            return hitTestPoint;
        }

        private Rectangle ConstrainToolbarTargetToWorkingArea(Rectangle target, Rectangle anchorRect)
        {
            Rectangle workingArea;
            try
            {
                workingArea = Screen.FromRectangle(anchorRect).WorkingArea;
            }
            catch
            {
                workingArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            }

            return FitToolbar(target, workingArea);
        }

        private Rectangle FitToolbar(Rectangle target, Rectangle workingArea)
        {
            int margin = ScaleToDevice(ExpandedScreenMargin);
            int minX = workingArea.Left + margin;
            int maxWidth = Math.Max(1, workingArea.Width - margin * 2);
            if (target.Width > maxWidth)
                target.Width = maxWidth;

            int maxX = Math.Max(minX, workingArea.Right - margin - target.Width);
            target.X = Math.Clamp(target.X, minX, maxX);

            int desiredHeight = target.Height;
            if (_isExpanded)
            {
                int screenMaxHeight = Math.Max(1, workingArea.Height - margin * 2);
                int preferredMaxHeight = Math.Min(
                    ScaleToDevice(ExpandedMaxWindowHeight),
                    (int)Math.Round(workingArea.Height * 0.78, MidpointRounding.AwayFromZero));
                int maxHeight = Math.Min(screenMaxHeight, Math.Max(ScaleToDevice(TwoColumnHeight), preferredMaxHeight));
                // Use the constrained width, not the previous (often collapsed)
                // window. Wrapping must be correct on the first frame.
                int width = ScaleToLogical(target.Width) - 2 * _dockedContentOffsetX;
                desiredHeight = Math.Min(ScaleToDevice(PanelHeightForWidth(width, ScaleToLogical(maxHeight))), maxHeight);
                target.Height = desiredHeight;
            }

            // Keep the toolbar fully on-screen vertically in BOTH the collapsed and
            // expanded states. This clamp used to run only when expanded, so the
            // collapsed bar could be pushed above the work area (e.g. when it
            // followed a maximized window up to the top edge of the screen) and have
            // its top half clipped off-screen.
            int minY = workingArea.Top + margin;
            int maxY = Math.Max(minY, workingArea.Bottom - margin - desiredHeight);
            target.Y = Math.Clamp(target.Y, minY, maxY);

            return target;
        }

        private void ResizeToolbarForCurrentDpi()
        {
            var topLeft = Location;
            int logicalWidth = (_isExpanded ? PanelWidth : GetCollapsedToolbarWidth()) + 2 * _dockedContentOffsetX;
            int logicalHeight = _isExpanded ? GetExpandedToolbarHeight() : StripHeight;
            var target = new Rectangle(topLeft, ScaleToDevice(new Size(logicalWidth, logicalHeight)));
            target = ConstrainToolbarTargetToWorkingArea(target, Bounds == Rectangle.Empty ? target : Bounds);
            Bounds = target;
            _toolbarRect = target;
            _currentDisplayRect = target;
            ClampExpandedScrollOffset();
            UpdateFormRegion();
            Invalidate();
        }

        private static int ClampHashSize(int hashSize)
        {
            int[] supported = { 32, 64, 128, 256, 512, 1024 };
            supported = supported.Where(v => v <= BuildLimits.MaxHashMb).ToArray();
            if (supported.Length == 0)
                return BuildLimits.MaxHashMb;
            return supported.OrderBy(v => Math.Abs(v - hashSize)).First();
        }

        private static bool IsHumanEngineName(string? engineName)
        {
            if (string.IsNullOrWhiteSpace(engineName))
            {
                return false;
            }

            return engineName.Contains("human", StringComparison.OrdinalIgnoreCase);
        }

        private int GetExpandedToolbarHeight() => PanelHeightForWidth(ContentWidth, int.MaxValue);

        private int PanelHeightForWidth(int width, int limit)
        {
            const int footer = PanelFoot + ExpandedBottomToolbarHeight;
            if (_settingsTab < 4 && width >= TwoColumnMin && limit >= TwoColumnHeight) return TwoColumnHeight;
            // End a short viewport between controls. Scrolling still reaches every
            // row, and a single column doesn't reserve space for absent options.
            int bottom = LayoutRows(width)
                .Where(r => r.Kind != SettingKind.Heading && r.Bounds.Bottom <= limit - footer)
                .Select(r => r.Bounds.Bottom).DefaultIfEmpty(limit - footer).Max();
            return bottom + footer;
        }



        private void DismissTransientUi()
        {
            _buttonToolTip.Hide(this);
            _visibleTooltipText = "";
            _hoveredButton = null;
            _hoveredAppAction = null;
            _scrollbarDragging = false;
            if (!_isExpanded)
            {
                _expandedScrollOffset = 0;
            }
            _isDragging = false;
            _draggingSlider = null;
            _scrollbarDragging = false;
            _expandedScrollOffset = 0;

            ReleaseCapture();
            EndMenu();

            if (_engineDropdownMenu != null)
            {
                if (_engineDropdownMenu.IsDisposed)
                {
                    _engineDropdownMenu = null;
                }
                else if (_engineDropdownMenu.Visible)
                {
                    _engineDropdownMenu.Close();
                }
            }

            if (_isExpanded)
            {
                _isExpanded = false;
                ApplyStripOpacity();

                if (_toolbarRect != Rectangle.Empty)
                {
                    var topLeft = new Point(_toolbarRect.X, _toolbarRect.Y);
                    int newW = GetCollapsedToolbarWidth() + 2 * _dockedContentOffsetX;
                    Size = ScaleToDevice(new Size(newW, StripHeight));
                    Location = topLeft;
                    _toolbarRect = Bounds;
                    _currentDisplayRect = Bounds;
                    UpdateFormRegion();
                }

                SettingChanged?.Invoke("MenuExpanded", false);
            }

            SettingChanged?.Invoke("ObstructingUiActive", false);
            Invalidate();
        }

        private void OpenAnalysisBoardFromToolbar()
        {
            DismissTransientUi();
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed)
                    return;

                ReleaseCapture();
                EndMenu();
                SettingChanged?.Invoke("OpenAnalysisBoard", true);
            }));
        }

        private bool _debugHudVisible = false;
        private void ToggleDebugHud()
        {
            _debugHudVisible = !_debugHudVisible;
            var button = _buttons.FirstOrDefault(b => b.Tooltip == "Toggle Debug HUD");
            if (button != null) button.IsActive = _debugHudVisible;
            ResizeToolbarForCurrentDpi();
            SettingChanged?.Invoke("DebugHud", _debugHudVisible);
            Invalidate();
        }

        public void SyncDebugHudState(bool visible)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SyncDebugHudState(visible)));
                return;
            }
            _debugHudVisible = visible;
            var button = _buttons.FirstOrDefault(b => b.Tooltip == "Toggle Debug HUD");
            if (button != null) button.IsActive = _debugHudVisible;
            ResizeToolbarForCurrentDpi();
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);

            int ex = (int)GetWindowLong(Handle, GWL_EXSTYLE);
            ex |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            SetWindowLong(Handle, GWL_EXSTYLE, (IntPtr)ex);
            // Use a single nearly opaque surface so light backgrounds do not wash out the symbols.
            ApplyStripOpacity();

            RefreshDpiScale();
            _regionSignatureValid = false;
            ResizeToolbarForCurrentDpi();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            RefreshDpiScale();
            _regionSignatureValid = false;
            ResizeToolbarForCurrentDpi();
        }

        public void SetEnabled(bool enabled)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetEnabled(enabled)));
                return;
            }

            lock (_lock)
            {
                _enabled = enabled;
                if (!enabled)
                {
                    _shouldBeVisible = false;
                    _isExpanded = false;
                    ApplyStripOpacity();
                    _expandedScrollOffset = 0;
                    _scrollbarDragging = false;
                    SettingChanged?.Invoke("MenuExpanded", false);
                    _buttonToolTip.Hide(this);
                    _visibleTooltipText = "";
                }
            }
        }

        public void SetBoardVisible(bool visible)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetBoardVisible(visible)));
                return;
            }

            lock (_lock)
            {
                _shouldBeVisible = visible;
                if (!visible && _isExpanded)
                {
                    _isExpanded = false;
                    ApplyStripOpacity();
                    _expandedScrollOffset = 0;
                    _scrollbarDragging = false;
                    SettingChanged?.Invoke("MenuExpanded", false);
                }

                if (!visible)
                {
                    _buttonToolTip.Hide(this);
                    _visibleTooltipText = "";
                }
            }
        }

        internal void UpdateGridPosition(OpenCvSharp.Rect active, OpenCvSharp.Rect[] boards, Rectangle window)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => UpdateGridPosition(active, boards, window))); return; }
            lock (_lock)
            {
                var area = Rectangle.Intersect(Screen.FromRectangle(new Rectangle(active.X, active.Y, active.Width, active.Height)).WorkingArea, window);
                if (area.IsEmpty) area = window;
                int width = _isExpanded ? ScaleToDevice(PanelWidth) : Math.Min(ScaleToDevice(GetCollapsedToolbarWidth()), area.Width);
                var target = BoardGrid.ToolbarAnchor(active, boards, area, width, ScaleToDevice(StripHeight));
                if (_isExpanded) target.Height = ScaleToDevice(GetExpandedToolbarHeight());
                _isDockedToWindow = false;
                _dockedContentOffsetX = 0;
                SetSmoothPositionTarget(ConstrainToolbarTargetToWorkingArea(target,
                    new Rectangle(active.X, active.Y, active.Width, active.Height)));
            }
        }

        public void UpdatePosition(Rectangle boardRect)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => UpdatePosition(boardRect))); return; }

            lock (_lock)
            {
                int collapsedHeight = ScaleToDevice(StripHeight);
                int boardWidthLogical = ScaleToLogical(boardRect.Width);

                int toolbarWidthLogical = _isExpanded
                    ? PanelWidth
                    : Math.Min(GetCollapsedToolbarWidth(), Math.Max(420, boardWidthLogical + 40));
                int toolbarWidth = ScaleToDevice(toolbarWidthLogical);
                int xOffset = (boardRect.Width - toolbarWidth) / 2;

                int topY = boardRect.Y - collapsedHeight - ScaleToDevice(2);

                int h = collapsedHeight; // FitToolbar sizes the panel after the width clamp.

                var newTarget = new Rectangle(
                    boardRect.X + xOffset,
                    topY,
                    toolbarWidth,
                    h
                );

                _isDockedToWindow = false;
                _dockedContentOffsetX = 0;
                newTarget = ConstrainToolbarTargetToWorkingArea(newTarget, boardRect);
                SetSmoothPositionTarget(newTarget);
            }
        }

        /// <summary>
        /// Position the toolbar attached to the top of the window - centered
        /// horizontally on the window, with the top edge of the toolbar
        /// flush against the window's top edge. The toolbar's rounded
        /// bottom corners keep it visually distinct from the window's
        /// content area, while the flush top edge makes it read as part
        /// of the window itself rather than floating above it.
        /// </summary>
        public void UpdateWindowPosition(Rectangle windowRect)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => UpdateWindowPosition(windowRect))); return; }

            lock (_lock)
            {
                int collapsedHeight = ScaleToDevice(StripHeight);
                // Concave wings extend outside the visual toolbar area to
                // bridge into the window edge. The form's bounds need to
                // include those wings or they'll be clipped.
                const int topConcaveRadius = 8;
                int windowWidthLogical = ScaleToLogical(windowRect.Width);

                int h = collapsedHeight;
                int toolbarVisualWidthLogical = _isExpanded
                    ? PanelWidth
                    : Math.Min(GetCollapsedToolbarWidth(), Math.Max(420, windowWidthLogical - 24));
                int toolbarBoundsWidth = ScaleToDevice(toolbarVisualWidthLogical + topConcaveRadius * 2);
                int xOffset = (windowRect.Width - toolbarBoundsWidth) / 2;

                // Flush against the window's top edge - no gap. Combined
                // with concave-wing top corners on the toolbar, this creates
                // the "merged tab" look.
                int topY = windowRect.Y;

                var newTarget = new Rectangle(
                    windowRect.X + xOffset,
                    topY,
                    toolbarBoundsWidth,
                    h
                );

                _isDockedToWindow = true;
                _dockedContentOffsetX = topConcaveRadius;
                newTarget = ConstrainToolbarTargetToWorkingArea(newTarget, windowRect);
                SetSmoothPositionTarget(newTarget);
            }
        }

        /// <summary>
        /// Sets a new position for the toolbar. We track the target directly
        /// without animation - when a user drags a window, the per-frame
        /// position delta is small enough that 1:1 tracking looks fluid, and
        /// any animation introduces visible lag. The flicker-vs-real-movement
        /// distinction is handled upstream in Program.cs (see toolbar
        /// hysteresis there).
        /// </summary>
        private void SetSmoothPositionTarget(Rectangle newTarget)
        {
            _toolbarRect = newTarget;
            _currentDisplayRect = newTarget;
            if (Bounds != newTarget)
            {
                Bounds = newTarget;
            }
            ClampExpandedScrollOffset();
            UpdateFormRegion();
            EnsureTopMostZOrder();
        }

        // Re-assert the toolbar at the top of the always-on-top band WITHOUT
        // moving, resizing, or activating it. The WinForms TopMost flag is set
        // once at init and never re-applied, so when the tracked window jumps
        // above the toolbar (gaining focus, maximizing, or going fullscreen-
        // topmost) the bar can fall behind and stay there. Re-asserting
        // HWND_TOPMOST on the 16ms visibility timer and on each reposition keeps
        // it reliably on top. Throttled to a few calls/second; SWP_NOACTIVATE
        // means it never steals focus from the game window.
        private DateTime _lastTopmostReassertUtc = DateTime.MinValue;
        private void EnsureTopMostZOrder()
        {
            if (!IsHandleCreated || !Visible) return;
            DateTime now = DateTime.UtcNow;
            if (now < _lastTopmostReassertUtc.AddMilliseconds(150)) return;
            _lastTopmostReassertUtc = now;
            try
            {
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            catch { /* never break the toolbar on a z-order call */ }
        }

        /// <summary>
        /// Set the form's Region to match the visible shape. When docked,
        /// region = tab path so concave corners are actual window-shape cuts
        /// (no transparency math, no colorkey artifacts). When floating,
        /// region = full client rect (rectangular form, OnPaint draws the
        /// rounded corners with anti-aliasing on top of the form's own
        /// background - no color artifacts there either since both are dark).
        /// </summary>
        private void UpdateFormRegion()
        {
            Size clientSize = ClientSize;
            if (_regionSignatureValid &&
                clientSize == _lastRegionClientSize &&
                _isDockedToWindow == _lastRegionDocked &&
                _dockedContentOffsetX == _lastRegionContentOffsetX &&
                Math.Abs(_uiScale - _lastRegionUiScale) < 0.0001f)
            {
                return;
            }

            try
            {
                Region? replacement = null;
                if (_isDockedToWindow)
                {
                    int tcr = _dockedContentOffsetX;
                    var logicalRect = GetLogicalClientRectangle();
                    var visualRect = new Rectangle(
                        tcr, 0,
                        logicalRect.Width - tcr * 2, logicalRect.Height);
                    if (visualRect.Width <= 0 || visualRect.Height <= 0) return;
                    using var path = GetTabRectangle(visualRect, 8, tcr);
                    using var scaledPath = (GraphicsPath)path.Clone();
                    using var matrix = new Matrix();
                    matrix.Scale(_uiScale, _uiScale);
                    scaledPath.Transform(matrix);
                    replacement = new Region(scaledPath);
                }
                else if (clientSize.Width > 16 && clientSize.Height > 16)
                {
                    using var frame = GetRoundedRectangle(ClientRectangle, 8);
                    replacement = new Region(frame);
                }

                Region? oldRegion = Region;
                Region = replacement;
                if (!ReferenceEquals(oldRegion, replacement))
                {
                    oldRegion?.Dispose();
                }

                _lastRegionClientSize = clientSize;
                _lastRegionDocked = _isDockedToWindow;
                _lastRegionContentOffsetX = _dockedContentOffsetX;
                _lastRegionUiScale = _uiScale;
                _regionSignatureValid = true;
            }
            catch { /* defensive - never break the form on a region issue */ }
        }

        // Settings change handlers
        private void ExitApplication()
        {
            SettingChanged?.Invoke("Exit", true);
        }

        private void ToggleAnalysisWhite()
        {
            _analysisWhite = !_analysisWhite;
            if (_analysisWhite)
            {
                _analysisBlack = false;
                _analysisBoth = false;
                var blackButton = _buttons.FirstOrDefault(b => b.IsBlackButton);
                var bothButton = _buttons.FirstOrDefault(b => b.Text == "W+B");
                if (blackButton != null) blackButton.IsActive = false;
                if (bothButton != null) bothButton.IsActive = false;
            }

            var whiteButton = _buttons.FirstOrDefault(b => b.IsWhiteButton);
            if (whiteButton != null) whiteButton.IsActive = _analysisWhite;

            Invalidate();
            PostSettingChanged("ResetDepth", true);
            PostSettingChanged("AnalysisWhite", _analysisWhite);
        }

        private void ToggleAnalysisBlack()
        {
            _analysisBlack = !_analysisBlack;
            if (_analysisBlack)
            {
                _analysisWhite = false;
                _analysisBoth = false;
                var whiteButton = _buttons.FirstOrDefault(b => b.IsWhiteButton);
                var bothButton = _buttons.FirstOrDefault(b => b.Text == "W+B");
                if (whiteButton != null) whiteButton.IsActive = false;
                if (bothButton != null) bothButton.IsActive = false;
            }

            var blackButton = _buttons.FirstOrDefault(b => b.IsBlackButton);
            if (blackButton != null) blackButton.IsActive = _analysisBlack;

            Invalidate();
            PostSettingChanged("ResetDepth", true);
            PostSettingChanged("AnalysisBlack", _analysisBlack);
        }

        private void ToggleAnalysisBoth()
        {
            _analysisBoth = !_analysisBoth;
            if (_analysisBoth)
            {
                _analysisWhite = false;
                _analysisBlack = false;
                var whiteButton = _buttons.FirstOrDefault(b => b.IsWhiteButton);
                var blackButton = _buttons.FirstOrDefault(b => b.IsBlackButton);
                if (whiteButton != null) whiteButton.IsActive = false;
                if (blackButton != null) blackButton.IsActive = false;
            }

            var bothButton = _buttons.FirstOrDefault(b => b.Text == "W+B");
            if (bothButton != null) bothButton.IsActive = _analysisBoth;

            Invalidate();
            PostSettingChanged("ResetDepth", true);
            PostSettingChanged("AnalysisBoth", _analysisBoth);
        }

        private void PostSettingChanged(string setting, object value)
        {
            if (IsDisposed || Disposing)
                return;

            void Raise()
            {
                if (!IsDisposed && !Disposing)
                    SettingChanged?.Invoke(setting, value);
            }

            if (IsHandleCreated)
                BeginInvoke(new Action(Raise));
            else
                Raise();
        }

        private void ToggleExpanded()
        {
            _isExpanded = !_isExpanded;
            ApplyStripOpacity();
            _expandedScrollOffset = 0;
            _hoveredAppAction = null;
            _buttonToolTip.Hide(this);
            _visibleTooltipText = "";
            _hoveredButton = null;

            if (_toolbarRect != Rectangle.Empty)
            {
                int newH = _isExpanded ? GetExpandedToolbarHeight() : StripHeight;
                int newW = (_isExpanded ? PanelWidth : GetCollapsedToolbarWidth()) + 2 * _dockedContentOffsetX;
                var topLeft = new Point(_toolbarRect.X + (_toolbarRect.Width - ScaleToDevice(newW)) / 2, _toolbarRect.Y);

                var target = new Rectangle(topLeft, ScaleToDevice(new Size(newW, newH)));
                target = ConstrainToolbarTargetToWorkingArea(target, _toolbarRect);
                Bounds = target;
                _toolbarRect = target;
                // Expand/collapse changes size synchronously; sync the
                // animation's display rect so the next position update
                // doesn't try to interpolate from a stale rect.
                _currentDisplayRect = target;
                ClampExpandedScrollOffset();
                UpdateFormRegion();   // size changed - region must follow
            }

            SettingChanged?.Invoke("MenuExpanded", _isExpanded);
        }

        /// <summary>
        /// Opens the toolbar's expanded settings panel (used by the free
        /// window's "Settings" action). No-op if it is already expanded.
        /// </summary>
        public void ShowExpandedSettings()
        {
            if (!_isExpanded)
                ToggleExpanded();
        }

        private void ToggleFlipBoard()
        {
            _boardFlipped = !_boardFlipped;
            var button = _buttons.FirstOrDefault(b => b.Tooltip == "Flip Board");
            if (button != null)
            {
                button.IsActive = _boardFlipped;
            }
            SettingChanged?.Invoke("BoardFlipped", _boardFlipped);
        }

        private void ToggleEvalBar()
        {
            _showEvalBar = !_showEvalBar;
            var button = _buttons.FirstOrDefault(b => b.SettingKey == "ShowEvalBar");
            if (button != null)
            {
                button.IsActive = _showEvalBar;
            }

            SettingChanged?.Invoke("ShowEvalBar", _showEvalBar);
        }

        private void ToggleEngineLines()
        {
            _showEngineLines = !_showEngineLines;
            var button = _buttons.FirstOrDefault(b => b.SettingKey == "ShowEngineLines");
            if (button != null)
            {
                button.IsActive = _showEngineLines;
            }

            SettingChanged?.Invoke("ShowEngineLines", _showEngineLines);
        }

        private void ToggleCoachMode()
        {
            _coachModeEnabled = !_coachModeEnabled;
            var button = _buttons.FirstOrDefault(b => b.SettingKey == "CoachMode");
            if (button != null)
            {
                button.IsActive = _coachModeEnabled;
            }

            SaveAppSettings();
            SettingChanged?.Invoke("CoachModeEnabled", _coachModeEnabled);
            Invalidate();
        }

        private void ToggleCoachCard()
        {
            if (!_coachModeEnabled)
                return;

            _coachCardEnabled = !_coachCardEnabled;
            SaveAppSettings();
            SettingChanged?.Invoke("CoachCardEnabled", _coachCardEnabled);
        }

        private void RefreshHotkeyTooltips()
        {
            var whiteButton = _buttons.FirstOrDefault(b => b.IsWhiteButton);
            if (whiteButton != null)
                whiteButton.Tooltip = $"Analyze as White ({_hotkeys.AnalyzeWhite})";

            var blackButton = _buttons.FirstOrDefault(b => b.IsBlackButton);
            if (blackButton != null)
                blackButton.Tooltip = $"Analyze as Black ({_hotkeys.AnalyzeBlack})";

            var bothButton = _buttons.FirstOrDefault(b => b.Text == "W+B");
            if (bothButton != null)
                bothButton.Tooltip = $"Analyze Both Sides ({_hotkeys.AnalyzeBoth})";

            var evalButton = _buttons.FirstOrDefault(b => b.SettingKey == "ShowEvalBar");
            if (evalButton != null)
                evalButton.Tooltip = $"Evaluation {_evalDisplayMode.ToString().ToLowerInvariant()} ({_hotkeys.ToggleEvalBar})";

            var linesButton = _buttons.FirstOrDefault(b => b.SettingKey == "ShowEngineLines");
            if (linesButton != null)
                linesButton.Tooltip = $"Engine Lines ({_hotkeys.ToggleEngineLines})";
        }

        private void ToggleSpeculativeAnalysis()
        {
            _speculativeAnalysisEnabled = !_speculativeAnalysisEnabled;
            SaveAppSettings();
            SettingChanged?.Invoke("SpeculativeAnalysisEnabled", _speculativeAnalysisEnabled);
        }

        private void SetSpeculativeMode(SpeculativeAnalysisMode selection)
        {
            _speculativeAnalysisMode = selection;

            SaveAppSettings();
            SettingChanged?.Invoke("SpeculativeAnalysisMode", _speculativeAnalysisMode);
        }

        private void SetBlitzMode(BlitzModeSetting selection)
        {
            _blitzMode = selection;

            SaveAppSettings();
            SettingChanged?.Invoke("BlitzMode", _blitzMode);
        }

        private void ToggleBulletProfile()
        {
            _bulletProfileEnabled = !_bulletProfileEnabled;
            SaveAppSettings();
            SettingChanged?.Invoke("BulletProfile", _bulletProfileEnabled);
        }

        private void ToggleHumanAdaptive()
        {
            _humanAdaptiveEnabled = !_humanAdaptiveEnabled;
            SaveAppSettings();
            SettingChanged?.Invoke("HumanAdaptiveEnabled", _humanAdaptiveEnabled);
        }

        private void SetHumanPlayProfile(HumanPlayProfile selection)
        {
            _humanPlayProfile = selection;

            SaveAppSettings();
            SettingChanged?.Invoke("HumanPlayProfile", _humanPlayProfile);
        }

        private void CycleEvalDisplayMode()
        {
            _evalDisplayMode = _evalDisplayMode == EvalDisplayMode.Bar
                ? EvalDisplayMode.Notch
                : EvalDisplayMode.Bar;

            RefreshHotkeyTooltips();
            SaveAppSettings();
            SettingChanged?.Invoke("EvalDisplayMode", _evalDisplayMode);
        }

        private void ToggleMarkers()
        {
            if (!_coachModeEnabled)
                SelectMoveDisplayMode(_moveDisplayMode==MoveDisplayMode.None ? _preferredMarkers : MoveDisplayMode.None);
        }

        private void SelectMoveDisplayMode(MoveDisplayMode mode)
        {
            if (_moveDisplayMode==mode) return;
            _moveDisplayMode=mode;
            if (mode!=MoveDisplayMode.None) _preferredMarkers=mode;
            var button=_buttons.FirstOrDefault(b=>b.SettingKey=="Markers");
            if (button!=null)
            {
                button.IsActive=mode!=MoveDisplayMode.None;
                button.Tooltip=MarkerTooltip();
            }

            SaveAppSettings();
            SettingChanged?.Invoke("MoveDisplayMode", _moveDisplayMode);
            Invalidate();
        }

        private void ToggleTaskbarIconSetting()
        {
            _showTaskbarIcon = !_showTaskbarIcon;
            SaveAppSettings();
            SettingChanged?.Invoke("ShowTaskbarIcon", _showTaskbarIcon);
        }

        private void ToggleShowTaskbarWindowSetting()
        {
            _showTaskbarWindow = !_showTaskbarWindow;
            SaveAppSettings();
            SettingChanged?.Invoke("ShowTaskbarWindow", _showTaskbarWindow);
        }

        private void ToggleSettingsToolbarVisibilitySetting()
        {
            _settingsToolbarHidden = !_settingsToolbarHidden;
            SaveAppSettings();
            SettingChanged?.Invoke("SettingsToolbarHidden", _settingsToolbarHidden);
        }

        private void ToggleExcludeOverlaysFromCaptureSetting()
        {
            _excludeOverlaysFromCapture = !_excludeOverlaysFromCapture;
            SaveAppSettings();
            SettingChanged?.Invoke("ExcludeOverlaysFromCapture", _excludeOverlaysFromCapture);
        }

        private void ToggleToolbarNetworkStatsSetting()
        {
            _toolbarNetworkStatsEnabled = !_toolbarNetworkStatsEnabled;
            SaveAppSettings();
            ResizeToolbarForCurrentDpi();
            SettingChanged?.Invoke("ToolbarNetworkStatsEnabled", _toolbarNetworkStatsEnabled);
        }

        private void ToggleUsageAnalyticsSetting()
        {
            if (!AppUsageTelemetryClient.IsAvailable)
                return;

            bool enabled = _usageAnalyticsConsent != UsageAnalyticsConsent.Enabled;
            _usageAnalyticsConsent = enabled
                ? UsageAnalyticsConsent.Enabled
                : UsageAnalyticsConsent.Disabled;
            bool persisted = SaveAppSettings();
            SettingChanged?.Invoke("UsageAnalyticsEnabled", enabled);
            if (!persisted)
            {
                MessageBox.Show(
                    this,
                    $"Usage diagnostics are {(enabled ? "enabled" : "disabled")} for this run, but Chess Kit could not save the choice. Check that the app or settings folder is writable before restarting.",
                    "Could not save diagnostics choice",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void OpenKeyBindingsDialog()
        {
            SettingChanged?.Invoke("AutoMoveEnabled", false);
            SettingChanged?.Invoke("BindingCaptureActive", true);
            SettingChanged?.Invoke("ObstructingUiActive", true);
            try
            {
                using var dialog = new KeyBindingsForm(_hotkeys);
                dialog.Shown += (_, _) =>
                {
                    dialog.Activate();
                    dialog.BringToFront();
                };

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _hotkeys = dialog.Result;
                    _hotkeys.Normalize();
                    SaveAppSettings();
                    RefreshHotkeyTooltips();
                    SettingChanged?.Invoke("KeyBindingsChanged", _hotkeys.Clone());
                    Invalidate();
                }
            }
            finally
            {
                SettingChanged?.Invoke("BindingCaptureActive", false);
                SettingChanged?.Invoke("ObstructingUiActive", false);
            }
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;
            const int WM_MOUSEMOVE = 0x0200;
            const int WM_LBUTTONDOWN = 0x0201;
            const int WM_LBUTTONUP = 0x0202;
            const int WM_MOUSEWHEEL = 0x020A;
            const int HTTRANSPARENT = -1;
            const int HTCLIENT = 1;

            if (m.Msg == WM_MOUSEMOVE)
            {
                _lastMousePos = GetSignedPointFromLParam(m.LParam);
                Point hitTestPos = GetToolbarHitTestPoint(_lastMousePos);
                Point contentHitTestPos = GetExpandedContentHitTestPoint(_lastMousePos);
                int x = contentHitTestPos.X;

                if (_scrollbarDragging)
                {
                    UpdateExpandedScrollFromScrollbarDrag(hitTestPos.Y);
                    m.Result = IntPtr.Zero;
                    return;
                }

                if (_isDragging && _draggingSlider != null)
                {
                    UpdateSliderValue(_draggingSlider, x);
                    Invalidate();
                    return;
                }

                ToolbarButton? newHover = null;
                foreach (var button in _buttons)
                {
                    if ((!_isExpanded || hitTestPos.Y >= GetExpandedViewportHeight()) && button.Bounds.Contains(hitTestPos))
                    {
                        newHover = button;
                        break;
                    }
                }

                string? newAppHover = _isExpanded ? PanelHover(hitTestPos, contentHitTestPos) : null;

                bool newDotHover = newHover == null && _dotHitRect.Contains(hitTestPos);
                // Bottom-strip free/connection cluster hovers (only meaningful when
                // not over a button). Each region is in content-rect coords.
                bool overBars = newHover == null && _signalBarsHitRect.Contains(hitTestPos);
                bool overChip = newHover == null && !overBars && _freeChipHitRect.Contains(hitTestPos);
                bool overReadMore = newHover == null && !overBars && !overChip && _freeReadMoreHitRect.Contains(hitTestPos);

                if (newHover != _hoveredButton || newAppHover != _hoveredAppAction || overReadMore != _hoveredFreeReadMore)
                {
                    _hoveredButton = newHover;
                    _hoveredAppAction = newAppHover;
                    _hoveredFreeReadMore = overReadMore;
                    Invalidate();
                }

                // Tooltips are idempotent (each call no-ops if the same text is
                // already showing). A hovered button wins; otherwise the free
                // chip / signal bars / connection dot show their explainer;
                // otherwise hide any tooltip.
                if (newHover != null || newAppHover != null)
                    UpdateHoverTooltip(newHover, _lastMousePos);
                else if (overChip)
                    ShowSimpleTooltip(GetFreeChipTooltip());
                else if (overReadMore)
                    ShowSimpleTooltip(FreeReadMoreTooltip);
                else if (overBars)
                    ShowSimpleTooltip(GetSignalBarsTooltip());
                else if (newDotHover)
                    ShowDotTooltip();
                else if (_visibleTooltipText.Length > 0)
                    UpdateHoverTooltip(null, _lastMousePos);
            }
            else if (m.Msg == WM_LBUTTONDOWN)
            {
                Point rawClickPos = GetSignedPointFromLParam(m.LParam);
                Point clickPos = GetToolbarHitTestPoint(rawClickPos);
                // Do not hit the collapsed buttons at their old coordinates before
                // the first paint after expanding or switching pages.
                if (_isExpanded && clickPos.Y < GetExpandedViewportHeight())
                {
                    if (!HandleExpandedScrollbarMouseDown(clickPos))
                        HandlePanelClick(clickPos, GetExpandedContentHitTestPoint(rawClickPos));
                    Invalidate();
                    m.Result = IntPtr.Zero;
                    return;
                }

                foreach (var button in _buttons)
                {
                    if (button.Bounds.Contains(clickPos))
                    {
                        if (button.Type == ButtonType.Dropdown)
                        {
                            BeginInvoke(new Action(() =>
                            {
                                if (!IsDisposed && !Disposing)
                                    button.Action?.Invoke();
                            }));
                        }
                        else
                        {
                            button.Action?.Invoke();
                        }
                        Invalidate();
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }

                // Bottom-strip free upsell: the "Free limit · Read more" link OR the
                // amber FREE chip itself. The chip is always the click target so the
                // upsell still works when the secondary text is dropped under tight
                // width (Task: chip alone carries the upsell). Same SettingChanged
                // channel the expanded app-action buttons use.
                if ((!_freeReadMoreHitRect.IsEmpty && _freeReadMoreHitRect.Contains(clickPos)) ||
                    (!_freeChipHitRect.IsEmpty && _freeChipHitRect.Contains(clickPos)))
                {
                    SettingChanged?.Invoke("ShowFreeUpsell", true);
                    m.Result = IntPtr.Zero;
                    return;
                }


                m.Result = IntPtr.Zero;
                return;
            }
            else if (m.Msg == WM_LBUTTONUP)
            {
                if (_scrollbarDragging)
                {
                    _scrollbarDragging = false;
                    Capture = false;
                    Invalidate();
                    m.Result = IntPtr.Zero;
                    return;
                }

                if (_isDragging)
                {
                    _isDragging = false;
                    Capture = false;
                    _draggingSlider = null;
                    if (_engineSettingsDirty)
                    {
                        SaveAppSettings();
                        _engineSettingsDirty = false;
                    }
                    Invalidate();
                }
                m.Result = IntPtr.Zero;
                return;
            }
            else if (m.Msg == WM_MOUSEWHEEL)
            {
                if (_isExpanded && IsExpandedScrollNeeded())
                {
                    int wheelDelta = unchecked((short)((m.WParam.ToInt64() >> 16) & 0xFFFF));
                    ScrollExpandedContent(wheelDelta < 0 ? ExpandedScrollStep : -ExpandedScrollStep);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            else if (m.Msg == WM_NCHITTEST)
            {
                Point screenPoint = GetSignedPointFromLParam(m.LParam);
                Point clientPoint = PointToClient(screenPoint);
                Point hitTestPoint = GetToolbarHitTestPoint(clientPoint);

                foreach (var button in _buttons)
                {
                    if (button.Bounds.Contains(hitTestPoint))
                    {
                        m.Result = (IntPtr)HTCLIENT;
                        return;
                    }
                }

                // Make the bottom-strip free/connection cluster live in collapsed
                // mode too: the Read-more link needs to be clickable, and the
                // bars/chip/link need mouse-move to drive their hover tooltips.
                // (WM_MOUSEMOVE only fires over HTCLIENT regions.)
                if ((!_freeReadMoreHitRect.IsEmpty && _freeReadMoreHitRect.Contains(hitTestPoint)) ||
                    (!_freeChipHitRect.IsEmpty && _freeChipHitRect.Contains(hitTestPoint)) ||
                    _dotHitRect.Contains(hitTestPoint) ||
                    (!_signalBarsHitRect.IsEmpty && _signalBarsHitRect.Contains(hitTestPoint)))
                {
                    m.Result = (IntPtr)HTCLIENT;
                    return;
                }

                if (_isExpanded && ClientRectangle.Contains(clientPoint))
                {
                    m.Result = (IntPtr)HTCLIENT;
                    return;
                }

                m.Result = (IntPtr)HTTRANSPARENT;
                return;
            }

            base.WndProc(ref m);
        }

        private static Point GetSignedPointFromLParam(IntPtr lParam)
        {
            long raw = lParam.ToInt64();
            int x = unchecked((short)(raw & 0xFFFF));
            int y = unchecked((short)((raw >> 16) & 0xFFFF));
            return new Point(x, y);
        }

        private Rectangle GetExpandedScrollbarTrackRect()
        {
            if (!IsExpandedScrollNeeded())
                return Rectangle.Empty;

            int height = GetExpandedViewportHeight() - TabHeight - 16;
            return height <= 0 ? Rectangle.Empty : new Rectangle(
                ContentWidth - ExpandedScrollbarRightPad - ExpandedScrollbarWidth, TabHeight + 8,
                ExpandedScrollbarWidth, height);
        }

        private Rectangle GetExpandedScrollbarThumbRect()
        {
            var track = GetExpandedScrollbarTrackRect();
            if (track == Rectangle.Empty)
                return Rectangle.Empty;

            int contentHeight = Math.Max(1, GetExpandedContentHeight() - TabHeight);
            int viewportHeight = Math.Max(1, GetExpandedViewportHeight() - TabHeight);
            int maxOffset = GetMaxExpandedScrollOffset();
            int thumbHeight = Math.Max(28, (int)Math.Round(track.Height * (viewportHeight / (double)contentHeight)));
            thumbHeight = Math.Min(track.Height, thumbHeight);
            int travel = Math.Max(0, track.Height - thumbHeight);
            int thumbY = track.Y + (maxOffset <= 0 ? 0 : (int)Math.Round(travel * (_expandedScrollOffset / (double)maxOffset)));

            return new Rectangle(track.X, thumbY, track.Width, thumbHeight);
        }

        private bool HandleExpandedScrollbarMouseDown(Point hitTestPoint)
        {
            if (!IsExpandedScrollNeeded())
                return false;

            var track = GetExpandedScrollbarTrackRect();
            if (track == Rectangle.Empty || !track.Contains(hitTestPoint))
                return false;

            var thumb = GetExpandedScrollbarThumbRect();
            if (thumb.Contains(hitTestPoint))
            {
                _scrollbarDragging = true;
                _scrollbarDragStartY = hitTestPoint.Y;
                _scrollbarDragStartOffset = _expandedScrollOffset;
                Capture = true;
            }
            else
            {
                int direction = hitTestPoint.Y < thumb.Y ? -1 : 1;
                ScrollExpandedContent(direction * Math.Max(ExpandedScrollStep, GetExpandedViewportHeight() - 60));
            }

            return true;
        }

        private void UpdateExpandedScrollFromScrollbarDrag(int currentY)
        {
            var track = GetExpandedScrollbarTrackRect();
            var thumb = GetExpandedScrollbarThumbRect();
            if (track == Rectangle.Empty || thumb == Rectangle.Empty)
            {
                _scrollbarDragging = false;
                Capture = false;
                return;
            }

            int maxOffset = GetMaxExpandedScrollOffset();
            int travel = Math.Max(1, track.Height - thumb.Height);
            int deltaY = currentY - _scrollbarDragStartY;
            int newOffset = _scrollbarDragStartOffset + (int)Math.Round(deltaY * (maxOffset / (double)travel));
            _expandedScrollOffset = Math.Clamp(newOffset, 0, maxOffset);
            Invalidate();
        }


        private void UpdateHoverTooltip(ToolbarButton? button, Point mousePos)
        {
            string? text = _hoveredAppAction switch
            {
                "Analysis" or "Overlay" or "Auto Move" or "App" when ContentWidth < 320 => _hoveredAppAction,
                "Title" => Text,
                "AutoPromote" => "Select the engine's promotion piece when the menu is recognized",
                "SpecMode" => "Conservative: 1 branch. Balanced: 2 branches. Aggressive: 3 branches.",
                "Engine" => GetEngineIndicatorLabel().label,
                "autoKey" => "Set Semi Auto move key",
                "autoPointer" => "Travel time applies to each leg of the move",
                "autoDelay" => "Full Auto only: extra wait based on Coach complexity, within the easy and complex limits",
                _ when button?.SettingKey == "Settings" => _isExpanded ? "Collapse settings" : "Settings",
                _ when _coachModeEnabled && button?.SettingKey == "Markers" =>
                    "Move markers are off while Coach mode is active",
                _ when button?.Type == ButtonType.Dropdown => (_statusInEngine ? StatusMessage + "\n" : "") +
                    "Select engine: " + GetEngineIndicatorLabel().label,
                _ => button?.Tooltip
            };
            if (string.IsNullOrWhiteSpace(text))
            {
                _buttonToolTip.Hide(this);
                _visibleTooltipText = "";
                return;
            }

            if (_visibleTooltipText == text)
                return;

            _buttonToolTip.Hide(this);
            _buttonToolTip.Show(text, this, mousePos.X + 12, mousePos.Y + 22, 4000);
            _visibleTooltipText = text;
        }

        // Explains the vision/server connection dot, anchored just below it.
        // Reuses the shared tooltip; idempotent so it can be called every move.
        private void ShowDotTooltip()
        {
            const string text =
                "Server connection status — used only for the cloud AI model.\n\n" +
                "Green = connected  ·  Amber = connecting  ·  Red = offline.\n\n" +
                "Local engines run entirely on your PC, so they keep working\n" +
                "even when this is red. It only reflects the AI model link.";
            if (_visibleTooltipText == text)
                return;

            _buttonToolTip.Hide(this);
            int x = _dotHitRect.Left + _dockedContentOffsetX;
            int y = _dotHitRect.Bottom + 6;
            _buttonToolTip.Show(text, this, x, y, 8000);
            _visibleTooltipText = text;
        }

        // Exact upsell copy for the amber FREE chip (ordinary Free user).
        private const string FreeChipTooltip =
            "Free Edition · ~15 moves, then a brief cooldown · Upgrade for unlimited moves + the human engine.";

        // Chip tooltip: for an ordinary Free user it's the upsell copy above; when
        // the license is INACTIVE it leads with the reason so hovering the chip
        // explains why the app dropped to Free.
        private static string GetFreeChipTooltip()
        {
            string lead = LicenseStatusInfo.WatermarkLead(LicenseStatusInfo.Reason);
            if (string.IsNullOrEmpty(lead))
                return FreeChipTooltip;
            return $"{lead}. Running with Free Edition limits. Renew or contact support to restore full access.";
        }
        private const string FreeReadMoreTooltip =
            "You've hit the Free Edition limit. Click to learn what Upgrade unlocks.";

        // Connection-quality explainer for the signal bars. Reflects link health
        // only — never the free cap — so the text never mentions free.
        private string GetSignalBarsTooltip()
        {
            string strength = _signalBars switch
            {
                5 => "Excellent",
                4 => "Very good",
                3 => "Good",
                2 => "Fair",
                1 => "Weak",
                0 => "Very poor",
                _ => "Measuring"
            };
            string latency = _lastLatencyMs > 0 ? $"~{_lastLatencyMs} ms round-trip" : "no sample yet";
            string rate = _currentFps > 0 ? $"\nVision updates: {_currentFps:F1}/s" : "";
            return
                $"Server connection quality: {strength} ({latency}).{rate}\n\n" +
                "Reflects the round-trip to the cloud server for board\n" +
                "detection and the AI engine. Local engines are unaffected.";
        }

        // Shared tooltip channel for the bottom-strip free/connection cluster,
        // anchored just below the mouse. Idempotent, like the other tooltips.
        private void ShowSimpleTooltip(string text)
        {
            if (string.IsNullOrEmpty(text) || _visibleTooltipText == text)
                return;

            _buttonToolTip.Hide(this);
            _buttonToolTip.Show(text, this, _lastMousePos.X + 12, _lastMousePos.Y + 22, 8000);
            _visibleTooltipText = text;
        }

        private void UpdateSliderValue(string slider, int mouseX)
        {
            var row = PanelRows().FirstOrDefault(r => r.Key == slider);
            if (!row.Enabled || row.Kind != SettingKind.Slider) return;
            var track = SliderTrack(row);
            float position = Math.Clamp((mouseX - track.Left) / (float)track.Width, 0, 1);
            if (UpdateDisplaySlider(row, position)) return;
            if (PlaySlider(row, position)) return;
            foreach (var spec in TimingSliders)
            {
                if (slider != spec.Label) continue;
                int value = spec.Min + (int)Math.Round(position * (spec.Max - spec.Min) / spec.Step) * spec.Step;
                var timing = spec.Row switch
                {
                    3 => _autoTiming with { TravelMs = value },
                    5 => _autoTiming with { EasyMs = Math.Min(value, _autoTiming.ComplexMs) },
                    6 => _autoTiming with { ComplexMs = Math.Max(value, _autoTiming.EasyMs) },
                    _ => _autoTiming with { VariationMs = value }
                };
                if (timing != _autoTiming)
                {
                    _autoTiming = timing;
                    _engineSettingsDirty = true;
                    SettingChanged?.Invoke("AutoMoveTiming", _autoTiming);
                }
                return;
            }

            switch (slider)
            {
                case "MaxDepth":
                    int oldMax = _maxDepth;
                    bool oldInfinite = _infiniteAnalysis;
                    int depthSliderMax = GetDepthSliderMaximum();
                    int sliderValue = (int)Math.Round(position * depthSliderMax, MidpointRounding.AwayFromZero);
                    _infiniteAnalysis = BuildLimits.AllowInfiniteAnalysis && sliderValue >= InfiniteDepthSliderValue;
                    _maxDepth = _infiniteAnalysis ? BuildLimits.MaxDepth : BuildLimits.ClampDepth(sliderValue);
                    _initialDepth = GetEffectiveInitialDepth();
                    if (oldMax != _maxDepth || oldInfinite != _infiniteAnalysis)
                    {
                        _engineSettingsDirty = true;
                        SettingChanged?.Invoke("InitialDepth", GetEffectiveInitialDepth());
                        SettingChanged?.Invoke("MaxDepth", _maxDepth);
                        SettingChanged?.Invoke("InfiniteAnalysis", _infiniteAnalysis);
                    }
                    break;

                case "Threads":
                    int oldThreads = _engineThreads;
                    _engineThreads = BuildLimits.ClampThreads((int)Math.Round(1 + position * (BuildLimits.MaxThreads - 1), MidpointRounding.AwayFromZero));
                    if (oldThreads != _engineThreads)
                    {
                        _engineSettingsDirty = true;
                        SettingChanged?.Invoke("EngineThreads", _engineThreads);
                    }
                    break;

                case "Arrows":
                    if (_coachModeEnabled)
                    {
                        return;
                    }

                    int oldArrows = _arrowCount;
                    _arrowCount = BuildLimits.ClampLines(BuildLimits.MaxLines <= 1
                        ? 1
                        : (int)Math.Round(1 + position * (BuildLimits.MaxLines - 1), MidpointRounding.AwayFromZero));
                    if (oldArrows != _arrowCount)
                    {
                        _engineSettingsDirty = true;
                        SettingChanged?.Invoke("ArrowCount", _arrowCount);
                    }
                    break;

                case "CoachLevel":
                    if (!_coachModeEnabled)
                    {
                        return;
                    }

                    int oldCoachLevel = _coachLevel;
                    _coachLevel = (int)Math.Round(1 + position * 9, MidpointRounding.AwayFromZero);
                    _coachLevel = Math.Clamp(_coachLevel, 1, 10);
                    if (oldCoachLevel != _coachLevel)
                    {
                        _engineSettingsDirty = true;
                        SettingChanged?.Invoke("CoachLevel", _coachLevel);
                    }
                    break;

                case "CoachMarks":
                    if (!_coachModeEnabled)
                    {
                        return;
                    }

                    int oldCoachMarks = _coachMarkCount;
                    _coachMarkCount = (int)Math.Round(1 + position * 2, MidpointRounding.AwayFromZero);
                    _coachMarkCount = Math.Clamp(_coachMarkCount, 1, 3);
                    if (oldCoachMarks != _coachMarkCount)
                    {
                        _engineSettingsDirty = true;
                        SettingChanged?.Invoke("CoachMarkCount", _coachMarkCount);
                    }
                    break;

                case "Hash":
                    int oldHash = _hashSize;
                    int levels = (int)Math.Log2(BuildLimits.MaxHashMb / 32);
                    _hashSize = ClampHashSize(32 << (int)Math.Round(position * levels));

                    if (oldHash != _hashSize)
                    {
                        _engineSettingsDirty = true;
                        SettingChanged?.Invoke("HashSize", _hashSize);
                    }
                    break;

                case "MaxElo":
                    int oldElo = _maxEloRating;
                    _maxEloRating = (int)Math.Round(800 + position * 2200, MidpointRounding.AwayFromZero); // 800-3000 range
                    _maxEloRating = (_maxEloRating / 50) * 50; // Round to nearest 50
                    if (oldElo != _maxEloRating)
                    {
                        _engineSettingsDirty = true;
                        SettingChanged?.Invoke("MaxEloRating", _maxEloRating);
                    }
                    break;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            if (_backgroundBrush == null || _borderPen == null)
            {
                e.Graphics.Clear(StripBack);
                return;
            }

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(_uiScale, _uiScale);

            var rect = GetLogicalClientRectangle();

            // Draw background. Two looks:
            //   - Docked to window: flat top edge + rounded bottom corners
            //     (tab shape) so the toolbar reads as merged with the window.
            //   - Floating (fallback / board-anchored): rounded all four
            //     corners as before.
            if (_isDockedToWindow)
            {
                // The form is wider than the visible toolbar by tcr on each
                // side. Pass the INSET rect to GetTabRectangle - the path's
                // wings will then extend OUT into the overflow zones to
                // bridge into the window's top edge.
                int tcr = _dockedContentOffsetX;
                var visualRect = new Rectangle(
                    rect.X + tcr, rect.Y,
                    rect.Width - tcr * 2, rect.Height);
                using (var path = GetTabRectangle(visualRect, 8, tcr))
                {
                    g.FillPath(_backgroundBrush, path);
                }
            }
            else
            {
                using (var path = GetRoundedRectangle(new Rectangle(0, 0, rect.Width - 1, rect.Height - 1), 8))
                {
                    g.FillPath(_backgroundBrush, path);
                    g.DrawPath(_borderPen, path);
                }
            }

            // Draw expanded content first so the bottom toolbar row always stays on top.
            if (_isExpanded)
            {
                var contentState = g.Save();
                g.TranslateTransform(_dockedContentOffsetX, 0);
                DrawSettingsPanel(g);
                g.Restore(contentState);
            }

            // When docked, the form is wider than its visible area to make
            // room for concave corner overflow. Translate the graphics so
            // all subsequent drawing happens within the visible area, then
            // restore. Hit-testing handles the same shift in WndProc by
            // subtracting _dockedContentOffsetX from mouse coordinates.
            using var savedTransform = g.Transform;
            if (_dockedContentOffsetX != 0)
            {
                g.TranslateTransform(_dockedContentOffsetX, 0);
            }
            try
            {
                DrawStrip(g, new Rectangle(0, 0, ContentWidth, rect.Height));
            }
            finally
            {
                g.Transform = savedTransform;
            }
        }


        private const int ClusterGapPx = 10;          // gap between cluster items (logical)
        private const int SignalBarsContentWidth = 23; // 5 bars * 3 + 4 gaps * 2 (logical)

        // The amber chip label. Ordinarily "FREE"; when the license is INACTIVE
        // (suspended/expired/revoked/unknown) it names the reason ("SUSPENDED" /
        // "EXPIRED" / "REVOKED" / "INACTIVE") so the user can tell why this is Free.
        // Only meaningful for a Free session; the chip is drawn only when
        // _isFreeLimited, so the reason is correctly gated at the draw site.
        private static string GetFreeChipLabel() =>
            LicenseStatusInfo.ChipLabel(LicenseStatusInfo.Reason);

        // The amber chip's drawn width (logical units) at the current DPI. The label can
        // be "FREE" or a (wider) inactive-reason word, so measure the CURRENT label
        // with the real font; the reservation then matches the draw exactly.
        private int MeasureFreeChipWidth(Graphics g)
        {
            SizeF chipTextSize = g.MeasureString(GetFreeChipLabel(), _freeChipFont);
            int chipPadX = 7;
            return (int)Math.Ceiling(chipTextSize.Width) + chipPadX * 2;
        }

        // The server-driven secondary cluster text (logical width via the real
        // link font). Empty when there's nothing to say. Priority of meaning:
        //   - in cooldown      -> "resets in M:SS"   (the live countdown)
        //   - serving + count  -> "N moves left"
        //   - serving + reason -> "Free limit · Read more" (rate_capped/busy upsell)
        // This is the element that DROPS first when horizontal space is tight; the
        // FREE chip stays and carries the upsell click target.
        private string GetFreeSecondaryText()
        {
            if (!_isFreeLimited)
                return "";

            int cooldown = FreeTierServerState.CooldownRemainingSeconds;
            if (cooldown > 0)
                return $"resets in {FreeTierServerState.FormatCooldown(cooldown)}";

            if (_freeMovesRemaining > 0)
                return _freeMovesRemaining == 1
                    ? "1 move left"
                    : $"{_freeMovesRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture)} moves left";

            if (!string.IsNullOrEmpty(_freeReason))
                return "Free limit · Read more";

            return "";
        }

        private int MeasureFreeSecondaryWidth(Graphics g, string text)
        {
            if (string.IsNullOrEmpty(text))
                return 0;
            return (int)Math.Ceiling(g.MeasureString(text, _freeLinkFont).Width) + 4;
        }

        private int MeasureActiveFreeClusterWidth(Graphics g)
        {
            int gap = ClusterGapPx;
            int width = SignalBarsContentWidth;
            if (_isFreeLimited)
                width += gap + MeasureFreeChipWidth(g);
            int secondaryW = MeasureFreeSecondaryWidth(g, GetFreeSecondaryText());
            if (secondaryW > 0)
                width += gap + secondaryW;
            return width;
        }

        private void DrawFreeConnectionCluster(Graphics g, int stripTop, int stripHeight, int rightEdge, int engineNeededRight)
        {
            int cursorX = rightEdge;
            int midY = stripTop + stripHeight / 2;
            int gap = ClusterGapPx;

            // ---- Signal bars (rightmost, shown for everyone) ----
            int barCount = 5;
            int barWidth = 3;
            int barGap = 2;
            int barsWidth = barCount * barWidth + (barCount - 1) * barGap;
            int barsRight = cursorX;
            int barsLeft = barsRight - barsWidth;
            int maxBarHeight = Math.Min(14, stripHeight - 6);
            int minBarHeight = Math.Max(3, maxBarHeight / 4);
            int barsBottom = midY + maxBarHeight / 2;

            Color activeColor = SignalBarColor(_signalBars);
            using (var activeBrush = new SolidBrush(activeColor))
            using (var dimBrush = new SolidBrush(Color.FromArgb(70, 150, 150, 155)))
            {
                for (int i = 0; i < barCount; i++)
                {
                    int h = minBarHeight + (int)Math.Round((maxBarHeight - minBarHeight) * (i / (double)(barCount - 1)));
                    int x = barsLeft + i * (barWidth + barGap);
                    var barRect = new Rectangle(x, barsBottom - h, barWidth, h);
                    bool lit = _signalBars > 0 && i < _signalBars;
                    g.FillRectangle(lit ? activeBrush : dimBrush, barRect);
                }
            }
            // Hover region over the bars reuses the dot tooltip channel via its own
            // hit rect (handled in WndProc) — inflate for an easy target.
            _signalBarsHitRect = Rectangle.Inflate(
                new Rectangle(barsLeft, barsBottom - maxBarHeight, barsWidth, maxBarHeight),
                5, 4);
            cursorX = barsLeft - gap;

            // ---- Amber chip (Free / free-tagged session only) ----
            // "FREE" normally; the inactive-license reason word otherwise.
            if (_isFreeLimited)
            {
                string chipText = GetFreeChipLabel();
                int chipW = MeasureFreeChipWidth(g);
                int chipH = Math.Min(16, stripHeight - 6);
                int chipRight = cursorX;
                int chipLeft = chipRight - chipW;
                var chipRect = new Rectangle(chipLeft, midY - chipH / 2, chipW, chipH);

                Color amberFill = Color.FromArgb(46, 244, 166, 78);   // soft amber wash
                Color amberEdge = Color.FromArgb(170, 244, 166, 78);
                Color amberText = Color.FromArgb(245, 198, 120);
                using (var path = GetRoundedRectangle(chipRect, 4))
                using (var fill = new SolidBrush(amberFill))
                using (var edge = new Pen(amberEdge, 1f))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(edge, path);
                }
                using (var chipBrush = new SolidBrush(amberText))
                using (var chipFmt = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                    FormatFlags = StringFormatFlags.NoWrap
                })
                {
                    g.DrawString(chipText, _freeChipFont, chipBrush, chipRect, chipFmt);
                }
                _freeChipHitRect = Rectangle.Inflate(chipRect, 3, 3);
                cursorX = chipLeft - gap;
            }
            else
            {
                _freeChipHitRect = Rectangle.Empty;
            }

            // ---- Server-driven secondary text (drops first when space is tight) ----
            string secondaryText = GetFreeSecondaryText();
            int secondaryW = MeasureFreeSecondaryWidth(g, secondaryText);
            // Only draw it if it fits without intruding on the engine label's needed
            // extent. When it doesn't fit we silently drop it (chip still upsells).
            bool fitsSecondary = secondaryW > 0 && (cursorX - secondaryW) >= engineNeededRight;
            if (fitsSecondary)
            {
                int linkRight = cursorX;
                int linkLeft = linkRight - secondaryW;
                var linkRect = new Rectangle(linkLeft, stripTop, secondaryW, stripHeight);

                // Quiet by default, brighter + underlined on hover.
                Color linkColor = _hoveredFreeReadMore
                    ? Color.FromArgb(150, 196, 255)
                    : Color.FromArgb(120, 150, 190);
                using (var linkBrush = new SolidBrush(linkColor))
                using (var linkFmt = new StringFormat
                {
                    Alignment = StringAlignment.Near,
                    LineAlignment = StringAlignment.Center,
                    FormatFlags = StringFormatFlags.NoWrap
                })
                {
                    g.DrawString(secondaryText, _freeLinkFont, linkBrush, linkRect, linkFmt);
                    if (_hoveredFreeReadMore)
                    {
                        SizeF measured = g.MeasureString(secondaryText, _freeLinkFont);
                        int underlineY = midY + (int)Math.Ceiling(measured.Height / 2) - 1;
                        using var underline = new Pen(linkColor, 1f);
                        g.DrawLine(underline, linkLeft, underlineY, linkLeft + (int)measured.Width, underlineY);
                    }
                }
                // The "Read more" hover/click target only applies when there is an
                // upsell reason; the countdown / moves text is informational.
                _freeReadMoreHitRect = string.IsNullOrEmpty(_freeReason)
                    ? Rectangle.Empty
                    : Rectangle.Inflate(linkRect, 4, 2);
                cursorX = linkLeft - gap;
            }
            else
            {
                _freeReadMoreHitRect = Rectangle.Empty;
            }
        }

        // 0..4 (or -1 = unknown) signal level -> bar colour. Green when strong,
        // amber mid, red weak; dim grey when we have no measurement yet.
        private static Color SignalBarColor(int bars)
        {
            return bars switch
            {
                >= 4 => Color.FromArgb(108, 222, 186),    // strong (matches connected dot)
                3 => Color.FromArgb(240, 200, 90),       // good
                2 => Color.FromArgb(255, 142, 66),       // fair
                1 => Color.FromArgb(250, 108, 64),       // weak
                0 => Color.FromArgb(235, 82, 82),        // none / very poor
                _ => Color.FromArgb(120, 150, 150, 155)  // unknown (dim)
            };
        }

        // Current engine label + colour for the toolbar indicator: amber when
        // nothing is selected, blue for a server engine, green for a local one.
        private (string label, Color color) GetEngineIndicatorLabel()
        {
            var cur = _engineManager?.CurrentEngine;
            if (cur == null)
                return ("Select engine", Color.FromArgb(255, 190, 96));
            bool remote = cur.Source == EngineSource.Remote;
            var name = cur.DisplayName;
            if (remote && name.EndsWith(" (server)", StringComparison.OrdinalIgnoreCase))
                name = name[..^9];
            return remote ? (name + "  \u00b7 Server", Color.FromArgb(132, 196, 255))
                          : (name + "  \u00b7 Local", StripMint);
        }

        private Color GetVisionConnectionColor()
        {
            return _visionConnectionState switch
            {
                BoardVisionConnectionState.Connected => Color.FromArgb(108, 222, 186),
                BoardVisionConnectionState.Connecting => Color.FromArgb(255, 205, 72),
                BoardVisionConnectionState.HttpFallback => Color.FromArgb(92, 164, 255),
                BoardVisionConnectionState.Cooldown => Color.FromArgb(255, 142, 66),
                _ => Color.FromArgb(235, 82, 82)
            };
        }

        // The user-facing metric in the bottom strip is the server round-trip
        // latency (gaming-style ping), colored by the same tier as the signal
        // bars. FPS moved to the debug HUD - a capture/upload rate means little
        // to users, while "how fast do my arrows come back" is exactly this ms.
        private string PingText() => _lastLatencyMs > 0 ? $"{_lastLatencyMs} ms" : "-- ms";

        private string BuildMetricsText()
        {
            if (!_toolbarNetworkStatsEnabled) return "";
            string ping = PingText();

            string transport = string.IsNullOrWhiteSpace(_networkMetrics.Transport)
                ? "none"
                : _networkMetrics.Transport;
            return $"{ping}    {transport}    {_networkMetrics.KilobytesPerSecond:F2} KB/s    avg {_networkMetrics.AveragePacketKilobytes:F2} KB";
        }

        private Graphics CreateMeasureGraphics(out Bitmap bmp)
        {
            int dpi = 96;
            try { dpi = Math.Max(96, DeviceDpi); } catch { }
            bmp = new Bitmap(1, 1);
            bmp.SetResolution(dpi, dpi);
            var g = Graphics.FromImage(bmp);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            return g;
        }



        private void DrawExpandedScrollbar(Graphics g)
        {
            if (!IsExpandedScrollNeeded())
                return;

            var track = GetExpandedScrollbarTrackRect();
            var thumb = GetExpandedScrollbarThumbRect();
            if (track == Rectangle.Empty || thumb == Rectangle.Empty)
                return;

            using var trackBrush = new SolidBrush(Color.FromArgb(45, 255, 255, 255));
            using var thumbBrush = new SolidBrush(_scrollbarDragging
                ? Color.FromArgb(190, 220, 220, 220)
                : Color.FromArgb(145, 190, 190, 190));

            using (var path = GetRoundedRectangle(track, 4))
            {
                g.FillPath(trackBrush, path);
            }

            using (var path = GetRoundedRectangle(thumb, 4))
            {
                g.FillPath(thumbBrush, path);
            }
        }


        private void ShowEngineDropdownMenu(Rectangle dropdownBounds)
        {
            if (_engineManager == null) return;
            if ((DateTime.UtcNow - _engineDropdownClosedAtUtc).TotalMilliseconds < 250)
                return;

            if (_engineDropdownMenu != null)
            {
                if (_engineDropdownMenu.IsDisposed)
                {
                    _engineDropdownMenu = null;
                }
                else if (_engineDropdownMenu.Visible)
                {
                    _engineDropdownMenu.Close();
                    return;
                }
                else
                {
                    _engineDropdownMenu = null;
                }
            }

            var contextMenu = CreateEngineMenu(_engineManager);
            _engineDropdownMenu = contextMenu;
            contextMenu.Opening += (s, e) =>
            {
                SettingChanged?.Invoke("SoftObstructingUiActive", true);
                Invalidate();
            };
            contextMenu.Closed += (s, e) =>
            {
                _engineDropdownClosedAtUtc = DateTime.UtcNow;
                SettingChanged?.Invoke("SoftObstructingUiActive", false);
                if (ReferenceEquals(_engineDropdownMenu, contextMenu)) _engineDropdownMenu = null;
                // Let ToolStrip finish closing its native menu handle before disposal.
                if (IsHandleCreated && !Disposing && !IsDisposed)
                {
                    Invalidate();
                    BeginInvoke(new Action(contextMenu.Dispose));
                }
            };
            contextMenu.Show(PointToScreen(ScaleToDevice(dropdownBounds.Location)));
        }

        private ContextMenuStrip CreateEngineMenu(EngineManager manager)
        {
            var contextMenu = new ContextMenuStrip
            {
                BackColor = StripBack, ForeColor = PanelText, ShowImageMargin = false,
                Renderer = new EngineMenuRenderer(), Font = _labelFont
            };

            var localEngines = manager.LocalEngines.ToList();
            var remoteEngines = manager.RemoteEngines.ToList();
            string? currentKey = manager.CurrentEngine?.Key;

            ToolStripMenuItem Dark(string text) => new(text)
            {
                BackColor = StripBack, ForeColor = PanelText,
                Padding = new Padding(6, 6, 10, 6)
            };

            void AddCategoryHeader(string text)
            {
                var header = Dark(text);
                header.Enabled = false;
                header.ForeColor = PanelMuted;
                header.Font = _metricsFont;
                contextMenu.Items.Add(header);
            }

            void SelectEngine(EngineInfo engine)
            {
                _selectedEngineName = engine.DisplayName;
                manager.SetCurrentEngine(engine);
                if (_isExpanded) ResizeToolbarForCurrentDpi();
                SettingChanged?.Invoke("EngineChanged", engine.ExecutablePath);
                Invalidate();
            }

            void StyleCurrent(ToolStripMenuItem item, bool isCurrent)
            {
                if (isCurrent)
                {
                    item.Text = "●  " + item.Text;
                    item.ForeColor = StripMint;
                    item.Font = _buttonFont;
                }
                else
                {
                    item.Text = "     " + item.Text;                   // align under the ● marker
                }
            }

            // Local engine: its own submenu carries the per-engine options
            // (select / rename / remove) - no separate management menu.
            void AddLocalEngine(EngineInfo engine)
            {
                var item = Dark(engine.DisplayName);
                StyleCurrent(item, engine.Key == currentKey);

                var use = Dark(engine.Key == currentKey ? "Use this engine (current)" : "Use this engine");
                use.Click += (s, e) => SelectEngine(engine);
                var rename = Dark("Rename…");
                rename.Click += (s, e) => RenameEngine(engine);
                var remove = Dark("Remove from list");
                remove.Click += (s, e) => { manager.RemoveEngine(engine); Invalidate(); };

                item.DropDown.Renderer = contextMenu.Renderer;
                item.DropDown.BackColor = StripBack;
                item.DropDownItems.Add(use);
                item.DropDownItems.Add(new ToolStripSeparator());
                item.DropDownItems.Add(rename);
                item.DropDownItems.Add(remove);
                contextMenu.Items.Add(item);
            }

            // Remote engine: read-only, server-defined. One-click select only -
            // no rename/remove.
            void AddRemoteEngine(EngineInfo engine)
            {
                var item = Dark(engine.DisplayName);
                StyleCurrent(item, engine.Key == currentKey);
                item.Click += (s, e) => SelectEngine(engine);
                contextMenu.Items.Add(item);
            }

            if (localEngines.Count > 0)
            {
                AddCategoryHeader("Local engines");
                foreach (var engine in localEngines)
                    AddLocalEngine(engine);
            }

            if (remoteEngines.Count > 0)
            {
                if (localEngines.Count > 0)
                    contextMenu.Items.Add(new ToolStripSeparator());
                AddCategoryHeader("Server engines");
                foreach (var engine in remoteEngines)
                    AddRemoteEngine(engine);
            }

            contextMenu.Items.Add(new ToolStripSeparator());

            // List-level actions.
            var installItem = Dark("Install engine…");
            installItem.Click += (s, e) => BrowseForEngine();
            contextMenu.Items.Add(installItem);

            var resetItem = Dark("Reset / restore all local engines");
            resetItem.Click += (s, e) => { manager.ResetEngines(); Invalidate(); };
            contextMenu.Items.Add(resetItem);
            return contextMenu;
        }

        private void RenameEngine(EngineInfo engine)
        {
            if (_engineManager == null || engine == null)
                return;

            // Modal dialog overlaps the board / steals focus - pause detection.
            SettingChanged?.Invoke("ObstructingUiActive", true);
            try
            {
                string? nickname = PromptForText(
                    "Rename engine",
                    $"Nickname for \"{engine.Name}\" (blank to clear):",
                    engine.Nickname ?? "");
                if (nickname != null) // null = cancelled
                {
                    _engineManager.SetNickname(engine, nickname);
                    Invalidate();
                }
            }
            finally
            {
                SettingChanged?.Invoke("ObstructingUiActive", false);
            }
        }

        /// <summary>Minimal modal text prompt. Returns null if cancelled.</summary>
        private string? PromptForText(string title, string label, string initial)
        {
            using var form = new Form
            {
                Text = title,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterScreen,
                MinimizeBox = false,
                MaximizeBox = false,
                ClientSize = new Size(360, 120),
                BackColor = Color.FromArgb(40, 40, 42),
                ForeColor = Color.FromArgb(220, 220, 220),
                TopMost = true,
            };
            var lbl = new Label { Text = label, AutoSize = false, Bounds = new Rectangle(12, 12, 336, 20), ForeColor = Color.FromArgb(220, 220, 220) };
            var box = new TextBox { Text = initial, Bounds = new Rectangle(12, 38, 336, 24), BackColor = Color.FromArgb(28, 28, 30), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Bounds = new Rectangle(180, 78, 78, 28), FlatStyle = FlatStyle.Flat, ForeColor = Color.White };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(268, 78, 78, 28), FlatStyle = FlatStyle.Flat, ForeColor = Color.White };
            form.Controls.Add(lbl);
            form.Controls.Add(box);
            form.Controls.Add(ok);
            form.Controls.Add(cancel);
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            box.SelectAll();
            return form.ShowDialog() == DialogResult.OK ? box.Text.Trim() : null;
        }

        private void BrowseForEngine()
        {
            // Pause board detection while the file dialog (and any follow-up
            // error MessageBox) is up - these can overlap the chess board
            // and definitely steal focus / trigger the board repaints.
            SettingChanged?.Invoke("ObstructingUiActive", true);
            try
            {
                using (var openFileDialog = new OpenFileDialog())
                {
                    openFileDialog.Title = "Select UCI Chess Engine";
                    openFileDialog.Filter = "Executable Files (*.exe)|*.exe|All Files (*.*)|*.*";
                    openFileDialog.InitialDirectory = Path.Combine(AppContext.BaseDirectory, "engines");

                    if (openFileDialog.ShowDialog() == DialogResult.OK)
                    {
                        if (_engineManager != null && _engineManager.AddCustomEngine(openFileDialog.FileName))
                        {
                            // Engine added and selected
                            if (_engineManager.CurrentEngine != null)
                            {
                                _selectedEngineName = _engineManager.CurrentEngine.Name;
                                SettingChanged?.Invoke("EngineChanged", _engineManager.CurrentEngine.ExecutablePath);
                                Invalidate();
                            }
                        }
                        else
                        {
                            MessageBox.Show("Failed to add engine. Make sure it's a valid UCI engine.",
                                "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
            }
            finally
            {
                SettingChanged?.Invoke("ObstructingUiActive", false);
            }
        }


        private static readonly (int Row, string Label, int Min, int Max, int Step)[] TimingSliders =
        [
            (3, "Travel (ms)", 75, 350, 5),
            (5, "Easy (ms)", 0, 2000, 25),
            (6, "Complex (ms)", 0, 6000, 50),
            (7, "Variation (ms)", 0, 500, 5)
        ];


        private void EditArrowStyle() => EditOverlayStyle("ArrowStyle");

        private void EditOverlayStyle(string key)
        {
            SettingChanged?.Invoke("BindingCaptureActive", true);
            SettingChanged?.Invoke("SoftObstructingUiActive", true);
            try
            {
                using var editor = key switch
                {
                    "PixelStyle" => new ArrowStyleForm(PixelStyle, GetArrowCount()),
                    "EvalStyle" => new ArrowStyleForm(EvalStyle),
                    _ => new ArrowStyleForm(ArrowStyle, GetArrowCount())
                };
                if (editor.ShowDialog(this) != DialogResult.OK) return;
                object value;
                switch (key)
                {
                    case "PixelStyle" when PixelStyle!=editor.Pixels: value=PixelStyle=editor.Pixels; break;
                    case "EvalStyle" when EvalStyle!=editor.Evaluation: value=EvalStyle=editor.Evaluation; break;
                    case "ArrowStyle" when ArrowStyle!=editor.Result: value=ArrowStyle=editor.Result; break;
                    default: return;
                }
                if (!SaveAppSettings()) ShowTransientStatus("Overlay settings could not be saved", 4000);
                SettingChanged?.Invoke(key,value);
                Invalidate();
            }
            finally
            {
                SettingChanged?.Invoke("SoftObstructingUiActive", false);
                SettingChanged?.Invoke("BindingCaptureActive", false);
            }
        }

        private void OpenAutoMoveKeyBinding()
        {
            if (_autoMoveKeyCaptureOpen) return;
            _autoMoveKeyCaptureOpen = true;
            SettingChanged?.Invoke("AutoMoveEnabled", false);
            SettingChanged?.Invoke("BindingCaptureActive", true);
            SettingChanged?.Invoke("ObstructingUiActive", true);
            try
            {
                using var dialog = new MoveKeyBindingForm(_hotkeys);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _hotkeys.PlayAutoMove = dialog.Result;
                    SaveAppSettings();
                    SettingChanged?.Invoke("KeyBindingsChanged", _hotkeys.Clone());
                    Invalidate();
                }
            }
            finally
            {
                _autoMoveKeyCaptureOpen = false;
                SettingChanged?.Invoke("BindingCaptureActive", false);
                SettingChanged?.Invoke("ObstructingUiActive", false);
            }
        }


        private static GraphicsPath GetRoundedRectangle(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            path.StartFigure();
            path.AddArc(rect.X, rect.Y, radius * 2, radius * 2, 180, 90);
            path.AddLine(rect.X + radius, rect.Y, rect.Right - radius * 2, rect.Y);
            path.AddArc(rect.Right - radius * 2, rect.Y, radius * 2, radius * 2, 270, 90);
            path.AddLine(rect.Right, rect.Y + radius, rect.Right, rect.Bottom - radius * 2);
            path.AddArc(rect.Right - radius * 2, rect.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
            path.AddLine(rect.Right - radius * 2, rect.Bottom, rect.X + radius, rect.Bottom);
            path.AddArc(rect.X, rect.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>
        /// Returns a tab-shaped path with concave curves at the top corners
        /// that bridge OUTWARD into the window's top edge (matching the
        /// macOS Dynamic Island look). The path extends `topConcaveRadius`
        /// pixels outside the rect on each side at the top - those "wings"
        /// are the bridge to the window edge. Caller is responsible for
        /// making the form bounds wide enough to include the wings, OR
        /// using this path with the form's Region (which handles clipping
        /// to whatever shape we draw, including outside the visible rect).
        /// </summary>
        private GraphicsPath GetTabRectangle(Rectangle rect, int bottomRadius, int topConcaveRadius)
        {
            int tcr = Math.Min(topConcaveRadius, Math.Min(rect.Width / 4, rect.Height / 2));
            int br = Math.Min(bottomRadius, Math.Min(rect.Width / 2, rect.Height / 2));

            GraphicsPath path = new GraphicsPath();
            path.StartFigure();

            // Path goes clockwise. The "wings" at the top extend tcr pixels
            // outside the visual rect to bridge into the window's edge.
            //
            //   (X-tcr, Y) ?????????????????????? (Right+tcr, Y)
            //              ?                    ?     ? top edge (longer than rect)
            //               ?                  ?
            //                ? ? concave curves (bulge toward (X-tcr,Y) and (Right+tcr,Y))
            //               (X, Y+tcr)  (Right, Y+tcr)
            //                -                -
            //                - toolbar body   -
            //                -                -
            //                ?-(X+br, Bottom) (Right-br, Bottom)-?
            //                    (convex bottom corners)

            int leftOuter = rect.X - tcr;
            int rightOuter = rect.Right + tcr;

            // Top edge: from (leftOuter, Y) to (rightOuter, Y) - flush with
            // the window's top edge, longer than the rect by 2*tcr
            path.AddLine(leftOuter, rect.Y, rightOuter, rect.Y);

            // Top-right concave: from (rightOuter, Y) curving DOWN-LEFT to
            // (Right, Y+tcr). The concave bulge is toward (Right+tcr, Y) =
            // toward the upper-right corner of the wing area.
            path.AddBezier(
                rightOuter, rect.Y,
                rightOuter - tcr / 2, rect.Y,            // ctrl 1: along top edge toward inner
                rect.Right, rect.Y + tcr / 2,            // ctrl 2: along the right edge
                rect.Right, rect.Y + tcr);

            // Right edge
            path.AddLine(rect.Right, rect.Y + tcr, rect.Right, rect.Bottom - br);

            // Bottom-right convex
            path.AddArc(rect.Right - br * 2, rect.Bottom - br * 2, br * 2, br * 2, 0, 90);

            // Bottom edge
            path.AddLine(rect.Right - br, rect.Bottom, rect.X + br, rect.Bottom);

            // Bottom-left convex
            path.AddArc(rect.X, rect.Bottom - br * 2, br * 2, br * 2, 90, 90);

            // Left edge
            path.AddLine(rect.X, rect.Bottom - br, rect.X, rect.Y + tcr);

            // Top-left concave: from (X, Y+tcr) curving UP-LEFT to (leftOuter, Y).
            // Symmetric to top-right.
            path.AddBezier(
                rect.X, rect.Y + tcr,
                rect.X, rect.Y + tcr / 2,
                leftOuter + tcr / 2, rect.Y,
                leftOuter, rect.Y);

            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _engineDropdownMenu?.Dispose();
                _buttonToolTip?.Dispose();
                _updateTimer?.Stop();
                _updateTimer?.Dispose();
                _buttonFont?.Dispose();
                _labelFont?.Dispose();
                _metricsFont?.Dispose();
                _freeChipFont?.Dispose();
                _freeLinkFont?.Dispose();
                _backgroundBrush?.Dispose();
                _borderPen?.Dispose();
            }
            base.Dispose(disposing);
        }

        // Win32 constants
        const int GWL_EXSTYLE = -20;
        const int WS_EX_LAYERED = 0x80000;
        const int WS_EX_TRANSPARENT = 0x20;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern bool EndMenu();

        const int WS_EX_NOACTIVATE = 0x08000000;
        const int LWA_COLORKEY = 0x1;
        const int LWA_ALPHA = 0x2;

        [DllImport("user32.dll")] static extern IntPtr GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] static extern IntPtr SetWindowLong(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOMOVE = 0x0002;
        const uint SWP_NOACTIVATE = 0x0010;

        // Inner classes
        private class ToolbarButton
        {
            public string Text { get; set; } = "";
            public string Tooltip { get; set; } = "";
            public Rectangle Packed { get; set; }
            public int Gap { get; init; }
            public Rectangle NaturalBounds { get; private set; }
            private Rectangle _bounds;
            public Rectangle Bounds
            {
                get => _bounds;
                set
                {
                    if (NaturalBounds.IsEmpty) NaturalBounds = value;
                    _bounds = value;
                }
            }
            public Action? Action { get; set; }
            public ButtonType Type { get; set; } = ButtonType.Button;
            public bool IsActive { get; set; }
            public string? SettingKey { get; set; }
            public bool IsWhiteButton { get; set; } = false;
            public bool IsBlackButton { get; set; } = false;
            // SVG path data (Lucide format, 24x24 viewBox). When non-null,
            // the icon is drawn instead of Text. IconActivePaths is used when
            // the toggle is active and a different icon represents the
            // active state (e.g., chevron-up for the open menu vs hamburger
            // for the closed menu); falls back to IconPaths when null.
            public string[]? IconPaths { get; set; }
            public string[]? IconActivePaths { get; set; }
        }

        private enum ButtonType
        {
            Button,
            Toggle,
            Dropdown
        }
    }
}
