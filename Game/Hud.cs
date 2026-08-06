using System;
using System.Collections.Generic;
using System.Linq;
using Apos.Shapes;
using Microsoft.Xna.Framework;

namespace GameProject {
    public readonly record struct HudState(
        float Focus,
        bool Paused,
        bool Slow,
        Tower? Hovered,
        Tower? Carried,
        /// <summary>The hex under the cursor. A carried tower's <see cref="Tower.At"/> is still
        /// where it was picked up from, since only landing moves it, so the preview rides this.
        Hex? Cursor = null,
        bool CursorValid = false,
        IReadOnlyList<Tower>? Selected = null,
        /// <summary>The corners of the box being dragged, in screen space, or null when there is
        /// no box.</summary>
        Vector2? BoxFrom = null,
        Vector2? BoxTo = null);

    /// <summary>The overlay: what wave it is, how the cores are doing, and what the tower under
    /// the cursor answers. Drawn without the screen shake so the numbers stay readable.</summary>
    /// <remarks>
    /// Half of this belongs to the board and half to the window, which is why it takes two
    /// layouts. Ranges and placements are hexes and ride the camera; the strip, the cores and the
    /// tower panel are furniture and stay where they are however far the board is zoomed in.
    /// </remarks>
    public static class Hud {
        /// <summary>Kinds in the order the strip lists them, weakest first, which is also the
        /// order the waves teach them in.</summary>
        static readonly MinionKind[] Kinds = [
            MinionKind.Swarm, MinionKind.Armored, MinionKind.Shielded, MinionKind.Boss,
        ];

        public static void Draw(ShapeBatch sb, ShapeFont font, World world, Layout board, Layout screen,
                                HudState state) {
            Tower? focus = state.Carried ?? state.Hovered;
            // A carried tower previews from the cursor, since that is where it is about to be.
            if (focus != null) {
                Hex origin = state.Carried != null && state.Cursor != null ? state.Cursor.Value : focus.At;
                DrawRange(sb, board, focus, world, origin);
                if (state.Carried != null && state.Cursor != null) {
                    DrawPlacement(sb, board, state.Cursor.Value, state.CursorValid);
                }
            }

            // After the range, which tints the hexes it covers and would otherwise wash the rings
            // out on the towers the range belongs to.
            if (state.Selected != null) DrawSelected(sb, board, state.Selected);

            DrawTopStrip(sb, font, world, screen, state);
            DrawCores(sb, world, screen);
            DrawIncoming(sb, font, world, screen);
            if (focus != null) DrawTowerInfo(sb, font, screen, focus);
            if (state.BoxFrom != null && state.BoxTo != null) {
                DrawBox(sb, board, state.BoxFrom.Value, state.BoxTo.Value);
            }
            if (state.Paused) DrawBanner(sb, font, screen, "Paused", "space to resume");
            // The end of a run belongs to Leaderboard, which reports it and places it among the
            // runs before it.
        }

        /// <summary>A real hex ring, since on hex the range is a ring and not a square box that
        /// disagrees with how things move.</summary>
        static void DrawRange(ShapeBatch sb, Layout layout, Tower tower, World world, Hex origin) {
            TowerStats s = tower.Current;
            float apothem = Layout.Apothem(layout.Size) * 0.9f;
            (_, _, Color glow) = WorldView.Palette(tower.Kind);

            foreach (Hex h in origin.Within(s.MaxRange)) {
                if (!World.InBounds(h)) continue;
                int d = Hex.Distance(origin, h);
                if (d < s.MinRange) {
                    // The sniper's dead zone is a rule you only meet by losing a shot to it, so
                    // it is drawn as a hole rather than left looking like plain ground.
                    sb.FillHexagon(layout.CenterOf(h), apothem, TWColor.Red500 * 0.1f, 0f, Layout.HexRotation);
                    sb.BorderHexagon(layout.CenterOf(h), apothem, TWColor.Red400 * 0.3f,
                        1.4f * layout.Unit, 0f, Layout.HexRotation);
                    continue;
                }
                sb.FillHexagon(layout.CenterOf(h), apothem, glow * 0.12f, 0f, Layout.HexRotation);
            }

            foreach (Hex h in origin.Ring(s.MaxRange)) {
                if (!World.InBounds(h)) continue;
                sb.BorderHexagon(layout.CenterOf(h), apothem, glow * 0.5f, 2f * layout.Unit, 0f, Layout.HexRotation);
            }
        }

