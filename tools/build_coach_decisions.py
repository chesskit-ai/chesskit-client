"""Build the same-position study table from the same archives as build_coach_book.py.
Python 3.14 and python-chess 1.11.2. Run: python tools/build_coach_decisions.py <source-dir>
"""
from collections import Counter, defaultdict
from compression import zstd
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path
from tempfile import TemporaryDirectory
import io
import json
import re
import struct
import sys
import zipfile
import chess
import chess.pgn
from build_coach_book import months, root, key

titles = ("CM", "FM", "IM", "GM")
limit = 52
depth = 5


def packed(b):
    # Lossless bit planes of the six piece codes plus colour. These compact
    # temporary keys keep matching millions of positions feasible on a laptop.
    ep = b.ep_square if b.has_legal_en_passant() else 0
    return struct.pack("<QQQQQB", b.pawns | b.bishops | b.queens,
                       b.knights | b.bishops | b.kings, b.rooks | b.queens | b.kings,
                       b.occupied_co[chess.WHITE], b.castling_rights, 2 * ep + int(b.turn))


class Score(chess.pgn.BaseVisitor):
    def begin_game(self):
        self.headers = {}
        self.moves = []
        self.keys = []
        self.valid = False

    def visit_header(self, tag, value):
        self.headers[tag] = " ".join(value.split())

    def end_headers(self):
        h = self.headers
        self.players = [(h.get(c + "Title"), h.get(c), h.get(c + "Elo", "")) for c in ("White", "Black")]
        url = h.get("GameURL", "")
        if ("FEN" in h or h.get("Variant", "Standard") != "Standard" or
                h.get("Result") not in {"1/2-1/2", "1-0", "0-1"} or
                not re.fullmatch(r"https://lichess\.org/broadcast/[^?\s#]+/[a-zA-Z0-9]{8}/[a-zA-Z0-9]{8}", url) or
                any(t == "BOT" or not name or name == "?" for t, name, _ in self.players) or
                not any(t in titles for t, _, _ in self.players)):
            return chess.pgn.SKIP
        self.valid = True

    def begin_variation(self):
        return chess.pgn.SKIP

    def begin_parse_san(self, board, san):
        if not self.valid or board.ply() >= limit + depth - 1:
            return chess.pgn.SKIP

    def visit_move(self, board, move):
        if not move:
            self.valid = False
            return
        i = board.ply()
        if i < limit and self.players[i % 2][0] in titles:
            self.keys.append((i, packed(board).hex()))
        self.moves.append(move.uci())

    def handle_error(self, error):
        self.valid = False

    def result(self):
        if self.valid and len(self.moves) >= 10:
            h = self.headers
            return (h["GameURL"], h.get("UTCDate", h.get("Date", "?")), self.players, self.keys, self.moves)


def extract(args):
    folder, temp, month = args
    count = 0
    with zstd.open(Path(folder) / (month + ".pgn.zst"), "rt", encoding="utf-8-sig") as src, \
            zstd.open(Path(temp) / month, "wt", encoding="utf-8") as dst:
        for record in src.read().split('\n[Event '):
            if not any(f'Title "{t}"]' in record for t in titles):
                continue
            if not record.startswith("[Event "):
                record = "[Event " + record
            data = chess.pgn.read_game(io.StringIO(record), Visitor=Score)
            if data:
                dst.write(json.dumps(data, separators=(",", ":")) + "\n")
                count += 1
    print(month, count, flush=True)


def games(temp):
    seen = set()
    for month in months:
        with zstd.open(Path(temp) / month, "rt", encoding="utf-8") as src:
            for row in src:
                url, date, people, keys, moves = json.loads(row)
                game = url[-17:]
                if game in seen:
                    continue
                seen.add(game)
                yield url, date, people, keys, moves


def compare(temp):
    masks = {}
    bits = {t: 1 << i for i, t in enumerate(titles)}
    total = 0
    for _, _, people, keys, _ in games(temp):
        total += 1
        for ply, raw in keys:
            pos = bytes.fromhex(raw)
            masks[pos] = masks.get(pos, 0) | bits[people[ply % 2][0]]
    keep = {pos for pos, mask in masks.items() if mask.bit_count() >= 2}
    print("Source games", total, "positions", len(masks), "overlap",
          Counter(masks[k].bit_count() for k in keep), flush=True)
    del masks
    counts, examples = defaultdict(Counter), {}
    for url, date, people, keys, moves in games(temp):
        seen = set()
        for ply, raw in keys:
            pos = bytes.fromhex(raw)
            if pos not in keep or pos in seen:
                continue
            seen.add(pos)
            title, name, elo = people[ply % 2]
            rating = int(elo) if elo.isdecimal() and len(elo) <= 4 else 0
            branch = (pos, title, moves[ply])
            counts[pos, title][moves[ply]] += 1
            # Keep the strongest named example of each move, not the most
            # impressive result. The opponent's response stays with its game.
            rank = (rating, min(len(moves) - ply, depth), date, url)
            if branch not in examples or rank > examples[branch][0]:
                examples[branch] = (rank, name, people[1 - ply % 2][1], ply, moves)
    rows = []
    for pos in keep:
        entries = []
        fen = None
        for title in titles:
            choices = counts.get((pos, title))
            if not choices:
                continue
            # Retain two choices per title to reveal disagreement within a title.
            for move in sorted(choices, key=lambda m: (-choices[m], -examples[pos, title, m][0][0], m))[:2]:
                (elo, _, date, url), player, opp, ply, moves = examples[pos, title, move]
                board = chess.Board()
                for uci in moves[:ply]:
                    board.push_uci(uci)
                assert packed(board) == pos and (fen is None or key(board) == fen)
                fen = key(board)
                line = moves[ply:ply + depth]
                for uci in line:
                    board.push_uci(uci)
                entries.append([title, choices[move], choices.total(), player, elo, opp, date, ply, url, line])
        rows.append(fen + "\t" + json.dumps(entries, ensure_ascii=False, separators=(",", ":")))
    package(rows)
    print("Written", len(rows), flush=True)


def package(rows):
    # Ordered EPD blocks permit one small lookup, even for an uncommon middlegame.
    with zipfile.ZipFile(root / "decisions.zip", "w") as archive:
        archive.comment = ("Lichess broadcasts https://database.lichess.org/#broadcasts "
                           + " ".join(months) +
                           "; filtered, indexed and excerpted by ChessKit. CC BY-SA 4.0 "
                           "https://creativecommons.org/licenses/by-sa/4.0/").encode()
        rows.sort()
        for start in range(0, len(rows), 128):
            block = rows[start:start + 128]
            first = block[0].split("\t", 1)[0].replace("/", "_")
            archive.writestr(zipfile.ZipInfo(first), "\n".join(block), zipfile.ZIP_DEFLATED, 9)


if __name__ == "__main__":
    with TemporaryDirectory(dir=".") as temp:
        with ProcessPoolExecutor(max_workers=2) as pool:
            list(pool.map(extract, [(sys.argv[1], temp, m) for m in months]))
        compare(temp)
