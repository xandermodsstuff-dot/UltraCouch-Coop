using System.Collections.Generic;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Works out a colour mask for one of V1's textures (its body, wings and arms), like the ones the game's weapons
    /// have drawn by hand. The shader's custom-colour feature draws a masked texel as its chosen colour times the
    /// mask's alpha (the base texture isn't used there), so: red marks the paint (colour 1), green the dark metal parts
    /// (colour 2), blue the lights (colour 3), and alpha carries the texture's own shading of that part, scaled so its
    /// bright end is 1. The paint is whatever colour most of the texture's coloured texels have: blue on V1 and the
    /// Feedbacker, red on the Knuckleblaster, green on the whiplash. Made from the game's own texture each run;
    /// nothing of the game's is stored.
    /// </summary>
    internal static class V1ColorMask
    {
        private sealed class Result
        {
            public Texture2D Mask;
            public Color[] Native;
        }

        private static readonly Dictionary<Texture, Result> Made = new Dictionary<Texture, Result>();

        /// <summary>Measured: a masked texel shows alpha * (Floor + (1 - Floor) * colour), so black paint is dark grey.</summary>
        private const float Floor = 0.19f;

        /// <summary>The mask for a texture, and the colours each part has in it (alpha 0): drawn with those, V1 looks as usual.</summary>
        public static Texture2D Make(Texture source, out Color[] native)
        {
            if (!Made.TryGetValue(source, out Result result) || result.Mask == null)
            {
                result = Build(source);
                Made[source] = result;
            }
            native = result.Native;
            return result.Mask;
        }

        /// <summary>How far the paint's hue may wander (degrees) and still count as paint.</summary>
        private const float PaintHueRange = 40f;

        /// <summary>
        /// Which colour a texel takes: 0 paint (near the texture's paint hue), 1 metal, 2 lights (bright yellow that
        /// isn't the paint), -1 none (it keeps the texture's colour).
        /// </summary>
        private static int Classify(float hue, float s, float value, float paintHue)
        {
            bool paintHued = HueDistance(hue, paintHue) <= PaintHueRange;
            if (!paintHued && hue >= 20f && hue <= 70f && s > 0.45f && value > 0.45f)
            {
                return 2;
            }
            if (paintHued && s > 0.3f && value > 0.12f)
            {
                return 0;
            }
            if (value < 0.45f && s < 0.45f)
            {
                return 1;
            }
            return -1;
        }

        private static float HueDistance(float a, float b)
        {
            float d = Mathf.Abs(a - b) % 360f;
            return d > 180f ? 360f - d : d;
        }

        /// <summary>The hue most of the coloured texels have (the paint), from a histogram in 10 degree steps.</summary>
        private static float PaintHue(float[] hues, float[] sats, float[] values)
        {
            float[] bins = new float[36];
            for (int i = 0; i < hues.Length; i++)
            {
                if (sats[i] > 0.3f && values[i] > 0.15f)
                {
                    bins[(int)(hues[i] / 10f) % 36] += sats[i];
                }
            }
            int best = 0;
            float bestWeight = -1f;
            for (int b = 0; b < 36; b++)
            {
                float weight = bins[(b + 35) % 36] + bins[b] + bins[(b + 1) % 36];
                if (weight > bestWeight)
                {
                    bestWeight = weight;
                    best = b;
                }
            }
            return best * 10f + 5f;
        }

        private static Result Build(Texture source)
        {
            Texture2D readable = TextureReadback.Readable(source);
            Color[] pixels = readable.GetPixels();
            Object.Destroy(readable);
            int[] kind = new int[pixels.Length];
            float[] hue = new float[pixels.Length];
            float[] sat = new float[pixels.Length];
            float[] value = new float[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color.RGBToHSV(pixels[i], out float h, out sat[i], out value[i]);
                hue[i] = h * 360f;
            }
            float paintHue = PaintHue(hue, sat, value);
            List<float>[] values = { new List<float>(), new List<float>(), new List<float>() };
            for (int i = 0; i < pixels.Length; i++)
            {
                kind[i] = Classify(hue[i], sat[i], value[i], paintHue);
                if (kind[i] >= 0)
                {
                    values[kind[i]].Add(value[i]);
                }
            }
            // Each part's bright end (95th percentile) is shading 1.
            float[] bright = new float[3];
            for (int k = 0; k < 3; k++)
            {
                values[k].Sort();
                bright[k] = values[k].Count > 0 ? Mathf.Max(0.05f, values[k][(int)(values[k].Count * 0.95f)]) : 1f;
            }
            Color32[] maskPixels = new Color32[pixels.Length];
            Vector3[] sums = new Vector3[3];
            float[] weights = new float[3];
            for (int i = 0; i < pixels.Length; i++)
            {
                int k = kind[i];
                if (k < 0)
                {
                    maskPixels[i] = new Color32(0, 0, 0, 0);
                    continue;
                }
                float shade = Mathf.Clamp01(value[i] / bright[k]);
                maskPixels[i] = new Color32(k == 0 ? (byte)255 : (byte)0, k == 1 ? (byte)255 : (byte)0, k == 2 ? (byte)255 : (byte)0, (byte)Mathf.RoundToInt(shade * 255f));
                // The part's own colour: each texel's colour over its shading, weighted toward the bright ones.
                if (shade > 0.2f)
                {
                    Color c = pixels[i];
                    sums[k] += new Vector3(c.r, c.g, c.b) * shade;
                    weights[k] += shade * shade;
                }
            }
            Color[] native = new Color[3];
            for (int k = 0; k < 3; k++)
            {
                Vector3 average = weights[k] > 0f ? sums[k] / weights[k] : Vector3.one;
                average = (average - Vector3.one * Floor) / (1f - Floor);
                native[k] = new Color(Mathf.Clamp01(average.x), Mathf.Clamp01(average.y), Mathf.Clamp01(average.z), 0f);
            }
            bool mips = source.mipmapCount > 1;
            Texture2D mask = new Texture2D(source.width, source.height, TextureFormat.RGBA32, mips, true)
            {
                name = source.name + " (split-screen colour mask)",
                filterMode = source.filterMode,
                wrapMode = source.wrapMode,
            };
            mask.SetPixels32(maskPixels);
            mask.Apply(mips, true);
            Plugin.Log.LogInfo($"V1 colours: mask for {source.name} ({source.width}x{source.height}): paint (hue {paintHue:F0}) {values[0].Count}, metal {values[1].Count}, lights {values[2].Count} texels; own colours {native[0]:F2}, {native[1]:F2}, {native[2]:F2}");
            return new Result { Mask = mask, Native = native };
        }
    }

    /// <summary>Reads any texture back from the GPU (game textures aren't CPU-readable).</summary>
    internal static class TextureReadback
    {
        public static Texture2D Readable(Texture texture)
        {
            RenderTexture rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            Graphics.Blit(texture, rt);
            RenderTexture.active = rt;
            Texture2D copy = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            copy.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            return copy;
        }
    }
}
