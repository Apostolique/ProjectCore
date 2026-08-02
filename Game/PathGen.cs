using System;
using System.Collections.Generic;

namespace GameProject {
    /// <summary>
    /// Grows an enemy lane across a rectangular odd-r hex board. A lane is a self avoiding walk
    /// with a one hex gap: any two hexes that are not neighbours in the walk sit at least two steps
    /// apart, so a lane never runs beside itself and smears into a two wide blob. That gap also
    /// rules out every turn sharper than 60 degrees on its own, since a 120 degree turn would put
    /// the new hex one step from the hex before last.
    /// </summary>
    public static class PathGen {
        /// <summary>Relative weight of carrying straight on. Only 0 and +/-60 degrees are reachable.</summary>
        public const float StraightWeight = 1f;

        /// <summary>Relative weight of a single 60 degree turn, per side.</summary>
        public const float TurnWeight = 0.72f;

        /// Third 60 degree turn the same way in a row. Two make a pleasant sweep, three start a coil.
        public const float CoilPenalty = 0.3f;

        /// Lane length is aimed at a random multiple of the straight line distance in this band.
        public const float MinLengthRatio = 1.3f;
        public const float MaxLengthRatio = 1.8f;

        /// Floor on the aimed length, in steps over the straight line distance. A short lane needs a
        /// couple of detours in absolute terms before it reads as anything but a straight line.
        public const float MinLengthSlack = 3f;

        /// Hard ceiling on length, as a multiple of the straight line distance plus a flat allowance.
        /// Only a backstop, the aimed length is what actually shapes a lane.
        public const float HardLengthRatio = 2f;
        public const int HardLengthSlack = 3;

        /// How many steps of spare budget count as "plenty" when deciding how hard to pull toward
        /// the target. Below this the walk tightens up, at zero it is beelining.
        public const float SlackWindow = 5f;

        /// Halving distance for detours once the aimed length is already spent, in steps. Without
        /// this an overrun keeps compounding and the length tail runs away.
        public const float OverrunHalfLife = 1.5f;

        /// Weight of a step that closes on the target, when the walk has budget to burn and when it
        /// has none. Held below the sideways weight early on, so a lane sweeps out before it homes in
        /// instead of running the straight line and spending its budget in one late detour.
        public const float NearWeightFree = 0.5f;
        public const float NearWeightUrgent = 1f;

        /// Weight of a step that holds distance to the target, same two ends of the scale.
        public const float SideWeightFree = 1.1f;
        public const float SideWeightUrgent = 0.06f;

        /// Weight of a step that moves away from the target, same two ends of the scale.
        public const float AwayWeightFree = 0.55f;
        public const float AwayWeightUrgent = 0.004f;

        /// Multiplier for stepping onto a hex another lane already uses. Crossings are drawn as
        /// overpasses and are fine, so this discourages rather than forbids.
        public const float LaneOverlapCost = 0.10f;

        /// Multiplier for a hex merely next to another lane.
        public const float LaneNearCost = 0.8f;

        /// Extra multiplier when the previous hex was also on another lane. This is what actually
        /// breaks up long shared stretches, as opposed to single hex crossings.
        public const float LaneRunCost = 0.02f;

        /// Multiplier for the outer ring of the board. Towers only reach a rim lane from one side,
        /// so a lane that hugs the edge wastes the ground beside it.
        public const float BorderCost = 0.55f;

        /// Floor for the combined per hex multiplier, so a hex crossed by several lanes stays reachable.
        public const float CostFloor = 0.02f;

        /// Lanes all converge on the core, so overlap within this radius of the target is not charged.
        public const int LaneFreeRadius = 1;

        /// Fresh randomised walks before giving up. Each one backtracks internally first.
        public const int Attempts = 6;

        /// Hexes appended per attempt, backtracked ones included. Bounds the work, nothing more.
        public const int NodeBudget = 600;

