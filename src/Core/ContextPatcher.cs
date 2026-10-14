using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Wraps the methods Unity (or the engine's callbacks) call on game components, so each runs with its owner
    /// as the current player: player 2's camera code sees player 2's camera, and so on. A wrapped method looks up
    /// its component's owner, switches if needed, and switches back afterwards, even if the method throws.
    /// Only the entry points need wrapping: anything they call inherits the current player.
    /// </summary>
    internal static class ContextPatcher
    {
        /// <summary>Methods Unity calls by name on MonoBehaviours.</summary>
        private static readonly HashSet<string> UnityMessages = new HashSet<string>
        {
            "Awake", "Start", "OnEnable", "OnDisable", "OnDestroy", "Update", "LateUpdate", "FixedUpdate",
            "OnTriggerEnter", "OnTriggerStay", "OnTriggerExit", "OnCollisionEnter", "OnCollisionStay", "OnCollisionExit",
            "OnPreCull", "OnPreRender", "OnPostRender", "OnRenderImage", "OnWillRenderObject", "OnBecameVisible",
            "OnBecameInvisible", "OnAnimatorMove", "OnAnimatorIK", "OnParticleCollision", "OnParticleSystemStopped",
            "OnTransformParentChanged", "OnGUI",
        };

        private static readonly HashSet<Type> PatchedTypes = new HashSet<Type>();
        private static readonly HashSet<MethodBase> PatchedMethods = new HashSet<MethodBase>();
        private static readonly Dictionary<Type, FieldInfo> IteratorThis = new Dictionary<Type, FieldInfo>();
        private static readonly Assembly GameAssembly = typeof(NewMovement).Assembly;

        /// <summary>Physics messages: the other object in the touch decides the player when it's someone's V1.</summary>
        private static readonly HashSet<string> PhysicsMessages = new HashSet<string>
        {
            "OnTriggerEnter", "OnTriggerStay", "OnTriggerExit", "OnCollisionEnter", "OnCollisionStay", "OnCollisionExit",
            "OnParticleCollision",
        };

        private static readonly HashSet<int> CheckedPrefabs = new HashSet<int>();

        /// <summary>
        /// A player's "API": other code calls these directly on a specific player (an enemy calling GetHurt, blood
        /// calling GetHealth, the level calling Respawn). Every method of these types runs as the player it belongs
        /// to, however many parameters it has, so player 2 being hurt from player 1's context still updates player
        /// 2's style meter, HUD and charges.
        /// </summary>
        private static readonly HashSet<Type> FullApiTypes = new HashSet<Type>
        {
            typeof(NewMovement), typeof(StyleHUD), typeof(StyleCalculator), typeof(WeaponCharges), typeof(PowerUpMeter),
            typeof(GunControl), typeof(FistControl), typeof(HookArm), typeof(CameraController), typeof(PlayerTracker),
            typeof(HealthBar), typeof(StaminaMeter), typeof(WeaponHUD), typeof(RailcannonMeter),
        };

        private static HarmonyMethod prefix;
        private static HarmonyMethod iteratorPrefix;
        private static HarmonyMethod physicsPrefix;
        private static HarmonyMethod finalizer;

        public static int MethodCount => PatchedMethods.Count;

        /// <summary>Every game type whose methods run as their owner (for the test bridge's audit).</summary>
        public static IEnumerable<Type> WrappedTypes => PatchedTypes;

        public static bool IsPatched(Type type)
        {
            return PatchedTypes.Contains(type);
        }

        /// <summary>
        /// Safety net, run every second or so: wraps component types that appeared under a player since the last
        /// look, and logs them. A type found here may already have run its Start unwrapped, so each one logged
        /// needs a hook like <see cref="RigSpawnPatches"/> where it's created.
        /// </summary>
        public static void SweepLateTypes(GameObject root)
        {
            if (root == null)
            {
                return;
            }
            HashSet<Type> late = new HashSet<Type>();
            foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour != null && behaviour.GetType().Assembly == GameAssembly && !PatchedTypes.Contains(behaviour.GetType()))
                {
                    late.Add(behaviour.GetType());
                }
            }
            if (late.Count > 0)
            {
                Plugin.Log.LogWarning($"Context patcher: wrapping late types under {root.name}: {string.Join(", ", late.Select(t => t.Name))}");
                PatchTypes(late);
            }
        }

        /// <summary>
        /// Wraps every game component type found under <paramref name="roots"/> (including inactive objects).
        /// Types already wrapped are skipped, so this is cheap to call again when new objects appear.
        /// </summary>
        public static void PatchTypesUnder(params GameObject[] roots)
        {
            HashSet<Type> types = new HashSet<Type>();
            foreach (GameObject root in roots)
            {
                if (root == null)
                {
                    continue;
                }
                foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour != null)
                    {
                        types.Add(behaviour.GetType());
                    }
                }
            }
            PatchTypes(types);
        }

        public static void PatchTypes(IEnumerable<Type> types)
        {
            prefix = prefix ?? new HarmonyMethod(typeof(ContextPatcher), nameof(Prefix));
            iteratorPrefix = iteratorPrefix ?? new HarmonyMethod(typeof(ContextPatcher), nameof(IteratorPrefix));
            physicsPrefix = physicsPrefix ?? new HarmonyMethod(typeof(ContextPatcher), nameof(PhysicsPrefix));
            finalizer = finalizer ?? new HarmonyMethod(typeof(ContextPatcher), nameof(Finalizer));

            Stopwatch watch = Stopwatch.StartNew();
            int before = PatchedMethods.Count;
            int typeCount = 0;
            foreach (Type type in types)
            {
                for (Type t = type; t != null && t.Assembly == GameAssembly && !t.IsGenericType; t = t.BaseType)
                {
                    if (!PatchedTypes.Add(t))
                    {
                        break;
                    }
                    typeCount++;
                    PatchType(t);
                }
            }
            if (typeCount > 0)
            {
                Plugin.Log.LogInfo($"Context patcher: {typeCount} types, {PatchedMethods.Count - before} methods wrapped in {watch.ElapsedMilliseconds} ms (total {PatchedMethods.Count})");
            }
        }

        private static void PatchType(Type type)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (MethodInfo method in type.GetMethods(flags))
            {
                if (ShouldWrap(method))
                {
                    bool physics = PhysicsMessages.Contains(method.Name) && method.GetParameters().Length == 1;
                    Wrap(method, physics ? physicsPrefix : prefix);
                }
            }
            // Coroutines run later from Unity's scheduler, outside the method that started them.
            foreach (Type nested in type.GetNestedTypes(BindingFlags.NonPublic))
            {
                if (!typeof(System.Collections.IEnumerator).IsAssignableFrom(nested) || !nested.IsDefined(typeof(CompilerGeneratedAttribute), false))
                {
                    continue;
                }
                FieldInfo self = nested.GetField("<>4__this", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                MethodInfo moveNext = nested.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (self == null || moveNext == null)
                {
                    continue;
                }
                IteratorThis[nested] = self;
                Wrap(moveNext, iteratorPrefix);
            }
        }

        /// <summary>
        /// Unity messages, plus methods Unity can call by name (Invoke, animation events, UnityEvents): instance
        /// methods with at most one parameter. Property accessors and generic methods are left alone.
        /// </summary>
        private static bool ShouldWrap(MethodInfo method)
        {
            if (method.IsAbstract || method.IsGenericMethodDefinition || method.IsSpecialName || method.GetMethodBody() == null)
            {
                return false;
            }
            if (UnityMessages.Contains(method.Name))
            {
                return true;
            }
            if (method.Name.StartsWith("<", StringComparison.Ordinal))
            {
                return false;
            }
            if (FullApiTypes.Contains(method.DeclaringType))
            {
                return true;
            }
            ParameterInfo[] parameters = method.GetParameters();
            return parameters.Length <= 1 && parameters.All(p => !p.ParameterType.IsByRef && !p.IsOut);
        }

        private static void Wrap(MethodInfo method, HarmonyMethod enter)
        {
            if (!PatchedMethods.Add(method))
            {
                return;
            }
            try
            {
                Plugin.Harmony.Patch(method, prefix: enter, finalizer: finalizer);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Context patcher: couldn't wrap {method.DeclaringType?.Name}.{method.Name}: {e.Message}");
            }
        }

        private static void Prefix(Component __instance, out int __state)
        {
            __state = PlayerContext.Current;
            if (PlayerContext.Active)
            {
                PlayerContext.Enter(Owners.Of(__instance));
            }
        }

        /// <summary>
        /// Trigger and collision callbacks (PLAN.md section 2). A player's own parts always act for that player.
        /// Anything else that touches a player's V1 (a hurt zone, an explosion, blood, a rocket being ridden)
        /// acts for the player it touched. Otherwise it acts for whoever spawned it.
        /// </summary>
        private static void PhysicsPrefix(Component __instance, object __0, out int __state)
        {
            __state = PlayerContext.Current;
            if (!PlayerContext.Active)
            {
                return;
            }
            int slot = Owners.BodyOf(__instance);
            if (slot < 0)
            {
                Component other = __0 as Component ?? (__0 as Collision)?.collider ?? (Component)(__0 as GameObject)?.transform;
                slot = Owners.BodyOf(other);
            }
            if (slot < 0)
            {
                slot = Owners.Of(__instance);
            }
            PlayerContext.Enter(slot);
        }

        /// <summary>
        /// Wraps the component types of something player 2 just spawned (a bullet, coin, rocket...), before its
        /// first frame. Each prefab is only scanned once.
        /// </summary>
        public static void EnsureTypesForSpawn(UnityEngine.Object original, GameObject spawned)
        {
            if (original != null && !CheckedPrefabs.Add(original.GetInstanceID()))
            {
                return;
            }
            List<Type> fresh = new List<Type>();
            foreach (MonoBehaviour behaviour in spawned.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour != null && behaviour.GetType().Assembly == GameAssembly && !PatchedTypes.Contains(behaviour.GetType()))
                {
                    fresh.Add(behaviour.GetType());
                }
            }
            if (fresh.Count > 0)
            {
                PatchTypes(fresh.Distinct());
            }
        }

        private static void IteratorPrefix(object __instance, out int __state)
        {
            __state = PlayerContext.Current;
            if (PlayerContext.Active && IteratorThis.TryGetValue(__instance.GetType(), out FieldInfo self))
            {
                PlayerContext.Enter(Owners.Of(self.GetValue(__instance) as Component));
            }
        }

        private static Exception Finalizer(Exception __exception, int __state)
        {
            PlayerContext.Exit(__state);
            return __exception;
        }
    }
}
