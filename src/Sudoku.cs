using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SudokuApp
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    // ------------------------------------------------------------------
    // Puzzle generator
    // ------------------------------------------------------------------
    class Generator
    {
        readonly Random rnd;
        public Generator(Random r) { rnd = r; }

        public static int Box(int i) { return (i / 27) * 3 + (i % 9) / 3; }

        public static int Pop(int x) { int c = 0; while (x != 0) { x &= x - 1; c++; } return c; }

        void Shuffle(int[] a)
        {
            for (int i = a.Length - 1; i > 0; i--)
            {
                int j = rnd.Next(i + 1);
                int t = a[i]; a[i] = a[j]; a[j] = t;
            }
        }

        int[] FullGrid()
        {
            int[] s = new int[81];
            Fill(s, new int[9], new int[9], new int[9], 0);
            return s;
        }

        // Difficulty = the hardest technique the puzzle needs (LogicSolver level)
        // plus how many starting digits are left. Most levels only need level-1
        // techniques and differ by the number of starting digits.
        static readonly int[] ClassicLevel = { 1, 1, 1, 2 };
        static readonly int[] ClassicFloor = { 37, 31, 26, 22 };
        static readonly int[] KillerLevel = { 1, 1, 2, 2 };
        static readonly int[] KillerFloor = { 30, 14, 6, 0 };
        const long TimeBudgetMs = 1500;

        public static int Givens(int[] p)
        {
            int n = 0;
            foreach (int v in p) if (v != 0) n++;
            return n;
        }

        // 0 = exactly what we want; otherwise smaller is closer (wrong technique level
        // weighs much more than a few extra starting digits)
        static int Distance(int level, int floor, int grade, int givens)
        {
            return Math.Abs(grade - level) * 100 + Math.Max(0, givens - floor);
        }

        public void Generate(int diff, out int[] puzzle, out int[] solution)
        {
            Stopwatch sw = Stopwatch.StartNew();
            puzzle = null; solution = null;
            int bestDist = int.MaxValue;
            do
            {
                int[] sol = FullGrid();
                int[] puz = (int[])sol.Clone();
                Reduce(puz, null, null, ClassicLevel[diff], ClassicFloor[diff]);
                int dist = Distance(ClassicLevel[diff], ClassicFloor[diff], LogicSolver.Grade(puz, null, null), Givens(puz));
                if (dist < bestDist) { bestDist = dist; puzzle = puz; solution = sol; }
            } while (bestDist > 0 && sw.ElapsedMilliseconds < TimeBudgetMs);
        }

        public void GenerateKiller(int diff, out int[] puzzle, out int[] solution, out int[] cageOf, out int[] cageSum)
        {
            Stopwatch sw = Stopwatch.StartNew();
            puzzle = null; solution = null; cageOf = null; cageSum = null;
            int bestDist = int.MaxValue;
            do
            {
                int[] sol = FullGrid();
                int[] co, cs;
                BuildCages(sol, out co, out cs);
                int[] puz = (int[])sol.Clone();
                Reduce(puz, co, cs, KillerLevel[diff], KillerFloor[diff]);
                int dist = Distance(KillerLevel[diff], KillerFloor[diff], LogicSolver.Grade(puz, co, cs), Givens(puz));
                if (dist < bestDist) { bestDist = dist; puzzle = puz; solution = sol; cageOf = co; cageSum = cs; }
            } while (bestDist > 0 && sw.ElapsedMilliseconds < TimeBudgetMs);
        }

        // Removes starting digits in random order while the puzzle stays solvable with
        // techniques up to `level`. Logical solvability also guarantees a unique solution.
        void Reduce(int[] puz, int[] co, int[] cs, int level, int floor)
        {
            List<int> cells = new List<int>();
            for (int i = 0; i < 81; i++) if (puz[i] != 0) cells.Add(i);
            int[] order = cells.ToArray();
            Shuffle(order);
            int givens = order.Length;
            foreach (int idx in order)
            {
                if (givens <= floor) break;
                int v = puz[idx];
                puz[idx] = 0;
                if (LogicSolver.Solvable(puz, co, cs, level)) givens--;
                else puz[idx] = v;
            }
        }

        // cage sizes 1..5, weighted like typical killer puzzles (mostly pairs and triples)
        static readonly int[] CageSizeWeights = { 0, 2, 16, 10, 2, 2 };
        const int MaxCage = 5;

        int PickCageSize()
        {
            int total = 0;
            foreach (int w in CageSizeWeights) total += w;
            int x = rnd.Next(total);
            for (int s = 1; s < CageSizeWeights.Length; s++)
            {
                x -= CageSizeWeights[s];
                if (x < 0) return s;
            }
            return 2;
        }

        void BuildCages(int[] sol, out int[] cageOf, out int[] cageSum)
        {
            int maxS = MaxCage;
            List<int> wanted = new List<int>();
            int[] owner = new int[81];
            for (int i = 0; i < 81; i++) owner[i] = -1;
            List<List<int>> cages = new List<List<int>>();
            List<int> usedMask = new List<int>();

            int[] order = new int[81];
            for (int i = 0; i < 81; i++) order[i] = i;
            Shuffle(order);

            int[] dr = { -1, 1, 0, 0 }, dc = { 0, 0, -1, 1 };
            foreach (int start in order)
            {
                if (owner[start] >= 0) continue;
                int target = PickCageSize();
                wanted.Add(target);
                int id = cages.Count;
                List<int> cage = new List<int>();
                cage.Add(start); owner[start] = id;
                int used = 1 << sol[start];
                while (cage.Count < target)
                {
                    List<int> frontier = new List<int>();
                    foreach (int c in cage)
                        for (int k = 0; k < 4; k++)
                        {
                            int r2 = c / 9 + dr[k], c2 = c % 9 + dc[k];
                            if (r2 < 0 || r2 > 8 || c2 < 0 || c2 > 8) continue;
                            int n = r2 * 9 + c2;
                            if (owner[n] < 0 && (used & (1 << sol[n])) == 0 && !frontier.Contains(n)) frontier.Add(n);
                        }
                    if (frontier.Count == 0) break;
                    int pick = frontier[rnd.Next(frontier.Count)];
                    cage.Add(pick); owner[pick] = id; used |= 1 << sol[pick];
                }
                cages.Add(cage);
                usedMask.Add(used);
            }

            // merge cages that were meant to be bigger but got stuck at one cell
            for (int id = 0; id < cages.Count; id++)
            {
                if (cages[id].Count != 1 || wanted[id] == 1) continue;
                int cell = cages[id][0];
                int best = -1;
                for (int k = 0; k < 4; k++)
                {
                    int r2 = cell / 9 + dr[k], c2 = cell % 9 + dc[k];
                    if (r2 < 0 || r2 > 8 || c2 < 0 || c2 > 8) continue;
                    int other = owner[r2 * 9 + c2];
                    if (other == id || cages[other].Count >= maxS) continue;
                    if ((usedMask[other] & (1 << sol[cell])) != 0) continue;
                    if (best < 0 || cages[other].Count < cages[best].Count) best = other;
                }
                if (best < 0) continue;
                cages[best].Add(cell);
                usedMask[best] |= 1 << sol[cell];
                owner[cell] = best;
                cages[id].Clear();
            }

            // compact ids, ordered by first cell
            cageOf = new int[81];
            for (int i = 0; i < 81; i++) cageOf[i] = -1;
            List<int> sums = new List<int>();
            for (int i = 0; i < 81; i++)
            {
                if (cageOf[i] >= 0) continue;
                int newId = sums.Count, s = 0;
                foreach (int c in cages[owner[i]]) { cageOf[c] = newId; s += sol[c]; }
                sums.Add(s);
            }
            cageSum = sums.ToArray();
        }

        bool Fill(int[] b, int[] rows, int[] cols, int[] boxes, int pos)
        {
            if (pos == 81) return true;
            int r = pos / 9, c = pos % 9, bx = Box(pos);
            int[] digits = { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            Shuffle(digits);
            foreach (int d in digits)
            {
                int m = 1 << d;
                if (((rows[r] | cols[c] | boxes[bx]) & m) != 0) continue;
                b[pos] = d; rows[r] |= m; cols[c] |= m; boxes[bx] |= m;
                if (Fill(b, rows, cols, boxes, pos + 1)) return true;
                b[pos] = 0; rows[r] &= ~m; cols[c] &= ~m; boxes[bx] &= ~m;
            }
            return false;
        }
    }

    // ------------------------------------------------------------------
    // Lookup tables: smallest / largest sum of k distinct digits from a set
    // ------------------------------------------------------------------
    static class SumTable
    {
        static readonly int[,] MinS = new int[512, 10];
        static readonly int[,] MaxS = new int[512, 10];

        static SumTable()
        {
            for (int m = 0; m < 512; m++)
            {
                List<int> ds = new List<int>();
                for (int b = 0; b < 9; b++) if ((m & (1 << b)) != 0) ds.Add(b + 1);
                for (int k = 0; k < 10; k++)
                {
                    if (k > ds.Count) { MinS[m, k] = 1000; MaxS[m, k] = -1; continue; }
                    int lo = 0, hi = 0;
                    for (int j = 0; j < k; j++) { lo += ds[j]; hi += ds[ds.Count - 1 - j]; }
                    MinS[m, k] = lo; MaxS[m, k] = hi;
                }
            }
        }

        public static bool Feasible(int mask, int k, int s)
        {
            int idx = (mask >> 1) & 511;
            return MinS[idx, k] <= s && s <= MaxS[idx, k];
        }
    }

    // ------------------------------------------------------------------
    // Human-style solver used to grade difficulty. It only makes logical
    // deductions (no guessing), so "solved" also proves the solution is unique.
    //   level 1: naked/hidden singles; killer: cage sum combinations
    //   level 2: locked candidates, naked pairs; killer: rule of 45, cage-forced digits
    //   level 3: naked triples, hidden pairs, X-wing
    // ------------------------------------------------------------------
    class LogicSolver
    {
        static readonly int[][] Houses = new int[27][];
        static readonly int[][] Peers = new int[81][];

        static LogicSolver()
        {
            for (int h = 0; h < 27; h++) Houses[h] = new int[9];
            for (int i = 0; i < 81; i++)
            {
                int r = i / 9, c = i % 9, b = Generator.Box(i);
                Houses[r][c] = i;
                Houses[9 + c][r] = i;
                Houses[18 + b][(r % 3) * 3 + c % 3] = i;
            }
            for (int i = 0; i < 81; i++)
            {
                List<int> p = new List<int>();
                for (int j = 0; j < 81; j++)
                    if (j != i && (j / 9 == i / 9 || j % 9 == i % 9 || Generator.Box(j) == Generator.Box(i))) p.Add(j);
                Peers[i] = p.ToArray();
            }
        }

        // 1..3 = hardest technique needed, 4 = not solvable with these techniques
        public static int Grade(int[] puzzle, int[] cageOf, int[] cageSum)
        {
            LogicSolver s = new LogicSolver(puzzle, cageOf, cageSum);
            return s.Run(3) ? Math.Max(1, s.maxLevel) : 4;
        }

        public static bool Solvable(int[] puzzle, int[] cageOf, int[] cageSum, int level)
        {
            return new LogicSolver(puzzle, cageOf, cageSum).Run(level);
        }

        readonly int[] cand = new int[81];
        readonly int[] val = new int[81];
        readonly int[] cageOf, cageSum;
        readonly int[][] cageCells;
        readonly bool killer;
        bool broken;
        int filled, maxLevel;

        // rule of 45 data per house: cells not covered by cages lying fully inside the house
        readonly int[][] rest45 = new int[27][];
        readonly int[] restSum45 = new int[27];
        readonly int[] outieCell = new int[27];
        readonly int[] outieSum = new int[27];

        LogicSolver(int[] puzzle, int[] co, int[] cs)
        {
            cageOf = co; cageSum = cs; killer = co != null;
            for (int i = 0; i < 81; i++) cand[i] = 0x3FE;
            if (killer)
            {
                List<int>[] lists = new List<int>[cs.Length];
                for (int c = 0; c < cs.Length; c++) lists[c] = new List<int>();
                for (int i = 0; i < 81; i++) lists[co[i]].Add(i);
                cageCells = new int[cs.Length][];
                for (int c = 0; c < cs.Length; c++) cageCells[c] = lists[c].ToArray();
                Prepare45();
            }
            for (int i = 0; i < 81; i++)
            {
                if (puzzle[i] == 0) continue;
                if ((cand[i] & (1 << puzzle[i])) == 0) { broken = true; return; }
                Assign(i, puzzle[i]);
            }
        }

        static int Low(int mask)
        {
            for (int d = 0; d < 10; d++) if ((mask & (1 << d)) != 0) return d;
            return -1;
        }

        void Assign(int i, int d)
        {
            if (val[i] != 0) return;
            val[i] = d; cand[i] = 1 << d; filled++;
            int m = 1 << d;
            foreach (int p in Peers[i]) Elim(p, m);
            if (killer) foreach (int p in cageCells[cageOf[i]]) if (p != i) Elim(p, m);
        }

        bool Elim(int p, int mask)
        {
            if (val[p] != 0 || (cand[p] & mask) == 0) return false;
            cand[p] &= ~mask;
            if (cand[p] == 0) broken = true;
            return true;
        }

        bool Restrict(int p, int mask)
        {
            if (val[p] != 0) return false;
            int n = cand[p] & mask;
            if (n == cand[p]) return false;
            cand[p] = n;
            if (n == 0) broken = true;
            return true;
        }

        void Use(int level) { if (level > maxLevel) maxLevel = level; }

        bool Run(int level)
        {
            while (!broken)
            {
                if (filled == 81) return true;
                if (Singles()) continue;
                if (killer && CageCombos(false)) { Use(1); continue; }
                if (level >= 2 && (Locked() || Naked(2) || (killer && (Rule45() || CageCombos(true))))) { Use(2); continue; }
                if (level >= 3 && (Naked(3) || HiddenPairs() || XWing())) { Use(3); continue; }
                return false;
            }
            return false;
        }

        bool Singles()
        {
            bool prog = false;
            for (int i = 0; i < 81; i++)
                if (val[i] == 0 && Generator.Pop(cand[i]) == 1) { Assign(i, Low(cand[i])); prog = true; if (broken) return true; }
            for (int h = 0; h < 27; h++)
                for (int d = 1; d <= 9; d++)
                {
                    int m = 1 << d, cnt = 0, last = -1;
                    bool placed = false;
                    foreach (int c in Houses[h])
                    {
                        if (val[c] == d) { placed = true; break; }
                        if (val[c] == 0 && (cand[c] & m) != 0) { cnt++; last = c; }
                    }
                    if (placed) continue;
                    if (cnt == 0) { broken = true; return true; }
                    if (cnt == 1) { Assign(last, d); prog = true; }
                }
            return prog;
        }

        // ---- sum/distinct combination filter over a group of cells ----
        int[] eCells = new int[9], ePath = new int[9], ePossible = new int[9];
        int eCount, eRequired;
        bool eAny;

        // fills eCells/ePossible/eRequired for the unfilled cells of the group
        void Combos(int[] group, int sum)
        {
            int used = 0;
            eCount = 0;
            foreach (int c in group)
            {
                if (val[c] != 0) { sum -= val[c]; used |= 1 << val[c]; }
                else eCells[eCount++] = c;
            }
            for (int j = 0; j < eCount; j++) ePossible[j] = 0;
            eRequired = 0x3FE;
            eAny = false;
            if (eCount > 0) Enumerate(0, sum, used, used);
        }

        void Enumerate(int j, int remaining, int usedMask, int baseUsed)
        {
            if (j == eCount)
            {
                if (remaining != 0) return;
                for (int t = 0; t < eCount; t++) ePossible[t] |= 1 << ePath[t];
                eRequired &= usedMask & ~baseUsed;
                eAny = true;
                return;
            }
            int avail = ~usedMask & 0x3FE;
            if (!SumTable.Feasible(avail, eCount - j, remaining)) return;
            int cm = cand[eCells[j]] & avail;
            for (int d = 1; d <= 9 && d <= remaining; d++)
            {
                if ((cm & (1 << d)) == 0) continue;
                ePath[j] = d;
                Enumerate(j + 1, remaining - d, usedMask | (1 << d), baseUsed);
            }
        }

        bool ApplyCombos()
        {
            if (eCount == 0) return false;
            if (!eAny) { broken = true; return true; }
            bool prog = false;
            for (int j = 0; j < eCount; j++) if (Restrict(eCells[j], ePossible[j])) prog = true;
            return prog;
        }

        bool CageCombos(bool pointing)
        {
            bool prog = false;
            for (int c = 0; c < cageCells.Length && !broken; c++)
            {
                Combos(cageCells[c], cageSum[c]);
                if (!pointing) { if (ApplyCombos()) prog = true; continue; }
                if (eCount == 0 || !eAny) continue;
                // a digit every valid combination uses must sit in this cage;
                // if all its possible cells share a house, remove it from the rest of that house
                for (int d = 1; d <= 9; d++)
                {
                    int m = 1 << d;
                    if ((eRequired & m) == 0) continue;
                    int h = -1;
                    bool first = true;
                    for (int j = 0; j < eCount; j++)
                    {
                        int cell = eCells[j];
                        if ((cand[cell] & m) == 0) continue;
                        int hr = cell / 9, hc = 9 + cell % 9, hb = 18 + Generator.Box(cell);
                        if (first) { h = hr * 10000 + hc * 100 + hb; first = false; continue; }
                        int a = h / 10000, b = (h / 100) % 100, e = h % 100;
                        h = (a == hr ? a : 99) * 10000 + (b == hc ? b : 99) * 100 + (e == hb ? e : 99);
                    }
                    if (first) continue;
                    int[] hs = { h / 10000, (h / 100) % 100, h % 100 };
                    foreach (int house in hs)
                    {
                        if (house == 99) continue;
                        foreach (int cell in Houses[house])
                            if (cageOf[cell] != c && Elim(cell, m)) prog = true;
                    }
                }
            }
            return prog;
        }

        void Prepare45()
        {
            for (int h = 0; h < 27; h++)
            {
                HashSet<int> inside = new HashSet<int>(), touching = new HashSet<int>();
                foreach (int cell in Houses[h]) touching.Add(cageOf[cell]);
                foreach (int c in touching)
                {
                    bool all = true;
                    foreach (int cell in cageCells[c]) if (Array.IndexOf(Houses[h], cell) < 0) { all = false; break; }
                    if (all) inside.Add(c);
                }
                List<int> rest = new List<int>();
                int sumIn = 0;
                foreach (int c in inside) sumIn += cageSum[c];
                foreach (int cell in Houses[h]) if (!inside.Contains(cageOf[cell])) rest.Add(cell);
                rest45[h] = rest.ToArray();
                restSum45[h] = 45 - sumIn;

                // outie: touching cages stick out of the house by exactly one cell
                int total = 0, outside = 0, outCell = -1;
                foreach (int c in touching)
                {
                    total += cageSum[c];
                    foreach (int cell in cageCells[c])
                        if (Array.IndexOf(Houses[h], cell) < 0) { outside++; outCell = cell; }
                }
                outieCell[h] = outside == 1 ? outCell : -1;
                outieSum[h] = total - 45;
            }
        }

        bool Rule45()
        {
            bool prog = false;
            for (int h = 0; h < 27 && !broken; h++)
            {
                int n = rest45[h].Length;
                if (n > 0 && n <= 4)
                {
                    Combos(rest45[h], restSum45[h]);
                    if (ApplyCombos()) prog = true;
                }
                int oc = outieCell[h];
                if (oc >= 0 && outieSum[h] >= 1 && outieSum[h] <= 9 && Restrict(oc, 1 << outieSum[h])) prog = true;
            }
            return prog;
        }

        bool Locked()
        {
            bool prog = false;
            // pointing: inside a box the digit is confined to one row/column
            for (int b = 0; b < 9; b++)
                for (int d = 1; d <= 9; d++)
                {
                    int m = 1 << d, rows = 0, cols = 0;
                    bool placed = false;
                    foreach (int cell in Houses[18 + b])
                    {
                        if (val[cell] == d) { placed = true; break; }
                        if (val[cell] == 0 && (cand[cell] & m) != 0) { rows |= 1 << (cell / 9); cols |= 1 << (cell % 9); }
                    }
                    if (placed || rows == 0) continue;
                    if (Generator.Pop(rows) == 1)
                        foreach (int cell in Houses[Low(rows)]) if (Generator.Box(cell) != b && Elim(cell, m)) prog = true;
                    if (Generator.Pop(cols) == 1)
                        foreach (int cell in Houses[9 + Low(cols)]) if (Generator.Box(cell) != b && Elim(cell, m)) prog = true;
                }
            // claiming: inside a row/column the digit is confined to one box
            for (int h = 0; h < 18; h++)
                for (int d = 1; d <= 9; d++)
                {
                    int m = 1 << d, boxes = 0;
                    bool placed = false;
                    foreach (int cell in Houses[h])
                    {
                        if (val[cell] == d) { placed = true; break; }
                        if (val[cell] == 0 && (cand[cell] & m) != 0) boxes |= 1 << Generator.Box(cell);
                    }
                    if (placed || Generator.Pop(boxes) != 1) continue;
                    foreach (int cell in Houses[18 + Low(boxes)])
                    {
                        bool inLine = h < 9 ? cell / 9 == h : cell % 9 == h - 9;
                        if (!inLine && Elim(cell, m)) prog = true;
                    }
                }
            return prog;
        }

        bool Naked(int n)
        {
            bool prog = false;
            int[] u = new int[9];
            for (int h = 0; h < 27; h++)
            {
                int k = 0;
                foreach (int cell in Houses[h]) if (val[cell] == 0) u[k++] = cell;
                if (k <= n) continue;
                for (int a = 0; a < k; a++)
                    for (int b = a + 1; b < k; b++)
                    {
                        if (n == 2)
                        {
                            int un = cand[u[a]] | cand[u[b]];
                            if (Generator.Pop(un) != 2) continue;
                            for (int x = 0; x < k; x++) if (x != a && x != b && Elim(u[x], un)) prog = true;
                        }
                        else
                            for (int c = b + 1; c < k; c++)
                            {
                                int un = cand[u[a]] | cand[u[b]] | cand[u[c]];
                                if (Generator.Pop(un) != 3) continue;
                                for (int x = 0; x < k; x++) if (x != a && x != b && x != c && Elim(u[x], un)) prog = true;
                            }
                    }
            }
            return prog;
        }

        bool HiddenPairs()
        {
            bool prog = false;
            int[] pos = new int[10];
            for (int h = 0; h < 27; h++)
            {
                for (int d = 1; d <= 9; d++)
                {
                    pos[d] = 0;
                    for (int j = 0; j < 9; j++)
                    {
                        int cell = Houses[h][j];
                        if (val[cell] == d) { pos[d] = -1; break; }
                        if (val[cell] == 0 && (cand[cell] & (1 << d)) != 0) pos[d] |= 1 << j;
                    }
                }
                for (int d1 = 1; d1 <= 9; d1++)
                    for (int d2 = d1 + 1; d2 <= 9; d2++)
                    {
                        if (pos[d1] <= 0 || pos[d1] != pos[d2] || Generator.Pop(pos[d1]) != 2) continue;
                        int keep = (1 << d1) | (1 << d2);
                        for (int j = 0; j < 9; j++)
                            if ((pos[d1] & (1 << j)) != 0 && Restrict(Houses[h][j], keep)) prog = true;
                    }
            }
            return prog;
        }

        bool XWing()
        {
            bool prog = false;
            for (int d = 1; d <= 9; d++)
            {
                int m = 1 << d;
                for (int dir = 0; dir < 2; dir++)
                {
                    // dir 0: base = rows, cover = columns; dir 1: the other way round
                    int[] mask = new int[9];
                    for (int l = 0; l < 9; l++)
                    {
                        foreach (int cell in Houses[dir * 9 + l])
                        {
                            if (val[cell] == d) { mask[l] = -1; break; }
                            if (val[cell] == 0 && (cand[cell] & m) != 0) mask[l] |= 1 << (dir == 0 ? cell % 9 : cell / 9);
                        }
                    }
                    for (int a = 0; a < 9; a++)
                    {
                        if (mask[a] <= 0 || Generator.Pop(mask[a]) != 2) continue;
                        for (int b = a + 1; b < 9; b++)
                        {
                            if (mask[b] != mask[a]) continue;
                            for (int x = 0; x < 9; x++)
                            {
                                if ((mask[a] & (1 << x)) == 0) continue;
                                foreach (int cell in Houses[(1 - dir) * 9 + x])
                                {
                                    int line = dir == 0 ? cell / 9 : cell % 9;
                                    if (line != a && line != b && Elim(cell, m)) prog = true;
                                }
                            }
                        }
                    }
                }
            }
            return prog;
        }
    }

    // ------------------------------------------------------------------
    // Colour themes
    // ------------------------------------------------------------------
    class Palette
    {
        public Color Bg, Board, Text, Given, User, Accent, AccentHover, Muted, Thin, Thick, Peer, Same, Sel,
            Wrong, WrongBg, Btn, BtnHover, Done, Pill, PillHover, Cage, BadgeOff, ActiveBtn;

        static Color C(int r, int g, int b) { return Color.FromArgb(r, g, b); }

        public static Palette Light()
        {
            Palette p = new Palette();
            p.Bg = C(255, 255, 255); p.Board = C(255, 255, 255);
            p.Text = C(52, 72, 97); p.Given = C(52, 72, 97); p.User = C(50, 90, 175);
            p.Accent = C(50, 90, 175); p.AccentHover = C(38, 72, 148); p.Muted = C(110, 124, 140);
            p.Thin = C(200, 207, 219); p.Thick = C(52, 72, 97);
            p.Peer = C(226, 235, 243); p.Same = C(195, 215, 234); p.Sel = C(187, 222, 251);
            p.Wrong = C(229, 92, 108); p.WrongBg = C(247, 218, 223);
            p.Btn = C(238, 242, 248); p.BtnHover = C(222, 230, 242); p.Done = C(201, 210, 222);
            p.Pill = C(227, 236, 250); p.PillHover = C(242, 245, 250);
            p.Cage = C(95, 110, 135); p.BadgeOff = C(160, 172, 188); p.ActiveBtn = C(214, 226, 247);
            return p;
        }

        public static Palette Dark()
        {
            Palette p = new Palette();
            p.Bg = C(21, 24, 31); p.Board = C(28, 32, 41);
            p.Text = C(222, 228, 238); p.Given = C(222, 228, 238); p.User = C(122, 168, 255);
            p.Accent = C(70, 118, 220); p.AccentHover = C(92, 140, 240); p.Muted = C(162, 172, 189);
            p.Thin = C(55, 62, 76); p.Thick = C(150, 160, 182);
            p.Peer = C(37, 44, 58); p.Same = C(50, 68, 102); p.Sel = C(56, 86, 138);
            p.Wrong = C(245, 112, 124); p.WrongBg = C(88, 40, 50);
            p.Btn = C(36, 41, 52); p.BtnHover = C(48, 55, 70); p.Done = C(70, 78, 94);
            p.Pill = C(42, 58, 92); p.PillHover = C(34, 39, 50);
            p.Cage = C(168, 180, 204); p.BadgeOff = C(90, 100, 118); p.ActiveBtn = C(48, 68, 110);
            return p;
        }
    }

    class Record
    {
        public int Mode, Diff, Seconds, Mistakes, Hints; // Mistakes = failed checks for blind games
        public bool Blind;
        public DateTime Date;
    }

    // ------------------------------------------------------------------
    // Main window: everything is custom-painted in a 900x660 design space
    // and scaled to the window size.
    // ------------------------------------------------------------------
    class MainForm : Form
    {
        const float W0 = 900f, H0 = 660f;
        const int MaxMistakes = 3, MaxHints = 3;
        static readonly string[] DiffNames = { "Лёгкий", "Средний", "Сложный", "Эксперт" };
        static readonly string[] ModeNames = { "Классика", "Киллер" };

        enum GameState { Playing, Won, Lost }

        class Hit
        {
            public RectangleF R; public Action A;
            public Hit(RectangleF r, Action a) { R = r; A = a; }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        static readonly StringFormat SfCenter = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap
        };

        // theme
        bool dark = false;
        Palette P = Palette.Light();

        // game state
        int mode = 0; // 0 = classic, 1 = killer
        int[] solution = new int[81];
        int[] board = new int[81];
        int[] notes = new int[81];
        bool[] given = new bool[81];
        int[] cageOf = null, cageSum = null;
        int difficulty = 0, selected = -1, mistakes = 0, hintsLeft = MaxHints, elapsed = 0;
        bool notesMode = false, paused = false, suppressAutoPause = false;
        // blind mode: correctness is hidden until the player submits a full board
        bool blind = false, blindPref = false;
        int failedChecks = 0, lastErrors = 0;
        GameState state = GameState.Playing;
        Stack<int[]> undo = new Stack<int[]>();
        Random rnd = new Random();
        Timer timer;

        // records
        List<Record> records = new List<Record>();
        Record lastRecord = null;
        bool showRecords = false, pausedBeforeRecords = false;
        int recMode = 0, recDiff = 0, recScroll = 0;
        const int MaxRecords = 25, VisibleRows = 10;
        int[,] winCount = new int[2, 4]; // total wins, kept even though only the top 25 times are stored

        // layout
        float scale = 1f, offX = 0f, offY = 0f;
        PointF mouse = new PointF(-1, -1);
        int hoverIndex = -1;
        List<Hit> hits = new List<Hit>();
        readonly RectangleF boardRect = new RectangleF(30, 98, 532, 532);
        const float Cell = 532f / 9f;
        Dictionary<string, Font> fonts = new Dictionary<string, Font>();

        string DataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SudokuApp"); }
        }

        public MainForm()
        {
            Text = "Судоку";
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            ResizeRedraw = true;
            KeyPreview = true;

            float dpi = 1f;
            using (Graphics g = CreateGraphics()) dpi = g.DpiX / 96f;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            float f = Math.Min(dpi, Math.Min(wa.Width * 0.92f / W0, (wa.Height - 40 * dpi) * 0.92f / H0));
            ClientSize = new Size((int)(W0 * f), (int)(H0 * f));
            MinimumSize = SizeFromClientSize(new Size((int)(W0 * 0.7f * f), (int)(H0 * 0.7f * f)));

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            timer = new Timer();
            timer.Interval = 1000;
            timer.Tick += delegate
            {
                if (state == GameState.Playing && !paused && !showRecords && WindowState != FormWindowState.Minimized)
                {
                    elapsed++;
                    Invalidate();
                }
            };
            timer.Start();

            LoadSettings();
            ApplyTheme();
            LoadRecords();
            if (!LoadGame()) NewGame(0, 0);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTitleBar();
        }

        void ApplyTheme()
        {
            P = dark ? Palette.Dark() : Palette.Light();
            BackColor = P.Bg;
            ApplyTitleBar();
            Invalidate();
        }

        void ApplyTitleBar()
        {
            if (!IsHandleCreated) return;
            try
            {
                int v = dark ? 1 : 0;
                if (DwmSetWindowAttribute(Handle, 20, ref v, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref v, 4);
                // force the non-client area to repaint
                if (WindowState == FormWindowState.Normal) { Width += 1; Width -= 1; }
            }
            catch { }
        }

        void ToggleTheme()
        {
            dark = !dark;
            ApplyTheme();
            SaveSettings();
        }

        // ---------------------------------------------------------- game logic

        static bool IsPeer(int a, int b)
        {
            return a / 9 == b / 9 || a % 9 == b % 9 || Generator.Box(a) == Generator.Box(b);
        }

        bool Killer { get { return mode == 1 && cageOf != null; } }

        bool CanPlay() { return state == GameState.Playing && !paused && !showRecords; }

        void NewGame(int newMode, int diff)
        {
            Cursor = Cursors.WaitCursor;
            int[] puz, sol, co = null, cs = null;
            Generator gen = new Generator(rnd);
            if (newMode == 1) gen.GenerateKiller(diff, out puz, out sol, out co, out cs);
            else gen.Generate(diff, out puz, out sol);
            Cursor = Cursors.Default;

            mode = newMode;
            solution = sol;
            cageOf = co;
            cageSum = cs;
            difficulty = diff;
            for (int i = 0; i < 81; i++)
            {
                board[i] = puz[i];
                given[i] = puz[i] != 0;
                notes[i] = 0;
            }
            selected = -1;
            mistakes = 0;
            hintsLeft = MaxHints;
            elapsed = 0;
            notesMode = false;
            paused = false;
            blind = blindPref;
            failedChecks = 0;
            lastErrors = 0;
            lastRecord = null;
            state = GameState.Playing;
            undo.Clear();
            Invalidate();
        }

        bool HasProgress()
        {
            for (int i = 0; i < 81; i++)
                if (!given[i] && (board[i] != 0 || notes[i] != 0)) return true;
            return false;
        }

        bool ConfirmNewGame(int newMode, int diff)
        {
            if (state == GameState.Playing && HasProgress())
            {
                suppressAutoPause = true;
                DialogResult r = MessageBox.Show(this,
                    "Начать новую игру (" + ModeNames[newMode] + ", " + DiffNames[diff] + (blindPref ? ", вслепую" : "") +
                    ")?\nТекущий прогресс будет потерян.",
                    "Новая игра", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                suppressAutoPause = false;
                if (r != DialogResult.Yes) return false;
            }
            NewGame(newMode, diff);
            return true;
        }

        // switching blind mode starts a new game with the other setting
        void ToggleBlind()
        {
            bool old = blindPref;
            blindPref = !blind;
            if (ConfirmNewGame(mode, difficulty)) SaveSettings();
            else blindPref = old;
        }

        bool BoardFull()
        {
            for (int i = 0; i < 81; i++) if (board[i] == 0) return false;
            return true;
        }

        bool CanSubmit() { return blind && CanPlay() && BoardFull(); }

        // blind mode: check the full board; win, or show the "errors found" screen
        void Submit()
        {
            if (!CanSubmit()) return;
            int errors = 0;
            for (int i = 0; i < 81; i++) if (board[i] != solution[i]) errors++;
            if (errors == 0) { CheckWin(); Invalidate(); return; }
            failedChecks++;
            lastErrors = errors;
            state = GameState.Lost;
            Invalidate();
        }

        static string ErrorsWord(int n)
        {
            int m10 = n % 10, m100 = n % 100;
            if (m10 == 1 && m100 != 11) return "ошибка";
            if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return "ошибки";
            return "ошибок";
        }

        void PushUndo()
        {
            int[] snap = new int[162];
            Array.Copy(board, 0, snap, 0, 81);
            Array.Copy(notes, 0, snap, 81, 81);
            undo.Push(snap);
        }

        void Undo()
        {
            if (!CanPlay() || undo.Count == 0) return;
            int[] s = undo.Pop();
            Array.Copy(s, 0, board, 0, 81);
            Array.Copy(s, 81, notes, 0, 81);
            Invalidate();
        }

        bool IsLocked(int i)
        {
            // in blind mode locking correct digits would give the answer away
            return given[i] || (!blind && board[i] != 0 && board[i] == solution[i]);
        }

        bool IsNotePeer(int a, int b)
        {
            return IsPeer(a, b) || (Killer && cageOf[a] == cageOf[b]);
        }

        void ClearPeerNotes(int cell, int d)
        {
            for (int j = 0; j < 81; j++)
                if (j != cell && IsNotePeer(cell, j)) notes[j] &= ~(1 << d);
        }

        void InputDigit(int d)
        {
            if (!CanPlay() || selected < 0 || IsLocked(selected)) return;
            int s = selected;

            if (notesMode)
            {
                if (board[s] != 0) return;
                PushUndo();
                notes[s] ^= 1 << d;
                Invalidate();
                return;
            }

            if (board[s] == d) return;
            PushUndo();
            board[s] = d;
            notes[s] = 0;
            if (blind)
            {
                // no feedback at all: notes are cleared for any digit, right or wrong
                ClearPeerNotes(s, d);
            }
            else if (d != solution[s])
            {
                mistakes++;
                if (mistakes >= MaxMistakes) state = GameState.Lost;
            }
            else
            {
                ClearPeerNotes(s, d);
                CheckWin();
            }
            Invalidate();
        }

        void Erase()
        {
            if (!CanPlay() || selected < 0 || IsLocked(selected)) return;
            if (board[selected] == 0 && notes[selected] == 0) return;
            PushUndo();
            board[selected] = 0;
            notes[selected] = 0;
            Invalidate();
        }

        void Hint()
        {
            if (!CanPlay() || hintsLeft <= 0) return;
            int t = -1;
            // in blind mode a hint only fills empty cells, so it can't reveal which digits are wrong
            if (selected >= 0 && board[selected] != solution[selected] && (!blind || board[selected] == 0)) t = selected;
            else
            {
                List<int> open = new List<int>();
                for (int i = 0; i < 81; i++)
                    if (blind ? board[i] == 0 : board[i] != solution[i]) open.Add(i);
                if (open.Count == 0) return;
                t = open[rnd.Next(open.Count)];
            }
            PushUndo();
            board[t] = solution[t];
            notes[t] = 0;
            ClearPeerNotes(t, solution[t]);
            selected = t;
            hintsLeft--;
            if (!blind) CheckWin();
            Invalidate();
        }

        void CheckWin()
        {
            for (int i = 0; i < 81; i++) if (board[i] != solution[i]) return;
            state = GameState.Won;
            paused = false;
            Record r = new Record();
            r.Mode = mode; r.Diff = difficulty; r.Seconds = elapsed;
            r.Mistakes = blind ? failedChecks : mistakes; r.Hints = MaxHints - hintsLeft; r.Date = DateTime.Now;
            r.Blind = blind;
            records.Add(r);
            lastRecord = r;
            winCount[mode, difficulty]++;
            PruneRecords(mode, difficulty);
            SaveRecords();
            SaveGame();
        }

        void SecondChance()
        {
            if (state != GameState.Lost) return;
            if (!blind) mistakes = MaxMistakes - 1; // blind: back to the board to find the errors
            state = GameState.Playing;
            Invalidate();
        }

        void TogglePause()
        {
            if (state != GameState.Playing || showRecords) return;
            paused = !paused;
            Invalidate();
        }

        void ToggleNotes()
        {
            if (state != GameState.Playing) return;
            notesMode = !notesMode;
            Invalidate();
        }

        void MoveSel(int dr, int dc)
        {
            if (!CanPlay()) return;
            if (selected < 0) { selected = 40; Invalidate(); return; }
            int r = (selected / 9 + dr + 9) % 9, c = (selected % 9 + dc + 9) % 9;
            selected = r * 9 + c;
            Invalidate();
        }

        int Remaining(int d)
        {
            int n = 0;
            // blind mode counts every placed digit, otherwise only correct ones
            for (int i = 0; i < 81; i++) if (board[i] == d && (blind || solution[i] == d)) n++;
            return 9 - n;
        }

        static string FormatTime(int sec)
        {
            TimeSpan t = TimeSpan.FromSeconds(sec);
            if (t.TotalHours >= 1) return string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
            return string.Format("{0:00}:{1:00}", t.Minutes, t.Seconds);
        }

        // ---------------------------------------------------------- records

        List<Record> RecordsFor(int m, int d)
        {
            List<Record> list = records.FindAll(delegate(Record r) { return r.Mode == m && r.Diff == d; });
            list.Sort(delegate(Record a, Record b)
            {
                int c = a.Seconds.CompareTo(b.Seconds);
                return c != 0 ? c : a.Date.CompareTo(b.Date);
            });
            return list;
        }

        void OpenRecords()
        {
            if (showRecords) return;
            pausedBeforeRecords = paused;
            showRecords = true;
            recMode = mode;
            recDiff = difficulty;
            recScroll = 0;
            // make the just-finished game visible in the list
            int idx = lastRecord != null ? RecordsFor(mode, difficulty).IndexOf(lastRecord) : -1;
            if (idx >= VisibleRows) recScroll = idx - VisibleRows + 1;
            Invalidate();
        }

        void SelectRecordTab(int m, int d)
        {
            recMode = m;
            recDiff = d;
            recScroll = 0;
            Invalidate();
        }

        // keep only the best MaxRecords times for a mode + difficulty
        void PruneRecords(int m, int d)
        {
            List<Record> list = RecordsFor(m, d);
            for (int i = MaxRecords; i < list.Count; i++) records.Remove(list[i]);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!showRecords) return;
            int max = Math.Max(0, RecordsFor(recMode, recDiff).Count - VisibleRows);
            int next = Math.Max(0, Math.Min(max, recScroll - Math.Sign(e.Delta) * 2));
            if (next != recScroll) { recScroll = next; Invalidate(); }
        }

        void CloseRecords()
        {
            if (!showRecords) return;
            showRecords = false;
            paused = pausedBeforeRecords;
            Invalidate();
        }

        void ClearRecords()
        {
            List<Record> list = RecordsFor(recMode, recDiff);
            if (list.Count == 0) return;
            suppressAutoPause = true;
            DialogResult r = MessageBox.Show(this,
                "Удалить все рекорды для режима «" + ModeNames[recMode] + "», уровень «" + DiffNames[recDiff] + "»?\nЭто действие нельзя отменить.",
                "Очистить рекорды", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            suppressAutoPause = false;
            if (r != DialogResult.Yes) return;
            records.RemoveAll(delegate(Record x) { return x.Mode == recMode && x.Diff == recDiff; });
            winCount[recMode, recDiff] = 0;
            recScroll = 0;
            SaveRecords();
            Invalidate();
        }

        // ---------------------------------------------------------- persistence

        static string Csv(int[] a)
        {
            string[] s = new string[a.Length];
            for (int i = 0; i < a.Length; i++) s[i] = a[i].ToString();
            return string.Join(",", s);
        }

        static int[] ParseCsv(string s)
        {
            if (string.IsNullOrEmpty(s) || s == "-") return null;
            string[] p = s.Split(',');
            int[] r = new int[p.Length];
            for (int i = 0; i < p.Length; i++) r[i] = int.Parse(p[i]);
            return r;
        }

        void SaveGame()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                string path = Path.Combine(DataDir, "save.txt");
                if (state != GameState.Playing) { if (File.Exists(path)) File.Delete(path); return; }
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("v3");
                sb.AppendLine(mode + "," + difficulty + "," + elapsed + "," + mistakes + "," + hintsLeft + "," + (notesMode ? 1 : 0) +
                    "," + (blind ? 1 : 0) + "," + failedChecks + "," + lastErrors);
                StringBuilder a = new StringBuilder(), b = new StringBuilder(), c = new StringBuilder();
                for (int i = 0; i < 81; i++)
                {
                    a.Append(solution[i]); b.Append(board[i]); c.Append(given[i] ? '1' : '0');
                }
                sb.AppendLine(a.ToString());
                sb.AppendLine(b.ToString());
                sb.AppendLine(c.ToString());
                sb.AppendLine(Csv(notes));
                sb.AppendLine(Killer ? Csv(cageOf) : "-");
                sb.AppendLine(Killer ? Csv(cageSum) : "-");
                File.WriteAllText(path, sb.ToString());
            }
            catch { }
        }

        bool LoadGame()
        {
            try
            {
                string path = Path.Combine(DataDir, "save.txt");
                if (!File.Exists(path)) return false;
                string[] L = File.ReadAllLines(path);
                bool v3 = L.Length >= 8 && L[0] == "v3";
                bool v2 = v3 || (L.Length >= 8 && L[0] == "v2");
                bool v1 = L.Length >= 6 && L[0] == "v1";
                if (!v1 && !v2) return false;

                string[] h = L[1].Split(',');
                int o = v2 ? 1 : 0;
                if (h.Length != 5 + o + (v3 ? 3 : 0) || L[2].Length != 81 || L[3].Length != 81 || L[4].Length != 81) return false;
                int m = v2 ? int.Parse(h[0]) : 0;
                int diff = int.Parse(h[o]);
                if (diff < 0 || diff > 3 || m < 0 || m > 1) return false;

                int[] nts = ParseCsv(L[5]);
                if (nts == null || nts.Length != 81) return false;
                int[] co = null, cs = null;
                if (m == 1)
                {
                    co = ParseCsv(L[6]); cs = ParseCsv(L[7]);
                    if (co == null || cs == null || co.Length != 81) return false;
                    foreach (int x in co) if (x < 0 || x >= cs.Length) return false;
                }

                int[] sol = new int[81], brd = new int[81];
                bool[] giv = new bool[81];
                for (int i = 0; i < 81; i++)
                {
                    sol[i] = L[2][i] - '0';
                    brd[i] = L[3][i] - '0';
                    giv[i] = L[4][i] == '1';
                    if (sol[i] < 1 || sol[i] > 9 || brd[i] < 0 || brd[i] > 9) return false;
                }
                mode = m;
                difficulty = diff;
                elapsed = int.Parse(h[o + 1]);
                mistakes = int.Parse(h[o + 2]);
                hintsLeft = int.Parse(h[o + 3]);
                notesMode = h[o + 4] == "1";
                blind = v3 && h[o + 5] == "1";
                blindPref = blind;
                failedChecks = v3 ? int.Parse(h[o + 6]) : 0;
                lastErrors = v3 ? int.Parse(h[o + 7]) : 0;
                solution = sol; board = brd; notes = nts; given = giv;
                cageOf = co; cageSum = cs;
                state = mistakes >= MaxMistakes ? GameState.Lost : GameState.Playing;
                selected = -1;
                paused = false;
                undo.Clear();
                return true;
            }
            catch { return false; }
        }

        void SaveRecords()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                List<string> lines = new List<string>();
                foreach (Record r in records)
                    lines.Add(string.Join(";", new string[] {
                        r.Mode.ToString(), r.Diff.ToString(), r.Seconds.ToString(),
                        r.Date.Ticks.ToString(CultureInfo.InvariantCulture), r.Mistakes.ToString(), r.Hints.ToString(),
                        r.Blind ? "1" : "0" }));
                for (int m = 0; m < 2; m++)
                    for (int d = 0; d < 4; d++)
                        if (winCount[m, d] > 0) lines.Add("wins;" + m + ";" + d + ";" + winCount[m, d]);
                File.WriteAllLines(Path.Combine(DataDir, "records.txt"), lines.ToArray());
            }
            catch { }
        }

        void LoadRecords()
        {
            records.Clear();
            try
            {
                string path = Path.Combine(DataDir, "records.txt");
                if (!File.Exists(path)) { ImportOldStats(); return; }
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] p = line.Split(';');
                    if (p.Length == 4 && p[0] == "wins")
                    {
                        int wm = int.Parse(p[1]), wd = int.Parse(p[2]);
                        if (wm >= 0 && wm < 2 && wd >= 0 && wd < 4) winCount[wm, wd] = int.Parse(p[3]);
                        continue;
                    }
                    if (p.Length != 6 && p.Length != 7) continue;
                    Record r = new Record();
                    r.Mode = int.Parse(p[0]); r.Diff = int.Parse(p[1]); r.Seconds = int.Parse(p[2]);
                    r.Date = new DateTime(long.Parse(p[3], CultureInfo.InvariantCulture));
                    r.Mistakes = int.Parse(p[4]); r.Hints = int.Parse(p[5]);
                    r.Blind = p.Length == 7 && p[6] == "1";
                    if (r.Mode < 0 || r.Mode > 1 || r.Diff < 0 || r.Diff > 3) continue;
                    records.Add(r);
                }
            }
            catch { }
            FinishLoadingRecords();
        }

        void FinishLoadingRecords()
        {
            bool changed = false;
            for (int m = 0; m < 2; m++)
                for (int d = 0; d < 4; d++)
                {
                    int n = RecordsFor(m, d).Count;
                    if (winCount[m, d] < n) { winCount[m, d] = n; changed = true; }
                    if (n > MaxRecords) { PruneRecords(m, d); changed = true; }
                }
            if (changed) SaveRecords();
        }

        // first version kept only a best time per difficulty (classic mode) in stats.txt
        void ImportOldStats()
        {
            try
            {
                string old = Path.Combine(DataDir, "stats.txt");
                if (!File.Exists(old)) return;
                string[] oldLines = File.ReadAllLines(old);
                string[] best = oldLines[0].Split(',');
                string[] oldWins = oldLines.Length > 1 ? oldLines[1].Split(',') : new string[0];
                for (int d = 0; d < 4 && d < oldWins.Length; d++) winCount[0, d] = int.Parse(oldWins[d]);
                DateTime when = File.GetLastWriteTime(old);
                for (int d = 0; d < 4 && d < best.Length; d++)
                {
                    int s = int.Parse(best[d]);
                    if (s <= 0) continue;
                    Record r = new Record();
                    r.Mode = 0; r.Diff = d; r.Seconds = s; r.Date = when;
                    records.Add(r);
                }
                SaveRecords();
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllText(Path.Combine(DataDir, "settings.txt"),
                    "dark=" + (dark ? 1 : 0) + "\nblind=" + (blindPref ? 1 : 0));
            }
            catch { }
        }

        void LoadSettings()
        {
            try
            {
                string path = Path.Combine(DataDir, "settings.txt");
                if (!File.Exists(path)) return;
                string s = File.ReadAllText(path);
                dark = s.Contains("dark=1");
                blindPref = s.Contains("blind=1");
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SaveGame();
            SaveSettings();
            base.OnFormClosing(e);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (suppressAutoPause) return;
            if (state == GameState.Playing && !paused && !showRecords)
            {
                paused = true;
                Invalidate();
            }
        }

        // ---------------------------------------------------------- input

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            bool ctrl = (keyData & Keys.Control) != 0;

            if (showRecords)
            {
                if (k == Keys.Escape) { CloseRecords(); return true; }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            if (ctrl && k == Keys.Z) { Undo(); return true; }
            if (ctrl) return base.ProcessCmdKey(ref msg, keyData);

            if (k >= Keys.D1 && k <= Keys.D9) { InputDigit(k - Keys.D0); return true; }
            if (k >= Keys.NumPad1 && k <= Keys.NumPad9) { InputDigit(k - Keys.NumPad0); return true; }

            switch (k)
            {
                case Keys.Up: case Keys.W: MoveSel(-1, 0); return true;
                case Keys.Down: case Keys.S: MoveSel(1, 0); return true;
                case Keys.Left: case Keys.A: MoveSel(0, -1); return true;
                case Keys.Right: case Keys.D: MoveSel(0, 1); return true;
                case Keys.Delete: case Keys.Back: case Keys.D0: case Keys.NumPad0: Erase(); return true;
                case Keys.N: ToggleNotes(); return true;
                case Keys.H: Hint(); return true;
                case Keys.U: Undo(); return true;
                case Keys.T: ToggleTheme(); return true;
                case Keys.R: OpenRecords(); return true;
                case Keys.B: ToggleBlind(); return true;
                case Keys.Enter: Submit(); return true;
                case Keys.Space: case Keys.P: case Keys.Escape: TogglePause(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        PointF ToDesign(Point p)
        {
            return new PointF((p.X - offX) / scale, (p.Y - offY) / scale);
        }

        int HitIndexAt(PointF p)
        {
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].R.Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            PointF p = ToDesign(e.Location);
            int hi = HitIndexAt(p);
            if (hi >= 0) { if (hits[hi].A != null) hits[hi].A(); return; }

            if (CanPlay() && boardRect.Contains(p))
            {
                int c = (int)((p.X - boardRect.X) / Cell), r = (int)((p.Y - boardRect.Y) / Cell);
                if (r >= 0 && r < 9 && c >= 0 && c < 9)
                {
                    selected = r * 9 + c;
                    Invalidate();
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            mouse = ToDesign(e.Location);
            int hi = HitIndexAt(mouse);
            // hand cursor only over real buttons; plain arrow over the board cells
            bool clickable = hi >= 0 && hits[hi].A != null;
            Cursor = clickable ? Cursors.Hand : Cursors.Default;
            if (hi != hoverIndex) { hoverIndex = hi; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            mouse = new PointF(-1, -1);
            if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
        }

        // ---------------------------------------------------------- drawing helpers

        // Windows 11 ships "Segoe UI Variable" with optical sizes tuned for small and large text;
        // on older systems fall back to classic Segoe UI.
        static readonly bool HasVariableFont = HasFamily("Segoe UI Variable Text");

        static bool HasFamily(string name)
        {
            try
            {
                using (InstalledFontCollection fc = new InstalledFontCollection())
                    foreach (FontFamily f in fc.Families) if (f.Name == name) return true;
            }
            catch { }
            return false;
        }

        Font F(float size, bool bold)
        {
            // keep small text legible when the window is shrunk
            if (size * scale < 11f) size = Math.Min(11f / scale, size * 1.2f);
            bool small = size * scale < 15f;
            string fam;
            if (!HasVariableFont) fam = !bold && small ? "Segoe UI Semibold" : "Segoe UI";
            else if (bold) fam = "Segoe UI Variable Text";
            else if (size >= 28) fam = "Segoe UI Variable Display";
            else if (small) fam = "Segoe UI Variable Text Semibold";
            else fam = "Segoe UI Variable Text";
            return F(size, bold, fam);
        }

        Font F(float size, bool bold, string family)
        {
            string key = family + "|" + size.ToString("0.0", CultureInfo.InvariantCulture) + bold;
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                f = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                fonts[key] = f;
            }
            return f;
        }

        // Centers text by the actual ink of the glyphs (not the font's line box, whose
        // internal leading makes digits look off-centre), then fills it as a path.
        void DrawGlyphCentered(Graphics g, string s, float size, Color c, RectangleF r)
        {
            Font f = F(size, false);
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddString(s, f.FontFamily, (int)f.Style, f.Size, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF b = path.GetBounds();
                using (Matrix m = new Matrix())
                {
                    m.Translate(r.X + (r.Width - b.Width) / 2f - b.X, r.Y + (r.Height - b.Height) / 2f - b.Y);
                    path.Transform(m);
                }
                using (SolidBrush br = new SolidBrush(c)) g.FillPath(br, path);
            }
        }

        // like DrawText, but shrinks the font if the text would not fit the rectangle's width
        void DrawTextFit(Graphics g, string s, float size, bool bold, Color c, RectangleF r)
        {
            Font f = F(size, bold);
            float w = g.MeasureString(s, f).Width;
            if (w > r.Width) f = F(f.Size * r.Width / w, bold, f.FontFamily.Name);
            DrawText(g, s, f, c, r);
        }

        static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void FillRound(Graphics g, Color c, RectangleF r, float rad)
        {
            using (GraphicsPath p = Round(r, rad))
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }

        static void DrawText(Graphics g, string s, Font f, Color c, RectangleF r)
        {
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, r, SfCenter);
        }

        static void TextAt(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, x, y);
        }

        bool Hover(RectangleF r) { return r.Contains(mouse); }

        void AddHit(RectangleF r, Action a) { hits.Add(new Hit(r, a)); }

        void DrawButton(Graphics g, RectangleF r, string text, bool primary, Action a)
        {
            if (primary) FillRound(g, Hover(r) ? P.AccentHover : P.Accent, r, 10);
            else FillRound(g, Hover(r) ? P.BtnHover : P.Btn, r, 10);
            DrawText(g, text, F(17, true), primary ? Color.White : P.User, r);
            AddHit(r, a);
        }

        // segmented "Классика | Киллер" control
        void DrawModeSwitch(Graphics g, float x, float y, int current, Action<int> pick)
        {
            RectangleF all = new RectangleF(x, y, 196, 32);
            FillRound(g, P.Btn, all, 16);
            for (int k = 0; k < 2; k++)
            {
                RectangleF r = new RectangleF(x + 3 + k * 95, y + 3, 95, 26);
                if (k == current) FillRound(g, P.Accent, r, 13);
                else if (Hover(r)) FillRound(g, P.BtnHover, r, 13);
                DrawText(g, ModeNames[k], F(14, k == current), k == current ? Color.White : P.Text, r);
                int kk = k;
                AddHit(r, delegate { pick(kk); });
            }
        }

        void DrawDiffTabs(Graphics g, float x, float y, int current, Action<int> pick)
        {
            for (int k = 0; k < 4; k++)
            {
                bool cur = k == current;
                Font f = F(15, cur);
                float w = g.MeasureString(DiffNames[k], f).Width + 14;
                RectangleF r = new RectangleF(x, y, w, 32);
                if (cur) FillRound(g, P.Pill, r, 16);
                else if (Hover(r)) FillRound(g, P.PillHover, r, 16);
                DrawText(g, DiffNames[k], f, cur ? P.User : P.Text, r);
                int kk = k;
                AddHit(r, delegate { pick(kk); });
                x += w + 1;
            }
        }

        void DrawCircleIcon(Graphics g, RectangleF r, string glyph, float size, Action a)
        {
            using (SolidBrush b = new SolidBrush(Hover(r) ? P.BtnHover : P.Btn)) g.FillEllipse(b, r);
            DrawText(g, glyph, F(size, false, "Segoe UI Symbol"), P.User, new RectangleF(r.X, r.Y + 1, r.Width, r.Height));
            AddHit(r, a);
        }

        // ---------------------------------------------------------- painting

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(P.Bg);
            scale = Math.Min(ClientSize.Width / W0, ClientSize.Height / H0);
            if (scale <= 0) return;
            offX = (ClientSize.Width - W0 * scale) / 2f;
            offY = (ClientSize.Height - H0 * scale) / 2f;
            g.TranslateTransform(offX, offY);
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            hits.Clear();
            DrawHeader(g);
            DrawBoard(g);
            DrawPanel(g);
            DrawOverlay(g);
            if (showRecords) DrawRecords(g);
        }

        void DrawHeader(Graphics g)
        {
            TextAt(g, "Судоку", F(30, true), P.Text, 24, 10);

            DrawModeSwitch(g, 30, 56, mode, delegate(int m) { if (m != mode) ConfirmNewGame(m, difficulty); });
            DrawDiffTabs(g, 236, 56, difficulty, delegate(int d) { ConfirmNewGame(mode, d); });

            // records + theme buttons
            RectangleF rb = new RectangleF(676, 14, 140, 40);
            FillRound(g, Hover(rb) ? P.BtnHover : P.Btn, rb, 20);
            DrawText(g, "★", F(17, false, "Segoe UI Symbol"), P.User, new RectangleF(rb.X + 12, rb.Y, 24, rb.Height));
            DrawText(g, "Рекорды", F(15, true), P.User, new RectangleF(rb.X + 30, rb.Y, rb.Width - 36, rb.Height));
            AddHit(rb, OpenRecords);

            DrawCircleIcon(g, new RectangleF(826, 12, 44, 44), dark ? "☀" : "☾", dark ? 22 : 22, ToggleTheme);

            // blind-mode switch (applies to the current game; toggling starts a new one)
            RectangleF bt = new RectangleF(162, 16, 150, 34);
            FillRound(g, Hover(bt) ? P.BtnHover : P.Btn, bt, 17);
            RectangleF track = new RectangleF(bt.X + 10, bt.Y + 8, 34, 18);
            FillRound(g, blind ? P.Accent : P.BadgeOff, track, 9);
            using (SolidBrush knob = new SolidBrush(Color.White))
                g.FillEllipse(knob, blind ? track.Right - 16 : track.X + 2, track.Y + 2, 14, 14);
            DrawText(g, "Вслепую", F(15, blind), blind ? P.User : P.Text, new RectangleF(track.Right + 4, bt.Y, bt.Right - track.Right - 10, bt.Height));
            AddHit(bt, ToggleBlind);

            List<Record> list = RecordsFor(mode, difficulty);
            string best = list.Count > 0 ? FormatTime(list[0].Seconds) : "—";
            TextAt(g, "Лучшее: " + best + "   Побед: " + winCount[mode, difficulty], F(14, false), P.Muted, 600, 63);
        }

        bool SameCage(int r1, int c1, int r2, int c2)
        {
            if (r2 < 0 || r2 > 8 || c2 < 0 || c2 > 8) return false;
            return cageOf[r1 * 9 + c1] == cageOf[r2 * 9 + c2];
        }

        void DrawBoard(Graphics g)
        {
            RectangleF br = boardRect;
            using (SolidBrush wb = new SolidBrush(P.Board)) g.FillRectangle(wb, br);

            bool hide = paused && state == GameState.Playing;
            bool showSel = state == GameState.Playing && !paused && selected >= 0;
            int selVal = showSel ? board[selected] : 0;
            Color[] bgs = new Color[81];

            for (int i = 0; i < 81; i++)
            {
                RectangleF cr = CellRect(i);
                bool wrong = !blind && board[i] != 0 && board[i] != solution[i];
                Color bg = P.Board;
                if (showSel)
                {
                    if (IsPeer(selected, i)) bg = P.Peer;
                    if (selVal != 0 && board[i] == selVal) bg = P.Same;
                    if (selVal != 0 && board[i] == selVal && wrong && i != selected) bg = P.WrongBg;
                    if (i == selected) bg = P.Sel;
                }
                bgs[i] = bg;
                if (bg != P.Board)
                    using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, cr);
            }

            // grid
            g.SmoothingMode = SmoothingMode.None;
            using (Pen thin = new Pen(P.Thin, 1f))
            using (Pen thick = new Pen(P.Thick, 2f))
            {
                for (int k = 1; k < 9; k++)
                {
                    if (k % 3 == 0) continue;
                    float p = k * Cell;
                    g.DrawLine(thin, br.X + p, br.Y, br.X + p, br.Bottom);
                    g.DrawLine(thin, br.X, br.Y + p, br.Right, br.Y + p);
                }
                for (int k = 1; k < 3; k++)
                {
                    float p = k * Cell * 3;
                    g.DrawLine(thick, br.X + p, br.Y, br.X + p, br.Bottom);
                    g.DrawLine(thick, br.X, br.Y + p, br.Right, br.Y + p);
                }
            }
            using (Pen outer = new Pen(P.Thick, 2.5f)) g.DrawRectangle(outer, br.X, br.Y, br.Width, br.Height);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (hide) return;

            if (Killer) DrawCages(g, bgs);

            for (int i = 0; i < 81; i++)
            {
                RectangleF cr = CellRect(i);
                if (board[i] != 0)
                {
                    bool wrong = !blind && board[i] != solution[i];
                    Color fc = given[i] ? P.Given : (wrong ? P.Wrong : P.User);
                    // in killer mode nudge slightly down so the digit clears the cage-sum label
                    float dy = Killer ? 2 : 0;
                    DrawGlyphCentered(g, board[i].ToString(), Killer ? 29 : 32, fc, new RectangleF(cr.X, cr.Y + dy, cr.Width, cr.Height));
                }
                else if (notes[i] != 0)
                {
                    // notes grid (pushed down a bit in killer mode to leave room for cage sums)
                    float nx = cr.X + (Killer ? 6 : 1), ny = cr.Y + (Killer ? 14 : 1);
                    float nw = (cr.Width - (Killer ? 10 : 2)) / 3f, nh = (cr.Height - (Killer ? 17 : 2)) / 3f;
                    for (int d = 1; d <= 9; d++)
                    {
                        if ((notes[i] & (1 << d)) == 0) continue;
                        RectangleF nr = new RectangleF(nx + ((d - 1) % 3) * nw, ny + ((d - 1) / 3) * nh, nw, nh);
                        bool hl = selVal == d;
                        DrawText(g, d.ToString(), F(Killer ? 11 : 13, hl), hl ? P.User : P.Muted, nr);
                    }
                }
            }
        }

        RectangleF CellRect(int i)
        {
            return new RectangleF(boardRect.X + (i % 9) * Cell, boardRect.Y + (i / 9) * Cell, Cell, Cell);
        }

        void DrawCages(Graphics g, Color[] bgs)
        {
            const float ins = 4.5f;
            using (Pen pen = new Pen(P.Cage, 1.2f))
            {
                pen.DashPattern = new float[] { 3f, 2.5f };
                for (int r = 0; r < 9; r++)
                    for (int c = 0; c < 9; c++)
                    {
                        float x0 = boardRect.X + c * Cell, y0 = boardRect.Y + r * Cell, x1 = x0 + Cell, y1 = y0 + Cell;
                        if (!SameCage(r, c, r - 1, c))
                        {
                            float a = SameCage(r, c, r, c - 1) ? (SameCage(r, c, r - 1, c - 1) ? x0 - ins : x0) : x0 + ins;
                            float b = SameCage(r, c, r, c + 1) ? (SameCage(r, c, r - 1, c + 1) ? x1 + ins : x1) : x1 - ins;
                            g.DrawLine(pen, a, y0 + ins, b, y0 + ins);
                        }
                        if (!SameCage(r, c, r + 1, c))
                        {
                            float a = SameCage(r, c, r, c - 1) ? (SameCage(r, c, r + 1, c - 1) ? x0 - ins : x0) : x0 + ins;
                            float b = SameCage(r, c, r, c + 1) ? (SameCage(r, c, r + 1, c + 1) ? x1 + ins : x1) : x1 - ins;
                            g.DrawLine(pen, a, y1 - ins, b, y1 - ins);
                        }
                        if (!SameCage(r, c, r, c - 1))
                        {
                            float a = SameCage(r, c, r - 1, c) ? (SameCage(r, c, r - 1, c - 1) ? y0 - ins : y0) : y0 + ins;
                            float b = SameCage(r, c, r + 1, c) ? (SameCage(r, c, r + 1, c - 1) ? y1 + ins : y1) : y1 - ins;
                            g.DrawLine(pen, x0 + ins, a, x0 + ins, b);
                        }
                        if (!SameCage(r, c, r, c + 1))
                        {
                            float a = SameCage(r, c, r - 1, c) ? (SameCage(r, c, r - 1, c + 1) ? y0 - ins : y0) : y0 + ins;
                            float b = SameCage(r, c, r + 1, c) ? (SameCage(r, c, r + 1, c + 1) ? y1 + ins : y1) : y1 - ins;
                            g.DrawLine(pen, x1 - ins, a, x1 - ins, b);
                        }
                    }
            }

            // sums in the top-left cell of each cage (cage ids are ordered by first cell)
            bool[] done = new bool[cageSum.Length];
            Font f = F(11, true);
            for (int i = 0; i < 81; i++)
            {
                int id = cageOf[i];
                if (done[id]) continue;
                done[id] = true;
                RectangleF cr = CellRect(i);
                string s = cageSum[id].ToString();
                SizeF sz = g.MeasureString(s, f);
                RectangleF lr = new RectangleF(cr.X + 2, cr.Y + 1, sz.Width - 2, 14);
                using (SolidBrush b = new SolidBrush(bgs[i])) g.FillRectangle(b, lr);
                TextAt(g, s, f, P.Text, cr.X + 1, cr.Y);
            }
        }

        void DrawPanel(Graphics g)
        {
            float px = 600;

            // stats row
            if (blind)
            {
                // nothing about correctness is shown; only how many checks have failed
                TextAt(g, "Проверки", F(13, false), P.Muted, px, 96);
                TextAt(g, failedChecks == 0 ? "—" : failedChecks.ToString(), F(23, true), P.Text, px - 2, 112);
            }
            else
            {
                TextAt(g, "Ошибки", F(13, false), P.Muted, px, 96);
                TextAt(g, mistakes + "/" + MaxMistakes, F(23, true), mistakes > 0 ? P.Wrong : P.Text, px - 2, 112);
            }
            TextAt(g, "Время", F(13, false), P.Muted, px + 115, 96);
            TextAt(g, FormatTime(elapsed), F(23, true), P.Text, px + 113, 112);

            RectangleF pr = new RectangleF(px + 224, 100, 46, 46);
            using (SolidBrush b = new SolidBrush(Hover(pr) ? P.BtnHover : P.Btn)) g.FillEllipse(b, pr);
            using (SolidBrush b = new SolidBrush(P.User))
            {
                float cx = pr.X + pr.Width / 2, cy = pr.Y + pr.Height / 2;
                if (paused || state != GameState.Playing)
                    g.FillPolygon(b, new PointF[] { new PointF(cx - 6, cy - 9), new PointF(cx - 6, cy + 9), new PointF(cx + 9, cy) });
                else
                {
                    g.FillRectangle(b, cx - 7, cy - 9, 5, 18);
                    g.FillRectangle(b, cx + 2, cy - 9, 5, 18);
                }
            }
            AddHit(pr, TogglePause);

            // action buttons
            string[] labels = { "Отменить", "Стереть", "Заметки", "Подсказка" };
            string[] icons = { "↶", "⌫", "✎", "?" };
            Action[] acts = { Undo, Erase, ToggleNotes, Hint };
            for (int k = 0; k < 4; k++)
            {
                float bx = px + k * 70;
                RectangleF hitR = new RectangleF(bx, 168, 60, 82);
                RectangleF circ = new RectangleF(bx + 4, 170, 52, 52);
                bool active = k == 2 && notesMode;
                Color fill = active ? P.ActiveBtn : (Hover(hitR) ? P.BtnHover : P.Btn);
                using (SolidBrush b = new SolidBrush(fill)) g.FillEllipse(b, circ);
                Font icf = k == 3 ? F(26, true) : F(k == 0 ? 32 : 24, false, "Segoe UI Symbol");
                DrawText(g, icons[k], icf, P.User, new RectangleF(circ.X, circ.Y + 1, circ.Width, circ.Height));
                DrawTextFit(g, labels[k], 13, false, P.Text, new RectangleF(bx - 4, 226, 68, 20));

                if (k == 2)
                {
                    RectangleF badge = new RectangleF(circ.Right - 22, circ.Y - 6, 36, 18);
                    FillRound(g, notesMode ? P.Accent : P.BadgeOff, badge, 9);
                    DrawTextFit(g, notesMode ? "ВКЛ" : "ВЫКЛ", 10, true, Color.White, new RectangleF(badge.X + 3, badge.Y, badge.Width - 6, badge.Height));
                }
                if (k == 3)
                {
                    RectangleF badge = new RectangleF(circ.Right - 14, circ.Y - 6, 20, 20);
                    using (SolidBrush b = new SolidBrush(hintsLeft > 0 ? P.Accent : P.BadgeOff)) g.FillEllipse(b, badge);
                    DrawText(g, hintsLeft.ToString(), F(11, true), Color.White, badge);
                }
                AddHit(hitR, acts[k]);
            }

            // number pad
            for (int d = 1; d <= 9; d++)
            {
                int r = (d - 1) / 3, c = (d - 1) % 3;
                RectangleF nr = new RectangleF(px + c * 93, 262 + r * 100, 84, 91);
                int rem = Remaining(d);
                bool done = rem <= 0;
                FillRound(g, !done && Hover(nr) ? P.BtnHover : P.Btn, nr, 10);
                Color dc = done ? P.Done : (notesMode ? P.Muted : P.User);
                DrawGlyphCentered(g, d.ToString(), 38, dc, new RectangleF(nr.X, nr.Y + 6, nr.Width, 58));
                if (!done) DrawText(g, rem.ToString(), F(13, false), P.Muted, new RectangleF(nr.X, nr.Y + 62, nr.Width, 22));
                int dd = d;
                AddHit(nr, delegate { InputDigit(dd); });
            }

            // new game, or in blind mode with a full board: check the solution
            RectangleF ng = new RectangleF(px, 576, 270, 54);
            if (CanSubmit())
            {
                FillRound(g, Hover(ng) ? P.AccentHover : P.Accent, ng, 10);
                // check mark + label, centred together as one group
                Font lf = F(18, true);
                float tw = g.MeasureString("Проверить решение", lf).Width;
                float x0 = ng.X + (ng.Width - (tw + 26)) / 2f;
                DrawText(g, "✓", F(20, true, "Segoe UI Symbol"), Color.White, new RectangleF(x0, ng.Y, 22, ng.Height));
                DrawText(g, "Проверить решение", lf, Color.White, new RectangleF(x0 + 26, ng.Y, tw, ng.Height));
                AddHit(ng, Submit);
            }
            else
            {
                FillRound(g, Hover(ng) ? P.AccentHover : P.Accent, ng, 10);
                DrawText(g, "Новая игра", F(18, true), Color.White, ng);
                AddHit(ng, delegate { ConfirmNewGame(mode, difficulty); });
            }
        }

        void DrawOverlay(Graphics g)
        {
            RectangleF br = boardRect;
            float cx = br.X + br.Width / 2, cy = br.Y + br.Height / 2;

            if (state == GameState.Playing && paused)
            {
                using (SolidBrush veil = new SolidBrush(Color.FromArgb(225, P.Board))) g.FillRectangle(veil, br);
                RectangleF circ = new RectangleF(cx - 42, cy - 62, 84, 84);
                using (SolidBrush b = new SolidBrush(Hover(br) ? P.AccentHover : P.Accent)) g.FillEllipse(b, circ);
                using (SolidBrush b = new SolidBrush(Color.White))
                    g.FillPolygon(b, new PointF[] { new PointF(cx - 12, cy - 38), new PointF(cx - 12, cy), new PointF(cx + 20, cy - 19) });
                DrawText(g, "Пауза", F(24, true), P.Text, new RectangleF(br.X, cy + 34, br.Width, 34));
                DrawText(g, "Нажмите, чтобы продолжить", F(15, false), P.Muted, new RectangleF(br.X, cy + 68, br.Width, 24));
                AddHit(br, TogglePause);
                return;
            }

            if (state == GameState.Playing) return;

            using (SolidBrush veil = new SolidBrush(Color.FromArgb(240, P.Board))) g.FillRectangle(veil, br);
            AddHit(br, null); // swallow clicks on the board under the overlay

            if (state == GameState.Won)
            {
                DrawText(g, "Отлично!", F(42, true), P.User, new RectangleF(br.X, cy - 190, br.Width, 56));
                string sub = !blind ? "Головоломка решена"
                    : failedChecks == 0 ? "Решено вслепую с первой попытки"
                    : "Решено вслепую (неудачных проверок: " + failedChecks + ")";
                DrawText(g, sub, F(18, false), P.Text, new RectangleF(br.X, cy - 132, br.Width, 28));

                RectangleF card = new RectangleF(cx - 160, cy - 90, 320, 84);
                FillRound(g, P.Btn, card, 12);
                DrawText(g, "Режим", F(13, false), P.Muted, new RectangleF(card.X, card.Y + 12, 160, 20));
                DrawText(g, ModeNames[mode] + " · " + DiffNames[difficulty], F(16, true), P.Text, new RectangleF(card.X, card.Y + 36, 160, 30));
                DrawText(g, "Время", F(13, false), P.Muted, new RectangleF(card.X + 160, card.Y + 12, 160, 20));
                DrawText(g, FormatTime(elapsed), F(19, true), P.Text, new RectangleF(card.X + 160, card.Y + 36, 160, 30));

                List<Record> list = RecordsFor(mode, difficulty);
                int place = lastRecord != null ? list.IndexOf(lastRecord) + 1 : 0;
                string placeText;
                Color pc = P.Muted;
                if (place == 1) { placeText = "★ Новый рекорд!"; pc = P.User; }
                else if (place > 0) placeText = "Место в таблице рекордов: " + place + " из " + list.Count + "   (лучшее " + FormatTime(list[0].Seconds) + ")";
                else if (list.Count > 0) placeText = "Не вошло в топ-" + MaxRecords + "   (лучшее " + FormatTime(list[0].Seconds) + ")";
                else placeText = "";
                DrawText(g, placeText, place == 1 ? F(15, true, "Segoe UI Symbol") : F(15, false), pc, new RectangleF(br.X, cy + 4, br.Width, 26));

                DrawButton(g, new RectangleF(cx - 120, cy + 50, 240, 54), "Новая игра", true, delegate { NewGame(mode, difficulty); });
                DrawButton(g, new RectangleF(cx - 120, cy + 116, 240, 54), "Рекорды", false, OpenRecords);
            }
            else if (blind)
            {
                DrawText(g, "В решении есть ошибки", F(32, true), P.Text, new RectangleF(br.X, cy - 120, br.Width, 50));
                DrawText(g, "Найдено " + lastErrors + " " + ErrorsWord(lastErrors) + ". Где именно — не скажем.", F(17, false), P.Muted,
                    new RectangleF(br.X, cy - 64, br.Width, 28));
                DrawButton(g, new RectangleF(cx - 120, cy - 10, 240, 54), "Второй шанс", true, SecondChance);
                DrawButton(g, new RectangleF(cx - 120, cy + 56, 240, 54), "Новая игра", false, delegate { NewGame(mode, difficulty); });
            }
            else
            {
                DrawText(g, "Игра окончена", F(36, true), P.Text, new RectangleF(br.X, cy - 120, br.Width, 50));
                DrawText(g, "Вы допустили " + MaxMistakes + " ошибки и проиграли.", F(17, false), P.Muted, new RectangleF(br.X, cy - 64, br.Width, 28));
                DrawButton(g, new RectangleF(cx - 120, cy - 10, 240, 54), "Второй шанс", true, SecondChance);
                DrawButton(g, new RectangleF(cx - 120, cy + 56, 240, 54), "Новая игра", false, delegate { NewGame(mode, difficulty); });
            }
        }

        void DrawRecords(Graphics g)
        {
            RectangleF full = new RectangleF(-offX / scale - 2, -offY / scale - 2, ClientSize.Width / scale + 4, ClientSize.Height / scale + 4);
            using (SolidBrush b = new SolidBrush(P.Bg)) g.FillRectangle(b, full);
            AddHit(full, null);

            TextAt(g, "Рекорды", F(30, true), P.Text, 24, 10);

            RectangleF clr = new RectangleF(706, 16, 108, 36);
            if (Hover(clr)) FillRound(g, P.Btn, clr, 18);
            DrawText(g, "Очистить", F(14, false), P.Muted, clr);
            AddHit(clr, ClearRecords);
            DrawCircleIcon(g, new RectangleF(826, 12, 44, 44), "✕", 18, CloseRecords);

            DrawModeSwitch(g, 30, 64, recMode, delegate(int m) { SelectRecordTab(m, recDiff); });
            DrawDiffTabs(g, 236, 64, recDiff, delegate(int d) { SelectRecordTab(recMode, d); });

            List<Record> list = RecordsFor(recMode, recDiff);

            // summary cards
            string[] capt = { "Побед", "Лучшее время", "Среднее (топ-" + MaxRecords + ")" };
            string[] vals = { winCount[recMode, recDiff].ToString(), "—", "—" };
            if (list.Count > 0)
            {
                long sum = 0;
                foreach (Record r in list) sum += r.Seconds;
                vals[1] = FormatTime(list[0].Seconds);
                vals[2] = FormatTime((int)(sum / list.Count));
            }
            for (int k = 0; k < 3; k++)
            {
                RectangleF card = new RectangleF(30 + k * 285, 114, 270, 76);
                FillRound(g, P.Btn, card, 12);
                TextAt(g, capt[k], F(13, false), P.Muted, card.X + 18, card.Y + 12);
                TextAt(g, vals[k], F(26, true), k == 1 && list.Count > 0 ? P.User : P.Text, card.X + 16, card.Y + 30);
            }

            // table
            float[] colX = { 40, 120, 290, 560, 700 };
            string[] heads = { "#", "Время", "Дата", "Ошибки", "Подсказки" };
            for (int k = 0; k < heads.Length; k++) TextAt(g, heads[k], F(13, true), P.Muted, colX[k], 210);
            using (Pen line = new Pen(P.Thin, 1f)) g.DrawLine(line, 30, 234, 870, 234);

            if (list.Count == 0)
            {
                DrawText(g, "Пока нет побед на этом уровне", F(17, false), P.Muted, new RectangleF(30, 300, 840, 40));
                DrawText(g, "Решите головоломку, и время попадёт в таблицу", F(14, false), P.Muted, new RectangleF(30, 336, 840, 30));
                return;
            }

            Color[] medals = { Color.FromArgb(232, 183, 58), Color.FromArgb(168, 178, 194), Color.FromArgb(205, 135, 80) };
            int maxScroll = Math.Max(0, list.Count - VisibleRows);
            if (recScroll > maxScroll) recScroll = maxScroll;
            int end = Math.Min(list.Count, recScroll + VisibleRows);
            for (int i = recScroll; i < end; i++)
            {
                Record r = list[i];
                float y = 240 + (i - recScroll) * 38;
                RectangleF row = new RectangleF(30, y, 840, 34);
                if (r == lastRecord) FillRound(g, P.Pill, row, 8);
                else if (i % 2 == 1) FillRound(g, P.PillHover, row, 8);

                RectangleF badge = new RectangleF(colX[0] - 6, y + 5, 24, 24);
                if (i < 3)
                {
                    using (SolidBrush b = new SolidBrush(medals[i])) g.FillEllipse(b, badge);
                    DrawText(g, (i + 1).ToString(), F(12, true), Color.White, badge);
                }
                else DrawText(g, (i + 1).ToString(), F(14, false), P.Muted, badge);

                TextAt(g, FormatTime(r.Seconds), F(16, true), P.Text, colX[1], y + 6);
                TextAt(g, r.Date.ToString("dd.MM.yyyy  HH:mm"), F(15, false), P.Text, colX[2], y + 7);
                if (r.Blind)
                {
                    // for blind games the "Ошибки" column holds the number of failed checks
                    RectangleF tag = new RectangleF(colX[2] + 160, y + 7, 78, 20);
                    FillRound(g, P.Accent, tag, 10);
                    DrawTextFit(g, "вслепую", 12, true, Color.White, new RectangleF(tag.X + 4, tag.Y, tag.Width - 8, tag.Height));
                }
                TextAt(g, r.Mistakes.ToString(), F(15, false), r.Mistakes > 0 ? P.Wrong : P.Text, colX[3] + 16, y + 7);
                TextAt(g, r.Hints.ToString(), F(15, false), P.Text, colX[4] + 24, y + 7);
            }
            if (list.Count > VisibleRows)
            {
                // scrollbar
                float trackY = 240, trackH = VisibleRows * 38 - 4;
                float thumbH = trackH * VisibleRows / list.Count;
                float thumbY = trackY + (trackH - thumbH) * recScroll / maxScroll;
                FillRound(g, P.Btn, new RectangleF(876, trackY, 5, trackH), 2.5f);
                FillRound(g, P.Muted, new RectangleF(876, thumbY, 5, thumbH), 2.5f);
                DrawText(g, "Места " + (recScroll + 1) + "–" + end + " из " + list.Count + "  ·  прокрутите колёсиком мыши",
                    F(13, false), P.Muted, new RectangleF(30, 622, 840, 24));
            }
            else
                DrawText(g, "Хранятся " + MaxRecords + " лучших результатов", F(13, false), P.Muted, new RectangleF(30, 622, 840, 24));
        }
    }
}
