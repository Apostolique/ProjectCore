using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace GameProject {
    public enum LanePhase {
        /// Drawn as a dashed ghost. Nothing walks it and nothing is blocked yet, so a lane you
        /// can see coming is a lane you can pre-move for.
        Telegraph,
        Live,
        /// Done spawning, waiting for what is still on it to clear.
        Draining,
        Gone,
    }

    /// <summary>One route from an edge to a core, and everything currently walking it.</summary>
    public class Lane {
        public const float TelegraphTime = 3.0f;

        public readonly List<Hex> Hexes;
        public readonly int Id;
        /// <summary>Set from <see cref="Mods"/> when the lane is made, since a longer warning is
        /// something the run can buy.</summary>
        public float TelegraphSeconds = TelegraphTime;
        public Core Target;
        public LanePhase Phase = LanePhase.Telegraph;
        public float PhaseTime;
        /// <summary>Waves this lane has lived through, so the board keeps rearranging.</summary>
        public int Age;

        public readonly List<Minion> Minions = [];

        readonly Queue<Spawn> _pending = new();
        float _spawnTimer;

        public Lane(int id, List<Hex> hexes, Core target) {
            Id = id;
            Hexes = hexes;
            Target = target;
            _hexSet = new HashSet<Hex>(hexes);
        }

        public int Length => Hexes.Count;
        public Hex Start => Hexes[0];
        public Hex End => Hexes[^1];
        /// <summary>Telegraphed lanes are deliberately not blocking, so the ghost is a warning
        /// rather than an eviction.</summary>
        public bool BlocksTowers => Phase is LanePhase.Live or LanePhase.Draining;
        public bool Spent => Phase == LanePhase.Draining && _pending.Count == 0 && Minions.Count == 0;
        public bool Contains(Hex h) => _hexSet.Contains(h);

        /// <summary>Axial position at <paramref name="progress"/> hexes along the lane.</summary>
        public Vector2 PositionAt(float progress) {
            if (Hexes.Count == 0) return Vector2.Zero;
            progress = Math.Clamp(progress, 0f, Hexes.Count - 1f);
            int i = (int)progress;
            if (i >= Hexes.Count - 1) return new Vector2(Hexes[^1].Q, Hexes[^1].R);
            return Hex.Lerp(Hexes[i], Hexes[i + 1], progress - i);
        }

        public void Enqueue(MinionKind kind, float gap, float scale) {
            _pending.Enqueue(new Spawn(kind, gap, scale));
            if (Phase == LanePhase.Draining) Phase = LanePhase.Live;
        }

        /// <summary>Call after rewriting <see cref="Hexes"/> in place, which happens when the core
        /// a lane ran to dies and it picks another.</summary>
        public void Rebuilt() {
            _hexSet.Clear();
            _hexSet.UnionWith(Hexes);
            foreach (Minion m in Minions) m.Progress = Math.Min(m.Progress, Length - 1f);
        }

        public void StopSpawning() {
            _pending.Clear();
            if (Phase == LanePhase.Live) Phase = LanePhase.Draining;
        }

        public void Update(float dt, EventQueue events) {
            PhaseTime += dt;

            if (Phase == LanePhase.Telegraph) {
                if (PhaseTime >= TelegraphSeconds) {
                    Phase = LanePhase.Live;
                    PhaseTime = 0f;
                    events.Add(new SimEvent(SimEventKind.LaneLive, new Vector2(Start.Q, Start.R), Id: Id));
                }
                return;
            }

            if (Phase == LanePhase.Live && _pending.Count > 0) {
                _spawnTimer -= dt;
                if (_spawnTimer <= 0f) {
                    Spawn s = _pending.Dequeue();
                    Minions.Add(new Minion(s.Kind, this, s.Scale));
                    _spawnTimer = _pending.Count > 0 ? _pending.Peek().Gap : 0f;
                }
            }

            if (Phase == LanePhase.Live && _pending.Count == 0) Phase = LanePhase.Draining;

            for (int i = Minions.Count - 1; i >= 0; i--) {
                Minions[i].Update(dt, events);
            }
        }

        /// <summary>Pending spawns still queued, so the wave strip can show what is coming.</summary>
        public IEnumerable<MinionKind> Upcoming() {
            foreach (Spawn s in _pending) yield return s.Kind;
        }

        readonly HashSet<Hex> _hexSet;

        readonly record struct Spawn(MinionKind Kind, float Gap, float Scale);
    }
}
