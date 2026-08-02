using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace GameProject {
    public enum MinionKind { Swarm, Armored, Shielded, Boss }

    public enum DamageKind { Direct, Burn }

    /// <summary>
    /// Walks a <see cref="Lane"/> from its spawn to its core. Each kind carries a different
    /// defense rather than a different pile of hit points, so which tower answers it is something
    /// you read off the wave instead of a table in a tooltip.
    /// </summary>
    public class Minion {
        /// <summary>Damage below this fraction of the raw hit reads as the wrong tool.</summary>
        const float WeakRatio = 0.35f;
        /// <summary>Getting this much of a hit through a defended target reads as the right one.</summary>
        const float GoodRatio = 0.85f;
        const float ShieldRegenDelay = 2.5f;

        public readonly MinionKind Kind;
        public readonly float MaxHp;
        public readonly float MaxShield;
        public readonly float Armor;
        public readonly float Speed;
        public readonly float Radius;
        /// <summary>What a leak costs the core this lane runs to.</summary>
        public readonly float Damage;
        public readonly int Bounty;

        public float Hp;
        public float Shield;
        /// <summary>How far along the lane, in hexes. Real distance, so "furthest along" means it.</summary>
        public float Progress;
        public Vector2 At;
        public Lane Lane;
        public bool Dead;
        public bool Leaked;

        float _shieldQuiet;
        float _burnTick;
        readonly List<Burn> _burns = [];

        public Minion(MinionKind kind, Lane lane, float scale) {
            Kind = kind;
            Lane = lane;

            (MaxHp, MaxShield, Armor, Speed, Radius, Damage, Bounty) = kind switch {
                MinionKind.Swarm    => (14f,    0f,  0f, 2.30f, 0.26f,  4f,  1),
                MinionKind.Armored  => (130f,   0f,  9f, 0.85f, 0.42f, 10f,  3),
                MinionKind.Shielded => (55f,   85f,  0f, 1.35f, 0.36f,  8f,  3),
                MinionKind.Boss     => (2600f, 320f, 12f, 0.45f, 0.70f, 40f, 40),
                _ => (10f, 0f, 0f, 1f, 0.3f, 1f, 1),
            };

            // Only the pools scale with the wave. Armor stays flat so the counter it teaches keeps
            // meaning the same thing on wave 30 as it did on wave 3.
            MaxHp *= scale;
            MaxShield *= scale;
            Hp = MaxHp;
            Shield = MaxShield;
            At = lane.PositionAt(0f);
        }

        public bool IsBurning => _burns.Count > 0;
        public int BurnStacks => _burns.Count;
        public float ShieldFraction => MaxShield <= 0f ? 0f : Shield / MaxShield;
        public float HpFraction => Hp / MaxHp;

        /// <summary>
        /// Applies a hit and reports how well it landed. Burn ignores both armor and shields,
        /// which is the whole reason the flamethrower answers the shielded ones.
        /// </summary>
        public HitQuality TakeDamage(float amount, DamageKind kind) {
            if (Dead || amount <= 0f) return HitQuality.Normal;

            float dealt;
            if (kind == DamageKind.Burn) {
                dealt = amount;
                Hp -= dealt;
            } else {
                _shieldQuiet = 0f;
                if (Shield > 0f) {
                    // A shield eats the whole hit no matter how big, so chipping it with one
                    // enormous sniper round is the wrong answer by construction.
                    dealt = MathF.Min(Shield, amount);
                    Shield -= dealt;
                    return Quality(dealt, amount);
                }
                dealt = MathF.Max(1f, amount - Armor);
                Hp -= dealt;
            }

            if (Hp <= 0f) Dead = true;
            return Quality(dealt, amount);
        }

        HitQuality Quality(float dealt, float raw) {
            float ratio = dealt / raw;
            if (ratio <= WeakRatio) return HitQuality.Weak;
            bool defended = Armor > 0f || MaxShield > 0f;
            return defended && ratio >= GoodRatio ? HitQuality.Good : HitQuality.Normal;
        }

        /// <summary>Refreshes this tower's burn rather than stacking a second one from the same
        /// tower, so more flamethrowers beats one flamethrower firing more.</summary>
        public void AddBurn(int towerId, float dps, float duration) {
            for (int i = 0; i < _burns.Count; i++) {
                if (_burns[i].TowerId == towerId) {
                    _burns[i] = new Burn(towerId, dps, duration);
                    return;
                }
            }
            _burns.Add(new Burn(towerId, dps, duration));
        }

        public void Update(float dt, EventQueue events) {
            if (Dead) return;

            Progress += Speed * dt;
            if (Progress >= Lane.Length - 1f) {
                Progress = Lane.Length - 1f;
                Leaked = true;
            }
            At = Lane.PositionAt(Progress);

            for (int i = _burns.Count - 1; i >= 0; i--) {
                Burn b = _burns[i];
                b.Remaining -= dt;
                if (b.Remaining <= 0f) _burns.RemoveAt(i);
                else _burns[i] = b;
            }

            if (_burns.Count > 0) {
                _burnTick += dt;
                while (_burnTick >= BurnInterval) {
                    _burnTick -= BurnInterval;
                    float total = 0f;
                    foreach (Burn b in _burns) total += b.Dps * BurnInterval;
                    HitQuality q = TakeDamage(total, DamageKind.Burn);
                    events.Add(new SimEvent(SimEventKind.Hit, At, total, q));
                    if (Dead) return;
                }
            } else {
                _burnTick = 0f;
            }

            if (MaxShield > 0f && Shield < MaxShield) {
                _shieldQuiet += dt;
                if (_shieldQuiet >= ShieldRegenDelay) {
                    Shield = MathF.Min(MaxShield, Shield + MaxShield * ShieldRegenPerSecond * dt);
                }
            }
        }

        const float BurnInterval = 0.5f;
        const float ShieldRegenPerSecond = 0.28f;

        struct Burn(int towerId, float dps, float remaining) {
            public readonly int TowerId = towerId;
            public readonly float Dps = dps;
            public float Remaining = remaining;
        }
    }
}
