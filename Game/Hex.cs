using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace GameProject {
    /// <summary>
    /// Axial hex coordinate for a pointy top grid. <see cref="Q"/> runs east and <see cref="R"/>
    /// runs south east, so all six neighbours sit one step away and <see cref="Distance"/> is a
    /// real metric. Conversions follow Red Blob Games.
    /// </summary>
    public readonly record struct Hex(int Q, int R) {
        public int S => -Q - R;

        /// <summary>Clockwise from east, matching how the grid draws.</summary>
        public static readonly Hex[] Directions = [
            new Hex(1, 0),   // East
            new Hex(0, 1),   // South east
            new Hex(-1, 1),  // South west
            new Hex(-1, 0),  // West
            new Hex(0, -1),  // North west
            new Hex(1, -1),  // North east
        ];

        public static Hex operator +(Hex a, Hex b) => new Hex(a.Q + b.Q, a.R + b.R);
        public static Hex operator -(Hex a, Hex b) => new Hex(a.Q - b.Q, a.R - b.R);
        public static Hex operator *(Hex a, int k) => new Hex(a.Q * k, a.R * k);

        public Hex Neighbor(int direction) => this + Directions[((direction % 6) + 6) % 6];

        public static int Distance(Hex a, Hex b) {
            int dq = a.Q - b.Q;
            int dr = a.R - b.R;
            return (Math.Abs(dq) + Math.Abs(dq + dr) + Math.Abs(dr)) / 2;
        }

        /// <summary>The same metric over fractional coordinates, for things between hexes.</summary>
        public static float Distance(Vector2 a, Vector2 b) {
            float dq = a.X - b.X;
            float dr = a.Y - b.Y;
            return (MathF.Abs(dq) + MathF.Abs(dq + dr) + MathF.Abs(dr)) / 2f;
        }

        public static float Distance(Hex a, Vector2 b) => Distance(a.Axial, b);

        public int Length => (Math.Abs(Q) + Math.Abs(Q + R) + Math.Abs(R)) / 2;

        public Vector2 Axial => new Vector2(Q, R);

        public const float Sqrt3 = 1.7320508f;

        /// <summary>Axial to a square space, for a hex of circumradius 1. Angles and screen
        /// positions come off this, since axial space is sheared and its angles lie.</summary>
        public static Vector2 ToCartesian(Vector2 qr) => new Vector2(Sqrt3 * (qr.X + qr.Y * 0.5f), 1.5f * qr.Y);

        /// <summary>Every hex within <paramref name="radius"/> steps, including this one.</summary>
        public IEnumerable<Hex> Within(int radius) {
            for (int dq = -radius; dq <= radius; dq++) {
                int lo = Math.Max(-radius, -dq - radius);
                int hi = Math.Min(radius, -dq + radius);
                for (int dr = lo; dr <= hi; dr++) {
                    yield return new Hex(Q + dq, R + dr);
                }
            }
        }

        /// <summary>The ring of hexes exactly <paramref name="radius"/> steps out.</summary>
        public IEnumerable<Hex> Ring(int radius) {
            if (radius <= 0) {
                yield return this;
                yield break;
            }

            Hex h = this + Directions[4] * radius;
            for (int d = 0; d < 6; d++) {
                for (int i = 0; i < radius; i++) {
                    yield return h;
                    h += Directions[d];
                }
            }
        }

        // Odd rows shift right. Rows are never negative here, so the truncating division that
        // odd-r gets wrong below zero never comes up.
        public int Col => Q + (R - (R & 1)) / 2;
        public int Row => R;

        public static Hex FromOffset(int col, int row) => new Hex(col - (row - (row & 1)) / 2, row);

        /// <summary>Rounds fractional cube coordinates to the hex they land in.</summary>
        public static Hex Round(float q, float r) {
            float s = -q - r;
            int rq = (int)MathF.Round(q);
            int rr = (int)MathF.Round(r);
            int rs = (int)MathF.Round(s);

            float dq = MathF.Abs(rq - q);
            float dr = MathF.Abs(rr - r);
            float ds = MathF.Abs(rs - s);

            // Drop whichever axis moved furthest and rebuild it from the other two, so the
            // three always sum back to zero.
            if (dq > dr && dq > ds) {
                rq = -rr - rs;
            } else if (dr > ds) {
                rr = -rq - rs;
            }

            return new Hex(rq, rr);
        }

        public static Vector2 Lerp(Hex a, Hex b, float t) =>
            new Vector2(a.Q + (b.Q - a.Q) * t, a.R + (b.R - a.R) * t);

        /// <summary>The hexes a straight line from here to <paramref name="target"/> passes through.</summary>
        public IEnumerable<Hex> LineTo(Hex target) {
            int n = Distance(this, target);
            if (n == 0) {
                yield return this;
                yield break;
            }

            // Nudged off the exact center so a line running along an edge picks a side instead
            // of flickering between the two hexes sharing it.
            for (int i = 0; i <= n; i++) {
                Vector2 p = Lerp(this, target, (float)i / n);
                yield return Round(p.X + 1e-4f, p.Y + 2e-4f);
            }
        }
    }
}
