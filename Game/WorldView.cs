using System;
using System.Collections.Generic;
using Apos.Shapes;
using Apos.Tweens;
using Microsoft.Xna.Framework;

namespace GameProject {
    /// <summary>
    /// Draws a <see cref="World"/> and owns every animation over it. The world holds no view
    /// state: <see cref="Sync"/> diffs what it reads against what it drew last for anything that
    /// persists, and drains <see cref="World.Events"/> for the rest, since a hit has nothing left
    /// to diff against by the next frame.
    /// </summary>
    public class WorldView {
        public static Color Background => TWColor.Gray900;

        static readonly Color GridLine = TWColor.Gray800;
        static readonly Color CoreColor = TWColor.Amber400;

        /// <summary>Each lane gets its own hue. Every lane being the same blue is a bigger part of
        /// why the old board was hard to read than the overlapping was.</summary>
        static readonly Color[] LaneHues = [
            TWColor.Sky400, TWColor.Violet400, TWColor.Emerald400,
            TWColor.Rose400, TWColor.Orange400, TWColor.Teal400,
        ];

        public static Color LaneColor(int id) => LaneHues[((id % LaneHues.Length) + LaneHues.Length) % LaneHues.Length];

        public static (Color Top, Color Bottom, Color Glow) Palette(TowerKind kind) => kind switch {
            TowerKind.Shotgun => (TWColor.Pink300, TWColor.Pink600, TWColor.Pink400),
            TowerKind.Sniper => (TWColor.Lime300, TWColor.Lime600, TWColor.Lime400),
            _ => (TWColor.Orange300, TWColor.Orange600, TWColor.Orange400),
        };

        public static Color MinionColor(MinionKind kind) => kind switch {
            MinionKind.Swarm => TWColor.Green400,
            MinionKind.Armored => TWColor.BlueGray300,
            MinionKind.Shielded => TWColor.Cyan300,
            _ => TWColor.Red500,
        };

        public static string Glyph(TowerKind kind) => kind switch {
            TowerKind.Shotgun => "S",
            TowerKind.Sniper => "N",
            _ => "F",
        };

        public void Sync(World world, Layout layout, float dt) {
            _time += dt;

            foreach (SimEvent e in world.Events.All) {
                switch (e.Kind) {
                    case SimEventKind.Hit when e.Amount > 0f:
                        Add(EffectKind.Damage, e.At, e.Amount, QualityColor(e.Quality), 0.85f);
                        break;
                    case SimEventKind.Shot:
                        Add(EffectKind.Muzzle, e.At, 0f, TWColor.Amber200, 0.09f, e.To);
                        break;
                    case SimEventKind.Kill:
                        Add(EffectKind.Ring, e.At, 0f, TWColor.Gray200, 0.36f);
                        _trauma += e.Id == (int)MinionKind.Boss ? 0.8f : 0.04f;
                        break;
                    case SimEventKind.Leak:
                        Add(EffectKind.Ring, e.At, 0f, TWColor.Red400, 0.55f);
                        _trauma += 0.45f;
                        break;
                    case SimEventKind.TowerShoved:
                        Add(EffectKind.Ring, e.To, 0f, TWColor.Sky200, 0.4f);
                        _trauma += 0.25f;
                        break;
                    case SimEventKind.CoreDestroyed:
                        Add(EffectKind.Ring, e.At, 0f, TWColor.Amber300, 1.1f);
                        _trauma += 1f;
                        break;
                }
            }

            for (int i = _effects.Count - 1; i >= 0; i--) {
                Effect fx = _effects[i];
                fx.Life -= dt;
                if (fx.Life <= 0f) _effects.RemoveAt(i);
                else _effects[i] = fx;
            }

            _trauma = MathF.Max(0f, _trauma - dt * 1.6f);
        }

        public void Draw(ShapeBatch sb, ShapeFont font, World world, Layout layout) {
            Layout shaken = layout.Shifted(Shake(layout));

            DrawGrid(sb, shaken);
            foreach (Lane l in world.Lanes) DrawLane(sb, shaken, l);
            foreach (Core c in world.Cores) DrawCore(sb, shaken, c);
            foreach (Tower t in world.Towers) DrawTower(sb, font, shaken, t);
            foreach (Minion m in world.Minions()) DrawMinion(sb, shaken, m);
            DrawEffects(sb, font, shaken);
        }

        /// <summary>Faint hexes for every playable cell, so the grid the towers snap to is
        /// visible without competing with the lanes.</summary>
        static void DrawGrid(ShapeBatch sb, Layout layout) {
            float apothem = Layout.Apothem(layout.Size) * 0.94f;
            for (int row = 0; row < layout.Rows; row++) {
                for (int col = 0; col < layout.Cols; col++) {
                    sb.BorderHexagon(layout.CenterOf(Hex.FromOffset(col, row)), apothem,
                        GridLine, 1.1f * layout.Unit, 0f, Layout.HexRotation);
                }
            }
        }

