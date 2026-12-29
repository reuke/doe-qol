using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2Cpp;
using DoeQol.UI;
using UnityEngine;

namespace DoeQol.Features.WeaponCounters
{
    public sealed class WeaponCountersFeature : IFeature
    {
        private static WeaponCountersFeature _instance;
        private readonly Dictionary<int, float> _fullGemEnergy = new();
        private readonly HashSet<int> _reloading = new();
        private HarmonyLib.Harmony _patches;
        private VRControllerProps _controller;
        private WeaponCounter _left, _right;
        private float _nextSample, _nextSearch;
        private readonly PanelReadiness _readiness = new();
        public string Name => "WeaponCounters";
        public bool Enabled => ModSettings.Current.WeaponCounters;

        public void Start()
        {
            _instance = this;
            _patches = new HarmonyLib.Harmony("DOE-QOL.WeaponCounters");
            _patches.Patch(AccessTools.Method(typeof(WeaponStaff), "Start"),
                postfix: new HarmonyMethod(typeof(WeaponCountersFeature), nameof(AfterStaffStart)));
            _patches.Patch(AccessTools.Method(typeof(WeaponStaff), nameof(WeaponStaff.RPC_AddGem)),
                postfix: new HarmonyMethod(typeof(WeaponCountersFeature), nameof(AfterAddGem)));
            _patches.Patch(AccessTools.Method(typeof(WeaponStaff), nameof(WeaponStaff.SyncInitialStaffState)),
                postfix: new HarmonyMethod(typeof(WeaponCountersFeature), nameof(ForgetGem)));
            _patches.Patch(AccessTools.Method(typeof(WeaponStaff), nameof(WeaponStaff.InitRandomProp)),
                postfix: new HarmonyMethod(typeof(WeaponCountersFeature), nameof(ForgetGem)));
            _patches.Patch(AccessTools.Method(typeof(Crossbow), nameof(Crossbow.Net_Shoot)),
                prefix: new HarmonyMethod(typeof(WeaponCountersFeature), nameof(BeforeShoot)),
                postfix: new HarmonyMethod(typeof(WeaponCountersFeature), nameof(AfterShoot)));
            _patches.Patch(AccessTools.Method(typeof(Crossbow), nameof(Crossbow.ResetAutoReloadCount)),
                postfix: new HarmonyMethod(typeof(WeaponCountersFeature), nameof(ForgetReload)));
            _patches.Patch(AccessTools.Method(typeof(Crossbow), nameof(Crossbow.RPC_OnBoltLoaded)),
                postfix: new HarmonyMethod(typeof(WeaponCountersFeature), nameof(ForgetReload)));
        }

        private static void AfterStaffStart(WeaponStaff __instance)
        {
            // Start initializes energy only for a staff without a synchronized remainder.
            if (!__instance.gemEnergySynced) AfterAddGem(__instance);
        }

        private static void AfterAddGem(WeaponStaff __instance)
        {
            if (_instance != null && ModSettings.Current.WeaponCounters)
                _instance._fullGemEnergy[__instance.GetInstanceID()] = __instance.gemEnergy;
        }

        private static void ForgetGem(WeaponStaff __instance) =>
            _instance?._fullGemEnergy.Remove(__instance.GetInstanceID());

        private static void BeforeShoot(Crossbow __instance, out int __state) =>
            __state = __instance.actionState == Crossbow.ActionState.Loaded ? __instance.autoReloadCount : -1;

        private static void AfterShoot(Crossbow __instance, int __state)
        {
            if (_instance == null || !ModSettings.Current.WeaponCounters || __state < 0 ||
                __instance.actionState != Crossbow.ActionState.Empty) return;
            // AutoReload yields four frames in Empty, including before the final available bolt.
            // Observing the increment distinguishes that pending bolt from an exhausted magazine.
            int id = __instance.GetInstanceID();
            if (__instance.autoReloadCount > __state) _instance._reloading.Add(id);
            else _instance._reloading.Remove(id);
        }