        /// <summary>Where a carried tower would land, and whether it can. Red is the answer to
        /// "why will it not go there", which the drag otherwise never gives.</summary>
        static void DrawPlacement(ShapeBatch sb, Layout layout, Hex at, bool valid) {
            if (!World.InBounds(at)) return;

            Vector2 p = layout.CenterOf(at);
            float apothem = Layout.Apothem(layout.Size) * 0.94f;
            Color c = valid ? TWColor.Emerald300 : TWColor.Red400;

            sb.FillHexagon(p, apothem, c * 0.22f, 0f, Layout.HexRotation);
            sb.BorderHexagon(p, apothem, c * 0.9f, 3f * layout.Unit, 0f, Layout.HexRotation);
        }

        /// <summary>
        /// A ring on everything selected. Orders apply to the whole selection at once, so which
        /// towers are in it is the difference between retyping one sniper and retyping six, and
        /// the board has to say which it is before you press the key.
        /// </summary>
        static void DrawSelected(ShapeBatch sb, Layout layout, IReadOnlyList<Tower> towers) {
            float apothem = Layout.Apothem(layout.Size) * 0.98f;
            foreach (Tower t in towers) {
                // A carried tower already wears its own dashed ring, and two rings on one hex read
                // as a state the game does not have.
                if (t.Carried) continue;
                sb.BorderHexagon(layout.CenterOf(t.Axial), apothem, TWColor.Sky300 * 0.75f,
                    2f * layout.Unit, 0f, Layout.HexRotation);
            }
        }

        /// <summary>The box while it is being dragged. Without it you are picking towers by feel
        /// and only find out what you took after the order goes out.</summary>
        static void DrawBox(ShapeBatch sb, Layout layout, Vector2 a, Vector2 b) {
            Vector2 xy = Vector2.Min(a, b);
            Vector2 size = Vector2.Max(a, b) - xy;

            sb.FillRectangle(xy, size, TWColor.Sky400 * 0.1f);
            sb.BorderRectangle(xy, size, TWColor.Sky300 * 0.8f, 1.5f * layout.Unit);
        }

        static void DrawTopStrip(ShapeBatch sb, ShapeFont font, World world, Layout layout, HudState state) {
            float size = 21f;

            // A floor under the strip. Zooming in lets the board be panned up past the top of its
            // band, and everything is one batch with nothing clipping it, so without this a lane
            // or a core slides up over the numbers. The board is centered horizontally, so twice
            // the origin plus the width is the window.
            float width = layout.Origin.X * 2f + layout.BoardWidth;
            sb.FillRectangle(Vector2.Zero, new Vector2(width, Layout.HudHeight), WorldView.Background);
            sb.FillRectangle(new Vector2(0f, Layout.HudHeight - 1f), new Vector2(width, 1f), TWColor.Gray800);

            // An offer freezes the world, so a countdown would sit there not counting and read as
            // a bug. Say what it is actually waiting for instead.
            string left = world.Offer.Count > 0
                ? $"Wave {world.Wave} cleared"
                : world.Phase == WorldPhase.Breather
                    ? $"Wave {world.Wave + 1} in {world.BreatherRemaining:0.0}s"
                    : $"Wave {world.Wave}";
            sb.DrawString(font, left, new Vector2(20f, 7f), size,
                world.Phase == WorldPhase.Breather ? TWColor.Sky200 : TWColor.Gray100);

            // Charge lights up while a node is paying, so the number in the corner and the tower
            // out on the node read as the same event.
            bool mining = world.Nodes.Any(n => n.Holder != null && n.Holder.Stun <= 0f);
            string right = $"{world.Kills} kills    {world.Score} pts    ";
            string charge = $"{(int)world.Charge} charge";
            Vector2 m = font.MeasureString(right, 17f);
            Vector2 cm = font.MeasureString(charge, 17f);
            // Against the window's right edge rather than the board's, to match the wave label on
            // the left. On a narrow window the board is a strip down the middle, so an edge that
            // followed it would walk this block into the cores sitting in the center.
            float rx = layout.Origin.X * 2f + layout.BoardWidth - 20f - m.X - cm.X;

            sb.DrawString(font, right, new Vector2(rx, 10f), 17f, TWColor.Gray400);
            sb.DrawString(font, charge, new Vector2(rx + m.X, 10f), 17f,
                mining ? TWColor.Emerald300 : TWColor.Gray400);

            // Focus reads as a bar that empties, so the cost of slow motion is visible while you
            // are spending it.
            float barW = 150f;
            var bar = new Vector2(layout.Center.X - barW / 2f, Layout.HudHeight - 20f);
            sb.FillRectangle(bar, new Vector2(barW, 7f), TWColor.Gray800, 3.5f);
            sb.FillRectangle(bar, new Vector2(barW * state.Focus, 7f),
                state.Slow ? TWColor.Sky300 : TWColor.Sky600, 3.5f);
        }

