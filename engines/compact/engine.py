"""A 4 KB-class chess engine: 0x88 board, negamax, no clock, no randomness.

Written to be packed by the official compressor. Standard library only; the
whole file is the entry. Board: 128 squares, valid when ``sq & 0x88 == 0``,
0 = a1, 112 = a8.
"""
import random

P, N, B, R, Q, K = 1, 2, 3, 4, 5, 6
KN = (33, 31, 18, 14, -14, -18, -31, -33)
DG = (17, 15, -15, -17)
OR = (1, -1, 16, -16)
KG = OR + DG
VAL = {P: 100, N: 320, B: 330, R: 500, Q: 900, K: 0}
START = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1"
CH = "pnbrqk"
CL = {4: 3, 7: 1, 0: 2, 116: 12, 119: 4, 112: 8}
MATE = 300000000
INF = 10 ** 12
BOOK = b''

_r = random.Random(0xC0FFEE)
Z = [[_r.getrandbits(64) for _ in range(128)] for _ in range(16)]
ZS = _r.getrandbits(64)
ZC = [_r.getrandbits(64) for _ in range(16)]
ZE = [_r.getrandbits(64) for _ in range(16)]


def mv(f, t, pr=0, fl=0):
    return f | (t << 7) | (pr << 14) | (fl << 17)


def uci(m):
    def sq(i):
        return "abcdefgh"[i & 15] + str((i >> 4) + 1)
    s = sq(m & 127) + sq((m >> 7) & 127)
    pr = (m >> 14) & 7
    return s + "nbrq"[pr - 2] if pr else s


