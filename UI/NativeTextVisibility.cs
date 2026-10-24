using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2Cpp;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoeQol.UI
{
    // Native owners can hide only renderers cached before TMP adds our fallback meshes.
    // The primary text renderer remains authoritative, regardless of the label's owner.
    internal static class NativeTextVisibility
    {
        private sealed class Entry
        {
            public Component Owner;
            public TextMeshPro Text;
            public readonly List<Part> Parts = new();
            public bool Busy, Dead, SupplementOnly;
            public long RetryAfter;
        }

        private sealed class Part
        {
            public TMP_SubMesh Mesh;
            public Renderer Renderer;
        }

        private enum Binding { Unready, Attached, Detached }

        private static readonly Dictionary<IntPtr, Entry> Entries = new();
        private static readonly List<IntPtr> Removed = new();
        private static readonly Dictionary<IntPtr, TextMeshPro> Pending = new();
        private static readonly List<TextMeshPro> PendingWork = new();
        private static HarmonyLib.Harmony _patches;
        private static FastAction<Object> _textChanges;
        private static Il2CppSystem.Action<Object> _onTextChanged;
        private static Camera.CameraCallback _beforeCamera;
        private static bool _requested, _running, _discover, _iterating, _inCallback, _stopRequested;
        private static int _mainThread;
        private static long _nextStart, _nextMaintenance, _nextLog;

        // Native setup is deferred to a Unity frame, not a type initializer or loader thread.
        public static void Initialize() { _requested = true; _stopRequested = false; }

        private static void Start()
        {
            try
            {
                // Finish a failed setup's cleanup before creating another subscription.
                Detach();
                _patches = new HarmonyLib.Harmony("DOE-QOL.NativeTextVisibility");
                Patch(typeof(FXNotifications), nameof(ObserveNotification),
                    "Awake", "LateUpdate", "ShowNextNotification", "AddPermanentMessage", "OnCompleted");
                Patch(typeof(FXNotifications), nameof(ObserveNotificationSingleton),
                    "ShowBlockingMessage", "ClearAndHideNotifications");
                Patch(typeof(FloatingNickname), nameof(ObserveNickname), "Awake", "LateUpdate", "Hide");
                Patch(typeof(MissionSelector), nameof(ObserveHierarchy), "Awake", "ShowRenderers");
                Patch(typeof(MissionSelector), nameof(ObserveMission), "LateUpdate");
                Patch(typeof(HostOnlyButton), nameof(ObserveHierarchy), "Awake", "ShowRenderers");
                Patch(typeof(HostOnlyButton), nameof(ObserveHostButton), "LateUpdate");
                Patch(typeof(TextMeshPro), nameof(ObserveEnabledText), "OnEnable");
                _textChanges = TMPro_EventManager.TEXT_CHANGED_EVENT;
                if (_textChanges == null) throw new InvalidOperationException("TMP text event is not ready.");
                _onTextChanged = (Il2CppSystem.Action<Object>)new Action<Object>(OnTextChanged);
                _textChanges.Add(_onTextChanged);
                _beforeCamera = (Camera.CameraCallback)new Action<Camera>(BeforeCameraCull);
                Camera.onPreCull += _beforeCamera;
                _running = true;
                _discover = true;
                _nextMaintenance = 0;
            }
            catch (Exception error)
            {
                _running = false;
                _nextStart = Environment.TickCount64 + 5000;
                Report(error);
                try { Detach(); }
                catch (Exception cleanupError) { Report(cleanupError); }
            }
        }

        private static void Patch(Type owner, string callback, params string[] methods)
        {
            foreach (string name in methods)
            {
                var target = AccessTools.DeclaredMethod(owner, name);
                if (target == null) throw new MissingMethodException(owner.FullName, name);
                _patches.Patch(target, postfix: new HarmonyMethod(typeof(NativeTextVisibility), callback));
            }
        }

        private static void ObserveNotification(FXNotifications __instance)
        {
            if (!CanObserve) return;
            try { Track(__instance, __instance.text); }
            catch (Exception error) { Report(error); }
        }

        private static void ObserveNotificationSingleton()
        {
            if (!CanObserve) return;
            try
            {
                var owner = FXNotifications.instance;
                if (PanelReadiness.Alive(owner)) Track(owner, owner.text);
            }
            catch (Exception error) { Report(error); }
        }

        private static void ObserveNickname(FloatingNickname __instance)
        {
            if (!CanObserve) return;
            try { Track(__instance, __instance.text); }
            catch (Exception error) { Report(error); }
        }

        private static void ObserveMission(MissionSelector __instance)
        {
            if (!CanObserve) return;
            try
            {
                Track(__instance, __instance.missionLabel);
                Track(__instance, __instance.playersLabel);
                var hazards = __instance.hazardUI;
                if (!PanelReadiness.Alive(hazards)) return;
                Track(__instance, hazards.level1Description);
                Track(__instance, hazards.level2Description);
                Track(__instance, hazards.level3Description);
            }
            catch (Exception error) { Report(error); }
        }

        private static void ObserveHostButton(HostOnlyButton __instance)
        {
            if (!CanObserve) return;
            try { Track(__instance, __instance.label); }
            catch (Exception error) { Report(error); }
        }

        private static bool CanObserve => _running && !_iterating && !_inCallback &&
            Environment.CurrentManagedThreadId == _mainThread;

        private static void ObserveHierarchy(Component __instance)
        {
            if (!CanObserve) return;
            try
            {
                if (!PanelReadiness.Alive(__instance)) return;
                foreach (var text in __instance.GetComponentsInChildren<TextMeshPro>(true)) Track(__instance, text);
            }
            catch (Exception error) { _discover = true; Report(error); }
        }

        private static void Track(Component owner, TextMeshPro text, bool supplementOnly = false)
        {
            if (!PanelReadiness.Alive(owner) || !PanelReadiness.Alive(text)) return;
            if (!Entries.TryGetValue(text.Pointer, out var entry))
            {
                entry = new Entry { Text = text };
                Entries.Add(text.Pointer, entry);
            }
            entry.Owner = owner;
            entry.Text = text;
            entry.SupplementOnly = supplementOnly;
            entry.Dead = false;
            Synchronize(entry);
        }

        private static bool OurFont(TMP_FontAsset font) => NativeCyrillicGlyphs.Owns(font) || UiFonts.Owns(font);

        private static bool UsesOurAtlas(TextMeshPro text)
        {
            var parts = text.m_subTextObjects;
            if (parts == null) return false;
            for (int i = 1; i < parts.Length; i++)
            {
                var part = parts[i];
                if (PanelReadiness.Alive(part) && part.m_TextComponent != null &&
                    part.m_TextComponent.Pointer == text.Pointer && OurFont(part.m_fontAsset)) return true;
            }
            return false;
        }

        private static void ObserveEnabledText(TextMeshPro __instance) => ObserveText(__instance);

        private static void OnTextChanged(Object changed)
        {
            if (!_running || Environment.CurrentManagedThreadId != _mainThread ||
                ReferenceEquals(changed, null)) return;
            try { ObserveText(changed.TryCast<TextMeshPro>()); }
            catch (Exception error)
            {
                if (PanelReadiness.IsTemporary(error)) _discover = true;
                Report(error);
            }
        }

        private static void ObserveText(TextMeshPro text)
        {
            if (!_running || Environment.CurrentManagedThreadId != _mainThread) return;
            try
            {
                if (!PanelReadiness.Alive(text)) return;
                if (_iterating || _inCallback)
                {
                    // Renderer callbacks must not mutate Entries while it is enumerated.
                    Pending[text.Pointer] = text;
                    return;
                }
            }
            catch (Exception error)
            {
                if (PanelReadiness.IsTemporary(error)) _discover = true;
                Report(error);
                return;
            }
            _inCallback = true;
            try
            {
                if (Entries.TryGetValue(text.Pointer, out var entry))
                {
                    entry.Text = text;
                    // Native activation/generation is new evidence that a deferred text is ready.
                    entry.RetryAfter = 0;
                    Synchronize(entry);
                    if (!entry.Dead) return;
                }
                // No font creation or hierarchy search here. Newly generated supplemental
                // meshes register their own text, including labels unknown to our game patches.
                if (UsesOurAtlas(text)) Track(text, text, supplementOnly: true);
            }
            catch (Exception error)
            {
                if (PanelReadiness.IsTemporary(error)) _discover = true;
                Report(error);
            }
            finally { _inCallback = false; }
        }

        private static void DrainPending()
        {
            if (Pending.Count == 0) return;
            PendingWork.Clear();
            PendingWork.AddRange(Pending.Values);
            Pending.Clear();
            try { foreach (var text in PendingWork) ObserveText(text); }
            finally { PendingWork.Clear(); }
        }

        private static void Synchronize(Entry entry)
        {
            if (entry.Busy || entry.Dead) return;
            entry.Busy = true;
            try
            {
                var text = entry.Text;
                if (!PanelReadiness.Alive(text))
                { entry.Parts.Clear(); entry.Dead = true; return; }
                if (!PanelReadiness.Alive(entry.Owner) || !text.transform.IsChildOf(entry.Owner.transform))
                {
                    // Persistent text can outlive its native owner. Keep the parts already
                    // controlled, but adopt only our fonts from this point onwards.
                    entry.Owner = text;
                    entry.SupplementOnly = true;
                }
                if (Environment.TickCount64 < entry.RetryAfter)
                { HideParts(entry); return; }
                var primary = text.m_renderer;
                var parts = text.m_subTextObjects;
                if (parts != null)
                    for (int i = 1; i < parts.Length; i++)
                    {
                        var mesh = parts[i];
                        if (!PanelReadiness.Alive(mesh)) continue;
                        var source = mesh.m_TextComponent;
                        var renderer = mesh.m_renderer;
                        if (!PanelReadiness.Alive(source) || source.Pointer != text.Pointer ||
                            !PanelReadiness.Alive(renderer) ||
                            PanelReadiness.Alive(primary) && renderer.Pointer == primary.Pointer) continue;
                        bool tracked = false;
                        foreach (var known in entry.Parts)
                            if (PanelReadiness.Alive(known.Mesh) && PanelReadiness.Alive(known.Renderer) &&
                                known.Mesh.Pointer == mesh.Pointer && known.Renderer.Pointer == renderer.Pointer)
                            { tracked = true; break; }
                        if (!tracked && (!entry.SupplementOnly || OurFont(mesh.m_fontAsset)))
                            entry.Parts.Add(new Part { Mesh = mesh, Renderer = renderer });
                    }
                if (!text.isActiveAndEnabled || !PanelReadiness.Alive(primary) || parts == null)
                { HideParts(entry); return; }
                bool enabled = primary.enabled, forcedOff = primary.forceRenderingOff;
                var info = text.m_textInfo;
                var meshes = info?.meshInfo;
                int materialCount = info?.materialCount ?? -1;
                bool ready = meshes != null && materialCount >= 0 && materialCount <= meshes.Length;
                if (!ready) { HideParts(entry); return; }
                for (int i = entry.Parts.Count - 1; i >= 0; i--)
                {
                    var part = entry.Parts[i];
                    var binding = GetBinding(entry, part, primary);
                    if (binding == Binding.Detached) { entry.Parts.RemoveAt(i); continue; }
                    if (binding == Binding.Unready) continue;
                    int slot = -1;
                    for (int j = 1; j < parts.Length; j++)
                        if (PanelReadiness.Alive(parts[j]) && parts[j].Pointer == part.Mesh.Pointer)
                        { slot = j; break; }
                    // Read existing fields: mesh/meshFilter getters can allocate Unity objects.
                    var renderer = part.Renderer;
                    bool used = slot > 0 && slot < materialCount && meshes[slot].vertexCount > 0 &&
                        part.Mesh.isActiveAndEnabled;
                    bool show = enabled && used;
                    // Suppress before clearing a force flag; apply force before enabling a part.
                    if (!show && renderer.enabled) renderer.enabled = false;
                    if (renderer.forceRenderingOff != forcedOff) renderer.forceRenderingOff = forcedOff;
                    if (show && !renderer.enabled) renderer.enabled = true;
                }
            }
            catch (Exception error)
            {
                entry.RetryAfter = Environment.TickCount64 + 1000;
                HideParts(entry);
                Report(error);
            }
            finally { entry.Busy = false; }
        }

        private static Binding GetBinding(Entry entry, Part part, Renderer primary)
        {
            // A managed wrapper does not keep the native component alive. Recheck both
            // components and their current binding before accessing any renderer flags.
            if (!PanelReadiness.Alive(entry.Text) || !PanelReadiness.Alive(part.Mesh) ||
                !PanelReadiness.Alive(part.Renderer)) return Binding.Detached;
            var source = part.Mesh.m_TextComponent;
            var renderer = part.Mesh.m_renderer;
            if (PanelReadiness.Alive(source) && source.Pointer != entry.Text.Pointer ||
                PanelReadiness.Alive(renderer) && renderer.Pointer != part.Renderer.Pointer ||
                PanelReadiness.Alive(primary) && primary.Pointer == part.Renderer.Pointer) return Binding.Detached;
            // A temporarily empty binding is not proof that the saved parts were destroyed.
            return PanelReadiness.Alive(source) && PanelReadiness.Alive(renderer) ? Binding.Attached : Binding.Unready;
        }

        private static void HideParts(Entry entry)
        {
            // One unready/destroyed component must not prevent hiding the other known parts.
            for (int i = entry.Parts.Count - 1; i >= 0; i--)
                try
                {
                    var part = entry.Parts[i];
                    var binding = PanelReadiness.Alive(entry.Text) ?
                        GetBinding(entry, part, entry.Text.m_renderer) : Binding.Detached;
                    if (binding == Binding.Detached) { entry.Parts.RemoveAt(i); continue; }
                    if (binding == Binding.Unready) continue;
                    try { if (!part.Renderer.forceRenderingOff) part.Renderer.forceRenderingOff = true; }
                    catch (Exception error) { Report(error); }
                    // A failed force flag must not prevent the independent enabled fallback.
                    binding = PanelReadiness.Alive(entry.Text) ?
                        GetBinding(entry, part, entry.Text.m_renderer) : Binding.Detached;
                    if (binding == Binding.Detached) { entry.Parts.RemoveAt(i); continue; }
                    if (binding == Binding.Unready) continue;
                    if (part.Renderer.enabled) part.Renderer.enabled = false;
                }
                catch (Exception error) { Report(error); }
        }

        private static void BeforeCameraCull(Camera camera)
        {
            if (!CanObserve || _stopRequested) return;
            _iterating = true;
            try
            {
                // All LateUpdates have finished. Do this before culling, not onPreRender,
                // so renderer visibility changes apply to this camera's current frame.
                foreach (var entry in Entries.Values) Synchronize(entry);
            }
            catch (Exception error) { Report(error); }
            finally { _iterating = false; }
        }

        public static void LateUpdate()
        {
            if (_mainThread == 0) _mainThread = Environment.CurrentManagedThreadId;
            if (Environment.CurrentManagedThreadId != _mainThread) return;
            if (_inCallback || _iterating) return;
            if (_stopRequested) { Stop(); return; }
            if (!_requested) return;
            if (!_running)
            {
                if (Environment.TickCount64 >= _nextStart) Start();
                if (!_running) return;
            }
            try
            {
                if (Environment.TickCount64 >= _nextMaintenance)
                {
                    _nextMaintenance = Environment.TickCount64 + 1000;
                    Removed.Clear();
                    // Synchronize marks dead entries individually; one bad Unity reference
                    // must not interrupt maintenance of every other label.
                    foreach (var pair in Entries)
                        if (pair.Value.Dead) Removed.Add(pair.Key);
                    foreach (var key in Removed) Entries.Remove(key);
                    Removed.Clear();
                    if (_discover)
                    {
                        _discover = false;
                        foreach (var owner in Object.FindObjectsOfType<FXNotifications>(true)) ObserveNotification(owner);
                        foreach (var owner in Object.FindObjectsOfType<FloatingNickname>(true)) ObserveNickname(owner);
                        foreach (var owner in Object.FindObjectsOfType<MissionSelector>(true)) ObserveHierarchy(owner);
                        foreach (var owner in Object.FindObjectsOfType<HostOnlyButton>(true)) ObserveHierarchy(owner);
                        foreach (var text in Object.FindObjectsOfType<TextMeshPro>(true)) ObserveText(text);
                    }
                }
                DrainPending();
                if (!_running || _stopRequested) return;
                // Also covers a timer hiding a message while its owner component is disabled.
                _iterating = true;
                foreach (var entry in Entries.Values) Synchronize(entry);
            }
            catch (Exception error) { _discover = true; Report(error); }
            finally { _iterating = false; }
        }

        public static void Reset()
        {
            // Persistent HUD objects survive scene changes; do not drop their subscriptions.
            _discover = true;
            _nextMaintenance = 0;
        }

        public static void Stop()
        {
            _requested = false;
            if (_inCallback || _iterating || (_mainThread != 0 && Environment.CurrentManagedThreadId != _mainThread))
            { _running = false; _stopRequested = true; return; }
            _stopRequested = false;
            DrainPending();
            _iterating = true;
            try { foreach (var entry in Entries.Values) Synchronize(entry); }
            finally { _iterating = false; _running = false; }
            try { Detach(); }
            catch (Exception error) { Report(error); }
            Entries.Clear();
            Removed.Clear();
            Pending.Clear();
            PendingWork.Clear();
        }

        private static void Detach()
        {
            try
            {
                if (_beforeCamera != null)
                {
                    Camera.onPreCull -= _beforeCamera;
                    _beforeCamera = null;
                }
            }
            finally
            {
                try
                {
                    if (_onTextChanged != null)
                    {
                        _textChanges.Remove(_onTextChanged);
                        _onTextChanged = null;
                        _textChanges = null;
                    }
                }
                finally
                {
                    if (_patches != null) { _patches.UnpatchSelf(); _patches = null; }
                }
            }
        }

        private static void Report(Exception error)
        {
            try
            {
                if (Environment.TickCount64 < _nextLog) return;
                _nextLog = Environment.TickCount64 + 30000;
                if (PanelReadiness.IsTemporary(error))
                    MelonLogger.Warning("Native text visibility not ready; retrying: " + error.Message);
                else MelonLogger.Error("Native text visibility correction failed: " + error);
            }
            catch { /* A shutting-down logger must not unwind a native TMP callback either. */ }
        }
    }
}