        private static void ForgetReload(Crossbow __instance) =>
            _instance?._reloading.Remove(__instance.GetInstanceID());

        public void Update()
        {
            if (Time.unscaledTime < _nextSample) return;
            _nextSample = Time.unscaledTime + 0.1f;
            if (Time.unscaledTime >= _nextSearch)
            {
                _nextSearch = Time.unscaledTime + 1;
                _controller = BattleManager.Controller;
            }
            Show(ref _left, true);
            Show(ref _right, false);
        }

        private void Show(ref WeaponCounter panel, bool left)
        {
            try
            {
                var hand = _controller ? (left ? _controller.propRootLeft : _controller.propRootRight) : null;
                var prop = hand ? hand.prop : null;
                string text = prop && prop.isActiveAndEnabled && prop.owner == hand ? Read(prop) : null;
                if (text == null)
                {
                    panel?.Dispose(); panel = null;
                    return;
                }
                if (panel == null || !panel.IsAlive)
                {
                    panel?.Dispose();
                    var font = UiFonts.Get();
                    if (!font) { panel = null; return; }
                    panel = new WeaponCounter(font);
                }
                panel.Weapon = prop;
                panel.Holder = hand;
                panel.SetText(text);
            }
            catch (Exception error) when (_readiness.Retry(error, "Held weapon counter")) { panel?.Hide(); }
        }

        private string Read(Prop prop)
        {
            var staff = prop.TryCast<WeaponStaff>();
            if (staff)
            {
                if (staff.mode == WeaponStaff.Mode.Basic) return null;
                // Cooldown shots consume ammoCount even on staves that accept gems.
                if (staff.mode == WeaponStaff.Mode.Cooldown)
                    return Math.Max(0, staff.ammoCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!staff.canAttachGems) return null;
                int? remaining = RemainingUses(staff.gemEnergy, staff.energyUsed);
                int? full = _fullGemEnergy.TryGetValue(staff.GetInstanceID(), out float energy)
                    ? RemainingUses(energy, staff.energyUsed) : null;
                if (!remaining.HasValue) return "?";
                return full.HasValue && full >= remaining ? FormattableString.Invariant($"{remaining.Value} / {full.Value}") :
                    FormattableString.Invariant($"{remaining.Value}");
            }
            var crossbow = prop.TryCast<Crossbow>();
            if (crossbow)
            {
                int reloads = crossbow.GetAutoReloadCount();
                if (reloads <= 0) return null;
                int capacity = reloads + 1;
                bool available = crossbow.actionState == Crossbow.ActionState.Loaded ||
                    (crossbow.actionState == Crossbow.ActionState.Empty && _reloading.Contains(crossbow.GetInstanceID()));
                int remaining = available ? Math.Clamp(capacity - crossbow.autoReloadCount, 0, capacity) : 0;
                return FormattableString.Invariant($"{remaining} / {capacity}");
            }
            return null;
        }

        private static int? RemainingUses(float remaining, float cost)
        {
            if (!float.IsFinite(remaining) || !float.IsFinite(cost) || cost <= 0) return null;
            // Positive float32 residue permits one more use. Gemini is already in gemEnergy.
            for (int uses = 0; uses < 4096; uses++)
            {
                if (remaining <= 0) return uses;
                float next = Math.Max(remaining - cost, 0);
                if (next >= remaining) return null;
                remaining = next;
            }
            return null;
        }

        public void LateUpdate() { Place(_left); Place(_right); }
        private void Place(WeaponCounter panel)
        {
            try { panel?.LateUpdate(); }
            catch (Exception error) when (_readiness.Retry(error, "Weapon counter placement")) { panel?.Hide(); }
        }
        public void Reset()
        {
            _left?.Dispose(); _right?.Dispose(); _left = _right = null;
            _controller = null; _nextSearch = _nextSample = 0;
            _fullGemEnergy.Clear(); _reloading.Clear();
        }
        public void Stop()
        {
            try { Reset(); }
            finally { _patches?.UnpatchSelf(); _patches = null; _instance = null; }
        }
    }
}
