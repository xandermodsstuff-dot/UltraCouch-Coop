using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace UltrakillSplitscreen
{
    /// <summary>Test bridge commands for V1 colours: what a model is drawn with.</summary>
    internal static class DevColorCommands
    {
        public static void Register()
        {
            DevBridge.Register("mats", args =>
            {
                // mats <player>|<path>: every renderer under that player's third-person body (or an object), with
                // each material's shader, keywords and property values.
                Transform root;
                if (args.Length == 1 && int.TryParse(args[0], out int player))
                {
                    PlayerRig rig = SplitSession.Current?.Rigs[player - 1] ?? throw new InvalidOperationException("not split");
                    root = rig.Root.GetComponentInChildren<PlayerAnimations>(true).transform;
                }
                else
                {
                    string path = string.Join(" ", args);
                    root = Resources.FindObjectsOfTypeAll<Transform>().FirstOrDefault(t => t.gameObject.scene.IsValid() && Dump.PathOf(t) == path)
                        ?? throw new ArgumentException("not found: " + path);
                }
                return root.GetComponentsInChildren<Renderer>(true).Select(r => new
                {
                    path = Dump.PathOf(r.transform),
                    type = r.GetType().Name,
                    on = r.enabled && r.gameObject.activeInHierarchy,
                    layer = r.gameObject.layer,
                    block = r.HasPropertyBlock(),
                    materials = r.sharedMaterials.Select(Describe).ToArray(),
                }).ToArray();
            });
            DevBridge.Register("texdump", args =>
            {
                // texdump <player>|gun <material index> <texture property> <png path>: saves a texture of that player's
                // V1 body (or of player 1's revolver's custom-colour material) as a picture (copied through the GPU,
                // so unreadable textures work too).
                PlayerRig rig = SplitSession.Current?.Rigs[args[0] == "gun" ? 0 : int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                Material material = args[0] == "gun"
                    ? rig.Root.GetComponentsInChildren<GunColorGetter>(true).First().coloredMaterials[int.Parse(args[1])]
                    : rig.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "v1_mdl").sharedMaterials[int.Parse(args[1])];
                Texture texture = material.GetTexture(args[2]) ?? throw new ArgumentException("no texture");
                string path = string.Join(" ", args.Skip(3));
                System.IO.File.WriteAllBytes(path, TextureReadback.Readable(texture).EncodeToPNG());
                return new { texture = texture.name, texture.width, texture.height, path };
            });
            DevBridge.Register("gunmats", args =>
            {
                // gunmats: each weapon colour getter under player 1, with its coloured materials (custom colours).
                PlayerRig rig = SplitSession.Current?.P1 ?? throw new InvalidOperationException("not split");
                return rig.Root.GetComponentsInChildren<GunColorGetter>(true).Take(3).Select(g => new
                {
                    path = Dump.PathOf(g.transform),
                    g.weaponNumber,
                    g.altVersion,
                    colored = g.coloredMaterials.Select(Describe).ToArray(),
                }).ToArray();
            });
            DevBridge.Register("v1color", args =>
            {
                // v1color <player> [preset <n> | custom on|off | color <1-3> <r> <g> <b> <metal>]: a player's V1
                // colours, as the terminal page sets them; with no change, what they are now.
                int slot = int.Parse(args[0]) - 1;
                if (args.Length > 1)
                {
                    switch (args[1])
                    {
                        case "preset":
                            V1Colors.SetPreset(slot, int.Parse(args[2]));
                            break;
                        case "custom":
                            V1Colors.SetCustom(slot, args[2] == "on");
                            break;
                        case "color":
                            V1Colors.SetCustomColor(slot, int.Parse(args[2]), new Color(float.Parse(args[3]), float.Parse(args[4]), float.Parse(args[5]), float.Parse(args[6])));
                            break;
                        default:
                            throw new ArgumentException("preset, custom or color");
                    }
                }
                V1Colors.Palette palette = V1Colors.Current(slot);
                Renderer body = SplitSession.Current != null ? V1Colors.BodyOf(SplitSession.Current.Rigs[slot].Root) : null;
                return new
                {
                    custom = V1Colors.IsCustom(slot),
                    preset = V1Colors.Preset(slot),
                    drawn = palette == null ? "game's own" : palette.Name + ": " + string.Join(", ", palette.Colors.Select(c => c.ToString("F2"))),
                    materials = body != null ? body.sharedMaterials.Select(m => m != null ? m.name : null).Distinct().ToArray() : null,
                };
            });
            DevBridge.Register("v1exp", args =>
            {
                // v1exp <player> tex orig|solid <r> <g> <b> | kw on|off | block off | mask <r> <g> <b> [a] |
                // float <name> <value> | color <name> <r> <g> <b> <a>: changes that player's recoloured body materials,
                // to see what the shader does with them (how V1ColorMask was worked out).
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                Renderer body = V1Colors.BodyOf(rig.Root);
                Material[] original = V1Colors.OriginalOf(body);
                Material[] now = body.sharedMaterials;
                for (int i = 0; i < now.Length; i++)
                {
                    Material m = now[i];
                    if (m == null || original == null || m == original[i])
                    {
                        continue;
                    }
                    switch (args[1])
                    {
                        case "tex":
                            if (args[2] == "orig")
                            {
                                m.SetTexture("_MainTex", original[i].GetTexture("_MainTex"));
                            }
                            else if (args[2] == "solid")
                            {
                                m.SetTexture("_MainTex", Solid(new Color(float.Parse(args[3]), float.Parse(args[4]), float.Parse(args[5]), 1f), false));
                            }

                            break;
                        case "kw":
                            if (args[2] == "on")
                            {
                                m.EnableKeyword("CUSTOM_COLORS");
                            }
                            else
                            {
                                m.DisableKeyword("CUSTOM_COLORS");
                            }
                            break;
                        case "block":
                            body.SetPropertyBlock(null);
                            body.SetPropertyBlock(null, i);
                            break;
                        case "mask":
                            m.SetTexture("_IDTex", Solid(new Color(float.Parse(args[2]), float.Parse(args[3]), float.Parse(args[4]), args.Length > 5 ? float.Parse(args[5]) : 1f), true));
                            break;
                        case "float":
                            m.SetFloat(args[2], float.Parse(args[3]));
                            break;
                        case "color":
                            m.SetColor(args[2], new Color(float.Parse(args[3]), float.Parse(args[4]), float.Parse(args[5]), float.Parse(args[6])));
                            break;
                    }
                }
                return now.Select(m => m == null ? null : new { m.name, keywords = string.Join(" ", m.shaderKeywords), main = m.GetTexture("_MainTex")?.name, id = m.GetTexture("_IDTex")?.name }).Distinct().ToArray();
            });
            DevBridge.Register("v1page", args => UnityEngine.Object.FindObjectsOfType<V1ColorPage>()
                .Select(p => new { path = Dump.PathOf(p.transform), player = p.Slot + 1, title = p.Title }).ToArray());
            DevBridge.Register("v1arms", args =>
            {
                // v1arms <player> [folder]: that player's painted first-person hands (their materials now), and with a
                // folder, each hand texture and the mask made for it, as pictures.
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                string folder = args.Length > 1 ? string.Join(" ", args.Skip(1)) : null;
                return rig.Root.GetComponentsInChildren<Renderer>(true).Where(r => V1Colors.OriginalOf(r) != null && V1ColorPartIsArm(r, rig))
                    .Select(r =>
                    {
                        Texture main = V1Colors.OriginalOf(r)[0].GetTexture("_MainTex");
                        Texture2D mask = V1ColorMask.Make(main, out Color[] own);
                        if (folder != null)
                        {
                            System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, main.name + ".png"), TextureReadback.Readable(main).EncodeToPNG());
                            System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, main.name + " mask.png"), TextureReadback.Readable(mask).EncodeToPNG());
                        }
                        return new
                        {
                            path = Dump.PathOf(r.transform).Substring(Dump.PathOf(rig.Root.transform).Length),
                            on = r.enabled && r.gameObject.activeInHierarchy,
                            materials = r.sharedMaterials.Select(m => m != null ? m.name : null).ToArray(),
                            texture = main.name,
                        };
                    }).ToArray();
            });
            DevBridge.Register("v1mask", args =>
            {
                // v1mask <player> <material index> <folder>: saves the colour mask and grey copy made for that material.
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                Renderer body = V1Colors.BodyOf(rig.Root);
                Texture main = (V1Colors.OriginalOf(body) ?? body.sharedMaterials)[int.Parse(args[1])].GetTexture("_MainTex");
                Texture2D mask = V1ColorMask.Make(main, out Color[] own);
                string folder = string.Join(" ", args.Skip(2));
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "mask.png"), TextureReadback.Readable(mask).EncodeToPNG());
                return new { main = main.name, folder, own = own.Select(c => c.ToString("F2")).ToArray() };
            });
        }

        /// <summary>First-person: under the player's camera rather than their third-person body.</summary>
        private static bool V1ColorPartIsArm(Renderer renderer, PlayerRig rig)
        {
            return renderer.transform.IsChildOf(rig.MainCamera.transform);
        }

        private static Texture2D Solid(Color color, bool linear)
        {
            Texture2D solid = new Texture2D(4, 4, TextureFormat.RGBA32, false, linear) { filterMode = FilterMode.Point };
            solid.SetPixels(Enumerable.Repeat(color, 16).ToArray());
            solid.Apply();
            return solid;
        }

        private static object Describe(Material m)
        {
            if (m == null)
            {
                return null;
            }
            Shader shader = m.shader;
            List<string> props = new List<string>();
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                string name = shader.GetPropertyName(i);
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Color:
                        props.Add(name + "=" + m.GetColor(name));
                        break;
                    case ShaderPropertyType.Vector:
                        props.Add(name + "=" + m.GetVector(name));
                        break;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        props.Add(name + "=" + m.GetFloat(name));
                        break;
                    case ShaderPropertyType.Texture:
                        Texture t = m.GetTexture(name);
                        props.Add(name + "=" + (t != null ? $"{t.name} {t.width}x{t.height} readable:{t.isReadable}" : "none"));
                        break;
                }
            }
            return new { m.name, shader = shader.name, keywords = string.Join(" ", m.shaderKeywords), props };
        }
    }
}
