using System;
using System.Globalization;
using DoeQol.Content;
using Il2Cpp;

namespace DoeQol.Features.ItemInfo
{
    internal static class PerkValues
    {
        // Keep the native description's units (EquippableModule .cctor/GetDisplayValue),
        // but retain fractions instead of rounding them up to whole percentage points.
        // Native HP percentages use a fixed 12 HP base; the exact line also gives raw HP.
        public static string RingDisplay(int id, float value) => id switch
        {
            10 or 14 or 94 or 96 => Number(value),
            30 or 71 => Number(value / 12 * 100) + "%",
            35 or 54 => TextCatalog.Format("perk.seconds", Number(value)),
            _ => Number(value * 100) + "%"
        };

        public static string ElementalEffect(int element, int tier, int weaponType)
        {
            if (element < 0 || element > 2) return null;
            string chance = tier >= 0 && tier <= 6 ? TextCatalog.Format("element.chance", 20 + 2 * tier) :
                TextCatalog.Ui("element.chanceUnavailable");
            string effect = TextCatalog.Ui(element == 2 && weaponType == (int)Prop.Type.Crossbow ?
                "element.poisonBolts" : "element.effect." + element.ToString(CultureInfo.InvariantCulture));
            string context = weaponType switch
            {
                (int)Prop.Type.Bow or (int)Prop.Type.Crossbow => TextCatalog.Ui("element.priority"),
                // A staff's spell does not use the physical weapon's elemental check.
                (int)Prop.Type.Staff or (int)Prop.Type.KineticStaff or (int)Prop.Type.SoulStaff => TextCatalog.Ui("element.staff"),
                _ => TextCatalog.Ui("element.physical")
            };
            if (element == 1 && weaponType == (int)Prop.Type.Shield)
                context += "\n" + TextCatalog.Ui("element.shieldIce");
            return chance + "\n" + effect + "\n" + context;
        }

        // Forward movement has a floor at the unmodified input speed.
        public static float SpeedGain(float multiplier) => Math.Max(0, 0.825f * multiplier - 1) * 100;

        public static string RingActual(int id, float value)
        {
            string template = TextCatalog.Note("ui", "perk.ring." + id.ToString(CultureInfo.InvariantCulture));
            if (template == null) return TextCatalog.Ui("item.valueUnavailable");
            // One ring: a second qualifying hand applies 1-(1-s)^2, not 2*s.
            float twoHands = 1 - (1 - value) * (1 - value);
            float speed = SpeedGain(1 + value);
            float speedTwoHands = SpeedGain(1 + twoHands);
            return string.Format(CultureInfo.InvariantCulture, template, Number(value), Number(value * 100),
                Number(twoHands * 100), Number(speed), Number(speedTwoHands));
        }

        public static string Percent(float value) => Number(value * 100) + "%";

        public static string RingValue(int id, float value)
        {
            string percent = Number(value * 100);
            float twoHands = 1 - (1 - value) * (1 - value);
            string second = Number(twoHands * 100);
            string speed = Number(SpeedGain(1 + value));
            return id switch
            {
                10 => TextCatalog.Format("info.ringCriticalValue", Number(value)),
                11 or 12 or 13 or 51 => TextCatalog.Format("info.ringDamage." + id.ToString(CultureInfo.InvariantCulture), percent),
                14 => TextCatalog.Format("info.armorValue", Number(value), percent),
                30 => TextCatalog.Format("info.capValue", Number(value)),
                31 => TextCatalog.Format("info.overhealValue", percent),
                33 or 36 or 56 => TextCatalog.Format("info.handReduction", percent, second),
                34 => TextCatalog.Format("info.lastStandValue", percent),
                35 => TextCatalog.Format("info.reviveValue", Number(value)),
                50 or 92 => TextCatalog.Format("info.chanceValue", Percent(value)),
                53 => TextCatalog.Format("info.potionDurationValue", percent),
                54 => TextCatalog.Format("info.restoreBuffValue", Number(value)),
                55 or 57 or 93 => TextCatalog.Format("info.handChance", percent, second),
                70 => TextCatalog.Format("info.recoveryValue", percent),
                71 => TextCatalog.Format("info.killHealValue", Number(value)),
                72 or 73 or 74 => TextCatalog.Format("info.speedProcValue", speed, Number(id == 72 ? 1.5f : id == 73 ? 1 : 2)),
                75 => TextCatalog.Format("info.naniteValue", percent),
                76 => TextCatalog.Format("info.handSpeedValue", speed, Number(SpeedGain(1 + twoHands))),
                90 => TextCatalog.Format("info.lootValue", percent),
                91 => TextCatalog.Format("info.tierChance", Percent(value)),
                94 or 96 => TextCatalog.Format("info.chanceBonus", Number(value)),
                95 => TextCatalog.Format("info.lightningValue", Percent(value)),
                _ => TextCatalog.Ui("item.valueUnavailable")
            };
        }

