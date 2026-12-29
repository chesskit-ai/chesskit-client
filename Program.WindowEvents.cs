using ChessKit;
using OpenCvSharp;
using System.Diagnostics;
using static ChessKit.FenText;

// System window events, confirmed-FEN application, and orientation prompts.
partial class Program
{
    private static void OnSystemWindowEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        IntPtr tracked = _trackedHwnd;
        IntPtr lost = _lostHwndCache;
        // Match against both the active tracked HWND and the lost one.
        // Without checking _lostHwndCache, we'd miss MINIMIZE_END events
        // that fire after we've already cleared _trackedHwnd in
        // HideOverlaysAfterWindowGone - which is exactly the moment
        // we'd want to know about a real user-initiated restore.
        bool matchesTracked = tracked != IntPtr.Zero && hwnd == tracked;
        bool matchesLost = lost != IntPtr.Zero && hwnd == lost;
        if (!matchesTracked && !matchesLost) return;

        string eventName = WinEventHelper.GetWinEventName(eventType);
        if (_diagLoggingEnabled)
        {
            LogDiag(
                "WINTRACK",
                $"system event: {eventName} hwnd=0x{hwnd.ToInt64():X} idObject={idObject} idChild={idChild} matchesTracked={matchesTracked} matchesLost={matchesLost}");
        }

        bool isWindowObjectEvent = WinEventHelper.IsWinEventWindowObject(idObject, idChild);
        // "Gone" = anything that takes the tracked window off the user's view:
        // minimize, destroy, SW_HIDE (close-to-tray apps), or DWM cloak
        // (virtual-desktop switch). All of these must hide every overlay
        // surface instantly - lingering arrows/eval bar over OTHER apps is
        // the bug this handler exists to prevent.
        bool isTrackedWindowGoneEvent = isWindowObjectEvent &&
            (eventType == WindowTracker.EVENT_SYSTEM_MINIMIZESTART
             || eventType == WindowTracker.EVENT_OBJECT_DESTROY
             || eventType == WindowTracker.EVENT_OBJECT_HIDE
             || eventType == WindowTracker.EVENT_OBJECT_CLOAKED);

