using System;
using System.Collections.Generic;
using Apos.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace GameProject {
    /// <summary>
    /// Zoom and pan over the board. The board is 17x12 hexes fitted to the window, so on a phone a
    /// hex comes out around 15 pixels across and picking one is finger work. This is what makes
    /// that reachable without changing the board or the game on it.
    /// </summary>
    /// <remarks>
    /// It produces a <see cref="Layout"/> rather than a view matrix. Layout is already the map
    /// from hexes to the screen, so a camera over it is one multiply on two fields, hit testing
    /// keeps working through <see cref="Layout.Pick"/>, and the whole frame stays in one
    /// ShapeBatch pass. The HUD keeps the fitted layout and never moves.
    /// </remarks>
    public class Camera {
        /// <summary>The fitted board is as far out as it goes. There is nothing to see past it.</summary>
        public const float MinZoom = 1f;
        public const float MaxZoom = 4.5f;

        /// <summary>Roughly a fifth per wheel notch, which is 120.</summary>
        const float WheelRate = 1.0015f;

        public float Zoom { get; private set; } = 1f;

        /// <summary>Whether the view is off the fitted one, so a way back is worth offering.</summary>
        public bool Moved => Zoom > MinZoom + 0.001f;

        /// <summary>
        /// Whether two contacts are running the camera this frame. The board reads an untracked
        /// condition, so consumption can't hide the gesture from it and it has to be told.
        /// </summary>
        public bool Gesturing { get; private set; }

        public Layout Apply(Layout fitted) => fitted.Zoomed(Zoom, _pan);

        public void Fit() {
            Zoom = MinZoom;
            _pan = Vector2.Zero;
            _gesturing = false;
        }

        /// <param name="fitted">The board as it sits with no camera on it.</param>
        /// <param name="view">The window, in the same units the layout works in.</param>
        /// <param name="allow">False while a panel owns the screen.</param>
        /// <param name="boardIdle">False while a tower is in hand. A second finger landing then is
        /// a finger resting on the screen, not the start of a pinch, and stealing the drag to pan
        /// would throw the move away.</param>
        public void Update(Layout fitted, Vector2 view, bool allow, bool boardIdle) {
            Gesturing = false;

            if (allow) {
                Pinch(boardIdle);
                Wheel();
                MouseDrag();
            } else {
                _gesturing = false;
            }

            Clamp(fitted, view);
        }

        /// <summary>
        /// Two fingers: the distance between them is the zoom and their midpoint is the pan, both
        /// read as a change since last frame so the gesture can do either or both at once.
        /// </summary>
        void Pinch(bool boardIdle) {
            // Checked before anything one-fingered so the claim wins, which is the order
            // Track.TouchCondition documents. Claiming is also what keeps a third finger from
            // ending the gesture.
            bool held = boardIdle && _pinch.Held();

            if (!held || !TryRead(out Vector2 mid, out float spread)) {
                _gesturing = false;
                return;
            }

            // The first frame only records where the fingers are. A delta needs two samples, and
            // taking one against a stale midpoint would jump the board across the screen.
            if (_gesturing) {
                ZoomAt(Zoom * (spread / _spread), mid);
                _pan += mid - _mid;
                Gesturing = true;
            }

            _gesturing = true;
            _mid = mid;
            _spread = spread;
        }

        bool TryRead(out Vector2 mid, out float spread) {
            mid = Vector2.Zero;
            spread = 0f;

            IReadOnlyList<int> owned = _pinch.Owned;
            if (owned.Count < 2) return false;
            if (!InputHelper.NewTouch.FindById(owned[0], out TouchLocation a)) return false;
            if (!InputHelper.NewTouch.FindById(owned[1], out TouchLocation b)) return false;

            mid = (a.Position + b.Position) / 2f;
            spread = Vector2.Distance(a.Position, b.Position);
            // Two contacts on top of each other would divide the zoom by nothing.
            return spread > 1f;
        }

        void Wheel() {
            int scroll = MouseCondition.ScrollDelta;
            if (scroll != 0) ZoomAt(Zoom * MathF.Pow(WheelRate, scroll), Pointer.Position);
        }

        /// <summary>The middle button, since the left one carries towers and the right one retypes
        /// them.</summary>
        void MouseDrag() {
            if (_drag.Held() && Pointer.Source == PointerSource.Mouse) _pan += Pointer.Delta;
        }

        /// <summary>Zooms while keeping whatever is under a screen point where it is, which is what
        /// makes a pinch feel like it is holding the board rather than moving it.</summary>
        void ZoomAt(float zoom, Vector2 focus) {
            zoom = Math.Clamp(zoom, MinZoom, MaxZoom);

            // Where that screen point lands on the fitted board, which is the thing that has to
            // still be there afterwards.
            Vector2 board = (focus - _pan) / Zoom;
            _pan = focus - board * zoom;
            Zoom = zoom;
        }

        /// <summary>
        /// Keeps the board from being lost off the edge of the screen. Anything smaller than the
        /// room it has centers in it, which is what <see cref="Layout.Fit"/> already does, so at
        /// zoom 1 this lands on exactly the untouched view and the camera costs nothing.
        /// </summary>
        void Clamp(Layout fitted, Vector2 view) {
            Layout now = Apply(fitted);

            // The band under the hud strip, which the board has always lived in.
            float top = Layout.HudHeight;
            float room = MathF.Max(view.Y - top, 1f);

            float x = Fit(now.Origin.X, now.BoardWidth, 0f, view.X);
            float y = Fit(now.Origin.Y, now.BoardHeight, top, room);

            _pan += new Vector2(x, y) - now.Origin;
        }

        /// <returns>Where an edge of the board should sit: centered when it fits, otherwise pushed
        /// back until the gap it left is closed.</returns>
        static float Fit(float origin, float length, float start, float room) {
            if (length <= room) return start + (room - length) / 2f;
            return Math.Clamp(origin, start + room - length, start);
        }

        /// <summary>
        /// Two contacts, claimed. The count form holds the ids it took, so a finger lifting ends
        /// the gesture rather than handing the other one to the board as a stray tap.
        /// </summary>
        /// Spelled out because this game has a Track of its own for the music, and an unqualified
        /// Track here resolves to that one.
        readonly Apos.Input.Track.TouchCondition _pinch = new(2);
        readonly ICondition _drag = new MouseCondition(MouseButton.MiddleButton);

        Vector2 _pan;
        Vector2 _mid;
        float _spread;
        bool _gesturing;
    }
}
