using System;
using System.Collections.Generic;
using Apos.Input;
using Apos.Shapes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace GameProject {
    /// <summary>
    /// The three picks between waves. It sits over the board during the breather and lapses when
    /// the next wave starts, so choosing is one more thing on a clock rather than a menu that
    /// holds the run open.
    /// </summary>
    public class UpgradePanel {
        const float CardW = 232f;
        const float CardH = 148f;
        const float Gap = 18f;

        public bool IsOpen(World world) => world.Offer.Count > 0 && !world.IsOver;

        /// <summary>Returns the upgrade bought this frame, for the sound.</summary>
        public UpgradeId? Update(World world, Layout layout, Vector2 mouse, bool clicked) {
            _hover = -1;
            if (!IsOpen(world)) return null;

            int keyed = Keyed(world);
            if (keyed >= 0) return Take(world, keyed);

            for (int i = 0; i < world.Offer.Count; i++) {
                if (!Card(world, layout, i).Contains(mouse)) continue;
                _hover = i;
                return clicked ? Take(world, i) : null;
            }

            if (clicked && Skip(world, layout).Contains(mouse)) world.SkipOffer();
            return null;
        }

        /// <summary>The card a number key asks for this frame, or -1. The board ignores the same
        /// keys while the offer is up, so nothing else is listening for them.</summary>
        static int Keyed(World world) {
            for (int i = 0; i < world.Offer.Count && i < 9; i++) {
                if (KeyboardCondition.Pressed(Keys.D1 + i) || KeyboardCondition.Pressed(Keys.NumPad1 + i)) return i;
            }
            return -1;
        }

        static UpgradeId? Take(World world, int i) {
            if (world.Charge < world.Offer[i].Cost) return null;
            UpgradeId id = world.Offer[i].Id;
            return world.Buy(id) ? id : null;
        }

        public void Draw(ShapeBatch sb, ShapeFont font, World world, Layout layout) {
            if (!IsOpen(world)) return;

            // Dim the board rather than cover it, since the breather is still live and a lane
            // telegraphing behind the cards is something you want to see.
            sb.FillRectangle(new Vector2(0f, Layout.HudHeight),
                new Vector2(layout.Origin.X * 2f + layout.BoardWidth, layout.BoardHeight + layout.Origin.Y),
                TWColor.Gray900 * 0.72f);

            float top = Top(layout);
            string title = $"Wave {world.Wave} cleared";
            Vector2 t = font.MeasureString(title, 26f);
            sb.DrawString(font, title, new Vector2(layout.Center.X - t.X / 2f, top - 74f), 26f, TWColor.Gray100);

            string charge = $"{(int)world.Charge} charge";
            Vector2 c = font.MeasureString(charge, 19f);
            sb.DrawString(font, charge, new Vector2(layout.Center.X - c.X / 2f, top - 40f), 19f, TWColor.Amber300);

            for (int i = 0; i < world.Offer.Count; i++) DrawCard(sb, font, world, layout, i);

            Rect skip = Skip(world, layout);
            bool overSkip = Lit && skip.Contains(_lastMouse);
            sb.FillRectangle(skip.XY, skip.Size, (overSkip ? TWColor.Gray700 : TWColor.Gray800) * 0.9f, 7f);
            const string skipText = "skip";
            Vector2 s = font.MeasureString(skipText, 17f);
            sb.DrawString(font, skipText, skip.XY + (skip.Size - s) / 2f, 17f, TWColor.Gray300);
        }

        /// <summary>The panel needs the cursor in Draw for its hover states, and Update is where
        /// it arrives.</summary>
        public void Track(Vector2 mouse) => _lastMouse = mouse;

        /// <summary>Whether a hover is worth drawing. A tap leaves the pointer parked on the card
        /// it took, and touch never moves off, so the highlight would outlive the panel.</summary>
        static bool Lit => Pointer.Source == PointerSource.Mouse;

        void DrawCard(ShapeBatch sb, ShapeFont font, World world, Layout layout, int i) {
            Upgrade u = world.Offer[i];
            Rect r = Card(world, layout, i);
            bool afford = world.Charge >= u.Cost;
            bool hover = Lit && _hover == i;

            Color edge = !afford ? TWColor.Gray700 : hover ? TWColor.Amber300 : TWColor.Gray600;
            Color body = hover && afford ? TWColor.Gray800 : TWColor.Gray900;

            sb.FillRectangleBlurred(r.XY + new Vector2(0f, 5f), r.Size, TWColor.Black * 0.55f, 20f, 10f);
            sb.FillRectangle(r.XY, r.Size, body, 10f);
            sb.BorderRectangle(r.XY, r.Size, edge, hover && afford ? 2.6f : 1.6f, 10f);

            Color ink = afford ? TWColor.Gray100 : TWColor.Gray600;
            sb.DrawString(font, u.Name, r.XY + new Vector2(16f, 16f), 21f, ink);

            // The key that takes this card, since a shortcut nobody can see is one nobody uses.
            string key = $"{i + 1}";
            Vector2 k = font.MeasureString(key, 15f);
            sb.DrawString(font, key, r.XY + new Vector2(CardW - 16f - k.X, 19f), 15f,
                afford ? TWColor.Gray500 : TWColor.Gray700);

            Wrap(sb, font, u.Text, r.XY + new Vector2(16f, 50f), CardW - 32f, 15f,
                afford ? TWColor.Gray400 : TWColor.Gray700);

            string cost = $"{u.Cost}";
            Vector2 m = font.MeasureString(cost, 19f);
            sb.DrawString(font, cost, r.XY + new Vector2(CardW - 16f - m.X, CardH - 30f), 19f,
                afford ? TWColor.Amber300 : TWColor.Red400);
        }

        /// <summary>ShapeFont draws a line at a time, so wrapping is the caller's job.</summary>
        static void Wrap(ShapeBatch sb, ShapeFont font, string text, Vector2 at, float width, float size, Color c) {
            string[] words = text.Split(' ');
            string line = "";
            float y = 0f;

            foreach (string w in words) {
                string next = line.Length == 0 ? w : line + " " + w;
                if (font.MeasureString(next, size).X > width && line.Length > 0) {
                    sb.DrawString(font, line, at + new Vector2(0f, y), size, c);
                    y += size * 1.35f;
                    line = w;
                } else {
                    line = next;
                }
            }
            if (line.Length > 0) sb.DrawString(font, line, at + new Vector2(0f, y), size, c);
        }

        static float Top(Layout layout) => layout.Center.Y - CardH / 2f;

        static Rect Card(World world, Layout layout, int i) {
            float total = world.Offer.Count * CardW + (world.Offer.Count - 1) * Gap;
            float x = layout.Center.X - total / 2f + i * (CardW + Gap);
            return new Rect(new Vector2(x, Top(layout)), new Vector2(CardW, CardH));
        }

        static Rect Skip(World world, Layout layout) =>
            new Rect(new Vector2(layout.Center.X - 42f, Top(layout) + CardH + 22f), new Vector2(84f, 30f));

        public readonly struct Rect(Vector2 xy, Vector2 size) {
            public readonly Vector2 XY = xy;
            public readonly Vector2 Size = size;
            public bool Contains(Vector2 p) =>
                p.X >= XY.X && p.X <= XY.X + Size.X && p.Y >= XY.Y && p.Y <= XY.Y + Size.Y;
        }

        int _hover = -1;
        Vector2 _lastMouse;
    }
}
