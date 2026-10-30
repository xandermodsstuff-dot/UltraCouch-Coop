using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Each player's own V1 colours, chosen like weapon colours: a preset, or three custom colours (paint, metal parts,
    /// lights), each with a "metal" amount. They paint the body and gun arm the other player sees, the player's own
    /// first-person hands (the gun hand and every arm: Feedbacker, Knuckleblaster, whiplash), and the terminal's
    /// preview. They're kept in the player's own file (player1.json / player2.json), never the game's prefs.
    /// <para>V1's texture has no colour mask like the weapons' (the shader's CUSTOM_COLORS feature reads one), so one
    /// is worked out from the texture itself (<see cref="V1ColorMask"/>): blue paint, dark metal and yellow lights.</para>
    /// </summary>
    internal static class V1Colors
    {
        /// <summary>A V1 palette. Each colour's alpha is its metal amount, as in the game's weapon colours.</summary>
        public sealed class Palette
        {
            public string Name;
            public readonly Color[] Colors = new Color[3];

            public Palette(string name, Color paint, Color metal, Color lights)
            {
                this.Name = name;
                this.Colors[0] = paint;
                this.Colors[1] = metal;
                this.Colors[2] = lights;
            }
        }

        /// <summary>The presets on the terminal's page. The first is V1 as the game draws it (no recolouring).</summary>
        public static readonly Palette[] Presets =
        {
            new Palette("Standard", Color.white, Color.white, Color.white),
            new Palette("Crimson", new Color(0.8f, 0.1f, 0.1f, 0.2f), new Color(0.25f, 0.22f, 0.22f, 0.4f), new Color(1f, 0.85f, 0.2f, 0f)),
            new Palette("Verdant", new Color(0.15f, 0.7f, 0.2f, 0.2f), new Color(0.2f, 0.22f, 0.2f, 0.4f), new Color(1f, 0.45f, 0.1f, 0f)),
            new Palette("Gilded", new Color(1f, 0.75f, 0.2f, 0.8f), new Color(0.15f, 0.12f, 0.1f, 0.5f), new Color(0.3f, 0.9f, 1f, 0f)),
            new Palette("Ivory", new Color(0.95f, 0.93f, 0.88f, 0.1f), new Color(0.1f, 0.1f, 0.12f, 0.3f), new Color(1f, 0.2f, 0.2f, 0f)),
        };

        /// <summary>The colours a custom slot starts at: V1's own paint, metal and light colours (read from its texture).</summary>
        private static readonly Color[] OwnColors =
        {
            new Color(0.25f, 0.3f, 0.75f, 0f),
            new Color(0.2f, 0.2f, 0.22f, 0f),
            new Color(1f, 0.8f, 0.1f, 0f),
        };

        /// <summary>
        /// The "metal" look is the shader's reflection. V1's own material has it at full strength, which washes custom
        /// colours out to white; the weapons' custom-colour materials use about this.
        /// </summary>
        private const float ReflectionStrength = 0.35f;
        private const float ReflectionFalloff = 2f;

        private const string CustomKey = "v1Color.custom";
        private const string PresetKey = "v1Color.preset";

        private static readonly int CustomColor1 = Shader.PropertyToID("_CustomColor1");
        private static readonly int CustomColor2 = Shader.PropertyToID("_CustomColor2");
        private static readonly int CustomColor3 = Shader.PropertyToID("_CustomColor3");
        private static readonly int IdTex = Shader.PropertyToID("_IDTex");
        private static readonly int MainTex = Shader.PropertyToID("_MainTex");
        private static readonly int Reflection = Shader.PropertyToID("_ReflectionStrength");
        private static readonly int Falloff = Shader.PropertyToID("_ReflectionFalloff");
        private static readonly int EmissiveColor = Shader.PropertyToID("_EmissiveColor");

        /// <summary>Recoloured copies of V1's materials, made once per game run (original material -> copy).</summary>
        private static readonly Dictionary<Material, Material> Coloured = new Dictionary<Material, Material>();

        /// <summary>Bodies drawn with a player's colours: the players' own, and terminal previews.</summary>
        private static readonly List<KeyValuePair<Renderer, int>> Bodies = new List<KeyValuePair<Renderer, int>>();
        private static readonly Dictionary<Renderer, Material[]> OriginalMaterials = new Dictionary<Renderer, Material[]>();
        private static MaterialPropertyBlock block;

        public static bool IsCustom(int slot)
        {
            return PlayerStore.For(slot).TryGet(CustomKey, out JToken value) && value.Type == JTokenType.Boolean && value.Value<bool>();
        }

        public static void SetCustom(int slot, bool custom)
        {
            PlayerStore.For(slot).Set(CustomKey, custom);
            Refresh(slot);
        }

        public static int Preset(int slot)
        {
            return Mathf.Clamp(PlayerStore.For(slot).GetInt(PresetKey, 0), 0, Presets.Length - 1);
        }

        public static void SetPreset(int slot, int preset)
        {
            PlayerStore.For(slot).SetInt(PresetKey, Mathf.Clamp(preset, 0, Presets.Length - 1));
            Refresh(slot);
        }

        /// <summary>A player's custom colour 1-3 (alpha = metal).</summary>
        public static Color Custom(int slot, int number)
        {
            if (PlayerStore.For(slot).TryGet("v1Color." + number, out JToken value) && value is JArray array && array.Count == 4)
            {
                return new Color(array[0].Value<float>(), array[1].Value<float>(), array[2].Value<float>(), array[3].Value<float>());
            }
            return OwnColors[number - 1];
        }

        public static void SetCustomColor(int slot, int number, Color color)
        {
            PlayerStore.For(slot).Set("v1Color." + number, new JArray(Round(color.r), Round(color.g), Round(color.b), Round(color.a)));
            Refresh(slot);
        }

        private static float Round(float value)
        {
            return Mathf.Round(Mathf.Clamp01(value) * 1000f) / 1000f;
        }

        /// <summary>The colours a player's V1 is drawn with, or null for the game's own look.</summary>
        public static Palette Current(int slot)
        {
            if (IsCustom(slot))
            {
                return new Palette("Custom", Custom(slot, 1), Custom(slot, 2), Custom(slot, 3));
            }
            int preset = Preset(slot);
            return preset == 0 ? null : Presets[preset];
        }

        /// <summary>Split-screen started: each player's body takes their colours.</summary>
        public static void Begin(SplitSession session)
        {
            Bodies.Clear();
            OriginalMaterials.Clear();
            foreach (PlayerRig rig in session.Rigs)
            {
                Renderer body = BodyOf(rig.Root);
                if (body == null)
                {
                    continue;
                }
                if (rig.Slot == PlayerContext.P1 && body.sharedMaterial != null && body.sharedMaterial.GetTexture(MainTex) is Texture main)
                {
                    V1ColorMask.Make(main, out Color[] own);
                    own.CopyTo(OwnColors, 0);
                }
                foreach (Renderer part in BodyParts(rig.Root))
                {
                    Track(part, rig.Slot);
                }
                TrackArms(rig);
            }
        }

        /// <summary>A player's arms or guns were (re)built (their first frame, a pickup): the new hands take their colours.</summary>
        public static void ArmsRebuilt(Component builder)
        {
            SplitSession session = SplitSession.Current;
            if (session == null || builder == null)
            {
                return;
            }
            foreach (PlayerRig rig in session.Rigs)
            {
                if (rig?.Root != null && builder.transform.IsChildOf(rig.Root.transform))
                {
                    TrackArms(rig);
                }
            }
        }

        private static void TrackArms(PlayerRig rig)
        {
            // The arms and guns this replaces are gone.
            Bodies.RemoveAll(pair => pair.Key == null);
            List<Renderer> gone = null;
            foreach (Renderer renderer in OriginalMaterials.Keys)
            {
                if (renderer == null)
                {
                    (gone = gone ?? new List<Renderer>()).Add(renderer);
                }
            }
            gone?.ForEach(renderer => OriginalMaterials.Remove(renderer));
            foreach (Renderer part in ArmParts(rig.Root))
            {
                Track(part, rig.Slot);
            }
        }

        /// <summary>
        /// A player's first-person hands: everything with a texture under their arms (every fist and the whiplash),
        /// and the gun hand that comes with each weapon (only the revolvers show one). Not the whiplash's wire, the
        /// parry zone or effects (no texture, or a small tiled one).
        /// </summary>
        private static List<Renderer> ArmParts(GameObject root)
        {
            List<Renderer> parts = new List<Renderer>();
            FistControl fists = root.GetComponentInChildren<FistControl>(true);
            if (fists != null)
            {
                foreach (Renderer renderer in fists.GetComponentsInChildren<Renderer>(true))
                {
                    if ((renderer is SkinnedMeshRenderer || renderer is MeshRenderer) && renderer.sharedMaterial != null
                        && renderer.sharedMaterial.GetTexture(MainTex) is Texture main && main.width >= 128)
                    {
                        parts.Add(renderer);
                    }
                }
            }
            GunControl guns = root.GetComponentInChildren<GunControl>(true);
            if (guns != null)
            {
                foreach (SkinnedMeshRenderer renderer in guns.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (renderer.name == "RightArm")
                    {
                        parts.Add(renderer);
                    }
                }
            }
            return parts;
        }

        public static void End()
        {
            foreach (KeyValuePair<Renderer, int> body in Bodies)
            {
                if (body.Key != null && OriginalMaterials.TryGetValue(body.Key, out Material[] original))
                {
                    ClearBlocks(body.Key);
                    body.Key.sharedMaterials = original;
                }
            }
            Bodies.Clear();
            OriginalMaterials.Clear();
        }

        /// <summary>The materials a tracked body part had before it was recoloured, or null if it isn't tracked.</summary>
        public static Material[] OriginalOf(Renderer body)
        {
            return body != null && OriginalMaterials.TryGetValue(body, out Material[] original) ? original : null;
        }

        /// <summary>V1's body mesh under a player (or a copy of one).</summary>
        public static Renderer BodyOf(GameObject root)
        {
            foreach (SkinnedMeshRenderer renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer.name == "v1_mdl")
                {
                    return renderer;
                }
            }
            return null;
        }

        /// <summary>
        /// The third-person parts under a player (or a copy of one): the body, and the arm that holds the gun (a copy
        /// of it comes with each weapon), in hierarchy order.
        /// </summary>
        public static List<Renderer> BodyParts(GameObject root)
        {
            // Only under the third-person body (the first-person arms under the camera are also called RightArm).
            List<Renderer> parts = new List<Renderer>();
            Renderer body = BodyOf(root);
            if (body == null || body.transform.parent == null)
            {
                return parts;
            }
            foreach (SkinnedMeshRenderer renderer in body.transform.parent.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer.name == "v1_mdl" || renderer.name == "RightArm")
                {
                    parts.Add(renderer);
                }
            }
            return parts;
        }

        /// <summary>Draws a copy of a player's parts (the terminal's preview) with a player's colours.</summary>
        public static void TrackCopy(GameObject copy, GameObject source, int slot)
        {
            List<Renderer> copies = BodyParts(copy);
            List<Renderer> sources = BodyParts(source);
            for (int i = 0; i < copies.Count && i < sources.Count; i++)
            {
                TrackCopy(copies[i], sources[i], slot);
            }
        }

        /// <summary>Stops drawing a copy's parts with a player's colours (it's going away).</summary>
        public static void Untrack(GameObject copy)
        {
            if (copy != null)
            {
                foreach (Renderer part in BodyParts(copy))
                {
                    Untrack(part);
                }
            }
        }

        /// <summary>Draws a body part with a player's colours from now on (until split-screen ends or it's gone).</summary>
        private static void Track(Renderer body, int slot)
        {
            for (int i = Bodies.Count - 1; i >= 0; i--)
            {
                if (Bodies[i].Key == null || Bodies[i].Key == body)
                {
                    Bodies.RemoveAt(i);
                }
            }
            if (!OriginalMaterials.ContainsKey(body))
            {
                OriginalMaterials[body] = body.sharedMaterials;
            }
            Bodies.Add(new KeyValuePair<Renderer, int>(body, slot));
            Paint(body, slot);
        }

        private static void TrackCopy(Renderer copy, Renderer source, int slot)
        {
            OriginalMaterials[copy] = OriginalOf(source) ?? source.sharedMaterials;
            copy.sharedMaterials = OriginalMaterials[copy];
            Track(copy, slot);
        }

        private static void Untrack(Renderer body)
        {
            if (body == null)
            {
                return;
            }
            Bodies.RemoveAll(pair => pair.Key == body);
            OriginalMaterials.Remove(body);
        }

        private static void Refresh(int slot)
        {
            foreach (KeyValuePair<Renderer, int> body in Bodies)
            {
                if (body.Key != null && body.Value == slot)
                {
                    Paint(body.Key, slot);
                }
            }
        }

        /// <summary>
        /// Puts a player's colours on a body. The recoloured materials are shared by every body; each body's own
        /// colours go in its property block, so two players can wear different colours with the same materials.
        /// </summary>
        private static void Paint(Renderer body, int slot)
        {
            if (!OriginalMaterials.TryGetValue(body, out Material[] original))
            {
                return;
            }
            Palette palette = Current(slot);
            ClearBlocks(body);
            if (palette == null)
            {
                body.sharedMaterials = original;
                return;
            }
            Material[] materials = new Material[original.Length];
            for (int i = 0; i < original.Length; i++)
            {
                materials[i] = ColouredCopy(original[i]);
            }
            body.sharedMaterials = materials;
            block = block ?? new MaterialPropertyBlock();
            block.Clear();
            block.SetColor(CustomColor1, palette.Colors[0]);
            block.SetColor(CustomColor2, palette.Colors[1]);
            block.SetColor(CustomColor3, palette.Colors[2]);
            body.SetPropertyBlock(block);
            // The wings' glow is a light too.
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] != null && materials[i].HasProperty(EmissiveColor) && materials[i].IsKeywordEnabled("EMISSIVE"))
                {
                    MaterialPropertyBlock wing = new MaterialPropertyBlock();
                    body.GetPropertyBlock(wing, i);
                    wing.SetColor(CustomColor1, palette.Colors[0]);
                    wing.SetColor(CustomColor2, palette.Colors[1]);
                    wing.SetColor(CustomColor3, palette.Colors[2]);
                    wing.SetColor(EmissiveColor, new Color(palette.Colors[2].r, palette.Colors[2].g, palette.Colors[2].b, 1f));
                    body.SetPropertyBlock(wing, i);
                }
            }
        }

        private static void ClearBlocks(Renderer body)
        {
            body.SetPropertyBlock(null);
            for (int i = 0; i < body.sharedMaterials.Length; i++)
            {
                body.SetPropertyBlock(null, i);
            }
        }

        /// <summary>A copy of one of V1's materials that draws with custom colours (made once per material).</summary>
        private static Material ColouredCopy(Material original)
        {
            if (original == null)
            {
                return null;
            }
            if (Coloured.TryGetValue(original, out Material copy) && copy != null)
            {
                return copy;
            }
            copy = new Material(original) { name = original.name + " (split-screen colours)" };
            Texture main = original.GetTexture(MainTex);
            if (main != null)
            {
                copy.SetTexture(IdTex, V1ColorMask.Make(main, out Color[] _));
                copy.SetFloat(Reflection, ReflectionStrength);
                copy.SetFloat(Falloff, ReflectionFalloff);
                copy.EnableKeyword("CUSTOM_COLORS");
            }
            Coloured[original] = copy;
            return copy;
        }
    }
}
