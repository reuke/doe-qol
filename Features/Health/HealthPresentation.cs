using System;
using System.Globalization;
using System.Text;
using DoeQol.Content;

namespace DoeQol.Features.Health
{
    [Flags]
    internal enum BlockedControl
    {
        None = 0,
        Freeze = 1,
        Displacement = 2,
        Slow = 4,
        All = Freeze | Displacement | Slow
    }

    // Pure presentation rules; no game calls or cached health estimates.
    internal static class HealthPresentation
    {
        public static bool TryHealth(float current, float maximum, out float fraction, out string text)
        {
            fraction = 0;
            text = "? / ?";
            if (!float.IsFinite(current) || !float.IsFinite(maximum) || maximum <= 0) return false;
            current = Math.Max(0, current);
            fraction = Math.Clamp(current / maximum, 0, 1);
            text = MathF.Ceiling(current).ToString("0", CultureInfo.InvariantCulture) + " / " +
                MathF.Ceiling(maximum).ToString("0", CultureInfo.InvariantCulture);
            return true;
        }

        public static BlockedControl Controls(bool enabled, bool ice, bool ragdoll, int customTypes)
        {
            // CanStartKinetics: Slow=0, Push=1, Pull=2, Shockwave=4, AddVelocity=5, Ice=6.
            // A custom handler makes the corresponding restriction unknown, not an immunity.
            var result = BlockedControl.None;
            if ((!enabled || !ice) && (customTypes & (1 << 6)) == 0) result |= BlockedControl.Freeze;
            if ((!enabled || !ragdoll) && (customTypes & 0x36) == 0) result |= BlockedControl.Displacement;
            if (!enabled && (customTypes & 1) == 0) result |= BlockedControl.Slow;
            return result;
        }

        public static float KineticsRemaining(int type, float started, float now, float durationValue)
        {
            if (!float.IsFinite(started) || !float.IsFinite(now) || now < started || !float.IsFinite(durationValue))
                return float.NaN;
            // Native UpdateKinetics adds the Slow parameter, but multiplies the Ice parameter.
            float duration = type == 0 ? 5 + durationValue : type == 6 ? 5 * durationValue : float.NaN;
            float end = started + duration;
            float remaining = end - now;
            return float.IsFinite(end) && float.IsFinite(remaining) && duration > 0 && remaining > 0 ? remaining : float.NaN;
        }

        public static string EnemyTags(int family, int type, int spawnClass, BlockedControl blocked,
            bool spawning, bool patrolling, bool stunned, bool burning, int kinetics, bool necromancing, bool necroBlocked, bool hpProtected,
            float kineticsRemaining)
        {
            const string white = "F2F2F2", purple = "C58CFF", red = "FF6262";
            const string ice = "73D7FF", fire = "FFAA55", poison = "9DDA70";
            var text = new StringBuilder();
            void Add(string label, string color)
            {
                if (label.Length == 0) return;
                if (text.Length > 0) text.Append(", ");
                text.Append("<color=#").Append(color).Append('>').Append(label).Append("</color>");
            }

            Add(family switch { 0 => TextCatalog.Ui("trait.undead"), 1 => TextCatalog.Ui("trait.critter"),
                2 => TextCatalog.Ui("trait.sorcerer"), 3 => TextCatalog.Ui("trait.monster"), _ => "" }, white);
            // Spawn class is independent of elemental/elite type. Never infer a boss from its size or HP bar.
            if (spawnClass == 5) Add(TextCatalog.Ui("trait.boss"), red);
            else if (spawnClass == 4) Add(TextCatalog.Ui("trait.miniboss"), red);
            if (type == 3) Add(TextCatalog.Ui("trait.elite"), purple);
            else if (type == 4) Add(TextCatalog.Ui("trait.legend"), purple);
            else if (type == 5) Add(TextCatalog.Ui("trait.fire"), fire);
            else if (type == 6) Add(TextCatalog.Ui("trait.ice"), ice);
            else if (type == 7) Add(TextCatalog.Ui("trait.poison"), poison);
            else if (type == 8) Add(TextCatalog.Ui("trait.gold"), "FFD36A");

            if (type == 6) blocked |= BlockedControl.Freeze; // CanUseAI rejects Ice on an Ice variant.
            if ((blocked & BlockedControl.Freeze) != 0) Add(TextCatalog.Ui("trait.freeze"), ice);
            if ((blocked & BlockedControl.Displacement) != 0) Add(TextCatalog.Ui("trait.displacement"), white);
            if ((blocked & BlockedControl.Slow) != 0) Add(TextCatalog.Ui("trait.slow"), white);
            if (necroBlocked) Add(TextCatalog.Ui("trait.necro_blocked"), white);
            // These are observed states, not claims about damage immunity.
            string Timed(string key)
            {
                string label = TextCatalog.Ui(key);
                return float.IsFinite(kineticsRemaining) && kineticsRemaining > 0 ?
                    TextCatalog.Format("trait.remaining", label, MathF.Ceiling(kineticsRemaining).ToString("0", CultureInfo.InvariantCulture)) : label;
            }
            if (kinetics == 6) Add(Timed("trait.frozen"), ice);
            else if (kinetics == 0) Add(Timed("trait.slowed"), "CBCBD6");
            if (necromancing) Add(TextCatalog.Ui("trait.necro_channel"), purple);
            if (hpProtected) Add(TextCatalog.Ui("trait.hp_protected"), "FFD36A");
            if (spawning) Add(TextCatalog.Ui("trait.spawning"), "CBCBD6");
            if (patrolling) Add(TextCatalog.Ui("trait.patrolling"), "CBCBD6");
            if (stunned) Add(TextCatalog.Ui("trait.stunned"), "FFE18A");
            if (burning) Add(TextCatalog.Ui("trait.burning"), fire);
            return text.ToString();
        }
    }
}