class Board:
    def __init__(self, fen=START):
        self.b = [0] * 128
        self.side = 0
        self.castle = 0
        self.ep = -1
        self.half = 0
        self.ep_sq = -1
        self.stack = []
        f = fen.split()
        for i, row in enumerate(f[0].split("/")):
            r = 7 - i
            file = 0
            for c in row:
                if c.isdigit():
                    file += int(c)
                else:
                    pc = CH.index(c.lower()) + 1
                    self.b[r * 16 + file] = pc if c.isupper() else pc + 8
                    file += 1
        self.side = 0 if f[1] == "w" else 1
        for c, bit in zip("KQkq", (1, 2, 4, 8)):
            if c in f[2]:
                self.castle |= bit
        if f[3] != "-":
            self.ep = (ord(f[3][0]) - 97) + (int(f[3][1:]) - 1) * 16
        self.ep_sq = self.ep
        self.half = int(f[4]) if len(f) > 4 else 0
        self.h = self.hash()
        self.hist = [self.h]

    def hash(self):
        h = ZC[self.castle] ^ (ZS if self.side else 0)
        for sq in range(128):
            if self.b[sq]:
                h ^= Z[self.b[sq]][sq]
        if self.ep >= 0:
            h ^= ZE[self.ep & 15]
        return h

    def king(self, c):
        t = K | (c << 3)
        for sq in range(128):
            if self.b[sq] == t:
                return sq
        return -1

    def att(self, sq, by):
        b = self.b
        if by == 0:
            for d in (-15, -17):
                t = sq + d
                if not (t & 0x88) and b[t] == P:
                    return True
        else:
            for d in (15, 17):
                t = sq + d
                if not (t & 0x88) and b[t] == P + 8:
                    return True
        for d in KN:
            t = sq + d
            if not (t & 0x88) and b[t] == N | (by << 3):
                return True
        for d in KG:
            t = sq + d
            if not (t & 0x88) and b[t] == K | (by << 3):
                return True
        for dirs, kinds in ((DG, (B, Q)), (OR, (R, Q))):
            for d in dirs:
                t = sq + d
                while not (t & 0x88):
                    q = b[t]
                    if q:
                        if (q >> 3) == by and (q & 7) in kinds:
                            return True
                        break
                    t += d
        return False

    def moves(self):
        b = self.b
        us = self.side
        them = us ^ 1
        out = []
        for f in range(128):
            p = b[f]
            if not p or (p >> 3) != us:
                continue
            k = p & 7
            if k == P:
                d = 16 if us == 0 else -16
                t = f + d
                if not (t & 0x88) and not b[t]:
                    if (t >> 4) in (0, 7):
                        for pr in (Q, R, B, N):
                            out.append(mv(f, t, pr, 4))
                    else:
                        out.append(mv(f, t))
                        if (f >> 4) in (1, 6) and not b[f + 2 * d]:
                            out.append(mv(f, f + 2 * d, 0, 1))
                for d2 in (d - 1, d + 1):
                    t = f + d2
                    if t & 0x88:
                        continue
                    q = b[t]
                    if q and (q >> 3) == them:
                        if (t >> 4) in (0, 7):
                            for pr in (Q, R, B, N):
                                out.append(mv(f, t, pr, 4))
                        else:
                            out.append(mv(f, t))
                    elif t == self.ep:
                        out.append(mv(f, t, 0, 2))
            elif k == N:
                for d in KN:
                    t = f + d
                    if not (t & 0x88) and (not b[t] or (b[t] >> 3) == them):
                        out.append(mv(f, t))
            elif k == K:
                for d in KG:
                    t = f + d
                    if not (t & 0x88) and (not b[t] or (b[t] >> 3) == them):
                        out.append(mv(f, t))
                base = 0 if us == 0 else 112
                if f == base + 4:
                    if self.castle & (1 if us == 0 else 4):
                        if not b[base + 5] and not b[base + 6] and b[base + 7] == R | (us << 3):
                            if not self.att(f, them) and not self.att(f + 1, them):
                                out.append(mv(f, f + 2, 0, 3))
                    if self.castle & (2 if us == 0 else 8):
                        if not b[base + 3] and not b[base + 2] and not b[base + 1] and b[base] == R | (us << 3):
                            if not self.att(f, them) and not self.att(f - 1, them):
                                out.append(mv(f, f - 2, 0, 3))
            else:
                dirs = DG if k == B else OR if k == R else KG
                for d in dirs:
                    t = f + d
                    while not (t & 0x88):
                        q = b[t]
                        if not q:
                            out.append(mv(f, t))
                        else:
                            if (q >> 3) == them:
                                out.append(mv(f, t))
                            break
                        t += d
        return out

    def legal(self):
        out = []
        mover = self.side
        for m in self.moves():
            self.make(m)
            ok = not self.att(self.king(mover), mover ^ 1)
            self.undo()
            if ok:
                out.append(m)
        return out

    def make(self, m):
        b = self.b
        f = m & 127
        t = (m >> 7) & 127
        pr = (m >> 14) & 7
        fl = (m >> 17) & 7
        p = b[f]
        us = self.side
        cap_sq = t
        if fl == 2:
            cap_sq = t - 16 if us == 0 else t + 16
        cap = b[cap_sq]
        self.stack.append((m, cap, cap_sq, self.castle, self.ep, self.half))
        h = self.h ^ ZC[self.castle] ^ ZS
        if self.ep >= 0:
            h ^= ZE[self.ep & 15]
        if cap:
            b[cap_sq] = 0
            h ^= Z[cap][cap_sq]
        b[f] = 0
        h ^= Z[p][f] ^ Z[p][t]
        if pr:
            np = pr | (us << 3)
            b[t] = np
            h ^= Z[p][t] ^ Z[np][t]
        else:
            b[t] = p
        if fl == 3:
            base = 0 if us == 0 else 112
            rf, rt = (base + 7, base + 5) if t > f else (base, base + 3)
            rp = b[rf]
            b[rf] = 0
            b[rt] = rp
            h ^= Z[rp][rf] ^ Z[rp][rt]
        self.castle &= ~(CL.get(f, 0) | CL.get(t, 0))
        h ^= ZC[self.castle]
        self.ep = -1
        if fl == 1:
            self.ep = (f + t) // 2
            h ^= ZE[self.ep & 15]
        self.half = 0 if (p & 7) == P or cap else self.half + 1
        self.side = us ^ 1
        self.h = h
        self.hist.append(h)

    def undo(self):
        m, cap, cap_sq, castle, ep, half = self.stack.pop()
        b = self.b
        f = m & 127
        t = (m >> 7) & 127
        pr = (m >> 14) & 7
        fl = (m >> 17) & 7
        self.side ^= 1
        us = self.side
        self.castle = castle
        self.ep = ep
        self.half = half
        self.hist.pop()
        self.h = self.hist[-1]
        if pr:
            b[t] = 0
            b[f] = P | (us << 3)
        else:
            b[f] = b[t]
            b[t] = 0
        if cap:
            b[cap_sq] = cap
        if fl == 3:
            base = 0 if us == 0 else 112
            rf, rt = (base + 7, base + 5) if t > f else (base, base + 3)
            b[rf] = b[rt]
            b[rt] = 0

    def rep(self):
        return self.hist.count(self.h) >= 2

    def apply(self, u):
        for m in self.legal():
            if uci(m) == u:
                self.make(m)
                return m
        raise ValueError(u)


def ctr(sq):
    return 14 - abs((sq & 15) * 2 - 7) - abs((sq >> 4) * 2 - 7)


