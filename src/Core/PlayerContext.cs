using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The "current player" switch (PLAN.md section 2). The game reaches the player through MonoSingleton&lt;T&gt;.Instance;
    /// while code runs on behalf of player 2, every per-player singleton points at player 2's object instead.
    /// Switching writes the singletons' private static fields directly, so no game events fire. It happens a few
    /// hundred times a frame, so all the fields are written by one generated method per switch.
    /// </summary>
    internal static class PlayerContext
    {
        public const int P1 = 0;
        public const int P2 = 1;

        /// <summary>Whose objects the per-player singletons point at right now.</summary>
        public static int Current { get; private set; }

        /// <summary>True while a second player exists in the current level.</summary>
        public static bool Active { get; private set; }

        /// <summary>Number of switches since the level started (diagnostics).</summary>
        public static long SwitchCount { get; private set; }

        /// <summary>
        /// How many wrapped game methods are running right now. 0 means the engine called straight in (a frame,
        /// physics, an animation event); more means game code is calling other game code, which keeps the caller's
        /// player for enemies (see <see cref="SplitOwner.FollowsTarget"/>).
        /// </summary>
        public static int Depth;

        /// <summary>Whose code is acting for the current player right now: theirs, or something else's (an enemy's).</summary>
        public enum ActorKind
        {
            /// <summary>Shared code (the level, menus), or code acting for a player it touched.</summary>
            None,

            /// <summary>The player's own code: their V1, weapons, and what they spawned.</summary>
            Player,

            /// <summary>An enemy's code (or something it spawned) acting for the player it's after.</summary>
            Hostile,
        }

        public static ActorKind Actor;

        /// <summary>
        /// Called after every switch with the new player: per-player state that isn't a singleton (the portal manager's
        /// renderer, <see cref="SplitPortals"/>). Null when nothing needs it.
        /// </summary>
        public static Action<int> Switched;

        /// <summary>The current player and actor, packed so a patch can put both back afterwards.</summary>
        public static int Save()
        {
            return Current | ((int)Actor << 4);
        }

        public static void Restore(int saved)
        {
            Exit(saved & 15);
            Actor = (ActorKind)(saved >> 4);
        }

        /// <summary>
        /// Who shared code (menus, level scripts) acts for: player 1, except while the pause menu is open, when it's
        /// the player who opened it. That way the menu's settings pages, controls page and button prompts all work
        /// with the menu owner's controls and settings; gameplay is frozen meanwhile.
        /// </summary>
        public static int Baseline { get; private set; }

        public static void SetBaseline(int slot)
        {
            Baseline = Active ? slot : P1;
            if (Active && Current != Baseline)
            {
                Apply(Baseline);
            }
            SyncTable(Baseline);
        }

        private static readonly List<Binding> Bindings = new List<Binding>();

        // Each player's instances in binding order, and the generated method that makes one set current.
        private static readonly MonoSingleton[][] SlotInstances = new MonoSingleton[2][];
        private static Action<MonoSingleton[]> setAll;
        private static readonly Dictionary<Type, MonoSingleton> SingletonTable =
            Traverse.Create(typeof(MonoSingleton)).Field("s_Instances").GetValue<Dictionary<Type, MonoSingleton>>();

        /// <summary>One per-player singleton type: its static-field setter and each player's instance.</summary>
        private sealed class Binding
        {
            public Type Type;
            public readonly MonoSingleton[] PerSlot = new MonoSingleton[2];
        }

        /// <summary>
        /// Plain static fields the game keeps once but each player needs their own of. Auto-aim on/off is a static
        /// on the auto-aim component: whichever player's loaded or changed last decided it for both.
        /// </summary>
        private static readonly FieldInfo[] PerPlayerStaticFields =
        {
            AccessTools.Field(typeof(CameraFrustumTargeter), nameof(CameraFrustumTargeter.isEnabled)),
        };

        private static List<PerPlayerStatic> statics;

        /// <summary>A static field with one value per player, swapped in and out with the singletons.</summary>
        private abstract class PerPlayerStatic
        {
            public abstract void Fill();

            public abstract void Swap(int from, int to);
        }

        /// <summary>Typed, so swapping a bool doesn't allocate (it happens around a hundred times a frame).</summary>
        private sealed class PerPlayerStatic<T> : PerPlayerStatic
        {
            private readonly Func<T> get;
            private readonly Action<T> set;
            private readonly T[] values = new T[2];

            public PerPlayerStatic(FieldInfo field)
            {
                DynamicMethod getter = new DynamicMethod("Get_" + field.Name, typeof(T), Type.EmptyTypes, typeof(PlayerContext).Module, true);
                ILGenerator il = getter.GetILGenerator();
                il.Emit(OpCodes.Ldsfld, field);
                il.Emit(OpCodes.Ret);
                this.get = (Func<T>)getter.CreateDelegate(typeof(Func<T>));
                DynamicMethod setter = new DynamicMethod("Set_" + field.Name, typeof(void), new[] { typeof(T) }, typeof(PlayerContext).Module, true);
                il = setter.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Stsfld, field);
                il.Emit(OpCodes.Ret);
                this.set = (Action<T>)setter.CreateDelegate(typeof(Action<T>));
            }

            /// <summary>Both players start with the game's current value.</summary>
            public override void Fill()
            {
                this.values[P1] = this.values[P2] = this.get();
            }

            public override void Swap(int from, int to)
            {
                this.values[from] = this.get();
                this.set(this.values[to]);
            }
        }

        private static List<PerPlayerStatic> CreateStatics()
        {
            List<PerPlayerStatic> list = new List<PerPlayerStatic>();
            foreach (FieldInfo field in PerPlayerStaticFields)
            {
                if (field == null || !field.IsStatic)
                {
                    Plugin.Log.LogWarning($"A per-player static field is missing in this game version; it stays shared");
                    continue;
                }
                list.Add((PerPlayerStatic)Activator.CreateInstance(typeof(PerPlayerStatic<>).MakeGenericType(field.FieldType), field));
            }
            return list;
        }

        /// <summary>
        /// Starts a two-player level: each entry maps a singleton type to player 1's and player 2's instance.
        /// </summary>
        public static void Begin(IEnumerable<KeyValuePair<Type, MonoSingleton[]>> perPlayer)
        {
            Bindings.Clear();
            foreach (KeyValuePair<Type, MonoSingleton[]> pair in perPlayer)
            {
                Binding binding = new Binding { Type = pair.Key };
                binding.PerSlot[P1] = pair.Value[P1];
                binding.PerSlot[P2] = pair.Value[P2];
                Bindings.Add(binding);
            }
            setAll = MakeSetter(Bindings);
            for (int slot = P1; slot <= P2; slot++)
            {
                SlotInstances[slot] = new MonoSingleton[Bindings.Count];
                for (int i = 0; i < Bindings.Count; i++)
                {
                    SlotInstances[slot][i] = Bindings[i].PerSlot[slot];
                }
            }
            statics = statics ?? CreateStatics();
            foreach (PerPlayerStatic field in statics)
            {
                field.Fill();
            }
            Current = P1;
            Baseline = P1;
            SwitchCount = 0;
            Active = true;
            Apply(P1);
            SyncTable(P1);
        }

        /// <summary>Ends two-player mode (level unloading). Leaves the singletons on player 1.</summary>
        public static void End()
        {
            if (Active)
            {
                Apply(P1);
                SyncTable(P1);
            }
            Active = false;
            Baseline = P1;
            Current = P1;
            Actor = ActorKind.None;
            Depth = 0;
            Bindings.Clear();
            setAll = null;
            SlotInstances[P1] = SlotInstances[P2] = null;
        }

        /// <summary>Makes <paramref name="slot"/> current and returns who was current before.</summary>
        public static int Enter(int slot)
        {
            int previous = Current;
            if (Active && slot != previous && slot >= 0)
            {
                Apply(slot);
            }
            return previous;
        }

        /// <summary>Goes back to the player returned by <see cref="Enter"/>.</summary>
        public static void Exit(int previous)
        {
            if (Current != previous)
            {
                Apply(previous);
            }
        }

        /// <summary>Player 2's (or 1's) instance of a per-player singleton type, or null if the type isn't switched.</summary>
        public static MonoSingleton InstanceFor(Type type, int slot)
        {
            foreach (Binding binding in Bindings)
            {
                if (binding.Type == type)
                {
                    return binding.PerSlot[slot];
                }
            }
            return null;
        }

        public static IEnumerable<Type> SwitchedTypes
        {
            get
            {
                foreach (Binding binding in Bindings)
                {
                    yield return binding.Type;
                }
            }
        }

        private static void Apply(int slot)
        {
            if (!Active && slot != P1)
            {
                return;
            }
            if (Active)
            {
                for (int i = 0; i < statics.Count; i++)
                {
                    statics[i].Swap(Current, slot);
                }
            }
            setAll?.Invoke(SlotInstances[slot]);
            Current = slot;
            SwitchCount++;
            Switched?.Invoke(slot);
        }

        /// <summary>
        /// The game's by-type singleton table (MonoSingleton.GetInstance) follows the baseline player only: the game
        /// itself never reads it, and keeping it in step with every switch cost more than the switch.
        /// </summary>
        private static void SyncTable(int slot)
        {
            foreach (Binding binding in Bindings)
            {
                MonoSingleton instance = binding.PerSlot[slot];
                if (instance != null)
                {
                    SingletonTable[binding.Type] = instance;
                }
            }
        }

        /// <summary>
        /// Builds one method that writes every bound MonoSingleton&lt;T&gt;'s private static "instance" field from an
        /// array of instances (in binding order).
        /// </summary>
        private static Action<MonoSingleton[]> MakeSetter(List<Binding> bindings)
        {
            DynamicMethod method = new DynamicMethod("SetInstances", typeof(void), new[] { typeof(MonoSingleton[]) }, typeof(PlayerContext).Module, true);
            ILGenerator il = method.GetILGenerator();
            for (int i = 0; i < bindings.Count; i++)
            {
                Type generic = typeof(MonoSingleton<>).MakeGenericType(bindings[i].Type);
                FieldInfo field = generic.GetField("instance", BindingFlags.NonPublic | BindingFlags.Static)
                    ?? throw new MissingFieldException(generic.FullName, "instance");
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldelem_Ref);
                il.Emit(OpCodes.Castclass, bindings[i].Type);
                il.Emit(OpCodes.Stsfld, field);
            }
            il.Emit(OpCodes.Ret);
            return (Action<MonoSingleton[]>)method.CreateDelegate(typeof(Action<MonoSingleton[]>));
        }
    }
}
