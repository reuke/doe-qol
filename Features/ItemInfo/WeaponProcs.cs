using System;
using System.Collections.Generic;
using Il2Cpp;
using DoeQol.Content;

namespace DoeQol.Features.ItemInfo
{
    // Nominal probabilities of the native source checks, not target stun/HP guarantees.
    // This code never calls CheckProbability, TryLoadPerks or the game's RNG.
    internal sealed class WeaponProcs
    {
        private readonly HashSet<int> _perks;
        private readonly float _fortuneBase;
        public readonly int Type, Element;
        public readonly float Base, PerkBonus, ElementBonus;
        public bool Projectile => Type == (int)Prop.Type.Bow || Type == (int)Prop.Type.Crossbow;
        public bool Dagger => Type == (int)Prop.Type.Dagger;
        public bool Hammer => Type == (int)Prop.Type.Hammer;
        public bool Flail => Type == (int)Prop.Type.Flail;
        public float Critical => Roll(11);
        public float ElementCheck => WithBonus(Element >= 0 ? Base : 0, ElementBonus);
        public float Vampire => Roll(Flail ? 150 : Dagger ? 71 : Type == (int)Prop.Type.Longsword ? 111 : 40);
        public float FlailSlowWithoutHeal => Roll(151);
        public float Poison => (Element == 2 ? ElementCheck : 0) +
            (1 - (Element == 2 ? ElementCheck : 0)) * (1 - Vampire) * Roll(72);
        public bool PoisonConditional => Dagger && Vampire > 0 && Roll(72) > 0;

        // ApplyEnemyPerks selects one family, then either elite/legendary or elemental.
        // Multiple family perks, or Elite + Elemental, cannot all multiply one hit.
        public int DamageFactors => (_perks.Contains(10) ? 1 : 0) +
            (_perks.Contains(20) || _perks.Contains(21) || _perks.Contains(22) || _perks.Contains(23) ? 1 : 0) +
            (_perks.Contains(24) || _perks.Contains(25) ? 1 : 0);
        public bool ExclusiveDamageConditions
        {
            get
            {
                int families = 0;
                for (int id = 20; id <= 23; id++) if (_perks.Contains(id)) families++;
                return families > 1 || _perks.Contains(24) && _perks.Contains(25);
            }
        }

        public WeaponProcs(int type, int element, int tier, HashSet<int> perks, float perkBonus, float elementBonus)
        {
            Type = type; Element = element; _perks = perks;
            Base = tier >= 0 && tier <= 6 ? (20 + 2 * tier) / 100f : 0;
            _fortuneBase = tier >= 0 && tier <= 6 ? (10 + tier) / 100f : 0;
            PerkBonus = float.IsFinite(perkBonus) ? Math.Clamp(perkBonus, 0, 1) : 0;
            ElementBonus = float.IsFinite(elementBonus) ? Math.Clamp(elementBonus, 0, 1) : 0;
        }

        private static float WithBonus(float chance, float bonus) => chance > 0 ? Math.Clamp(chance + bonus, 0, 1) : 0;
        private float Roll(int id) => WithBonus(_perks.Contains(id) ? Base : 0, PerkBonus);
        public float ElementChance => Projectile ? (1 - Critical) * ElementCheck :
            Dagger && Element == 2 ? Poison : ElementCheck;

        public float Chance(int id) => id switch
        {
            11 => Critical,
            40 or 71 or 111 or 150 => Vampire,
            151 => (1 - Vampire) * FlailSlowWithoutHeal,
            72 => Poison,
            81 or 90 when Projectile => (1 - Critical) * (1 - ElementCheck) * Roll(id),
            141 => WithBonus(_perks.Contains(141) ? _fortuneBase : 0, PerkBonus),
            _ => Roll(id)
        };

        public float PoisonWithoutSkip => (Element == 2 ? ElementCheck : 0) +
            (1 - (Element == 2 ? ElementCheck : 0)) * Roll(72);

        public float Area(bool slowInitiallyAdmitted)
        {
            int explosion = Hammer ? 62 : Type == (int)Prop.Type.Axe ? 52 : 132;
            float chance = Roll(explosion) * (Hammer && slowInitiallyAdmitted ? 1 - Roll(61) : 1);
            float fire = Element == 0 ? ElementCheck : 0;
            return fire + (1 - fire) * chance;
        }

        public string Explain(int id)
        {
            if (Flail && (id == 150 || id == 151) && Vampire > 0 && FlailSlowWithoutHeal > 0)
                return TextCatalog.Format("info.flailOrder", PerkValues.Percent(Vampire),
                    PerkValues.Percent(Chance(151)), PerkValues.Percent(FlailSlowWithoutHeal));
            if (Projectile && (id == 11 || id == 81 || id == 90 || id == -1))
                return TextCatalog.Format("info.projectileOrder", PerkValues.Percent(Critical),
                    PerkValues.Percent(ElementChance));
            if (Dagger && (id == 72 || (id == -1 && Element == 2)) && Roll(72) > 0 && (Element >= 0 || Vampire > 0))
                return TextCatalog.Format("info.poisonOrder", PerkValues.Percent(Element == 2 ? ElementCheck : 0),
                    PerkValues.Percent(Roll(72)), PerkValues.Percent(Vampire), PerkValues.Percent(Poison),
                    PerkValues.Percent(PoisonWithoutSkip)) +
                    (Element == 0 || Element == 1 ? "\n" + TextCatalog.Ui("info.mixedPoison") : "") +
                    (Element == 1 ? "\n" + TextCatalog.Ui("info.icePoisonStun") : "") +
                    (Element == 2 && _perks.Contains(72) ? "\n" + TextCatalog.Ui("info.conduitSources") : "");
            if (Hammer && (id == 61 || id == 62 || (id == -1 && Element == 0)))
            {
                string text = _perks.Contains(62) && _perks.Contains(61) ?
                    TextCatalog.Format("info.hammerOrder", PerkValues.Percent(Area(true)), PerkValues.Percent(Area(false))) : "";
                if (Element == 0 && _perks.Contains(62))
                    text += (text.Length == 0 ? "" : "\n") + TextCatalog.Ui("info.conduitSources");
                return text;
            }
            if ((Type == (int)Prop.Type.Axe || Type == (int)Prop.Type.Spear) && Element == 0 &&
                (id == -1 || id == 52 || id == 132) &&
                _perks.Contains(Type == (int)Prop.Type.Axe ? 52 : 132))
                return TextCatalog.Format("info.fireOrder", PerkValues.Percent(Area(false))) +
                    "\n" + TextCatalog.Ui("info.conduitSources");
            return "";
        }
    }
}