        /// <summary>
        /// The four cores as the same reactor they are on the board, each with its health under
        /// it. These are the only counters that end the run, so they sit in the middle where the
        /// eye already is rather than tucked in a corner.
        /// </summary>
        static void DrawCores(ShapeBatch sb, World world, Layout layout) {
            const float step = 46f;
            float x = layout.Center.X - (world.Cores.Count - 1) * step / 2f;
            float y = 22f;

            foreach (Core c in world.Cores) {
                float f = c.Fraction;
                Color hot = !c.Alive ? TWColor.Gray700
                    : f > 0.5f ? Color.Lerp(TWColor.Orange400, TWColor.Amber300, (f - 0.5f) * 2f)
                    : Color.Lerp(TWColor.Red500, TWColor.Orange400, f * 2f);

                var at = new Vector2(x, y);
                if (c.Alive) sb.FillCircleBlurred(at, 11f, hot * 0.35f, 14f);
                sb.FillHexagon(at, 10f, Color.Lerp(hot, TWColor.Black, 0.45f), 2f, 0f);
                sb.FillHexagon(at, 10f, Color.Lerp(hot, TWColor.Black, 0.45f), 2f, Layout.HexRotation);
                if (c.Alive) sb.FillCircle(at, 5f, Color.Lerp(hot, TWColor.White, 0.4f));

                var bar = new Vector2(x - 15f, y + 15f);
                sb.FillRectangle(bar, new Vector2(30f, 4f), TWColor.Gray800, 2f);
                if (f > 0f) sb.FillRectangle(bar, new Vector2(30f * f, 4f), hot, 2f);

                x += step;
            }
        }

        /// <summary>
        /// What is still on its way, counted by kind. The shapes match the board exactly, so
        /// reading the strip is practice for reading the wave.
        /// </summary>
        static void DrawIncoming(ShapeBatch sb, ShapeFont font, World world, Layout layout) {
            Span<int> counts = stackalloc int[4];
            foreach (Lane l in world.Lanes) {
                foreach (MinionKind k in l.Upcoming()) counts[(int)k]++;
                foreach (Minion m in l.Minions) {
                    if (!m.Dead) counts[(int)m.Kind]++;
                }
            }

            float x = 22f;
            float y = Layout.HudHeight - 22f;
            foreach (MinionKind kind in Kinds) {
                int n = counts[(int)kind];
                if (n == 0) continue;

                WorldView.DrawMinionGlyph(sb, kind, new Vector2(x, y), 9f, WorldView.MinionColor(kind), 1f);
                string text = n.ToString();
                sb.DrawString(font, text, new Vector2(x + 15f, y - 9f), 17f, TWColor.Gray300);
                x += 34f + font.MeasureString(text, 17f).X;
            }
        }