        if (isTrackedWindowGoneEvent)
        {
            if (_diagLoggingEnabled)
            {
                string evt = eventType switch
                {
                    WindowTracker.EVENT_OBJECT_DESTROY => "destroyed",
                    WindowTracker.EVENT_OBJECT_HIDE => "hidden",
                    WindowTracker.EVENT_OBJECT_CLOAKED => "cloaked",
                    _ => "minimize-start"
                };
                LogDiag("WINTRACK", $"system event: tracked window {evt} - hiding overlays instantly");
            }
            // Cancel any in-flight analysis. Without this, an analysis
            // that started before the minimize will complete a second
            // or two later and call ShowMoveArrows, making arrows
            // re-appear ON TOP of whatever's behind the board - the
            // user-visible "arrows vanish, reappear frozen for 2s,
            // vanish again" pattern. The session-version bump inside
            // CancelPendingAnalysis ensures the late result gets
            // discarded when it arrives.
            try
            {
                CancelPendingAnalysis("tracked window minimized/destroyed");
            }
            catch { /* never let hook handler throw */ }

            // Visual hide. State cleanup happens on the next main-
            // loop frame when IsTrackable returns false - mutating
            // main-loop state from this worker thread would race
            // with the loop's reads.
            HideOverlaysVisually();
        }
        else if (eventType == WindowTracker.EVENT_OBJECT_DESTROY && _diagLoggingEnabled)
        {
            LogDiag("WINTRACK", $"system event: ignored non-window destroy for tracked hwnd idObject={idObject} idChild={idChild}");
        }
        else if (eventType == WindowTracker.EVENT_SYSTEM_MINIMIZESTART && _diagLoggingEnabled)
        {
            LogDiag("WINTRACK", $"system event: ignored non-window minimize-start for tracked hwnd idObject={idObject} idChild={idChild}");
        }
        else if (isWindowObjectEvent &&
                 (eventType == WindowTracker.EVENT_SYSTEM_MINIMIZEEND
                  || eventType == WindowTracker.EVENT_OBJECT_SHOW
                  || eventType == WindowTracker.EVENT_OBJECT_UNCLOAKED))
        {
            // The OS is telling us this window just came back (un-minimized,
            // re-shown from tray, or un-cloaked by a virtual-desktop switch).
            // We use this as the AUTHORITATIVE signal for a legitimate
            // user-initiated restore - IsIconic polling is unreliable
            // on some machines (oscillates without user action), but
            // these events only fire for actual restore operations.
            // Setting this flag is what allows the lost-tracking poll
            // in the main loop to release the latch.
            _minimizeEndFiredForLostHwnd = true;
            // Release the overlay-suppression latch immediately: if the
            // minimize was canceled (or this is a same-desktop return) the
            // main loop may never latch tracking-lost, and the healthy fast
            // path must be free to re-show without waiting out the 400ms
            // time-release in MaybeShowOverlaysOnHealthyTrack.
            _overlaySuppressed = false;
            if (_diagLoggingEnabled)
            {
                LogDiag("WINTRACK", $"system event: minimize-end fired for hwnd=0x{hwnd.ToInt64():X} (matchesTracked={matchesTracked} matchesLost={matchesLost})");
            }
        }
        else if (eventType == WindowTracker.EVENT_SYSTEM_MINIMIZEEND && _diagLoggingEnabled)
        {
            LogDiag("WINTRACK", $"system event: ignored non-window minimize-end for tracked hwnd idObject={idObject} idChild={idChild}");
        }
    }

    private static void ShowToolbarAtFallbackPosition(bool ignoreHidden = false)
    {
        if (_settingsToolbar == null)
            return;

        if (_settingsToolbarHidden && !ignoreHidden)
            return;

        Rectangle fallbackAnchor = GetToolbarFallbackAnchorRect();
        _hasLastToolbarPosition = false;
        _settingsToolbar.SetBoardVisible(true);
        _settingsToolbar.UpdatePosition(fallbackAnchor);
    }

    private static void ShowToolbarForUserAction()
    {
        if (_settingsToolbar == null)
            return;

        if (_settingsToolbarHidden)
            return;

        Log($"[Toolbar] Show requested by user action; trackedBox={_lastTrackedBox.HasValue} trackedHwnd=0x{_trackedHwnd.ToInt64():X} lostLatch={_trackingLostWaitingForReacquire}");
        _settingsToolbar.SetEnabled(true);

        if (_lastTrackedBox.HasValue &&
            !_trackingLostWaitingForReacquire &&
            (_trackedHwnd == IntPtr.Zero || WindowTracker.IsTrackable(_trackedHwnd)))
        {
            Rect r = _lastTrackedBox.Value;
            _settingsToolbar.SetBoardVisible(true);
            _hasLastToolbarPosition = false;
            UpdateTrackedSurfaceGeometry(r);
            return;
        }

        ShowToolbarAtFallbackPosition();
    }

    private static DialogResult ShowTopMostMessageBox(
        string text,
        string caption,
        MessageBoxButtons buttons,
        MessageBoxIcon icon,
        MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
    {
        using var owner = new Form
        {
            ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.FixedToolWindow,
            StartPosition = FormStartPosition.CenterScreen,
            Size = new System.Drawing.Size(1, 1),
            Opacity = 0,
            TopMost = true
        };

        owner.Show();
        owner.BringToFront();
        owner.Activate();

        return MessageBox.Show(owner, text, caption, buttons, icon, defaultButton);
    }

    private static bool TryEnableOverlayTrackingForUserAction(string featureName)
    {
        if (_isTracking)
            return true;

        if (!EnsureLicensedFeatureAvailable(featureName, notifyUser: true))
            return false;

        _isTracking = true;
        ResetPendingFenCandidate();
        ResetConfirmedStateTimeline();
        ResetConfirmedBoardSnapshot();
        ResetAnalysisSchedulingState();
        Log($"[{DateTime.Now:HH:mm:ss}] Overlay ENABLED");
        RefreshDebugView("Overlay enabled");

        if (_evalBarEnabled && _evalBar != null)
            _evalBar.SetEnabled(true);

        if (_engineLinesEnabled && _engineLines != null)
            _engineLines.SetEnabled(true);


        if (_settingsToolbar != null)
        {
            ShowToolbarForUserAction();
        }

        return true;
    }

    private static void ApplyConfirmedFen(
        string confirmedFen,
        Mat? confirmedBoardSnapshot = null,
        bool beginNoiseGuard = true,
        string logPrefix = "[FEN]",
        bool isAnalysisBoardSource = false,
        bool allowOutOfTurnHold = true)
    {
        if (string.IsNullOrEmpty(confirmedFen) || confirmedFen == _currentFEN)
        {
            if (!string.IsNullOrEmpty(confirmedFen))
            {
                _currentFenIsAnalysisBoard = isAnalysisBoardSource;
            }

            if (confirmedBoardSnapshot != null)
            {
                UpdateConfirmedBoardSnapshot(confirmedBoardSnapshot);
            }
            return;
        }

        long applyStepTicks = Stopwatch.GetTimestamp();
        void MarkApplyStep(string step)
        {
            long nowTicks = Stopwatch.GetTimestamp();
            double elapsedMs = (nowTicks - applyStepTicks) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs >= 250)
            {
                LogDiag("FEN", $"apply confirmed step slow: {step} took {elapsedMs:F0}ms source={logPrefix} board={GetBoardPosition(confirmedFen)}");
            }
            applyStepTicks = nowTicks;
        }

        Volatile.Write(ref _pendingConfirmedFenTarget, confirmedFen);
        ResetAnalysisSchedulingState();
        _currentFenIsAnalysisBoard = isAnalysisBoardSource;
        TraceBoard($"apply confirmed source={(isAnalysisBoardSource ? "test" : "external")} board={GetBoardPosition(confirmedFen)} flipped={_externalBoardDetectedFlipped}");
        var oldParts = _currentFEN.Split(' ');
        var newParts = confirmedFen.Split(' ');

        var oldPos = oldParts.Length > 0 ? oldParts[0] : "";
        var newPos = newParts.Length > 0 ? newParts[0] : "";
        bool boardPositionChanged = !string.IsNullOrEmpty(_currentFEN) && oldPos != newPos;
        bool acceptedExternalBoardSwitch = IsAcceptedExternalBoardSwitchFen(confirmedFen);
        bool turnStateAuthoritativeFromTransition = false;
        char? legalNextSide = null;

        if (boardPositionChanged)
        {
            ClearDisplayedArrowsForPositionChange(pendingSwapFen: confirmedFen);
            MarkApplyStep("pre-position-change arrow clear");

            bool suppressRecentStateRestore = HasFreshGameResetCandidate() || IsLikelyFreshOpeningPosition(confirmedFen);
            // A transition INTO the initial board position (standard or
            // rotated) is, by itself, a fresh-game signal. Without this, the
            // suppress-recent-state-restore gate was preventing the reset
            // when starting a new game right after a previous one finished -
            // which left _externalTrackedPositionCount and the cached
            // orientation from the prior game in place. That manifested as
            // arrows pointing the wrong way (e.g. pawns "moving backward")
            // when switching color between games.
            bool isFreshGameStart = IsInitialBoardPosition(confirmedFen);
            char? freshGameMover = null;
            ConfirmedPositionState? recentState = FindRecentConfirmedState(newPos);
            bool isReturnToRecent = !suppressRecentStateRestore && recentState != null;
            bool returnedToUserMovePosition = IsReturnToUserMovePosition(newPos);
            MarkApplyStep("recent-state lookup");
            int legalTransitionMaxPlies = ShouldUseFastDetectionRecovery() ? RemoteFastConfirmMaxPlies : 1;
            LegalTurnTransition? legalTurnTransition = TryDetermineExternalTurnTransitionByLegalPath(_currentFEN, confirmedFen, legalTransitionMaxPlies);
            MarkApplyStep("legal transition lookup");
            char? legalTransitionMover = legalTurnTransition?.LastMover;
            if (legalTurnTransition != null && !isAnalysisBoardSource && !isFreshGameStart && !acceptedExternalBoardSwitch)
            {
                // A legal reverse move from the opposite side can also be a
                // takeback. Only override saved history for a forward path.
                char first = legalTurnTransition.PlyCount % 2 == 1
                    ? legalTurnTransition.LastMover : legalTurnTransition.SideToMoveAfter;
                if (first == _inferredSideToMove)
                    legalNextSide = legalTurnTransition.SideToMoveAfter;
            }
            char? strictDetectedMover = legalTransitionMover ?? DetectWhoMoved(_currentFEN, confirmedFen);
            if (suppressRecentStateRestore &&
                !isFreshGameStart &&
                !strictDetectedMover.HasValue)
            {
                freshGameMover = DetectWhoMoved($"{InitialBoardPosition} w - - 0 1", confirmedFen);
            }
            MarkApplyStep("strict mover detection");
            string highlightObservedMoveSummary = "";
            bool highlightSupportsObservedMove =
                strictDetectedMover.HasValue &&
                TryLastMoveHighlightSupportsObservedTransition(
                    _currentFEN,
                    confirmedFen,
                    strictDetectedMover.Value,
                    confirmedBoardSnapshot,
                    out highlightObservedMoveSummary);
            MarkApplyStep("last-move highlight check");
            if (highlightSupportsObservedMove)
            {
                LogDiag("HILITE", $"last-move highlight supports observed transition {highlightObservedMoveSummary}");
            }

            if (!acceptedExternalBoardSwitch &&
                allowOutOfTurnHold &&
                ShouldRejectOutOfTurnExternalObservation(
                        confirmedFen,
                        strictDetectedMover,
                        recentState,
                        legalTurnTransition?.PlyCount > 1,
                        highlightSupportsObservedMove))
            {
                TraceBoard($"rejected transient out-of-turn observation mover={strictDetectedMover} expected={_inferredSideToMove} board={newPos}");
                LogDiag(
                    "TURN",
                    $"rejected transient out-of-turn observation mover={strictDetectedMover} expected={_inferredSideToMove} board={newPos}");
                Volatile.Write(ref _pendingConfirmedFenTarget, "");
                return;
            }
            else if (!allowOutOfTurnHold &&
                     strictDetectedMover.HasValue &&
                     strictDetectedMover.Value != _inferredSideToMove)
            {
                TraceBoard($"accepted fast legal transition despite stale expected turn mover={strictDetectedMover} expected={_inferredSideToMove} board={newPos}");
                LogDiag("TURN", $"fast legal transition bypassed out-of-turn hold mover={strictDetectedMover} expected={_inferredSideToMove} board={newPos}");
            }
            MarkApplyStep("out-of-turn rejection check");

            ResetOutOfTurnCandidate();
            char? whoMoved = DetermineMoveOwner(_currentFEN, confirmedFen, legalTransitionMover);
            MarkApplyStep("move owner detection");

            if (acceptedExternalBoardSwitch)
            {
                char sideToMove = GetSideToMove(confirmedFen) ?? (_inferredSideToMove == 'b' ? 'b' : 'w');
                Log($"[{DateTime.Now:HH:mm:ss}] External board switch detected");
                _externalTrackedPositionCount = 0;
                _inferredSideToMove = sideToMove;
                _waitingForOpponentMove = !_analysisBothEnabled && _inferredSideToMove != GetRequestedAnalysisColor(confirmedFen);
                _lastUserMoveFEN = "";
                _lastArrowSourceFEN = "";
                _currentMoveArrows = null;
                _lastAnalysisVariations = null;
                turnStateAuthoritativeFromTransition = true;
                RefreshDebugView("External board switch detected");
                if (_waitingForOpponentMove)
                {
                    ClearExternalArrows();
                }
            }
            else if (isFreshGameStart)
            {
                Log($"[{DateTime.Now:HH:mm:ss}] Fresh game reset detected");
                // Don't unlock orientation here - we may have just pinned it
                // from a raw initial-position match upstream. If orientation
                // was NOT pinned, leave it as-is (whatever the previous
                // detection produced) and let the next position re-evaluate.
                // The position counter reset is what matters for the
                // history-vs-fresh-evaluation gate.
                _externalTrackedPositionCount = 0;
                _inferredSideToMove = 'w';
                // Don't preemptively set waiting-for-opponent based purely on
                // requested color here. That assumption is correct for real
                // game starts but causes puzzles to get stuck in waiting
                // state when a transient initial-position pattern fires
                // during context transitions. Real game starts will pick up
                // the wait state correctly via DetectWhoMoved on the next
                // observed move.
                _waitingForOpponentMove = false;
                _lastArrowSourceFEN = "";
                // Clear last user move FEN so HasReliableOrientationHistory
                // doesn't keep returning true based on stale game-1 state and
                // suppress fresh orientation evaluation.
                _lastUserMoveFEN = "";
                _freshGameResetUntilUtc = DateTime.MinValue;
                turnStateAuthoritativeFromTransition = true;
                RefreshDebugView("Fresh game reset detected");
                if (_waitingForOpponentMove)
                {
                    ClearExternalArrows();
                }
            }
            else if (freshGameMover.HasValue)
            {
                Log($"[{DateTime.Now:HH:mm:ss}] Fresh game follow-up move by {(freshGameMover.Value == 'w' ? "WHITE" : "BLACK")}");
                _externalOrientationLockedForCurrentGame = false;
                _externalTrackedPositionCount = 1;
                _inferredSideToMove = freshGameMover.Value == 'w' ? 'b' : 'w';
                _waitingForOpponentMove = !_analysisBothEnabled && _inferredSideToMove != GetRequestedAnalysisColor(confirmedFen);
                _lastArrowSourceFEN = "";

                // If WE made this move, also clear cached arrow data so
                // stale arrows from before the move don't briefly reappear
                // when the wait flag lifts after the opponent's reply. The
                // whoMoved.HasValue branch below does the same; this branch
                // was missing it which caused the "arrows flash again right
                // after my move" glitch on the first 2-3 plies of a game.
                if (!_analysisBothEnabled && freshGameMover.Value == _userColor)
                {
                    _lastUserMoveFEN = confirmedFen;
                    _currentMoveArrows = null;
                    _lastAnalysisVariations = null;
                    ClearActiveArrows();
                }

                _freshGameResetUntilUtc = DateTime.MinValue;
                turnStateAuthoritativeFromTransition = true;
                RefreshDebugView($"Fresh game move by {(freshGameMover.Value == 'w' ? "WHITE" : "BLACK")}");
                if (_waitingForOpponentMove)
                {
                    ClearExternalArrows();
                }
            }
            else if (returnedToUserMovePosition)
            {
                Log($"[{DateTime.Now:HH:mm:ss}] Returned to post-user-move position");
                _waitingForOpponentMove = !_analysisBothEnabled;
                _inferredSideToMove = _userColor == 'w' ? 'b' : 'w';
                _lastArrowSourceFEN = "";
                turnStateAuthoritativeFromTransition = true;
                RefreshDebugView("Returned to post-user-move position");
                if (_waitingForOpponentMove)
                {
                    ClearExternalArrows();
                }
            }
            else if (!suppressRecentStateRestore && TryRestoreRecentState(recentState, confirmedFen))
            {
                // Prefer a known-position restore before move-owner inference.
                // Streamed boards often show a piece being lifted, hovered, and
                // placed back on its original square. That temporary frame can
                // look like a legal move and then a second "move back" by the
                // same side, which would incorrectly flip the inferred turn.
                // If the board position is one we already confirmed, reuse its
                // saved side-to-move / waiting state instead.
                Log($"[{DateTime.Now:HH:mm:ss}] Restored recent state for repeated position");
                RefreshDebugView("Restored recent state for repeated position");
                if (_analysisBothEnabled)
                {
                    _waitingForOpponentMove = false;
                }
                turnStateAuthoritativeFromTransition = true;
            }
            else if (whoMoved.HasValue)
            {
                ArrowTimeline.Log("MOVE_DETECTED", fen: confirmedFen, extra: $"by={(whoMoved.Value == 'w' ? "white" : "black")} user={(whoMoved.Value == _userColor)} both={_analysisBothEnabled}");
                bool mirroredAnalysisAssistanceActive =
                    _analysisBoardController?.IsMirrorEnabled == true &&
                    _analysisBoardController.AnalysisEnabled;
                if (!isAnalysisBoardSource &&
                    !IsActiveAnalysisBoardFen(confirmedFen) &&
                    !mirroredAnalysisAssistanceActive)
                {
                    int? remainingMoves = FreeTierServerState.IsFreeLimited
                        ? FreeTierServerState.FreeMovesRemaining
                        : null;
                    AppUsageTelemetryClient.QueueMoveDetected(
                        "external_board",
                        confirmedFen,
                        BuildLimits.IsFreeEdition ? "free_external" : "licensed_external",
                        "external_board",
                        remainingMoves: remainingMoves);
                }
                Log($"[{DateTime.Now:HH:mm:ss}] Move by {(whoMoved.Value == 'w' ? "WHITE" : "BLACK")}");
                RefreshDebugView($"Move by {(whoMoved.Value == 'w' ? "WHITE" : "BLACK")}");
                _inferredSideToMove = whoMoved.Value == 'w' ? 'b' : 'w';

                if (_analysisBothEnabled)
                {
                    _waitingForOpponentMove = false;
                }
                else if (whoMoved.Value == _userColor)
                {
                    _waitingForOpponentMove = true;
                    _lastUserMoveFEN = confirmedFen;
                    // Suppress the per-frame cached-arrow recovery BEFORE the
                    // overlay is released. The recovery loop reads these fields
                    // without a lock, and in the window between this clear and
                    // the wait state settling it used to re-surface the old
                    // arrows for a few frames (visible as a brief flash-back
                    // right after the user's own move).
                    _suppressCachedArrowRecoveryUntilUtc = DateTime.UtcNow.AddMilliseconds(CachedArrowRecoverySuppressAfterPositionClearMs);
                    _currentMoveArrows = null;
                    _lastAnalysisVariations = null;
                    _lastArrowSourceFEN = "";
                    ClearActiveArrows("own move confirmed - waiting for opponent");
                }
                else
                {
                    _waitingForOpponentMove = false;
                }
                turnStateAuthoritativeFromTransition = true;
            }
            else if (!IsActiveAnalysisBoardFen(confirmedFen))
            {
                if (_analysisBothEnabled)
                {
                    _inferredSideToMove = _inferredSideToMove == 'w' ? 'b' : 'w';
                    _waitingForOpponentMove = false;

                    Log($"[{DateTime.Now:HH:mm:ss}] Ambiguous external move - parity fallback side to move: {_inferredSideToMove}");
                    RefreshDebugView($"Parity fallback side: {_inferredSideToMove}");
                    turnStateAuthoritativeFromTransition = true;
                }
                else
                {
                    _inferredSideToMove = _inferredSideToMove == 'w' ? 'b' : 'w';
                    if (_analysisBothEnabled)
                    {
                        _waitingForOpponentMove = false;
                    }

                    Log($"[{DateTime.Now:HH:mm:ss}] Fallback toggled inferred side to move: {_inferredSideToMove}");
                    RefreshDebugView($"Fallback inferred side: {_inferredSideToMove}");
                    turnStateAuthoritativeFromTransition = true;
                }
            }

            PlayAudio.ArmOverlay(legalNextSide.HasValue && !_menuExpanded && !_obstructingUiActive &&
                _moveDisplayMode!=MoveDisplayMode.None ? newPos : null, _trackedHwnd);
            RecordExternalConfirmedMoveForBlitzAuto(
                isFreshGameStart,
                legalTurnTransition,
                strictDetectedMover,
                confirmedFen);
            MarkApplyStep("turn state update/record");

            HandlePositionChange(_currentFEN, confirmedFen);
            MarkApplyStep("position-change handling");
        }

        _currentFEN = confirmedFen;
        if (!isAnalysisBoardSource && _externalOrientationLockedForCurrentGame && !IsActiveAnalysisBoardFen(confirmedFen))
            RememberExternalOrientation(confirmedFen, _externalBoardDetectedFlipped);
        string positionSource = isAnalysisBoardSource || IsActiveAnalysisBoardFen(confirmedFen)
            ? "analysis_board"
            : "external_board";
        AppUsageTelemetryClient.QueuePositionDetected(positionSource, confirmedFen, "board_detected");
        Volatile.Write(ref _pendingConfirmedFenTarget, "");
        if (!IsActiveAnalysisBoardFen(confirmedFen))
            _externalTrackedPositionCount = Math.Min(_externalTrackedPositionCount + 1, 1024);
        if (IsActiveAnalysisBoardFen(confirmedFen))
        {
            char? authoritativeSide = GetSideToMove(confirmedFen);
            if (authoritativeSide.HasValue)
            {
                _inferredSideToMove = authoritativeSide.Value;
            }
        }
        else
        {
            if (turnStateAuthoritativeFromTransition)
            {
                LogTurnInference(
                    $"kept confirmed transition side-to-move={_inferredSideToMove} board={GetBoardPosition(confirmedFen)}");
            }
            else
            {
                UpdateInferredSideToMoveForExternalBoard(confirmedFen);
            }
            if (legalNextSide.HasValue && _inferredSideToMove != legalNextSide.Value)
            {
                ArrowTimeline.Log("TURN_CORRECTED", fen: confirmedFen, reason: "legal path over placement history",
                    extra: $"side={legalNextSide.Value}");
                _inferredSideToMove = legalNextSide.Value;
                _waitingForOpponentMove = !_analysisBothEnabled && _inferredSideToMove != _userColor;
                _lastUserMoveFEN = _waitingForOpponentMove ? confirmedFen : "";
            }
            ResetTurnHintProbes(legalNextSide.HasValue ? confirmedFen : "");
            TryApplyStaticLastMoveHighlightTurnHint(confirmedFen, confirmedBoardSnapshot);
        }
        MarkApplyStep("turn inference/static highlight");
        _lastConfirmedFenForTiming = confirmedFen;
        _lastConfirmedFenAtUtc = DateTime.UtcNow;
        _selectedSource = null;
        ReleaseConfirmedBoardHold();
        _lastExternalAnalysisFenHeartbeatUtc = DateTime.MinValue;
        ArrowTimeline.Log("FEN_CONFIRMED", fen: confirmedFen, stage: logPrefix,
            extra: $"waiting={_waitingForOpponentMove} side={_inferredSideToMove} legal={legalNextSide} flipped={_externalBoardDetectedFlipped}");

        // === LATENCY DIAG: log T1-T0 (detection ? FEN confirm) ===
        // This is "how long from we-saw-something-change to we-know-the-new-position".
        // Includes per-frame debouncing + ProcessBoard cost.
        if (_diagLoggingEnabled && _latencyT0Utc != DateTime.MinValue)
        {
            try
            {
                double t1MinusT0Ms = (_lastConfirmedFenAtUtc - _latencyT0Utc).TotalMilliseconds;
                string logLine = $"{DateTime.Now:HH:mm:ss.fff} [LATENCY] T1-T0 (detect?confirm) = {t1MinusT0Ms:F0}ms (T0 saw {_latencyT0ChangedSquares} changed squares){Environment.NewLine}";
                AppendDiagnosticLine(logLine);
            }
            catch { }
        }

        if (confirmedBoardSnapshot != null)
        {
            UpdateConfirmedBoardSnapshot(confirmedBoardSnapshot);
        }
        else
        {
            ResetConfirmedBoardSnapshot();
        }
        MarkApplyStep("confirmed snapshot update");

        if (beginNoiseGuard)
        {
            BeginTransitionNoiseGuard(GetPostConfirmedPositionNoiseIgnoreMs());
        }

        ApplyWaitingStateForCurrentPosition();
        RememberConfirmedState(_currentFEN);
        RefreshDebugView($"FEN confirmed: {confirmedFen}");
        MarkApplyStep("waiting-state/history");

        LogDiag("FEN", $"apply checkpoint before terminal probe board={GetBoardPosition(_currentFEN)}");
        if (TryHandleTerminalExternalPosition(_currentFEN))
        {
            MarkApplyStep("terminal-position check");
            Log($"{logPrefix} {confirmedFen}");
            if (acceptedExternalBoardSwitch)
                ClearAcceptedExternalBoardSwitch();
            return;
        }
        MarkApplyStep("terminal-position check");
        // force:true - HandlePositionChange above defers next analysis by
        // 350ms (to flush any in-flight engine work), but that defer must
        // not block the analysis of the just-confirmed FEN. Without force,
        // arrows arrive ~350ms late on every opponent move.
        LogDiag("FEN", $"apply checkpoint before queue analysis board={GetBoardPosition(_currentFEN)}");
        TryQueueAnalysis(_analysisIsBlackPerspective, force: true);
        MarkApplyStep("queue analysis");
        Log($"{logPrefix} {confirmedFen}");
        if (acceptedExternalBoardSwitch)
            ClearAcceptedExternalBoardSwitch();
    }

    private static void ResetSuspectEmptyFenFrames()
    {
        _suspectEmptyFenFrames = 0;
    }

    private static string GetAnalysisRequestKey(string fen, bool isBlackPerspective)
    {
        bool effectiveIsBlackPerspective = GetRequestedAnalysisPerspective(fen, isBlackPerspective);
        bool effectiveBoardFlipped = GetEffectiveBoardFlipped(fen);
        return $"{(_analysisBothEnabled ? 'x' : 's')}|{(effectiveIsBlackPerspective ? 'b' : 'w')}|{(effectiveBoardFlipped ? '1' : '0')}|{fen}";
    }

    private sealed class OrientationAssessment
    {
        public int StandardScore { get; init; }
        public int FlippedScore { get; init; }
        public int StandardConflicts { get; init; }
        public int FlippedConflicts { get; init; }
        public int ScoreDelta => FlippedScore - StandardScore;
        public int AbsoluteScoreDelta => Math.Abs(ScoreDelta);
        public bool IsAmbiguous => AbsoluteScoreDelta < 40 && StandardConflicts == FlippedConflicts;
    }

    private sealed class LastMoveHighlightHint
    {
        public HashSet<string> Squares { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public double Confidence { get; init; }
        public string Summary { get; init; } = "";
    }

    private static void TraceBoard(string message)
    {
        if (_boardTraceEnabled)
        {
            Log($"[BOARD TRACE] {message}");
            LogDiag("BOARD", message);
        }
    }

    private static void LogStaleExternalArrowObservation(
        string source,
        BoardVisionDetector.BoardPixelChangeInfo? pixelChange = null,
        BoardVisionDetector.BoardDiffInfo? boardDiff = null,
        string? observedFen = null,
        bool forceLog = false)
    {
        if (!_continuousAnalysisEnabled ||
            _currentFenIsAnalysisBoard ||
            IsActiveAnalysisBoardFen(_currentFEN) ||
            string.IsNullOrWhiteSpace(_currentFEN) ||
            !HasDisplayedOrCachedExternalArrows())
        {
            return;
        }

        string currentBoard = GetBoardPosition(_currentFEN);
        if (string.IsNullOrWhiteSpace(currentBoard))
        {
            return;
        }

        string arrowBoard = !string.IsNullOrWhiteSpace(_lastArrowSourceFEN)
            ? GetBoardPosition(_lastArrowSourceFEN)
            : GetBoardPosition(_externalOverlayArrowsFen);

        DateTime now = DateTime.UtcNow;
        DateTime visibleSinceUtc = GetExternalVisibleArrowSinceUtc();
        if (visibleSinceUtc == DateTime.MinValue)
            visibleSinceUtc = _lastConfirmedFenAtUtc;
        if (visibleSinceUtc == DateTime.MinValue)
            return;

        double visibleMs = (now - visibleSinceUtc).TotalMilliseconds;
        if (visibleMs < StaleExternalArrowDiagMinVisibleMs ||
            (!forceLog && now < _lastStaleExternalArrowDiagUtc.AddMilliseconds(StaleExternalArrowDiagIntervalMs)))
        {
            return;
        }

        _lastStaleExternalArrowDiagUtc = now;

        string observedBoard = string.IsNullOrWhiteSpace(observedFen)
            ? ""
            : GetBoardPosition(observedFen);
        string observedText = string.IsNullOrWhiteSpace(observedBoard)
            ? "none"
            : observedBoard;
        string arrowText = string.IsNullOrWhiteSpace(arrowBoard)
            ? "unknown"
            : arrowBoard;
        string pixelText = pixelChange == null
            ? "none"
            : $"cmp={pixelChange.IsComparable},changed={pixelChange.HasMeaningfulChange},px={pixelChange.ChangedPixels},ratio={pixelChange.ChangedRatio:F4},xor={pixelChange.MeanXor:F2}";
        string diffText = boardDiff == null
            ? "none"
            : $"squares={boardDiff.ChangedSquares},avg={boardDiff.AverageSquareDifference:F2},max={boardDiff.MaxSquareDifference:F2}";
        string trackedRectText = _lastTrackedBox.HasValue
            ? $"{_lastTrackedBox.Value.X},{_lastTrackedBox.Value.Y} {_lastTrackedBox.Value.Width}x{_lastTrackedBox.Value.Height}"
            : "none";
        string hwndText = _trackedHwnd == IntPtr.Zero
            ? "none"
            : $"0x{_trackedHwnd.ToInt64():X}";

        IntPtr foreground = IntPtr.Zero;
        try { foreground = WindowTracker.GetForegroundWindow(); } catch { }
        string foregroundText = foreground == IntPtr.Zero
            ? "none"
            : $"0x{foreground.ToInt64():X}";

        var metrics = BoardVisionDetector.GetNetworkMetricsSnapshot();
        int arrowCount = _currentMoveArrows?.Count ?? _externalOverlayArrowsCount;
        string message =
            $"arrows visible on unchanged external board for {visibleMs:F0}ms " +
            $"source={source} side={(_externalArrowPerspectiveBlack ? "b" : "w")} " +
            $"arrows={arrowCount} current={currentBoard} arrow={arrowText} observed={observedText} " +
            $"pixel={pixelText} diff={diffText} " +
            $"tracked={trackedRectText} hwnd={hwndText} foreground={foregroundText} " +
            $"vision={metrics.Transport},pkts={metrics.PacketCount},kbps={metrics.KilobytesPerSecond:F1},avgKb={metrics.AveragePacketKilobytes:F1}";

        Log($"[STALE] {message}");
        LogDiag("STALE", message);
    }

    private static bool ShouldForceStaleExternalFenProbe(
        string source,
        BoardVisionDetector.BoardPixelChangeInfo? pixelChange = null,
        BoardVisionDetector.BoardDiffInfo? boardDiff = null)
    {
        if (!_continuousAnalysisEnabled ||
            _currentFenIsAnalysisBoard ||
            IsActiveAnalysisBoardFen(_currentFEN) ||
            string.IsNullOrWhiteSpace(_currentFEN) ||
            !HasDisplayedOrCachedExternalArrows())
        {
            return false;
        }

        string currentBoard = GetBoardPosition(_currentFEN);
        if (string.IsNullOrWhiteSpace(currentBoard))
        {
            return false;
        }

        // A visible arrow can be perfectly valid for several seconds while a
        // player thinks. Only force the expensive remote/FEN read when the
        // local capture path has actual evidence that the board changed.
        bool hasVisualChangeEvidence =
            boardDiff is { ChangedSquares: > 0 } ||
            pixelChange is { IsComparable: true, HasMeaningfulChange: true };
        if (!hasVisualChangeEvidence)
        {
            LogStaleExternalArrowObservation(
                $"{source}-no-change",
                pixelChange: pixelChange,
                boardDiff: boardDiff);
            return false;
        }

        DateTime now = DateTime.UtcNow;
        DateTime visibleSinceUtc = GetExternalVisibleArrowSinceUtc();
        if (visibleSinceUtc == DateTime.MinValue)
            visibleSinceUtc = _lastConfirmedFenAtUtc;
        if (visibleSinceUtc == DateTime.MinValue ||
            (now - visibleSinceUtc).TotalMilliseconds < StaleExternalArrowDiagMinVisibleMs ||
            now < _lastStaleExternalFenProbeUtc.AddMilliseconds(StaleExternalFenProbeIntervalMs))
        {
            return false;
        }

        _lastStaleExternalFenProbeUtc = now;
        LogStaleExternalArrowObservation(
            $"{source}-force-fen",
            pixelChange: pixelChange,
            boardDiff: boardDiff,
            forceLog: true);
        return true;
    }

    private static bool ShouldForceExternalAnalysisFenHeartbeat(string source)
    {
        if (!_continuousAnalysisEnabled ||
            _currentFenIsAnalysisBoard ||
            IsActiveAnalysisBoardFen(_currentFEN) ||
            string.IsNullOrWhiteSpace(_currentFEN) ||
            !_lastTrackedBox.HasValue ||
            _orientationPromptVisible ||
            _menuExpanded)
        {
            return false;
        }

        DateTime now = DateTime.UtcNow;
        if (_lastConfirmedFenAtUtc == DateTime.MinValue)
            return false;

        double confirmedAgeMs = (now - _lastConfirmedFenAtUtc).TotalMilliseconds;
        // While the orientation-prompt coord-grace window is open, probe at a
        // much faster cadence AND bypass the min-confirmed-age gate: at puzzle
        // load the position confirms immediately, so confirmedAge is ~0 for the
        // entire grace - the age gate silently blocked every grace probe and
        // the coordinate oracle got ONE frame instead of four (field log
        // 2026-07-10: puzzles still prompting despite the live coord model).
        bool coordGraceActive = now < _orientationCoordGraceUntilUtc;
        int heartbeatIntervalMs = coordGraceActive
            ? OrientationCoordGraceProbeIntervalMs
            : ExternalAnalysisFenHeartbeatIntervalMs;
        if ((confirmedAgeMs < ExternalAnalysisFenHeartbeatMinConfirmedAgeMs && !coordGraceActive) ||
            now < _lastExternalAnalysisFenHeartbeatUtc.AddMilliseconds(heartbeatIntervalMs))
        {
            return false;
        }

        DateTime visibleSinceUtc = GetExternalVisibleArrowSinceUtc();
        bool hasCurrentArrows =
            _showingMoves &&
            ((_currentMoveArrows != null && _currentMoveArrows.Count > 0) || _externalOverlayArrowsCount > 0) &&
            IsSameArrowSourcePosition(_currentFEN) &&
            visibleSinceUtc != DateTime.MinValue;

        // A pending geometry-drift vote outranks the arrows-current skip: the
        // drift quorum needs a SECOND fen sample, but on a quiet board (same
        // FEN, diff re-baselined after an in-place board resize) no fen read
        // would otherwise run until the next move - leaving misaligned arrows
        // up for the rest of the think. Force the confirming probe; it is
        // rate-limited by the heartbeat interval like any other heartbeat.
        if (hasCurrentArrows && _geometryDriftStreak == 0)
        {
            return false;
        }

        _lastExternalAnalysisFenHeartbeatUtc = now;

        string arrowAgeText = visibleSinceUtc == DateTime.MinValue
            ? "none"
            : $"{(now - visibleSinceUtc).TotalMilliseconds:F0}ms";
        int arrowCount = _currentMoveArrows?.Count ?? _externalOverlayArrowsCount;
        var metrics = BoardVisionDetector.GetNetworkMetricsSnapshot();

        Log(
            $"[FEN] analysis heartbeat forcing external FEN probe " +
            $"source={source} board={GetBoardPosition(_currentFEN)} confirmedAge={confirmedAgeMs:F0}ms " +
            $"showing={_showingMoves} arrows={arrowCount} arrowAge={arrowAgeText} " +
            $"vision={metrics.Transport},pkts={metrics.PacketCount},kbps={metrics.KilobytesPerSecond:F1}");

        return true;
    }

    private static char GetOrientationPromptReferenceColor(string fen)
    {
        string boardPosition = GetBoardPosition(fen);
        char requestedColor = 'w';

        if (_continuousAnalysisEnabled)
            requestedColor = _analysisBothEnabled ? 'w' : GetRequestedAnalysisColor(fen);

        char otherColor = requestedColor == 'b' ? 'w' : 'b';

        if (BoardPositionHasReferencePawn(boardPosition, requestedColor))
            return requestedColor;

        if (BoardPositionHasReferencePawn(boardPosition, otherColor))
            return otherColor;

        return requestedColor;
    }

    private static bool HasReliableOrientationHistory(string boardPosition, bool isAnalysisBoard)
    {
        if (isAnalysisBoard)
            return _analysisBoardHasTrackedHistory;

        if (_externalOrientationLockedForCurrentGame)
            return true;

        if (_externalTrackedPositionCount >= 4)
            return true;

        return !string.IsNullOrWhiteSpace(_lastUserMoveFEN);
    }

    private static void TouchLruEntry(
        string key,
        Dictionary<string, LinkedListNode<string>> nodes,
        LinkedList<string> order)
    {
        if (nodes.TryGetValue(key, out LinkedListNode<string>? node))
        {
            if (node?.List == order)
            {
                order.Remove(node);
                order.AddLast(node);
            }
            else
            {
                nodes[key] = order.AddLast(key);
            }
        }
    }

    private static void AddOrUpdateLruEntry(
        string key,
        Dictionary<string, LinkedListNode<string>> nodes,
        LinkedList<string> order,
        int limit,
        Action<string>? onEvicted = null)
    {
        if (nodes.TryGetValue(key, out LinkedListNode<string>? existingNode))
        {
            if (existingNode?.List == order)
            {
                order.Remove(existingNode);
                order.AddLast(existingNode);
            }
            else
            {
                nodes[key] = order.AddLast(key);
            }
        }
        else
        {
            LinkedListNode<string> node = order.AddLast(key);
            nodes[key] = node;
        }

        while (order.Count > limit)
        {
            LinkedListNode<string>? oldest = order.First;
            if (oldest == null)
                break;

            order.RemoveFirst();
            nodes.Remove(oldest.Value);
            onEvicted?.Invoke(oldest.Value);
        }
    }

    private static bool IsOrientationPromptDismissed(string boardPosition)
    {
        lock (_orientationSync)
        {
            if (!_dismissedOrientationPrompts.Contains(boardPosition)) return false;
            TouchLruEntry(boardPosition, _dismissedOrientationPromptNodes, _dismissedOrientationPromptOrder);
            return true;
        }
    }

    private static void RememberDismissedOrientationPrompt(string boardPosition)
    {
        if (string.IsNullOrWhiteSpace(boardPosition)) return;
        lock (_orientationSync)
        {
            _dismissedOrientationPrompts.Add(boardPosition);
            AddOrUpdateLruEntry(
                boardPosition, _dismissedOrientationPromptNodes, _dismissedOrientationPromptOrder,
                DismissedOrientationPromptLimit, evicted => _dismissedOrientationPrompts.Remove(evicted));
        }
    }

    private static void RemoveDismissedOrientationPrompt(string boardPosition)
    {
        lock (_orientationSync)
        {
            _dismissedOrientationPrompts.Remove(boardPosition);
            if (_dismissedOrientationPromptNodes.Remove(boardPosition, out var node))
                _dismissedOrientationPromptOrder.Remove(node);
        }
    }

    private static void RememberManualOrientationOverride(string boardPosition, bool flipped)
    {
        if (string.IsNullOrWhiteSpace(boardPosition)) return;
        void Remember(string key)
        {
            _manualOrientationOverrides[key] = flipped;
            AddOrUpdateLruEntry(
                key, _manualOrientationOverrideNodes, _manualOrientationOverrideOrder,
                ManualOrientationOverrideLimit, evicted => _manualOrientationOverrides.Remove(evicted));
        }

        // Raw screen reads and canonical analysis positions use opposite keys on a flipped board.
        lock (_orientationSync)
        {
            Remember(boardPosition);
            Remember(Rotate180(boardPosition));
        }
    }

    private static bool TryGetManualOrientationOverride(string boardPosition, out bool flipped)
    {
        lock (_orientationSync)
        {
            if (!_manualOrientationOverrides.TryGetValue(boardPosition, out flipped)) return false;
            TouchLruEntry(boardPosition, _manualOrientationOverrideNodes, _manualOrientationOverrideOrder);
            return true;
        }
    }

    private static bool TryGetRecentAnalysisOrientation(string boardPosition, char referenceColor, out bool flipped)
    {
        lock (_orientationSync)
        {
            flipped = _recentOrientationDecisionFlipped;
            return DateTime.UtcNow < _recentOrientationDecisionUntilUtc &&
                _recentOrientationDecisionReferenceColor == referenceColor &&
                IsSparseExternalBoardPosition(boardPosition);
        }
    }

    private static bool CanPromptForOrientation(string boardPosition, bool isAnalysisBoard)
    {
        if (string.IsNullOrWhiteSpace(boardPosition))
            return false;

        if (!isAnalysisBoard && IsEmptyBoardPosition(boardPosition))
            return false;

        if (!isAnalysisBoard)
        {
            if (_boardLostFrames > 0 || _requestBoardRefresh || _invalidFenFrames > 0)
                return false;

            if (DateTime.UtcNow < _externalBoardGeometryUnstableUntilUtc)
                return false;
        }

        if (IsOrientationPromptDismissed(boardPosition))
            return false;

        if (_orientationPromptVisible)
            return false;

        return true;
    }

    private static Rectangle? GetOrientationPromptAnchorRect(bool isAnalysisBoard)
    {
        if (isAnalysisBoard)
        {
            if (!_analysisBoardScreenRect.IsEmpty)
                return _analysisBoardScreenRect;

            if (!_analysisBoardWindowScreenRect.IsEmpty)
                return _analysisBoardWindowScreenRect;
        }
        else if (_lastTrackedBox is Rect tracked)
        {
            return new Rectangle(tracked.X, tracked.Y, tracked.Width, tracked.Height);
        }

        return _settingsToolbar is { Visible: true } ? _settingsToolbar.Bounds : null;
    }

    private static bool HasUnresolvedOrientationPromptForCurrentPosition(string? fen = null)
    {
        if (!_orientationPromptVisible || string.IsNullOrWhiteSpace(_pendingOrientationPromptBoardPosition))
            return false;

        string targetFen = string.IsNullOrWhiteSpace(fen) ? _currentFEN : fen;
        if (string.IsNullOrWhiteSpace(targetFen))
            return false;

        return string.Equals(
            GetBoardPosition(targetFen),
            _pendingOrientationPromptBoardPosition,
            StringComparison.Ordinal);
    }

    private static void RequestOrientationPrompt(string boardPosition, char referenceColor, bool isAnalysisBoard)
    {
        lock (_orientationSync)
        {
            if (!CanPromptForOrientation(boardPosition, isAnalysisBoard) ||
                _manualOrientationOverrides.ContainsKey(boardPosition))
                return;
            _pendingOrientationPromptBoardPosition = boardPosition;
            _pendingOrientationPromptReferenceColor = referenceColor;
            _pendingOrientationPromptIsAnalysisBoard = isAnalysisBoard;
            _orientationPromptVisible = true;
        }

        _currentMoveArrows = null;
        _lastAnalysisVariations = null;
        _lastArrowSourceFEN = "";
        ClearExternalArrows(reason: "orientation prompt");
        CancelPendingAnalysis("orientation prompt");
        if (isAnalysisBoard)
            _analysisBoardController!.SetAnalysisBoardAnalysisStatus("Choose which way the selected pawns move.");

        TraceBoard($"prompt requested board={boardPosition} color={(referenceColor == 'b' ? "black" : "white")} source={(isAnalysisBoard ? "analysis" : "external")}");
        SetObstructingUiActive(true);

        Rectangle? anchorRect = GetOrientationPromptAnchorRect(isAnalysisBoard);
        TraceBoard($"prompt anchor={(anchorRect.HasValue ? anchorRect.Value.ToString() : "null")} source={(isAnalysisBoard ? "analysis" : "external")}");
        if (_orientationPromptHost?.TryShowPrompt(referenceColor, anchorRect) != true)
            OnOrientationPromptDismissed();
    }

    private static void OnOrientationPromptDirectionChosen(bool pawnsMoveUp)
    {
        string boardPosition;
        char referenceColor;
        bool isAnalysisBoard, flipped;
        lock (_orientationSync)
        {
            if (!_orientationPromptVisible) return;
            boardPosition = _pendingOrientationPromptBoardPosition;
            referenceColor = _pendingOrientationPromptReferenceColor;
            isAnalysisBoard = _pendingOrientationPromptIsAnalysisBoard;
            flipped = referenceColor == 'w' ? !pawnsMoveUp : pawnsMoveUp;
            if (isAnalysisBoard)
            {
                _recentOrientationDecisionFlipped = flipped;
                _recentOrientationDecisionReferenceColor = referenceColor;
                _recentOrientationDecisionUntilUtc = DateTime.UtcNow.AddMilliseconds(RecentOrientationDecisionWindowMs);
            }
            else
            {
                RememberExternalOrientation(flipped ? Rotate180(boardPosition) : boardPosition, flipped);
            }
            RememberManualOrientationOverride(boardPosition, flipped);
            RemoveDismissedOrientationPrompt(boardPosition);
            _pendingOrientationPromptBoardPosition = "";
            _orientationPromptVisible = false;
        }
        if (!isAnalysisBoard)
        {
            PinExternalBoardOrientation(flipped, "orientation prompt choice");
        }

        _orientationPromptHost?.Hide();
        SetObstructingUiActive(false);

        TraceBoard($"prompt accepted board={boardPosition} color={(referenceColor == 'b' ? "black" : "white")} up={pawnsMoveUp} flipped={flipped} source={(isAnalysisBoard ? "analysis" : "external")}");
        CancelPendingAnalysis("orientation chosen");

        if (isAnalysisBoard)
        {
            lock (_analysisBoardStateLock)
            {
                _analysisBoardIsFlipped = flipped;
            }

            if (_analysisBoardForm != null)
            {
                if (_analysisBoardForm.InvokeRequired)
                    _analysisBoardForm.BeginInvoke(new Action(() => _analysisBoardForm.SetBoardFlipped(flipped)));
                else
                    _analysisBoardForm.SetBoardFlipped(flipped);
            }

            _analysisBoardController!.SetAnalysisBoardAnalysisStatus("Waiting for engine lines...");
            _analysisBoardController!.TryQueueAnalysisBoardAnalysis(_analysisBoardController!.AnalysisSessionVersion);
        }
        else if (!_currentFenIsAnalysisBoard && !string.IsNullOrWhiteSpace(_currentFEN) &&
            string.Equals(GetBoardPosition(_currentFEN), boardPosition, StringComparison.Ordinal))
        {
            string correctedFen = flipped ? Rotate180(_currentFEN) : _currentFEN;
            _currentFEN = correctedFen;
            RefreshDisplayedArrows();
            ResetAnalysisSchedulingState();
            bool requestedPerspective = GetRequestedAnalysisPerspective(_currentFEN, _analysisIsBlackPerspective);
            TryQueueAnalysis(requestedPerspective, force: true);
            _analysisBoardController!.MirrorExternalFen(ApplyInferredExternalTurnToFen(_currentFEN), _externalBoardDetectedFlipped, force: true);
        }
    }

    private static void OnOrientationPromptDismissed()
    {
        bool analysisBoard;
        lock (_orientationSync)
        {
            if (!_orientationPromptVisible) return;
            analysisBoard = _pendingOrientationPromptIsAnalysisBoard;
            RememberDismissedOrientationPrompt(_pendingOrientationPromptBoardPosition);
            _pendingOrientationPromptBoardPosition = "";
            _orientationPromptVisible = false;
        }

        if (analysisBoard)
            _analysisBoardController!.SetAnalysisBoardAnalysisStatus("Orientation unresolved. Choose Flip if needed.");

        _orientationPromptHost?.Hide();
        SetObstructingUiActive(false);
        CancelPendingAnalysis("orientation dismissed");
    }

    // The coord sample's FEN is the RAW read (as the pieces appear on screen);
    // once a flip is resolved/locked, _currentFEN carries the corrected
    // placement - so a flipped board's sample must be matched against the
    // MIRROR of the current placement or re-pins die exactly where they
    // matter. Mirroring a FEN placement = reversing the whole string (row
    // order and within-row order both reverse; digit runs are single chars).
    private static bool CoordSamplePlacementMatches(string sampleFen, string boardPosition)
    {
        string samplePlacement = GetBoardPosition(sampleFen);
        if (string.IsNullOrEmpty(samplePlacement))
            return false;
        if (string.Equals(samplePlacement, boardPosition, StringComparison.Ordinal))
            return true;
        char[] mirrored = samplePlacement.ToCharArray();
        Array.Reverse(mirrored);
        return string.Equals(new string(mirrored), boardPosition, StringComparison.Ordinal);
    }

    // Defer the orientation modal for a NEW placement while the coordinate
    // oracle still has fresh chances (the modal pauses detection, so once it
    // shows, no coord read can ever rescue it). Keyed per placement: each new
    // board gets one grace window, then the prompt proceeds.
    private static bool ShouldDeferOrientationPromptForCoordGrace(string boardPosition, bool isAnalysisBoard)
    {
        if (isAnalysisBoard)
            return false;

        DateTime now = DateTime.UtcNow;
        if (!string.Equals(_orientationCoordGraceBoard, boardPosition, StringComparison.Ordinal))
        {
            _orientationCoordGraceBoard = boardPosition;
            _orientationCoordGraceUntilUtc = now.AddMilliseconds(OrientationCoordGraceMs);
            TraceBoard($"orientation prompt deferred {OrientationCoordGraceMs}ms for coord grace board={boardPosition}");
            return true;
        }

        return now < _orientationCoordGraceUntilUtc;
    }

    // Keep a confirmed canonical position per window (per tile in a grid).
    // No images or time-based guesses: a different puzzle must earn its own answer.
    private sealed record OrientationAnchor(IntPtr Window, Rect? Tile, string Fen, bool Flipped);
    private static readonly List<OrientationAnchor> _orientationAnchors = new();

    private static bool MatchesOrientationAnchor(OrientationAnchor entry)
    {
        if (entry.Window != _trackedHwnd || entry.Tile.HasValue != GridActive) return false;
        if (entry.Tile is not Rect tile) return true;
        var current = _boardOffsetInWindow;
        return Math.Abs(tile.X - current.X) < tile.Width / 3 &&
            Math.Abs(tile.Y - current.Y) < tile.Height / 3;
    }

    private static void RememberExternalOrientation(string canonicalFen, bool flipped)
    {
        if (_trackedHwnd == IntPtr.Zero || string.IsNullOrWhiteSpace(canonicalFen)) return;
        if (!canonicalFen.Contains(' ')) canonicalFen += " w - - 0 1";
        lock (_orientationSync)
        {
            _orientationAnchors.RemoveAll(MatchesOrientationAnchor);
            _orientationAnchors.Add(new(_trackedHwnd, GridActive ? _boardOffsetInWindow : null, canonicalFen, flipped));
            if (_orientationAnchors.Count > 32) _orientationAnchors.RemoveAt(0);
        }
    }

    private static bool TryResumeExternalOrientation(string rawBoard, out bool flipped)
    {
        flipped = false;
        if (_trackedHwnd == IntPtr.Zero || !IsSparseExternalBoardPosition(rawBoard)) return false;
        OrientationAnchor? anchor;
        lock (_orientationSync) anchor = _orientationAnchors.FindLast(MatchesOrientationAnchor);
        if (anchor == null) return false;
        string target = anchor.Flipped ? Rotate180(rawBoard) : rawBoard;
        string previous = GetBoardPosition(anchor.Fen);
        if (previous != target)
        {
            // Only pay for a bridge on reacquisition, not on the locked per-frame path.
            if (CountChangedBoardSquares(previous, target) is < 2 or > 8) return false;
            char first = GetSideToMove(anchor.Fen) ?? 'w';
            char other = first == 'w' ? 'b' : 'w';
            if (TryFindLegalTurnPath(anchor.Fen, target, first, 2) == null &&
                TryFindLegalTurnPath(anchor.Fen, target, other, 2) == null) return false;
        }
        lock (_orientationSync)
        {
            if (!MatchesOrientationAnchor(anchor) || !_orientationAnchors.Contains(anchor)) return false;
        }
        flipped = anchor.Flipped;
        return true;
    }

    private static bool TryResolveOrientationDecision(
        string fen,
        bool isAnalysisBoard,
        char referenceColor,
        out bool? detectedBoardFlipped,
        out bool authoritativeDecision,
        bool rawObservation = false)
    {
        detectedBoardFlipped = null;
        authoritativeDecision = false;

        string boardPosition = GetBoardPosition(fen);
        if (string.IsNullOrWhiteSpace(boardPosition))
            return true;

        // A position without both kings is a transient misread (video scene
        // transition, partial render) - a real game always has both. Never make
        // an orientation decision on one, and above all never PROMPT on one:
        // the junk read fades on the next frame but the modal stays, asking the
        // user about a position that never existed. Defer with no opinion.
        if (!isAnalysisBoard && !UCIEngine.IsFenStructurallySane(boardPosition, out _))
        {
            return true;
        }

        if (TryGetManualOrientationOverride(boardPosition, out bool manualFlipped))
        {
            detectedBoardFlipped = manualFlipped;
            authoritativeDecision = true;
            return true;
        }

        // Ground-truth orientation from the board's own rank coordinates, read
        // server-side and gated to 0% false-positive. It outranks every memory /
        // heuristic signal below (and self-heals a wrongly-locked orientation),
        // yielding only to an explicit manual override. Requires the coord read
        // to belong to THIS board (same placement) so a stale sample from the
        // previous position can never flip the current one. Absent coords fall
        // straight through to the existing pawn-structure heuristic / prompt.
        if (!isAnalysisBoard &&
            BoardVisionDetector.GetLastVisionCoordOrientation(maxAgeMs: 4000) is var coordReading &&
            coordReading.HasValue &&
            CoordSamplePlacementMatches(coordReading.Value.Fen, boardPosition))
        {
            detectedBoardFlipped = coordReading.Value.Flipped;
            // The caller applies and pins this ground-truth decision only after
            // geometry stability has been checked. Mutating display state here
            // used to let a transitional frame lock the wrong orientation.
            authoritativeDecision = true;
            TraceBoard(
                $"orientation coord-landmark board={boardPosition} flipped={coordReading.Value.Flipped} source=external");
            return true;
        }

        // A committed game orientation must also govern normalization. Letting
        // a non-authoritative structural guess rotate the canonical FEN while
        // the display setter rejected the same guess split position and screen
        // orientation into contradictory states. Manual and coordinate-ground-
        // truth decisions above may still correct the lock.
        if (!isAnalysisBoard && _externalOrientationLockedForCurrentGame)
        {
            detectedBoardFlipped = _externalBoardDetectedFlipped;
            TraceBoard($"orientation locked board={boardPosition} flipped={detectedBoardFlipped.Value} source=external");
            return true;
        }

        if (rawObservation && !isAnalysisBoard && TryResumeExternalOrientation(boardPosition, out bool resumed))
        {
            detectedBoardFlipped = resumed;
            authoritativeDecision = true;
            TraceBoard($"orientation resumed by legal continuity flipped={resumed}");
            return true;
        }

        if (!BoardPositionHasAnyPawn(boardPosition))
        {
            // Without pawns a 180-degree transform preserves move geometry.
            // Keep the existing projection; don't invent a permanent lock.
            detectedBoardFlipped = isAnalysisBoard ? _analysisBoardIsFlipped : _externalBoardDetectedFlipped;
            return true;
        }

        // A detector FEN doesn't establish whose turn it is. One checked king
        // is possible for either orientation; two checked kings never are.
        if (!isAnalysisBoard && IsSparseExternalBoardPosition(boardPosition) &&
            TryInferOrientationFromChecks(boardPosition) is bool legalFlip)
        {
            detectedBoardFlipped = legalFlip;
            return true;
        }

        // Structural pawn ordering is strong when available, but it remains a
        // heuristic and therefore belongs below explicit choices and the
        // coordinate-landmark oracle.
        if (!isAnalysisBoard &&
            TryInferExternalBoardFlippedFromOpposingPawnFiles(boardPosition, out int standardPawnFileConflicts, out int flippedPawnFileConflicts) is bool structuralFlipped)
        {
            detectedBoardFlipped = structuralFlipped;
            TraceBoard(
                $"orientation pawn-file invariant board={boardPosition} flipped={structuralFlipped} " +
                $"standardPawnFiles={standardPawnFileConflicts} flippedPawnFiles={flippedPawnFileConflicts} source=external");
            return true;
        }

        bool hasReliableHistory = HasReliableOrientationHistory(boardPosition, isAnalysisBoard);
        if (hasReliableHistory)
        {
            bool historicalFlipped = isAnalysisBoard ? _analysisBoardIsFlipped : _externalBoardDetectedFlipped;

            // External-board continuity is valuable, but if a fresh
            // non-ambiguous board assessment strongly disagrees with the
            // carried-over orientation, prefer the fresh assessment. This
            // prevents stale flip history from making W+B spectator mode
            // analyze obviously mirrored positions and draw pawns backward.
            if (!isAnalysisBoard)
            {
                OrientationAssessment? continuityAssessment = AssessExternalBoardOrientation(fen);
                bool? continuityInferredFlip = TryInferExternalBoardFlipped(fen, continuityAssessment);

                if (continuityAssessment != null &&
                    continuityInferredFlip.HasValue &&
                    continuityInferredFlip.Value != historicalFlipped &&
                    (continuityAssessment.AbsoluteScoreDelta >= 60 ||
                     continuityAssessment.StandardConflicts != continuityAssessment.FlippedConflicts))
                {
                    detectedBoardFlipped = continuityInferredFlip.Value;
                    TraceBoard(
                        $"orientation continuity overridden board={boardPosition} historical={historicalFlipped} " +
                        $"fresh={continuityInferredFlip.Value} standard={continuityAssessment.StandardScore}/{continuityAssessment.StandardConflicts} " +
                        $"flipped={continuityAssessment.FlippedScore}/{continuityAssessment.FlippedConflicts} source=external");
                    return true;
                }
            }

            detectedBoardFlipped = historicalFlipped;
            TraceBoard(
                $"orientation continuity board={boardPosition} flipped={detectedBoardFlipped.Value} " +
                $"source={(isAnalysisBoard ? "analysis" : "external")}");
            return true;
        }

        OrientationAssessment? assessment = AssessExternalBoardOrientation(fen);
        bool? inferredFlip = TryInferExternalBoardFlipped(fen, assessment);
        if (assessment != null)
        {
            TraceBoard(
                $"orientation raw={boardPosition} standard={assessment.StandardScore}/{assessment.StandardConflicts} " +
                $"flipped={assessment.FlippedScore}/{assessment.FlippedConflicts} chose={(inferredFlip.HasValue ? (inferredFlip.Value ? "flipped" : "standard") : "ambiguous")} " +
                $"source={(isAnalysisBoard ? "analysis" : "external")}");
        }

        // A king's location alone is poor evidence in a pawn ending. Require
        // corroboration from both armies before skipping a sparse-board prompt.
        if (inferredFlip.HasValue && (isAnalysisBoard || !IsSparseExternalBoardPosition(boardPosition) ||
            (boardPosition.Contains('P') && boardPosition.Contains('p') && assessment!.AbsoluteScoreDelta >= 80)))
        {
            detectedBoardFlipped = inferredFlip.Value;
            return true;
        }

        if (isAnalysisBoard && TryGetRecentAnalysisOrientation(boardPosition, referenceColor, out bool recentFlipped))
        {
            detectedBoardFlipped = recentFlipped;
            TraceBoard(
                $"orientation recent-carry board={boardPosition} flipped={recentFlipped} color={(referenceColor == 'b' ? "black" : "white")} " +
                $"source={(isAnalysisBoard ? "analysis" : "external")}");
            return true;
        }

        bool shouldPrompt = isAnalysisBoard
            ? _analysisBoardController!.AnalysisEnabled && !string.Equals(_analysisBoardController!.AnalysisMode, "OFF", StringComparison.OrdinalIgnoreCase)
            : _continuousAnalysisEnabled;

        if (!HasReliableOrientationHistory(boardPosition, isAnalysisBoard))
        {
            if (shouldPrompt)
            {
                if (ShouldDeferOrientationPromptForCoordGrace(boardPosition, isAnalysisBoard))
                    return false; // defer without the modal; fen reads keep flowing
                RequestOrientationPrompt(boardPosition, referenceColor, isAnalysisBoard);
                return false;
            }
        }

        detectedBoardFlipped = isAnalysisBoard ? _analysisBoardIsFlipped : _externalBoardDetectedFlipped;
        return true;
    }

    private static string NormalizeExternalDetectedFen(
        string fen,
        out bool? detectedBoardFlipped,
        out bool authoritativeOrientation)
    {
        bool rawInitialResolved = TryResolveExternalOrientationFromRawInitialFen(fen, out bool rawInitialFlipped);
        if (!TryResolveOrientationDecision(
                fen,
                isAnalysisBoard: false,
                GetOrientationPromptReferenceColor(fen),
                out detectedBoardFlipped,
                out authoritativeOrientation,
                rawObservation: true))
        {
            return fen;
        }

        string rawBoardPosition = GetBoardPosition(fen);
        bool hasManualOverride = TryGetManualOrientationOverride(rawBoardPosition, out _);
        if (rawInitialResolved && !hasManualOverride)
        {
            detectedBoardFlipped = rawInitialFlipped;
            authoritativeOrientation = true;
        }

        string normalizedFen = detectedBoardFlipped == true
            ? Rotate180(fen)
            : fen;
        NoteCurrentExternalBoardObservation(normalizedFen);
        return normalizedFen;
    }

    private static bool TryResolveExternalOrientationFromRawInitialFen(string rawFen, out bool flipped)
    {
        flipped = _externalBoardDetectedFlipped;

        string rawBoard = GetBoardPosition(rawFen);
        if (rawBoard == InitialBoardPosition)
        {
            flipped = false;
            return true;
        }

        if (rawBoard == InitialBoardPositionRotated)
        {
            flipped = true;
            return true;
        }

        return false;
    }

    private static bool PinExternalBoardOrientation(bool flipped, string reason)
    {
        bool changed = !_externalOrientationLockedForCurrentGame || _externalBoardDetectedFlipped != flipped;
        _externalBoardDetectedFlipped = flipped;
        _externalOrientationLockedForCurrentGame = true;
        _orientationConfirmStreakFlipped = flipped;
        _orientationConfirmStreakCount = OrientationLockStreakThreshold;
        SyncExternalDisplayOrientationState();

        if (changed)
        {
            TraceBoard($"orientation pinned: {reason}; flipped={flipped}");
            LogDiag("ORIENTATION", $"pinned {reason}; flipped={flipped}");
        }

        return changed;
    }

    private static bool? TryInferExternalBoardFlipped(string fen, OrientationAssessment? assessment = null)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return null;

        assessment ??= AssessExternalBoardOrientation(fen);
        if (assessment == null)
            return null;

        bool strongPreference =
            assessment.AbsoluteScoreDelta >= 40 ||
            assessment.StandardConflicts != assessment.FlippedConflicts;

        if (strongPreference)
        {
            return assessment.ScoreDelta > 0;
        }

        return null;
    }

    private static bool? TryInferOrientationFromChecks(string placement)
    {
        static bool? BothChecked(string board)
        {
            if (!Chess.ChessBoard.TryLoadFromFen(board + " w - - 0 1", out var state, Chess.AutoEndgameRules.All))
                return null;
            return state.WhiteKingChecked && state.BlackKingChecked;
        }
        bool? standard = BothChecked(placement);
        bool? flipped = BothChecked(Rotate180(placement));
        return standard.HasValue && flipped.HasValue && standard != flipped ? standard : null;
    }

    private static bool? TryInferExternalBoardFlippedFromOpposingPawnFiles(
        string boardPosition,
        out int standardConflicts,
        out int flippedConflicts)
    {
        standardConflicts = CountOpposingPawnFileOrderConflicts(boardPosition);
        string rotatedBoardPosition = Rotate180(boardPosition);
        flippedConflicts = CountOpposingPawnFileOrderConflicts(rotatedBoardPosition);

        if (standardConflicts == flippedConflicts)
        {
            // Passed pawns on another file can cancel an adjacent blocked pair.
            // Treat a clear majority of adjacent pairs as evidence, not a lock.
            if (standardConflicts == 0) return null;
            string cells = ExpandBoardPosition(boardPosition);
            int direction = 0;
            for (int i = 8; i < cells.Length; i++)
            {
                if (cells[i - 8] == 'p' && cells[i] == 'P') direction++;
                if (cells[i - 8] == 'P' && cells[i] == 'p') direction--;
            }
            return direction == 0 ? null : direction < 0;
        }

        return flippedConflicts < standardConflicts;
    }

    private static int CountOpposingPawnFileOrderConflicts(string boardPosition)
    {
        string[] rows = boardPosition.Split('/');
        if (rows.Length != 8)
            return int.MaxValue / 4;

        List<int>[] whitePawnRowsByFile = Enumerable.Range(0, 8).Select(_ => new List<int>()).ToArray();
        List<int>[] blackPawnRowsByFile = Enumerable.Range(0, 8).Select(_ => new List<int>()).ToArray();

        for (int rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        {
            int fileIndex = 0;
            foreach (char c in rows[rowIndex])
            {
                if (char.IsDigit(c))
                {
                    fileIndex += c - '0';
                    continue;
                }

                if (fileIndex is < 0 or > 7)
                    continue;

                if (c == 'P')
                    whitePawnRowsByFile[fileIndex].Add(rowIndex);
                else if (c == 'p')
                    blackPawnRowsByFile[fileIndex].Add(rowIndex);

                fileIndex++;
            }
        }

        int conflicts = 0;
        for (int file = 0; file < 8; file++)
        {
            List<int> whiteRows = whitePawnRowsByFile[file];
            List<int> blackRows = blackPawnRowsByFile[file];

            if (whiteRows.Count == 0 || blackRows.Count == 0)
                continue;

            int whiteFrontmost = whiteRows.Min();
            int blackRearmost = blackRows.Max();
            if (blackRearmost >= whiteFrontmost)
                conflicts++;
        }

        return conflicts;
    }
    private static bool CanAutoFlipExternalBoardByVisualDiff(string fen)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return false;

        return !IsSparseExternalBoardPosition(GetBoardPosition(fen));
    }

    private static OrientationAssessment? AssessExternalBoardOrientation(string fen)
    {
        string boardPosition = GetBoardPosition(fen);
        if (string.IsNullOrWhiteSpace(boardPosition))
            return null;

        int standardScore = ScoreBoardOrientation(boardPosition, out int standardConflicts);
        string rotatedBoardPosition = GetBoardPosition(Rotate180($"{boardPosition} w - - 0 1"));
        int flippedScore = ScoreBoardOrientation(rotatedBoardPosition, out int flippedConflicts);

        return new OrientationAssessment
        {
            StandardScore = standardScore,
            FlippedScore = flippedScore,
            StandardConflicts = standardConflicts,
            FlippedConflicts = flippedConflicts
        };
    }

    private static int ScoreBoardOrientation(string boardPosition, out int conflictCount)
    {
        conflictCount = 0;

        string[] rows = boardPosition.Split('/');
        if (rows.Length != 8)
        {
            conflictCount = int.MaxValue;
            return int.MinValue / 4;
        }

        List<int>[] whitePawnRowsByFile = Enumerable.Range(0, 8).Select(_ => new List<int>()).ToArray();
        List<int>[] blackPawnRowsByFile = Enumerable.Range(0, 8).Select(_ => new List<int>()).ToArray();

        int? whiteKingRow = null;
        int? blackKingRow = null;
        int whitePawnRowSum = 0;
        int blackPawnRowSum = 0;
        int whitePawnCount = 0;
        int blackPawnCount = 0;
        int whitePieceRowSum = 0;
        int blackPieceRowSum = 0;
        int whitePieceCount = 0;
        int blackPieceCount = 0;
        int score = 0;

        for (int rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        {
            int fileIndex = 0;
            foreach (char c in rows[rowIndex])
            {
                if (char.IsDigit(c))
                {
                    fileIndex += c - '0';
                    continue;
                }

                bool isWhite = char.IsUpper(c);
                char lower = char.ToLowerInvariant(c);

                if (lower == 'k')
                {
                    if (isWhite)
                        whiteKingRow = rowIndex;
                    else
                        blackKingRow = rowIndex;
                }

                if (isWhite)
                {
                    whitePieceRowSum += rowIndex;
                    whitePieceCount++;
                }
                else
                {
                    blackPieceRowSum += rowIndex;
                    blackPieceCount++;
                }

                if (lower == 'p')
                {
                    if (rowIndex == 0 || rowIndex == 7)
                    {
                        conflictCount++;
                        score -= 180;
                    }

                    if (isWhite)
                    {
                        whitePawnRowsByFile[fileIndex].Add(rowIndex);
                        whitePawnRowSum += rowIndex;
                        whitePawnCount++;
                    }
                    else
                    {
                        blackPawnRowsByFile[fileIndex].Add(rowIndex);
                        blackPawnRowSum += rowIndex;
                        blackPawnCount++;
                    }
                }

                fileIndex++;
            }
        }

        for (int file = 0; file < 8; file++)
        {
            List<int> whiteRows = whitePawnRowsByFile[file];
            List<int> blackRows = blackPawnRowsByFile[file];

            if (whiteRows.Count == 0 || blackRows.Count == 0)
                continue;

            int whiteFrontmost = whiteRows.Min();
            int blackRearmost = blackRows.Max();

            if (blackRearmost >= whiteFrontmost)
            {
                conflictCount++;
                score -= 1200;
            }
            else
            {
                score += 120;
            }
        }

        if (whiteKingRow.HasValue && blackKingRow.HasValue)
        {
            int gap = whiteKingRow.Value - blackKingRow.Value;
            if (gap > 0)
                score += Math.Min(24, gap * 6);
            else if (gap < 0)
                score -= Math.Min(24, Math.Abs(gap) * 6);
        }

        if (whitePawnCount > 0 && blackPawnCount > 0)
        {
            double whitePawnAverageRow = (double)whitePawnRowSum / whitePawnCount;
            double blackPawnAverageRow = (double)blackPawnRowSum / blackPawnCount;
            score += (int)Math.Round((whitePawnAverageRow - blackPawnAverageRow) * 10.0);
        }

        if (whitePieceCount > 0 && blackPieceCount > 0)
        {
            double whiteAverageRow = (double)whitePieceRowSum / whitePieceCount;
            double blackAverageRow = (double)blackPieceRowSum / blackPieceCount;
            score += (int)Math.Round((whiteAverageRow - blackAverageRow) * 4.0);
        }

        return score;
    }

}
