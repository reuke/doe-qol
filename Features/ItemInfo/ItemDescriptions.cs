using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Il2Cpp;
using Il2CppInterop.Runtime;
using MelonLoader;
using DoeQol.Content;
using DoeQol.UI;

namespace DoeQol.Features.ItemInfo
{
    internal static class ItemDescriptions
    {
        private static readonly HashSet<(bool Ring, int Key)> ReportedPerkSlots = new();

        public static InfoDocument Describe(BaseModule module)
        {
            var weapon = module?.TryCast<WeaponModule>();
            var ring = module?.TryCast<EquippableModule>();
            if (weapon == null && ring == null) return null;
            int tier = weapon != null ? (int)weapon.GetWeaponTier() : (int)ring.GetWeaponTier();
            var perks = new HashSet<int>();
            for (int key = 30; key <= 32; key++)
            {
                var data = module.GetData(key);
                if (data != null)
                {
                    int id = ReadPerkId(data, ring != null, key);
                    if (id > 0) perks.Add(id);
                }
            }
            // Native module GUIDs identify the selected item even when two descriptions match.
            string keyId = weapon != null ? "weapon:" + weapon.GetGuid().ToString() : "ring:" + ring.GetGuid().ToString();
            if (ring != null)
            {
                var result = new InfoDocument(keyId, LootRules.TierText(tier), TextCatalog.Ui("info.ringScope"));
                foreach (int id in perks)
                {
                    var perk = (WeaponFactory.EquippableStats)id;
                    if (EquippableModule.perkDisplayNames.ContainsKey(perk))
                        AddRing(result, perk, ReadRingValue(ring, perk), false);
                }
                return result;
            }

            int type = (int)weapon.GetWeaponType(), element = ReadElement(weapon);
            string prefab = weapon.GetPrefabName();
            float perkBonus = 0, elementBonus = 0, criticalBonus = 0;
            var player = AvatarPlayer.LocalAvatar;
            if (player && player.FullBody && player.exoSuit != null)
            {
                perkBonus = player.Ring_LuckyImbuedStrength / 100;
                elementBonus = player.Ring_LuckyElementBoost / 100;
                criticalBonus = player.Ring_AttackCriticalStrike;
            }
            float criticalMultiplier = 3 + (float.IsFinite(criticalBonus) ? Math.Max(0, criticalBonus) / 100 : 0);
            var procs = new WeaponProcs(type, element, tier, perks, perkBonus, elementBonus);
            var document = new InfoDocument(keyId, LootRules.TierText(tier),
                TextCatalog.Ui(procs.PerkBonus > 0 || procs.ElementBonus > 0 || criticalMultiplier > 3 ? "info.weaponRingScope" : "info.weaponScope"));
            bool knownTier = tier >= 0 && tier <= 6;
            bool mythicShot = prefab == "Bow_Mythic" || prefab == "Crossbow_Mythic";
            bool enemyBonus = perks.Contains(20) || perks.Contains(21) || perks.Contains(22) ||
                perks.Contains(23) || perks.Contains(24) || perks.Contains(25);
            bool physicalArea = type != (int)Prop.Type.Crossbow && (element == 0 ||
                (type == (int)Prop.Type.Axe || type == (int)Prop.Type.Spear || procs.Hammer) &&
                (perks.Contains(type == (int)Prop.Type.Axe ? 52 : procs.Hammer ? 62 : 132) || procs.PerkBonus > 0));
            string retainedBoltDamage = null, reloadCombo = null;
            if (knownTier && type == (int)Prop.Type.Crossbow && prefab != "Crossbow_Mythic" && perks.Contains(10) && perks.Contains(91))
            {
                retainedBoltDamage = PerkValues.Percent((1 + (5 + 5 * tier) / 100f) * (1 - 0.075f * (tier + 1)));
                reloadCombo = TextCatalog.Format("info.reloadAttack", 5 + 5 * tier,
                    PerkValues.Number(7.5f * (tier + 1)), retainedBoltDamage);
            }
            if (element >= 0)
            {
                string value;
                bool area = element == 0 && (type == (int)Prop.Type.Axe || type == (int)Prop.Type.Spear || procs.Hammer);
                if (!knownTier) value = TextCatalog.Ui("element.chanceUnavailable");
                else if (area && procs.Hammer && procs.Area(true) != procs.Area(false))
                    value = TextCatalog.Format("info.conditionalChance", PerkValues.Percent(procs.Area(true)), PerkValues.Percent(procs.Area(false)));
                else value = TextCatalog.Format(element == 2 && procs.Dagger && (perks.Contains(72) || perkBonus > 0) ||
                    area && (perks.Contains(52) || perks.Contains(62) || perks.Contains(132) || perkBonus > 0) ?
                        "info.sharedChance" : "info.chanceValue", PerkValues.Percent(area ? procs.Area(false) : procs.ElementChance));
                if (knownTier && element == 2 && procs.Dagger) value = PerkValues.PoisonValue(procs);
                if (mythicShot) value += " · " + TextCatalog.Ui("info.normalShots");
                string body = PerkValues.ElementalEffect(element, tier, type) ?? "";
                string explanation = procs.Explain(-1);
                if (knownTier && explanation.Length > 0) body += "\n\n" + explanation;
                if (prefab != null && prefab.EndsWith("_Mythic", StringComparison.Ordinal))
                    body += "\n\n" + TextCatalog.Ui("info.mythicElementScope");
                if (element == 0 && physicalArea && enemyBonus) body += "\n\n" + TextCatalog.Ui("info.areaTargetBonus");
                document.Add(TextCatalog.Format("item.element", TextCatalog.Ui("element.name." + element.ToString(CultureInfo.InvariantCulture))),
                    value, body);
            }
            var checks = new List<int>(perks);
            checks.AddRange(procs.HiddenChecks());
            foreach (int id in checks)
            {
                var perk = (WeaponFactory.WeaponPerk)id;
                if (!WeaponModule.perkDisplayNames.ContainsKey(perk) && !WeaponModule.perkOverrideNames.ContainsKey(perk)) continue;
                string value = PerkValues.WeaponValue(id, tier, prefab, type, procs, criticalMultiplier);
                string native = TextCatalog.Note("weapon-descriptions", id.ToString(CultureInfo.InvariantCulture));
                string note = TextCatalog.Note("weapon-perks", id.ToString(CultureInfo.InvariantCulture));
                string body = native == null ? "" : TextCatalog.Ui("info.native") + "\n" + native;
                if (note != null) body += "\n\n" + note;
                if (!perks.Contains(id))
                {
                    body = TextCatalog.Ui("info.ringCheckDetails") + "\n\n" + body;
                    string conduit = id switch
                    {
                        11 => "info.hiddenCriticalConduit",
                        61 or 81 or 90 => "info.hiddenSlowConduit",
                        72 when element != 2 => "info.hiddenPoisonConduit",
                        52 or 62 or 132 when element != 0 => "info.hiddenFireConduit",
                        _ => null
                    };
                    if (conduit != null) body += "\n\n" + TextCatalog.Ui(conduit);
                }
                if (mythicShot && (id == 11 || id == 81 || id == 90)) value += " · " + TextCatalog.Ui("info.normalShots");
                if (prefab == "Bow_Mythic" && (id == 10 || id == 11)) body += "\n\n" + TextCatalog.Ui("info.mythicBowBlast");
                if (reloadCombo != null && (id == 10 || id == 91)) body += "\n\n" + reloadCombo;
                if (physicalArea && (id >= 20 && id <= 25 || enemyBonus && (id == 52 || id == 62 || id == 132)))
                    body += "\n\n" + TextCatalog.Ui("info.areaTargetBonus");
                if (id == 11 && criticalMultiplier > 3)
                    body += "\n\n" + TextCatalog.Format("info.criticalRing", PerkValues.Number(criticalMultiplier));
                if (knownTier)
                {
                    string explanation = procs.Explain(id);
                    if (explanation.Length > 0) body += "\n\n" + explanation;
                    if (id == 10 || id >= 20 && id <= 25)
                    {
                        if (procs.DamageFactors > 1 && type != (int)Prop.Type.Crossbow &&
                            type != (int)Prop.Type.Staff && type != (int)Prop.Type.KineticStaff && type != (int)Prop.Type.SoulStaff)
                        {
                            float combined = (MathF.Pow(1 + (5 + 5 * tier) / 100f, procs.DamageFactors) - 1) * 100;
                            value += " · " + TextCatalog.Format("info.combinedValue", PerkValues.Number(combined));
                            body += "\n\n" + TextCatalog.Format("info.combinedDamage", PerkValues.Number(combined));
                        }
                        if (procs.ExclusiveDamageConditions) body += "\n\n" + TextCatalog.Ui("info.exclusiveDamage");
                    }
                }
                string title = id == 91 ? TextCatalog.Ui("info.reloadName") : WeaponModule.GetPerkDisplayName(perk);
                document.Add(perks.Contains(id) ? title : TextCatalog.Format("info.ringCheck", title), value, body.Trim());
            }
            string noteKey = TextCatalog.Note("weapons", prefab) != null ? prefab : "type:" + type.ToString(CultureInfo.InvariantCulture);
            string weaponNote = TextCatalog.Note("weapons", noteKey);
            if (weaponNote != null)
            {
                string value = TextCatalog.Brief("weapons", noteKey) ?? TextCatalog.Ui("info.open");
                if (prefab == "Crossbow_Mythic")
                    weaponNote = TextCatalog.Ui("info.mythicBoltDamage") + "\n\n" + weaponNote;
                if (perks.Count > 1 && type != (int)Prop.Type.Shield && type != (int)Prop.Type.Staff)
                {
                    var weaponClass = weapon.GetWeaponClass();
                    if (weaponClass == WeaponFactory.WeaponClass.Rare || weaponClass == WeaponFactory.WeaponClass.Legendary)
                        weaponNote += "\n\n" + TextCatalog.Ui("info.twoPerkRoll");
                }
                if (reloadCombo != null)
                {
                    value += "\n" + TextCatalog.Format("info.reloadAttackValue", retainedBoltDamage);
                    weaponNote += "\n\n" + reloadCombo;
                }
                document.Topics.Insert(0, new InfoDocument.Topic(TextCatalog.Ui("info.weapon"), value, weaponNote));
            }
            return document;
        }

