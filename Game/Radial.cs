using System;
using Apos.Input;
using Apos.Shapes;
using Microsoft.Xna.Framework;

namespace GameProject {
    /// <summary>
    /// The three tower types in a ring around the tower being held. Retyping is `Q`, `W`, `E` or a
    /// right click everywhere else, and a phone has neither, so this is the touch answer to it.
    /// </summary>
    /// <remarks>
    /// The ring opens on a long press and resolves on the release that ends the same press, so the
    /// whole thing is one gesture: hold, slide onto a wedge, let go. Letting go in the middle
    /// picks nothing, which is what makes it safe to open by accident.
    /// </remarks>
    public class Radial {
        /// <summary>How long the press has to be held before the ring opens.</summary>
        public const double HoldMS = 420;

        /// <summary>Gap between wedges, in radians, so three of them read as three.</summary>
        const float Gap = 0.10f;

        public bool IsOpen { get; private set; }
        /// <summary>The hex of the tower the ring belongs to.</summary>
        public Hex At { get; private set; }
        public Vector2 Center { get; private set; }

        public void Open(Hex at, Vector2 center) {
            IsOpen = true;
            At = at;
            Center = center;
        }

        public void Close() => IsOpen = false;

        /// <summary>The wedge the pointer is on, or null for the dead zone in the middle and for
        /// anything past the ring.</summary>
        public TowerKind? Pick(Layout layout, Vector2 pointer) {
            if (!IsOpen) return null;

            Vector2 d = pointer - Center;
            float distance = d.Length();
            if (distance < Inner(layout) || distance > Outer(layout) * 1.6f) return null;

            // Straight up is the first wedge, and they go clockwise from there, which is the order
            // the tower info panel and the upgrade cards already list them in.
            float angle = MathF.Atan2(d.Y, d.X) + MathHelper.PiOver2;
            int i = (int)MathF.Floor(Wrap(angle + MathHelper.Pi / 3f) / (MathHelper.TwoPi / 3f)) % 3;
            return (TowerKind)i;
        }

        public void Draw(ShapeBatch sb, ShapeFont font, Layout layout, Vector2 pointer) {
            if (!IsOpen) return;

            float inner = Inner(layout);
            float outer = Outer(layout);
            float mid = (inner + outer) / 2f;
            float half = (outer - inner) / 2f;
            TowerKind? picked = Pick(layout, pointer);

            // Under the wedges rather than behind the whole board: the ring is a decision about
            // one tower and dimming everything would say it was a decision about the run.
            sb.FillCircleBlurred(Center, outer * 0.82f, TWColor.Black * 0.72f, outer * 0.55f);

            for (int i = 0; i < 3; i++) {
                var kind = (TowerKind)i;
                bool on = picked == kind;
                (Color top, Color bottom, _) = WorldView.Palette(kind);

                // Every wedge carries its own type's color, faint until it's the one being
                // pointed at. Three identical grey slices would make the letters the only thing
                // telling them apart, which is slower to read than the board they came from.
                Color fill = on ? bottom : Color.Lerp(TWColor.Gray800, bottom, 0.28f);

                float center = Angle(i);
                float span = MathHelper.Pi / 3f - Gap;
                sb.FillArc(Center, center - span, center + span, mid, half, fill * 0.96f);
                sb.BorderArc(Center, center - span, center + span, mid, half,
                    on ? top : TWColor.Gray600, 2f * RingUnit(layout));

                // The letter the board already draws on a tower of this type, so the wedge and
                // the thing it makes are labelled the same.
                string glyph = WorldView.Glyph(kind);
                float size = Reference(layout) * 0.66f;
                Vector2 m = font.MeasureString(glyph, size);
                Vector2 at = Center + Polar(center, mid) - m / 2f;
                sb.DrawString(font, glyph, at, size, on ? TWColor.Gray900 : TWColor.Gray100);
            }
        }

        /// <summary>The wait before the ring opens, drawn on the tower being held. Without it a
        /// long press is a rule you only find by holding still long enough by accident.</summary>
        /// Sized off the same reference as the ring it is counting down to, so on a phone it draws
        /// outside the finger doing the holding rather than under it.
        public static void DrawProgress(ShapeBatch sb, Layout layout, Vector2 center, float progress) {
            if (progress <= 0f || progress >= 1f) return;

            float r = Layout.Apothem(Reference(layout)) * 1.05f;
            sb.FillArc(center, -MathHelper.PiOver2, -MathHelper.PiOver2 + MathHelper.TwoPi * progress,
                r, 2.5f * RingUnit(layout), TWColor.Sky300 * 0.85f);
        }

        /// <summary>
        /// A fingertip covers something like 45 screen pixels. A hex on a phone is about 13, so a
        /// ring sized off the board opens entirely underneath the finger that opened it and the
        /// player never sees what they are choosing between. Below this the ring stops shrinking
        /// with the board. A cursor hides nothing, so the mouse keeps the hex sized one.
        /// </summary>
        const float TouchHex = 56f;

        static float Reference(Layout layout) =>
            Pointer.Source == PointerSource.Touch ? MathF.Max(layout.Size, TouchHex) : layout.Size;

        /// <summary>How much the ring was grown by, so strokes and glyphs grow with it rather than
        /// staying hairline on a big ring. Exactly 1 under a mouse.</summary>
        static float Ratio(Layout layout) => Reference(layout) / MathF.Max(layout.Size, 0.001f);

        static float RingUnit(Layout layout) => layout.Unit * Ratio(layout);

        static float Inner(Layout layout) => Reference(layout) * 0.85f;
        static float Outer(Layout layout) => Reference(layout) * 2.45f;

        /// <summary>Wedge centers: up, then clockwise. 0 points right in Apos.Shapes.</summary>
        static float Angle(int i) => -MathHelper.PiOver2 + i * (MathHelper.TwoPi / 3f);

        static Vector2 Polar(float angle, float radius) =>
            new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;

        static float Wrap(float angle) {
            angle %= MathHelper.TwoPi;
            return angle < 0f ? angle + MathHelper.TwoPi : angle;
        }
    }
}
