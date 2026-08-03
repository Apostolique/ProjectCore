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
        /// <summary>Quiet seconds before a shield starts coming back. Sits between the shotgun's
        /// cooldown and the sniper's on purpose: sustained fire suppresses a shield, one huge round
        /// every few seconds never does, so the sniper is the wrong tool by the clock as well as by
        /// the hit rule.</summary>
        public const float ShieldRegenDelay = 1.4f;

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

            // Each kind is a defense rather than a pile of hit points, so the numbers are set by
            // the tower that answers it. Swarm hp sits just under one shotgun blast. Armor sits
            // just over shotgun damage, so pellets tick for the 1 floor and only the sniper's one
            // huge round clears it. A shielded minion is almost all shield and barely any hp,
            // which is what lets burn delete it while direct damage grinds.
            (MaxHp, MaxShield, Armor, Speed, Radius, Damage, Bounty) = kind switch {
                //                       hp  shield armor speed radius leak bounty
                MinionKind.Swarm    => (  24f,   0f,  0f, 1.90f, 0.26f,  2f,  1),
                MinionKind.Armored  => ( 210f,   0f, 34f, 0.80f, 0.42f,  9f,  4),
                MinionKind.Shielded => (  18f, 420f,  0f, 1.25f, 0.36f,  7f,  4),
                MinionKind.Boss     => (1250f,   0f, 40f, 0.45f, 0.70f, 30f, 40),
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

        /// <summary>Keyed by the tile the fire came from rather than by the tower, so a
        /// flamethrower left alone refreshes one stack forever and one walked down the lane adds
        /// another for every new tile it fires from. Shuffling between two tiles settles at two
        /// stacks on its own, which is why there is no minimum-distance rule here.</summary>
        public void AddBurn(int towerId, Hex from, float dps, float duration) {
            for (int i = 0; i < _burns.Count; i++) {
                if (_burns[i].TowerId == towerId && _burns[i].From == from) {
                    _burns[i] = new Burn(towerId, from, dps, duration);
                    return;
                }
            }
            _burns.Add(new Burn(towerId, from, dps, duration));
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
        /// <summary>Fraction of the pool per second, so a shield left alone is back inside two.</summary>
        const float ShieldRegenPerSecond = 0.45f;

        struct Burn(int towerId, Hex from, float dps, float remaining) {
            public readonly int TowerId = towerId;
            public readonly Hex From = from;
            public readonly float Dps = dps;
            public float Remaining = remaining;
        }
    }
}
