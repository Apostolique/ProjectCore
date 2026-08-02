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
        /// <summary>Four of these is the whole run's error budget. A leak costs 2 to 30, so a core
        /// absorbs a wave's worth of chip damage several times over before it goes, and losing one
        /// is a beat rather than a surprise.</summary>
        public const float CoreHp = 120f;
        /// <summary>How far from its core a lane may enter the board, in hexes. The floor keeps a
        /// lane long enough to be worth defending, the ceiling keeps it readable.</summary>
        public const int MinLaneReach = 5;
        public const int MaxLaneReach = 9;
        public const int BossEvery = 5;
        /// <summary>
        /// Per-wave multiplier on enemy pools. Multiplicative so runs spread out over a band of
        /// waves instead of all dying on the same one, and low because nothing on the player's side
        /// compounds yet: the tower cap doubles across a whole run and that is the entire supply
        /// curve. Every point of this is difficulty the player has no answer to.
        /// </summary>
        public const float HpScalePerWave = 1.12f;

        /// <summary>Spawn points the whole wave gets, split across the lanes rather than handed to
        /// each. Lane count already grows, and a per-lane budget on top of that made total volume
        /// grow quadratically while tower count grew linearly.</summary>
        public static int WaveBudget(int wave) => 20 + wave * 9;

        public static int LaneCount(int wave) => Math.Min(MaxLanes, 2 + wave / 4);

        /// <summary>Spawn points a kind costs, priced by how many tower-seconds its counter needs
        /// to clear it. Without this an armored walker cost three times a swarm and took thirty
        /// times the work, so every wave past the unlock was a step change rather than a ramp.</summary>
        public static int Cost(MinionKind kind) => kind switch {
            MinionKind.Swarm => 1,
            MinionKind.Armored => 8,
            MinionKind.Shielded => 4,
            _ => 30,
        };

        public const int MaxNodes = 2;
        public const float NodeInterval = 7f;
        /// <summary>Hexes a node keeps away from every core, so mining is a trip off the fight.</summary>
        public const int NodeCoreClearance = 4;

        public readonly List<Core> Cores = [];
        public readonly List<Lane> Lanes = [];
        public readonly List<Tower> Towers = [];
        public readonly List<Node> Nodes = [];
        public readonly EventQueue Events = new();

        /// <summary>What the run has bent so far. Towers read this instead of their constants.</summary>
        public readonly Mods Mods = new();
        public readonly List<UpgradeId> Taken = [];
        /// <summary>The three picks sitting between waves. Empty means the game is running.</summary>
        public List<Upgrade> Offer = [];

        public WorldPhase Phase { get; private set; } = WorldPhase.Breather;
        public int Wave { get; private set; }
        public float PhaseTime { get; private set; }
        public int Kills { get; private set; }
        public float Charge { get; private set; }
        public int Score { get; private set; }

        /// <summary>The budget grows with the number of simultaneous threats, so a tower stays
        /// scarce relative to what is attacking.</summary>
        public int MaxTowers => Math.Max(2, LiveLaneCount + 1) + Mods.ExtraTowers;
        public int LiveLaneCount => Lanes.Count(l => l.Phase != LanePhase.Gone);
        public bool IsOver => Phase == WorldPhase.Over;
        public float BreatherRemaining => MathF.Max(0f, BreatherTime - PhaseTime);

        public World(int seed) {
            _rng = new Random(seed);
            PlaceCores();
            CacheEdges();
            for (int row = 0; row < Rows; row++) {
                for (int col = 0; col < Cols; col++) _all.Add(Hex.FromOffset(col, row));
            }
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

        /// <summary>
        /// Held counts as present. A tower keeps firing and keeps standing on its hex until it
        /// actually goes somewhere, so hiding it here made a tower that stayed held by mistake
        /// impossible to click and impossible to shove, which is a tower you can never get back.
        /// </summary>
        public Tower? TowerAt(Hex h) {
            foreach (Tower t in Towers) {
                if (t.At == h) return t;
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
            Tower t = new Tower(_nextTowerId++, kind, at, Mods);
            t.Land(at);
            Towers.Add(t);
            Events.Add(new SimEvent(SimEventKind.TowerLanded, t.Axial, Id: t.Id));
            return t;
        }

        public void Update(float dt) {
            Events.Clear();
            if (Phase == WorldPhase.Over) return;

            // A pick between waves is a reading decision, so nothing advances until it is
            // resolved. The wave has already cleared by the time an offer exists, so there is
            // nothing mid-flight to freeze and the breather still runs in full afterwards.
            if (Offer.Count > 0) return;

            PhaseTime += dt;

            if (Phase == WorldPhase.Breather && PhaseTime >= BreatherTime) StartWave();

            foreach (Lane l in Lanes) {
                LanePhase before = l.Phase;
                l.Update(dt, Events);
                if (before == LanePhase.Telegraph && l.Phase == LanePhase.Live) ShoveOffLane(l);
            }

            GrantTowers();
            foreach (Tower t in Towers) t.Update(dt, this, Events);

            UpdateNodes(dt);
            Harvest();
            Retire();

            if (Phase == WorldPhase.Fighting && Lanes.All(l => l.Spent || l.Phase == LanePhase.Gone)) {
                Phase = WorldPhase.Breather;
                PhaseTime = 0f;
                Score += 25 * Wave;
                Offer = Upgrades.Offer(_rng);
                Events.Add(new SimEvent(SimEventKind.WaveCleared, Vector2.Zero, Id: Wave));
            }

            if (!Cores.Any(c => c.Alive)) {
                Phase = WorldPhase.Over;
                Events.Add(new SimEvent(SimEventKind.GameOver, Vector2.Zero, Id: Wave));
            }
        }

        /// <summary>
        /// Nodes appear out where the lanes are not, and pay only while a tower stands on one.
        /// Pulling a tower off the fight to mine is the whole decision, and it works because the
        /// tower budget is tight enough that a tower leaving is felt the moment it goes.
        /// </summary>
        void UpdateNodes(float dt) {
            for (int i = Nodes.Count - 1; i >= 0; i--) {
                Node n = Nodes[i];
                n.Remaining -= dt;

                Tower? holder = TowerAt(n.At);
                n.Holder = holder;
                if (holder != null && holder.Stun <= 0f) {
                    float earned = n.Yield * Mods.NodeYield * dt;
                    n.Mined += earned;
                    Charge += earned;
                }

                if (n.Expired) {
                    Nodes.RemoveAt(i);
                    Events.Add(new SimEvent(SimEventKind.NodeGone, n.Axial, n.Mined));
                }
            }

            _nodeTimer -= dt;
            if (_nodeTimer <= 0f && Nodes.Count < MaxNodes) {
                _nodeTimer = NodeInterval;
                SpawnNode();
            }
        }

        void SpawnNode() {
            List<Hex> spots = [];
            foreach (Hex h in _all) {
                if (!CanPlace(h)) continue;
                // Far enough from every core that mining is a trip rather than a step sideways,
                // and clear of the lanes so it is quiet ground by construction.
                int toCore = LiveCores().Select(c => Hex.Distance(h, c.At)).DefaultIfEmpty(0).Min();
                if (toCore < NodeCoreClearance) continue;
                if (Lanes.Any(l => l.Phase != LanePhase.Gone && l.Hexes.Any(x => Hex.Distance(x, h) <= 1))) continue;
                spots.Add(h);
            }

            if (spots.Count == 0) return;

            Hex at = spots[_rng.Next(spots.Count)];
            int distance = LiveCores().Select(c => Hex.Distance(at, c.At)).DefaultIfEmpty(0).Min();
            float yield = Node.BaseYield * (1f + Node.YieldPerHex * distance);
            Nodes.Add(new Node(at, Node.Life * Mods.NodeLife, yield));
            Events.Add(new SimEvent(SimEventKind.NodeAppeared, at.Axial, yield));
        }

        /// <summary>Takes one of the three picks on offer, if there is Charge for it. Returns false
        /// when there is not.</summary>
        public bool Buy(UpgradeId id) {
            int index = Offer.FindIndex(u => u.Id == id);
            if (index < 0 || Charge < Offer[index].Cost) return false;

            Charge -= Offer[index].Cost;
            Taken.Add(id);
            Upgrades.Apply(id, Mods, this);
            Offer.Clear();
            Events.Add(new SimEvent(SimEventKind.UpgradeTaken, Vector2.Zero, Id: (int)id));
            return true;
        }

        /// <summary>Skipping is always available, so a run is never stuck behind a price.</summary>
        public void SkipOffer() => Offer.Clear();

        /// <summary>Enemy pools this wave. One number, so a send lands at the strength of the
        /// board it arrives on rather than the board it was sent from.</summary>
        public float CurrentScale => MathF.Pow(HpScalePerWave, MathF.Max(0, Wave - 1));

        /// <summary>
        /// What a send costs. It comes out of the same Charge that buys upgrades, so every send is
        /// an upgrade you did not take. One economy, two uses.
        /// </summary>
        public static int SendCost(SendKind kind) => kind switch {
            SendKind.Swarm => 45,
            SendKind.Armored => 80,
            SendKind.Shielded => 80,
            SendKind.Boss => 220,
            _ => 140,
        };

        public bool CanSend(SendKind kind) => Charge >= SendCost(kind);

        public bool SpendSend(SendKind kind) {
            if (!CanSend(kind)) return false;
            Charge -= SendCost(kind);
            return true;
        }

        /// <summary>
        /// Applies what the other player spent on you. A lane arrives telegraphed like any other,
        /// so it is pressure you can read and pre-move for rather than a hit you cannot answer.
        /// </summary>
        public void ReceiveSend(SendKind kind) {
            if (IsOver) return;

            if (kind == SendKind.Lane) {
                AddLane();
                return;
            }

            MinionKind minion = kind switch {
                SendKind.Swarm => MinionKind.Swarm,
                SendKind.Armored => MinionKind.Armored,
                SendKind.Shielded => MinionKind.Shielded,
                _ => MinionKind.Boss,
            };

            List<Lane> live = Lanes.Where(l => l.Phase is LanePhase.Telegraph or LanePhase.Live or LanePhase.Draining).ToList();
            if (live.Count == 0) {
                AddLane();
                live = Lanes.Where(l => l.Phase != LanePhase.Gone).ToList();
                if (live.Count == 0) return;
            }

            Lane target = live[_rng.Next(live.Count)];
            int count = minion == MinionKind.Boss ? 1 : 6;
            float gap = minion == MinionKind.Swarm ? 0.22f : 0.9f;
            for (int i = 0; i < count; i++) target.Enqueue(minion, gap, CurrentScale);

            Events.Add(new SimEvent(SimEventKind.SendArrived, target.Start.Axial, count, Id: (int)minion));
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
                // A held tower is still standing on the hex, so the lane moves it too and the
                // shove takes it out of the player's hand.
                if (!lane.Contains(t.At)) continue;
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
            // An unanswered offer lapses rather than holding the run open, so walking away pauses
            // nothing and the pick is one more thing on a clock.
            Offer.Clear();

            foreach (Lane l in Lanes) l.Age++;

            int want = LaneCount(Wave);
            int alive = Lanes.Count(l => l.Age < LaneLife && l.Phase != LanePhase.Gone);
            for (int i = alive; i < want; i++) AddLane();

            float scale = MathF.Pow(HpScalePerWave, Wave - 1);
            List<Lane> feeding = Lanes.Where(l => l.Age < LaneLife && l.Phase != LanePhase.Gone).ToList();
            if (feeding.Count == 0) feeding = Lanes.Where(l => l.Phase != LanePhase.Gone).ToList();
            if (feeding.Count == 0) return;

            int budget = WaveBudget(Wave);

            // One boss, on one lane. Every lane getting one turned a boss wave into a wall on every
            // approach at once, which is the opposite of a beat you triage.
            if (Wave % BossEvery == 0) {
                feeding[_rng.Next(feeding.Count)].Enqueue(MinionKind.Boss, 1.5f, scale);
                budget = Math.Max(feeding.Count * 4, budget - Cost(MinionKind.Boss));
            }

            int share = budget / feeding.Count;
            foreach (Lane l in feeding) Fill(l, share, scale);

            Events.Add(new SimEvent(SimEventKind.WaveStart, Vector2.Zero, Id: Wave));
        }

        /// <summary>Spends one lane's share of the wave.</summary>
        void Fill(Lane lane, int budget, float scale) {
            while (budget > 0) {
                // A pick too expensive for what is left falls back to a swarm rather than ending
                // the share, which would leave most of a lane empty whenever armored rolled late.
                MinionKind kind = Pick();
                if (Cost(kind) > budget) kind = MinionKind.Swarm;
                if (Cost(kind) > budget) break;
                budget -= Cost(kind);

                // Swarm arrives in a tight pack, which is what makes the shotgun's cone worth
                // lining up instead of just pointing at whatever is closest.
                float gap = kind == MinionKind.Swarm ? 0.22f : 1.1f;
                lane.Enqueue(kind, gap, scale);
            }
        }

        /// <summary>
        /// One new defense at a time, and thinly the wave it arrives, so the counter it teaches
        /// gets learned against a wave you can still lose ground on and survive.
        /// </summary>
        MinionKind Pick() {
            int roll = _rng.Next(100);
            if (Wave < 4) return MinionKind.Swarm;
            if (Wave < 7) return roll < 78 ? MinionKind.Swarm : MinionKind.Armored;
            if (Wave < 10) {
                return roll switch {
                    < 62 => MinionKind.Swarm,
                    < 84 => MinionKind.Armored,
                    _ => MinionKind.Shielded,
                };
            }
            return roll switch {
                < 55 => MinionKind.Swarm,
                < 78 => MinionKind.Armored,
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

                Lane lane = new Lane(_nextLaneId++, route, target) { TelegraphSeconds = Mods.TelegraphTime };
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
        readonly List<Hex> _all = [];
        float _nodeTimer = 3f;
        int _nextLaneId;
        int _nextTowerId;
    }
}
