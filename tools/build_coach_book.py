"""Build the offline coach position index. Python 3.14, chess==1.11.2.
Usage: python tools/build_coach_book.py path/to/monthly/files
Download https://database.lichess.org/broadcast/lichess_db_broadcast_YYYY-MM.pgn.zst
as YYYY-MM.pgn.zst. Only aggregate positions, never headers, names or commentary.
"""
from collections import Counter, defaultdict
from compression import zstd
from pathlib import Path
import csv
import sys
import io
from concurrent.futures import ProcessPoolExecutor
import chess
import chess.pgn

root = Path(__file__).resolve().parents[1] / "Assets" / "lichess_openings"
months = [f"{year}-{month:02}" for year in (2025, 2026) for month in range(1, 13 if year == 2025 else 12)]
theory = defaultdict(Counter)
names = {}
families = defaultdict(Counter)
practice = defaultdict(Counter)
elite = defaultdict(Counter)
examples = defaultdict(Counter)


def key(board):
    return board.epd(en_passant="legal")


def add_lines():
    for code in "abcde":
        with (root / f"{code}.tsv").open(encoding="utf-8-sig") as src:
            for row in csv.DictReader(src, delimiter="\t"):
                board = chess.Board()
                name = row["eco"] + " " + row["name"]
                parent = ""
                for san in row["pgn"].split():
                    if san.endswith("."):
                        continue
                    move = board.parse_san(san)
                    pos = key(board)
                    theory[pos][move.uci()] += 1
                    board.push(move)
                    parent = key(board)
                names.setdefault(parent, name)


class Mainline(chess.pgn.BaseVisitor):
    def begin_game(self):
        self.headers = {}
        self.line = []
        self.error = False

    def visit_header(self, tag, value):
        self.headers[tag] = value

    def end_headers(self):
        h = self.headers
        if h.get("Variant", "Standard") != "Standard" or "FEN" in h or h.get("Result") not in {"1-0", "0-1", "1/2-1/2"}:
            return chess.pgn.SKIP
        if not all(h.get(c + "Title") == "GM" and h.get(c + "Elo", "").isdigit()
                   and int(h[c + "Elo"]) >= 2500 for c in ("White", "Black")):
            return chess.pgn.SKIP
        self.elite = min(int(h[c + "Elo"]) for c in ("White", "Black")) >= 2700

    def begin_variation(self):
        return chess.pgn.SKIP

    def begin_parse_san(self, board, san):
        if len(self.line) >= 32:
            return chess.pgn.SKIP

    def visit_move(self, board, move):
        if not move:
            self.error = True
        self.line.append((key(board), move.uci()))

    def handle_error(self, error):
        self.error = True

    def result(self):
        return (self.elite, self.line) if not self.error and len(self.line) >= 10 else ()


def add_month(month):
    # Skip non-GM games before parsing movetext. Keep PGN parsing (including
    # comments and subvariations) and the actual eligibility test in python-chess.
    lines = []
    with zstd.open(Path(sys.argv[1]) / (month + ".pgn.zst"), "rt", encoding="utf-8-sig") as stream:
        for record in stream.read().split('\n[Event '):
            if '[WhiteTitle "GM"]' not in record or '[BlackTitle "GM"]' not in record:
                continue
            if not record.startswith("[Event "):
                record = "[Event " + record
            line = chess.pgn.read_game(io.StringIO(record), Visitor=Mainline)
            if line:
                lines.append(line)
    print(month, len(lines), sum(e for e, _ in lines), flush=True)
    return lines


def collect():
    total = top = 0
    with ProcessPoolExecutor(max_workers=2) as workers:
        for lines in workers.map(add_month, months):
            for high, line in lines:
                total += 1
                top += high
                seen = set()
                family = ""
                for i, (pos, uci) in enumerate(line):
                    if pos in seen:
                        continue
                    seen.add(pos)
                    practice[pos][uci] += 1
                    if high:
                        elite[pos][uci] += 1
                    family = names.get(pos, family)
                    if family:
                        families[pos][family] += 1
                    if pos in theory or pos in names or high or practice[pos][uci] >= 2:
                        sequence = ",".join(move for _, move in line[i:i + 5])
                        examples[pos, uci, high][sequence] += 1
    return total, top


def write_index(total, top):
    path = root / "coach.tsv"
    written = 0
    with path.open("w", encoding="utf-8", newline="\n") as out:
        print("# Opening names and lines: lichess-org/chess-openings (CC0). https://github.com/lichess-org/chess-openings", file=out)
        print("# Derived counts and move sequences: Lichess broadcasts, https://database.lichess.org/#broadcasts", file=out)
        print("# Filtered, aggregated and indexed by ChessKit. This data file: CC BY-SA 4.0 https://creativecommons.org/licenses/by-sa/4.0/", file=out)
        print("# Both GM 2500+; elite subset both 2700+; 10+ plies; first 32 plies; once per position per game;", *months, total, top, file=out)
        for pos in sorted(set(theory) | set(names) | set(practice)):
            freq = practice[pos]
            if pos not in theory and pos not in names and freq.total() < 4:
                continue
            book = theory[pos]
            strong = elite.get(pos, Counter())
            moves = sorted(set(book) | {m for m in freq if freq[m] >= 2 or strong[m]},
                           key=lambda m: (-strong[m], -freq[m], -book[m], m))
            name = names.get(pos, "")
            if not name and families[pos]:
                name = families[pos].most_common(1)[0][0]
            options = []
            for m in moves:
                samples = examples.get((pos, m, strong[m] > 0))
                sample = min(samples, key=lambda x: (-x.count(","), -samples[x], x)) if samples else ""
                options.append(f"{m}:{freq[m]}:{book[m]}:{strong[m]}:{sample}")
            print(pos, name, int(pos in names), freq.total(), " ".join(options), strong.total(), sep="\t", file=out)
            written += 1
    print("Games", total, "elite", top, "positions", written, "named", len(names), "bytes", path.stat().st_size)


if __name__ == "__main__":
    add_lines()
    write_index(*collect())