        /// <summary>
        /// The tower under the cursor. A wide panel along the board's bottom edge when the window
        /// has no room beside the board, and a narrow column in the empty band on the left when it
        /// does, which is what keeps it off the hexes on a phone.
        /// </summary>
        static void DrawTowerInfo(ShapeBatch sb, ShapeFont font, Layout layout, Tower tower) {
            TowerStats s = tower.Current;
            (string title, string counters) = tower.Kind switch {
                TowerKind.Shotgun => ("Shotgun", "a cone of small hits. answers a swarm"),
                TowerKind.Sniper => ("Sniper", "one huge hit. answers armor"),
                _ => ("Flamethrower", "burn, straight through a shield"),
            };
            string range = s.MinRange > 0 ? $"range {s.MinRange}-{s.MaxRange}" : $"range {s.MaxRange}";

            float unit = layout.Unit;
            (_, _, Color glow) = WorldView.Palette(tower.Kind);
            var padding = new Vector2(16f, 12f);
            bool column = layout.SideRoom >= MinColumn;

            // Three numbers on one line need a line to put them on. In the column they become one
            // per line, which is also easier to read than a row of them separated by spaces.
            string[] body = column
                ? (s.BurnDps > 0f
                    ? [range, $"{s.BurnDps:0} dps for {s.BurnTime:0.#}s", $"every {s.Cooldown:0.##}s"]
                    : [range, $"{s.Damage:0} damage", $"every {s.Cooldown:0.##}s"])
                : [s.BurnDps > 0f
                    ? $"{range}    {s.BurnDps:0} dps for {s.BurnTime:0.#}s    every {s.Cooldown:0.##}s"
                    : $"{range}    {s.Damage:0} damage    every {s.Cooldown:0.##}s"];

            float size = column ? 14f : 17f;
            float titleSize = size * 1.25f;
            float inner = column ? layout.SideRoom - 24f - padding.X * 2f : 0f;

            List<string> lines = [];
            foreach (string line in body) lines.Add(line);
            if (column) lines.AddRange(Wrapped(font, counters, inner, size));
            else lines.Add(counters);

            Vector2 t = font.MeasureString(title, titleSize);
            // The column is as wide as the band allows and the panel is as wide as its longest
            // line, so only one of the two has anything to measure.
            float width = column ? inner : t.X;
            float height = t.Y + size * 0.25f;
            foreach (string line in lines) {
                Vector2 m = font.MeasureString(line, size);
                if (!column) width = MathF.Max(width, m.X);
                height += m.Y + size * 0.18f;
            }

            var panel = new Vector2(width, height) + padding * 2f;
            // The column sits under the hud in the band beside the board. The wide panel keeps its
            // old spot against the window's left edge, level with the board's bottom.
            var xy = column
                ? new Vector2(12f, Layout.HudHeight + 14f)
                : new Vector2(20f, layout.Origin.Y + layout.BoardHeight - panel.Y - 8f);

            sb.FillRectangle(xy, panel, TWColor.Gray900 * 0.92f, 12f * unit);
            sb.BorderRectangle(xy, panel, glow * 0.55f, 2f * unit, 12f * unit);

            Vector2 at = xy + padding;
            sb.DrawString(font, title, at, titleSize, glow);
            at.Y += t.Y + size * 0.25f;

            for (int i = 0; i < lines.Count; i++) {
                Vector2 m = font.MeasureString(lines[i], size);
                sb.DrawString(font, lines[i], at, size, i < body.Length ? TWColor.Gray200 : TWColor.Gray400);
                at.Y += m.Y + size * 0.18f;
            }

            if (tower.IsOvercharged) {
                string over = $"overcharged  {tower.Overcharge:0.0}s";
                Vector2 o = font.MeasureString(over, size);
                sb.DrawString(font, over,
                    column
                        ? new Vector2(xy.X + padding.X, xy.Y + panel.Y + 4f)
                        : new Vector2(xy.X + panel.X - o.X - padding.X, xy.Y + padding.Y),
                    size, TWColor.Amber200);
            }
        }

        /// <summary>Room beside the board before a column is worth drawing. Below this the band is
        /// narrower than the words are long and the wrapping turns into one word a line.</summary>
        const float MinColumn = 150f;

        /// <summary>ShapeFont draws a line at a time, so wrapping is the caller's job.</summary>
        static List<string> Wrapped(ShapeFont font, string text, float width, float size) {
            List<string> lines = [];
            string line = "";

            foreach (string w in text.Split(' ')) {
                string next = line.Length == 0 ? w : line + " " + w;
                if (font.MeasureString(next, size).X > width && line.Length > 0) {
                    lines.Add(line);
                    line = w;
                } else {
                    line = next;
                }
            }
            if (line.Length > 0) lines.Add(line);
            return lines;
        }

        static void DrawBanner(ShapeBatch sb, ShapeFont font, Layout layout, string text, string hint) {
            float size = MathF.Max(layout.BoardWidth * 0.045f, 14f);
            float hintSize = size * 0.45f;
            Vector2 t = font.MeasureString(text, size);
            Vector2 h = font.MeasureString(hint, hintSize);

            float gap = size * 0.35f;
            Vector2 padding = new Vector2(size * 1.1f, size * 0.8f);
            Vector2 panel = new Vector2(MathF.Max(t.X, h.X), t.Y + gap + h.Y) + padding * 2f;
            Vector2 xy = layout.Center - panel / 2f;
            float corner = 16f * layout.Unit;

            sb.FillRectangleBlurred(xy + new Vector2(0f, 6f * layout.Unit), panel, TWColor.Black * 0.6f, 24f * layout.Unit, corner);
            sb.FillRectangle(xy, panel, TWColor.Gray900 * 0.97f, corner);
            sb.BorderRectangle(xy, panel, TWColor.Gray700, 2f * layout.Unit, corner);

            sb.DrawString(font, text, new Vector2(layout.Center.X - t.X / 2f, xy.Y + padding.Y), size, TWColor.Gray100);
            sb.DrawString(font, hint, new Vector2(layout.Center.X - h.X / 2f, xy.Y + padding.Y + t.Y + gap), hintSize, TWColor.Gray400);
        }
    }
}
