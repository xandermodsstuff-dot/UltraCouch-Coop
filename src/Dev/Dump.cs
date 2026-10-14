using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Writes a text report of how the current level is put together: the player's object tree, every singleton,
    /// camera, canvas and audio listener. Used to find out what has to be cloned or split, without guessing.
    /// </summary>
    internal static class Dump
    {
        public static string Folder => Path.Combine(Paths.ConfigPath, "UltrakillSplitscreen", "dev");

        public static string Write(string label = null)
        {
            Directory.CreateDirectory(Folder);
            string name = $"dump-{Sanitize(SceneHelper.CurrentScene)}-{label ?? DateTime.Now.ToString("HHmmss")}.txt";
            string path = Path.Combine(Folder, name);
            StringBuilder sb = new StringBuilder();

            sb.AppendLine($"scene={SceneHelper.CurrentScene} screen={Screen.width}x{Screen.height} time={Time.time:F1}");
            sb.AppendLine();
            sb.AppendLine("== Singletons (type -> object path)");
            Dictionary<Type, MonoSingleton> instances = Traverse.Create(typeof(MonoSingleton)).Field("s_Instances").GetValue<Dictionary<Type, MonoSingleton>>();
            foreach (KeyValuePair<Type, MonoSingleton> pair in instances.OrderBy(p => p.Key.Name))
            {
                string where = pair.Value ? PathOf(pair.Value.transform) + (pair.Value.isActiveAndEnabled ? "" : " [inactive]") : "(destroyed)";
                sb.AppendLine($"  {pair.Key.Name}: {where}");
            }

            sb.AppendLine();
            sb.AppendLine("== Cameras");
            foreach (Camera cam in Resources.FindObjectsOfTypeAll<Camera>().Where(c => c.gameObject.scene.IsValid()))
            {
                sb.AppendLine($"  {PathOf(cam.transform)} enabled={cam.enabled}/{cam.gameObject.activeInHierarchy} depth={cam.depth} rect={cam.rect} " +
                    $"target={(cam.targetTexture ? cam.targetTexture.name : "screen")} clear={cam.clearFlags} mask=0x{cam.cullingMask:X} tag={cam.tag} fov={cam.fieldOfView:F1}");
            }

            sb.AppendLine();
            sb.AppendLine("== Canvases");
            foreach (Canvas canvas in Resources.FindObjectsOfTypeAll<Canvas>().Where(c => c.gameObject.scene.IsValid() && c.isRootCanvas))
            {
                sb.AppendLine($"  {PathOf(canvas.transform)} active={canvas.gameObject.activeInHierarchy} mode={canvas.renderMode} " +
                    $"camera={(canvas.worldCamera ? PathOf(canvas.worldCamera.transform) : "-")} order={canvas.sortingOrder} plane={canvas.planeDistance}");
            }

            sb.AppendLine();
            sb.AppendLine("== Audio listeners");
            foreach (AudioListener listener in Resources.FindObjectsOfTypeAll<AudioListener>().Where(c => c.gameObject.scene.IsValid()))
            {
                sb.AppendLine($"  {PathOf(listener.transform)} enabled={listener.enabled}/{listener.gameObject.activeInHierarchy}");
            }

            sb.AppendLine();
            sb.AppendLine("== Scene roots");
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                sb.AppendLine($"  [{scene.name}] " + string.Join(", ", scene.GetRootGameObjects().Select(g => g.name)));
            }

            NewMovement nm = MonoSingleton<NewMovement>.Instance;
            if (nm)
            {
                Transform root = nm.transform;
                while (root.parent)
                {
                    root = root.parent;
                }
                sb.AppendLine();
                sb.AppendLine($"== Player tree (root of NewMovement: {PathOf(root)})");
                Tree(sb, root, 0);
            }

            PostProcessV2_Handler pp = MonoSingleton<PostProcessV2_Handler>.Instance;
            if (pp)
            {
                sb.AppendLine();
                sb.AppendLine($"== PostProcessV2_Handler at {PathOf(pp.transform)}");
                Material vsrm = Traverse.Create(pp).Field("postProcessV2_VSRM").GetValue<Material>();
                sb.AppendLine($"  VSRM material: {(vsrm ? vsrm.name + " shader=" + vsrm.shader.name : "-")}");
                foreach (Renderer r in Resources.FindObjectsOfTypeAll<Renderer>().Where(r => r.gameObject.scene.IsValid() && r.sharedMaterials.Contains(vsrm)))
                {
                    sb.AppendLine($"  used by renderer {PathOf(r.transform)} layer={LayerMask.LayerToName(r.gameObject.layer)}");
                }
                sb.AppendLine($"  mainTex={(pp.mainTex ? pp.mainTex.width + "x" + pp.mainTex.height : "-")} downscale={pp.downscaleResolution}");
            }

            File.WriteAllText(path, sb.ToString());
            return path;
        }

        /// <summary>
        /// Lists every field on player 1's components that points at a scene object outside the player's tree.
        /// After cloning, player 2's copies of these fields still point at the same outside objects (shared).
        /// </summary>
        public static string WriteExternalReferences()
        {
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, $"refs-{Sanitize(SceneHelper.CurrentScene)}.txt");
            StringBuilder sb = new StringBuilder();
            NewMovement nm = SplitSession.Current?.P1.Movement ?? MonoSingleton<NewMovement>.Instance;
            Transform root = nm.transform.root;
            System.Reflection.Assembly game = typeof(NewMovement).Assembly;
            foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null)
                {
                    continue;
                }
                for (Type type = behaviour.GetType(); type != null && type.Assembly == game; type = type.BaseType)
                {
                    foreach (System.Reflection.FieldInfo field in type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                    {
                        object value = field.GetValue(behaviour);
                        IEnumerable<object> values = value is System.Collections.IEnumerable list && !(value is string) && !(value is Transform)
                            ? list.Cast<object>()
                            : new[] { value };
                        foreach (object item in values)
                        {
                            Transform target = (item as Component)?.transform ?? (item as GameObject)?.transform;
                            if (target != null && target.gameObject.scene.IsValid() && !target.IsChildOf(root))
                            {
                                sb.AppendLine($"{PathOf(behaviour.transform)} {type.Name}.{field.Name} -> {PathOf(target)} ({item.GetType().Name})");
                            }
                        }
                    }
                }
            }
            File.WriteAllText(path, sb.ToString());
            return path;
        }

        /// <summary>The object tree under a path like "Player 2/Main Camera/HUD Camera", as text.</summary>
        public static string WriteTree(string path)
        {
            string[] parts = path.Split(new[] { '/' }, 2);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                foreach (GameObject root in SceneManager.GetSceneAt(i).GetRootGameObjects())
                {
                    if (root.name != parts[0])
                    {
                        continue;
                    }
                    Transform target = parts.Length > 1 ? root.transform.Find(parts[1]) : root.transform;
                    if (target != null)
                    {
                        StringBuilder sb = new StringBuilder();
                        Tree(sb, target, 0);
                        return sb.ToString();
                    }
                }
            }
            return "not found: " + path;
        }

        private static void Tree(StringBuilder sb, Transform t, int depth)
        {
            string components = string.Join(",", t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(Describe));
            sb.Append(' ', depth * 2);
            sb.AppendLine($"{t.name}{(t.gameObject.activeSelf ? "" : " (off)")} [{t.gameObject.layer}:{LayerMask.LayerToName(t.gameObject.layer)}{(t.CompareTag("Untagged") ? "" : ", " + t.tag)}] {components}");
            foreach (Transform child in t)
            {
                Tree(sb, child, depth + 1);
            }
        }

        private static string Describe(Component c)
        {
            switch (c)
            {
                case Camera cam:
                    return $"Camera(rect={cam.rect.width:F2}x{cam.rect.height:F2})";
                case Canvas canvas:
                    return $"Canvas({canvas.renderMode})";
                case Behaviour b when !b.enabled:
                    return c.GetType().Name + "(disabled)";
                default:
                    return c.GetType().Name;
            }
        }

        public static string PathOf(Transform t)
        {
            string path = t.name;
            while (t.parent)
            {
                t = t.parent;
                path = t.name + "/" + path;
            }
            return path;
        }

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "none";
            }
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                s = s.Replace(c, '_');
            }
            return s.Replace(' ', '_');
        }
    }
}
