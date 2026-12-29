using Chess;
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private static readonly string[] ScanTitles = ["CM", "FM", "IM", "GM"];
    private sealed record Prediction(string Line, string Other, string AlternativeIdea, string Explanation);
    private sealed record Scene(string Heading, string Text, Position[] Focus, bool Arrow = false,
        string Detail = "", Prediction? Question = null, Position? Lost = null, Position[]? Link = null);
    private sealed record Tour(Scene[][] Routes, HistoryEntry[][] Lines, string Source, PlanComparison? Strategy = null);

    private static partial class PositionTutor
    {

        private sealed record Candidate(Attempt Move, HistoryEntry[] Line, string Reason,
            string Reply, string Outcome, double? Score, Position[]? Link = null);

        private sealed record Pressure(Position Partner, Position Target, string Why, string Defence);

        // A second attacker can make a previously harmless contact urgent. Check
        // the reply on its own board: it might interpose or add a new defender.
        private static Pressure? Convergence(ChessBoard root, ChessBoard after, Attempt a, HistoryEntry[] line)
        {
            if (a.San.StartsWith("O-") || after.IsEndGame || Checked(after)) return null;
            bool white = root.Turn == PieceColor.White;
            var targets = Squares.Where(p => At(after, p) != ' ' && char.IsUpper(At(after, p)) != white &&
                    Sees(after, a.To, p) && !Sees(root, a.From, p))
                .OrderByDescending(p => Value(At(after, p)));
            foreach (var target in targets)
            {
                var partners = Squares.Where(p => p != a.To && At(after, p) != ' ' &&
                    char.IsUpper(At(after, p)) == white && At(after, p) is not ('K' or 'k') &&
                    Sees(after, p, target)).OrderBy(p => Value(At(after, p))).ToArray();
                if (partners.Length == 0) continue;
                var partner = partners[0];
                string file = PositionToSquare(target);
                string link = $"{Name(At(after, partner))} on {PositionToSquare(partner)}";
                string why = $"Your {a.Piece} joins the {link} against {file}.";
                string defence = "";
                if (line.Length > 2 && line[2].LastMoveTo is Position block)
                {
                    var next = ChessBoard.LoadFromFen(line[2].Fen);
                    string reply = line[2].MoveText;
                    if (At(next, target) == At(after, target) && At(after, partner) == At(next, partner) &&
                        !Sees(next, partner, target) && Sees(after, partner, block))
                        defence = $"{reply} cuts the {link} off from {file}. Count the attackers again.";
                    else if (At(next, target) == At(after, target) && At(next, block) != ' ' && Sees(next, block, target))
                        defence = $"{reply} brings the {Name(At(next, block))} to the defence of {file}.";
                }
                return new(partner, target, why, defence);
            }
            return null;
        }

        private static Candidate Explain(LessonSet set, ChessBoard root, Attempt a, Reading? read)
        {
            HistoryEntry start = new() { Fen = set.Fen };
            var line = Continue([start], 0, [a.Uci])!;
            var after = ChessBoard.LoadFromFen(line[1].Fen, AutoEndgameRules.All);
            var played = root.Moves(false, true).First(m => ToUciMove(m) == a.Uci);
            string reason = GameIdea(root, after, played, line[1]);
            if (RimDevelopment(a))
            {
                int reach = Squares.Count(p => Sees(after, a.To, p));
                reason = $"An exception, not a development rule. From {PositionToSquare(a.To)} the knight reaches just {reach} squares. " + reason;
            }
            if (reason.Length == 0) reason = a.Ideas.MaxBy(i => i.Priority)!.Effect;
            if (after.IsEndGame)
                return new(a, line, reason, reason, reason, read?.Score);

            var reply = after.Moves(false, true).FirstOrDefault(m => FormatMoveText(m) == a.Counter);
            var rest = read?.Moves.Skip(1).ToArray() ?? (reply == null ? [] : new[] { ToUciMove(reply) });
            line = Continue(line, 1, rest) ?? line;
            string response = "";
            if (line.Length > 2)
            {
                var next = ChessBoard.LoadFromFen(line[2].Fen, AutoEndgameRules.All);
                var answer = after.Moves(false, true).First(m => FormatMoveText(m) == line[2].MoveText);
                string point = GameIdea(after, next, answer, line[2]);
                response = $"{SideName(after)} has {line[2].MoveText}. {point}";
            }
            string change = DecisionPoint(line);
            if (line.Length > 2 && At(root, a.From) is 'P' or 'p' && a.From.X == a.To.X &&
                Squares.Any(p => At(after, p) == (root.Turn == PieceColor.White ? 'p' : 'P') && Sees(after, a.To, p)))
            {
                string lever = BreakExample(root, root.Moves(false, true), a.From, a.To);
                if (lever.Length > 0 && !reason.Contains(lever.Trim())) reason += lever;
            }
            var pressure = Convergence(root, after, a, line);
            if (pressure != null && !RimDevelopment(a) && !played.IsPromotion)
            {
                reason = pressure.Why + " How can " + SideName(after) + " break that connection?";
                if (pressure.Defence != "") response = pressure.Defence;
            }
            return new(a, line, reason, response, change, read?.Score,
                pressure == null ? null : [pressure.Partner, pressure.Target]);
        }

        private static string DecisionPoint(HistoryEntry[] line)
        {
            // Trace the job of the original piece through the reply. Prefer what
            // the line demonstrates over an unrelated feature of the final board.
            if (line.Length < 4 || line[1].LastMoveTo is not Position target ||
                line[1].MoveText.StartsWith("O-") || line[2].LastMoveTo is not Position hit ||
                line[3].LastMoveFrom is not Position from || line[3].LastMoveTo is not Position to) return "";
            var a = ChessBoard.LoadFromFen(line[1].Fen);
            var b = ChessBoard.LoadFromFen(line[2].Fen);
            var c = ChessBoard.LoadFromFen(line[3].Fen);
            string square = PositionToSquare(target);
            string reply = line[2].MoveText, follow = line[3].MoveText;
            if (b[hit] == null || line[2].MoveText.StartsWith("O-")) return "";
            if (hit == target)
            {
                if (to == target) return $"On {reply}, {follow} recaptures with the {Name(At(b, from))}. " +
                    $"Compare its activity on {square} with the {Name(At(a, target))} it replaced.";
                if (line[3].MoveText.Contains('x') || Checked(c))
                    return $"{reply} takes the {Name(At(a, target))}, but look at {follow} before recapturing. " +
                        GameIdea(b, c, b.Moves(false, true).First(m => FormatMoveText(m) == follow), line[3]);
            }
            if (At(b, target) != At(a, target)) return "";
            if (Sees(b, hit, target))
            {
                if (from == target) return $"{reply} attacks the {Name(At(b, target))} on {square}. " +
                    $"{follow} moves it again. Was the first move worth that tempo?";
                if (At(c, target) == At(b, target) && Sees(c, to, target) && !Sees(b, from, target))
                    return $"After {reply} attacks {square}, {follow} adds a defender. You can fight for the square instead of retreating.";
            }
            if (from == target && At(b, to) != ' ' && !line[3].MoveText.StartsWith("O-"))
                return $"Look two moves ahead: {line[1].MoveText} puts the {Name(At(b, from))} on {square}. " +
                    $"After {reply}, it can take the {Name(At(b, to))} with {follow}.";
            if (from != target && At(c, target) == At(b, target) && Sees(c, target, to) &&
                line[1].LastMoveFrom is Position original &&
                !Sees(ChessBoard.LoadFromFen(line[0].Fen), original, to) && !line[3].MoveText.StartsWith("O-"))
                return $"Trace {line[1].MoveText} to {follow}. The {Name(At(c, target))} on {square} covers " +
                    $"{PositionToSquare(to)} when the {Name(At(c, to))} lands there.";
            return "";
        }

        public static async Task<Tour> BuildTour(LessonSet set, int planIndex, string? path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var root = ChessBoard.LoadFromFen(set.Fen, AutoEndgameRules.All);
            // Explicit scans may inspect a book position without replacing its opening page.
            if (set.Book != null) set = Read(set.Fen, -1, token);
            var plan = set.Plans[planIndex];
            bool touches(Attempt a) => plan.Squares.Contains(a.From) || plan.Squares.Contains(a.To);
            int priority(Attempt a) => a.Ideas.Max(i => i.Priority) + (touches(a) ? 42 : 0) +
                (plan.Squares.Contains(a.To) ? 12 : 0) - (a.Risk.Length > 0 ? 85 : 0);
            var ranked = set.Attempts.OrderByDescending(priority).ThenBy(a => a.Uci, StringComparer.Ordinal).ToArray();

            // Ask about the position the student sees, not just two preselected children.
            PlanComparison? strategy = null;
            var reads = await Search([root], path, token, 3, async (rows, probe) =>
            {
                strategy = await ComparePlans(set.Fen, rows, probe).ConfigureAwait(false);
            }).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var options = new List<Candidate>();
            foreach (var pv in reads ?? [])
            {
                var move = ranked.FirstOrDefault(a => pv.Moves.Length > 0 && a.Uci == pv.Moves[0]);
                if (move == null || options.Any(o => o.Move == move) || options.Count > 0 && RimDevelopment(move)) continue;
                options.Add(Explain(set, root, move, pv));
                if (options.Count == 2) break;
            }
            if (options.Count == 0)
            {
                Scene[] unavailable = [new("Position study", "No engine line available. Compare the legal moves on the board or retry with local Stockfish.", [])];
                return new([unavailable,unavailable,unavailable,unavailable], [], "Analysis unavailable");
            }
            var one = options[0];
            var first = one.Move;
            var child = ChessBoard.LoadFromFen(one.Line[1].Fen, AutoEndgameRules.All);
            string other = SideName(child);
            string sequence(Candidate c) => string.Join("  ", c.Line.Skip(1).Select(e => e.MoveText));
            Scene Arrow(string heading, Candidate c, string text, string detail = "") =>
                new(heading, text, [c.Move.From, c.Move.To], true, detail, Link: c.Link);
            string name = "Try ";
            var idea = Arrow(name + first.San, one, one.Reason, sequence(one) +
                (one.Outcome.Length == 0 ? "" : "\n" + one.Outcome));
            var map = new Scene("Evaluate " + first.San, $"What does {other} have after {first.San}? Look for a reply that changes the plan.", [first.From,first.To]);
            var activity = one.Link == null ? Influence(root, child, one) :
                Arrow("Where do the attacks meet?", one, one.Reason, one.Reply);
            var replies = new List<Scene>();
            // A reply belongs to a different position. Only replays may draw it, after advancing.
            if (one.Line.Length > 2)
            {
                string answer = one.Line[2].MoveText;
                var alternative = child.Moves(false, true).Where(m => FormatMoveText(m) != answer)
                    .OrderByDescending(m => m.IsCheck ? 12 : Value(At(child, m.NewPosition)) + (Centre.Contains(m.NewPosition) ? 2 : 0))
                    .FirstOrDefault();
                var prompt = Arrow($"Find {other}'s reply", one,
                    $"{set.Side} plays {first.San}. " + (one.Link == null ? "Which reply would you calculate first?" : one.Reason));
                if (alternative != null)
                {
                    var fork = ChessBoard.LoadFromFen(one.Line[1].Fen, AutoEndgameRules.All);
                    var step = Advance(fork, alternative);
                    var why = GameIdea(child, fork, alternative, step);
                    prompt = prompt with { Question = new(answer, FormatMoveText(alternative), why, one.Reply) };
                }
                replies.Add(prompt);
                replies.Add(Arrow($"After {first.San}", one, one.Reply, sequence(one)));
                if (one.Line.Length > 3)
                {
                    var before = ChessBoard.LoadFromFen(one.Line[2].Fen);
                    var follow = before.Moves(false, true).First(m => FormatMoveText(m) == one.Line[3].MoveText);
                    var reason = one.Outcome.Length > 0 ? one.Outcome :
                        GameIdea(before, ChessBoard.LoadFromFen(one.Line[3].Fen), follow, one.Line[3]);
                    replies.Add(Arrow($"Your next decision: {one.Line[3].MoveText}", one,
                        $"After {first.San} {answer}, look at {one.Line[3].MoveText}. {reason}", sequence(one)));
                }
            }
            else replies.AddRange([idea, map]);

            bool only = root.Moves(false, true).Length == 1;
            bool mating = Math.Abs(reads![0].Score) >= 100;
            Scene[] compare = strategy?.Scenes ?? (only || mating ? null : StudyPlan(set.Fen, reads)) ?? [new(only ? "Only legal move" : mating ? "Check the mating line" : "Engine line",
                only ? first.San + " is forced." : mating ? sequence(one) :
                "No verified plan comparison here. Study " + first.San + (one.Line.Length > 2 ? " against " + one.Line[2].MoveText : "") + ".",
                [first.From,first.To], true, Detail: sequence(one))];

            var danger = ranked.Where(a => a != first && !RimDevelopment(a) && a.Risk.Length > 0)
                .OrderByDescending(a => a.San.Contains('x')).ThenByDescending(a => a.San.EndsWith('+')).FirstOrDefault();
            var safety = new List<Scene>();
            if (danger != null && plan.Key.StartsWith("mate:")) safety.Add(new(plan.Title, plan.Evidence, plan.Squares));
            if (danger != null)
            {
                safety.Add(new($"Before you play {danger.San}", $"What can {other} take or threaten in return?",
                    [danger.From, danger.To], Detail: danger.Risk));
                safety.Add(new($"{danger.San} has a cost", danger.Risk, [danger.From, danger.To]));
            }
            else safety.Add(map);
            safety.Add(idea);
            if (one.Line.Length > 2) safety.Add(replies[1]);
            var activityRoute = new List<Scene> { map, activity, idea };
            string story = PlanStory(one.Line);
            if (story.Length != 0)
            {
                var bridge = Arrow("How the moves fit", one, story, sequence(one));
                safety[^1] = bridge;
                activityRoute.Add(bridge);
                replies[^1] = bridge;
            }
            Scene[][] routes = [safety.ToArray(), activityRoute.ToArray(), replies.ToArray(), compare];
            return new(routes, options.Select(o => o.Line).ToArray(),
                $"Stockfish  /  depth {reads[0].Depth}", strategy);
        }

        private static Scene Influence(ChessBoard before, ChessBoard after, Candidate candidate)
        {
            var a = candidate.Move;
            if (a.San.StartsWith("O-") || after.IsEndGame || a.San.Contains('='))
                return new(a.San, candidate.Reason, [a.From, a.To], true);
            bool mine(Position p) => char.IsUpper(At(after, p)) == (before.Turn == PieceColor.White);
            int weight(Position p) => At(after, p) == ' ' ? Centre.Contains(p) ? 4 : 0 :
                Value(At(after, p)) + (mine(p) ? 0 : 6);
            var gains = Squares.Where(p => p != a.From && Sees(after, a.To, p) && !Sees(before, a.From, p))
                .OrderByDescending(weight).Take(2).ToArray();
            var givesUp = Squares.Where(p => p != a.To && weight(p) > 0 && Sees(before, a.From, p) && !Sees(after, a.To, p))
                .OrderByDescending(weight).Take(1).ToArray();
            if (gains.Length == 0) return new(a.San, candidate.Reason, [a.From, a.To], true);
            string square(Position p) => (At(after, p) == ' ' ? "" : $"the {Name(At(after, p))} on ") + PositionToSquare(p);
            string gain = $"From {PositionToSquare(a.To)}, your {a.Piece} would cover {string.Join(" and ", gains.Select(square))}.";
            if (givesUp.Length > 0) gain += $" It would no longer cover {square(givesUp[0])}.";
            return new($"Trace the change after {a.San}", gain, [a.From, ..gains, ..givesUp],
                Detail: candidate.Reason, Lost: givesUp.Length > 0 ? givesUp[0] : null);
        }
    }

    private sealed partial class TutorPane
    {
        private readonly Button _scan, _backStep, _playScan, _forwardStep, _inspectA, _inspectB;
        private readonly Button[] _lenses, _predict;
        private readonly Button _expand;
        private bool _expanded;
        private string? _prediction;
        private readonly Label _dataLabel;
        private readonly System.Windows.Forms.Timer _tourClock = new() { Interval = 30 };
        private readonly Stopwatch _phase = new();
        private CancellationTokenSource? _loadingTour;
        private Tour? _tour;
        private int _lens = 3, _scene, _tourPlan = -1;
        private bool _scanning, _playing;
        private static readonly string[] LensNames = ["Safety", "Activity", "Replies", "Strategy"];
        private static readonly string[] Habits = [
            "Test your first instinct. Is there a forcing reply?",
            "What does your piece stop defending when it moves?",
            "Switch sides in your head. Try to spoil your own idea.",
            "Set your first choice aside. What does the alternative keep open?"
        ];
        private HistoryEntry[][] Replays => _lens == 3 && _tour!.Strategy is { } comparison ? comparison.Lines : _tour!.Lines;
        private Scene[] Route => _tour!.Routes[_lens];
        private string? LocalReviewEngine() => _host._analysisMode != "OFF" ? null :
            _host._analysisEngineManager.AvailableEngines.FirstOrDefault(e =>
                e.Source == EngineSource.Local && e.Type == EngineType.Stockfish && File.Exists(e.ExecutablePath))?.ExecutablePath;

        private void EndTour(bool forget)
        {
            _loadingTour?.Cancel();
            _loadingTour = null;
            _tourClock.Stop();
            _phase.Reset();
            _scanning = _playing = false;
            if (forget) _tour = null;
        }

        private async void ToggleTour()
        {
            if (_scanning || _loadingTour != null)
            {
                EndTour(false);
                AutoScrollPosition = Point.Empty;
                Render();
                _host.Invalidate(_host._boardRect);
                return;
            }
            if (_set == null || (_set.Book == null && _set.Plans.Length == 0) || _checking != null || _work != null) return;
            _pulse.Stop();
            _mapVisible = false;
            _host.Invalidate(_host._boardRect);
            if (_tour != null && _tourPlan == _planIndex && _tour.Source.StartsWith("Stockfish")) { StartLens(_lens); return; }
            var set = _set;
            var plan = _planIndex;
            string? path = LocalReviewEngine();
            using var work = _loadingTour = new CancellationTokenSource();
            var token = work.Token;
            Render();
            try
            {
                var tour = await Task.Run(() => PositionTutor.BuildTour(set, plan, path, token), token).ConfigureAwait(false);
                await OnBoard(token, () =>
                {
                    if (_loadingTour != work || _set != set) return;
                    _loadingTour = null;
                    _tour = tour;
                    _tourPlan = plan;
                    StartLens(_drill != null || set.Book != null ? 3 : Math.Clamp(Level - 1, 0, 3));
                });
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Debug.WriteLine($"Guided scan: {ex}");
                await OnBoard(token, () =>
                {
                    EndTour(true);
                    Render();
                    _note.Text = "Scan unavailable for this position.";
                    Arrange();
                });
            }
        }

        private void StartLens(int index)
        {
            if (_tour == null) return;
            _lens = index;
            _scanning = true;
            SetScene(0, index != 3);
        }

        private void SetScene(int index, bool play)
        {
            if (!_scanning) return;
            _scene = Math.Clamp(index, 0, Route.Length - 1);
            _playing = play;
            _prediction = null;
            _expanded = false;
            AutoScrollPosition = Point.Empty;
            _phase.Restart();
            _tourClock.Start();
            Render();
            _host.Invalidate(_host._boardRect);
        }

        private void PauseScan()
        {
            if (!_scanning) return;
            if (!_playing)
            {
                if (Route[_scene].Question != null && _scene + 1 < Route.Length) SetScene(_scene + 1, true);
                else SetScene(_scene == Route.Length - 1 ? 0 : _scene, true);
                return;
            }
            _playing = false;
            _tourClock.Stop();
            _phase.Stop();
            Render();
            _host.Invalidate(_host._boardRect);
        }

        private void TickTour()
        {
            if (!_scanning) { _tourClock.Stop(); return; }
            long ms = _phase.ElapsedMilliseconds;
            if (ms < 850) _host.Invalidate(_host._boardRect);
            else if (!_playing) { _tourClock.Stop(); _host.Invalidate(_host._boardRect); }
            else if (Route[_scene].Question != null || _expanded) PauseScan();
            else if (ms > Math.Clamp(2400 + 34 * Route[_scene].Text.Length, 4200, 13000))
            {
                if (_scene + 1 < Route.Length) SetScene(_scene + 1, true);
                else PauseScan();
            }
        }

        private bool CompareResults => _lens == 3 && _scene == 3 &&
            _tour?.Strategy is { Kind: not ("capture" or "break" or "counter") };

        private void InspectCandidate(int index)
        {
            if (!_scanning || _tour == null || index >= Replays.Length) return;
            if (_playing) PauseScan();
            var replay = new MoveReplay(_host, Replays[index]);
            if (CompareResults) replay.ShowResult();
            replay.Show(_host.TopLevelControl??_host);
        }

        private void PickReply(int index)
        {
            if (!_scanning) return;
            if (_lens == 3 && _scene == 0 && _tour?.Strategy != null) { SetScene(index+1,false); return; }
            if (Route[_scene].Question == null) return;
            _prediction = _predict[index].Text;
            _playing = false;
            Render();
        }

        private void ShowTour()
        {
            var tour = _tour!;
            var scene = Route[_scene];
            for (int i = 0; i < _lenses.Length; i++)
            {
                _lenses[i].Visible = true;
                Style(_lenses[i], i == _lens, _green);
            }
            _eyebrow.Text = $"{_set!.Side.ToUpperInvariant()} TO MOVE";
            _score.Text = $"{_scene + 1} / {Route.Length}";
            _title.Text = scene.Heading;
            _question.Text = scene.Text;
            _perspective.Text = _detail.Text = "";
            _backStep.Visible = _playScan.Visible = _forwardStep.Visible = true;
            _backStep.Enabled = _scene > 0;
            _forwardStep.Enabled = _scene + 1 < Route.Length;
            _playScan.Text = _playing ? "Pause" : _scene == Route.Length - 1 ? "Restart" :
                scene.Question != null && _prediction == null ? "Reveal" : "Play";
            _expand.Visible = scene.Detail.Length > 0;
            _expand.Text = _expanded ? "Less" : _scene == 0 && _lens == 3 && tour.Strategy?.Frame != null ? "Show example" : scene.Detail.Contains("  ") ? "Show line" : "Why?";
            if (_expanded) _detail.Text = scene.Detail;
            bool choose = _lens == 3 && _scene == 0 && tour.Strategy != null;
            if (choose)
            {
                for (int i = 0; i < _predict.Length; i++)
                {
                    _predict[i].Visible = true;
                    _predict[i].Text = "Test " + Replays[i][1].MoveText;
                    Style(_predict[i], false, _blue);
                }
            }
            else if (scene.Question is { } p)
            {
                bool reversed = StringComparer.Ordinal.Compare(p.Line, p.Other) > 0;
                foreach (var b in _predict)
                {
                    b.Visible = true;
                    b.Text = (b == _predict[0]) == reversed ? p.Other : p.Line;
                    Style(b, b.Text == _prediction, _blue);
                }
                if (_prediction != null)
                {
                    bool choseLine = _prediction == p.Line;
                    _detail.Text = (choseLine ? "You found the line. " : $"{p.Other}: {p.AlternativeIdea}\nCompare: ") + p.Explanation;
                }
            }
            _inspectA.Visible = !choose && Replays.Length > 0 && (scene.Question == null || _prediction != null);
            _inspectB.Visible = _inspectA.Visible && Replays.Length == 2 && (_lens == 3 ? tour.Strategy != null : _prediction != null);
            string inspect = CompareResults ? "Result: " : "Replay ";
            if (_inspectA.Visible) _inspectA.Text = inspect + Replays[0][1].MoveText;
            if (_inspectB.Visible) _inspectB.Text = inspect + Replays[1][1].MoveText;
            _method.Text = $"{LensNames[_lens]} practice    /    {tour.Source}";
            _scan.Text = "Back to coach";
            _bookText.Text = _lens == 3 && tour.Strategy?.Tested == true ? "Both lines checked by Stockfish. Examples, not forced lines." :
                _lens == 3 && Route.Length == 1 ? "" :
                _lens == 3 && tour.Strategy == null && Route.Length == 3 ? "One Stockfish line. Test what changes if the opponent deviates." :
                tour.Lines.Length == 0 ? "" : Habits[_lens];
        }

        private void DrawTour(Graphics g, int cell)
        {
            DrawScene(g, cell, Route[_scene], _playing && _phase.IsRunning ? Math.Min(1, _phase.ElapsedMilliseconds / 720f) : 1f);
        }

        private void DrawScene(Graphics g, int cell, Scene scene, float progress, bool secondary = false)
        {
            var squares = scene.Focus.Distinct().ToArray();
            if (squares.Length == 0 || _set == null) return;
            if (scene.Arrow && (squares.Length < 2 || _host._board[squares[0]]?.Color != _host._board.Turn ||
                _scanning && _selectedGame == null && !_host._board.Moves(false,true).Any(m => m.OriginalPosition == squares[0] && m.NewPosition == squares[1]))) return;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            PointF CentreOf(Position p) => _host.GetBoardSquareCenter(p, cell);
            using var back = new Pen(Color.FromArgb(180, 19, 34, 41), Math.Max(3, cell * .09f));
            using var ring = new Pen(_green, Math.Max(2, cell * .048f));
            if (scene.Link is [var partner, var target] && progress > .5f)
            {
                float t = (progress - .5f) * 2;
                PointF end = CentreOf(target);
                using var ray = new Pen(Color.FromArgb(230, 15, 73, 83), Math.Max(2, cell * .04f)) { DashStyle = DashStyle.Dash };
                foreach (var square in new[]{squares[1],partner})
                {
                    PointF start = CentreOf(square);
                    float dx = end.X - start.X, dy = end.Y - start.Y;
                    float inset = .36f * cell / MathF.Sqrt(dx * dx + dy * dy);
                    float part = inset + t * (1 - 2 * inset);
                    g.DrawLine(ray, start.X + dx * inset, start.Y + dy * inset, start.X + dx * part, start.Y + dy * part);
                }
                ring.Color = _gold;
                var focus = new RectangleF(end.X - cell * .415f, end.Y - cell * .415f, cell * .83f, cell * .83f);
                g.DrawArc(back, focus, -90, 360 * t);
                g.DrawArc(ring, focus, -90, 360 * t);
            }
            for (int i = 0; i < squares.Length; i++)
            {
                float t = Math.Clamp(progress * squares.Length - i, 0, 1);
                if (t <= 0) break;
                PointF p = CentreOf(squares[i]);
                ring.Color = secondary || squares[i] == scene.Lost ? _gold : i == 0 ? _green : _blue;
                float radius = cell * (.425f + .06f * (1 - t));
                var area = new RectangleF(p.X - radius, p.Y - radius, 2 * radius, 2 * radius);
                g.DrawArc(back, area, -90, 360 * t);
                g.DrawArc(ring, area, -90, 360 * t);
            }
            if (scene.Arrow && squares.Length >= 2)
            {
                PointF a = CentreOf(squares[0]), b = CentreOf(squares[1]);
                float dx = b.X - a.X, dy = b.Y - a.Y;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist > 0)
                {
                    float scale = .31f * cell / dist;
                    PointF start = new(a.X + dx * scale, a.Y + dy * scale);
                    float f = scale + (1 - 2 * scale) * progress;
                    using var arrow = new Pen(Color.FromArgb(222, secondary ? _gold : _blue), Math.Max(3, cell * .084f));
                    using var head = new AdjustableArrowCap(3.2f, 3.8f);
                    arrow.CustomEndCap = head;
                    g.DrawLine(arrow, start, new PointF(a.X + dx * f, a.Y + dy * f));
                }
            }
            g.Restore(state);
        }
    }
}
