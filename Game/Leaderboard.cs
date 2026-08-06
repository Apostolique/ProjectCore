using System;
using System.Collections.Generic;
using Apos.Input;
using Apos.Shapes;
using Microsoft.Xna.Framework;

namespace GameProject {
    /// <summary>
    /// The run summary and the local best runs, drawn over the board once the last core is gone.
    /// The table is the top ten out of <c>Scores.json</c> with the run just played marked in it,
    /// so the number the top strip was counting lands somewhere the moment it stops moving.
    /// </summary>
    public static class Leaderboard {
        /// <summary>Column labels, measured alongside the cells so a short column stays as wide as
        /// its own header rather than sliding under the one next to it.</summary>
        static readonly string[] Headers = ["", "wave", "score", "kills", ""];

        /// <summary>The date column reads left to right. Every other column is a number and lines
        /// up on its right edge.</summary>
        const int DateColumn = 4;

        public static void Draw(ShapeBatch sb, ShapeFont font, World world, Layout layout,
                                Scores scores, Run? latest, float viewportWidth, float viewportHeight) {
            if (!world.IsOver) {
                Forget();
                return;
            }

            // The whole window dims, not just the board. Unlike the upgrade offer there is nothing
            // still running underneath that is worth keeping legible.
            sb.FillRectangle(Vector2.Zero, new Vector2(viewportWidth, viewportHeight),
                TWColor.Gray900 * 0.82f);

            float unit = layout.Unit;
            float titleSize = MathF.Max(layout.BoardWidth * 0.034f, 15f);
            float rowSize = MathF.Max(layout.BoardWidth * 0.018f, 12f);
            float subSize = rowSize * 1.15f;
            float gap = rowSize * 1.7f;
            float rowHeight = rowSize * 1.8f;

            string title = "The last core is gone";
            string summary = $"wave {world.Wave}    {world.Score} pts    {world.Kills} kills";
            const string footer = "run it again";

            // Build the cells before measuring anything: the column widths come off the widest
            // cell in each column, so the table has to exist first.
            List<string[]> rows = [];
            int mark = -1;
            for (int i = 0; i < scores.Best.Count; i++) {
                Run r = scores.Best[i];
                if (ReferenceEquals(r, latest)) mark = i;
                rows.Add([$"{i + 1}", $"{r.Wave}", $"{r.Score}", $"{r.Kills}", r.Date]);
            }

            Span<float> width = stackalloc float[Headers.Length];
            for (int c = 0; c < Headers.Length; c++) {
                width[c] = font.MeasureString(Headers[c], rowSize).X;
                foreach (string[] r in rows) {
                    width[c] = MathF.Max(width[c], font.MeasureString(r[c], rowSize).X);
                }
            }

            Span<float> offset = stackalloc float[Headers.Length];
            float table = 0f;
            for (int c = 0; c < Headers.Length; c++) {
                offset[c] = table;
                table += width[c] + (c < Headers.Length - 1 ? gap : 0f);
            }

            Vector2 t = font.MeasureString(title, titleSize);
            Vector2 s = font.MeasureString(summary, subSize);
            Vector2 f = font.MeasureString(footer, rowSize);

            // A single row would only repeat the summary line above it, so a first run gets the
            // summary alone and the table waits until there is something to compare against.
            bool ranked = rows.Count > 1;
            float body = ranked ? rowHeight * (rows.Count + 1) + gap : 0f;

            var padding = new Vector2(titleSize * 1.3f, titleSize * 0.9f);
            var panel = new Vector2(
                MathF.Max(MathF.Max(t.X, s.X), MathF.Max(table, f.X)),
                t.Y + gap * 0.6f + s.Y + body + gap + f.Y) + padding * 2f;
            var xy = new Vector2(layout.Center.X - panel.X / 2f, (viewportHeight - panel.Y) / 2f);
            float corner = 16f * unit;

            sb.FillRectangleBlurred(xy + new Vector2(0f, 6f * unit), panel, TWColor.Black * 0.6f, 24f * unit, corner);
            sb.FillRectangle(xy, panel, TWColor.Gray900 * 0.97f, corner);
            sb.BorderRectangle(xy, panel, TWColor.Gray700, 2f * unit, corner);

            float mid = xy.X + panel.X / 2f;
            float y = xy.Y + padding.Y;

            sb.DrawString(font, title, new Vector2(mid - t.X / 2f, y), titleSize, TWColor.Gray100);
            y += t.Y + gap * 0.6f;

            // The run's own numbers go gold when it took the top slot, which is the one result
            // worth reading before the table underneath it.
            sb.DrawString(font, summary, new Vector2(mid - s.X / 2f, y), subSize,
                mark == 0 ? TWColor.Amber300 : TWColor.Gray300);
            y += s.Y;

            if (ranked) {
                y += gap;
                float left = mid - table / 2f;

                for (int c = 0; c < Headers.Length; c++) {
                    if (Headers[c].Length == 0) continue;
                    Cell(sb, font, Headers[c], left, offset[c], width[c], y, c, rowSize, TWColor.Gray600);
                }
                y += rowHeight;

                for (int i = 0; i < rows.Count; i++) {
                    bool mine = i == mark;
                    if (mine) {
                        sb.FillRectangle(
                            new Vector2(left - gap * 0.5f, y - rowSize * 0.32f),
                            new Vector2(table + gap, rowHeight),
                            TWColor.Amber300 * 0.14f, 5f * unit);
                    }

                    Color ink = mine ? TWColor.Amber200 : i == 0 ? TWColor.Gray200 : TWColor.Gray400;
                    for (int c = 0; c < Headers.Length; c++) {
                        Cell(sb, font, rows[i][c], left, offset[c], width[c], y, c, rowSize,
                            c == DateColumn && !mine ? TWColor.Gray600 : ink);
                    }
                    y += rowHeight;
                }
            }

            y += gap;

            // A button rather than the line of text that used to say "press R", since a phone has
            // no R. The bounds are kept for the hit test instead of being worked out again: the
            // panel is sized off measured text, and computing that twice is how a button ends up
            // somewhere other than where it was drawn. Nothing can click it before it has been
            // drawn once, so a frame of lag costs nothing.
            var buttonSize = new Vector2(f.X + rowSize * 2.6f, f.Y + rowSize * 1.1f);
            _again = new Rect(new Vector2(mid - buttonSize.X / 2f, y - rowSize * 0.4f), buttonSize);

            bool lit = Pointer.Source == PointerSource.Mouse && _again.Contains(Pointer.Position);
            sb.FillRectangle(_again.XY, _again.Size, (lit ? TWColor.Gray700 : TWColor.Gray800) * 0.95f, 8f * unit);
            sb.BorderRectangle(_again.XY, _again.Size, TWColor.Gray600, 1.5f * unit, 8f * unit);
            sb.DrawString(font, footer, new Vector2(mid - f.X / 2f, y), rowSize, TWColor.Gray200);
        }

        /// <summary>Whether a click at this point lands on the button. Reads what the last Draw
        /// worked out, and answers false until the panel has been up for a frame.</summary>
        public static bool AgainHit(Vector2 p) => _again.Size != Vector2.Zero && _again.Contains(p);

        /// <summary>Cleared when the panel goes away, so a click on a fresh board can't land on a
        /// button that is no longer on the screen.</summary>
        public static void Forget() => _again = default;

        public readonly struct Rect(Vector2 xy, Vector2 size) {
            public readonly Vector2 XY = xy;
            public readonly Vector2 Size = size;
            public bool Contains(Vector2 p) =>
                p.X >= XY.X && p.X <= XY.X + Size.X && p.Y >= XY.Y && p.Y <= XY.Y + Size.Y;
        }

        static Rect _again;

        static void Cell(ShapeBatch sb, ShapeFont font, string text, float left, float offset,
                         float width, float y, int column, float size, Color color) {
            float x = column == DateColumn
                ? left + offset
                : left + offset + width - font.MeasureString(text, size).X;
            sb.DrawString(font, text, new Vector2(x, y), size, color);
        }
    }
}
