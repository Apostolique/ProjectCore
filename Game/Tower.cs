using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace GameProject {
    public enum TowerKind { Shotgun, Sniper, Flamethrower }

    public readonly record struct TowerStats(
        float Cooldown,
        int MinRange,
        int MaxRange,
        float Damage,
        float ConeDegrees,
        float BurnDps,
        float BurnTime);

    /// <summary>
    /// A tower is a unit, not a building. It stops firing the moment it is picked up and lands
    /// with <see cref="Overcharge"/>, so standing still is the weak state and the game is a
    /// rotation of repositioning rather than a build order.
    /// </summary>
    public class Tower(int id, TowerKind kind, Hex at) {
        public const float OverchargeTime = 3.0f;
        /// <summary>Cooldown ticks this much faster while overcharged.</summary>
        public const float OverchargeRate = 2.0f;
        public const float RetypeTime = 1.0f;
        public const float ShoveStun = 0.55f;

        public static TowerStats Stats(TowerKind kind) => kind switch {
            //                    cooldown min max damage cone burnDps burnTime
            TowerKind.Shotgun     => new(1.15f, 0, 3, 8f,   46f, 0f,  0f),
            TowerKind.Sniper      => new(4.20f, 2, 9, 340f,  0f, 0f,  0f),
            TowerKind.Flamethrower => new(0.55f, 0, 2, 0f,   0f, 17f, 3f),
            _ => new(1f, 0, 1, 1f, 0f, 0f, 0f),
        };

        /// <summary>Stable across moves and retypes, so an upgrade binds to the slot and a tower
        /// you must never move to keep a bonus never exists.</summary>
        public readonly int Id = id;
        public TowerKind Kind = kind;
        public Hex At = at;

        public bool Carried;
        public float Cooldown;
        public float Overcharge;
        public float Retyping;
        public float Stun;

        /// <summary>Where it last aimed, in axial coordinates, for the view to point it.</summary>
        public Vector2 Aim;
        public bool HasTarget;

        public TowerStats Current => Stats(Kind);
        public bool Idle => Carried || Stun > 0f || Retyping > 0f;
        public bool IsOvercharged => Overcharge > 0f;
        public float OverchargeFraction => Math.Clamp(Overcharge / OverchargeTime, 0f, 1f);
        public float CooldownFraction => Math.Clamp(1f - Cooldown / MathF.Max(Current.Cooldown, 0.001f), 0f, 1f);
        public float RetypeFraction => Math.Clamp(1f - Retyping / RetypeTime, 0f, 1f);
        public Vector2 Axial => At.Axial;

        public void PickUp() {
            Carried = true;
            HasTarget = false;
        }

        /// <summary>Landing is what grants Overcharge, whether you placed it there or something
        /// shoved it there.</summary>
        public void Land(Hex where) {
            At = where;
            Carried = false;
            Overcharge = OverchargeTime;
        }

        public void Shove(Hex where) {
            Land(where);
            Stun = ShoveStun;
        }

        public void Retype(TowerKind kind) {
            if (kind == Kind) return;
            Kind = kind;
            Retyping = RetypeTime;
            Cooldown = MathF.Max(Cooldown, Stats(kind).Cooldown * 0.5f);
        }

        public void Update(float dt, World world, EventQueue events) {
            if (Overcharge > 0f) Overcharge = MathF.Max(0f, Overcharge - dt);
            if (Stun > 0f) Stun = MathF.Max(0f, Stun - dt);
            if (Retyping > 0f) Retyping = MathF.Max(0f, Retyping - dt);

            // A carried tower does not charge, so moving costs the shot you had coming. Overcharge
            // is what pays that back on landing.
            if (Idle) {
                HasTarget = false;
                return;
            }

            if (Cooldown > 0f) {
                Cooldown = MathF.Max(0f, Cooldown - dt * (IsOvercharged ? OverchargeRate : 1f));
            }

            if (Cooldown > 0f) return;

            switch (Kind) {
                case TowerKind.Shotgun: FireShotgun(world, events); break;
                case TowerKind.Sniper: FireSniper(world, events); break;
                case TowerKind.Flamethrower: FireFlamethrower(world, events); break;
            }
        }

        void FireShotgun(World world, EventQueue events) {
            TowerStats s = Current;
            Minion? focus = Furthest(world, s);
            if (focus == null) {
                HasTarget = false;
                return;
            }

            Aim = focus.At;
            HasTarget = true;
            Cooldown = s.Cooldown;

            Vector2 origin = Hex.ToCartesian(Axial);
            Vector2 dir = Direction(origin, focus.At);
            float cosHalf = MathF.Cos(MathHelper.ToRadians(s.ConeDegrees) * 0.5f);

            events.Add(new SimEvent(SimEventKind.Shot, Axial, s.Damage, Id: Id, To: focus.At));

            // Everything in the cone takes the hit, which is what makes it the answer to a pack
            // and a waste of a trigger pull on one armored walker.
            foreach (Minion m in world.Minions()) {
                if (!InRange(m, s)) continue;
                Vector2 to = Hex.ToCartesian(m.At) - origin;
                if (to.LengthSquared() > 1e-6f && Vector2.Dot(Vector2.Normalize(to), dir) < cosHalf) continue;
                Hit(m, s.Damage, DamageKind.Direct, events);
            }
        }

        void FireSniper(World world, EventQueue events) {
            TowerStats s = Current;
            Minion? target = null;
            foreach (Minion m in world.Minions()) {
                if (!InRange(m, s)) continue;
                if (target == null || m.MaxHp > target.MaxHp
                    || (m.MaxHp == target.MaxHp && m.Progress > target.Progress)) {
                    target = m;
                }
            }

            if (target == null) {
                HasTarget = false;
                return;
            }

            Aim = target.At;
            HasTarget = true;
            Cooldown = s.Cooldown;
            events.Add(new SimEvent(SimEventKind.Shot, Axial, s.Damage, Id: Id, To: target.At));
            Hit(target, s.Damage, DamageKind.Direct, events);
        }

        void FireFlamethrower(World world, EventQueue events) {
            TowerStats s = Current;
            bool any = false;
            foreach (Minion m in world.Minions()) {
                if (!InRange(m, s)) continue;
                m.AddBurn(Id, s.BurnDps, s.BurnTime);
                any = true;
            }

            Cooldown = s.Cooldown;
            HasTarget = any;
            if (any) events.Add(new SimEvent(SimEventKind.Shot, Axial, s.BurnDps, Id: Id, To: Axial));
        }

        void Hit(Minion m, float damage, DamageKind kind, EventQueue events) {
            float before = m.Hp + m.Shield;
            HitQuality q = m.TakeDamage(damage, kind);
            float dealt = before - (m.Hp + m.Shield);
            events.Add(new SimEvent(SimEventKind.Hit, m.At, dealt, q, Id));
        }

        Minion? Furthest(World world, TowerStats s) {
            Minion? best = null;
            foreach (Minion m in world.Minions()) {
                if (!InRange(m, s)) continue;
                if (best == null || m.Progress > best.Progress) best = m;
            }
            return best;
        }

        bool InRange(Minion m, TowerStats s) {
            if (m.Dead) return false;
            float d = Hex.Distance(At, m.At);
            return d >= s.MinRange && d <= s.MaxRange + 0.5f;
        }

        static Vector2 Direction(Vector2 origin, Vector2 targetAxial) {
            Vector2 d = Hex.ToCartesian(targetAxial) - origin;
            return d.LengthSquared() > 1e-6f ? Vector2.Normalize(d) : new Vector2(1f, 0f);
        }
    }
}
