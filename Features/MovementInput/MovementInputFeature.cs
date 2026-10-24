using System;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;

namespace DoeQol.Features.MovementInput
{
    public sealed class MovementInputFeature : IFeature
    {
        private HarmonyLib.Harmony _patches;
        private string _backend;
        private float _nextBackendCheck;
        // Only the first movement-stick read inside the native input update is remapped.
        // Other consumers (menus, weapon controls and turning) retain the original input.
        private static int _pendingHand = -1;
        public string Name => "MovementInput";
        public bool Enabled => ModSettings.Current.MovementInput;

        public void Update()
        {
            if (Time.unscaledTime < _nextBackendCheck) return;
            _nextBackendCheck = Time.unscaledTime + 1;
            var input = XRInput.Instance;
            string name = input ? input.GetIl2CppType().Name : null;
            if (name == _backend) return;
            _patches?.UnpatchSelf();
            _patches = null;
            _pendingHand = -1;
            _backend = name;
            Type type = name switch
            {
                nameof(OpenVRInput) => typeof(OpenVRInput),
                nameof(SteamOpenXRInput) => typeof(SteamOpenXRInput),
                nameof(SteamFrameInput) => typeof(SteamFrameInput),
                nameof(OculusInput) => typeof(OculusInput),
                _ => null
            };
            if (type == null)
            {
                if (name != null) MelonLoader.MelonLogger.Warning("Stick assist inactive for input backend: " + name);
                return;
            }
            // Only detour the active VR backend; the previous FallbackInput hook failed at runtime.
            _patches = new HarmonyLib.Harmony("DOE-QOL.MovementInput");
            _patches.Patch(AccessTools.Method(typeof(VRControllerInput), "Update"),
                prefix: new HarmonyMethod(typeof(MovementInputFeature), nameof(BeginInput)),
                finalizer: new HarmonyMethod(typeof(MovementInputFeature), nameof(EndInput)));
            _patches.Patch(AccessTools.PropertyGetter(type, "leftThumbstick"),
                postfix: new HarmonyMethod(typeof(MovementInputFeature), nameof(AfterLeftStick)));
            _patches.Patch(AccessTools.PropertyGetter(type, "rightThumbstick"),
                postfix: new HarmonyMethod(typeof(MovementInputFeature), nameof(AfterRightStick)));
            MelonLoader.MelonLogger.Msg("Stick assist input backend: " + name);
        }

        private static void BeginInput(out int __state)
        {
            __state = _pendingHand;
            _pendingHand = -1;
            var settings = GameManager.Settings;
            if (ModSettings.Current.MovementInput && settings != null && !XRInput.disableInput &&
                settings.LocomotionMode == VRControllerInput.LocomotionMode.Continuous)
                _pendingHand = settings.SwapJoysticks ? 1 : 0;
        }

        // A finalizer also clears the scope if the game's update throws.
        private static void EndInput(int __state) => _pendingHand = __state;
        private static void AfterLeftStick(ref Vector2 __result) => Remap(0, ref __result);
        private static void AfterRightStick(ref Vector2 __result) => Remap(1, ref __result);

        private static void Remap(int hand, ref Vector2 value)
        {
            if (_pendingHand != hand) return;
            _pendingHand = -1;
            float magnitude = value.magnitude;
            var settings = ModSettings.Current;
            float deadZone = settings.MoveDeadZone;
            if (!float.IsFinite(magnitude) || magnitude <= deadZone)
            {
                value = Vector2.zero;
                return;
            }
            float amount = settings.MoveFullInput <= deadZone ? 1 :
                Math.Clamp((magnitude - deadZone) / (settings.MoveFullInput - deadZone), 0, 1);
            value *= amount / magnitude;
        }

        public void LateUpdate() { }
        public void Reset() => _pendingHand = -1;
        public void Stop()
        {
            Reset();
            _patches?.UnpatchSelf();
            _patches = null;
            _backend = null;
            _nextBackendCheck = 0;
        }
    }
}
