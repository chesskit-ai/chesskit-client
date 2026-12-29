namespace ChessKit
{
    internal sealed record AutoMoveObservation(
        IntPtr Window, Rectangle WindowBounds, Rectangle BoardBounds,
        string Fen, string Move, bool Flipped, bool CanAct, bool PositionSettled = true, long CaptureGeneration = 0,
        string SuggestionFen = "", int Complexity = 50);

    internal sealed record AutoMoveTiming(bool Smooth = false, int TravelMs = 175,
        bool Adaptive = false, int EasyMs = 150, int ComplexMs = 1200, int VariationMs = 0)
    {
        internal AutoMoveTiming Normalized()
        {
            int easy = Math.Clamp(EasyMs, 0, 2000);
            return this with
            {
                TravelMs = Math.Clamp(TravelMs, 75, 350), EasyMs = easy,
                ComplexMs = Math.Clamp(ComplexMs, easy, 6000), VariationMs = Math.Clamp(VariationMs, 0, 500)
            };
        }

        internal int DelayFor(int score)
        {
            if (!Adaptive) return 0;
            int delay = EasyMs + (ComplexMs - EasyMs) * Math.Clamp(score, 0, 100) / 100;
            if (VariationMs > 0) delay += Random.Shared.Next(-VariationMs, VariationMs + 1);
            return Math.Clamp(delay, EasyMs, ComplexMs);
        }
    }

    internal interface IAutoMoveInput
    {
        bool IsReady(AutoMoveObservation observation);
        bool TryClick(AutoMoveObservation observation, Point point);
        bool TryMovePointer(AutoMoveObservation observation, Point point) => false;
        Point? FindPromotionChoice(AutoMoveObservation observation, Point destination) => null;
        bool TryChoosePromotion(AutoMoveObservation observation, Point destination, Point point) =>
            observation.BoardBounds.Contains(point) && TryClick(observation, point);
        Point CursorPosition { get; }
        string FailureReason => "";
        bool RequiresManualRecovery => false;
    }

    // The timer advances one stage at a time; no sleeps, input-holding worker,
    // or retry loop can outlive cancellation or a board/window change.
    internal sealed class AutoMoveController
    {
        private readonly IAutoMoveInput _input;
        private readonly Func<string, string, string?> _predict;
        private readonly Func<string, string, bool> _isReply;
        private readonly Action<string> _log;
        private AutoMoveObservation? _candidate;
        private AutoMoveObservation? _rejectedSuggestion;
        private DateTime _candidateSince;
        private int _delayMs;
        private DateTime _travelStarted;
        private Point _travelOrigin;
        private Point _travelLast;
        private DateTime _nextPickerCheck;
        private Point? _pickerChoice;
        private bool _pickerPrompted;
        private Point _pointerAnchor;
        private DateTime _pointerQuietSince;
        private DateTime _deadline;
        private string _expectedFen = "";
        private string _attemptedPosition = "";
        private string _lastWaitReason = "";
        private IntPtr _sessionWindow;
        private Point _source;
        private Point _target;
        private volatile Stage _stage;
        private AutoMoveObservation? _requestedMove;
        private DateTime _requestDeadline;
        private string _lastConfirmationObservation = "";
        private string _lastReplyObservation = "";
        private bool _lastReplyValid;
        private int _keyContextVersion;
        private enum Stage { Idle, SelectingSource, SourceClicked, AwaitingPromotion, AwaitingConfirmation }

        public bool Enabled { get; private set; }
        public AutoMoveMode Mode { get; private set; }
        internal AutoMoveTiming Timing { get; private set; } = new();
        internal bool AutoPromote { get; set; } = true;
        internal bool IsCompletingInput => _stage is Stage.SourceClicked or Stage.AwaitingPromotion;
        internal bool HasPendingInput => _stage != Stage.Idle;
        internal AutoMoveObservation? PendingObservation => _stage == Stage.Idle ? null : _candidate;
        internal int KeyContextVersion => Volatile.Read(ref _keyContextVersion);
        public event Action<bool, string>? EnabledChanged;
        public event Action<string>? MoveFailed;
        public event Action<string>? PromotionRequested;
        public event Action<AutoMoveObservation, string>? SuggestionRejected;

        public AutoMoveController(IAutoMoveInput input, Func<string, string, string?> predict,
            Func<string, string, bool> isReply, Action<string> log)
        {
            _input = input;
            _predict = predict;
            _isReply = isReply;
            _log = message =>
            {
                // In particular, a diagnostic sink failure after source input
                // must not strand the destination stage.
                try { log(message); } catch { }
            };
        }

        public void SetEnabled(bool enabled, string reason)
        {
            if (Enabled == enabled) return;
            string context = !enabled && _stage != Stage.Idle
                ? $"; stage={_stage}; move={_candidate?.Move}; expected={_expectedFen}; lastObservation={_lastConfirmationObservation}"
                : "";
            Enabled = enabled;
            Interlocked.Increment(ref _keyContextVersion);
            _candidate = null;
            _rejectedSuggestion = null;
            _stage = Stage.Idle;
            _expectedFen = "";
            _lastWaitReason = "";
            _sessionWindow = IntPtr.Zero;
            _travelStarted = default;
            _requestedMove = null;
            _lastConfirmationObservation = "";
            _lastReplyObservation = "";
            // Keep the Full Auto latch across off/on. Semi Auto can retry only
            // after a fresh, validated physical key press, never on its own.
            _log($"[AUTO] {(enabled ? "enabled" : "stopped")} (mode={Mode}): {reason}{context}");
            EnabledChanged?.Invoke(enabled, reason);
        }

        public void SetTiming(AutoMoveTiming timing)
        {
            var next = timing.Normalized();
            if (Timing == next) return;
            if (_stage != Stage.Idle) Stop("timing changed during input");
            _candidate = null;
            _travelStarted = default;
            Timing = next;
        }

        public void SetMode(AutoMoveMode mode)
        {
            if (!Enum.IsDefined(mode) || Mode == mode) return;
            SetEnabled(false, "mode changed");
            Mode = mode;
        }

        internal static bool IsBottomSideTurn(AutoMoveObservation observation) =>
            observation.Fen.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1) ==
                (observation.Flipped ? "b" : "w");

        // A press belongs to this ready move on this board only. No request is
        // retained while waiting for analysis, focus, or a different position.
        public bool RequestMove(AutoMoveObservation? observation, DateTime now) => RequestMove(observation, now, out _);

        public bool RequestMove(AutoMoveObservation? observation, DateTime now, out string reason)
        {
            reason = !Enabled || Mode != AutoMoveMode.SemiAuto ? "Semi Auto is not enabled" :
                _stage == Stage.AwaitingConfirmation ? "Waiting for board confirmation; retry after this attempt finishes" :
                _stage != Stage.Idle || _requestedMove != null ? "A move is already pending" :
                observation == null ? "No active external board" :
                !observation.CanAct || !observation.PositionSettled || string.IsNullOrWhiteSpace(observation.Move)
                    ? "Move suggestions are not ready" :
                !_input.IsReady(observation) ? "Check board focus and release mouse buttons / modifiers" : "";
            if (reason.Length != 0 || observation == null) return false;
            _requestedMove = observation;
            _rejectedSuggestion = null;
            Interlocked.Increment(ref _keyContextVersion);
            _requestDeadline = now.AddMilliseconds(750);
            _candidate = null;
            _log($"[AUTO] semi-auto {(Position(observation.Fen) == _attemptedPosition ? "retry" : "press")} accepted: " +
                $"{observation.Move}; fen={observation.Fen}; flipped={observation.Flipped}");
            return true;
        }

        public void Tick(AutoMoveObservation? observation, DateTime now, bool stopRequested = false)
        {
            if (!Enabled) return;
            if (stopRequested) { Stop("Escape pressed"); return; }
            if (_stage == Stage.SelectingSource) return;
            if (observation != null && _sessionWindow != IntPtr.Zero && observation.Window != _sessionWindow)
            {
                Stop("tracked board switched to another window");
                return;
            }
            if (observation != null && _candidate != null && observation.CaptureGeneration != _candidate.CaptureGeneration)
            {
                Stop("screen capture interrupted the move");
                return;
            }

            if (_stage == Stage.AwaitingPromotion)
            {
                AdvancePromotion(observation, now);
                return;
            }

            if (_stage == Stage.AwaitingConfirmation)
            {
                string observedBoard = observation == null ? "" : Placement(observation.Fen);
                bool piecesChanged = observedBoard.Length > 0 && observedBoard != Placement(_attemptedPosition);
                if (IsConfirmedMove(observation))
                {
                    CompleteMove(observation!);
                }
                else
                {
                    string sample = $"{observation?.Fen ?? "none"}|settled={observation?.PositionSettled == true}";
                    if (sample != _lastConfirmationObservation)
                    {
                        _lastConfirmationObservation = sample;
                        _log($"[AUTO] waiting for sent move {_candidate!.Move}: piecesChanged={piecesChanged} " +
                            $"expected={_expectedFen}; observed={sample}");
                    }
                    if (Mode == AutoMoveMode.SemiAuto && observation?.PositionSettled == true && piecesChanged)
                        FailMove("board advanced differently; previous key press cancelled");
                    else if (now >= _deadline)
                        FailMove(piecesChanged
                            ? "sent move did not match the confirmed board; no retry sent"
                            : "move was not confirmed; no retry sent");
                }
                return;
            }

            if (_stage == Stage.SourceClicked)
            {
                // A changed board before destination input cancels the attempt;
                // selection feedback must never count as a completed move.
                if (now >= _deadline.AddMilliseconds(500 + (Timing.Smooth ? Timing.TravelMs : 0)))
                {
                    FailMove($"input sequence timed out ({(now - _deadline).TotalMilliseconds:0}ms past destination deadline)");
                    return;
                }
                string interruption = observation == null ? "active board unavailable" :
                    Mode == AutoMoveMode.FullAuto && !IsBottomSideTurn(observation) ? "bottom side is no longer to move" :
                    observation.Window != _candidate!.Window ? "tracked window changed" :
                    observation.WindowBounds != _candidate.WindowBounds ? "window moved or resized" :
                    observation.BoardBounds != _candidate.BoardBounds ? "board geometry changed" :
                    observation.Flipped != _candidate.Flipped ? "board orientation changed" :
                    Position(observation.Fen) != _attemptedPosition ? "confirmed pieces or turn changed" :
                    !_input.IsReady(observation) ? "input not ready: " + _input.FailureReason : "";
                if (interruption.Length > 0)
                {
                    _lastConfirmationObservation = $"{observation?.Fen ?? "none"}; window={observation?.Window}; board={observation?.BoardBounds}";
                    FailMove("destination cancelled: " + interruption);
                    return;
                }
                if (now < _deadline) return;
                if (observation == null) return;
                Point currentPointer = _input.CursorPosition;
                if (!PointerNear(currentPointer, _travelStarted == default ? _source : _travelLast, PointerTolerance(observation)))
                {
                    _lastConfirmationObservation = $"cursor={currentPointer}; source={_source}; target={_target}; fen={observation.Fen}";
                    FailMove("mouse moved away from the selected square");
                    return;
                }
                if (!AdvancePointer(observation, _target, now)) return;
                if (!_input.TryClick(observation, _target)) { FailMove("destination click failed: " + _input.FailureReason); return; }
                if (_candidate!.Move.Length == 5)
                {
                    _stage = Stage.AwaitingPromotion;
                    _deadline = now.AddSeconds(12);
                    _nextPickerCheck = now.AddMilliseconds(100);
                    _pickerChoice = null;
                    _pickerPrompted = false;
                    _log($"[AUTO] promotion {_candidate.Move}: waiting for board or picker");
                    return;
                }
                _stage = Stage.AwaitingConfirmation;
                _deadline = now.AddSeconds(3);
                _log($"[AUTO] sent {_candidate!.Move}; awaiting board confirmation");
                return;
            }

            if (Mode == AutoMoveMode.SemiAuto)
            {
                if (_requestedMove == null) return;
                if (now >= _requestDeadline || observation == null || !observation.CanAct ||
                    !SameBoard(_requestedMove, observation) ||
                    Position(_requestedMove.Fen) != Position(observation.Fen) || !_input.IsReady(observation))
                {
                    FailMove("key press expired or board/input changed before the move");
                    return;
                }
                observation = _requestedMove;
            }

            string waitReason = observation == null ? "no active external board" :
                Mode == AutoMoveMode.FullAuto && !IsBottomSideTurn(observation) ? "waiting for bottom side to move" :
                !observation.CanAct || string.IsNullOrWhiteSpace(observation.Move) ? "waiting for confirmed position / selected-side engine result" :
                !observation.PositionSettled ? "waiting for settled board" :
                Mode == AutoMoveMode.FullAuto && Position(observation.Fen) == _attemptedPosition ? "position already attempted; awaiting a new position" :
                IsRejectedSuggestion(observation) ? "discarded suggestion; waiting for a validated replacement" :
                !_input.IsReady(observation) ? "board focus or input not ready" : "";
            if (waitReason.Length > 0)
            {
                _travelStarted = default;
                _candidate = null;
                if (_lastWaitReason != waitReason)
                {
                    _lastWaitReason = waitReason;
                    _log($"[AUTO] paused: {waitReason}");
                }
                return;
            }
            _lastWaitReason = "";
            if (observation == null) return;
            _sessionWindow = observation.Window;
            if (_candidate == null || !SameBoard(_candidate, observation) ||
                Position(_candidate.Fen) != Position(observation.Fen) || _candidate.Move != observation.Move)
            {
                _candidate = observation;
                _candidateSince = now;
                _delayMs = Mode == AutoMoveMode.FullAuto ? Timing.DelayFor(observation.Complexity) : 0;
                _travelStarted = default;
                _pointerAnchor = _input.CursorPosition;
                _pointerQuietSince = now;
                return;
            }
            Point pointer = _input.CursorPosition;
            if (_travelStarted != default && !PointerNear(pointer, _travelLast, PointerTolerance(observation)))
            {
                FailMove("pointer moved during travel to source");
                return;
            }
            if (_travelStarted == default && !PointerNear(pointer, _pointerAnchor, Math.Clamp(Math.Min(observation.BoardBounds.Width, observation.BoardBounds.Height) / 64, 4, 12)))
            {
                _pointerAnchor = pointer;
                _pointerQuietSince = now;
            }
            if (now < _candidateSince.AddMilliseconds(180 + _delayMs) || now < _pointerQuietSince.AddMilliseconds(120)) return;

            if (!TryGetPoints(observation, out _source, out _target))
            {
                RejectSuggestion(observation, "invalid move coordinates or board bounds");
                return;
            }
            string? predicted = _travelStarted == default || _candidate.Fen != observation.Fen
                ? _predict(observation.Fen, observation.Move) : _expectedFen;
            if (predicted == null)
            {
                RejectSuggestion(observation, "move is not legal for the confirmed FEN");
                return;
            }
            _expectedFen = predicted;
            if (!AdvancePointer(observation, _source, now)) return;
            _rejectedSuggestion = null;
            _lastReplyObservation = "";
            _deadline = now.AddMilliseconds(80);
            // Publish before SendInput can repaint selection highlights. The
            // vision worker must not infer our move from those changed squares.
            _stage = Stage.SelectingSource;
            Interlocked.Increment(ref _keyContextVersion);
            if (!_input.TryClick(observation, _source)) { FailMove("source click failed: " + _input.FailureReason); return; }
            _attemptedPosition = Position(observation.Fen);
            _stage = Stage.SourceClicked;
            _log($"[AUTO] selected {observation.Move[..2]} (move={observation.Move}, flipped={observation.Flipped}); " +
                $"source={_source}; target={_target}; board={observation.BoardBounds}; fen={observation.Fen}; " +
                $"delayMs={_delayMs}; complexity={_candidate.Complexity}; travelMs={(Timing.Smooth ? Timing.TravelMs : 0)}");
        }

        private static int PointerTolerance(AutoMoveObservation observation) =>
            Math.Clamp(Math.Min(observation.BoardBounds.Width, observation.BoardBounds.Height) / 32, 8, 24);

        private bool AdvancePointer(AutoMoveObservation observation, Point end, DateTime now)
        {
            if (!Timing.Smooth) return true;
            if (_travelStarted == default)
            {
                _travelOrigin = _travelLast = _input.CursorPosition;
                if (_travelOrigin == end) return true;
                _travelStarted = now;
                return false;
            }
            double elapsed = (now - _travelStarted).TotalMilliseconds;
            if (elapsed < 0 || elapsed > Timing.TravelMs + 250)
            {
                FailMove("pointer travel interrupted");
                return false;
            }
            double t = elapsed / Timing.TravelMs;
            if (t >= 1)
            {
                _travelStarted = default;
                return true;
            }
            // Smoothstep, driven by elapsed time, not the number of timer ticks.
            double fraction = t * t * (3 - 2 * t);
            int Interpolate(int from, int to) => (int)Math.Round(from + (to - from) * fraction);
            var next = new Point(Interpolate(_travelOrigin.X, end.X), Interpolate(_travelOrigin.Y, end.Y));
            if (next != _travelLast && !_input.TryMovePointer(observation, next))
            {
                FailMove("pointer travel failed: " + _input.FailureReason);
                return false;
            }
            _travelLast = next;
            return false;
        }

        private void AdvancePromotion(AutoMoveObservation? observation, DateTime now)
        {
            var pending = _candidate!;
            if (observation != null && !SameBoard(pending, observation))
            {
                Stop("board geometry or orientation changed during promotion");
                return;
            }
            if (IsConfirmedMove(observation))
            {
                CompleteMove(observation!);
                return;
            }
            if (now >= _deadline)
            {
                Stop("promotion not confirmed; check the board before resuming");
                return;
            }
            if (observation != null && observation.PositionSettled &&
                Placement(observation.Fen) != Placement(_attemptedPosition) && Placement(observation.Fen) != Placement(_expectedFen))
            {
                _lastConfirmationObservation = observation.Fen;
                Stop("promotion produced a different position; no retry sent");
                return;
            }
            if (_pickerPrompted) return;
            if (observation == null)
            {
                _pickerChoice = null;
                // Wait out a missing snapshot only while focus, position and
                // pointer are still safe. Never click using the old snapshot.
                if (AutoPromote && now < _deadline.AddSeconds(-10) &&
                    _input.IsReady(pending) && PointerNear(_input.CursorPosition, _target, PointerTolerance(pending)))
                    return;
                Prompt("board unavailable");
                return;
            }
            if (now < _nextPickerCheck) return;
            _nextPickerCheck = now.AddMilliseconds(65);
            // An auto-queen site may already be updating the board. Never click
            // by time alone. Once the user takes over, only observe the result.
            if (AutoPromote && Position(observation.Fen) == _attemptedPosition &&
                _input.IsReady(observation) && PointerNear(_input.CursorPosition, _target, PointerTolerance(observation)) &&
                now < _deadline.AddSeconds(-10))
            {
                Point? match = _input.FindPromotionChoice(observation, _target);
                if (match is Point point && point == _pickerChoice && observation.WindowBounds.Contains(point))
                {
                    if (!_input.IsReady(observation) || !PointerNear(_input.CursorPosition, _target, PointerTolerance(observation)))
                    {
                        Prompt("pointer or focus changed");
                        return;
                    }
                    if (!_input.TryChoosePromotion(observation, _target, point))
                    {
                        Stop("promotion choice failed: " + _input.FailureReason);
                        return;
                    }
                    _stage = Stage.AwaitingConfirmation;
                    _deadline = now.AddSeconds(3);
                    _log($"[AUTO] promotion {pending.Move}: selected verified choice at {point}");
                    return;
                }
                _pickerChoice = match;
                return;
            }
            Prompt(!AutoPromote ? "auto-promote off" : now >= _deadline.AddSeconds(-10) ? "picker not recognized" :
                Position(observation.Fen) != _attemptedPosition ? "position changed" : "pointer or focus changed");

            void Prompt(string reason)
            {
                _pickerPrompted = true;
                string piece = char.ToLowerInvariant(pending.Move[4]) switch
                {
                    'q' => "queen", 'r' => "rook", 'b' => "bishop", _ => "knight"
                };
                _log($"[AUTO] promotion {pending.Move}: waiting for manual choice or board update ({reason})");
                PromotionRequested?.Invoke($"Promotion: choose {piece} on {pending.Move[2..4]} if prompted");
            }
        }

        private void Stop(string reason) => SetEnabled(false, reason);

        private bool IsRejectedSuggestion(AutoMoveObservation observation) =>
            _rejectedSuggestion is { } rejected && SameBoard(rejected, observation) &&
            rejected.Fen == observation.Fen && rejected.Move == observation.Move;

        private void RejectSuggestion(AutoMoveObservation observation, string reason)
        {
            _travelStarted = default;
            // No input has been sent, so this is not a failed mouse attempt.
            // Quarantine this exact suggestion instead of disarming or retrying it.
            _rejectedSuggestion = observation;
            _candidate = null;
            _requestedMove = null;
            _expectedFen = "";
            Interlocked.Increment(ref _keyContextVersion);
            _log($"[AUTO] suggestion rejected: {reason}; mode={Mode}; move={observation.Move}; " +
                $"fen={observation.Fen}; suggestionFen={observation.SuggestionFen}; window={observation.Window}; " +
                $"board={observation.BoardBounds}; flipped={observation.Flipped}; capture={observation.CaptureGeneration}; no input sent");
            SuggestionRejected?.Invoke(observation, reason);
        }

        private bool IsConfirmedMove(AutoMoveObservation? observation) =>
            observation?.PositionSettled == true && _candidate != null &&
            Placement(observation.Fen) != Placement(_attemptedPosition) &&
            ((Placement(observation.Fen) == Placement(_expectedFen) && Side(observation.Fen) == Side(_expectedFen)) ||
             (Side(observation.Fen) == Side(_candidate.Fen) && IsConfirmedReply(observation.Fen)));

        private void CompleteMove(AutoMoveObservation observation)
        {
            _log($"[AUTO] confirmed {_candidate!.Move}; stage={_stage}; observed={observation.Fen}");
            Interlocked.Increment(ref _keyContextVersion);
            _stage = Stage.Idle;
            _candidate = null;
            _requestedMove = null;
            _expectedFen = "";
            _lastConfirmationObservation = "";
            _lastWaitReason = "";
        }

        private void FailMove(string reason)
        {
            _travelStarted = default;
            if (Mode != AutoMoveMode.SemiAuto || _input.RequiresManualRecovery)
            {
                Stop(reason);
                return;
            }
            _log($"[AUTO] failed: {reason}; stage={_stage}; move={_candidate?.Move ?? _requestedMove?.Move}; " +
                $"expected={_expectedFen}; observed={_lastConfirmationObservation}; waiting for a new key press");
            Interlocked.Increment(ref _keyContextVersion);
            _stage = Stage.Idle;
            _candidate = null;
            _requestedMove = null;
            _expectedFen = "";
            _lastConfirmationObservation = "";
            _lastWaitReason = "";
            MoveFailed?.Invoke(reason + "; press again to retry");
        }

        private static bool PointerNear(Point a, Point b, int tolerance) =>
            Math.Abs((long)a.X - b.X) <= tolerance && Math.Abs((long)a.Y - b.Y) <= tolerance;

        private bool IsConfirmedReply(string fen)
        {
            string key = Placement(fen) + " " + Side(fen);
            if (key != _lastReplyObservation)
            {
                _lastReplyObservation = key;
                _lastReplyValid = _isReply(_expectedFen, fen);
            }
            return _lastReplyValid;
        }

        private static bool SameBoard(AutoMoveObservation a, AutoMoveObservation b) =>
            a.Window == b.Window && a.WindowBounds == b.WindowBounds &&
            a.BoardBounds == b.BoardBounds && a.Flipped == b.Flipped && a.CaptureGeneration == b.CaptureGeneration;

        private static string Placement(string fen) => fen.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        private static string? Side(string fen) => fen.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);
        // Vision can normalize counters, castling and en-passant metadata without
        // changing the visible pieces or turn. Legal prediction still uses full FEN.
        private static string Position(string fen) => string.Join(' ', fen.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2));

        internal static bool TryGetPoints(AutoMoveObservation observation, out Point source, out Point target)
        {
            source = target = Point.Empty;
            string move = observation.Move;
            var board = observation.BoardBounds;
            if (board.Width < 80 || board.Height < 80 || move.Length is not (4 or 5) ||
                (move.Length == 5 && (move[3] is not ('1' or '8') || !"qrbn".Contains(char.ToLowerInvariant(move[4])))) ||
                !Square(move[0], move[1], out int fromFile, out int fromRank) ||
                !Square(move[2], move[3], out int toFile, out int toRank) ||
                (fromFile == toFile && fromRank == toRank)) return false;
            source = Center(fromFile, fromRank);
            target = Center(toFile, toRank);
            return board.Contains(source) && board.Contains(target);

            Point Center(int file, int rank) => new(
                board.Left + (int)(((observation.Flipped ? 7 - file : file) + 0.5) * board.Width / 8),
                board.Top + (int)(((observation.Flipped ? rank : 7 - rank) + 0.5) * board.Height / 8));
            static bool Square(char file, char rank, out int f, out int r)
            {
                f = file - 'a'; r = rank - '1';
                return (uint)f < 8 && (uint)r < 8;
            }
        }
    }
}
