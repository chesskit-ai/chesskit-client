using ChessKit;
using static ChessKit.FenText;

partial class Program
{
    private static AutoMoveController? _autoMoveController;
    private static System.Windows.Forms.Timer? _autoMoveTimer;
    private static volatile bool _autoMoveCaptureBlocked;
    private static DateTime _lastCaptureFailureLogUtc = DateTime.MinValue;
    private static long _handledCaptureFailureGeneration;
    private static readonly AutoMoveBoardValidation _autoMoveBoardValidation = new();
    private static DateTime _lastAutoMoveSuggestionRefreshUtc = DateTime.MinValue;
    private static int _autoMoveSuggestionRefreshInFlight;

    private static void InitializeAutoMove()
    {
        _autoMoveController = new AutoMoveController(new WindowsAutoMoveInput(IsAutoMoveObservationCurrent, LogAutoMove), PredictNextAnalysisFen,
            (expected, observed) => TryFindLegalTurnPath(expected, GetBoardPosition(observed), GetSideToMove(expected) ?? 'w', 1) != null,
            LogAutoMove);
        _autoMoveController.SetMode(_settingsToolbar?.GetAutoMoveMode() ?? AutoMoveMode.FullAuto);
        _autoMoveController.MoveFailed += reason => _settingsToolbar?.ShowTransientStatus("Auto move: " + reason, 4500);
        _autoMoveController.SuggestionRejected += RefreshRejectedAutoMoveSuggestion;
        _autoMoveController.SetTiming(_settingsToolbar?.GetAutoMoveTiming() ?? new());
        _autoMoveController.AutoPromote = _settingsToolbar?.AutoPromote ?? true;
        _autoMoveController.PromotionRequested += reason => _settingsToolbar?.ShowTransientStatus(reason, 5500);
        _autoMoveController.EnabledChanged += (enabled, reason) =>
        {
            _hotkeyController?.SetAutoMoveKeyEnabled(enabled && _autoMoveController.Mode == AutoMoveMode.SemiAuto);
            if (_autoMoveTimer != null) _autoMoveTimer.Enabled = enabled;
            if (_settingsToolbar == null || _settingsToolbar.IsDisposed) return;
            _settingsToolbar?.SyncAutoMoveState(enabled);
            _settingsToolbar?.ShowTransientStatus(enabled
                ? (_autoMoveController.Mode == AutoMoveMode.FullAuto ? "Full Auto on: bottom side only" : "Semi Auto on")
                : $"Auto move stopped: {reason}", 4500);
        };
        _autoMoveTimer = new System.Windows.Forms.Timer { Interval = 25 };
        _autoMoveTimer.Tick += (_, _) =>
        {
            if (_autoMoveController?.Enabled != true) return;
            try
            {
                if (_uiShutdownExpected || !_continuousAnalysisEnabled || !_isTracking)
                    _autoMoveController.SetEnabled(false, "analysis stopped");
                else if (_autoMoveCaptureBlocked || ScreenCapture.IsCaptureUnavailable)
                    _autoMoveController.SetEnabled(false, "screen capture unavailable");
                else if (!_analysisBothEnabled)
                    _autoMoveController.SetEnabled(false, "analysis color changed");
                else if (WindowsAutoMoveInput.KeyDown(Keys.Escape))
                    _autoMoveController.SetEnabled(false, "Escape pressed");
                else
                {
                    AdvanceAutoMove(DateTime.UtcNow);
                }
            }
            catch (Exception ex)
            {
                _autoMoveController.SetEnabled(false, $"{ex.GetType().Name}: {ex.Message}");
            }
        };
        _overlay!.FormClosed += (_, _) =>
        {
            _autoMoveController?.SetEnabled(false, "app closing");
            _autoMoveTimer?.Dispose();
        };
    }

    private static void AdvanceAutoMove(DateTime now)
    {
        var controller = _autoMoveController;
        if (controller == null) return;
        if (controller.PendingObservation is { } pending)
        {
            // Once input starts, engine scheduling must not starve its second
            // click or confirmation timeout. Read board state only; the native
            // adapter still rechecks focus, geometry, FEN and capture before input.
            controller.Tick(GetPendingAutoMoveObservation(pending), now);
            return;
        }
        if (!Monitor.TryEnter(_analysisLock)) return;
        AutoMoveObservation? observation;
        try { observation = GetAutoMoveObservation(); }
        finally { Monitor.Exit(_analysisLock); }
        controller.Tick(observation, now);
    }

