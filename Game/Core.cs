using System;
using Microsoft.Xna.Framework;

namespace GameProject {
    /// <summary>
    /// What the lanes run to. There are several, each with its own health, so a tower parked at
    /// one is a tower not covering the others. Losing one is a beat you watch rather than a
    /// counter going from 3 to 2.
    /// </summary>
    public class Core(int id, Hex at, float maxHp) {
        public readonly int Id = id;
        public readonly Hex At = at;

        public float MaxHp = maxHp;
        public float Hp = maxHp;
        public bool Alive => Hp > 0f;
        public float Fraction => Math.Clamp(Hp / MaxHp, 0f, 1f);
        public Vector2 Axial => new Vector2(At.Q, At.R);

        /// <summary>Repairs a core that is still standing. A dead one stays dead, or losing the
        /// last two would be something an upgrade could undo.</summary>
        public void Heal(float amount) {
            if (Alive) Hp = Math.Min(MaxHp, Hp + amount);
        }

        public void Reinforce(float amount) {
            MaxHp += amount;
            if (Alive) Hp += amount;
        }

        /// <summary>Returns true when this hit is the one that killed it.</summary>
        public bool Damage(float amount) {
            if (!Alive) return false;
            Hp -= amount;
            if (Hp > 0f) return false;
            Hp = 0f;
            return true;
        }
    }
}
