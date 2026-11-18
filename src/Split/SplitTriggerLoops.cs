using System.Collections.Generic;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Breaks event-trigger loops that only two players can start. Some levels switch something with a pair of
    /// trigger boxes, one on each side: walking into one turns on the other box and turns itself off (8-2's street,
    /// split in two by the canal portal, switches its music and ambiance this way). One player can only stand in one
    /// box at a time. With one player in each, the box that comes on finds a player already inside, fires, turns the
    /// first back on, which fires for the other player... every physics step: each switch replays music and
    /// re-enters every trigger the boxes touch (8-2 dropped to 5 fps).
    /// <para>So a box that fires for the same player three times within a second, while that player hasn't left it,
    /// stops firing for them until they walk out. A box in single-player can't fire that fast.</para>
    /// </summary>
    internal static class SplitTriggerLoops
    {
        private const int Limit = 3;
        private const float Window = 1f;

        private sealed class Entry
        {
            public readonly float[] Times = new float[Limit];
            public int Next;
            public bool Held;
        }

        private static readonly Dictionary<long, Entry> Entries = new Dictionary<long, Entry>();

        /// <summary>For the test bridge: how many re-fires were held back, and the last box that was.</summary>
        public static int Held { get; private set; }

        public static string LastHeld { get; private set; }

        public static void End()
        {
            Entries.Clear();
            Held = 0;
            LastHeld = null;
        }

        private static long Key(Object trigger, int slot)
        {
            return ((long)trigger.GetInstanceID() << 2) | (uint)slot;
        }

        /// <summary>A player is entering an event trigger box. False: it's looping, ignore this entry.</summary>
        public static bool AllowEnter(ObjectActivator activator, Collider player, int slot)
        {
            if (activator.oneTime)
            {
                return true;
            }
            long key = Key(activator, slot);
            if (!Entries.TryGetValue(key, out Entry entry))
            {
                entry = new Entry();
                for (int i = 0; i < Limit; i++)
                {
                    entry.Times[i] = float.NegativeInfinity;
                }
                Entries[key] = entry;
            }
            float now = Time.time;
            if (entry.Held)
            {
                if (Inside(activator, player))
                {
                    Held++;
                    return false;
                }
                // They left without the box seeing it (it was off): a real entry again.
                entry.Held = false;
            }
            // The oldest of the last few entries: if it's recent, this is the loop.
            float oldest = entry.Times[entry.Next];
            entry.Times[entry.Next] = now;
            entry.Next = (entry.Next + 1) % Limit;
            if (now - oldest < Window && Inside(activator, player))
            {
                entry.Held = true;
                Held++;
                LastHeld = activator.name;
                Plugin.Log.LogInfo($"Triggers: {Dump.PathOf(activator.transform)} keeps firing for player {slot + 1} (switched back on around them by the other player's side); held until they leave it");
                return false;
            }
            return true;
        }

        /// <summary>A player is leaving an event trigger box. False if its entry was ignored (so its count stays right).</summary>
        public static bool AllowExit(ObjectActivator activator, int slot)
        {
            if (Entries.TryGetValue(Key(activator, slot), out Entry entry) && entry.Held)
            {
                entry.Held = false;
                return false;
            }
            return true;
        }

        private static bool Inside(ObjectActivator activator, Collider player)
        {
            Collider box = activator.GetComponent<Collider>();
            if (box == null || player == null)
            {
                return false;
            }
            Bounds bounds = box.bounds;
            if (bounds.size == Vector3.zero)
            {
                // Switched off: Unity reports no bounds. It was switched on around them a moment ago.
                return true;
            }
            bounds.Expand(1f);
            return bounds.Intersects(player.bounds);
        }
    }
}
