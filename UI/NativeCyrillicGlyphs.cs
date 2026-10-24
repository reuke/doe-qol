using System;
using System.Collections.Generic;
using System.Globalization;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;
using UnityEngine.TextCore;
using Object = UnityEngine.Object;

namespace DoeQol.UI
{
    internal static class NativeCyrillicGlyphs
    {
        private static readonly Dictionary<int, TMP_FontAsset> Cache = new();
        private static readonly Dictionary<int, float> RetryAfter = new();
        private static readonly PanelReadiness Readiness = new();
        private const int Size = 1024;
        private const int Cell = 256;

        public static bool NeedsRetry(TMP_FontAsset source) => PanelReadiness.Alive(source) && RetryAfter.ContainsKey(source.GetInstanceID());

        public static bool Owns(TMP_FontAsset font)
        {
            if (!PanelReadiness.Alive(font)) return false;
            foreach (var cached in Cache.Values)
                if (PanelReadiness.Alive(cached) && cached.Pointer == font.Pointer) return true;
            return false;
        }

        public static TMP_FontAsset Get(TMP_FontAsset source)
        {
            if (!PanelReadiness.Alive(source) || source.name.StartsWith("DOE-QOL ", StringComparison.Ordinal)) return null;
            if (source.name.IndexOf("DEADJIM", StringComparison.OrdinalIgnoreCase) < 0 &&
                source.name.IndexOf("DwarvenStonecraft", StringComparison.OrdinalIgnoreCase) < 0 &&
                source.name.IndexOf("NotoSans", StringComparison.OrdinalIgnoreCase) < 0) return null;
            int id = source.GetInstanceID();
            if (Cache.TryGetValue(id, out var cached))
            {
                if (PanelReadiness.Alive(cached)) return cached;
                if (ReferenceEquals(cached, null) && (!RetryAfter.TryGetValue(id, out float next) || Time.unscaledTime < next)) return null;
            }
            Cache[id] = null;
            RetryAfter.Remove(id);
            TMP_FontAsset font = null;
            Texture2D atlas = null;
            Material material = null;
            try
            {
                var lookup = source.characterLookupTable;
                // Noto's capital I has serifs; its lowercase l is a plain, dotless stem.
                uint stemCode = source.name.IndexOf("NotoSans", StringComparison.OrdinalIgnoreCase) >= 0 ? (uint)'l' : 'I';
                if (!lookup.TryGetValue(0x42Cu, out var upper) || !lookup.TryGetValue(0x44Cu, out var lower) ||
                    !lookup.TryGetValue(stemCode, out var stem)) return null;
                var leftUpper = upper.glyph;
                var leftLower = lower.glyph;
                var right = stem.glyph;
                // The shipped fonts use a single page. Never sample an unrelated page.
                if (leftUpper.atlasIndex != right.atlasIndex || leftLower.atlasIndex != right.atlasIndex) return null;
                var texture = source.atlasTextures[right.atlasIndex];
                var pixels = ReadPixels(texture);
                var output = new Il2CppStructArray<Color32>(Size * Size);
                int padding = source.atlasPadding;
                font = Object.Instantiate(source);
                font.name = "DOE-QOL " + source.name + " Cyrillic supplement";
                font.hideFlags = HideFlags.HideAndDontSave;
                font.atlasPopulationMode = AtlasPopulationMode.Static;
                font.glyphTable = new Il2CppSystem.Collections.Generic.List<Glyph>();
                font.characterTable = new Il2CppSystem.Collections.Generic.List<TMP_Character>();
                font.fallbackFontAssetTable = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
                font.m_FontFeatureTable = new TMP_FontFeatureTable();
                float slant = StemSlant(right.glyphRect, pixels, texture.width);
                var bakedCharacters = new HashSet<uint>();
                foreach (var character in source.characterTable) bakedCharacters.Add(character.unicode);
                uint[] missing = { 0x401, 0x451, 0x42B, 0x44B, 0x42D, 0x44D, 0x42A, 0x44A };
                for (int i = 0; i < missing.Length; i++)
                {
                    uint code = missing[i];
                    // The lookup can also cache characters resolved from a regular fallback.
                    if (bakedCharacters.Contains(code)) continue;
                    int x = i % 4 * Cell + padding, y = i / 4 * Cell + padding;
                    if (code == 0x42B || code == 0x44B)
                        Add(font, code, (uint)i + 1, code == 0x42B ? leftUpper : leftLower, right,
                            pixels, texture.width, texture.height, output, padding, x, y);
                    else
                    {
                        // Latin E-diaeresis is the same glyph as Cyrillic Yo in these fonts.
                        // Ukrainian Ye supplies the curved body and middle bar for reversed E.
                        uint part = code == 0x401 ? 0xCBu : code == 0x451 ? 0xEBu :
                            code == 0x42D ? 0x404u : code == 0x44D ? 0x454u :
                            code == 0x42A ? 0x42Cu : 0x44Cu;
                        if (!lookup.TryGetValue(part, out var character) || character.glyph.atlasIndex != right.atlasIndex)
                            throw new InvalidOperationException("Missing native glyph part U+" + part.ToString("X4", CultureInfo.InvariantCulture));
                        var glyph = character.glyph;
                        var metrics = glyph.metrics;
                        int w = glyph.glyphRect.width, h = glyph.glyphRect.height;
                        bool hardSign = code == 0x42A || code == 0x44A;
                        int extension = hardSign ? Mathf.CeilToInt(metrics.height * 0.22f) : 0;
                        Copy(glyph.glyphRect, 1, x + extension, y, padding, pixels, texture.width, texture.height,
                            output, code == 0x42D || code == 0x44D, slant);
                        if (hardSign)
                        {
                            if (!lookup.TryGetValue((uint)'T', out var cap) || cap.glyph.atlasIndex != right.atlasIndex)
                                throw new InvalidOperationException("Missing native T for hard sign.");
                            var t = cap.glyph;
                            float scale = metrics.height / t.metrics.height;
                            int cut = Mathf.FloorToInt(t.glyphRect.height * 0.7f);
                            var bar = new GlyphRect(t.glyphRect.x, t.glyphRect.y + cut,
                                Mathf.CeilToInt(t.glyphRect.width * 0.65f), t.glyphRect.height - cut);
                            // T's left arm joins the existing soft-sign stem; its cropped stem
                            // lies inside that stem, so no rectangular cut edge remains visible.
                            float stemX = StemCenter(glyph.glyphRect, pixels, texture.width, 0.8f);
                            float capX = StemCenter(t.glyphRect, pixels, texture.width, 0.5f) + slant * t.glyphRect.height * 0.3f;
                            int dx = Mathf.RoundToInt(extension + stemX - capX * scale);
                            int dy = Mathf.RoundToInt((t.metrics.horizontalBearingY - t.metrics.height + cut) * scale -
                                (metrics.horizontalBearingY - metrics.height));
                            float split = StemCenter(t.glyphRect, pixels, texture.width, 0.5f) +
                                slant * (cut - t.glyphRect.height * 0.5f);
                            Copy(bar, scale, x + dx, y + dy, padding, pixels, texture.width, texture.height,
                                output, slant: slant, clipRight: split);
                            w += extension;
                            metrics = new GlyphMetrics(metrics.width + extension, metrics.height,
                                metrics.horizontalBearingX, metrics.horizontalBearingY, metrics.horizontalAdvance + extension);
                        }
                        Register(font, code, (uint)i + 1, metrics, new GlyphRect(x, y, w, h), glyph.scale, padding);
                    }
                }
                atlas = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
                atlas.name = font.name + " atlas";
                atlas.hideFlags = HideFlags.HideAndDontSave;
                atlas.filterMode = FilterMode.Bilinear;
                atlas.wrapMode = TextureWrapMode.Clamp;
                atlas.SetPixels32(output);
                atlas.Apply(false, false);
                material = new Material(source.material);
                material.hideFlags = HideFlags.HideAndDontSave;
                material.mainTexture = atlas;
                material.SetFloat("_TextureWidth", Size);
                material.SetFloat("_TextureHeight", Size);
                font.material = material;
                font.atlasWidth = font.atlasHeight = Size;
                font.atlasTextures = new[] { atlas };
                font.m_AtlasTexture = atlas;
                font.m_AtlasTextureIndex = 0;
                font.m_GlyphLookupDictionary = null;
                font.m_CharacterLookupDictionary = null;
                font.ReadFontAssetDefinition();
                Cache[id] = font;
                MelonLogger.Msg(source.name + ": added native-style ЁёЪъЫыЭэ glyphs; original font and glyphs unchanged.");
                return font;
            }
            catch (Exception exception)
            {
                if (PanelReadiness.Alive(font)) Object.Destroy(font);
                if (PanelReadiness.Alive(material)) Object.Destroy(material);
                if (PanelReadiness.Alive(atlas)) Object.Destroy(atlas);
                if (Readiness.Retry(exception, "Native Cyrillic atlas")) RetryAfter[id] = Time.unscaledTime + 5;
                else MelonLogger.Warning("Cannot compose native Cyrillic glyphs: " + exception.Message);
                return null;
            }
        }

