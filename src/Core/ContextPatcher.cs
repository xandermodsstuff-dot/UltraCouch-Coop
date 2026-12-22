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

        /// <summary>
        /// The wrapper's own prefixes run after every other patch's prefix on the same method (but one: blood pickup,
        /// <see cref="BloodPickupPatch"/>, which must decide last), and its finalizer before every other finalizer,
        /// so it always sits innermost. Another patch that switches the player and switches back (the Sandbox spawn
        /// menu acts for whoever opened it) then unwinds around it. With equal priorities both would unwind in the
        /// order they switched, and the wrapper's restore, coming last, put back the other patch's player: player 2
        /// stayed current after the spawn menu's frame once its type was wrapped ahead of time.
        /// </summary>
        private static void MakeHooks()
        {
            const int Innermost = Priority.Last + 1;
            const int UnwindsFirst = Priority.First - 1;
            prefix = prefix ?? new HarmonyMethod(typeof(ContextPatcher), nameof(Prefix)) { priority = Innermost };
            iteratorPrefix = iteratorPrefix ?? new HarmonyMethod(typeof(ContextPatcher), nameof(IteratorPrefix)) { priority = Innermost };
            physicsPrefix = physicsPrefix ?? new HarmonyMethod(typeof(ContextPatcher), nameof(PhysicsPrefix)) { priority = Innermost };
            finalizer = finalizer ?? new HarmonyMethod(typeof(ContextPatcher), nameof(Finalizer)) { priority = UnwindsFirst };
        }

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
            PatchTypes(types, quiet: false);
        }

        /// <summary>Wraps these types (and their game base types); <paramref name="quiet"/> skips the log line.</summary>
        public static void PatchTypes(IEnumerable<Type> types, bool quiet)
        {
            MakeHooks();

            Stopwatch watch = Stopwatch.StartNew();
            int before = PatchedMethods.Count;
            int typeCount = 0;
            List<string> names = null;
            foreach (Type type in types)
            {
                for (Type t = type; t != null && t.Assembly == GameAssembly && !t.IsGenericType; t = t.BaseType)
                {
                    if (!PatchedTypes.Add(t))
                    {
                        break;
                    }
                    typeCount++;
                    if (typeCount <= 4)
                    {
                        (names = names ?? new List<string>()).Add(t.Name);
                    }
                    PatchType(t);
                    if (PlayerContext.Active)
                    {
                        ContextWarmUp.WrappedOnDemand(t);
                    }
                }
            }
            if (typeCount > 0 && !quiet)
            {
                string which = typeCount <= 4 ? " (" + string.Join(", ", names) + ")" : "";
                Plugin.Log.LogInfo($"Context patcher: {typeCount} types{which}, {PatchedMethods.Count - before} methods wrapped in {watch.ElapsedMilliseconds} ms (total {PatchedMethods.Count})");
            }
        }

        private static void PatchType(Type type)
        {
            foreach (KeyValuePair<MethodInfo, HarmonyMethod> wrap in Plan(type))
            {
                Wrap(wrap.Key, wrap.Value);
            }
        }

        /// <summary>
        /// The methods of one type (not its base types) that get wrapped, each with its prefix. Coroutines' owners
        /// are registered here, so their MoveNext can be wrapped later (<see cref="ContextWarmUp"/>).
        /// </summary>
        public static List<KeyValuePair<MethodInfo, HarmonyMethod>> Plan(Type type)
        {
            MakeHooks();
            List<KeyValuePair<MethodInfo, HarmonyMethod>> plan = new List<KeyValuePair<MethodInfo, HarmonyMethod>>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (MethodInfo method in type.GetMethods(flags))
            {
                if (ShouldWrap(method))
                {
                    bool physics = PhysicsMessages.Contains(method.Name) && method.GetParameters().Length == 1;
                    plan.Add(new KeyValuePair<MethodInfo, HarmonyMethod>(method, physics ? physicsPrefix : prefix));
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
                plan.Add(new KeyValuePair<MethodInfo, HarmonyMethod>(moveNext, iteratorPrefix));
            }
            return plan;
        }

        /// <summary>Wraps one planned method ahead of time (<see cref="ContextWarmUp"/>).</summary>
        public static void WrapPlanned(MethodInfo method, HarmonyMethod enter)
        {
            Wrap(method, enter);
        }

        /// <summary>A type whose planned methods have all been wrapped ahead of time counts as wrapped.</summary>
        public static void MarkWrapped(Type type)
        {
            PatchedTypes.Add(type);
        }

        /// <summary>The game types a type's wrapping also covers: itself and its game base classes.</summary>
        public static IEnumerable<Type> WithGameBases(Type type)
        {
            for (Type t = type; t != null && t.Assembly == GameAssembly && !t.IsGenericType; t = t.BaseType)
            {
                yield return t;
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

        /// <summary>
        /// Weapons' projectiles: when a player's own shot touches the other player, the rest of its code keeps acting
        /// for the player who fired it (their style, their explosion).
        /// </summary>
        private static readonly HashSet<Type> Shots = new HashSet<Type>
        {
            typeof(Projectile), typeof(Cannonball), typeof(BlackHoleProjectile), typeof(Grenade), typeof(Nail),
            typeof(Harpoon), typeof(Coin), typeof(Chainsaw), typeof(Explosion),
        };

        /// <summary>A touch callback running for the player it touched.</summary>
        private struct Touch
        {
            public SplitOwner Owner;
            public int Slot;
            public int Depth;
        }

        // Touch callbacks running right now, innermost last (one, as good as always).
        private static readonly List<Touch> Touches = new List<Touch>();

        /// <summary>Forgets touches in progress (split-screen ending, or a frame that didn't unwind).</summary>
        public static void ResetTouches()
        {
            Touches.Clear();
        }

        /// <summary>Wrapped calls so far (the test bridge's frame timing reads it).</summary>
        public static int Calls;

        internal static void Prefix(Component __instance, out int __state)
        {
            Calls++;
            __state = PlayerContext.Save();
            if (PlayerContext.Active)
            {
                EnterOwner(__instance, PlayerContext.Depth == 0);
            }
            PlayerContext.Depth++;
        }

        /// <summary>
        /// Switches to a component's owner. An enemy only takes over when the engine called straight in; game code
        /// calling into it keeps its own player (a player's hit or kill stays theirs).
        /// </summary>
        private static void EnterOwner(Component component, bool fromEngine)
        {
            if (component == null)
            {
                return;
            }
            SplitOwner owner = Owners.OwnerOf(component);
            if (Touches.Count > 0 && (object)owner != null && ReferenceEquals(Touches[Touches.Count - 1].Owner, owner))
            {
                // Something a player touched, calling its own next step (a pickup giving its power-up, a pad launching):
                // still for the player who touched it, not for whoever it was spawned for.
                PlayerContext.Enter(Touches[Touches.Count - 1].Slot);
                return;
            }
            if ((object)owner == null)
            {
                // A player's helper on a shared object (their input manager...), or nobody's.
                int slot = Owners.Of(component);
                if (slot >= 0)
                {
                    PlayerContext.Enter(slot);
                    PlayerContext.Actor = PlayerContext.ActorKind.Player;
                }
            }
            else if (!owner.FollowsTarget)
            {
                PlayerContext.Enter(owner.Slot);
                PlayerContext.Actor = owner.IsPlayers ? PlayerContext.ActorKind.Player : PlayerContext.ActorKind.Hostile;
            }
            else if (fromEngine)
            {
                PlayerContext.Enter(owner.Slot);
                PlayerContext.Actor = PlayerContext.ActorKind.Hostile;
            }
        }

        /// <summary>
        /// Trigger and collision callbacks. A player's own parts always act for that player.
        /// Anything else that touches a player's V1 (a hurt zone, an explosion, blood, a rocket being ridden)
        /// acts for the player it touched. Otherwise it acts for whoever spawned it.
        /// </summary>
        private static void PhysicsPrefix(Component __instance, object __0, out int __state)
        {
            Calls++;
            __state = PlayerContext.Save();
            bool fromEngine = PlayerContext.Depth == 0;
            PlayerContext.Depth++;
            if (!PlayerContext.Active)
            {
                return;
            }
            int slot = Owners.BodyOf(__instance);
            if (slot >= 0)
            {
                PlayerContext.Enter(slot);
                PlayerContext.Actor = PlayerContext.ActorKind.Player;
                return;
            }
            Component other = __0 as Component ?? (__0 as Collision)?.collider ?? (Component)(__0 as GameObject)?.transform;
            slot = Owners.BodyOf(other);
            if (slot >= 0)
            {
                // Touching a player: acts for them, but it's still whatever it was (an enemy's sword, a hazard).
                PlayerContext.Enter(slot);
                SplitOwner owner = Owners.OwnerOf(__instance);
                if ((object)owner != null && !owner.FollowsTarget && !(owner.PlayerMade && Shots.Contains(__instance.GetType())))
                {
                    Touches.Add(new Touch { Owner = owner, Slot = slot, Depth = PlayerContext.Depth - 1 });
                }
            }
            else
            {
                EnterOwner(__instance, fromEngine);
            }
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
            Calls++;
            __state = PlayerContext.Save();
            if (PlayerContext.Active && IteratorThis.TryGetValue(__instance.GetType(), out FieldInfo self))
            {
                EnterOwner(self.GetValue(__instance) as Component, PlayerContext.Depth == 0);
            }
            PlayerContext.Depth++;
        }

        internal static Exception Finalizer(Exception __exception, int __state)
        {
            PlayerContext.Depth--;
            while (Touches.Count > 0 && Touches[Touches.Count - 1].Depth >= PlayerContext.Depth)
            {
                Touches.RemoveAt(Touches.Count - 1);
            }
            PlayerContext.Restore(__state);
            return __exception;
        }

        /// <summary>
        /// Level objects whose trigger callbacks keep acting for "the player" (player 1, or player 2 while player 1
        /// is down) whoever touched them (stage 8 decisions):
        /// - the level end (FinalPit): its own patches run the game's end for player 1, who holds the results screen;
        /// - the level-start trigger (PlayerActivator): activates player 1 as the game does, and player 2 alongside;
        /// - platformer sections, Sisyphus Prime's intro and the Cyber Grind: one-player set pieces, stage 9.
        /// Checkpoints act for the player who touched them, like everything else.
        /// </summary>
        private static readonly HashSet<string> PhysicsExcluded = new HashSet<string>
        {
            "FinalPit", "PlayerActivator", "SisyphusPrimeIntro", "PlatformerCameraSetter", "PlatformerEnding",
            "EndlessGrid",
        };

        private static bool physicsWrapped;

        /// <summary>
        /// Wraps the trigger and collision callbacks of every game component type (once per game run), so anything
        /// that touches a player acts for that player: an enemy's explosion, shockwave, flames or sword hurt the
        /// player they touched, a pickup goes to whoever picked it up. Without this only types already wrapped for
        /// a player did, and anything else "touched" player 1 whoever touched it.
        /// </summary>
        public static void WrapPhysicsCallbacks()
        {
            if (physicsWrapped)
            {
                return;
            }
            physicsWrapped = true;
            MakeHooks();
            Stopwatch watch = Stopwatch.StartNew();
            int before = PatchedMethods.Count;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (Type type in AccessTools.GetTypesFromAssembly(GameAssembly))
            {
                if (type.IsGenericTypeDefinition || !typeof(MonoBehaviour).IsAssignableFrom(type) || PhysicsExcluded.Contains(type.Name))
                {
                    continue;
                }
                foreach (MethodInfo method in type.GetMethods(flags))
                {
                    if (PhysicsMessages.Contains(method.Name) && !method.IsAbstract && method.GetMethodBody() != null && method.GetParameters().Length <= 1)
                    {
                        Wrap(method, method.GetParameters().Length == 1 ? physicsPrefix : prefix);
                    }
                }
            }
            Plugin.Log.LogInfo($"Context patcher: {PatchedMethods.Count - before} trigger/collision callbacks wrapped in {watch.ElapsedMilliseconds} ms");
        }
    }
}