        public static string PoisonValue(WeaponProcs procs)
        {
            string value = TextCatalog.Format(procs.PoisonConditional ? "info.poisonChances" :
                procs.Element == 2 && procs.Poison > procs.ElementCheck ? "info.sharedChance" : "info.chanceValue",
                Percent(procs.Poison), Percent(procs.PoisonWithoutSkip));
            if (procs.Element == 0 || procs.Element == 1) value += " · " + TextCatalog.Ui("info.attackDependent");
            return value;
        }

        public static string WeaponValue(int id, int tier, string prefab, int weaponType, WeaponProcs procs, float criticalMultiplier)
        {
            if (tier < 0 || tier > 6) return TextCatalog.Ui("item.valueUnavailable");
            int damage = 5 + 5 * tier, distance = 10 + 10 * tier;
            string chance = Percent(procs.Chance(id));
            return id switch
            {
                10 or 20 or 21 or 22 or 23 or 24 or 25 => TextCatalog.Format("info.damageValue", damage) +
                    (id != 10 && weaponType == (int)Prop.Type.Crossbow ? " · " + TextCatalog.Ui("info.notBolts") :
                    id != 10 && (weaponType == (int)Prop.Type.Staff || weaponType == (int)Prop.Type.KineticStaff ||
                        weaponType == (int)Prop.Type.SoulStaff) ? " · " + TextCatalog.Ui("info.notSpells") : ""),
                11 => TextCatalog.Format("info.criticalValue", chance, Number(criticalMultiplier)) +
                    (weaponType == (int)Prop.Type.Staff ? " · " + TextCatalog.Ui("info.physicalOnly") : ""),
                40 or 71 or 150 => TextCatalog.Format("info.vampireValue", chance),
                111 => TextCatalog.Format("info.vampireValue", chance) + " · " + TextCatalog.Ui("info.twoHands"),
                72 => PoisonValue(procs),
                52 or 62 or 132 => procs.Hammer && (procs.Area(true) != procs.Area(false)) ?
                    TextCatalog.Format("info.conditionalChance", Percent(procs.Area(true)), Percent(procs.Area(false))) :
                    TextCatalog.Format(procs.Element == 0 ? "info.sharedChance" : "info.chanceValue", Percent(procs.Area(false))),
                151 when procs.Vampire > 0 => TextCatalog.Format("info.flailSlow", chance, Percent(procs.FlailSlowWithoutHeal)),
                61 or 81 or 90 or 151 => TextCatalog.Format("info.slowValue", chance),
                140 => TextCatalog.Format("info.echoValue", chance),
                141 => TextCatalog.Format("info.fortuneValue", chance),
                41 => TextCatalog.Ui("info.assistedThrow"),
                42 or 113 => TextCatalog.Format("info.damageValue", 50) + (id == 113 ? " · " + TextCatalog.Ui("info.twoHands") : ""),
                50 or 60 or 70 or 130 => TextCatalog.Format("info.rangeValue", distance),
                51 or 131 => TextCatalog.Format("info.throwValue", damage),
                80 => TextCatalog.Format("info.arrowValue", distance),
                91 => prefab == "Crossbow_Mythic" ? TextCatalog.Ui("info.mythicShots") :
                    TextCatalog.Format("info.reloadValue", tier + 2, Number(7.5f * (tier + 1))),
                100 => TextCatalog.Format("info.bashValue", distance),
                110 => TextCatalog.Format("info.pushValue", Number(2.5f * (tier + 1))),
                101 => TextCatalog.Format("info.healValue", Number(2 + 0.5f * tier)),
                112 => TextCatalog.Ui("info.unblockableValue"),
                _ => TextCatalog.Ui("item.valueUnavailable")
            };
        }

        public static string Number(float value)
        {
            // MelonLoader uses invariant globalization. Localize only the separator,
            // without requesting an OS culture or changing the host's global settings.
            string text = value.ToString("0.##", CultureInfo.InvariantCulture);
            return ModSettings.Current.Russian ? text.Replace('.', ',') : text;
        }
    }
}
