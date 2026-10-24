using System;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoeQol.UI
{
    internal static class UiFonts
    {
        private static TMP_FontAsset _font;
        private static TMP_FontAsset _borrowedFont;
        private static TMP_FontAsset _failedFont;
        private static float _nextAttempt;
        public static bool Owns(TMP_FontAsset font) => PanelReadiness.Alive(font) && PanelReadiness.Alive(_font) &&
            font.Pointer == _font.Pointer;

        public static TMP_FontAsset Get()
        {
            if (PanelReadiness.Alive(_font)) return _font;
            _font = null;
            var original = _borrowedFont;
            try
            {
                if (!PanelReadiness.Alive(original)) original = null;
                if (Time.unscaledTime < _nextAttempt) return original;
                _nextAttempt = Time.unscaledTime + 10;
                original = _borrowedFont = TMP_Settings.defaultFontAsset;
                if (!ReleaseFailedFont()) return original;
                if (!original) { _nextAttempt = 0; return null; }
                var source = original.sourceFontFile;
                if (!source && original.fallbackFontAssetTable != null)
                    foreach (var fallback in original.fallbackFontAssetTable)
                        if (fallback && fallback.sourceFontFile) { source = fallback.sourceFontFile; break; }
                if (!source) return original;
                var font = _failedFont = TMP_FontAsset.CreateFontAsset(source);
                if (!font) return original;
                font.name = "DOE-QOL Cyrillic";
                font.hideFlags = HideFlags.HideAndDontSave;
                const string alphabet = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя";
                string characters = alphabet;
                for (char c = ' '; c <= '~'; c++) characters += c;
                font.isMultiAtlasTexturesEnabled = true;
                bool populated = font.TryAddCharacters(characters, out string missing);
                if (!populated || !string.IsNullOrEmpty(missing) || !font.HasCharacters(characters))
                {
                    ReleaseFailedFont();
                    MelonLogger.Warning("Required UI font glyphs not ready; retrying: " +
                        (string.IsNullOrEmpty(missing) ? "TMP population did not complete." : missing));
                    return original;
                }
                bool symbols = font.TryAddCharacters(" —–→«»№", out string missingSymbols);
                if (!font.HasCharacters(characters) || !symbols && string.IsNullOrEmpty(missingSymbols))
                {
                    ReleaseFailedFont();
                    MelonLogger.Warning("UI font atlas preparation did not complete; retrying.");
                    return original;
                }
                _font = font;
                _failedFont = null;
                try
                {
                    if (symbols && string.IsNullOrEmpty(missingSymbols))
                        MelonLogger.Msg("UI font atlas populated: full Russian alphabet, ASCII and UI symbols.");
                    else MelonLogger.Warning("UI font has full Russian/ASCII coverage; optional symbols missing: " + missingSymbols);
                }
                catch { /* Logging cannot invalidate a published font or unwind native callbacks. */ }
                return _font;
            }
            catch (Exception exception)
            {
                ReleaseFailedFont();
                Report(exception);
                return original;
            }
        }

        // Only pass a mod-owned root. Traverse once when the font changes, never every frame.
        public static bool Refresh(GameObject root, ref TMP_FontAsset appliedFont)
        {
            if (!PanelReadiness.Alive(root) || Owns(appliedFont)) return false;
            var font = Get();
            if (!PanelReadiness.Alive(font) ||
                PanelReadiness.Alive(appliedFont) && appliedFont.Pointer == font.Pointer) return false;
            foreach (var label in root.GetComponentsInChildren<TMP_Text>(true))
                if (PanelReadiness.Alive(label)) label.font = font;
            // Retain the old marker if any assignment throws, so the owner retries all labels.
            appliedFont = font;
            return true;
        }

        private static bool ReleaseFailedFont()
        {
            try
            {
                if (!PanelReadiness.Alive(_failedFont)) { _failedFont = null; return true; }
                // CreateFontAsset creates these assets. The source font/default asset is borrowed.
                var material = _failedFont.material;
                var atlases = _failedFont.atlasTextures;
                bool released = true;
                if (atlases != null)
                    foreach (var atlas in atlases) released &= DestroyOwned(atlas);
                released &= DestroyOwned(material);
                if (!released || !DestroyOwned(_failedFont)) return false;
                _failedFont = null;
                return true;
            }
            catch (Exception error) { Report(error); return false; }
        }

        private static bool DestroyOwned(Object value)
        {
            try { if (PanelReadiness.Alive(value)) Object.Destroy(value); return true; }
            catch (Exception error) { Report(error); return false; }
        }

        private static void Report(Exception error)
        {
            try
            {
                if (PanelReadiness.IsTemporary(error)) MelonLogger.Warning("UI font not ready; retrying: " + error.Message);
                else MelonLogger.Error("Cannot prepare UI font atlas: " + error);
            }
            catch { /* A shutting-down logger must not interrupt cleanup or native text. */ }
        }
    }
}
