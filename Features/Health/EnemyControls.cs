using Il2CppSauron;
using System.Collections.Generic;
using DoeQol.UI;

namespace DoeQol.Features.Health
{
    internal static class EnemyControls
    {
        private static readonly Dictionary<string, string> Handlers = new();
        private static long _nextTimerLog;

        public static float Remaining(AI enemy, float now)
        {
            try
            {
                var refs = enemy.references;
                var state = enemy.sharedInfo;
                // Start packets timestamp receipt locally; late-join snapshots omit the start.
                // Only the current owner's clock determines the actual expiry/Stop RPC.
                if (refs == null || !refs.IsMine || state == null || enemy.health == null) return float.NaN;
                int type = (int)state.lastKineticsType;
                if ((type != 0 && type != 6) || !float.IsFinite(state.lastKineticsTime) ||
                    !float.IsFinite(now) || now < state.lastKineticsTime) return float.NaN;
                var modules = enemy.modules;
                if (modules == null) return float.NaN;

                KineticsHandler selected = null;
                for (int i = 0; i < modules.Length; i++)
                {
                    var module = modules[i];
                    if (module == null) return float.NaN;
                    string handler = Handler(module);
                    if (handler == "Sauron.AIModule" || handler == "Sauron.AITeleport") continue;
                    if (handler == "Sauron.AIJumpAttack" && type == 0) continue;
                    if (handler != "Sauron.AICombatMelee") return float.NaN;
                    var combat = module.TryCast<AICombatMelee>();
                    var settings = combat?.settings?.kinetics;
                    var runtime = combat?.kineticsHandler;
                    if (settings == null || !settings.enabled || runtime == null ||
                        (type == 6 && !settings.enableIceKinetics) || settings.customHandledForTypes == null)
                        return float.NaN;
                    foreach (var custom in settings.customHandledForTypes)
                        if ((int)custom == type) return float.NaN;
                    if (selected != null && selected.Pointer != runtime.Pointer) return float.NaN;
                    selected = runtime;
                }
                var value = type == 6 ? selected?.iceDurationMultiplier : selected?.slowDurationMultiplier;
                return value == null ? float.NaN : HealthPresentation.KineticsRemaining(type,
                    state.lastKineticsTime, now, value.GetValue(enemy.health.pct));
            }
            catch (System.Exception error)
            {
                if (!PanelReadiness.IsTemporary(error) && System.Environment.TickCount64 >= _nextTimerLog)
                {
                    _nextTimerLog = System.Environment.TickCount64 + 30000;
                    MelonLoader.MelonLogger.Error("Enemy effect timer unavailable: " + error);
                }
                return float.NaN; // Keep the status and retry its timer on the next sample.
            }
        }

        private static string Handler(AIModule module)
        {
            var type = module.GetIl2CppType();
            string name = type.FullName;
            if (Handlers.TryGetValue(name, out var handler)) return handler;
            // Only inspect metadata; never invoke OnKinetics/CanUseAI or any game action.
            try { handler = type.GetMethod("OnKinetics")?.DeclaringType?.FullName; }
            catch (System.Exception exception) when (!PanelReadiness.IsTemporary(exception))
            {
                handler = null;
                MelonLoader.MelonLogger.Warning("Enemy control handler unknown for " + name + ": " + exception.Message);
            }
            Handlers[name] = handler;
            return handler;
        }

        public static BlockedControl Read(AI enemy)
        {
            var modules = enemy.modules;
            if (modules == null) return BlockedControl.None;
            bool found = false, jump = false;
            var blocked = BlockedControl.All;
            for (int i = 0; i < modules.Length; i++)
            {
                var module = modules[i];
                if (module == null) return BlockedControl.None;
                string handler = Handler(module);
                if (handler == "Sauron.AIModule" || handler == "Sauron.AITeleport") continue;
                if (handler == "Sauron.AIJumpAttack") { jump = true; continue; }
                if (handler != "Sauron.AICombatMelee") return BlockedControl.None;
                var combat = module.TryCast<AICombatMelee>();
                if (combat == null) return BlockedControl.None;
                // Read the base module's actual settings; ranged/airborne inherit this handler.
                // OnKinetics (0xA081E0) -> CanStartKinetics (0xA84E70).
                var settings = combat.settings;
                if (!settings || settings.kinetics == null) return BlockedControl.None;
                var kinetics = settings.kinetics;
                if (kinetics.customHandledForTypes == null) return BlockedControl.None;
                int customTypes = 0;
                for (int j = 0; j < kinetics.customHandledForTypes.Length; j++)
                {
                    int type = (int)kinetics.customHandledForTypes[j];
                    if (type >= 0 && type <= 7) customTypes |= 1 << type;
                }
                blocked &= HealthPresentation.Controls(kinetics.enabled, kinetics.enableIceKinetics,
                    kinetics.enableRagdollKinetics, customTypes);
                found = true;
            }
            // Every standard receiver must reject the effect; a single permissive one prevents the tag.
            // Jump's separate Ice path can freeze its Rigidbody even when generic Ice is disabled.
            // It has no Slow/Shift path. The Ice-variant source veto is applied by presentation.
            if (jump) blocked &= ~BlockedControl.Freeze;
            return found ? blocked : BlockedControl.None;
        }
    }
}
