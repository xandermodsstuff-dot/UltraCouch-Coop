using System.Collections.Generic;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Marks an object tree as belonging to one player: a player's V1, or something spawned on their behalf.
    /// </summary>
    internal class SplitOwner : MonoBehaviour
    {
        public int Slot;
    }

    /// <summary>
    /// Answers "which player does this component act for?" by finding the nearest <see cref="SplitOwner"/> above it.
    /// Answers are cached per component; -1 means "nobody in particular" (leave the current player as it is).
    /// </summary>
    internal static class Owners
    {
        public const int None = -1;

        private static readonly Dictionary<int, int> Cache = new Dictionary<int, int>();

        public static int Of(Component component)
        {
            if (component == null)
            {
                return None;
            }
            int id = component.GetInstanceID();
            if (Cache.TryGetValue(id, out int slot))
            {
                return slot;
            }
            SplitOwner owner = component.GetComponentInParent<SplitOwner>(true);
            slot = owner != null ? owner.Slot : None;
            Cache[id] = slot;
            return slot;
        }

        /// <summary>Tags an object tree, and forgets cached answers so its children are looked up again.</summary>
        public static SplitOwner Mark(GameObject root, int slot)
        {
            SplitOwner owner = root.GetComponent<SplitOwner>();
            if (owner == null)
            {
                owner = root.AddComponent<SplitOwner>();
            }
            owner.Slot = slot;
            Cache.Clear();
            return owner;
        }

        public static void Clear()
        {
            Cache.Clear();
        }
    }
}
