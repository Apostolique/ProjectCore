using System;
using System.Collections.Generic;
using System.Linq;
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

        /// <summary>
        /// Each lane gets its own hue, which is a bigger part of why the board reads than the
        /// overlapping is. In wheel order, since <see cref="FreeHue"/> spaces a new lane off the
        /// ones already out by walking this as a circle. Six is one more than the lane cap, which
        /// covers the frames where an old lane is still draining under a new one. The yellows and
        /// the limes are left out: those are the cores and the sniper.
        /// </summary>
        static readonly Color[] LaneHues = [
            TWColor.Orange400, TWColor.Emerald400, TWColor.Sky400,
            TWColor.Violet400, TWColor.Fuchsia400, TWColor.Rose400,
        ];

        public static Color LaneColor(int id) => LaneHues[((id % LaneHues.Length) + LaneHues.Length) % LaneHues.Length];

        /// <summary>
        /// The hue this lane is actually wearing. Ids cycle through the ramp, so two lanes six
        /// apart would be on the board at once in the same colour, which is the one thing the
        /// per lane hue exists to prevent. A lane keeps whatever it is given until it retires.
        /// </summary>
        Color HueOf(Lane lane) => _lanes.TryGetValue(lane.Id, out LaneAnim anim) ? LaneHues[anim.Hue] : LaneColor(lane.Id);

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

        // Half widths in units of Layout.Size. A hex is 0.866 across its apothem, so a pipe this
        // wide plus its casing fills most of the corridor without swallowing the cells beside it.
        const float PipeWide = 0.60f;
        const float PipeNarrow = 0.30f;
        const float PipeCasing = 0.13f;
        /// <summary>Seconds the light takes to run a lane once it goes live.</summary>
        const float LaneWaveTime = 0.7f;

        public void Sync(World world, Layout layout, float dt) {
            _time += dt;

            SyncTowers(world);
            SyncNodes(world);
            SyncLanes(world, dt);
            SyncCores(world, dt);

            foreach (SimEvent e in world.Events.All) {
                switch (e.Kind) {
                    case SimEventKind.Hit when e.Amount > 0f:
                        AddDamage(e);
                        break;
                    case SimEventKind.Shot:
                        Add(EffectKind.Muzzle, e.At, 0f, MuzzleColor(world, e.Id), 0.08f, e.To);
                        break;
                    case SimEventKind.Kill: {
                        bool boss = e.Id == (int)MinionKind.Boss;
                        Add(EffectKind.Burst, e.At, boss ? 1f : 0f,
                            Color.Lerp(MinionColor((MinionKind)e.Id), TWColor.White, 0.55f), boss ? 0.8f : 0.4f);
                        _trauma += boss ? 0.8f : 0.04f;
                        break;
                    }
                    case SimEventKind.Leak:
                        Add(EffectKind.Burst, e.At, 1f, TWColor.Red400, 0.6f);
                        Flash(e.Id, 1f);
                        _trauma += 0.55f;
                        break;
                    case SimEventKind.TowerShoved:
                        Add(EffectKind.Shove, e.To, 0f, TWColor.Sky200, 0.45f);
                        _trauma += 0.25f;
                        break;
                    case SimEventKind.CoreDestroyed:
                        Add(EffectKind.Burst, e.At, 1f, TWColor.Amber300, 1.2f);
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
            // Every pipe, then every flow. Two lanes sharing a corridor for a stretch would
            // otherwise leave the buried one's minions walking on nothing, since a casing cuts
            // whatever is under it and there is nothing left to cut around.
            foreach (Lane l in world.Lanes) DrawLane(sb, shaken, l);
            foreach (Lane l in world.Lanes) DrawLaneFlow(sb, shaken, l);
            DrawShoveWarnings(sb, shaken, world);
            foreach (Node n in world.Nodes) DrawNode(sb, shaken, n);
            foreach (Core c in world.Cores) DrawCore(sb, shaken, c);
            foreach (Tower t in world.Towers) DrawTower(sb, font, shaken, t);
            // Mining goes over the tower. A tower is wider than a node, so drawing the held state
            // underneath it hid the entire mechanic.
            foreach (Node n in world.Nodes) DrawMining(sb, font, shaken, n);
            foreach (Minion m in world.Minions()) DrawMinion(sb, shaken, m);
            DrawEffects(sb, font, shaken);
        }

        /// <summary>One minion's silhouette at a size, so the board and the wave strip teach the
        /// same shapes.</summary>
        public static void DrawMinionGlyph(ShapeBatch sb, MinionKind kind, Vector2 at, float r, Color c, float unit) {
            var fill = new Gradient(
                at - new Vector2(0f, r), Color.Lerp(c, TWColor.White, 0.25f),
                at + new Vector2(0f, r), Color.Lerp(c, TWColor.Black, 0.35f));

            switch (kind) {
                case MinionKind.Swarm:
                    sb.FillEquilateralTriangle(at, r, fill, r * 0.22f, MathHelper.Pi);
                    break;
                case MinionKind.Armored:
                    sb.FillHexagon(at, r, Color.Lerp(c, TWColor.Black, 0.45f), r * 0.16f, Layout.HexRotation);
                    sb.BorderHexagon(at, r, TWColor.BlueGray200, 2.6f * unit, r * 0.16f, Layout.HexRotation);
                    sb.FillHexagon(at, r * 0.52f, fill, r * 0.1f, Layout.HexRotation);
                    break;
                case MinionKind.Shielded:
                    sb.FillCircle(at, r, fill);
                    sb.BorderCircle(at, r * 1.3f, TWColor.Cyan200 * 0.75f, 2f * unit);
                    break;
                default:
                    sb.FillHexagon(at, r, fill, r * 0.12f, Layout.HexRotation);
                    sb.BorderHexagon(at, r, TWColor.Red200, 2.4f * unit, r * 0.12f, Layout.HexRotation);
                    sb.FillCircle(at, r * 0.3f, TWColor.Amber200);
                    break;
            }
        }

        /// <summary>Faint hexes for every playable cell, so the grid the towers snap to is
        /// visible without competing with the lanes.</summary>
        static void DrawGrid(ShapeBatch sb, Layout layout) {
            float apothem = Layout.Apothem(layout.Size) * 0.94f;
            for (int row = 0; row < layout.Rows; row++) {
                for (int col = 0; col < layout.Cols; col++) {
                    sb.BorderHexagon(layout.CenterOf(Hex.FromOffset(col, row)), apothem,
                        GridLine, 1.8f * layout.Unit, 0f, Layout.HexRotation);
                }
            }
        }

        void DrawLane(ShapeBatch sb, Layout layout, Lane lane) {
            int n = lane.Length;
            if (n < 2 || n > 256) return;

            Span<Vector2> pts = n <= 128 ? stackalloc Vector2[n] : new Vector2[n];
            for (int i = 0; i < n; i++) pts[i] = layout.CenterOf(lane.Hexes[i]);

            Color hue = HueOf(lane);

            if (lane.Phase == LanePhase.Telegraph) {
                DrawTelegraph(sb, layout, lane, pts, hue);
                return;
            }

            Span<float> body = n <= 128 ? stackalloc float[n] : new float[n];
            Span<float> casing = n <= 128 ? stackalloc float[n] : new float[n];
            for (int i = 0; i < n; i++) {
                body[i] = Width(layout, (float)i / (n - 1));
                casing[i] = body[i] + layout.Size * PipeCasing;
            }

            // Opaque rather than a tint, since a lane crossing another has to win outright for
            // the crossing to read as an overpass.
            Color rim = Tone(Color.Lerp(Background, hue, 0.26f), lane);
            Color pipe = Tone(Color.Lerp(Background, hue, 0.40f), lane);

            // Casing first, then the lane on top. Painted per lane in order, whichever goes down
            // last cuts the one under it.
            sb.FillPath(pts, casing, Background, PathJoin.Round, PathCap.Round);
            sb.FillPath(pts, casing, rim, PathJoin.Round, PathCap.Round);
            sb.FillPath(pts, body, pipe, PathJoin.Round, PathCap.Round);
        }

        /// <summary>The moving half of a lane, in its own pass so it survives a later lane's
        /// casing.</summary>
        void DrawLaneFlow(ShapeBatch sb, Layout layout, Lane lane) {
            int n = lane.Length;
            if (n < 2 || n > 256 || lane.Phase == LanePhase.Telegraph) return;

            Span<Vector2> pts = n <= 128 ? stackalloc Vector2[n] : new Vector2[n];
            Span<float> flow = n <= 128 ? stackalloc float[n] : new float[n];
            for (int i = 0; i < n; i++) {
                pts[i] = layout.CenterOf(lane.Hexes[i]);
                flow[i] = Width(layout, (float)i / (n - 1)) * 0.48f;
            }

            Color hue = HueOf(lane);

            // Dashes run spawn to core, which is the way the minions walk. The pipe already
            // tapers that way, so a still frame points too.
            sb.FillPath(pts, flow, Tone(Color.Lerp(hue, TWColor.White, 0.28f), lane),
                PathJoin.Round, PathCap.Round,
                dash: new DashStyle(layout.Size * 0.85f, layout.Size * 0.95f, _time * 0.32f, DashCap.Round));

            if (_lanes.TryGetValue(lane.Id, out LaneAnim anim) && anim.Wave > 0f) {
                DrawLaneWave(sb, layout, pts, flow, 1f - anim.Wave / LaneWaveTime, hue);
            }
        }

        /// <summary>A lane with nothing left to send steps back without going away, since what is
        /// still walking it can still leak.</summary>
        static Color Tone(Color c, Lane lane) =>
            lane.Phase == LanePhase.Draining ? Color.Lerp(c, Background, 0.35f) : c;

        /// <summary>Half width of the pipe at <paramref name="t"/> along it, wide at the spawn and
        /// narrow at the core.</summary>
        static float Width(Layout layout, float t) => layout.Size * (PipeWide - (PipeWide - PipeNarrow) * t);

        /// <summary>The light that runs the lane the moment it goes live, so the thing that just
        /// changed is the thing that moves.</summary>
        static void DrawLaneWave(ShapeBatch sb, Layout layout, ReadOnlySpan<Vector2> pts, ReadOnlySpan<float> flow, float k, Color hue) {
            float head = k * (pts.Length - 1);
            Color hot = Color.Lerp(hue, TWColor.White, 0.6f);

            for (int j = 0; j < 7; j++) {
                float f = head - j * 0.5f;
                if (f < 0f) break;
                float a = (1f - j / 7f) * (1f - k * 0.35f);
                sb.FillCircleBlurred(Along(pts, f), Along(flow, f) * (2.1f - j * 0.12f),
                    hot * (0.7f * a), 14f * layout.Unit);
            }
        }

        /// <summary>
        /// The three seconds before a lane goes live. It names the cells it is about to take and
        /// fills in toward the core as the clock runs, so the warning tells you both what and when.
        /// </summary>
        void DrawTelegraph(ShapeBatch sb, Layout layout, Lane lane, ReadOnlySpan<Vector2> pts, Color hue) {
            int n = pts.Length;
            float k = Math.Clamp(lane.PhaseTime / Lane.TelegraphTime, 0f, 1f);
            float pulse = 0.5f + 0.5f * MathF.Sin(_time * 9f);
            float apothem = Layout.Apothem(layout.Size) * 0.9f;

            // Naming the cells is what makes this something to act on: a tower standing in one is
            // about to be shoved out of it.
            for (int i = 0; i < n; i++) {
                sb.FillHexagon(pts[i], apothem, hue * (0.09f + 0.07f * pulse), 0f, Layout.HexRotation);
                sb.BorderHexagon(pts[i], apothem, hue * (0.45f + 0.4f * pulse),
                    2.8f * layout.Unit, 0f, Layout.HexRotation);
            }

            sb.FillPath(pts, layout.Size * 0.17f, hue * (0.5f + 0.25f * pulse), PathJoin.Round, PathCap.Round,
                dash: new DashStyle(layout.Size * 0.45f, layout.Size * 0.4f, _time * 0.5f, DashCap.Round));

            float hf = k * (n - 1);
            int take = Math.Min(n, (int)hf + 2);
            if (take >= 2 && n <= 128) {
                Span<Vector2> sub = stackalloc Vector2[take];
                Span<float> radii = stackalloc float[take];
                pts[..take].CopyTo(sub);
                sub[take - 1] = Along(pts, hf);
                for (int i = 0; i < take; i++) radii[i] = Width(layout, (float)i / (n - 1)) * 0.66f;
                radii[take - 1] = Width(layout, hf / (n - 1)) * 0.66f;

                // Translucent, so a lane still filling in never reads as one already carrying.
                sb.FillPath(sub, radii, hue * 0.5f, PathJoin.Round, PathCap.Round);
            }

            sb.FillCircleBlurred(Along(pts, hf), layout.Size * (0.24f + 0.08f * pulse),
                Color.Lerp(hue, TWColor.White, 0.4f) * 0.9f, 16f * layout.Unit);
        }

        /// <summary>Towers a telegraphed lane is about to shove. Under the tower, so the tower
        /// still reads, and loud, because the answer is to move it now.</summary>
        void DrawShoveWarnings(ShapeBatch sb, Layout layout, World world) {
            float pulse = 0.5f + 0.5f * MathF.Sin(_time * 9f);
            float r = Layout.Apothem(layout.Size) * 1.02f;

            foreach (Lane l in world.Lanes) {
                if (l.Phase != LanePhase.Telegraph) continue;
                foreach (Tower t in world.Towers) {
                    if (t.Carried || !l.Contains(t.At)) continue;

                    Vector2 at = layout.CenterOf(t.Axial);
                    sb.FillCircleBlurred(at, r * 0.95f, TWColor.Red500 * (0.35f + 0.3f * pulse), 22f * layout.Unit);
                    sb.BorderHexagon(at, r, TWColor.Red400 * (0.7f + 0.3f * pulse), 3.8f * layout.Unit, 0f,
                        Layout.HexRotation, dash: DashStyle.FromCount(6, 0.5f, -_time * 0.5f, DashCap.Round));
                }
            }
        }

        /// <summary>
        /// A charge node. Its life is the ring closing around it, since the whole point is that it
        /// is a window rather than an errand, and a node nobody is standing on has to look like
        /// something being wasted. Held, it fills in and spins.
        /// </summary>
        void DrawNode(ShapeBatch sb, Layout layout, Node node) {
            // Held nodes are drawn over the tower instead, by DrawMining.
            if (Mining(node)) return;

            Vector2 at = layout.CenterOf(node.At);
            float unit = layout.Unit;
            float r = Layout.Apothem(layout.Size) * 0.56f;

            // Running out reads as urgency rather than as a number, so the beat picks up as the
            // ring closes.
            float urgency = 1f - node.Fraction;
            float pulse = 0.5f + 0.5f * MathF.Sin(_time * (4f + 8f * urgency));
            Color hue = TWColor.Teal300;

            // A ring travelling outward every second or so, which is the only thing on the board
            // asking you to come somewhere rather than telling you what is happening.
            float beacon = (_time * 0.9f) % 1f;
            sb.BorderCircle(at, r * (0.7f + 1.5f * beacon), hue * (0.5f * (1f - beacon)), 2.2f * unit);

            sb.FillCircleBlurred(at, r * (1.2f + 0.25f * pulse), hue * 0.32f, 20f * unit);
            sb.BorderCircle(at, r * 0.62f, hue * 0.85f, 2.6f * unit);

            float spin = _time * 0.4f;
            for (int i = 0; i < 3; i++) {
                float a = spin + i * MathHelper.TwoPi / 3f;
                sb.FillCircle(at + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r * 0.95f, r * 0.16f, hue * 0.7f);
            }

            DrawNodeGauge(sb, layout, at, r * 1.18f, node.Fraction, hue);
        }

        /// <summary>
        /// A tower standing on a node, drawn over the top of it. Everything sits outside the
        /// tower's own radius, since the tower is wider than the node and would otherwise cover
        /// the whole thing.
        /// </summary>
        void DrawMining(ShapeBatch sb, ShapeFont font, Layout layout, Node node) {
            if (!Mining(node)) return;

            Vector2 at = layout.CenterOf(node.At);
            float unit = layout.Unit;
            float r = Layout.Apothem(layout.Size);
            Color hue = TWColor.Emerald300;

            sb.FillCircleBlurred(at, r * 1.15f, hue * 0.4f, 24f * unit);

            // A ring of charge turning around the tower, well clear of its silhouette.
            sb.BorderCircle(at, r * 1.12f, hue * 0.95f, 3.2f * unit, 0f, 1.5f,
                DashStyle.FromCount(10, 0.55f, -_time * 1.6f, DashCap.Round));

            // Motes climbing out of it, so the direction the charge is going is visible.
            for (int i = 0; i < 5; i++) {
                float phase = (_time * 0.9f + i * 0.2f) % 1f;
                float a = i * MathHelper.TwoPi / 5f + _time * 0.7f;
                Vector2 p = at + new Vector2(MathF.Cos(a) * r * 0.95f * (1f - phase * 0.55f),
                                             MathF.Sin(a) * r * 0.35f - phase * r * 1.5f);
                sb.FillCircleBlurred(p, r * 0.11f * (1f - phase), hue * (1f - phase), 8f * unit);
            }

            DrawNodeGauge(sb, layout, at, r * 1.34f, node.Fraction, hue);
        }

        /// <summary>The life left, clockwise from the top, so what is drawn is what is left.</summary>
        static void DrawNodeGauge(ShapeBatch sb, Layout layout, Vector2 at, float radius, float fraction, Color hue) {
            if (fraction <= 0.001f) return;
            sb.FillArc(at, -MathHelper.PiOver2, -MathHelper.PiOver2 + MathHelper.TwoPi * fraction,
                radius, layout.Size * 0.05f, Color.Lerp(TWColor.Red400, hue, fraction));
        }

        static bool Mining(Node node) => node.Holder != null && node.Holder.Stun <= 0f;

        /// <summary>
        /// A reactor, not a hexagon: two hexes crossed into a twelve pointed housing around a lit
        /// well, with health as a ring outside it. A core that shrank as it lost would get harder
        /// to see exactly as it got more urgent, so the body holds its size and the colour and the
        /// beat carry the damage instead.
        /// </summary>
        void DrawCore(ShapeBatch sb, Layout layout, Core core) {
            Vector2 at = layout.CenterOf(core.At);
            float unit = layout.Unit;
            float r = Layout.Apothem(layout.Size);
            _cores.TryGetValue(core.Id, out CoreAnim anim);

            if (!core.Alive) {
                sb.FillCircleBlurred(at, r * 0.8f, TWColor.Black * 0.8f, 16f * unit);
                sb.FillHexagon(at, r * 0.5f, TWColor.Gray800, r * 0.1f, 0f);
                sb.FillHexagon(at, r * 0.5f, TWColor.Gray800, r * 0.1f, Layout.HexRotation);
                sb.BorderCircle(at, r * 1.3f, TWColor.Gray700, 2.6f * unit, 0f, 1.5f,
                    DashStyle.FromCount(10, 0.3f, 0f, DashCap.Butt));
                return;
            }

            float f = core.Fraction;
            float hurt = 1f - f;
            float beat = 0.5f + 0.5f * MathF.Sin(_time * (2.2f + 7f * hurt * hurt));
            Color hot = f > 0.5f
                ? Color.Lerp(TWColor.Orange400, TWColor.Amber300, (f - 0.5f) * 2f)
                : Color.Lerp(TWColor.Red500, TWColor.Orange400, f * 2f);

            // Past two thirds gone it trembles, which is the one cue you catch without looking.
            if (hurt > 0.65f) {
                float shake = (hurt - 0.65f) * 12f * unit;
                at += new Vector2(MathF.Sin(_time * 51f), MathF.Cos(_time * 43f)) * shake;
            }

            sb.FillCircleBlurred(at, r * (1.1f + 0.12f * beat), hot * (0.28f + 0.32f * hurt * beat), 28f * unit);

            Color shell = Color.Lerp(hot, TWColor.Black, 0.32f);
            sb.FillHexagon(at, r * 0.94f, shell, r * 0.1f, 0f);
            sb.FillHexagon(at, r * 0.94f, shell, r * 0.1f, Layout.HexRotation);
            sb.BorderHexagon(at, r * 0.94f, hot * 0.85f, 2.4f * unit, r * 0.1f, 0f);
            sb.BorderHexagon(at, r * 0.94f, hot * 0.85f, 2.4f * unit, r * 0.1f, Layout.HexRotation);

            sb.FillCircle(at, r * 0.5f, new Gradient(
                at, Color.Lerp(hot, TWColor.White, 0.55f + 0.2f * beat),
                at + new Vector2(r * 0.5f, 0f), hot, Gradient.Shape.Radial));

            // Health as a gauge around the housing, reading from the top like a clock.
            float track = r * 1.28f;
            sb.FillRing(at, 0f, MathHelper.TwoPi, track, 3.4f * unit, TWColor.Gray700);
            if (f > 0.004f) {
                sb.FillRing(at, -MathHelper.PiOver2, -MathHelper.PiOver2 + MathHelper.TwoPi * f,
                    track, 3.4f * unit, hot);
            }

            if (anim.Flash > 0f) {
                float g = anim.Flash;
                sb.FillCircleBlurred(at, r * (1.2f + 0.9f * (1f - g)), TWColor.White * (0.55f * g), 24f * unit);
                sb.BorderCircle(at, r * (1.3f + 1.2f * (1f - g)), TWColor.Red300 * g, 3.5f * unit);
            }
        }

        void DrawTower(ShapeBatch sb, ShapeFont font, Layout layout, Tower tower) {
            Vector2 at = layout.CenterOf(tower.Axial);
            float unit = layout.Unit;
            float full = Layout.Apothem(layout.Size) * 0.72f;
            (Color top, Color bottom, Color glow) = Palette(tower.Kind);

            if (tower.Carried) {
                // Held for a move, though it keeps firing until it goes, so it draws as a tower
                // in a ring rather than as an empty socket.
                sb.BorderHexagon(at, full * 1.3f, glow * 0.55f, 2.4f * unit, full * 0.2f, Layout.HexRotation,
                    dash: DashStyle.FromCount(8, 0.5f, -_time * 0.6f, DashCap.Round));
            }

            float pop = _towers.TryGetValue(tower.Id, out TowerAnim anim) ? anim.Pop.Value : 1f;
            float r = full * pop;
            if (r <= 0.02f) return;

            if (tower.IsOvercharged) DrawOvercharge(sb, layout, at, full, tower.OverchargeFraction, glow);

            sb.FillCircleBlurred(at + new Vector2(0f, full * 0.28f), full * 0.9f, TWColor.Black * 0.55f, 12f * unit);

            float dim = tower.Retyping > 0f ? 0.45f : 1f;
            Color bodyTop = tower.IsOvercharged ? Color.Lerp(top, TWColor.White, 0.45f) : top;
            Color bodyBottom = tower.IsOvercharged ? Color.Lerp(bottom, TWColor.White, 0.18f) : bottom;

            sb.FillHexagon(at, r, new Gradient(
                at - new Vector2(0f, r), bodyTop * dim,
                at + new Vector2(0f, r), bodyBottom * dim), r * 0.22f, Layout.HexRotation);
            sb.BorderHexagon(at, r, Color.Lerp(glow, TWColor.White, 0.4f) * (tower.IsOvercharged ? 0.95f : 0.3f),
                2.2f * unit, r * 0.22f, Layout.HexRotation);

            // A barrel that points at what it is shooting, so a tower with nothing to do looks it.
            if (tower.HasTarget && !tower.Idle) {
                Vector2 aim = layout.CenterOf(tower.Aim) - at;
                if (aim.LengthSquared() > 1f) {
                    Vector2 dir = Vector2.Normalize(aim);
                    sb.FillLine(at + dir * r * 0.5f, at + dir * r * 1.3f, r * 0.2f,
                        Color.Lerp(glow, TWColor.White, 0.35f) * dim);
                }
            }

            if (tower.Cooldown > 0f) {
                sb.FillRing(at, -MathHelper.PiOver2, -MathHelper.PiOver2 + MathHelper.TwoPi * tower.CooldownFraction,
                    full * 1.2f, 2.4f * unit, TWColor.Amber200 * 0.85f);
            }

            if (tower.Retyping > 0f) {
                sb.FillRing(at, -MathHelper.PiOver2, -MathHelper.PiOver2 + MathHelper.TwoPi * tower.RetypeFraction,
                    full * 1.2f, 3f * unit, glow);
            }

            if (tower.Stun > 0f) {
                sb.BorderHexagon(at, r * 1.16f, TWColor.Sky200 * 0.85f, 2.4f * unit, 0f, Layout.HexRotation,
                    dash: DashStyle.FromCount(6, 0.5f, _time * 1.2f, DashCap.Round));
            }

            float size = r * 0.95f;
            Vector2 measured = font.MeasureString(Glyph(tower.Kind), size);
            sb.DrawString(font, Glyph(tower.Kind), at - measured / 2f, size, TWColor.Gray900 * 0.85f);
        }

        /// <summary>
        /// The three seconds of double fire rate a tower gets for landing. It is the best thing in
        /// the game, so it gets a halo, a ring that drains as the window closes, and blades turning
        /// at the rate it is firing at. Drawn in the tower's own hue lit white rather than in amber,
        /// which is the cores' colour and would have an overcharged tower reading as one.
        /// </summary>
        void DrawOvercharge(ShapeBatch sb, Layout layout, Vector2 at, float r, float k, Color glow) {
            float unit = layout.Unit;
            float beat = 0.5f + 0.5f * MathF.Sin(_time * 22f);
            Color hot = Color.Lerp(glow, TWColor.White, 0.45f);

            sb.FillCircleBlurred(at, r * (1.5f + 0.22f * beat), hot * (0.45f + 0.35f * k), 32f * unit);
            sb.FillRing(at, 0f, MathHelper.TwoPi, r * 1.5f, 6f * unit, hot * 0.22f);
            sb.FillRing(at, -MathHelper.PiOver2, -MathHelper.PiOver2 + MathHelper.TwoPi * k,
                r * 1.5f, 6f * unit, hot);

            for (int i = 0; i < 6; i++) {
                float angle = -_time * 2.4f + i * MathHelper.TwoPi / 6f;
                var d = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                sb.FillLine(at + d * r * 1.68f, at + d * r * (1.95f + 0.16f * beat), 3.4f * unit,
                    Color.Lerp(glow, TWColor.White, 0.75f) * (0.4f + 0.6f * beat));
            }
        }

        void DrawMinion(ShapeBatch sb, Layout layout, Minion m) {
            Vector2 at = layout.CenterOf(m.At);
            float unit = layout.Unit;
            float r = m.Radius * layout.Size * 1.3f;
            Color c = MinionColor(m.Kind);

            bool shielded = m.Shield > 0.001f;
            bool exposed = m.MaxShield > 0f && !shielded;

            sb.FillCircleBlurred(at, r * 1.2f, c * 0.28f, 12f * unit);

            var fill = new Gradient(
                at - new Vector2(0f, r), Color.Lerp(c, TWColor.White, 0.25f),
                at + new Vector2(0f, r), Color.Lerp(c, TWColor.Black, 0.35f));

            switch (m.Kind) {
                case MinionKind.Swarm:
                    // Pointed the way it walks, so a pack reads as a pack going somewhere.
                    sb.FillEquilateralTriangle(at, r, fill, r * 0.22f, Heading(layout, m) - MathHelper.PiOver2);
                    break;
                case MinionKind.Armored:
                    // Armor is a shell you can see, which is why the sniper is the answer and the
                    // shotgun's many small hits are not.
                    sb.FillHexagon(at, r, Color.Lerp(c, TWColor.Black, 0.45f), r * 0.16f, Layout.HexRotation);
                    sb.BorderHexagon(at, r, TWColor.BlueGray200, 3.4f * unit, r * 0.16f, Layout.HexRotation);
                    sb.FillHexagon(at, r * 0.52f, fill, r * 0.1f, Layout.HexRotation);
                    break;
                case MinionKind.Shielded:
                    sb.FillCircle(at, r, fill);
                    break;
                default:
                    sb.FillCircleBlurred(at, r * 1.15f, TWColor.Red600 * 0.55f, 24f * unit);
                    sb.FillHexagon(at, r, fill, r * 0.12f, Layout.HexRotation);
                    sb.BorderHexagon(at, r, TWColor.Red200, 3.6f * unit, r * 0.12f, Layout.HexRotation);
                    sb.BorderCircle(at, r * 1.34f, TWColor.Red300 * 0.9f, 3f * unit, 0f, 1.5f,
                        DashStyle.FromCount(9, 0.5f, _time * 0.2f, DashCap.Butt));
                    sb.FillCircle(at, r * 0.3f, TWColor.Amber200);
                    break;
            }

            if (shielded) {
                // A bubble that is plainly there, and plainly gone the moment it breaks, since
                // that is when the flamethrower stops being the right tool.
                float sf = m.ShieldFraction;
                float sr = r * 1.5f;
                sb.FillCircle(at, sr, TWColor.Cyan400 * (0.14f + 0.12f * sf));
                sb.BorderCircle(at, sr, TWColor.Cyan200 * (0.4f + 0.5f * sf), 2.6f * unit);
                sb.FillRing(at, -MathHelper.PiOver2, -MathHelper.PiOver2 + MathHelper.TwoPi * sf,
                    sr, 2.2f * unit, TWColor.Cyan100);
            } else if (exposed) {
                sb.BorderCircle(at, r * 1.05f, TWColor.White * 0.9f, 2.6f * unit);
                sb.BorderCircle(at, r * 1.45f, TWColor.Cyan700 * 0.8f, 2f * unit, 0f, 1.5f,
                    DashStyle.FromCount(7, 0.26f, _time * 0.1f, DashCap.Butt));
            }

            if (m.IsBurning) {
                // One ember per stack on top of the base three, so walking a flamethrower down the
                // lane reads as a minion getting visibly hotter rather than as a number you have to
                // know the rule to predict.
                int embers = Math.Min(3 + m.BurnStacks - 1, 8);
                float heat = Math.Min(m.BurnStacks - 1, 4) / 4f;
                float flick = 0.5f + 0.5f * MathF.Sin(_time * 19f + at.X);
                sb.FillCircleBlurred(at, r * (0.9f + 0.12f * flick + 0.3f * heat),
                    TWColor.Orange500 * (0.35f + 0.2f * flick + 0.25f * heat), 18f * unit);
                for (int i = 0; i < embers; i++) {
                    float angle = _time * 6f + i * MathHelper.TwoPi / embers;
                    var d = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    sb.FillCircleBlurred(at + d * r * 0.9f, r * 0.3f,
                        Color.Lerp(TWColor.Amber300, TWColor.Orange200, heat) * 0.55f, 10f * unit);
                }
            }

            // Only while damaged, so a healthy wave is not a wall of bars.
            if (m.HpFraction < 0.999f) {
                float w = r * 2.1f;
                float h = 4.5f * unit;
                Vector2 bar = at - new Vector2(w / 2f, r + 10f * unit + (shielded ? r * 0.5f : 0f));
                sb.FillRectangle(bar - new Vector2(1.6f * unit), new Vector2(w, h) + new Vector2(3.2f * unit),
                    TWColor.Black * 0.6f, h);
                sb.FillRectangle(bar, new Vector2(w * m.HpFraction, h), TWColor.Red400, h / 2f);
            }
        }

        void DrawEffects(ShapeBatch sb, ShapeFont font, Layout layout) {
            float unit = layout.Unit;

            foreach (Effect fx in _effects) {
                float k = Math.Clamp(fx.Life / fx.Max, 0f, 1f);
                float age = 1f - k;
                Vector2 at = layout.CenterOf(fx.At);

                switch (fx.Kind) {
                    case EffectKind.Damage: DrawDamage(sb, font, layout, fx, at, k, age); break;

                    case EffectKind.Muzzle: {
                        Vector2 to = layout.CenterOf(fx.To);
                        if (Vector2.DistanceSquared(at, to) > 4f) {
                            sb.FillLineBlurred(at, to, layout.Size * 0.16f * k, layout.Size * 0.05f * k,
                                fx.Color * (0.7f * k), 8f * unit);
                            sb.FillCircleBlurred(to, layout.Size * 0.2f * k, fx.Color * (0.8f * k), 12f * unit);
                        }
                        sb.FillCircleBlurred(at, layout.Size * 0.34f * k, fx.Color * (0.9f * k), 16f * unit);
                        break;
                    }

                    case EffectKind.Burst: {
                        float big = fx.Amount > 0.5f ? 2f : 1f;
                        float ease = 1f - (1f - age) * (1f - age);
                        sb.BorderCircle(at, layout.Size * (0.2f + 1.1f * ease) * big, fx.Color * (k * k),
                            3.5f * unit * big);
                        if (age < 0.35f) {
                            float g = 1f - age / 0.35f;
                            sb.FillCircleBlurred(at, layout.Size * 0.3f * big * g, TWColor.White * (0.8f * g), 18f * unit);
                        }
                        break;
                    }

                    case EffectKind.Shove:
                        sb.BorderHexagon(at, Layout.Apothem(layout.Size) * (0.8f + 0.6f * age), fx.Color * (k * k),
                            3f * unit, 0f, Layout.HexRotation);
                        break;

                    case EffectKind.Charge: {
                        // Rises out of the node, so mining pays in something you watch leave.
                        string text = $"+{(int)fx.Amount}";
                        float size = layout.Size * 0.42f;
                        Vector2 m = font.MeasureString(text, size);
                        Vector2 p = at - m / 2f - new Vector2(-fx.Drift * layout.Size, layout.Size * (0.6f + 1.3f * age));
                        sb.DrawString(font, text, p, size, fx.Color * MathF.Min(1f, k * 2.2f));
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// The number, sized off the hit and coloured off how well it landed. A grey tick and an
        /// amber crunch are the whole counter system said out loud, so they are drawn as different
        /// things rather than the same thing in two colours.
        /// </summary>
        static void DrawDamage(ShapeBatch sb, ShapeFont font, Layout layout, Effect fx, Vector2 at, float k, float age) {
            bool weak = fx.Quality == HitQuality.Weak;
            bool good = fx.Quality == HitQuality.Good;

            float basis = weak ? 0.38f : good ? 1.05f : 0.64f;
            float magnitude = MathF.Min(1f, fx.Amount / 160f);
            float size = layout.Size * basis * (0.85f + 0.4f * magnitude);
            size *= OutBack(MathF.Min(1f, age / (good ? 0.2f : 0.12f)));

            float alpha = k < 0.4f ? k / 0.4f : 1f;
            float rise = layout.Size * (weak ? 0.55f : 1.3f) * age;
            Vector2 xy = at + new Vector2(fx.Drift * layout.Size * 0.75f * age, -rise);

            string text = ((int)MathF.Max(1f, MathF.Round(fx.Amount))).ToString();
            Vector2 m = font.MeasureString(text, size);
            Vector2 corner = xy - m / 2f;

            if (good) {
                float g = MathF.Max(0f, 1f - age / 0.4f);
                sb.FillCircleBlurred(xy, size * 0.75f, fx.Color * (0.35f * g * alpha), 20f * layout.Unit);
            }
            if (!weak) {
                sb.DrawString(font, text, corner + new Vector2(2.2f * layout.Unit), size, TWColor.Gray900 * (0.8f * alpha));
            }
            sb.DrawString(font, text, corner, size, fx.Color * alpha);
        }

        /// <summary>Overshoot on the way in, so a number arrives rather than appearing.</summary>
        static float OutBack(float t) {
            float u = t - 1f;
            return 1f + 2.2f * u * u * u + 1.4f * u * u;
        }

        static Vector2 Along(ReadOnlySpan<Vector2> pts, float f) {
            f = Math.Clamp(f, 0f, pts.Length - 1f);
            int i = (int)f;
            return i >= pts.Length - 1 ? pts[^1] : Vector2.Lerp(pts[i], pts[i + 1], f - i);
        }

        static float Along(ReadOnlySpan<float> v, float f) {
            f = Math.Clamp(f, 0f, v.Length - 1f);
            int i = (int)f;
            return i >= v.Length - 1 ? v[^1] : MathHelper.Lerp(v[i], v[i + 1], f - i);
        }

        /// <summary>Which way a minion is walking, in screen space, since axial angles lie.</summary>
        static float Heading(Layout layout, Minion m) {
            Vector2 back = layout.CenterOf(m.Lane.PositionAt(m.Progress - 0.4f));
            Vector2 ahead = layout.CenterOf(m.Lane.PositionAt(m.Progress + 0.4f));
            Vector2 d = ahead - back;
            return d.LengthSquared() > 1f ? MathF.Atan2(d.Y, d.X) : 0f;
        }

        Vector2 Shake(Layout layout) {
            if (_trauma <= 0.001f) return Vector2.Zero;
            float amount = MathF.Min(1f, _trauma);
            amount *= amount;
            return new Vector2(
                MathF.Sin(_time * 71f) * amount,
                MathF.Cos(_time * 63f) * amount) * 14f * layout.Unit;
        }

        static Color QualityColor(HitQuality q) => q switch {
            HitQuality.Weak => TWColor.Gray500,
            HitQuality.Good => TWColor.Amber100,
            _ => TWColor.Gray100,
        };

        static Color MuzzleColor(World world, int towerId) {
            foreach (Tower t in world.Towers) {
                if (t.Id == towerId) return Palette(t.Kind).Glow;
            }
            return TWColor.Amber200;
        }

        void SyncTowers(World world) {
            foreach (Tower t in world.Towers) {
                if (!_towers.TryGetValue(t.Id, out TowerAnim anim)) {
                    _towers[t.Id] = new TowerAnim {
                        Carried = t.Carried, At = t.At, Pop = new WaitTween<float>(0.4f, 0).To(1f, 560, Easing.ElasticOut).Play(),
                    };
                    continue;
                }

                if (t.Carried && !anim.Carried) {
                    // Picked up: the socket it left shrinks away rather than blinking out.
                    anim.Pop = new FloatTween(anim.Pop.Value, 0.72f, 130, Easing.CubeOut).Play();
                } else if (!t.Carried && (anim.Carried || t.At != anim.At)) {
                    anim.Pop = new FloatTween(0.55f, 1f, 560, Easing.ElasticOut).Play();
                }

                anim.Carried = t.Carried;
                anim.At = t.At;
                _towers[t.Id] = anim;
            }

            if (_towers.Count > world.Towers.Count) Prune(_towers, world.Towers, t => t.Id);
        }

        void SyncLanes(World world, float dt) {
            // Pruned first, and every frame, so a retired lane hands its hue back rather than
            // holding one against a lane that is actually on the board.
            Prune(_lanes, world.Lanes, l => l.Id);

            foreach (Lane l in world.Lanes) {
                if (!_lanes.TryGetValue(l.Id, out LaneAnim anim)) anim.Hue = FreeHue(l.Id);
                if (anim.Wave > 0f) anim.Wave = MathF.Max(0f, anim.Wave - dt);

                // The one moment a lane changes what it means, so it gets the one big animation.
                if (anim.Phase == LanePhase.Telegraph && l.Phase != LanePhase.Telegraph) anim.Wave = LaneWaveTime;

                anim.Phase = l.Phase;
                _lanes[l.Id] = anim;
            }
        }

        /// <summary>The hue furthest around the wheel from every lane already out, so two lanes on
        /// the board at once are as far apart as the ramp allows.</summary>
        int FreeHue(int id) {
            int n = LaneHues.Length;
            int start = ((id % n) + n) % n;
            int best = start;
            int bestGap = -1;

            for (int step = 0; step < n; step++) {
                int candidate = (start + step) % n;
                int gap = n;
                foreach (LaneAnim other in _lanes.Values) {
                    int d = Math.Abs(other.Hue - candidate);
                    gap = Math.Min(gap, Math.Min(d, n - d));
                }
                if (gap > bestGap) {
                    bestGap = gap;
                    best = candidate;
                }
            }
            return best;
        }

        void SyncCores(World world, float dt) {
            foreach (Core c in world.Cores) {
                _cores.TryGetValue(c.Id, out CoreAnim anim);
                if (anim.Flash > 0f) anim.Flash = MathF.Max(0f, anim.Flash - dt * 3f);
                _cores[c.Id] = anim;
            }
        }

        void Flash(int coreId, float amount) {
            if (!_cores.TryGetValue(coreId, out CoreAnim anim)) return;
            anim.Flash = amount;
            _cores[coreId] = anim;
        }

        void Prune<TAnim, TLive>(Dictionary<int, TAnim> anims, List<TLive> live, Func<TLive, int> id) {
            _keep.Clear();
            foreach (TLive item in live) _keep.Add(id(item));

            _drop.Clear();
            foreach (int key in anims.Keys) {
                if (!_keep.Contains(key)) _drop.Add(key);
            }
            foreach (int key in _drop) anims.Remove(key);
        }

        void AddDamage(SimEvent e) {
            _effects.Add(new Effect {
                Kind = EffectKind.Damage,
                At = e.At,
                Amount = e.Amount,
                Quality = e.Quality,
                Color = QualityColor(e.Quality),
                Drift = MathF.Sin(e.At.X * 37.1f + e.At.Y * 71.3f + _time * 13f),
                Life = e.Quality == HitQuality.Weak ? 0.6f : 0.9f,
                Max = e.Quality == HitQuality.Weak ? 0.6f : 0.9f,
            });
        }

        /// <summary>Charge is a number in the corner going up, which is easy to miss while you are
        /// looking at the board, so every few points floats off the node that earned them.</summary>
        void SyncNodes(World world) {
            const float Step = 5f;

            foreach (Node n in world.Nodes) {
                _mined.TryGetValue(n.At, out float paid);
                while (n.Mined - paid >= Step) {
                    paid += Step;
                    Effect fx = new Effect {
                        Kind = EffectKind.Charge, At = n.Axial, Amount = Step, Color = TWColor.Emerald200,
                        Life = 1.1f, Max = 1.1f, Drift = (_effects.Count % 5 - 2) * 0.22f,
                    };
                    _effects.Add(fx);
                }
                _mined[n.At] = paid;
            }

            if (_mined.Count <= world.Nodes.Count) return;
            _live.Clear();
            foreach (Node n in world.Nodes) _live.Add(n.At);
            foreach (Hex h in _mined.Keys.Where(h => !_live.Contains(h)).ToList()) _mined.Remove(h);
        }

        void Add(EffectKind kind, Vector2 at, float amount, Color color, float life, Vector2 to = default) {
            _effects.Add(new Effect {
                Kind = kind, At = at, To = to, Amount = amount, Color = color, Life = life, Max = life,
            });
        }

        enum EffectKind { Damage, Muzzle, Burst, Shove, Charge }

        struct Effect {
            public EffectKind Kind;
            public Vector2 At;
            public Vector2 To;
            public float Amount;
            public HitQuality Quality;
            public Color Color;
            public float Drift;
            public float Life;
            public float Max;
        }

        struct TowerAnim {
            public bool Carried;
            public Hex At;
            public TweenPlayer<float> Pop;
        }

        struct LaneAnim {
            public LanePhase Phase;
            public float Wave;
            public int Hue;
        }

        struct CoreAnim {
            public float Flash;
        }

        readonly List<Effect> _effects = [];
        /// <summary>Charge already floated off each node, so the popups do not repeat.</summary>
        readonly Dictionary<Hex, float> _mined = [];
        readonly HashSet<Hex> _live = [];
        readonly Dictionary<int, TowerAnim> _towers = [];
        readonly Dictionary<int, LaneAnim> _lanes = [];
        readonly Dictionary<int, CoreAnim> _cores = [];
        readonly HashSet<int> _keep = [];
        readonly List<int> _drop = [];
        float _time;
        float _trauma;
    }
}
