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
    /// Switching writes the singletons' private static fields directly, so no game events fire.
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
        }

        private static readonly List<Binding> Bindings = new List<Binding>();
        private static readonly Dictionary<Type, MonoSingleton> SingletonTable =
            Traverse.Create(typeof(MonoSingleton)).Field("s_Instances").GetValue<Dictionary<Type, MonoSingleton>>();

        /// <summary>One per-player singleton type: its static-field setter and each player's instance.</summary>
        private sealed class Binding
        {
            public Type Type;
            public Action<object> Set;
            public readonly MonoSingleton[] PerSlot = new MonoSingleton[2];
        }

        /// <summary>
        /// Starts a two-player level: each entry maps a singleton type to player 1's and player 2's instance.
        /// </summary>
        public static void Begin(IEnumerable<KeyValuePair<Type, MonoSingleton[]>> perPlayer)
        {
            Bindings.Clear();
            foreach (KeyValuePair<Type, MonoSingleton[]> pair in perPlayer)
            {
                Binding binding = new Binding { Type = pair.Key, Set = MakeSetter(pair.Key) };
                binding.PerSlot[P1] = pair.Value[P1];
                binding.PerSlot[P2] = pair.Value[P2];
                Bindings.Add(binding);
            }
            Current = P1;
            Baseline = P1;
            SwitchCount = 0;
            Active = true;
            Apply(P1);
        }

        /// <summary>Ends two-player mode (level unloading). Leaves the singletons on player 1.</summary>
        public static void End()
        {
            if (Active)
            {
                Apply(P1);
            }
            Active = false;
            Baseline = P1;
            Current = P1;
            Bindings.Clear();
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
            for (int i = 0; i < Bindings.Count; i++)
            {
                Binding binding = Bindings[i];
                MonoSingleton instance = binding.PerSlot[slot];
                binding.Set(instance);
                if (instance != null)
                {
                    SingletonTable[binding.Type] = instance;
                }
            }
            Current = slot;
            SwitchCount++;
        }

        /// <summary>Builds a fast setter for MonoSingleton&lt;T&gt;'s private static "instance" field.</summary>
        private static Action<object> MakeSetter(Type type)
        {
            Type generic = typeof(MonoSingleton<>).MakeGenericType(type);
            FieldInfo field = generic.GetField("instance", BindingFlags.NonPublic | BindingFlags.Static);
            if (field == null)
            {
                throw new MissingFieldException(generic.FullName, "instance");
            }
            DynamicMethod method = new DynamicMethod("SetInstance_" + type.Name, typeof(void), new[] { typeof(object) }, typeof(PlayerContext).Module, true);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, type);
            il.Emit(OpCodes.Stsfld, field);
            il.Emit(OpCodes.Ret);
            return (Action<object>)method.CreateDelegate(typeof(Action<object>));
        }
    }
}