    private static AutoMoveObservation? GetPendingAutoMoveObservation(AutoMoveObservation pending)
    {
        if (_autoMoveCaptureBlocked || !_startupComplete || !_continuousAnalysisEnabled || !_isTracking ||
            _currentFenIsAnalysisBoard || IsActiveAnalysisBoardFen(_currentFEN) ||
            IsExternalBoardOutputSuspended() || _coachModeEnabled ||
            _settingsToolbar?.AutoMoveSettingsOpen == true)
            return null;

        string currentFen = _currentFEN;
        var box = _lastTrackedBox;
        IntPtr window = _trackedHwnd;
        long capture = ScreenCapture.CaptureFailureGeneration;
        if (string.IsNullOrWhiteSpace(currentFen) || !box.HasValue ||
            !WindowTracker.TryGetWindowRect(window, out var rect)) return null;
        var board = new Rectangle(box.Value.X, box.Value.Y, box.Value.Width, box.Value.Height);
        string fen = ApplyInferredExternalTurnToFen(currentFen);
        DateTime now = DateTime.UtcNow;
        bool settled = string.IsNullOrEmpty(_pendingFenCandidate) &&
            now >= _externalRawBoardChangeSettleUntilUtc && now >= _externalBoardGeometryUnstableUntilUtc &&
            !IsTrackedWindowResizeSettling() &&
            _autoMoveBoardValidation.IsCurrent(window, board, fen, capture,
                Volatile.Read(ref _arrowRenderToken), Environment.TickCount64);
        bool flipped = GetEffectiveBoardFlipped(currentFen);
        if (window != _trackedHwnd || box != _lastTrackedBox || currentFen != _currentFEN ||
            capture != ScreenCapture.CaptureFailureGeneration) return null;
        return pending with
        {
            Window = window,
            WindowBounds = new Rectangle(rect.Left, rect.Top, rect.Width, rect.Height),
            BoardBounds = board, Fen = fen, Flipped = flipped, CanAct = false,
            PositionSettled = settled, CaptureGeneration = capture
        };
    }

    private static void LogAutoMove(string message)
    {
        Log(message);
        if (message.StartsWith("[AUTO] stopped ", StringComparison.Ordinal))
            CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_STOPPED", message);
        else if (message.StartsWith("[AUTO] input ", StringComparison.Ordinal))
            CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_INPUT", message);
        else if (message.StartsWith("[AUTO] promotion ", StringComparison.Ordinal))
        {
            ArrowTimeline.Log("AUTO_PROMOTION", extra: message);
            CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_PROMOTION", message);
        }
        else if (message.StartsWith("[AUTO] selected ", StringComparison.Ordinal) ||
                 message.StartsWith("[AUTO] sent ", StringComparison.Ordinal))
            CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_STAGE", message);
        else if (message.StartsWith("[AUTO] failed:", StringComparison.Ordinal) ||
                 message.StartsWith("[AUTO] semi-auto retry ", StringComparison.Ordinal))
            CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_RETRY", message);
        else if (message.StartsWith("[AUTO] confirmed ", StringComparison.Ordinal))
            CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_CONFIRMED", message);
        else if (message.StartsWith("[AUTO] semi-auto press accepted:", StringComparison.Ordinal))
            CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_KEY_ACCEPTED", message);
        else if (message.StartsWith("[AUTO] semi-auto press dropped:", StringComparison.Ordinal))
            CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_KEY_REJECTED", message);
        else if (message.StartsWith("[AUTO] suggestion ", StringComparison.Ordinal))
            CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_SUGGESTION", message);
    }

    private static void RefreshRejectedAutoMoveSuggestion(AutoMoveObservation rejected, string reason)
    {
        _settingsToolbar?.ShowTransientStatus("Auto move waiting: " + reason, 3500);
        DateTime now = DateTime.UtcNow;
        if (now < _lastAutoMoveSuggestionRefreshUtc.AddSeconds(2) ||
            Interlocked.CompareExchange(ref _autoMoveSuggestionRefreshInFlight, 1, 0) != 0) return;
        _lastAutoMoveSuggestionRefreshUtc = now;
        var controller = _autoMoveController;
        int context = controller?.KeyContextVersion ?? 0;
        // A single bounded refresh, off the UI thread. The normal analysis
        // scheduler handles engine readiness; no mouse retry is scheduled here.
        _ = Task.Run(() =>
        {
            try
            {
                if (!Monitor.TryEnter(_analysisLock, 500)) return;
                bool perspective;
                try
                {
                    var current = GetAutoMoveObservation();
                    if (controller?.Enabled != true || controller.KeyContextVersion != context ||
                        current == null || current.Window != rejected.Window || current.Fen != rejected.Fen ||
                        current.Move != rejected.Move || current.BoardBounds != rejected.BoardBounds ||
                        current.Flipped != rejected.Flipped || current.CaptureGeneration != rejected.CaptureGeneration)
                        return;
                    _requestBoardRefresh = true;
                    _speculativePrefetchCache.TryRemove(AnalysisResultUtil.SpeculativePrefetchKeyFromFen(rejected.Fen), out _);
                    CancelPendingAnalysis("auto move rejected suggestion");
                    ClearDisplayedArrowsForPositionChange(allowHoldForPendingSwap: false);
                    perspective = GetRequestedAnalysisPerspective(_currentFEN, _analysisIsBlackPerspective);
                }
                finally { Monitor.Exit(_analysisLock); }
                LogAutoMove($"[AUTO] suggestion refresh requested: {reason}; move={rejected.Move}; fen={rejected.Fen}");
                TryQueueAnalysis(perspective, force: true);
            }
            catch (Exception ex)
            {
                LogAutoMove($"[AUTO] suggestion refresh failed: {ex.GetType().Name}: {ex.Message}");
            }
            finally { Interlocked.Exchange(ref _autoMoveSuggestionRefreshInFlight, 0); }
        });
    }

