# Analysis Board coaching

This feature runs in the internal Windows Analysis Board only. It needs neither a
language model nor network access. On submission or during Guided scan it can run a local
Stockfish check. Ordinary analysis and match tools remain separate.

## Teaching decisions

* Opening study precedes exercises. [Opening study in practice](https://www.chess.com/article/view/openings-theory-and-practice)
  and [the discussion of separating plans from tables](https://chess.stackexchange.com/questions/1251/how-do-i-get-a-well-rounded-understanding-of-chess-openings)
  informed the decision to keep the explanation visible even with continuations hidden.
  The first move outside coverage is not graded. Returning to a known position restores the book.
* The progression from [basic board vision](https://www.chess-steps.com/books-step-1)
  through [planning ahead](https://www.chess-steps.com/books-step-3) to
  [strategic themes](https://www.chess-steps.com/books-step-5) inspired the sequence of tasks.
  Beginner gives a guided example; Club asks about replies; Advanced requires a concrete move;
  Expert asks for three plies; Master asks for two five-ply variations with different first
  moves when possible. A game ending early shortens the exercise. These are practice settings,
  not measured Elo bands or claims to replicate titled players.
* [Flores Rios, Chess Structures (publisher excerpt)](https://www.newinchess.com/media/wysiwyg/product_pdf/Flores_Rios_Chess_Structures-excerpt.pdf)
  informs the emphasis on competing pawn plans; [Aagaard, Strategic Play (excerpt)](https://www.qualitychess.co.uk/ebooks/StrategicPlay-excerpt.pdf)
  informs the emphasis on alternatives and opposing resources.
  Opening examples: [French](https://www.chess.com/openings/french-defense),
  [Najdorf](https://www.chess.com/openings/Sicilian-Defense-Open-Najdorf-Variation),
  [Italian](https://www.chess.com/openings/Italian-Game),
  [Caro-Kann](https://www.chess.com/openings/Caro-Kann-Defense),
  [Ruy Lopez](https://www.chess.com/openings/Ruy-Lopez-Opening) and
  [King's Indian](https://www.chess.com/openings/kings-indian-defense).
  Motifs: [outposts](https://www.chess.com/terms/outpost-chess),
  [isolated d-pawns](https://www.chess.com/terms/isolated-queens-pawn-chess) and
  [minority attacks](https://www.chess.com/terms/minority-attack-chess).
  The coach's prose is original. Books, articles, and annotations are not included.

## Data and interpretation

The generated file `Assets/lichess_openings/coach.tsv` combines the bundled
[Lichess opening lines](https://github.com/lichess-org/chess-openings) (CC0)
with counts derived from [Lichess broadcasts](https://database.lichess.org/#broadcasts)
from January 2025 through November 2026. Both this adapted file and
`Assets/lichess_openings/decisions.zip` are licensed under
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). ChessKit filtered,
aggregated and indexed these records. The comparison table includes player names,
broadcast URLs and short excerpts, not annotations or raw PGNs. Both generators are offline tools,
not dependencies of the Windows app.

* `tools/build_coach_book.py`: 17,693 finished standard-start games of ten or more
  plies with both players listed as GMs rated at least 2500. Order by frequency in
  the subset where **both** are 2700+ (1,866 games), then by all qualifying games,
  then by named opening lines. These are broadcast headers, not verified ratings
  at a specific time control. Each game counts at most once per position in its
  first 32 plies. Outside named theory we require four observations per position;
  retain branches seen twice, in the elite sample or in the opening lines.
  Example sequences of up to five plies come from a single game, preferring the
  elite sample. A book-only choice without a sample shows just the move.
  Position keys retain side, castling rights and legal en passant, and omit clocks.
  Inferred family names are context, not exact variation labels.
* `tools/build_coach_decisions.py` builds **Compare games** from the same 23 months.
  Keep finished standard-start games with at least ten plies, a broadcast game URL,
  both player names, no BOT and at least one CM, FM, IM or GM. Use the title of the
  player to move, not the opponent. Deduplicate by broadcast round and game ID;
  count the first occurrence of a position in the first 52 plies of each game.
  The four EPD fields must agree exactly, including legal en passant. Different
  move orders can match. Clocks and repetition history are not matching criteria.
* In 271,026 qualifying broadcast records, 265,725 positions have at least two
  titles and 44,820 have all four. Keep the two most frequent moves per title,
  breaking ties by highest listed mover rating, then UCI. Counts use all recorded
  decisions by that title in that position, including other moves. For each choice,
  show the highest-rated mover's game, preferring longer available excerpts then
  more recent games when ratings tie. The game button opens the original broadcast.
  A line is at most five consecutive plies. Release data has 835,058 excerpts.
* Broadcast headers can include handles, missing dates and ratings from different
  time controls. A game is not a unique player, a rating estimate, or evidence that a
  move is good. Only the moves and metadata are historical. The coach infers
  possible reasons from the board and replies, not statements by the players.
  Without a match across at least two titles the comparison is omitted.
* The zip is an embedded index of sorted blocks of 128 rows; each row is an EPD key,
  a tab, then JSON arrays [title, played, total, player, rating, opponent, date,
  zero-based ply, game URL, UCI moves]. Only the requested block is decompressed.
  Regenerate with the same environment and source directory as the opening book.

A book match is not a judgment of quality; leaving it does not imply a mistake.
The position reader uses structural heuristics, not individually authored notes on
every position. Outside theory, Advanced and up can inspect up to four competing
ideas. Show squares marks the evidence, not an engine ranking. A pawn break example
is one legal continuation against a sample capture, not a recommended variation.
Compare the [isolated pawn trade-off](https://www.chess.com/blog/OnlineChessTeacher/the-isolated-queens-pawn-plans-attacks-and-defensive-ideas)
and [opposite-colour bishop endings versus attacks](https://www.chess.com/blog/OnlineChessTeacher/opposite-colored-bishops-in-chess-attack-defend-and-evaluate).

## Guided scan

The four lenses are teaching prompts, not measurements of how individual title
holders think or where they looked. CM checks tactical safety, FM maps coordination,
IM asks what the opponent wants, and GM compares candidate plans. The board guides
attention to pieces and relationships. Compare games pauses the scan and shows
recorded lines independently of the instructional sequence.

* [Charness et al., chess eye movements](https://cs.umb.edu/~marc/pubs/charness_et_al_memory%26cognition_2001.pdf#page=1)
  motivated highlighting relationships in addition to pieces. The study involved
  tactical tasks; its findings do not establish title-specific gaze paths.
* [Yusupov on prophylactic thinking](https://www.newinchess.com/media/wysiwyg/product_pdf/6048.pdf#page=11)
  motivates checking what a move prevents. [The Einstellung effect](https://journals.sagepub.com/doi/10.1177/0963721410363571)
  motivates looking deliberately for a second idea rather than stopping at a familiar one.
* [Sheridan and Reingold on fixation](https://pmc.ncbi.nlm.nih.gov/articles/PMC3790829/)
  and [de Bruin et al. on prediction and explanation](https://www.sciencedirect.com/science/article/pii/S0361476X06000038)
  informed the decision to withhold a continuation, invite the student to anticipate
  a reply, then compare it with another legal reply. This is a practice design, not
  a claim about a person's mental state or the strength of the student's answer.
* With idle local Stockfish, the scan searches the position on the board using
  MultiPV 3 (one thread, depth 15 or 900 ms). Only lines from the same depth as
  the first variation are compared. At most two are shown. Scores refer to the
  player to move. The sampled reply is not necessarily forced. When unavailable,
  the coach labels the lines illustrative, without scores. As in
  [examples of exceptional knight routes](https://www.chess.com/article/view/knights-on-the-rim-areamazing),
  a quiet knight move to the edge is not automatically wrong, but it should not
  be a routine development example. A first-choice engine exception is retained.
* Only the current side's move can be drawn on the unchanged board. A reply
  is text until replay advances the position. Dashed rays show two pieces
  converging on a target, not additional moves. Activity marks lost coverage
  in amber. The coach checks interpositions, new defenders and follow-up
  captures in the actual variation. Geometric coverage is not proof of a win.
* Compare games contrasts the two most recent selections, starting with the
  first point at which the recorded continuations differ. Blue is the active
  choice, amber the other. When the initial move is identical only that move
  is drawn, and the text identifies which side made the later choice.

## Reviewing a line

* Expert and Master accept quiet moves and sacrifices from the original position.
  Advanced retains a concrete one-move exercise after playing. Replays use snapshots
  and never advance the game. A new board, level or closed panel cancels the review.
* Each submitted line is checked in both directions. The review looks for missed
  mates, captures and recaptures, shows a concrete alternative when it finds one
  and compares the resulting structure to the starting position. Without an available
  local Stockfish, or during ordinary Analysis Board analysis, only the board review
  runs. Immediate material opportunities are warnings, not refutations.
* A short local search uses one review at a time with a target of 180 ms per
  position. The review compares the best score against the negated score of the
  resulting position and flags swings of at least 0.85 pawns when the first move
  differs. Master compares candidates after their first move, from the original
  mover's perspective, rather than after a potentially cooperative reply.
  Scores are estimates from separate short searches. They can vary or miss deep
  compensation. A small difference does not prove equivalence, and absence of a
  warning is not a verdict of correctness.

Run the Windows smoke harness with `--coach <output-directory>` to verify the index,
level transitions, move order, line checker and rendered layout.
