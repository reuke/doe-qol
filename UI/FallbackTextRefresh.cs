using System;
using System.Collections.Generic;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoeQol.UI
{
    // Fallback lookup changes do not invalidate TMP's already parsed character references.
    // Drain independently of the Russian feature, including its deferred Stop/cleanup.
    internal static class FallbackTextRefresh
    {
        private sealed class Entry
        {
            public TMP_Text Text;
            public long RetryAfter;
        }

        private static readonly Dictionary<IntPtr, TMP_FontAsset> Fonts = new();
        private static readonly Dictionary<IntPtr, Entry> Texts = new();
        private static readonly List<TMP_FontAsset> Batch = new();
        private static readonly HashSet<IntPtr> Changed = new(), Visited = new();
        private static readonly List<IntPtr> Removed = new();
        private static long _nextScan, _nextLog;
        private static bool _busy, _stopping;

        public static void Request(TMP_FontAsset font)
        {
            if (!_stopping && PanelReadiness.Alive(font)) Fonts[font.Pointer] = font;
        }

        public static void LateUpdate()
        {
            if (_busy || _stopping) return;
            _busy = true;
            try
            {
                if (Fonts.Count > 0 && Environment.TickCount64 >= _nextScan) Discover();
                Removed.Clear();
                foreach (var pair in Texts)
                {
                    if (_stopping) break;
                    var entry = pair.Value;
                    if (Environment.TickCount64 < entry.RetryAfter) continue;
                    try
                    {
                        var text = entry.Text;
                        if (PanelReadiness.Alive(text))
                        {
                            // Do not assign text/font or render an inactive/uninitialized label.
                            // Native OnEnable will finish the invalidated inactive geometry.
                            text.m_havePropertiesChanged = true;
                            if (text.m_isAwake && text.isActiveAndEnabled) text.SetAllDirty();
                        }
                    }
                    catch (Exception error)
                    {
                        Report(error);
                        if (PanelReadiness.IsTemporary(error))
                        { entry.RetryAfter = Environment.TickCount64 + 1000; continue; }
                    }
                    Removed.Add(pair.Key);
                }
                foreach (var key in Removed) Texts.Remove(key);
                Removed.Clear();
            }
            catch (Exception error) { Report(error); }
            finally
            {
                _busy = false;
                if (_stopping) Stop();
            }
        }

        private static void Discover()
        {
            Batch.Clear();
            bool retry = false;
            try
            {
                Batch.AddRange(Fonts.Values);
                Fonts.Clear();
                Changed.Clear();
                foreach (var font in Batch)
                    if (PanelReadiness.Alive(font)) Changed.Add(font.Pointer);
                if (Changed.Count == 0) return;
                // One discovery per coalesced change batch, not a steady scene search.
                foreach (var text in Object.FindObjectsOfType<TMP_Text>(true))
                    try
                    {
                        if (!PanelReadiness.Alive(text) || !Affected(text)) continue;
                        if (!Texts.TryGetValue(text.Pointer, out var entry))
                            Texts.Add(text.Pointer, entry = new Entry());
                        entry.Text = text;
                        entry.RetryAfter = 0;
                    }
                    catch (Exception error)
                    {
                        retry |= PanelReadiness.IsTemporary(error);
                        Report(error);
                    }
            }
            catch (Exception error)
            {
                retry = PanelReadiness.IsTemporary(error);
                if (!retry) Fonts.Clear();
                Report(error);
            }
            finally
            {
                _nextScan = retry ? Environment.TickCount64 + 1000 : 0;
                if (retry)
                {
                    foreach (var font in Batch) Request(font);
                }
                Batch.Clear();
                Changed.Clear();
                Visited.Clear();
            }
        }

        private static bool Affected(TMP_Text text)
        {
            Visited.Clear();
            if (UsesChangedFont(text.font)) return true;
            // TMP also searches global fallbacks and its default after the local chain.
            var globals = TMP_Settings.fallbackFontAssets;
            if (globals != null)
                foreach (var font in globals) if (UsesChangedFont(font)) return true;
            if (UsesChangedFont(TMP_Settings.defaultFontAsset)) return true;
            // Named fonts/styles can reach assets outside the primary font's fallback graph.
            // Keep their refresh conservative, including a previously entirely missing run.
            string content = text.richText ? text.text : null;
            return content != null && (content.IndexOf("<font", StringComparison.OrdinalIgnoreCase) >= 0 ||
                content.IndexOf("<style", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool UsesChangedFont(TMP_FontAsset font)
        {
            if (!PanelReadiness.Alive(font) || !Visited.Add(font.Pointer)) return false;
            if (Changed.Contains(font.Pointer)) return true;
            var fallbacks = font.fallbackFontAssetTable;
            if (fallbacks != null)
                foreach (var fallback in fallbacks) if (UsesChangedFont(fallback)) return true;
            var weights = font.fontWeightTable;
            if (weights != null)
                foreach (var weight in weights)
                    if (UsesChangedFont(weight.regularTypeface) || UsesChangedFont(weight.italicTypeface)) return true;
            return false;
        }

        public static void Stop()
        {
            _stopping = true;
            if (_busy) return;
            Fonts.Clear(); Texts.Clear(); Batch.Clear(); Changed.Clear(); Visited.Clear(); Removed.Clear();
        }

        private static void Report(Exception error)
        {
            try
            {
                if (PanelReadiness.IsTemporary(error))
                {
                    if (Environment.TickCount64 < _nextLog) return;
                    _nextLog = Environment.TickCount64 + 30000;
                    MelonLogger.Warning("Fallback text refresh not ready; retrying: " + error.Message);
                }
                else MelonLogger.Error("Fallback text refresh failed: " + error);
            }
            catch { /* Never unwind a Unity frame through diagnostics. */ }
        }
    }
}