        /// <summary>
        /// Builds a lane from <paramref name="start"/> to <paramref name="target"/> inclusive, or
        /// returns null if it could not find one, in which case the caller should pick a different
        /// pair. <paramref name="existing"/> is the other lanes on the board and is only ever a
        /// soft cost.
        /// </summary>
        public static List<Hex>? Generate(int cols, int rows, Hex start, Hex target,
                                          IReadOnlyList<IReadOnlyList<Hex>> existing, Random rng) {
            if (cols <= 0 || rows <= 0) return null;

            Walker walker = new Walker(cols, rows);
            if (!walker.OnBoard(start) || !walker.OnBoard(target) || start == target) return null;

            walker.SetLanes(existing, target);
            for (int i = 0; i < Attempts; i++) {
                List<Hex>? path = walker.Walk(start, target, rng);
                if (path != null) return path;
            }
            return null;
        }

        /// Border hexes closer than this to the target are skipped, since a lane that short has no
        /// room to bend.
        public const int MinStartDistance = 5;

        /// <summary>
        /// Picks a border hex to spawn from, favouring ones far from <paramref name="target"/> and
        /// away from where the other lanes already enter. Corners are left out, they only have three
        /// neighbours on the board and read as cramped.
        /// </summary>
        public static Hex PickStart(int cols, int rows, Hex target,
                                    IReadOnlyList<IReadOnlyList<Hex>> existing, Random rng) {
            Hex best = Hex.FromOffset(0, rows / 2);
            float total = 0f;
            bool any = false;

            for (int row = 0; row < rows; row++) {
                bool edgeRow = row == 0 || row == rows - 1;
                for (int col = 0; col < cols; col++) {
                    if (!edgeRow && col != 0 && col != cols - 1) continue;
                    if ((col == 0 || col == cols - 1) && edgeRow) continue;

                    Hex h = Hex.FromOffset(col, row);
                    int d = Hex.Distance(h, target);
                    if (d < MinStartDistance) continue;

                    float w = d;
                    if (existing != null) {
                        for (int i = 0; i < existing.Count; i++) {
                            IReadOnlyList<Hex> lane = existing[i];
                            if (lane.Count == 0) continue;
                            int s = Hex.Distance(h, lane[0]);
                            w *= s <= 1 ? 0.03f : s <= 3 ? 0.3f : 1f;
                        }
                    }
                    if (w <= 0f) continue;

                    total += w;
                    if (!any || rng.NextDouble() * total < w) {
                        best = h;
                        any = true;
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// One board's worth of scratch state, built per call. Kept off the static class so nothing
        /// carries over between generations.
        /// </summary>
        sealed class Walker {
            public Walker(int cols, int rows) {
                _cols = cols;
                _rows = rows;

                int cells = cols * rows;
                _taint = new int[cells];
                _cost = new float[cells];
                _onLane = new bool[cells];
                _seen = new int[cells];
                _stack = new int[cells];

                _path = new Hex[cells + 1];
                _dir = new int[cells + 1];
                _order = new int[(cells + 1) * 6];
                _count = new int[cells + 1];
                _cursor = new int[cells + 1];
            }

            public bool OnBoard(Hex h) =>
                (uint)h.Col < (uint)_cols && (uint)h.Row < (uint)_rows;

            /// <summary>Bakes the static per hex step cost: board edge, then the other lanes.</summary>
            public void SetLanes(IReadOnlyList<IReadOnlyList<Hex>> existing, Hex target) {
                for (int row = 0; row < _rows; row++) {
                    bool edgeRow = row == 0 || row == _rows - 1;
                    for (int col = 0; col < _cols; col++) {
                        _cost[row * _cols + col] =
                            edgeRow || col == 0 || col == _cols - 1 ? BorderCost : 1f;
                    }
                }
                if (existing == null) return;

                for (int i = 0; i < existing.Count; i++) {
                    IReadOnlyList<Hex> lane = existing[i];
                    for (int j = 0; j < lane.Count; j++) {
                        Hex h = lane[j];
                        if (!OnBoard(h) || Hex.Distance(h, target) <= LaneFreeRadius) continue;

                        _onLane[Index(h)] = true;
                        _cost[Index(h)] *= LaneOverlapCost;
                        for (int d = 0; d < 6; d++) {
                            Hex nb = h.Neighbor(d);
                            if (!OnBoard(nb) || Hex.Distance(nb, target) <= LaneFreeRadius) continue;
                            _cost[Index(nb)] *= LaneNearCost;
                        }
                    }
                }

                for (int i = 0; i < _cost.Length; i++) {
                    if (_cost[i] < CostFloor) _cost[i] = CostFloor;
                }
            }

            public List<Hex>? Walk(Hex start, Hex target, Random rng) {
                Array.Clear(_taint);
                _len = 0;

                int span = Hex.Distance(start, target);
                _goal = span * (MinLengthRatio + (float)rng.NextDouble() * (MaxLengthRatio - MinLengthRatio));
                if (_goal < span + MinLengthSlack) _goal = span + MinLengthSlack;

                int maxLen = (int)(span * HardLengthRatio) + HardLengthSlack;
                if (maxLen > _path.Length - 1) maxLen = _path.Length - 1;

                Push(start, -1);
                BuildOrder(0, target, rng);

                int budget = NodeBudget;
                while (_len > 0) {
                    int depth = _len - 1;
                    if (_cursor[depth] >= _count[depth]) {
                        Pop();
                        continue;
                    }

                    int dir = _order[depth * 6 + _cursor[depth]++];
                    Hex next = _path[depth].Neighbor(dir);

                    if (--budget < 0) return null;
                    Push(next, dir);

                    if (next == target) {
                        List<Hex> result = new List<Hex>(_len);
                        for (int i = 0; i < _len; i++) result.Add(_path[i]);
                        return result;
                    }

                    if (_len >= maxLen ||
                        Hex.Distance(next, target) > maxLen - _len ||
                        !Reaches(next, target)) {
                        Pop();
                        continue;
                    }
                    BuildOrder(_len - 1, target, rng);
                }
                return null;
            }

            int Index(Hex h) => h.Row * _cols + h.Col;

            Hex FromIndex(int i) => Hex.FromOffset(i % _cols, i / _cols);

            void Push(Hex h, int dir) {
                // The hex that just stopped being last now blocks its whole neighbourhood.
                if (_len > 0) Spread(_path[_len - 1], 1);
                _path[_len] = h;
                _dir[_len] = dir;
                _count[_len] = 0;
                _cursor[_len] = 0;
                _len++;
            }

            void Pop() {
                _len--;
                if (_len > 0) Spread(_path[_len - 1], -1);
            }

            void Spread(Hex h, int delta) {
                if (OnBoard(h)) _taint[Index(h)] += delta;
                for (int d = 0; d < 6; d++) {
                    Hex nb = h.Neighbor(d);
                    if (OnBoard(nb)) _taint[Index(nb)] += delta;
                }
            }

            /// <summary>
            /// True while the target can still be reached over hexes the gap rule has not blocked.
            /// Blocked hexes only ever accumulate, so a false here can never turn back into a true
            /// deeper down and the branch is safe to drop.
            /// </summary>
            bool Reaches(Hex from, Hex target) {
                int goal = Index(target);
                if (_taint[goal] != 0) return false;

                _stamp++;
                int top = 0;
                int seed = Index(from);
                _seen[seed] = _stamp;
                _stack[top++] = seed;

                while (top > 0) {
                    Hex h = FromIndex(_stack[--top]);
                    int dist = Hex.Distance(h, target);

                    // Depth first, and the neighbours that close on the target go on last so they
                    // come off first. In open ground that walks straight there instead of flooding
                    // the whole board. Every hex is stacked at most once, so it still terminates.
                    for (int pass = 0; pass < 2; pass++) {
                        for (int d = 0; d < 6; d++) {
                            Hex nb = h.Neighbor(d);
                            if (!OnBoard(nb)) continue;

                            int i = Index(nb);
                            if (i == goal) return true;
                            if (_seen[i] == _stamp || _taint[i] != 0) continue;
                            if (Hex.Distance(nb, target) < dist != (pass == 1)) continue;

                            _seen[i] = _stamp;
                            _stack[top++] = i;
                        }
                    }
                }
                return false;
            }

            /// <summary>
            /// Fills the candidate directions at <paramref name="depth"/>, shuffled by weight so the
            /// first one tried is the likeliest and a backtrack falls through to the rest.
            /// </summary>
            void BuildOrder(int depth, Hex target, Random rng) {
                Hex cur = _path[depth];
                int dirIn = _dir[depth];
                int dist = Hex.Distance(cur, target);

                // Steps still affordable against the aimed length, over and above the steps the
                // target itself costs. Plenty of slack buys a loose wander, none of it beelines.
                float slack = _goal - (_len - 1) - dist;
                float urgency = 1f - slack / SlackWindow;
                if (urgency < 0f) urgency = 0f;
                if (urgency > 1f) urgency = 1f;

                float nearWeight = NearWeightFree + (NearWeightUrgent - NearWeightFree) * urgency;
                float sideWeight = SideWeightFree + (SideWeightUrgent - SideWeightFree) * urgency;
                float awayWeight = AwayWeightFree + (AwayWeightUrgent - AwayWeightFree) * urgency;
                if (slack < 0f) {
                    float damp = MathF.Pow(0.5f, -slack / OverrunHalfLife);
                    sideWeight *= damp;
                    awayWeight *= damp;
                }

                int lastTurn = depth >= 2 ? Turn(_dir[depth - 1], dirIn) : 0;
                int prevTurn = depth >= 3 ? Turn(_dir[depth - 2], _dir[depth - 1]) : 0;
                bool coiling = lastTurn != 0 && lastTurn == prevTurn;
                bool curOnLane = _onLane[Index(cur)];

                int n = 0;
                float total = 0f;
                for (int d = 0; d < 6; d++) {
                    Hex nb = cur.Neighbor(d);
                    if (!OnBoard(nb)) continue;

                    int i = Index(nb);
                    if (_taint[i] != 0) continue;

                    float w;
                    if (dirIn < 0) {
                        w = StraightWeight;
                    } else {
                        int turn = Turn(dirIn, d);
                        int sharp = turn < 0 ? -turn : turn;
                        if (sharp > 1) continue;
                        w = sharp == 0 ? StraightWeight : TurnWeight;
                        if (coiling && turn == lastTurn) w *= CoilPenalty;
                    }

                    int step = dist - Hex.Distance(nb, target);
                    w *= step > 0 ? nearWeight : step == 0 ? sideWeight : awayWeight;

                    w *= _cost[i];
                    if (curOnLane && _onLane[i]) w *= LaneRunCost;

                    if (w <= 0f) continue;

                    _candDir[n] = d;
                    _candWeight[n] = w;
                    total += w;
                    n++;
                }

                int at = depth * 6;
                int written = 0;
                while (n > 0) {
                    float roll = (float)rng.NextDouble() * total;
                    int pick = n - 1;
                    for (int i = 0; i < n; i++) {
                        roll -= _candWeight[i];
                        if (roll <= 0f) {
                            pick = i;
                            break;
                        }
                    }

                    _order[at + written++] = _candDir[pick];
                    total -= _candWeight[pick];
                    n--;
                    _candDir[pick] = _candDir[n];
                    _candWeight[pick] = _candWeight[n];
                }
                _count[depth] = written;
            }

            /// <summary>Turn from one direction index to another, in 60 degree steps, signed -2..3.</summary>
            static int Turn(int from, int to) {
                int t = ((to - from) % 6 + 6) % 6;
                return t > 3 ? t - 6 : t;
            }

            readonly int _cols;
            readonly int _rows;

            readonly int[] _taint;
            readonly float[] _cost;
            readonly bool[] _onLane;

            readonly int[] _seen;
            readonly int[] _stack;
            int _stamp;

            readonly Hex[] _path;
            readonly int[] _dir;
            readonly int[] _order;
            readonly int[] _count;
            readonly int[] _cursor;
            int _len;

            readonly int[] _candDir = new int[6];
            readonly float[] _candWeight = new float[6];

            float _goal;
        }
    }
}
