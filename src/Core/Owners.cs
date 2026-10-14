using System.Collections.Generic;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Marks an object tree as belonging to one player: a player's V1 (<see cref="Body"/>), a per-player helper, or
    /// something spawned on a player's behalf (their bullets, coins, rockets).
    /// </summary>
    internal class SplitOwner : MonoBehaviour
    {
        public int Slot;

        /// <summary>True on a player's V1 itself (the "Player" tree), false on helpers and spawned objects.</summary>
        public bool Body;
    }

    /// <summary>
    /// Answers "which player does this component act for?" by finding the nearest <see cref="SplitOwner"/> above it.
    /// Answers are cached per object; -1 means "nobody in particular" (leave the current player as it is).
    /// </summary>
    internal static class Owners
    {
        public const int None = -1;

        // Cached answer per instance id: owner slot + 1 in the low bits (0 = none), plus BodyFlag.
        private const int BodyFlag = 16;
        private static readonly Dictionary<int, int> Cache = new Dictionary<int, int>();

        public static int Of(Component component)
        {
            int code = Lookup(component);
            return (code & 15) - 1;
        }

        /// <summary>The player whose V1 this is part of, or -1 (spawned objects and helpers don't count).</summary>
        public static int BodyOf(Component component)
        {
            int code = Lookup(component);
            return (code & BodyFlag) != 0 ? (code & 15) - 1 : None;
        }

        // Single components owned by a player but sitting on a shared object (player 1's input manager, renderer,
        // assist settings), which a tag on the object would wrongly extend to everything else on it.
        private static readonly Dictionary<int, int> ComponentOverrides = new Dictionary<int, int>();

        public static void SetComponentOwner(Component component, int slot)
        {
            if (component != null)
            {
                ComponentOverrides[component.GetInstanceID()] = slot + 1;
            }
        }

        private static int Lookup(Component component)
        {
            if (component == null)
            {
                return 0;
            }
            int id = component.GetInstanceID();
            if (ComponentOverrides.TryGetValue(id, out int overridden))
            {
                return overridden;
            }
            if (Cache.TryGetValue(id, out int code))
            {
                return code;
            }
            SplitOwner owner = component.GetComponentInParent<SplitOwner>(true);
            code = owner != null ? (owner.Slot + 1) | (owner.Body ? BodyFlag : 0) : 0;
            Cache[id] = code;
            return code;
        }

        /// <summary>Tags an object tree, and forgets cached answers so its children are looked up again.</summary>
        public static SplitOwner Mark(GameObject root, int slot, bool body = false)
        {
            SplitOwner owner = root.GetComponent<SplitOwner>();
            if (owner == null)
            {
                owner = root.AddComponent<SplitOwner>();
            }
            owner.Slot = slot;
            owner.Body = body;
            Cache.Clear();
            return owner;
        }

        /// <summary>
        /// Tags a freshly spawned object. Its components' Awake/OnEnable already ran inside Instantiate, before this
        /// tag existed, and may have cached "nobody" for themselves; those answers are replaced. (Clearing the whole
        /// cache on every bullet would be wasteful.)
        /// </summary>
        public static void MarkSpawned(GameObject root, int slot)
        {
            SplitOwner owner = root.GetComponent<SplitOwner>();
            if (owner == null)
            {
                owner = root.AddComponent<SplitOwner>();
            }
            owner.Slot = slot;
            owner.Body = false;
            foreach (Component component in root.GetComponentsInChildren<Component>(true))
            {
                if (component != null)
                {
                    Cache[component.GetInstanceID()] = slot + 1;
                }
            }
        }

        public static void Clear()
        {
            Cache.Clear();
            ComponentOverrides.Clear();
        }
    }
}