        void DrawLane(ShapeBatch sb, Layout layout, Lane lane) {
            if (lane.Length < 2) return;

            Span<Vector2> points = lane.Length <= 128 ? stackalloc Vector2[lane.Length] : new Vector2[lane.Length];
            for (int i = 0; i < lane.Length; i++) points[i] = layout.CenterOf(lane.Hexes[i]);

            Color hue = LaneColor(lane.Id);
            float wide = layout.Size * 0.46f;

            if (lane.Phase == LanePhase.Telegraph) {
                // A dashed ghost for the three seconds before it goes live, so random becomes
                // something you can pre-move for.
                float pulse = 0.35f + 0.25f * MathF.Sin(_time * 6f);
                sb.FillPath(points, layout.Size * 0.16f, hue * pulse, PathJoin.Round, PathCap.Round,
                    dash: new DashStyle(layout.Size * 0.5f, layout.Size * 0.4f, -_time * 0.5f, DashCap.Round));
                return;
            }

            float fade = lane.Phase == LanePhase.Draining ? 0.75f : 1f;

            // Casing first, then the lane on top. Painted per lane in order, whichever goes down
            // last breaks the one under it, so a crossing reads as an overpass.
            sb.FillPath(points, wide + layout.Size * 0.10f, Background, PathJoin.Round, PathCap.Round);
            sb.FillPath(points, wide, hue * (0.32f * fade), PathJoin.Round, PathCap.Round);

            // Tapered from wide at the spawn to narrow at the core, so the lane reads as an arrow
            // without moving.
            Span<float> radii = lane.Length <= 128 ? stackalloc float[lane.Length] : new float[lane.Length];
            for (int i = 0; i < lane.Length; i++) {
                float t = (float)i / (lane.Length - 1);
                radii[i] = layout.Size * (0.30f - 0.16f * t);
            }
            sb.FillPath(points, radii, hue * (0.9f * fade), PathJoin.Round, PathCap.Round,
                dash: new DashStyle(layout.Size * 0.7f, layout.Size * 0.55f, -_time * 0.55f, DashCap.Round));
        }

        static void DrawCore(ShapeBatch sb, Layout layout, Core core) {
            Vector2 at = layout.CenterOf(core.At);
            float r = Layout.Apothem(layout.Size) * 0.92f;

            if (!core.Alive) {
                sb.BorderHexagon(at, r, TWColor.Gray700, 2f * layout.Unit, 0f, Layout.HexRotation);
                return;
            }

            sb.FillCircleBlurred(at, r * 0.9f, CoreColor * 0.35f, 18f * layout.Unit);
            sb.FillHexagon(at, r * core.Fraction, new Gradient(
                at - new Vector2(0f, r), TWColor.Amber300,
                at + new Vector2(0f, r), TWColor.Amber600), r * 0.18f, Layout.HexRotation);
            sb.BorderHexagon(at, r, CoreColor, 2.4f * layout.Unit, 0f, Layout.HexRotation);
        }

        void DrawTower(ShapeBatch sb, ShapeFont font, Layout layout, Tower tower) {
            Vector2 at = layout.CenterOf(tower.Axial);
            float r = Layout.Apothem(layout.Size) * 0.74f;
            (Color top, Color bottom, Color glow) = Palette(tower.Kind);

            if (tower.Carried) {
                sb.BorderHexagon(at, r, glow * 0.5f, 2f * layout.Unit, r * 0.2f, Layout.HexRotation,
                    dash: DashStyle.FromCount(8, 0.5f, -_time * 0.6f, DashCap.Round));
                return;
            }

            sb.FillCircleBlurred(at + new Vector2(0f, r * 0.25f), r * 0.95f, TWColor.Black * 0.55f, 12f * layout.Unit);

            float alpha = tower.Retyping > 0f ? 0.55f : 1f;
            sb.FillHexagon(at, r, new Gradient(
                at - new Vector2(0f, r), top * alpha,
                at + new Vector2(0f, r), bottom * alpha), r * 0.22f, Layout.HexRotation);

            if (tower.IsOvercharged) {
                // A bright ring closing in, so the strong window is readable without looking
                // straight at it.
                float k = tower.OverchargeFraction;
                sb.BorderCircle(at, r * (1.5f - 0.42f * (1f - k)), TWColor.Amber200 * (0.35f + 0.65f * k),
                    2.6f * layout.Unit, 0f, 1.5f, DashStyle.FromCount(14, 0.55f, -_time * 1.4f, DashCap.Round));
            }

            if (tower.Cooldown > 0f) {
                float sweep = MathHelper.TwoPi * tower.CooldownFraction;
                sb.FillArc(at, -MathHelper.PiOver2, -MathHelper.PiOver2 + sweep,
                    r * 1.02f, r * 1.16f, TWColor.Amber300 * 0.85f);
            }

            if (tower.Stun > 0f) {
                sb.BorderHexagon(at, r * 1.1f, TWColor.Sky200 * 0.8f, 2f * layout.Unit, 0f, Layout.HexRotation);
            }

            float size = r * 0.95f;
            Vector2 measured = font.MeasureString(Glyph(tower.Kind), size);
            sb.DrawString(font, Glyph(tower.Kind), at - measured / 2f, size, TWColor.Gray900 * 0.85f);
        }

