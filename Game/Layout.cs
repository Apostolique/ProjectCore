using System;
using Microsoft.Xna.Framework;

namespace GameProject {
    /// <summary>
    /// Where the hex board sits in the window. Everything comes off the viewport, so the board
    /// keeps its shape at any size. <see cref="Unit"/> is the scale against a reference board and
    /// every stroke width multiplies by it, so lines stay in proportion instead of going hairline
    /// on a big window.
    /// </summary>
    public readonly struct Layout {
        const float ReferenceSize = 1280f;
        const float Margin = 20f;

        /// Room kept clear at the top for the wave strip.
        public const float HudHeight = 68f;

        /// <summary>Apos.Shapes draws a hexagon flat top, so pointy top is a sixth of a turn.</summary>
        public const float HexRotation = MathF.PI / 6f;

        /// <summary>Center to a flat edge, which is what FillHexagon takes as its radius.</summary>
        public static float Apothem(float circumradius) => circumradius * 0.8660254f;

        public readonly Vector2 Origin;
        public readonly float Size;
        public readonly float Unit;
        public readonly int Cols;
        public readonly int Rows;

        Layout(Vector2 origin, float size, int cols, int rows) {
            Origin = origin;
            Size = size;
            Cols = cols;
            Rows = rows;
            Unit = size * cols / ReferenceSize;
        }

        public static Layout Fit(float viewportWidth, float viewportHeight, int cols, int rows) {
            float width = viewportWidth - Margin * 2f;
            float height = viewportHeight - HudHeight - Margin * 2f;

            float size = MathF.Max(MathF.Min(
                width / (Sqrt3 * (cols + 0.5f)),
                height / (1.5f * rows + 0.5f)), 1f);

            float boardWidth = Sqrt3 * size * (cols + 0.5f);
            float boardHeight = size * (1.5f * rows + 0.5f);

            return new Layout(
                new Vector2(
                    (viewportWidth - boardWidth) / 2f,
                    HudHeight + (viewportHeight - HudHeight - boardHeight) / 2f),
                size, cols, rows);
        }

        /// <summary>The same layout moved, so screen shake pushes the board around without
        /// dragging the HUD with it.</summary>
        public Layout Shifted(Vector2 offset) => new Layout(Origin + offset, Size, Cols, Rows);

        /// <summary>
        /// The same board seen through a camera. <see cref="CenterOf"/> is affine in
        /// <see cref="Size"/> over <see cref="Origin"/>, so scaling both is the whole transform,
        /// and <see cref="Pick"/> inverts it for free rather than needing a matrix of its own.
        /// </summary>
        /// <param name="zoom">1 is the fitted board.</param>
        /// <param name="pan">Where the scaled board sits, in screen units.</param>
        public Layout Zoomed(float zoom, Vector2 pan) =>
            new Layout(Origin * zoom + pan, Size * zoom, Cols, Rows);

        public float BoardWidth => Sqrt3 * Size * (Cols + 0.5f);
        public float BoardHeight => Size * (1.5f * Rows + 0.5f);

        /// <summary>
        /// Empty room beside the board, which is the same on both sides because the board is
        /// centered. A window shorter than the board's aspect wants leaves a lot of it, which is
        /// every phone in landscape, and furniture put there is furniture not covering the board.
        /// </summary>
        public float SideRoom => Origin.X;
        public Vector2 Center => Origin + new Vector2(BoardWidth, BoardHeight) / 2f;

        public Vector2 CenterOf(Hex h) => CenterOf(h.Axial);

        /// <summary>Screen position of a point given in fractional hex coordinates.</summary>
        public Vector2 CenterOf(Vector2 qr) =>
            Origin + Hex.ToCartesian(qr) * Size + new Vector2(Sqrt3 * Size * 0.5f, Size);

        /// <summary>The hex under a screen point. Off the board still returns one, so callers
        /// check bounds themselves.</summary>
        public Hex Pick(Vector2 xy) {
            Vector2 local = xy - Origin - new Vector2(Sqrt3 * Size * 0.5f, Size);
            return Hex.Round(
                (Sqrt3 / 3f * local.X - local.Y / 3f) / Size,
                2f / 3f * local.Y / Size);
        }

        const float Sqrt3 = Hex.Sqrt3;
    }
}