def ev(s):
    b = s.b
    sc = 0
    mat = 0
    bp = [0, 0]
    ks = [-1, -1]
    for sq in range(128):
        p = b[sq]
        if not p:
            continue
        k = p & 7
        c = p >> 3
        if k == K:
            ks[c] = sq
            continue
        v = VAL[k]
        if k == P:
            adv = (sq >> 4) if c == 0 else 7 - (sq >> 4)
            v += adv * adv * 2
        elif k == N:
            v += 4 * ctr(sq)
        elif k == B:
            v += 3 * ctr(sq)
            bp[c] += 1
        elif k == R:
            v += ctr(sq) // 2
        elif k == Q:
            v += ctr(sq) // 2
        sc += v if c == 0 else -v
        if k != P:
            mat += VAL[k]
    sc += 25 if bp[0] > 1 else 0
    sc -= 25 if bp[1] > 1 else 0
    phase = min(6000, mat)
    sc *= 3000
    for c in (0, 1):
        kq = ks[c]
        if kq < 0:
            continue
        f = kq & 15
        shield = 0
        for df in (-1, 0, 1):
            ff = f + df
            if 0 <= ff < 8:
                sq = kq + (16 if c == 0 else -16) + df
                if not (sq & 0x88) and b[sq] == P | (c << 3):
                    shield += 1
        pen = (3 - shield) * 12
        if not any(b[r * 16 + f] == P | (c << 3) for r in range(8)):
            pen += 10
        v = pen * phase // 2
        sc += -v if c == 0 else v
    return sc if s.side == 0 else -sc


class Stop(Exception):
    pass


def order(s, ms, tt=0):
    b = s.b

    def key(m):
        if m == tt:
            return (0, 0, 0)
        v = b[(m >> 7) & 127]
        if v:
            return (1, -VAL[v & 7], 0)
        pr = (m >> 14) & 7
        if pr:
            return (2, -VAL[pr], 0)
        return (3, 0, m)

    return sorted(ms, key=key)


def nega(s, d, a, b, ply):
    s.n += 1
    if s.n > s.limit:
        raise Stop
    if s.half >= 100 or s.rep():
        return 0
    if d <= 0:
        return qs(s, a, b, ply, 0)
    ms = s.legal()
    if not ms:
        return -MATE + ply if s.att(s.king(s.side), s.side ^ 1) else 0
    best = -INF
    for m in order(s, ms):
        s.make(m)
        v = -nega(s, d - 1, -b, -a, ply + 1)
        s.undo()
        if v > best:
            best = v
        if v > a:
            a = v
        if a >= b:
            break
    return best


def qs(s, a, b, ply, q):
    s.n += 1
    if s.n > s.limit:
        raise Stop
    if s.half >= 100 or s.rep():
        return 0
    st = ev(s)
    if q >= 6:
        return st
    chk = s.att(s.king(s.side), s.side ^ 1)
    if chk:
        ms = s.legal()
        if not ms:
            return -MATE + ply
    else:
        if st >= b:
            return st
        if st > a:
            a = st
        ms = [m for m in s.legal() if s.b[(m >> 7) & 127] or ((m >> 14) & 7)]
    best = -INF if chk else a
    for m in order(s, ms):
        s.make(m)
        v = -qs(s, -b, -a, ply + 1, q + 1)
        s.undo()
        if v > best:
            best = v
        if v > a:
            a = v
        if a >= b:
            break
    return best if chk else a


def choose(fen, moves=(), limits=None):
    limits = limits or {}
    s = Board(fen)
    if moves:
        try:
            t = Board(START)
            for u in moves:
                t.apply(u)
            if (tuple(t.b), t.side, t.castle) == (tuple(s.b), s.side, s.castle):
                s = t
        except ValueError:
            s = Board(fen)
    s.n = 0
    s.limit = int(limits.get("nodes", 50000))
    depth = int(limits.get("depth", 6))
    ms = s.legal()
    if not ms:
        return {"uci": "", "nodes": 0}
    if len(moves) == 8 and BOOK:
        h = s.h & 0xFFFFFF
        for i in range(0, len(BOOK), 5):
            if int.from_bytes(BOOK[i:i + 3], "little") == h:
                x = int.from_bytes(BOOK[i + 3:i + 5], "little")
                m = mv(x & 127, (x >> 7) & 127, 0, x >> 14)
                if m in ms:
                    return {"uci": uci(m), "nodes": 0}
                break
    best = 0
    score = 0
    for d in range(1, depth + 1):
        try:
            a = -INF
            cur = 0
            cs = -INF
            for m in order(s, ms, best):
                s.make(m)
                v = -nega(s, d - 1, -INF, -a, 1)
                s.undo()
                if v > cs:
                    cs, cur = v, m
                if v > a:
                    a = v
            best, score = cur, cs
        except Stop:
            break
    if not best:
        best = ms[0]
    return {"uci": uci(best), "nodes": s.n, "score_cp": max(-30000, min(30000, int(score / 3000)))}