        private static int ReadElement(WeaponModule weapon)
        {
            // SetGeneratedData boxes Int32. Fire=0 is valid; this is not CollisionInfo.DamageTypes.
            var data = weapon.GetData(23);
            if (data == null) return -1;
            int element = data.ObjectClass == Il2CppClassPointerStore<int>.NativeClassPtr ? data.Unbox<int>() :
                data.ObjectClass == Il2CppClassPointerStore<WeaponFactory.WeaponElemental>.NativeClassPtr ?
                    (int)data.Unbox<WeaponFactory.WeaponElemental>() : -1;
            return element >= 0 && element <= 2 ? element : -1;
        }

        private static int ReadPerkId(Il2CppSystem.Object value, bool ring, int key)
        {
            var type = value.ObjectClass;
            if (type == Il2CppClassPointerStore<int>.NativeClassPtr) return value.Unbox<int>();
            if (ring && type == Il2CppClassPointerStore<WeaponFactory.EquippableStats>.NativeClassPtr)
                return (int)value.Unbox<WeaponFactory.EquippableStats>();
            if (!ring && type == Il2CppClassPointerStore<WeaponFactory.WeaponPerk>.NativeClassPtr)
                return (int)value.Unbox<WeaponFactory.WeaponPerk>();
            if (ReportedPerkSlots.Add((ring, key)))
                MelonLogger.Warning("Unsupported " + (ring ? "ring" : "weapon") + " perk slot " + key.ToString(CultureInfo.InvariantCulture) +
                    " type: " + value.GetIl2CppType().FullName + "; skipping this slot.");
            return 0;
        }

