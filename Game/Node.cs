using System;
using Microsoft.Xna.Framework;

namespace GameProject {
    /// <summary>
    /// A charge node. It appears out where the lanes are not, lives about ten seconds, and pays
    /// only while a tower is standing on it. That is long enough to be worth the trip and short
    /// enough that you cannot wait for a safe moment, so the whole thing is a window rather than
    /// an errand.
    /// </summary>
    public class Node(Hex at, float life, float yield) {
        public const float Life = 11f;
        /// <summary>Charge per second while a tower holds it.</summary>
        public const float BaseYield = 7f;
        /// <summary>Extra yield per hex of distance from the nearest core, so the gamble of going
        /// further out is the one that pays.</summary>
        public const float YieldPerHex = 0.16f;

        public readonly Hex At = at;
        public readonly float MaxLife = life;
        public readonly float Yield = yield;

        public float Remaining = life;
        public float Mined;
        /// <summary>The tower currently on it, for the view. Null when nobody is.</summary>
        public Tower? Holder;

        public bool Expired => Remaining <= 0f;
        public float Fraction => Math.Clamp(Remaining / MaxLife, 0f, 1f);
        public Vector2 Axial => At.Axial;
    }
}
