using Chess;
using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private sealed record PlayedGame(string Title, int Played, int Total, string Player, int Rating,
        string Opponent, string Date, int Ply, Uri Source, HistoryEntry[] Line, string Comment)
    {
        public string Move => Line[1].MoveText;
    }

    private static partial class PositionTutor
    {
        private static readonly Lazy<MatchIndex> Matches = new(() => new MatchIndex());

        // Only the first position of each compressed block is resident. The archive
        // stream is shared by overlapping Observe tasks, never the active board.
        private sealed class MatchIndex
        {
            private readonly ZipArchive _archive;
            private readonly string[] _starts;
            private readonly Lock _gate = new();

            public MatchIndex()
            {
                var asm = typeof(AnalysisBoardForm).Assembly;
                var name = asm.GetManifestResourceNames().Single(s => s.EndsWith(".lichess_openings.decisions.zip"));
                _archive = new ZipArchive(asm.GetManifestResourceStream(name)!, ZipArchiveMode.Read);
                _starts = _archive.Entries.Select(e => e.FullName.Replace('_', '/')).ToArray();
            }

            public string? Find(string key)
            {
                int i = Array.BinarySearch(_starts, key, StringComparer.Ordinal);
                if (i < 0) i = ~i - 1;
                if (i < 0) return null;
                string prefix = key + "\t";
                lock (_gate)
                {
                    using var reader = new StreamReader(_archive.Entries[i].Open());
                    while (reader.ReadLine() is { } row)
                        if (row.StartsWith(prefix, StringComparison.Ordinal)) return row[prefix.Length..];
                }
                return null;
            }
        }

        public static PlayedGame[] GamesAt(string fen, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var board = ChessBoard.LoadFromFen(fen, AutoEndgameRules.All);
            if (board.IsEndGame) return [];
            var moves = board.Moves(false, true);
            string? data = Matches.Value.Find(Key(fen, moves));
            if (data == null) return [];
            using var json = JsonDocument.Parse(data);
            var results = new List<PlayedGame>();
            foreach (var row in json.RootElement.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                string title = row[0].GetString()!;
                int ply = row[7].GetInt32();
                if (!ScanTitles.Contains(title) || (ply % 2 == 0) != (board.Turn == PieceColor.White) ||
                    !Uri.TryCreate(row[8].GetString(), UriKind.Absolute, out var url) ||
                    url.Scheme != "https" || url.Host != "lichess.org" || !url.IsDefaultPort ||
                    url.UserInfo.Length != 0 || !url.AbsolutePath.StartsWith("/broadcast/", StringComparison.Ordinal))
                    continue;

                var uci = row[9].EnumerateArray().Select(m => m.GetString()!).ToArray();
                var line = Continue([new HistoryEntry { Fen = fen }], 0, uci);
                if (line == null || line.Length != uci.Length + 1) continue;
                var move = moves.First(m => ToUciMove(m) == uci[0]);
                var after = ChessBoard.LoadFromFen(line[1].Fen);
                string point = GameIdea(board, after, move, line[1]);
                if (line.Length > 2)
                {
                    var next = ChessBoard.LoadFromFen(line[2].Fen);
                    var reply = after.Moves(false, true).First(m => ToUciMove(m) == uci[1]);
                    point += "\n" + GameReply(after, next, move, reply, line);
                }
                results.Add(new(title, row[1].GetInt32(), row[2].GetInt32(), row[3].GetString()!,
                    row[4].GetInt32(), row[5].GetString()!, row[6].GetString()!, ply, url, line, point));
            }
            return results.Select(r => r.Title).Distinct().Count() >= 2 ? results.ToArray() : [];
        }

        private static string GameReply(ChessBoard after, ChessBoard next, Move move, Move reply, HistoryEntry[] line)
        {
            var target = move.NewPosition;
            var hit = reply.NewPosition;
            string square = PositionToSquare(target);
            string response = line[2].MoveText;
            if (line.Length > 3 && !reply.IsCastling && !reply.IsCheck &&
                line[3].LastMoveFrom is Position from && line[3].LastMoveTo is Position to)
            {
                string follow = line[3].MoveText;
                if (hit == to && At(after, hit) != ' ' && !reply.IsEnPassant)
                    return $"{response} takes the {Name(At(after, hit))} on {PositionToSquare(hit)}. " +
                        $"{follow} recaptures with the {Name(At(next, from))}.";
                if (hit != target && !move.IsCastling && At(next, target) == At(after, target) &&
                    Sees(next, hit, target))
                {
                    if (target == from)
                        return $"{response} attacks the {Name(At(next, target))} on {square}. The game continued with {follow}, moving it to {PositionToSquare(to)}.";
                    var third = ChessBoard.LoadFromFen(line[3].Fen);
                    if (Sees(third, to, target) && !Sees(next, from, target) && At(third, target) == At(next, target))
                        return $"{response} attacks the {Name(At(next, target))} on {square}. " +
                            $"{follow} reinforces {square} with the {Name(At(third, to))} rather than giving up the square.";
                }
            }
            return $"{SideName(after)} replied {response}. " + GameIdea(after, next, reply, line[2]);
        }

        private static string GameIdea(ChessBoard before, ChessBoard after, Move move, HistoryEntry step)
        {
            if (after.IsEndGame || move.IsCheck) return MoveReason(before, after, step);
            if (move.IsCastling)
            {
                string rook = (move.NewPosition.X == 2 ? "d" : "f") + (move.NewPosition.Y + 1);
                return $"Castling puts the king on {PositionToSquare(move.NewPosition)} and brings the rook to {rook} in one move.";
            }
            var from = move.OriginalPosition;
            var to = move.NewPosition;
            char piece = At(before, from);
            bool white = char.IsUpper(piece);
            if (before.ToFen().Split(' ')[0] == CreateNewBoard().ToFen().Split(' ')[0] || move.IsEnPassant)
                return BookEffect(before, after, move);

            // A pawn attacking a piece can buy time but irreversibly gives up
            // squares. Name the specific gain and what is no longer protected.
            if (piece is 'p' or 'P' && !move.IsPromotion)
            {
                var targets = Squares.Where(p => At(after, p) != ' ' && char.IsUpper(At(after, p)) != white &&
                    Sees(after, to, p)).OrderByDescending(p => Value(At(after, p))).ToArray();
                if (targets.Length > 0)
                {
                    var p = targets[0];
                    string lost = Squares.Where(q => Sees(before, from, q) && (Centre.Contains(q) ||
                            At(after, q) != ' ' && char.IsUpper(At(after, q)) == white))
                        .Select(PositionToSquare).FirstOrDefault() ?? "";
                    string gain = $"The pawn on {PositionToSquare(to)} attacks the {Name(At(after, p))} on {PositionToSquare(p)}";
                    return gain + (lost == "" ? "." : $", but no longer covers {lost}.");
                }
                if (Centre.Contains(to) && from.X == to.X)
                {
                    string squares = string.Join(" and ", Squares.Where(p => Sees(after, to, p)).Select(PositionToSquare));
                    return $"The pawn on {PositionToSquare(to)} controls {squares}. " +
                        $"Can {SideName(after)} challenge it before it gets support?";
                }
            }
            if (piece is 'R' or 'r' && from.X != to.X &&
                !Squares.Any(p => p.X == to.X && At(after, p) is 'p' or 'P'))
                return $"The rook takes the open {PositionToSquare(to)[0]}-file. Which entry squares can the other side cover?";
            if (piece is 'N' or 'n' or 'B' or 'b' && from.Y == (white ? 0 : 7) && to.Y != from.Y && At(before, to) == ' ')
            {
                var reach = Squares.Where(p => At(after, p) != ' ' && char.IsUpper(At(after, p)) != white &&
                    Sees(after, to, p) && !Sees(before, from, p)).OrderByDescending(p => Value(At(after, p))).ToArray();
                string task = reach.Length > 0
                    ? $"attacks the {Name(At(after, reach[0]))} on {PositionToSquare(reach[0])}" : "";
                var centre = Centre.Where(p => Sees(after, to, p) && !Sees(before, from, p) && !reach.Contains(p)).ToArray();
                if (centre.Length > 0) task += (task == "" ? "" : " and ") + "covers " + string.Join(" and ", centre.Select(PositionToSquare));
                if (task != "") return $"From {PositionToSquare(to)} the {Name(piece)} {task}.";
            }
            string reason = MoveReason(before, after, step);
            if (reason.Length > 0) return reason;
            if (piece is 'N' or 'n' or 'B' or 'b' && from.Y == (white ? 0 : 7) && to.Y != from.Y)
                return $"The {Name(piece)} leaves the back rank. " + BookEffect(before, after, move);
            return BookEffect(before, after, move);
        }

        // Only compare moves immediately after their common prefix. If the games
        // first differ on the reply, it was not the two titled movers' decision.
        public static string Divergence(PlayedGame selected, PlayedGame other)
        {
            int stop = Math.Min(selected.Line.Length, other.Line.Length);
            for (int i = 1; i < stop; i++)
            {
                var a = selected.Line[i];
                var b = other.Line[i];
                if (a.MoveText == b.MoveText) continue;
                string lead = i == 1 ? "" : "After " + string.Join(" ", selected.Line.Skip(1).Take(i - 1).Select(e => e.MoveText)) + ", ";
                string who = i % 2 == 0 ? $"the opponents differed: {selected.Opponent} vs {other.Opponent}" :
                    $"{selected.Title} {selected.Player} vs {other.Title} {other.Player}";
                var root = ChessBoard.LoadFromFen(selected.Line[i - 1].Fen);
                string difference = ChoiceDifference(root, a, b);
                return $"{lead}{who}\n{difference}";
            }
            return $"The two games agree through {selected.Line[stop - 1].MoveText}. There is no split in this sample.";
        }

        private static string ChoiceDifference(ChessBoard root, HistoryEntry a, HistoryEntry b)
        {
            var legal = root.Moves(false, true);
            var first = legal.First(m => FormatMoveText(m) == a.MoveText);
            var second = legal.First(m => FormatMoveText(m) == b.MoveText);
            var left = ChessBoard.LoadFromFen(a.Fen, AutoEndgameRules.All);
            var right = ChessBoard.LoadFromFen(b.Fen, AutoEndgameRules.All);
            if (first.IsCastling != second.IsCastling)
            {
                var push = first.IsCastling ? second : first;
                var castle = first.IsCastling ? a : b;
                if (At(root, push.OriginalPosition) is 'P' or 'p' && push.OriginalPosition.X == push.NewPosition.X &&
                    Centre.Contains(push.NewPosition))
                    return $"{FormatMoveText(push)} claims space before committing the king. " +
                        $"{castle.MoveText} settles the king first, keeping the pawn on {PositionToSquare(push.OriginalPosition)}.";
            }
            string option(ChessBoard board, Move m, HistoryEntry step)
            {
                string idea = GameIdea(root, board, m, step);
                return $"{step.MoveText}: {idea}";
            }
            return $"{option(left, first, a)}\n{option(right, second, b)}";
        }
    }

    private sealed partial class TutorPane
    {
        private readonly Button _games, _replayGame, _sourceGame;
        private readonly Button[] _gameTitles, _playedMoves;
        private PlayedGame[] _matches = [];
        private PlayedGame? _selectedGame, _compareAgainst;
        private readonly Button _contrast;
        private bool _showContrast;
        private string _gameTitle = "GM";

        private void ToggleGames()
        {
            if (_selectedGame != null)
            {
                _selectedGame = null;
                _pulse.Stop();
                AutoScrollPosition = Point.Empty;
                Render();
                _host.Invalidate(_host._boardRect);
                return;
            }
            if (_matches.Length == 0) return;
            if (_scanning && _playing) PauseScan();
            SelectGame(_matches.FirstOrDefault(g => g.Title == _gameTitle) ??
                _matches.First(g => g.Title == _matches[^1].Title));
        }

        private void SelectGame(PlayedGame game)
        {
            // Follow the student's last two picks, not an unrelated third variation.
            if (_selectedGame != null && _selectedGame != game) _compareAgainst = _selectedGame;
            else if (_selectedGame == null)
            {
                _compareAgainst = _matches.Where(g => g.Title != game.Title)
                    .OrderByDescending(g => g.Move != game.Move).ThenByDescending(g => g.Rating).First();
                _showContrast = false;
            }
            _selectedGame = game;
            _gameTitle = game.Title;
            _preview = -1;
            _mapVisible = false;
            _revealed = true;
            _elapsed.Restart();
            _pulse.Start();
            AutoScrollPosition = Point.Empty;
            Render();
            _host.Invalidate(_host._boardRect);
        }

        private void ReplayGame()
        {
            if (_selectedGame is not { } game) return;
            var replay = new MoveReplay(_host, game.Line);
            replay.Text = $"{game.Player} vs {game.Opponent}";
            replay.Show(_host.TopLevelControl??_host);
        }

        private void OpenGame()
        {
            if (_selectedGame is not { } game) return;
            try
            {
                Process.Start(new ProcessStartInfo(game.Source.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                _bookText.Text = "Could not open the game in your browser.";
                Arrange();
            }
        }

        private void ShowGame(PlayedGame selected)
        {
            _scan.Visible = _hint.Visible = _retry.Visible = _another.Visible = _book.Visible = false;
            _games.Visible = _sourceGame.Visible = _replayGame.Visible = true;
            _games.Text = _scanning ? "Back to scan" : _set?.Book != null ? "Back to opening" : "Back to coach";
            _eyebrow.Text = "SAME POSITION";
            _score.Text = _set!.Side + " to move";
            for (int i = 0; i < ScanTitles.Length; i++)
            {
                var tab = _gameTitles[i];
                var first = _matches.FirstOrDefault(g => g.Title == ScanTitles[i]);
                if (first == null) continue;
                tab.Tag = first;
                tab.Visible = true;
                tab.Text = first.Title + "\n" + first.Move;
                tab.AccessibleName = first.Title + " most played: " + first.Move;
                Style(tab, first.Title == selected.Title, _green);
            }
            int index = 0;
            foreach (var g in _matches.Where(g => g.Title == selected.Title))
            {
                var choice = _playedMoves[index++];
                choice.Visible = true;
                choice.Tag = g;
                choice.Text = $"{g.Move}   {g.Played:N0}/{g.Total:N0}";
                choice.AccessibleName = $"{g.Move} in {g.Played} of {g.Total} games";
                Style(choice, g == selected, _blue);
            }
            _method.Text = $"Most played by title   /   {selected.Title} choices";
            _title.Text = selected.Title + "  " + selected.Player + (selected.Rating > 0 ? $"  ({selected.Rating})" : "");
            _question.Text = $"vs {selected.Opponent}";
            if (DateTime.TryParseExact(selected.Date, "yyyy.MM.dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var date))
                _question.Text += "   /   " + date.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
            _perspective.Text = "";
            _detail.Text = $"{1 + selected.Ply / 2}{(selected.Ply % 2 == 0 ? "." : "...")} " +
                string.Join("  ", selected.Line.Skip(1).Select(e => e.MoveText));
            _dataLabel.Text = "COACH'S READING";
            _note.ForeColor = ForeColor;
            _note.Text = selected.Comment;
            var other = _compareAgainst!;
            _contrast.Visible = true;
            _contrast.Text = _showContrast ? "Back to example" : $"Compare with {other.Title}  {other.Move}";
            Style(_contrast, _showContrast, _green);
            if (_showContrast)
            {
                _title.Text = selected.Title + "  " + selected.Move + "   /   " + other.Title + "  " + other.Move;
                _question.Text = _detail.Text = "";
                _dataLabel.Text = "FIRST DIFFERENCE";
                _note.ForeColor = ForeColor;
                _note.Text = PositionTutor.Divergence(selected, other);
            }
            _bookText.Text = "Lichess broadcasts, CC BY-SA 4.0. Moves recorded; explanations inferred.";
        }
    }
}