    private static void HandleScreenCaptureUnavailable(ScreenCaptureUnavailableException error)
    {
        // Latch input off before marshaling to the UI, so even a destination
        // click already queued on the UI thread fails its final validation.
        bool firstFailure = _handledCaptureFailureGeneration != ScreenCapture.CaptureFailureGeneration;
        _handledCaptureFailureGeneration = ScreenCapture.CaptureFailureGeneration;
        _autoMoveCaptureBlocked = true;
        if (firstFailure)
        {
            CrashDiagnostics.WriteLifecycleEvent("CAPTURE_UNAVAILABLE", error.Message);
            InvalidateExternalBoardOutput("screen capture unavailable");
            ClearExternalArrows();
            try
            {
                _overlay?.BeginInvoke(new Action(() =>
                {
                    _autoMoveController?.SetEnabled(false, "screen capture unavailable");
                    _settingsToolbar?.ShowTransientStatus("Screen capture unavailable; waiting for desktop", 4500);
                }));
            }
            catch (InvalidOperationException) { }
        }
        if (firstFailure || DateTime.UtcNow >= _lastCaptureFailureLogUtc.AddSeconds(30))
        {
            _lastCaptureFailureLogUtc = DateTime.UtcNow;
            Log($"[CAPTURE] {error.Message}; overlays/input suspended, retrying capture only");
        }
        _requestBoardRefresh = true;
    }

    private static long GetAutoMoveKeyContextVersion() => unchecked(((long)Volatile.Read(ref _arrowRenderToken) << 32) |
        (uint)(_autoMoveController?.KeyContextVersion ?? 0));

    private static void RequestSemiAutoMove()
    {
        if (_autoMoveController?.Enabled != true || _autoMoveController.Mode != AutoMoveMode.SemiAuto) return;
        if (!Monitor.TryEnter(_analysisLock))
        {
            ReportSemiAutoMoveRejected("Analysis state busy; press again", null);
            return;
        }
        bool accepted;
        string reason;
        AutoMoveObservation? observation;
        try
        {
            if (_hotkeyController?.AutoMoveDispatchContextVersion is long context && context != GetAutoMoveKeyContextVersion())
            {
                observation = null;
                accepted = false;
                reason = "Position or attempt changed since the key press; press again";
            }
            else
            {
                observation = GetAutoMoveObservation(out reason);
                accepted = _autoMoveController.RequestMove(observation, DateTime.UtcNow, out string controllerReason);
                if (!accepted && reason.Length == 0) reason = controllerReason;
            }
        }
        finally { Monitor.Exit(_analysisLock); }
        if (!accepted)
            ReportSemiAutoMoveRejected(reason, observation);
    }

    private static void ReportSemiAutoMoveRejected(string reason, AutoMoveObservation? observation)
    {
        string detail = $"reason={reason}; key={_hotkeyController?.Bindings.PlayAutoMove}; " +
            $"move={observation?.Move}; fen={observation?.Fen ?? _currentFEN}; " +
            $"settled={observation?.PositionSettled}; canAct={observation?.CanAct}";
        Log($"[AUTO] semi-auto press rejected: {detail}");
        CrashDiagnostics.WriteLifecycleEvent("AUTO_MOVE_KEY_REJECTED", detail);
        _settingsToolbar?.ShowTransientStatus(reason, 2500);
    }

    private static AutoMoveObservation? GetAutoMoveObservation() => GetAutoMoveObservation(out _);