        private static void Add(TMP_FontAsset font, uint unicode, uint index, Glyph left, Glyph stem,
            Il2CppStructArray<Color32> source, int width, int height, Il2CppStructArray<Color32> target, int padding, int x, int y)
        {
            var lm = left.metrics;
            var rm = stem.metrics;
            // Scale a native dotless stem to the soft sign's height in either case.
            float scale = lm.height / rm.height;
            int gap = Math.Max(2, Mathf.RoundToInt(lm.height * 0.025f));
            int dx = Mathf.RoundToInt(lm.horizontalAdvance + gap + rm.horizontalBearingX * scale - lm.horizontalBearingX);
            int dy = Mathf.RoundToInt((rm.horizontalBearingY - rm.height) * scale - (lm.horizontalBearingY - lm.height));
            int glyphWidth = Math.Max(left.glyphRect.width, dx + Mathf.CeilToInt(stem.glyphRect.width * scale));
            int glyphHeight = Math.Max(left.glyphRect.height, dy + Mathf.CeilToInt(stem.glyphRect.height * scale));
            if (dy < -padding)
                throw new InvalidOperationException("Composite glyph exceeds its atlas cell.");
            Copy(left.glyphRect, 1, x, y, padding, source, width, height, target);
            Copy(stem.glyphRect, scale, x + dx, y + dy, padding, source, width, height, target);
            var metrics = new GlyphMetrics(Math.Max(lm.width, dx + rm.width * scale), lm.height,
                lm.horizontalBearingX, lm.horizontalBearingY, lm.horizontalAdvance + gap + rm.horizontalAdvance * scale);
            Register(font, unicode, index, metrics, new GlyphRect(x, y, glyphWidth, glyphHeight), left.scale, padding);
        }

