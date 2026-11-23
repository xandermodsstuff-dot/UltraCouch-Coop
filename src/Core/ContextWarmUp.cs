using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Wraps component types ahead of time, a little each frame, so the game doesn't stop mid-fight to wrap them.
    /// <see cref="ContextPatcher"/> wraps a type the first time player 2 or an enemy spawns it (a projectile, an
    /// explosion, an effect): one to eighty milliseconds in that frame, dozens of times a level (the user's "laggy
    /// during combat"). At the start of a split level this queues the types on everything the level has loaded but
    /// not placed (prefabs: projectiles, effects, enemy parts), types wrapped on demand in earlier sessions first,
    /// and wraps them one method at a time (1-2 ms each), about one a frame, over the level's first seconds. A type
    /// spawned before its turn is still wrapped on demand, as before. Types wrapped on demand are remembered in
    /// BepInEx\config\UltrakillSplitscreen\warm-types.txt (the mod's own folder) for the next session.
    /// </summary>
    internal static class ContextWarmUp
    {
        /// <summary>Time per frame before another queued method is started (one usually takes 1-2 ms, so mostly one a frame).</summary>
        public const double BudgetMs = 0.5;

        /// <summary>One method to wrap; the type counts as wrapped after its last one.</summary>
        private struct Entry
        {
            public Type Type;
            public MethodInfo Method;
            public HarmonyMethod Enter;
            public bool Last;
        }

        private static readonly Queue<Entry> Pending = new Queue<Entry>();
        private static readonly HashSet<string> Learned = new HashSet<string>(StringComparer.Ordinal);
        private static bool learnedLoaded;
        private static bool learnedDirty;
        private static bool warming;
        private static int queuedTypes;
        private static int queuedMethods;
        private static int warmedTypes;
        private static int warmedMethods;
        private static int frames;
        private static long ticks;
        private static int onDemandAfter;

        /// <summary>True while a queued method is being wrapped (so its type isn't counted as wrapped on demand).</summary>
        public static bool Warming { get; private set; }

        private static string LearnedPath => Path.Combine(PlayerStore.Folder, "warm-types.txt");

        /// <summary>Queues the level's loaded prefab types (call once split-screen has started).</summary>
        public static void Begin()
        {
            LoadLearned();
            Pending.Clear();
            queuedTypes = 0;
            List<Type> candidates = new List<Type>();
            HashSet<Type> seen = new HashSet<Type>();
            Assembly game = typeof(NewMovement).Assembly;
            foreach (string name in Learned)
            {
                Type type = game.GetType(name, false);
                if (type != null && seen.Add(type))
                {
                    candidates.Add(type);
                }
            }
            foreach (MonoBehaviour behaviour in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
            {
                // Only assets (prefabs the level can spawn); placed objects are the level's and stay as they are.
                if (behaviour == null || behaviour.gameObject.scene.IsValid())
                {
                    continue;
                }
                Type type = behaviour.GetType();
                if (type.Assembly == game && seen.Add(type))
                {
                    candidates.Add(type);
                }
            }
            HashSet<Type> planned = new HashSet<Type>();
            foreach (Type candidate in candidates)
            {
                // Base types first: a type counts as wrapped once done, and wrapping it on demand then skips its bases.
                foreach (Type type in ContextPatcher.WithGameBases(candidate).Reverse())
                {
                    if (ContextPatcher.IsPatched(type) || !planned.Add(type))
                    {
                        continue;
                    }
                    List<KeyValuePair<MethodInfo, HarmonyMethod>> plan;
                    try
                    {
                        plan = ContextPatcher.Plan(type);
                    }
                    catch (Exception e)
                    {
                        Plugin.Log.LogWarning($"Context patcher: couldn't plan {type.Name}: {e.Message}");
                        continue;
                    }
                    if (plan.Count == 0)
                    {
                        ContextPatcher.MarkWrapped(type);
                        continue;
                    }
                    queuedTypes++;
                    for (int i = 0; i < plan.Count; i++)
                    {
                        Pending.Enqueue(new Entry { Type = type, Method = plan[i].Key, Enter = plan[i].Value, Last = i == plan.Count - 1 });
                    }
                }
            }
            queuedMethods = Pending.Count;
            warmedTypes = warmedMethods = frames = onDemandAfter = 0;
            ticks = 0;
            warming = Pending.Count > 0;
            if (warming)
            {
                Plugin.Log.LogInfo($"Context patcher: {queuedTypes} spawnable types ({queuedMethods} methods) queued to wrap ahead of time");
            }
        }

        /// <summary>Wraps queued methods for up to <see cref="BudgetMs"/> (once a frame).</summary>
        public static void Step()
        {
            if (!warming)
            {
                return;
            }
            long budget = (long)(BudgetMs * Stopwatch.Frequency / 1000.0);
            long start = Stopwatch.GetTimestamp();
            frames++;
            Warming = true;
            try
            {
                while (Pending.Count > 0 && Stopwatch.GetTimestamp() - start < budget)
                {
                    Entry entry = Pending.Dequeue();
                    if (ContextPatcher.IsPatched(entry.Type))
                    {
                        // Spawned before its turn: wrapped whole on demand.
                        continue;
                    }
                    ContextPatcher.WrapPlanned(entry.Method, entry.Enter);
                    warmedMethods++;
                    if (entry.Last)
                    {
                        ContextPatcher.MarkWrapped(entry.Type);
                        warmedTypes++;
                    }
                }
            }
            finally
            {
                Warming = false;
                ticks += Stopwatch.GetTimestamp() - start;
            }
            if (Pending.Count == 0)
            {
                warming = false;
                Plugin.Log.LogInfo($"Context patcher: wrapped {warmedTypes} types ({warmedMethods} methods) ahead of time, "
                    + $"{ticks * 1000.0 / Stopwatch.Frequency:F0} ms over {frames} frames (total {ContextPatcher.MethodCount})");
            }
        }

        /// <summary>A type wrapped on demand during a split level: remembered for next time.</summary>
        public static void WrappedOnDemand(Type type)
        {
            if (Warming || type == null)
            {
                return;
            }
            if (!warming && queuedTypes > 0)
            {
                // Wrapped mid-level although the warm-up has finished: a type nothing loaded at the start had.
                onDemandAfter++;
            }
            if (Learned.Add(type.FullName))
            {
                learnedDirty = true;
            }
        }

        /// <summary>Writes the remembered types (at the end of a level).</summary>
        public static void End()
        {
            Pending.Clear();
            warming = false;
            if (!learnedDirty)
            {
                return;
            }
            learnedDirty = false;
            try
            {
                Directory.CreateDirectory(PlayerStore.Folder);
                File.WriteAllLines(LearnedPath, Learned.OrderBy(n => n, StringComparer.Ordinal));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Context patcher: couldn't save {LearnedPath}: {e.Message}");
            }
        }

        public static object Describe()
        {
            return new
            {
                warming,
                queued = queuedTypes,
                queuedMethods,
                left = Pending.Count,
                warmedTypes,
                warmedMethods,
                frames,
                ms = Math.Round(ticks * 1000.0 / Stopwatch.Frequency, 1),
                learned = Learned.Count,
                onDemandAfter,
                wrappedMethods = ContextPatcher.MethodCount,
            };
        }

        private static void LoadLearned()
        {
            if (learnedLoaded)
            {
                return;
            }
            learnedLoaded = true;
            try
            {
                if (File.Exists(LearnedPath))
                {
                    foreach (string line in File.ReadAllLines(LearnedPath))
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            Learned.Add(line.Trim());
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Context patcher: couldn't read {LearnedPath}: {e.Message}");
            }
        }
    }
}
