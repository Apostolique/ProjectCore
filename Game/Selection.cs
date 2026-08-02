using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace GameProject {
    /// <summary>
    /// Which towers the next command applies to. Once towers move, this is closer to an RTS than
    /// a tower defense, so the controls are the RTS ones: a box, control groups, and orders that
    /// apply to everything selected at once. That is what lets the tower cap be a design choice
    /// instead of a limit of how fast you can drag.
    /// </summary>
    public class Selection {
        public const int Groups = 6;

        readonly List<Tower> _towers = [];
        readonly List<int>[] _groups = new List<int>[Groups + 1];

        public Selection() {
            for (int i = 0; i < _groups.Length; i++) _groups[i] = [];
        }

        public IReadOnlyList<Tower> Towers => _towers;
        public int Count => _towers.Count;
        public bool Any => _towers.Count > 0;
        public Tower? Primary => _towers.Count > 0 ? _towers[0] : null;
        public bool Contains(Tower t) => _towers.Contains(t);

        public void Clear() => _towers.Clear();

        public void Set(Tower t) {
            _towers.Clear();
            _towers.Add(t);
        }

        public void Add(Tower t) {
            if (!_towers.Contains(t)) _towers.Add(t);
        }

        public void Toggle(Tower t) {
            if (!_towers.Remove(t)) _towers.Add(t);
        }

        /// <summary>Everything whose hex center falls inside the dragged box.</summary>
        public void Box(World world, Layout layout, Vector2 a, Vector2 b, bool additive) {
            if (!additive) _towers.Clear();

            float x0 = MathF.Min(a.X, b.X), x1 = MathF.Max(a.X, b.X);
            float y0 = MathF.Min(a.Y, b.Y), y1 = MathF.Max(a.Y, b.Y);

            foreach (Tower t in world.Towers) {
                if (t.Carried) continue;
                Vector2 p = layout.CenterOf(t.Axial);
                if (p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1) Add(t);
            }
        }

        /// <summary>Every tower of one type, so "retune all my snipers" is two inputs.</summary>
        public void OfKind(World world, TowerKind kind) {
            _towers.Clear();
            foreach (Tower t in world.Towers) {
                if (t.Kind == kind) _towers.Add(t);
            }
        }

        public void Bind(int slot) {
            if (slot < 1 || slot > Groups) return;
            _groups[slot] = _towers.Select(t => t.Id).ToList();
        }

        public bool Recall(int slot, World world) {
            if (slot < 1 || slot > Groups || _groups[slot].Count == 0) return false;

            _towers.Clear();
            foreach (int id in _groups[slot]) {
                Tower? t = world.Towers.FirstOrDefault(x => x.Id == id);
                if (t != null) _towers.Add(t);
            }
            return _towers.Count > 0;
        }

        /// <summary>Drops towers that no longer exist, so a stale group never hands back a ghost.</summary>
        public void Prune(World world) {
            _towers.RemoveAll(t => !world.Towers.Contains(t));
        }

        public void Retype(World world, TowerKind kind) {
            foreach (Tower t in _towers) {
                if (t.Kind == kind || t.Retyping > 0f) continue;
                t.Retype(kind);
                world.Events.Add(new SimEvent(SimEventKind.TowerRetyped, t.Axial, Id: t.Id));
            }
        }

        public void PickUp() {
            foreach (Tower t in _towers) t.PickUp();
        }

        /// <summary>
        /// Moves everything selected by the same offset, keeping the formation. Lanes and other
        /// towers usually break the shape, so each one snaps to the nearest free hex rather than
        /// the whole move failing. The board already shoves things around, so that reads as
        /// consistent rather than as an error.
        /// </summary>
        public void MoveTo(World world, Hex anchor, Hex destination) {
            if (_towers.Count == 0) return;

            Hex delta = destination - anchor;

            // Everything lifts first, so a tower still sitting on its old hex cannot block the one
            // moving onto it.
            foreach (Tower t in _towers) t.PickUp();

            foreach (Tower t in _towers.OrderBy(t => Hex.Distance(t.At, anchor))) {
                Hex want = t.At + delta;
                Hex to = World.InBounds(want) ? world.NearestFree(want, t) : world.NearestFree(t.At, t);
                t.Land(to);
                world.Events.Add(new SimEvent(SimEventKind.TowerLanded, t.Axial, Id: t.Id));
            }
        }

        /// <summary>Puts everything back where it was picked up from.</summary>
        public void Cancel(World world, IReadOnlyDictionary<int, Hex> origins) {
            foreach (Tower t in _towers) {
                if (origins.TryGetValue(t.Id, out Hex home)) t.Land(home);
                else t.Carried = false;
            }
        }
    }
}
