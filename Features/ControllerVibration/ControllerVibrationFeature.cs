using System;
using HarmonyLib;
using Il2Cpp;
using Il2CppValve.VR;
using DoeQol.UI;
using UnityEngine;
using UnityEngine.XR;

namespace DoeQol.Features.ControllerVibration
{
    public sealed class ControllerVibrationFeature : IFeature
    {
        private HarmonyLib.Harmony _patches;
        private XRInput _input;
        private InputDevice? _leftStopped, _rightStopped;
        private bool _stopPending;
        private float _nextCheck;
        private readonly PanelReadiness _readiness = new();

        public string Name => "ControllerVibration";
        public bool Enabled => ModSettings.Current.DisableControllerVibration;

        public void Start()
        {
            Reset();
            _patches = new HarmonyLib.Harmony("DOE-QOL.ControllerVibration");
            // These are distinct native implementations. FallbackInput has no haptic output.
            foreach (var type in new[] { typeof(OpenVRInput), typeof(SteamOpenXRInput),
                typeof(SteamFrameInput), typeof(OculusInput) })
                _patches.Patch(AccessTools.DeclaredMethod(type, nameof(XRInput.PlayHaptics)),
                    prefix: new HarmonyMethod(typeof(ControllerVibrationFeature), type == typeof(OpenVRInput)
                        ? nameof(BeforeOpenVrHaptics) : nameof(BeforeHaptics)));
        }

        private static bool BeforeHaptics(float __1) =>
            !ModSettings.Current.DisableControllerVibration || __1 <= 0;

        // Only OpenVR interprets a nonpositive falloff as a stop. Buffered backends
        // would retain a positive amplitude with no decay, so do not admit that pulse.
        private static bool BeforeOpenVrHaptics(float __1, float __2) => BeforeHaptics(__1) || __2 <= 0;

        public void Update()
        {
            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 1;
            try
            {
                var input = XRInput.Instance;
                if (!PanelReadiness.Alive(input))
                {
                    _input = null;
                    _leftStopped = _rightStopped = null;
                    _stopPending = false;
                    return;
                }
                bool changed = !PanelReadiness.Alive(_input) || _input.Pointer != input.Pointer;
                if (changed)
                {
                    _input = input;
                    _leftStopped = _rightStopped = null;
                    _stopPending = true;
                }

                var openVr = input.TryCast<OpenVRInput>();
                var openXr = input.TryCast<SteamOpenXRInput>();
                var steamFrame = input.TryCast<SteamFrameInput>();
                var oculus = input.TryCast<OculusInput>();
                if (openVr != null)
                {
                    if (!_stopPending) return;
                    var haptics = openVr.haptics;
                    if (haptics == null) return; // Native Start has not supplied the action yet.
                    // Use the native zero pulse directly, even if game input is temporarily disabled.
                    haptics.Execute(0, 0, 0, 0, SteamVR_Input_Sources.LeftHand);
                    haptics.Execute(0, 0, 0, 0, SteamVR_Input_Sources.RightHand);
                }
                else if (openXr != null)
                {
                    if (_stopPending) openXr.leftAmplitude = openXr.rightAmplitude = 0;
                    StopDevice(openXr.left, ref _leftStopped);
                    StopDevice(openXr.right, ref _rightStopped);
                }
                else if (steamFrame != null)
                {
                    if (_stopPending) steamFrame.leftAmplitude = steamFrame.rightAmplitude = 0;
                    StopDevice(steamFrame.left, ref _leftStopped);
                    StopDevice(steamFrame.right, ref _rightStopped);
                }
                else if (oculus != null)
                {
                    if (!_stopPending) return;
                    OculusInput.StopHaptics(Handedness.Both);
                    OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.Touch);
                }
                else if (_stopPending && input.TryCast<FallbackInput>() == null)
                    MelonLoader.MelonLogger.Warning("Controller vibration: unsupported input backend " + input.GetIl2CppType().Name);

                // Retain a failed stop without discarding the other hand's completed work.
                _stopPending = false;
            }
            catch (Exception error) when (_readiness.Retry(error, "Controller vibration stop")) { }
        }

        private static void StopDevice(InputDevice device, ref InputDevice? stopped)
        {
            if (!device.isValid) { stopped = null; return; }
            if (stopped.HasValue && stopped.Value == device) return;
            device.StopHaptics();
            stopped = device;
        }

        public void LateUpdate() { }

        public void Reset()
        {
            _input = null;
            _leftStopped = _rightStopped = null;
            _stopPending = false;
            _nextCheck = 0;
        }

        public void Stop()
        {
            _patches?.UnpatchSelf();
            _patches = null;
            Reset();
        }
    }
}