        private static float? ReadRingValue(EquippableModule module, WeaponFactory.EquippableStats perk)
        {
            var data = module.GetData(21);
            if (data == null || data.ObjectClass != Il2CppClassPointerStore<float>.NativeClassPtr) return null;
            float roll = data.Unbox<float>();
            if (!float.IsFinite(roll)) return null;
            var factory = WeaponFactory.Instance;
            var config = factory ? factory.equippableConfig : null;
            if (!config || config.statDefs == null) return null;
            foreach (var definition in config.statDefs)
            {
                if (definition == null || definition.stat != perk || definition.range == null) continue;
                float value = config.GetDataValue(roll, perk);
                return float.IsFinite(value) ? value : null;
            }
            return null;
        }

        public static void AddRingPreview(InfoDocument document, WeaponFactory.EquippableStats perk)
        {
            if ((int)perk > 0 && EquippableModule.perkDisplayNames.ContainsKey(perk)) AddRing(document, perk, null, true);
        }

        private static void AddRing(InfoDocument document, WeaponFactory.EquippableStats perk, float? value, bool preview)
        {
            int id = (int)perk;
            string description = TextCatalog.Note("ring-descriptions", id.ToString(CultureInfo.InvariantCulture)) ??
                EquippableModule.GetPerkDisplayName(perk) + "\n" + EquippableModule.GetPerkDescription(perk);
            string display = value.HasValue ? PerkValues.RingDisplay(id, value.Value) :
                preview ? EquippableModule.GetPerkStatRangeText(perk) : "?";
            description = Regex.Replace(description, @"\{0(?:[,:][^{}]*)?\}",
                _ => string.IsNullOrWhiteSpace(display) ? "?" : display);
            description = Regex.Replace(description, @"<[^>]+>", "");
            int split = description.IndexOf('\n');
            string name = split >= 0 ? description.Substring(0, split) : EquippableModule.GetPerkDisplayName(perk);
            string body = TextCatalog.Ui("info.native") + "\n" + (split >= 0 ? description.Substring(split + 1) : description);
            string note = TextCatalog.Note("ring-perks", id.ToString(CultureInfo.InvariantCulture));
            if (note != null) body += "\n\n" + note;
            string actual = value.HasValue ? PerkValues.RingActual(id, value.Value) :
                preview ? TextCatalog.Ui("info.reference") + " " + Regex.Replace(display ?? "?", @"<[^>]+>", "") :
                TextCatalog.Ui("item.valueUnavailable");
            if (preview) body += "\n\n" + TextCatalog.Ui("crypt.scope");
            else if (value.HasValue) body = actual + "\n\n" + body;
            document.Add(name, value.HasValue ? PerkValues.RingValue(id, value.Value) : actual, body);
        }
    }
}
