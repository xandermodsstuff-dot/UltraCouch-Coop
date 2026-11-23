using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Test bridge: times chosen methods (total and slowest call), to find what a frame-time spike is made of.
    /// <list type="bullet">
    /// <item><c>timemethods add Type[:Method|*] ...</c>: game or mod methods (* = every method the type declares).</item>
    /// <item><c>timemethods fixedcoroutines</c>: every coroutine that waits for the physics step.</item>
    /// <item><c>timemethods physicscallbacks</c>: every game trigger and collision callback.</item>
    /// <item><c>timemethods allcoroutines</c>: every coroutine of the game, its plugins and ours.</item>
    /// <item><c>timemethods read [n]</c>, <c>clear</c>, <c>off</c> (removes the timers).</item>
    /// </list>
    /// </summary>
    internal static class DevMethodTimer
    {
        private sealed class Stats
        {
            public long Ticks;
            public long Max;
            public int Calls;
            public long Alloc;
        }

        private static readonly Dictionary<MethodBase, Stats> Timed = new Dictionary<MethodBase, Stats>();
        private static Harmony harmony;

        public static void Register()
        {
            DevBridge.Register("timemethods", args =>
            {
                harmony = harmony ?? new Harmony(Plugin.Guid + ".dev-timer");
                switch (args[0])
                {
                    case "add":
                        return Add(args.Skip(1).SelectMany(Resolve));
                    case "fixedcoroutines":
                        return Add(FixedCoroutines());
                    case "physicscallbacks":
                        return Add(PhysicsCallbacks());
                    case "modmethods":
                        // modmethods: every method of the mod's own (not the test bridge's), patches included.
                        return Add(ModMethods());
                    case "unitycallbacks":
                        // unitycallbacks Update|LateUpdate|FixedUpdate ...: that callback on every game behaviour.
                        return Add(UnityCallbacks(new HashSet<string>(args.Skip(1))));
                    case "allcoroutines":
                        return Add(Coroutines(false));
                    case "spy":
                        // spy Type:Method ...: counts calls by (object, first argument) for physics callbacks.
                        return Spy(args.Skip(1).SelectMany(Resolve));
                    case "spyread":
                        return SpyCounts.OrderByDescending(p => p.Value).Take(args.Length > 1 ? int.Parse(args[1]) : 15).Select(p => $"{p.Value}x {p.Key}").ToArray();
                    case "alloc":
                        countAlloc = args.Length > 1 && args[1] == "on";
                        return countAlloc;
                    case "read":
                        // read [n] [total]: the slowest single calls first, or (total) the most time in all.
                        return Read(args.Length > 1 ? int.Parse(args[1]) : 15, args.Contains("total"));
                    case "clear":
                        foreach (Stats stats in Timed.Values)
                        {
                            stats.Ticks = stats.Max = stats.Alloc = stats.Calls = 0;
                        }
                        return "cleared";
                    case "off":
                        harmony.UnpatchSelf();
                        Timed.Clear();
                        return "off";
                    default:
                        throw new ArgumentException("add | fixedcoroutines | read | clear | off");
                }
            });
        }

        private static IEnumerable<MethodBase> Resolve(string spec)
        {
            string[] parts = spec.Split(':');
            Type type = AccessTools.TypeByName(parts[0]) ?? throw new ArgumentException("no type " + parts[0]);
            if (parts.Length == 1 || parts[1] == "*")
            {
                return AccessTools.GetDeclaredMethods(type).Where(m => !m.IsAbstract && !m.IsGenericMethodDefinition && m.GetMethodBody() != null).Cast<MethodBase>();
            }
            return AccessTools.GetDeclaredMethods(type).Where(m => m.Name == parts[1] && m.GetMethodBody() != null).Cast<MethodBase>();
        }

        private static readonly HashSet<string> CallbackNames = new HashSet<string>
        {
            "OnTriggerEnter", "OnTriggerStay", "OnTriggerExit", "OnCollisionEnter", "OnCollisionStay", "OnCollisionExit",
        };

        /// <summary>Every game type's trigger and collision callbacks.</summary>
        private static IEnumerable<MethodBase> PhysicsCallbacks()
        {
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(NewMovement).Assembly))
            {
                if (!typeof(MonoBehaviour).IsAssignableFrom(type) || type.IsGenericTypeDefinition)
                {
                    continue;
                }
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
                {
                    if (CallbackNames.Contains(method.Name) && method.GetMethodBody() != null)
                    {
                        yield return method;
                    }
                }
            }
        }

        /// <summary>The mod's own methods (its patches, per-frame work and helpers), not the test bridge's.</summary>
        private static IEnumerable<MethodBase> ModMethods()
        {
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(DevMethodTimer).Assembly))
            {
                if (type.IsGenericTypeDefinition || type.Name.StartsWith("Dev") || type == typeof(Dump) || type.IsInterface
                    || type.Name.Contains("<") || typeof(Delegate).IsAssignableFrom(type))
                {
                    continue;
                }
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
                {
                    if (method.IsAbstract || method.IsGenericMethodDefinition || method.GetMethodBody() == null || method.Name.Contains("<")
                        || method.Name == "TargetMethods" || method.Name == "TargetMethod" || method.Name == "Transpiler" || method.Name == "Prepare"
                        || method.GetParameters().Any(p => p.ParameterType.IsByRef && p.ParameterType.GetElementType().IsValueType && p.Name.StartsWith("__") == false && p.IsOut))
                    {
                        continue;
                    }
                    yield return method;
                }
            }
        }

        /// <summary>Every game behaviour's methods with these names (Update, LateUpdate, FixedUpdate...).</summary>
        private static IEnumerable<MethodBase> UnityCallbacks(HashSet<string> names)
        {
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(NewMovement).Assembly))
            {
                if (!typeof(MonoBehaviour).IsAssignableFrom(type) || type.IsGenericTypeDefinition)
                {
                    continue;
                }
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
                {
                    if (names.Contains(method.Name) && method.GetParameters().Length == 0 && method.GetMethodBody() != null)
                    {
                        yield return method;
                    }
                }
            }
        }

        /// <summary>Coroutines (MoveNext of compiler-made enumerators) that yield WaitForFixedUpdate.</summary>
        private static IEnumerable<MethodBase> FixedCoroutines()
        {
            return Coroutines(true);
        }

        private static IEnumerable<MethodBase> Coroutines(bool onlyFixed)
        {
            ConstructorInfo wait = AccessTools.Constructor(typeof(WaitForFixedUpdate));
            // Every assembly but the runtime's and Unity's own: the game, its plugins (other mods too), and ours.
            IEnumerable<Type> types = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic && !a.FullName.StartsWith("System") && !a.FullName.StartsWith("mscorlib") && !a.FullName.StartsWith("Unity.") && !a.FullName.StartsWith("UnityEngine"))
                .SelectMany(a => AccessTools.GetTypesFromAssembly(a));
            foreach (Type type in types)
            {
                if (!typeof(IEnumerator).IsAssignableFrom(type) || type.IsGenericTypeDefinition)
                {
                    continue;
                }
                MethodInfo moveNext = AccessTools.Method(type, "MoveNext");
                if (moveNext == null || moveNext.GetMethodBody() == null)
                {
                    continue;
                }
                bool waits;
                try
                {
                    waits = !onlyFixed || PatchProcessor.ReadMethodBody(moveNext).Any(op => Equals(op.Value, wait));
                }
                catch
                {
                    continue;
                }
                if (waits)
                {
                    yield return moveNext;
                }
            }
        }

        private static object Add(IEnumerable<MethodBase> methods)
        {
            HarmonyMethod prefix = new HarmonyMethod(AccessTools.Method(typeof(DevMethodTimer), nameof(Prefix)));
            HarmonyMethod postfix = new HarmonyMethod(AccessTools.Method(typeof(DevMethodTimer), nameof(Postfix)));
            List<string> added = new List<string>();
            List<string> failed = new List<string>();
            foreach (MethodBase method in methods)
            {
                if (Timed.ContainsKey(method))
                {
                    continue;
                }
                try
                {
                    harmony.Patch(method, prefix: prefix, postfix: postfix);
                    Timed[method] = new Stats();
                    added.Add(Name(method));
                }
                catch (Exception e)
                {
                    failed.Add($"{Name(method)}: {e.GetBaseException().Message}");
                }
            }
            return new { added = added.Count, names = added.Take(40).ToArray(), failed = failed.Take(10).ToArray() };
        }

        private static readonly Dictionary<string, int> SpyCounts = new Dictionary<string, int>();

        private static object Spy(IEnumerable<MethodBase> methods)
        {
            SpyCounts.Clear();
            HarmonyMethod prefix = new HarmonyMethod(AccessTools.Method(typeof(DevMethodTimer), nameof(SpyPrefix)));
            int count = 0;
            foreach (MethodBase method in methods)
            {
                harmony.Patch(method, prefix: prefix);
                count++;
            }
            return count;
        }

        private static void SpyPrefix(Component __instance, object __0, MethodBase __originalMethod)
        {
            Component other = __0 as Component ?? (__0 as Collision)?.collider;
            string key = $"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name} {(__instance != null ? Dump.PathOf(__instance.transform) : "?")} <- {(other != null ? Dump.PathOf(other.transform) + " @" + other.transform.position.ToString("F0") : "?")}";
            SpyCounts.TryGetValue(key, out int n);
            SpyCounts[key] = n + 1;
        }

        private static string Name(MethodBase method)
        {
            return $"{method.DeclaringType?.FullName}.{method.Name}";
        }

        /// <summary>When on (<c>timemethods alloc on</c>), each timed call also measures the managed memory it took.</summary>
        private static bool countAlloc;

        private struct Probe
        {
            public long Start;
            public long Memory;
        }

        private static void Prefix(out Probe __state)
        {
            __state.Memory = countAlloc ? UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() : 0;
            __state.Start = Stopwatch.GetTimestamp();
        }

        private static void Postfix(Probe __state, MethodBase __originalMethod)
        {
            long ticks = Stopwatch.GetTimestamp() - __state.Start;
            if (Timed.TryGetValue(__originalMethod, out Stats stats))
            {
                stats.Ticks += ticks;
                stats.Calls++;
                if (countAlloc)
                {
                    long grown = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - __state.Memory;
                    if (grown > 0)
                    {
                        stats.Alloc += grown;
                    }
                }
                if (ticks > stats.Max)
                {
                    stats.Max = ticks;
                }
            }
        }

        private static object Read(int top, bool byTotal)
        {
            double ms = 1000.0 / Stopwatch.Frequency;
            return Timed.Where(p => p.Value.Calls > 0).OrderByDescending(p => countAlloc ? p.Value.Alloc : byTotal ? p.Value.Ticks : p.Value.Max)
                .Take(top)
                .Select(p => $"{Name(p.Key)}: calls {p.Value.Calls}, total {p.Value.Ticks * ms:F1} ms, slowest {p.Value.Max * ms:F2} ms"
                    + (countAlloc ? $", alloc {p.Value.Alloc / 1024.0:F1} KB" : ""))
                .ToArray();
        }
    }
}
