using System;
using MelonLoader;
using DoeQol.Features;
using DoeQol.Features.Health;
using DoeQol.UI;
using DoeQol.Features.WeaponCounters;
using DoeQol.Features.MovementInput;
using DoeQol.Features.ControllerVibration;
using DoeQol.Features.ItemInfo;
using DoeQol.Features.ExoInfo;
using DoeQol.Features.CryptInfo;
using DoeQol.Features.Localization;
using DoeQol.Content;
using UnityEngine;

[assembly: MelonInfo(typeof(DoeQol.MainMod), "DOE-QOL", "0.8.0", "DOE-QOL")]
[assembly: MelonGame("Othergate LLC", "Dungeons of Eternity")]

namespace DoeQol
{
    /// <summary>
    /// One MelonLoader entry point. Add UI/QoL features as IFeature
    /// implementations, not as additional MelonMod entry points or DLLs.
    /// </summary>
    public sealed class MainMod : MelonMod
    {
        private sealed class FeatureSlot
        {
            public readonly IFeature Feature;
            public bool Running;
            public bool Failed;
            public bool CleanupPending;
            public float RetryAfter;
            public readonly PanelReadiness Readiness = new();

            public FeatureSlot(IFeature feature) { Feature = feature; }
        }

        private readonly FeatureSlot[] _features =
        {
            new FeatureSlot(new GameLocalizationFeature()),
            new FeatureSlot(new HealthFeature()),
            new FeatureSlot(new WeaponCountersFeature()),
            new FeatureSlot(new MovementInputFeature()),
            new FeatureSlot(new ControllerVibrationFeature()),
            new FeatureSlot(new ItemInfoFeature()),
            new FeatureSlot(new LootInfoFeature()),
            new FeatureSlot(new ExoInfoFeature()),
            new FeatureSlot(new CryptInfoFeature())
        };
        private SettingsPanel _settings;

        public override void OnInitializeMelon()
        {
            LoggerInstance.Msg("DOE-QOL 0.8.0 initialization");
            TextCatalog.Load();
            CryptPreview.Initialize();
            LootSelection.Initialize();
            NativeTextVisibility.Initialize();
            _settings = new SettingsPanel(ModSettings.Current, LoggerInstance);
        }

        public override void OnUpdate()
        {
            if (_shutdownInvoked) return;
            DynamicLabelText.Initialize();
            // Settings belong to the mod itself and remain available even when every feature is off.
            _settings?.Update();
            foreach (var slot in _features)
            {
                try
                {
                    bool enabled = slot.Feature.Enabled;
                    if (!enabled) slot.Failed = false;
                    // Cleanup remains owned by the core even when the feature is disabled.
                    // Do not start a new owner while its previous native UI is unrestored.
                    if (slot.CleanupPending)
                    {
                        if (Time.unscaledTime < slot.RetryAfter) continue;
                        Stop(slot);
                        if (slot.CleanupPending) continue;
                    }
                    if (!enabled)
                    {
                        Stop(slot);
                        slot.Failed = false;
                        continue;
                    }
                    if (slot.Failed) continue;
                    if (!slot.Running)
                    {
                        if (Time.unscaledTime < slot.RetryAfter) continue;
                        slot.Running = true; // A partial Start also needs cleanup if it throws.
                        slot.Feature.Start();
                    }
                    slot.Feature.Update();
                }
                catch (Exception exception)
                {
                    Fail(slot, exception);
                }
            }
            GameLocalizationFeature.RefreshPending();
        }

        private void Run(Action<IFeature> callback)
        {
            if (_shutdownInvoked) return;
            foreach (var slot in _features)
            {
                if (!slot.Running) continue;
                try { callback(slot.Feature); }
                catch (Exception exception) { Fail(slot, exception); }
            }
        }

        private void Fail(FeatureSlot slot, Exception exception)
        {
            if (slot.Readiness.Retry(exception, "Feature " + slot.Feature.Name))
            {
                Stop(slot);
                slot.RetryAfter = Time.unscaledTime + 1;
                return;
            }
            slot.Failed = true;
            LoggerInstance.Error("Feature stopped after error: " + slot.Feature.Name + ": " + exception);
            Stop(slot);
        }

        public override void OnLateUpdate()
        {
            if (_shutdownInvoked) return;
            _settings?.LateUpdate();
            Run(feature => feature.LateUpdate());
            FallbackTextRefresh.LateUpdate();
            NativeTextVisibility.LateUpdate();
        }
        public override void OnSceneWasInitialized(int buildIndex, string sceneName) => ResetScene();
        public override void OnSceneWasUnloaded(int buildIndex, string sceneName)
        {
            ResetScene();
            LootSelection.Reset();
        }

        private void ResetScene()
        {
            _settings?.Reset();
            Run(feature => feature.Reset());
            CryptPreview.Reset();
            NativeTextVisibility.Reset();
        }

        private void Stop(FeatureSlot slot)
        {
            if (!slot.Running && !slot.CleanupPending) return;
            slot.Running = false;
            slot.CleanupPending = false;
            try { slot.Feature.Stop(); }
            catch (Exception exception) when (slot.Readiness.Retry(exception, "Feature cleanup " + slot.Feature.Name))
            {
                slot.CleanupPending = true;
                slot.RetryAfter = Time.unscaledTime + 1;
            }
            catch (Exception exception)
            {
                slot.Failed = true;
                LoggerInstance.Error("Feature cleanup failed: " + slot.Feature.Name + ": " + exception);
            }
        }

        private bool _shutdownInvoked;

        public override void OnApplicationQuit()
        {
            if (_shutdownInvoked) return;
            _shutdownInvoked = true;
            _settings?.Reset();
            foreach (var slot in _features) Stop(slot);
            CryptPreview.Stop();
            LootSelection.Stop();
            DynamicLabelText.Stop();
            FallbackTextRefresh.Stop();
            NativeTextVisibility.Stop();
        }
    }
}
