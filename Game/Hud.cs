using System;
using Apos.Shapes;
using Microsoft.Xna.Framework;

namespace GameProject {
    public readonly record struct HudState(
        float Focus,
        bool Paused,
        bool Slow,
        Tower? Hovered,
        Tower? Carried);

    /// <summary>The overlay: what wave it is, how the cores are doing, and what the tower under
    /// the cursor answers. Drawn without the screen shake so the numbers stay readable.</summary>
    public static class Hud {
        public static void Draw(ShapeBatch sb, ShapeFont font, World world, Layout layout, HudState state) {
            Tower? focus = state.Carried ?? state.Hovered;
            if (focus != null) DrawRange(sb, layout, focus, world);

            DrawTopStrip(sb, font, world, layout, state);
            DrawCores(sb, font, world, layout);
            if (focus != null) DrawTowerInfo(sb, font, layout, focus);
            if (state.Paused) DrawBanner(sb, font, layout, "Paused", "space to resume");
            if (world.IsOver) DrawBanner(sb, font, layout, "The last core is gone", $"wave {world.Wave}, {world.Kills} kills, press R");
        }

        /// <summary>A real hex ring, since on hex the range is a ring and not a square box that
        /// disagrees with how things move.</summary>
        static void DrawRange(ShapeBatch sb, Layout layout, Tower tower, World world) {
            TowerStats s = tower.Current;
            float apothem = Layout.Apothem(layout.Size) * 0.9f;
            (_, _, Color glow) = WorldView.Palette(tower.Kind);

            foreach (Hex h in tower.At.Within(s.MaxRange)) {
                if (!World.InBounds(h)) continue;
                int d = Hex.Distance(tower.At, h);
                if (d < s.MinRange) continue;
                sb.FillHexagon(layout.CenterOf(h), apothem, glow * 0.10f, 0f, Layout.HexRotation);
            }

            foreach (Hex h in tower.At.Ring(s.MaxRange)) {
                if (!World.InBounds(h)) continue;
                sb.BorderHexagon(layout.CenterOf(h), apothem, glow * 0.35f, 1.4f * layout.Unit, 0f, Layout.HexRotation);
            }
        }

        static void DrawTopStrip(ShapeBatch sb, ShapeFont font, World world, Layout layout, HudState state) {
            float size = 22f;
            float y = (Layout.HudHeight - size) / 2f;

            string left = world.Phase == WorldPhase.Breather
                ? $"Wave {world.Wave + 1} in {world.BreatherRemaining:0.0}s"
                : $"Wave {world.Wave}";
            sb.DrawString(font, left, new Vector2(20f, y), size, TWColor.Gray100);

            string right = $"{world.Kills} kills    {world.Score} pts    {(int)world.Charge} charge";
            Vector2 m = font.MeasureString(right, size);
            sb.DrawString(font, right, new Vector2(layout.Origin.X + layout.BoardWidth - m.X, y), size, TWColor.Gray400);

            // Focus reads as a bar that empties, so the cost of slow motion is visible while you
            // are spending it.
            float barW = 150f;
            Vector2 bar = new Vector2(layout.Center.X - barW / 2f, y + size * 0.25f);
            sb.FillRectangle(bar, new Vector2(barW, 8f), TWColor.Gray800, 4f);
            sb.FillRectangle(bar, new Vector2(barW * state.Focus, 8f),
                state.Slow ? TWColor.Sky300 : TWColor.Sky600, 4f);
        }

        static void DrawCores(ShapeBatch sb, ShapeFont font, World world, Layout layout) {
            float x = 20f;
            float y = Layout.HudHeight - 16f;
            foreach (Core c in world.Cores) {
                Color fill = c.Alive ? Color.Lerp(TWColor.Red500, TWColor.Amber300, c.Fraction) : TWColor.Gray700;
                sb.FillRectangle(new Vector2(x, y), new Vector2(46f * MathF.Max(c.Fraction, 0.04f), 5f), fill, 2.5f);
                sb.BorderRectangle(new Vector2(x, y), new Vector2(46f, 5f), TWColor.Gray700, 1f, 2.5f);
                x += 54f;
            }
        }

        static void DrawTowerInfo(ShapeBatch sb, ShapeFont font, Layout layout, Tower tower) {
            TowerStats s = tower.Current;
            string title = tower.Kind switch {
                TowerKind.Shotgun => "Shotgun",
                TowerKind.Sniper => "Sniper",
                _ => "Flamethrower",
            };
            string counters = tower.Kind switch {
                TowerKind.Shotgun => "cone, many small hits. answers swarms",
                TowerKind.Sniper => "one huge hit. answers armor",
                _ => "burn, goes through shields",
            };
            string range = s.MinRange > 0 ? $"range {s.MinRange} to {s.MaxRange}" : $"range {s.MaxRange}";

            float size = 17f;
            Vector2 at = new Vector2(20f, layout.Origin.Y + layout.BoardHeight + 8f);
            (_, _, Color glow) = WorldView.Palette(tower.Kind);

            sb.DrawString(font, title, at, size * 1.2f, glow);
            sb.DrawString(font, $"{range}    {counters}", at + new Vector2(0f, size * 1.5f), size, TWColor.Gray400);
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
