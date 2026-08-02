using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace GameProject {
    public enum WorldPhase { Breather, Fighting, Over }

    /// <summary>
    /// The whole simulation. No drawing and no MonoGame types beyond <see cref="Vector2"/>, so a
    /// second board can run beside this one without either knowing.
    /// </summary>
    public class World {
        public const int Cols = 19;
        public const int Rows = 13;
        public const int MaxLanes = 5;
        /// <summary>Waves a lane lives before it retires, so the map keeps rearranging.</summary>
        public const int LaneLife = 3;
        public const float BreatherTime = 6f;
        public const float CoreHp = 100f;
        /// <summary>How far from its core a lane may enter the board, in hexes. The floor keeps a
        /// lane long enough to be worth defending, the ceiling keeps it readable.</summary>
        public const int MinLaneReach = 5;
        public const int MaxLaneReach = 9;

        public readonly List<Core> Cores = [];
        public readonly List<Lane> Lanes = [];
        public readonly List<Tower> Towers = [];
        public readonly EventQueue Events = new();

        public WorldPhase Phase { get; private set; } = WorldPhase.Breather;
        public int Wave { get; private set; }
        public float PhaseTime { get; private set; }
        public int Kills { get; private set; }
        public float Charge { get; private set; }
        public int Score { get; private set; }

        /// <summary>The budget grows with the number of simultaneous threats, so a tower stays
        /// scarce relative to what is attacking.</summary>
        public int MaxTowers => Math.Max(2, LiveLaneCount + 1);
        public int LiveLaneCount => Lanes.Count(l => l.Phase != LanePhase.Gone);
        public bool IsOver => Phase == WorldPhase.Over;
        public float BreatherRemaining => MathF.Max(0f, BreatherTime - PhaseTime);

        public World(int seed) {
            _rng = new Random(seed);
            PlaceCores();
            CacheEdges();
            PhaseTime = BreatherTime - 2.5f;
        }

        public static bool InBounds(Hex h) => h.Col >= 0 && h.Col < Cols && h.Row >= 0 && h.Row < Rows;

        public IEnumerable<Minion> Minions() {
            foreach (Lane l in Lanes) {
                foreach (Minion m in l.Minions) {
                    if (!m.Dead) yield return m;
                }
            }
        }

        public IEnumerable<Core> LiveCores() {
            foreach (Core c in Cores) {
                if (c.Alive) yield return c;
            }
        }

        public Tower? TowerAt(Hex h) {
            foreach (Tower t in Towers) {
                if (!t.Carried && t.At == h) return t;
            }
            return null;
        }

        public Core? CoreAt(Hex h) {
            foreach (Core c in Cores) {
                if (c.At == h) return c;
            }
            return null;
        }

        public bool IsOnLiveLane(Hex h) {
            foreach (Lane l in Lanes) {
                if (l.BlocksTowers && l.Contains(h)) return true;
            }
            return false;
        }

        /// <summary>Whether a tower can stand here. <paramref name="ignoring"/> is the tower being
        /// moved, which should not block its own destination.</summary>
        public bool CanPlace(Hex h, Tower? ignoring = null) {
            if (!InBounds(h)) return false;
            if (CoreAt(h) != null) return false;
            if (IsOnLiveLane(h)) return false;
            foreach (Tower t in Towers) {
                if (t != ignoring && !t.Carried && t.At == h) return false;
            }
            return true;
        }

        /// <summary>Closest hex a tower can stand on, walking outward from <paramref name="from"/>.</summary>
        public Hex NearestFree(Hex from, Tower? ignoring = null) {
            if (CanPlace(from, ignoring)) return from;
            for (int r = 1; r <= Math.Max(Cols, Rows); r++) {
                List<Hex> ring = from.Ring(r).Where(h => CanPlace(h, ignoring)).ToList();
                if (ring.Count > 0) return ring[_rng.Next(ring.Count)];
            }
            return from;
        }

        public Tower AddTower(TowerKind kind, Hex at) {
            Tower t = new Tower(_nextTowerId++, kind, at);
            t.Land(at);
            Towers.Add(t);
            Events.Add(new SimEvent(SimEventKind.TowerLanded, t.Axial, Id: t.Id));
            return t;
        }

        public void Update(float dt) {
            Events.Clear();
            if (Phase == WorldPhase.Over) return;

            PhaseTime += dt;

            if (Phase == WorldPhase.Breather && PhaseTime >= BreatherTime) StartWave();

            foreach (Lane l in Lanes) {
                LanePhase before = l.Phase;
                l.Update(dt, Events);
                if (before == LanePhase.Telegraph && l.Phase == LanePhase.Live) ShoveOffLane(l);
            }

            GrantTowers();
            foreach (Tower t in Towers) t.Update(dt, this, Events);

            Harvest();
            Retire();

            if (Phase == WorldPhase.Fighting && Lanes.All(l => l.Spent || l.Phase == LanePhase.Gone)) {
                Phase = WorldPhase.Breather;
                PhaseTime = 0f;
                Score += 25 * Wave;
                Events.Add(new SimEvent(SimEventKind.WaveCleared, Vector2.Zero, Id: Wave));
            }

            if (!Cores.Any(c => c.Alive)) {
                Phase = WorldPhase.Over;
                Events.Add(new SimEvent(SimEventKind.GameOver, Vector2.Zero, Id: Wave));
            }
        }

        /// <summary>
        /// Towers arrive on their own as the cap grows. There is no buy verb: the budget is
        /// tight and retyping is free, so the only questions the game asks are which type each
        /// tower should be and where it should stand.
        /// </summary>
        void GrantTowers() {
            while (Towers.Count < MaxTowers) {
                Core? near = LiveCores().OrderBy(_ => _rng.Next()).FirstOrDefault();
                if (near == null) return;

                Hex spot = NearestFree(near.At.Neighbor(_rng.Next(6)));
                if (!CanPlace(spot)) return;
                AddTower(TowerKind.Shotgun, spot);
            }
        }

        /// <summary>Pulls the dead and the leaked out of their lanes, which is where kills, core
        /// damage and bounty all land.</summary>
        void Harvest() {
            foreach (Lane l in Lanes) {
                for (int i = l.Minions.Count - 1; i >= 0; i--) {
                    Minion m = l.Minions[i];
                    if (m.Dead) {
                        l.Minions.RemoveAt(i);
                        Kills++;
                        Charge += m.Bounty;
                        Score += m.Bounty * 10;
                        Events.Add(new SimEvent(SimEventKind.Kill, m.At, m.MaxHp, Id: (int)m.Kind));
                    } else if (m.Leaked) {
                        l.Minions.RemoveAt(i);
                        Events.Add(new SimEvent(SimEventKind.Leak, m.At, m.Damage, Id: l.Target.Id));
                        if (l.Target.Damage(m.Damage)) {
                            Events.Add(new SimEvent(SimEventKind.CoreDestroyed, l.Target.Axial, Id: l.Target.Id));
                            Retarget(l.Target);
                        }
                    }
                }
            }
        }

        /// <summary>A dead core's lanes pick another, so the map compresses as you lose.</summary>
        void Retarget(Core dead) {
            foreach (Lane l in Lanes) {
                if (l.Target != dead) continue;
                Core? next = LiveCores()
                    .OrderBy(c => Hex.Distance(dead.At, c.At))
                    .FirstOrDefault();
                if (next == null) continue;

                l.Target = next;
                List<Hex>? route = BuildRoute(l.Start, next);
                if (route == null) continue;
                l.Hexes.Clear();
                l.Hexes.AddRange(route);
                l.Rebuilt();
            }
        }

        void Retire() {
            for (int i = Lanes.Count - 1; i >= 0; i--) {
                Lane l = Lanes[i];
                if (l.Phase == LanePhase.Gone) {
                    Lanes.RemoveAt(i);
                    continue;
                }
                if (l.Age >= LaneLife && l.Spent) {
                    l.Phase = LanePhase.Gone;
                    Events.Add(new SimEvent(SimEventKind.LaneGone, l.Start.Axial, Id: l.Id));
                }
            }
        }

        /// <summary>Anything standing where a lane just went live gets pushed to the nearest free
        /// hex. Nothing silently stops working, and the shove counts as landing.</summary>
        void ShoveOffLane(Lane lane) {
            foreach (Tower t in Towers) {
                if (t.Carried || !lane.Contains(t.At)) continue;
                Hex to = NearestFree(t.At, t);
                Vector2 from = t.Axial;
                t.Shove(to);
                Events.Add(new SimEvent(SimEventKind.TowerShoved, from, Id: t.Id, To: t.Axial));
            }
        }

        void StartWave() {
            Wave++;
            Phase = WorldPhase.Fighting;
            PhaseTime = 0f;

            foreach (Lane l in Lanes) l.Age++;

            int want = Math.Min(MaxLanes, 2 + Wave / 3);
            int alive = Lanes.Count(l => l.Age < LaneLife && l.Phase != LanePhase.Gone);
            for (int i = alive; i < want; i++) AddLane();

            float scale = MathF.Pow(1.13f, Wave - 1);
            foreach (Lane l in Lanes) {
                if (l.Age >= LaneLife) continue;
                Fill(l, scale);
            }

            Events.Add(new SimEvent(SimEventKind.WaveStart, Vector2.Zero, Id: Wave));
        }

        /// <summary>What a lane sends this wave. Types unlock as waves go so each counter gets
        /// taught on its own before they start arriving mixed.</summary>
        void Fill(Lane lane, float scale) {
            int budget = 6 + Wave * 2;

            if (Wave % 5 == 0) {
                lane.Enqueue(MinionKind.Boss, 1.5f, scale);
                budget /= 2;
            }

            while (budget > 0) {
                MinionKind kind = Pick();
                int cost = kind switch {
                    MinionKind.Swarm => 1,
                    MinionKind.Armored => 3,
                    MinionKind.Shielded => 3,
                    _ => 5,
                };
                if (cost > budget) break;
                budget -= cost;

                // Swarm arrives in a tight pack, which is what makes the shotgun's cone worth
                // lining up instead of just pointing at whatever is closest.
                float gap = kind == MinionKind.Swarm ? 0.22f : 1.1f;
                lane.Enqueue(kind, gap, scale);
            }
        }

        MinionKind Pick() {
            int roll = _rng.Next(100);
            if (Wave < 3) return MinionKind.Swarm;
            if (Wave < 5) return roll < 65 ? MinionKind.Swarm : MinionKind.Armored;
            return roll switch {
                < 50 => MinionKind.Swarm,
                < 75 => MinionKind.Armored,
                _ => MinionKind.Shielded,
            };
        }

        void AddLane() {
            Core? target = LiveCores().OrderBy(_ => _rng.Next()).FirstOrDefault();
            if (target == null) return;

            for (int attempt = 0; attempt < 24; attempt++) {
                Hex start = EdgeNear(target);
                if (Lanes.Any(l => Hex.Distance(l.Start, start) < 3)) continue;

                List<Hex>? route = BuildRoute(start, target);
                if (route == null) continue;

                Lane lane = new Lane(_nextLaneId++, route, target);
                Lanes.Add(lane);
                Events.Add(new SimEvent(SimEventKind.LaneTelegraphed, start.Axial, Id: lane.Id));
                return;
            }
        }

        List<Hex>? BuildRoute(Hex start, Core target) {
            var existing = Lanes.Where(l => l.Phase != LanePhase.Gone)
                                .Select(l => (IReadOnlyList<Hex>)l.Hexes)
                                .ToList();

            for (int attempt = 0; attempt < 12; attempt++) {
                List<Hex>? route = PathGen.Generate(Cols, Rows, start, target.At, existing, _rng);
                if (route == null) continue;
                // A lane running through a core that is not its own would leak into the wrong one.
                if (route.Any(h => h != target.At && CoreAt(h) != null)) continue;
                return route;
            }
            return null;
        }

        /// <summary>
        /// A spawn on the edge nearest the core it feeds. Picking the edge at random instead lets
        /// a lane cross the whole board to reach a core on the far side, which is unreadable and
        /// hands every core the same approaches.
        /// </summary>
        Hex EdgeNear(Core target) {
            List<Hex> band = [];
            List<Hex> fallback = [];

            foreach (Hex h in _edges) {
                if (CoreAt(h) != null) continue;
                int d = Hex.Distance(h, target.At);
                if (d >= MinLaneReach && d <= MaxLaneReach) band.Add(h);
                else fallback.Add(h);
            }

            List<Hex> pick = band.Count > 0 ? band : fallback;
            return pick[_rng.Next(pick.Count)];
        }

        void CacheEdges() {
            for (int col = 0; col < Cols; col++) {
                _edges.Add(Hex.FromOffset(col, 0));
                _edges.Add(Hex.FromOffset(col, Rows - 1));
            }
            for (int row = 1; row < Rows - 1; row++) {
                _edges.Add(Hex.FromOffset(0, row));
                _edges.Add(Hex.FromOffset(Cols - 1, row));
            }
        }

        /// <summary>Four cores in a diamond, far enough apart that no single tower covers the
        /// approaches to more than one of them.</summary>
        void PlaceCores() {
            (int Col, int Row)[] spots = [
                (Cols / 2, 2),
                (Cols / 5, Rows / 2),
                (Cols - 1 - Cols / 5, Rows / 2),
                (Cols / 2, Rows - 3),
            ];

            for (int i = 0; i < spots.Length; i++) {
                Cores.Add(new Core(i, Hex.FromOffset(spots[i].Col, spots[i].Row), CoreHp));
            }
        }

        readonly Random _rng;
        readonly List<Hex> _edges = [];
        int _nextLaneId;
        int _nextTowerId;
    }
}
