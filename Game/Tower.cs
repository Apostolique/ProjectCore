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
    public class Tower(int id, TowerKind kind, Hex at, Mods mods) {
        /// <summary>
        /// Long enough that a player working the whole board keeps most towers in it. A player has
        /// one pair of hands and the tower cap runs to six, so a window shorter than the time it
        /// takes to get back round to a tower is a window that is never up, and the mechanic the
        /// game is built on stops paying.
        /// </summary>
        public const float OverchargeTime = 5.0f;
        /// <summary>Cooldown ticks this much faster while overcharged.</summary>
        public const float OverchargeRate = 2.0f;
        /// <summary>Hexes a tower has to actually cross for the landing to count. Overcharge is
        /// worth about double fire rate, so with no floor here the strongest play is to jiggle a
        /// tower on its own doorstep forever, which is the opposite of the repositioning it exists
        /// to reward. A settle alone cannot fix that: any sub-second cost loses to a five second
        /// window at double rate.</summary>
        public const int OverchargeReach = 2;
        /// <summary>Seconds a tower spends settling before it fires again, so a reposition costs
        /// something even when it lands somewhere better.</summary>
        public const float LandSettle = 0.25f;
        public const float RetypeTime = 1.0f;
        public const float ShoveStun = 0.55f;

        /// <summary>
        /// Three answers to three defenses, and each one is meant to be useless at the other two.
        /// Shotgun damage sits just under swarm hp so a blast clears a pack, and just under armor
        /// so the same blast ticks for 1 against a walker. Sniper damage sits just over armored hp
        /// so one round is one kill, and its cooldown sits above the shield regen delay so it can
        /// never work a shield down. Burn ignores both, so it is the only thing that reaches a
        /// shielded minion's hp, and it is slow enough to be the wrong call anywhere else.
        /// </summary>
        public static TowerStats Stats(TowerKind kind) => kind switch {
            //                     cooldown min max damage cone burnDps burnTime
            TowerKind.Shotgun      => new(0.90f, 0, 3,  32f, 65f,  0f,  0f),
            TowerKind.Sniper       => new(3.20f, 2, 9, 280f,  0f,  0f,  0f),
            TowerKind.Flamethrower => new(0.50f, 0, 2,   0f,  0f, 10f, 2.5f),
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

        /// <summary>The tuned base, bent by whatever has been picked up over the run. Upgrades apply
        /// to every tower rather than one, so a tower you must never move never exists.</summary>
        public TowerStats Current {
            get {
                TowerStats s = Stats(Kind);
                return s with {
                    Cooldown = s.Cooldown * _mods.CooldownScale,
                    MaxRange = s.MaxRange + _mods.ExtraRange,
                    Damage = s.Damage * _mods.DamageScale,
                    ConeDegrees = s.ConeDegrees > 0f ? s.ConeDegrees + _mods.ConeBonus : 0f,
                    BurnDps = s.BurnDps * _mods.DamageScale,
                    BurnTime = s.BurnTime > 0f ? s.BurnTime + _mods.BurnTimeBonus : 0f,
                };
            }
        }

        /// <summary>Being held is not idle. A tower keeps firing from where it stands until it
        /// actually goes somewhere, so picking one up to think about a move costs nothing and the
        /// only price of moving is the settle on the far end.</summary>
        public bool Idle => Stun > 0f || Retyping > 0f;
        public bool IsOvercharged => Overcharge > 0f;
        public float OverchargeFraction => Math.Clamp(Overcharge / MathF.Max(_mods.OverchargeTime, 0.001f), 0f, 1f);
        public float CooldownFraction => Math.Clamp(1f - Cooldown / MathF.Max(Current.Cooldown, 0.001f), 0f, 1f);
        public float RetypeFraction => Math.Clamp(1f - Retyping / MathF.Max(_mods.RetypeTime, 0.001f), 0f, 1f);
        public Vector2 Axial => At.Axial;

        readonly Mods _mods = mods;

        public void PickUp() => Carried = true;

        /// <summary>Puts it down where it already is, with no settle and no Overcharge, for when
        /// the interaction that was holding it went away rather than finished.</summary>
        public void Release() => Carried = false;

        /// <summary>Landing is what grants Overcharge, whether you placed it there or something
        /// shoved it there. Only a landing that crossed real ground counts.</summary>
        public void Land(Hex where) {
            bool travelled = Hex.Distance(At, where) >= OverchargeReach;
            At = where;
            Carried = false;
            if (travelled) Overcharge = _mods.OverchargeTime;
            Stun = MathF.Max(Stun, _mods.LandSettle);
        }

        /// <summary>A shove always counts, however short it was. The board moved the tower rather
        /// than the player, and a knock that left you worse off than standing still would make the
        /// lane spawning under you a punishment instead of a rearrangement.</summary>
        public void Shove(Hex where) {
            Land(where);
            Overcharge = _mods.OverchargeTime;
            Stun = ShoveStun;
        }

        public void Retype(TowerKind kind) {
            if (kind == Kind) return;
            Kind = kind;
            Retyping = _mods.RetypeTime;
            Cooldown = MathF.Max(Cooldown, Stats(kind).Cooldown * 0.5f);
        }

        public void Update(float dt, World world, EventQueue events) {
            if (Overcharge > 0f) Overcharge = MathF.Max(0f, Overcharge - dt);
            if (Stun > 0f) Stun = MathF.Max(0f, Stun - dt);
            if (Retyping > 0f) Retyping = MathF.Max(0f, Retyping - dt);

            if (Idle) {
                HasTarget = false;
                return;
            }

            if (Cooldown > 0f) {
                Cooldown = MathF.Max(0f, Cooldown - dt * (IsOvercharged ? _mods.OverchargeRate : 1f));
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
                m.AddBurn(Id, At, s.BurnDps, s.BurnTime);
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
