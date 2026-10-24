using System;
using DoeQol.Content;

namespace DoeQol.Features.ItemInfo
{
    internal static class LootRules
    {
        private static readonly int[] Starts = { 1, 9, 17, 26, 34, 42, 50 };
        public static int BaseTier(int metaLevel)
        {
            for (int i = Starts.Length - 1; i > 0; i--) if (metaLevel >= Starts[i]) return i;
            return 0;
        }
        public static string TierText(int tier)
        {
            if (tier < 0 || tier > 6) return TextCatalog.Ui("item.unknownTier");
            string levels = tier == 6 ? FormattableString.Invariant($"{Starts[tier]}+") :
                FormattableString.Invariant($"{Starts[tier]}–{Starts[tier + 1] - 1}");
            return TextCatalog.Format("item.tier", tier + 1, levels);
        }
        public static int OrdinaryLoot(int baseTier, int difficulty) =>
            Math.Min(6, baseTier + (difficulty > 0 && difficulty > baseTier ? 1 : 0));
    }
}