        static void DrawMinion(ShapeBatch sb, Layout layout, Minion m) {
            Vector2 at = layout.CenterOf(m.At);
            float r = m.Radius * layout.Size;
            Color c = MinionColor(m.Kind);

            sb.FillCircleBlurred(at, r * 1.15f, c * 0.30f, 10f * layout.Unit);

            var fill = new Gradient(at - new Vector2(0f, r), c, at + new Vector2(0f, r), c * 0.55f);
            switch (m.Kind) {
                case MinionKind.Swarm:
                    sb.FillEquilateralTriangle(at, r, fill, r * 0.25f, MathHelper.Pi);
                    break;
                case MinionKind.Armored:
                    sb.FillHexagon(at, r, fill, r * 0.2f, Layout.HexRotation);
                    break;
                case MinionKind.Shielded:
                    sb.FillCircle(at, r, fill);
                    break;
                default:
                    sb.FillHexagon(at, r, fill, r * 0.15f, Layout.HexRotation);
                    sb.BorderHexagon(at, r, TWColor.Red200, 2.5f * layout.Unit, 0f, Layout.HexRotation);
                    break;
            }

            if (m.Shield > 0f) {
                sb.BorderCircle(at, r * 1.3f, TWColor.Cyan200 * (0.35f + 0.5f * m.ShieldFraction), 2f * layout.Unit);
            }
            if (m.IsBurning) {
                sb.BorderCircle(at, r * 1.15f, TWColor.Orange400 * 0.8f, 1.8f * layout.Unit, 0f, 1.5f,
                    DashStyle.FromCount(6, 0.5f, 0f, DashCap.Round));
            }

            // Only while damaged, so a healthy wave is not a wall of bars.
            if (m.HpFraction < 0.999f) {
                float w = r * 2f;
                Vector2 bar = at - new Vector2(w / 2f, r + 7f * layout.Unit);
                sb.FillRectangle(bar, new Vector2(w, 3.5f * layout.Unit), TWColor.Gray900 * 0.8f, 2f);
                sb.FillRectangle(bar, new Vector2(w * m.HpFraction, 3.5f * layout.Unit), TWColor.Red400, 2f);
            }
        }

        void DrawEffects(ShapeBatch sb, ShapeFont font, Layout layout) {
            foreach (Effect fx in _effects) {
                float k = Math.Clamp(fx.Life / fx.Max, 0f, 1f);
                Vector2 at = layout.CenterOf(fx.At);

                switch (fx.Kind) {
                    case EffectKind.Damage: {
                        // Sized off the hit, so a crunch looks like one and a chip looks like one.
                        float size = layout.Size * (0.28f + 0.22f * MathF.Min(1f, fx.Amount / 120f));
                        string text = fx.Amount >= 10f ? ((int)fx.Amount).ToString() : fx.Amount.ToString("0.#");
                        Vector2 m = font.MeasureString(text, size);
                        sb.DrawString(font, text, at - m / 2f - new Vector2(0f, (1f - k) * layout.Size * 0.9f),
                            size, fx.Color * k);
                        break;
                    }
                    case EffectKind.Muzzle:
                        sb.FillCircleBlurred(layout.CenterOf(fx.To), layout.Size * 0.22f * k, fx.Color * k, 10f * layout.Unit);
                        break;
                    case EffectKind.Ring:
                        sb.BorderCircle(at, layout.Size * (0.3f + 0.9f * (1f - k)), fx.Color * k, 2.5f * layout.Unit);
                        break;
                }
            }
        }

        Vector2 Shake(Layout layout) {
            if (_trauma <= 0.001f) return Vector2.Zero;
            float amount = MathF.Min(1f, _trauma);
            amount *= amount;
            return new Vector2(
                MathF.Sin(_time * 71f) * amount,
                MathF.Cos(_time * 63f) * amount) * 9f * layout.Unit;
        }

        static Color QualityColor(HitQuality q) => q switch {
            HitQuality.Weak => TWColor.Gray500,
            HitQuality.Good => TWColor.Amber200,
            _ => TWColor.Gray100,
        };

        void Add(EffectKind kind, Vector2 at, float amount, Color color, float life, Vector2 to = default) {
            _effects.Add(new Effect {
                Kind = kind, At = at, To = to, Amount = amount, Color = color, Life = life, Max = life,
            });
        }

        enum EffectKind { Damage, Muzzle, Ring }

        struct Effect {
            public EffectKind Kind;
            public Vector2 At;
            public Vector2 To;
            public float Amount;
            public Color Color;
            public float Life;
            public float Max;
        }

        readonly List<Effect> _effects = [];
        float _time;
        float _trauma;
    }
}
