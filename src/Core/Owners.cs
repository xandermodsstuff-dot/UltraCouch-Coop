using System.Collections.Generic;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Marks an object tree as belonging to one player: a player's V1 (<see cref="Body"/>), a per-player helper,
    /// something spawned on a player's behalf (their bullets, coins, rockets), or an enemy, which acts for the player
    /// it's targeting (<see cref="FollowsTarget"/>; its <see cref="Slot"/> changes as it switches target).
    /// </summary>
    internal class SplitOwner : MonoBehaviour
    {
        public int Slot;

        /// <summary>True on a player's V1 itself (the "Player" tree), false on helpers and spawned objects.</summary>
        public bool Body;

        /// <summary>
        /// An enemy: its code runs as its current target, but only when the engine calls it (its frame, physics,
        /// animation events). A player's code calling into it (a hit, a kill) keeps acting for that player, so kills
        /// and style go to the attacker.
        /// </summary>
        public bool FollowsTarget;

        /// <summary>
        /// Spawned by a player's own code (their bullet, rocket, explosion), so it's that player's attack. False for
        /// things spawned while acting for a player on someone else's behalf: an enemy's shot at player 2.
        /// </summary>
        public bool PlayerMade;

        /// <summary>A player's V1 or something that player made: their attack, for friendly fire and kill credit.</summary>
        public bool IsPlayers => this.Body || this.PlayerMade;
    }

    /// <summary>
    /// Answers "which player does this component act for?" by finding the nearest <see cref="SplitOwner"/> above it.
    /// The owner found is cached per object (an enemy's owner changes slot without the cache changing); -1 means
    /// "nobody in particular" (leave the current player as it is).
    /// </summary>
    internal static class Owners
    {
        public const int None = -1;

        // Instance id -> nearest owner (null = none).
        private static readonly Dictionary<int, SplitOwner> Cache = new Dictionary<int, SplitOwner>();

        // Single components owned by a player but sitting on a shared object (player 1's input manager, renderer,
        // assist settings), which a tag on the object would wrongly extend to everything else on it.
        private static readonly Dictionary<int, int> ComponentOverrides = new Dictionary<int, int>();

        public static int Of(Component component)
        {
            if (component == null)
            {
                return None;
            }
            if (ComponentOverrides.TryGetValue(component.GetInstanceID(), out int overridden))
            {
                return overridden;
            }
            SplitOwner owner = Lookup(component);
            return (object)owner != null ? owner.Slot : None;
        }

        /// <summary>The nearest owner tag above a component, or null (helpers on shared objects have none).</summary>
        public static SplitOwner OwnerOf(Component component)
        {
            return component == null ? null : Lookup(component);
        }

        /// <summary>The player whose V1 this is part of, or -1 (spawned objects, helpers and enemies don't count).</summary>
        public static int BodyOf(Component component)
        {
            if (component == null)
            {
                return None;
            }
            SplitOwner owner = Lookup(component);
            return (object)owner != null && owner.Body ? owner.Slot : None;
        }

        /// <summary>The player whose V1 this object is part of, or -1.</summary>
        public static int BodyOf(GameObject gameObject)
        {
            return gameObject == null ? None : BodyOf(gameObject.transform);
        }

        public static void SetComponentOwner(Component component, int slot)
        {
            if (component != null)
            {
                ComponentOverrides[component.GetInstanceID()] = slot;
            }
        }

        private static SplitOwner Lookup(Component component)
        {
            int id = component.GetInstanceID();
            if (Cache.TryGetValue(id, out SplitOwner owner))
            {
                return owner;
            }
            owner = component.GetComponentInParent<SplitOwner>(true);
            Cache[id] = owner;
            return owner;
        }

        /// <summary>Tags an object tree, and forgets cached answers so its children are looked up again.</summary>
        public static SplitOwner Mark(GameObject root, int slot, bool body = false)
        {
            SplitOwner owner = Tag(root);
            owner.Slot = slot;
            owner.Body = body;
            owner.FollowsTarget = false;
            owner.PlayerMade = true;
            Cache.Clear();
            return owner;
        }

        /// <summary>
        /// Tags a freshly spawned object. Its components' Awake/OnEnable already ran inside Instantiate, before this
        /// tag existed, and may have cached "nobody" for themselves; those answers are replaced. (Clearing the whole
        /// cache on every bullet would be wasteful.)
        /// </summary>
        public static void MarkSpawned(GameObject root, int slot, bool playerMade)
        {
            SplitOwner owner = Tag(root);
            owner.Slot = slot;
            owner.Body = false;
            owner.FollowsTarget = false;
            owner.PlayerMade = playerMade;
            Refresh(root);
        }

        /// <summary>Tags an enemy: everything under it acts for <paramref name="slot"/> until it switches target.</summary>
        public static SplitOwner MarkEnemy(GameObject root, int slot)
        {
            SplitOwner owner = Tag(root);
            owner.Slot = slot;
            owner.Body = false;
            owner.FollowsTarget = true;
            owner.PlayerMade = false;
            Refresh(root);
            return owner;
        }

        /// <summary>Looks up every component under <paramref name="root"/> again (its nearest tag may have changed).</summary>
        public static void Refresh(GameObject root)
        {
            foreach (Component component in root.GetComponentsInChildren<Component>(true))
            {
                if (component != null)
                {
                    Cache[component.GetInstanceID()] = component.GetComponentInParent<SplitOwner>(true);
                }
            }
        }

        private static SplitOwner Tag(GameObject root)
        {
            SplitOwner owner = root.GetComponent<SplitOwner>();
            return owner != null ? owner : root.AddComponent<SplitOwner>();
        }

        public static void Clear()
        {
            Cache.Clear();
            ComponentOverrides.Clear();
        }
    }
}
