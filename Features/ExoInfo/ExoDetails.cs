using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Il2Cpp;
using DoeQol.Content;
using DoeQol.Features.ItemInfo;
using DoeQol.UI;

namespace DoeQol.Features.ExoInfo
{
    internal static class ExoDetails
    {
        public static bool IsUnlocked(ExosuitModule module)
        {
            var player = AvatarPlayer.LocalAvatar;
            return player && module != null && module.unlockAtLevel <= player.PlayerMetaLevel.Value;
        }

        public static InfoDocument Describe(ExosuitModule module)
        {
            int id = (int)module.GetPerkType();
            string key = id.ToString(CultureInfo.InvariantCulture);
            var player = AvatarPlayer.LocalAvatar;
            float nanite = player && player.FullBody && player.exoSuit != null ? player.Ring_AuraNaniteSurge : 0;
            float criticalBonus = (id == 840 || id == 855) && player && player.FullBody && player.exoSuit != null ?
                player.Ring_AttackCriticalStrike / 100 : 0;
            if (!float.IsFinite(nanite) || nanite < 0) nanite = 0;
            if (!float.IsFinite(criticalBonus) || criticalBonus < 0) criticalBonus = 0;
            string caption = TextCatalog.Format("exo.rank", module.level) + " · " +
                TextCatalog.Format("exo.unlock", module.unlockAtLevel) + "\n" +
                (nanite > 0 ? TextCatalog.Format("info.exoRingScope", PerkValues.Percent(nanite)) : TextCatalog.Ui("info.baseValues"));
            if (criticalBonus > 0) caption += "\n" + TextCatalog.Format("info.exoCriticalRingScope", PerkValues.Number(criticalBonus));
            if (!IsUnlocked(module)) caption += "\n" + TextCatalog.Ui("exo.locked");
            var document = new InfoDocument("exo:" + key, module.GetDisplayName(), caption);
            int rank = Math.Clamp(module.level == 0 ? 1 : module.level, 1, 5);
            string native = module.level >= 0 && module.level <= 5 ?
                Regex.Replace(module.GetStatsText(module.level == 0) ?? "", @"<[^>]+>", "") : TextCatalog.Ui("item.valueUnavailable");
            string note = TextCatalog.Note("exo-perks", key);
            document.Add(TextCatalog.Ui(module.level == 0 ? "info.firstRank" : "info.currentRank"),
                Value(module, id, rank, nanite, criticalBonus), TextCatalog.Ui(nanite > 0 || criticalBonus > 0 ? "info.nativeBase" : "info.native") + "\n" + native +
                (note == null ? "" : "\n\n" + note));
            string ranks = TextCatalog.Note("exo-ranks", key);
            if (ranks != null)
            {
                string cost = module.level >= 0 && module.level < 5 ?
                    TextCatalog.Format("info.nextPrice", module.level + 1, module.GetPrice()) :
                    TextCatalog.Ui(module.level == 5 ? "exo.maxRank" : "item.valueUnavailable");
                document.Add(TextCatalog.Ui("info.ranks"), cost, ranks);
            }
            return document;
        }

        private static string Value(ExosuitModule module, int id, int rank, float nanite, float criticalBonus)
        {
            float value = module.GetMultiplier(rank);
            float neutral = id is 925 or 1000 or 1005 or 1010 or 1015 ? 0 : 1;
            value = Math.Max(neutral * 0.1f, neutral + (value - neutral) * (1 + nanite));
            string bonus = PerkValues.Number((value - 1) * 100);
            string reduction = PerkValues.Number((1 - value) * 100);
            return id switch
            {
                840 or 855 => TextCatalog.Format("info.exoCritical", PerkValues.Percent(Math.Clamp(module.GetProbability(rank) * (1 + nanite), 0, 1)),
                    PerkValues.Number(value + criticalBonus)),
                845 => TextCatalog.Format("info.rangeValue", bonus),
                850 => TextCatalog.Format("info.arrowValue", bonus),
                860 => TextCatalog.Format("info.pushValue", bonus),
                865 => TextCatalog.Format("info.throwValue", bonus),
                870 or 875 or 880 => TextCatalog.Format("info.damageValue", bonus),
                890 or 895 or 900 or 905 or 920 or 930 => TextCatalog.Format("info.reduction", reduction),
                910 => TextCatalog.Format("info.potionHeal", bonus),
                915 => TextCatalog.Format("info.lastChance", bonus, PerkValues.Number(10 * value)),
                925 or 1000 => value > 0 ? TextCatalog.Format("info.regeneration", PerkValues.Number(1 / value)) : TextCatalog.Ui("item.valueUnavailable"),
                940 => TextCatalog.Format("info.slowReduction", reduction),
                945 or 1030 => TextCatalog.Format(id == 1030 ? "info.juggernaut" : "info.speed",
                    PerkValues.Number(PerkValues.SpeedGain(value)), bonus),
                950 => TextCatalog.Format("info.jump", bonus),
                955 => TextCatalog.Format("info.airSpeed", bonus),
                975 => TextCatalog.Format("info.gold", bonus),
                985 => TextCatalog.Format("info.aimSpread", PerkValues.Number(10 * value)),
                1010 => TextCatalog.Format("info.gemEnergy", 5 + (int)value),
                1015 or 1005 => TextCatalog.Ui("info.rank." + id.ToString(CultureInfo.InvariantCulture) + "." +
                    Math.Clamp((int)value, 1, 5).ToString(CultureInfo.InvariantCulture)),
                1020 => TextCatalog.Format("info.freezeReduction", reduction,
                    PerkValues.Number(4 * value), PerkValues.Number(7 * value)),
                1025 => TextCatalog.Format("info.batInterval", PerkValues.Number(3 * value)),
                _ => TextCatalog.Ui("item.valueUnavailable")
            };
        }
    }
}
