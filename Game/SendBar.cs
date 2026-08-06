using System;
using Apos.Input;
using Apos.Shapes;
using Microsoft.Xna.Framework;

namespace GameProject {
    /// <summary>
    /// The versus strip. What the opponent's board looks like on the left, and what you can drop
    /// on it on the right. Only drawn with an opponent present, so single player never sees it.
    /// </summary>
    public class SendBar {
        const float ButtonW = 92f;
        const float ButtonH = 34f;
        const float Gap = 8f;

        static readonly SendKind[] Order = [
            SendKind.Swarm, SendKind.Armored, SendKind.Shielded, SendKind.Boss, SendKind.Lane,
        ];

        static string Label(SendKind kind) => kind switch {
            SendKind.Swarm => "swarm",
            SendKind.Armored => "armor",
            SendKind.Shielded => "shield",
            SendKind.Boss => "boss",
            _ => "lane",
        };

        /// <summary>Whether the cursor is over the bar, so a click here does not also reach the
        /// board behind it and start a box select.</summary>
        public bool Consumed => _hover != null;

        /// <summary>Returns what to send this frame, if anything.</summary>
        public SendKind? Update(World world, Layout layout, Vector2 view, Vector2 mouse, bool clicked) {
            _hover = null;
            _mouse = mouse;
            if (!Net.HasPeer || world.IsOver) return null;

            for (int i = 0; i < Order.Length; i++) {
                if (!Button(layout, view, i).Contains(mouse)) continue;
                _hover = Order[i];
                return clicked && world.CanSend(Order[i]) ? Order[i] : null;
            }
            return null;
        }

        public void Draw(ShapeBatch sb, ShapeFont font, World world, Layout layout, Vector2 view) {
            if (!Net.HasPeer) return;

            DrawOpponent(sb, font, layout, view);

            float y = RowFor(layout, view);
            const string title = "send";
            sb.DrawString(font, title, new Vector2(Left(view) - font.MeasureString(title, 16f).X - 12f, y + 9f),
                16f, TWColor.Gray500);

            for (int i = 0; i < Order.Length; i++) {
                SendKind kind = Order[i];
                UpgradePanel.Rect r = Button(layout, view, i);
                bool afford = world.CanSend(kind);
                // Mouse only, since touch leaves the pointer on the last button tapped and it
                // would stay lit from there on.
                bool hover = _hover == kind && afford && Pointer.Source == PointerSource.Mouse;

                sb.FillRectangle(r.XY, r.Size, (hover ? TWColor.Rose700 : TWColor.Gray800) * 0.92f, 6f);
                sb.BorderRectangle(r.XY, r.Size, afford ? TWColor.Rose400 : TWColor.Gray700, 1.5f, 6f);

                Color ink = afford ? TWColor.Gray100 : TWColor.Gray600;
                sb.DrawString(font, Label(kind), r.XY + new Vector2(9f, 4f), 15f, ink);

                string cost = World.SendCost(kind).ToString();
                Vector2 m = font.MeasureString(cost, 13f);
                sb.DrawString(font, cost, r.XY + new Vector2(ButtonW - 9f - m.X, ButtonH - 17f), 13f,
                    afford ? TWColor.Amber300 : TWColor.Gray700);
            }
        }

        /// <summary>Their board as three numbers off the state line. Enough to know whether to
        /// spend on them or on yourself.</summary>
        static void DrawOpponent(ShapeBatch sb, ShapeFont font, Layout layout, Vector2 view) {
            var at = new Vector2(20f, RowFor(layout, view) + 4f);
            string text = Net.OpponentIsOver
                ? "opponent is out"
                : $"opponent   wave {Net.OpponentWave}   {Net.OpponentScore} pts";
            sb.DrawString(font, text, at, 16f, Net.OpponentIsOver ? TWColor.Emerald300 : TWColor.Gray400);

            if (Net.OpponentIsOver) return;

            float x = at.X + font.MeasureString(text, 16f).X + 14f;
            for (int i = 0; i < 4; i++) {
                Color c = i < Net.OpponentCores ? TWColor.Amber400 : TWColor.Gray700;
                sb.FillHexagon(new Vector2(x + i * 15f, at.Y + 8f), 5f, c, 1f, Layout.HexRotation);
            }
        }

        /// <summary>
        /// Under the board, unless there is no room under the board. A window short enough that
        /// the board reaches the bottom edge used to put this row past it entirely, which is every
        /// phone in landscape and a 16:9 frame on a desktop, so it stops at the edge instead.
        /// </summary>
        public static float RowFor(Layout layout, Vector2 view) =>
            MathF.Min(layout.Origin.Y + layout.BoardHeight + 6f, view.Y - ButtonH - 6f);

        /// <summary>The row's height, for whatever has to sit clear of it.</summary>
        public static float Height => ButtonH;

        static float Left(Vector2 view) =>
            view.X - 20f - Order.Length * ButtonW - (Order.Length - 1) * Gap;

        static UpgradePanel.Rect Button(Layout layout, Vector2 view, int i) =>
            new UpgradePanel.Rect(
                new Vector2(Left(view) + i * (ButtonW + Gap), RowFor(layout, view)),
                new Vector2(ButtonW, ButtonH));

        SendKind? _hover;
        Vector2 _mouse;
    }
}
