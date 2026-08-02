using System;
using System.Collections.Generic;
using System.Linq;

namespace GameProject {
    public enum UpgradeId {
        OverchargeLonger,
        OverchargeStronger,
        ShorterSettle,
        FasterRetype,
        LongerTelegraph,
        RicherNodes,
        LongerNodes,
        ExtraTower,
        WiderCone,
        LongerReach,
        FasterGuns,
        HarderHits,
        LongerBurn,
        RepairCores,
        ToughCores,
    }

    public readonly record struct Upgrade(UpgradeId Id, string Name, string Text, int Cost, bool Repeatable);

    /// <summary>
    /// Everything an upgrade can bend. Towers read this rather than their own constants, so a pick
    /// applies to the whole board at once and never to one tower, which is what stops "the tower
    /// you must not move" from existing.
    /// </summary>
    public class Mods {
        public float OverchargeTime = Tower.OverchargeTime;
        public float OverchargeRate = Tower.OverchargeRate;
        public float LandSettle = Tower.LandSettle;
        public float RetypeTime = Tower.RetypeTime;
        public float TelegraphTime = Lane.TelegraphTime;

        public float NodeYield = 1f;
        public float NodeLife = 1f;

        public int ExtraTowers;
        public int ExtraRange;
        public float ConeBonus;
        public float CooldownScale = 1f;
        public float DamageScale = 1f;
        public float BurnTimeBonus;
    }

    /// <summary>
    /// Three picks offered after each wave, paid for in Charge. They are modifiers on verbs the
    /// game already has, so they compound with how you play rather than just adding a number.
    /// </summary>
    public static class Upgrades {
        public const int OfferSize = 3;

        public static readonly Upgrade[] All = [
            new(UpgradeId.OverchargeLonger,   "Afterburn",    "Overcharge lasts 2s longer",           60,  true),
            new(UpgradeId.OverchargeStronger, "Hot Landing",  "Overcharge fires 25% faster still",    90,  true),
            new(UpgradeId.ShorterSettle,      "Quick Feet",   "Towers settle 40% faster on landing",  55,  true),
            new(UpgradeId.FasterRetype,       "Hot Swap",     "Retyping takes 30% less time",         50,  true),
            new(UpgradeId.LongerTelegraph,    "Foresight",    "Lanes telegraph 1.5s longer",          45,  true),
            new(UpgradeId.RicherNodes,        "Deep Vein",    "Nodes pay 40% more",                   55,  true),
            new(UpgradeId.LongerNodes,        "Slow Burn",    "Nodes last 40% longer",                50,  true),
            new(UpgradeId.WiderCone,          "Choke",        "Shotgun cone opens 12 degrees",        60,  true),
            new(UpgradeId.LongerReach,        "Long Barrel",  "Every tower reaches 1 hex further",   110,  true),
            new(UpgradeId.FasterGuns,         "Trigger Work", "All cooldowns 12% shorter",            85,  true),
            new(UpgradeId.HarderHits,         "Heavy Rounds", "All damage up 15%",                    85,  true),
            new(UpgradeId.LongerBurn,         "Slow Cook",    "Burn lasts 1s longer",                 60,  true),
            new(UpgradeId.RepairCores,        "Patch",        "Every core recovers 35 health",        45,  true),
            new(UpgradeId.ToughCores,         "Bulwark",      "Cores hold 30 more health",            80,  true),
            new(UpgradeId.ExtraTower,         "New Slot",     "One more tower",                      200,  true),
        ];

        public static Upgrade Get(UpgradeId id) => All.First(u => u.Id == id);

        /// <summary>Three distinct picks. Anything you cannot afford still shows, so the expensive
        /// ones read as something to save for rather than something that does not exist.</summary>
        public static List<Upgrade> Offer(Random rng) =>
            All.OrderBy(_ => rng.Next()).Take(OfferSize).ToList();

        public static void Apply(UpgradeId id, Mods m, World world) {
            switch (id) {
                case UpgradeId.OverchargeLonger: m.OverchargeTime += 2f; break;
                case UpgradeId.OverchargeStronger: m.OverchargeRate += 0.25f; break;
                case UpgradeId.ShorterSettle: m.LandSettle *= 0.6f; break;
                case UpgradeId.FasterRetype: m.RetypeTime *= 0.7f; break;
                case UpgradeId.LongerTelegraph: m.TelegraphTime += 1.5f; break;
                case UpgradeId.RicherNodes: m.NodeYield *= 1.4f; break;
                case UpgradeId.LongerNodes: m.NodeLife *= 1.4f; break;
                case UpgradeId.WiderCone: m.ConeBonus += 12f; break;
                case UpgradeId.LongerReach: m.ExtraRange += 1; break;
                case UpgradeId.FasterGuns: m.CooldownScale *= 0.88f; break;
                case UpgradeId.HarderHits: m.DamageScale *= 1.15f; break;
                case UpgradeId.LongerBurn: m.BurnTimeBonus += 1f; break;
                case UpgradeId.ExtraTower: m.ExtraTowers += 1; break;
                case UpgradeId.RepairCores:
                    foreach (Core c in world.Cores) {
                        if (c.Alive) c.Heal(35f);
                    }
                    break;
                case UpgradeId.ToughCores:
                    foreach (Core c in world.Cores) c.Reinforce(30f);
                    break;
            }
        }
    }
}
