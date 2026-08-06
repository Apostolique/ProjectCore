using System;
using System.Collections.Generic;
using Apos.Input;
using Apos.Shapes;
using Microsoft.Xna.Framework;

namespace GameProject {
    public enum ControlAction { None, Slow, Pause, Restart, Versus, Fit }

    /// <summary>
    /// The row of buttons in the board's bottom right. Slow motion, pause, restart and versus were
    /// all keys and nothing else, and a phone has no keyboard, so each one needs something to tap.
    /// </summary>
    /// <remarks>
    /// Drawn on every platform rather than only under touch. A browser build on a desktop has the
    /// same discovery problem a phone does, since nothing on the screen said `space` or `R`, and a
    /// row of four labels is cheaper than a legend that explains them.
    /// </remarks>
    public class Controls {
        /// Sized for a thumb rather than a cursor. These are in CSS pixels in the browser, which is
        /// the same unit a phone's touch target guidance is written in.
        const float Height = 40f;
        const float Gap = 7f;
        const float LabelSize = 15f;
        /// <summary>One width for every button once they stack, so the column has an edge.</summary>
        const float ColumnW = 78f;

        /// <summary>
        /// Whether slow motion is latched on. Shift is held down on a keyboard, which a finger
        /// cannot do while it is also dragging a tower, so the button toggles instead.
        /// </summary>
        public bool SlowLatched { get; private set; }

        /// <summary>Whether the pointer is over a button, so a tap here doesn't also reach the
        /// board behind it and start a box select.</summary>
        public bool Consumed => _hover != ControlAction.None;

        /// <summary>Returns the button pressed this frame, if any.</summary>
        /// <param name="canFit">Whether the camera is off the fitted view, which is the only time
        /// a way back to it is worth a button.</param>
        public ControlAction Update(Layout layout, Vector2 view, World world, Vector2 pointer, bool clicked,
                                    bool canFit) {
            _hover = ControlAction.None;
            _buttons.Clear();

            // The run summary owns the screen once the last core is gone, and its own button is
            // the one that restarts from there.
            if (world.IsOver) return ControlAction.None;

            Place(layout, view, canFit);

            foreach (Button b in _buttons) {
                if (Contains(b, pointer)) _hover = b.Action;
            }

            if (!clicked || _hover == ControlAction.None) return ControlAction.None;

            if (_hover == ControlAction.Slow) SlowLatched = !SlowLatched;
            return _hover;
        }

        /// <summary>
        /// Works out where every button goes, once, so the hit test and the drawing read the same
        /// answer. Computing a layout twice is how a button ends up somewhere other than where it
        /// can be pressed.
        /// </summary>
        /// <remarks>
        /// A column in the empty room beside the board when there is any, and a row along the
        /// board's bottom edge when there isn't. A phone in landscape is short enough that the
        /// board is sized by its height, which leaves a wide empty band down each side, and a row
        /// lying across the board was covering hexes with a margin sitting unused next to it.
        /// </remarks>
        void Place(Layout layout, Vector2 view, bool canFit) {
            // Clear of the send bar when there is one, and of the window's bottom edge otherwise.
            float bottom = Net.HasPeer
                ? SendBar.RowFor(layout, view) - 8f
                : MathF.Min(layout.Origin.Y + layout.BoardHeight, view.Y) - 8f;

            if (layout.SideRoom >= ColumnW + 28f) {
                // Centered in the band rather than jammed against the window, which reads as a
                // place things live rather than as an overflow.
                float x = layout.Origin.X + layout.BoardWidth + (layout.SideRoom - ColumnW) / 2f;
                float y = bottom - Height;
                foreach (ControlAction action in Reversed(canFit)) {
                    _buttons.Add(new Button(action, new Vector2(x, y), new Vector2(ColumnW, Height)));
                    y -= Height + Gap;
                }
                return;
            }

            float rx = layout.Origin.X + layout.BoardWidth - 8f;
            float ry = bottom - Height;
            foreach (ControlAction action in Reversed(canFit)) {
                float w = Width(action);
                rx -= w;
                _buttons.Add(new Button(action, new Vector2(rx, ry), new Vector2(w, Height)));
                rx -= Gap;
            }
        }

        /// <summary>Drops the latch when there is nothing left to spend, so the button and the
        /// meter can't disagree about whether time is slow.</summary>
        public void Settle(float focus, bool paused, bool over) {
            if (focus <= 0f || paused || over) SlowLatched = false;
        }

        public void Reset() => SlowLatched = false;

        public void Draw(ShapeBatch sb, ShapeFont font, World world, Layout layout, bool paused, bool slow) {
            if (world.IsOver) return;

            bool lit = Pointer.Source == PointerSource.Mouse;
            float corner = 8f * layout.Unit;

            foreach (Button b in _buttons) {
                bool on = b.Action == ControlAction.Slow ? slow : b.Action == ControlAction.Pause && paused;
                bool hover = lit && _hover == b.Action;

                Color fill = on ? TWColor.Sky800 : hover ? TWColor.Gray700 : TWColor.Gray900;
                Color border = on ? TWColor.Sky400 : TWColor.Gray700;

                sb.FillRectangle(b.XY, b.Size, fill * 0.88f, corner);
                sb.BorderRectangle(b.XY, b.Size, border, 1.5f * layout.Unit, corner);

                string label = Label(b.Action, paused);
                Vector2 m = font.MeasureString(label, LabelSize);
                sb.DrawString(font, label, b.XY + (b.Size - m) / 2f, LabelSize,
                    on ? TWColor.Sky100 : TWColor.Gray300);
            }
        }

        static readonly ControlAction[] Order = [
            ControlAction.Versus, ControlAction.Restart, ControlAction.Pause, ControlAction.Slow,
        ];

        /// <summary>
        /// Right to left, which is the order the row is laid out in from its right edge. Fit is
        /// the one that comes and goes, so it goes last and lands on the far left, leaving the
        /// four that are always there where a thumb already expects them.
        /// </summary>
        static IEnumerable<ControlAction> Reversed(bool canFit) {
            for (int i = Order.Length - 1; i >= 0; i--) yield return Order[i];
            if (canFit) yield return ControlAction.Fit;
        }

        static string Label(ControlAction action, bool paused) => action switch {
            ControlAction.Slow => "slow",
            ControlAction.Pause => paused ? "resume" : "pause",
            ControlAction.Restart => "restart",
            ControlAction.Fit => "fit",
            _ => "versus",
        };

        /// Fixed rather than measured, so Update can hit test without a font in hand and the two
        /// cannot disagree about where a button is.
        static float Width(ControlAction action) => action switch {
            ControlAction.Slow => 64f,
            ControlAction.Pause => 74f,
            ControlAction.Restart => 76f,
            ControlAction.Fit => 52f,
            _ => 72f,
        };

        static bool Contains(Button b, Vector2 p) =>
            p.X >= b.XY.X && p.X <= b.XY.X + b.Size.X && p.Y >= b.XY.Y && p.Y <= b.XY.Y + b.Size.Y;

        readonly record struct Button(ControlAction Action, Vector2 XY, Vector2 Size);

        ControlAction _hover = ControlAction.None;
        readonly List<Button> _buttons = [];
    }
}