        private static void Register(TMP_FontAsset font, uint unicode, uint index, GlyphMetrics metrics, GlyphRect rect, float scale, int padding)
        {
            if (rect.width + padding * 2 >= Cell || rect.height + padding * 2 >= Cell)
                throw new InvalidOperationException("Composite glyph exceeds its atlas cell.");
            var glyph = new Glyph(index, metrics, rect, scale, 0);
            font.glyphTable.Add(glyph);
            font.characterTable.Add(new TMP_Character(unicode, font, glyph));
        }

        private static float StemCenter(GlyphRect rect, Il2CppStructArray<Color32> source, int width, float fraction)
        {
            int y = rect.y + Mathf.RoundToInt((rect.height - 1) * fraction);
            int first = -1, last = -1;
            for (int x = 0; x < rect.width; x++)
                if (source[y * width + rect.x + x].a >= 128)
                { if (first < 0) first = x; last = x; }
            return first < 0 ? rect.width * 0.5f : (first + last) * 0.5f;
        }

        private static float StemSlant(GlyphRect rect, Il2CppStructArray<Color32> source, int width) =>
            (StemCenter(rect, source, width, 0.75f) - StemCenter(rect, source, width, 0.25f)) / (rect.height * 0.5f);

        private static void Copy(GlyphRect rect, float scale, int x, int y, int padding,
            Il2CppStructArray<Color32> source, int width, int height, Il2CppStructArray<Color32> target,
            bool mirror = false, float slant = 0, float clipRight = float.PositiveInfinity)
        {
            int w = Mathf.CeilToInt(rect.width * scale), h = Mathf.CeilToInt(rect.height * scale);
            for (int py = -padding; py < h + padding; py++)
                for (int px = -padding; px < w + padding; px++)
                {
                    int tx = x + px, ty = y + py;
                    if (tx < 0 || tx >= Size || ty < 0 || ty >= Size) continue;
                    float sx = rect.x + (px + 0.5f) / scale - 0.5f;
                    float sy = rect.y + (py + 0.5f) / scale - 0.5f;
                    // Mirror the upright shape, then restore the original italic direction.
                    if (mirror) sx = rect.x + rect.width - 1 - (sx - rect.x) +
                        2 * slant * (sy - rect.y - (rect.height - 1) * 0.5f);
                    // Split T through its stem, inside the existing soft-sign stem. This
                    // prevents its right arm from protruding from the top of the hard sign.
                    if (sx - rect.x > clipRight + slant * (sy - rect.y)) continue;
                    if (sx < rect.x - padding || sx >= rect.x + rect.width + padding - 1 ||
                        sy < rect.y - padding || sy >= rect.y + rect.height + padding - 1) continue;
                    int ix = Mathf.Clamp(Mathf.FloorToInt(sx), 0, width - 2);
                    int iy = Mathf.Clamp(Mathf.FloorToInt(sy), 0, height - 2);
                    float bottom = Mathf.Lerp(source[iy * width + ix].a, source[iy * width + ix + 1].a, sx - ix);
                    float top = Mathf.Lerp(source[(iy + 1) * width + ix].a, source[(iy + 1) * width + ix + 1].a, sx - ix);
                    // Preserve the SDF edge at 0.5, correcting distance after scaling the stem.
                    byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(128 + (Mathf.Lerp(bottom, top, sy - iy) - 128) * scale), 0, 255);
                    int at = ty * Size + tx;
                    if (alpha > target[at].a) target[at] = new Color32(255, 255, 255, alpha);
                }
        }

        private static Il2CppStructArray<Color32> ReadPixels(Texture2D source)
        {
            if (source.isReadable) return source.GetPixels32();
            var previous = RenderTexture.active;
            var temp = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Texture2D readable = null;
            try
            {
                Graphics.Blit(source, temp);
                RenderTexture.active = temp;
                readable = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, true);
                readable.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
                readable.Apply(false, false);
                return readable.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(temp);
                if (readable) Object.Destroy(readable);
            }
        }
    }
}