    private static AutoMoveObservation? GetAutoMoveObservation(out string reason)
    {
        reason = "No active external board";
        if (_autoMoveCaptureBlocked || !_startupComplete || !_continuousAnalysisEnabled || !_isTracking ||
            _currentFenIsAnalysisBoard || IsActiveAnalysisBoardFen(_currentFEN) ||
            IsExternalBoardOutputSuspended() || !_lastTrackedBox.HasValue ||
            _trackedHwnd == IntPtr.Zero || _coachModeEnabled)
            return null;

        lock (_analysisLock)
        {
            int token = Volatile.Read(ref _arrowRenderToken);
            long captureGeneration = ScreenCapture.CaptureFailureGeneration;
            string fen = ApplyInferredExternalTurnToFen(_currentFEN);
            var box = _lastTrackedBox;
            IntPtr window = _trackedHwnd;
            if (string.IsNullOrWhiteSpace(fen) || !box.HasValue ||
                !WindowTracker.TryGetWindowRect(window, out var windowRect)) return null;

            var best = _currentMoveArrows?.MinBy(a => a.Strength);
            char turn = GetSideToMove(fen) ?? '?';
            DateTime now = DateTime.UtcNow;
            var r = box.Value;
            var boardBounds = new Rectangle(r.X, r.Y, r.Width, r.Height);
            string settleReason = !string.IsNullOrEmpty(_pendingFenCandidate) ? "Confirming the board position" :
                now < _externalRawBoardChangeSettleUntilUtc ? "Board pieces are still settling" :
                now < _externalBoardGeometryUnstableUntilUtc || IsTrackedWindowResizeSettling() ? "Board size is still settling" :
                !_autoMoveBoardValidation.IsCurrent(window, boardBounds, fen, captureGeneration, token, Environment.TickCount64)
                    ? "Waiting for a fresh board check" : "";
            bool positionSettled = settleReason.Length == 0;
            reason = _settingsToolbar?.AutoMoveSettingsOpen == true ? "Close the settings panel first" :
                !_showingMoves || best == null ? "Waiting for move suggestions" :
                best.MovingSide != turn || GetAnalysisSideForFen(fen, _analysisIsBlackPerspective) != turn
                    ? "Waiting for suggestions for the current turn" :
                !IsSameArrowSourcePosition(_currentFEN) ? "Suggestions belong to an older position" :
                !CanDisplayArrowsForCurrentState() ? "Board analysis is paused or unavailable" :
                !positionSettled ? settleReason :
                now < _recentMouseInteractionUntilUtc ? "Waiting for mouse input to settle" : "";
            bool canAct = reason.Length == 0;
            string move = best == null ? "" :
                $"{(char)('a' + best.FromFile)}{best.FromRank + 1}{(char)('a' + best.ToFile)}{best.ToRank + 1}" +
                (best.PromotionPiece == '\0' ? "" : char.ToLowerInvariant(best.PromotionPiece).ToString());
            if (token != Volatile.Read(ref _arrowRenderToken) || window != _trackedHwnd || box != _lastTrackedBox ||
                captureGeneration != ScreenCapture.CaptureFailureGeneration)
                return null;
            return new AutoMoveObservation(window,
                new Rectangle(windowRect.Left, windowRect.Top, windowRect.Width, windowRect.Height),
                new Rectangle(r.X, r.Y, r.Width, r.Height), fen, move, GetEffectiveBoardFlipped(_currentFEN), canAct,
                positionSettled, captureGeneration, _lastArrowSourceFEN, best?.DecisionComplexity ?? 50);
        }
    }

    private static bool IsAutoMoveObservationCurrent(AutoMoveObservation observation)
    {
        var box = _lastTrackedBox;
        return !_uiShutdownExpected && _startupComplete && _continuousAnalysisEnabled && _isTracking &&
            !_autoMoveCaptureBlocked &&
            observation.CaptureGeneration == ScreenCapture.CaptureFailureGeneration &&
            // Selecting a piece can itself change highlights. The initial click
            // needs a fresh match; completing that same sequence still uses
            // the window/FEN/cursor/capture-generation guards below.
            (_autoMoveController?.IsCompletingInput == true ||
             _autoMoveBoardValidation.IsCurrent(observation.Window, observation.BoardBounds, observation.Fen,
                observation.CaptureGeneration, Volatile.Read(ref _arrowRenderToken), Environment.TickCount64)) &&
            _autoMoveController?.Enabled == true &&
            _settingsToolbar?.AutoMoveSettingsOpen != true &&
            (_autoMoveController.Mode == AutoMoveMode.SemiAuto || AutoMoveController.IsBottomSideTurn(observation)) &&
            !_currentFenIsAnalysisBoard && !IsActiveAnalysisBoardFen(_currentFEN) && !_coachModeEnabled &&
            !IsExternalBoardOutputSuspended() && observation.Window == _trackedHwnd && box.HasValue &&
            new Rectangle(box.Value.X, box.Value.Y, box.Value.Width, box.Value.Height) == observation.BoardBounds &&
            GetBoardPosition(observation.Fen) == GetBoardPosition(_currentFEN) &&
            GetSideToMove(observation.Fen) == _inferredSideToMove &&
            observation.Flipped == GetEffectiveBoardFlipped(_currentFEN) && !IsTrackedWindowResizeSettling();
    }
}
