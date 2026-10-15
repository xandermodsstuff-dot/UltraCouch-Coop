using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Combat rooms with two players (PLAN.md 3.11): a room that locks its doors until its enemies are dead only
    /// starts once every living player has walked into it.
    /// <list type="bullet">
    /// <item>A "fight trigger" is a trigger box with an arena on it (<see cref="ActivateArena"/>) or an event trigger
    /// (<see cref="ObjectActivator"/>) that locks doors. Everything on that box that would start the fight (the
    /// arena, its event triggers: enemies, music, boss lights) is held back together.</item>
    /// <item>The first player in: the fight waits. The room's way on (its other doors) is shut and locked straight
    /// away, so nobody can walk past it alone; the way in stays open for the partner.</item>
    /// <item>When every living player has walked into the trigger, the fight starts exactly as the game starts it
    /// (all doors lock, enemies spawn, music).</item>
    /// <item>A downed player doesn't count; with one player down the living one alone starts it. A regroup (holding
    /// the regroup button) counts as walking in.</item>
    /// </list>
    /// The way in is the room's door the first player last walked through, or else the one nearest to the partner.
    /// </summary>
    internal static class SplitArenas
    {
        private sealed class Fight
        {
            public GameObject Trigger;
            public string Name;
            public readonly List<ActivateArena> Arenas = new List<ActivateArena>();
            public readonly List<ObjectActivator> Activators = new List<ObjectActivator>();
            public Door[] Doors;

            /// <summary>Players who walked into the trigger (bit mask).</summary>
            public int Touched;
            public bool Pending;
            public bool Released;
            public int FirstIn = Owners.None;
            public Door Entry;
            public readonly List<Door> LockedByUs = new List<Door>();
            public readonly List<Component> Blocked = new List<Component>();
        }

        // Trigger object id -> its fight, or null for an object that isn't one (cached either way).
        private static readonly Dictionary<int, Fight> Fights = new Dictionary<int, Fight>();
        private static readonly List<Fight> PendingFights = new List<Fight>();

        /// <summary>The arena whose own trigger or frame is running (only those calls can be held back).</summary>
        public static ActivateArena RunningArena;

        private static bool releasing;
        private static SplitSession session;

        public static int Started { get; private set; }

        public static void Begin(SplitSession current)
        {
            session = current;
            Fights.Clear();
            PendingFights.Clear();
            Started = 0;
        }

        public static void End()
        {
            Fights.Clear();
            PendingFights.Clear();
            RunningArena = null;
            releasing = false;
            session = null;
        }

        /// <summary>A player walked into a trigger box (an arena's or an event trigger's).</summary>
        public static void Touched(GameObject trigger, int slot)
        {
            if (session == null || slot < 0 || !Alive(slot))
            {
                return;
            }
            Fight fight = Get(trigger);
            if (fight == null || fight.Released)
            {
                return;
            }
            fight.Touched |= 1 << slot;
            if (fight.Pending && AllLivingIn(fight))
            {
                Release(fight, $"player {slot + 1} came in");
            }
        }

        /// <summary>
        /// An arena on a fight trigger is starting from its own trigger or frame. False holds it back: not every
        /// living player is in yet.
        /// </summary>
        public static bool AllowArena(ActivateArena arena)
        {
            // Arenas that start when switched on are the next part of a fight already running (a level script).
            if (session == null || releasing || arena.activated || arena.activateOnEnable || RunningArena != arena)
            {
                return true;
            }
            Fight fight = Get(arena.gameObject);
            return fight == null || !fight.Arenas.Contains(arena) || Allow(fight, arena);
        }

        /// <summary>An event trigger on a fight trigger is firing. False holds it back.</summary>
        public static bool AllowActivator(ObjectActivator activator)
        {
            if (session == null || releasing || !activator.gameObject.activeSelf || (activator.activated && activator.oneTime))
            {
                return true;
            }
            Fight fight = Get(activator.gameObject);
            return fight == null || !fight.Activators.Contains(activator) || Allow(fight, activator);
        }

        /// <summary>A player regrouped next to their partner: they count as in every room the partner is waiting in.</summary>
        public static void JoinedPartner(int slot, int partner)
        {
            foreach (Fight fight in PendingFights.ToArray())
            {
                if ((fight.Touched & (1 << partner)) != 0)
                {
                    fight.Touched |= 1 << slot;
                }
            }
        }

        /// <summary>A checkpoint restart: rooms waiting for a player are forgotten and the doors locked for them unlocked.</summary>
        public static void Reset()
        {
            foreach (Fight fight in PendingFights.ToArray())
            {
                Cancel(fight, "checkpoint restart");
            }
            Fights.Clear();
        }

        /// <summary>
        /// Every frame: a room starts once every living player is in (the partner may have gone down), a room
        /// that vanished (a checkpoint reset it) lets go of its doors; each player's half says what's going on.
        /// </summary>
        public static void Tick()
        {
            if (session == null || PendingFights.Count == 0)
            {
                return;
            }
            foreach (Fight fight in PendingFights.ToArray())
            {
                if (fight.Trigger == null || (fight.Arenas.All(a => a == null) && fight.Activators.All(a => a == null)))
                {
                    Cancel(fight, "the room is gone");
                }
                else if (AllLivingIn(fight))
                {
                    Release(fight, "every living player is in");
                }
            }
            if (PendingFights.Count == 0 || SplitView.FullScreenSlot >= 0)
            {
                return;
            }
            Fight waiting = PendingFights[0];
            for (int slot = 0; slot < 2; slot++)
            {
                if (!Alive(slot))
                {
                    continue;
                }
                int other = 1 - slot;
                if ((waiting.Touched & (1 << slot)) != 0)
                {
                    HintHud.Show(slot, $"COMBAT ROOM: WAITING FOR PLAYER {other + 1}\n<size=70%>THE FIGHT STARTS WHEN YOU'RE BOTH IN</size>");
                }
                else
                {
                    HintHud.Show(slot, $"PLAYER {other + 1} IS WAITING IN A COMBAT ROOM\n<size=70%>JOIN THEM, OR HOLD {SplitRegroup.KeyName(slot)} TO REGROUP</size>");
                }
            }
        }

        /// <summary>For the test bridge: what the gate knows about a trigger.</summary>
        public static object Describe(Component trigger)
        {
            if (trigger == null || !Fights.TryGetValue(trigger.gameObject.GetInstanceID(), out Fight fight) || fight == null)
            {
                return null;
            }
            return Describe(fight);
        }

        /// <summary>For the test bridge: every room waiting for a player, and every fight trigger seen so far.</summary>
        public static object DescribeAll()
        {
            return new
            {
                started = Started,
                pending = PendingFights.Select(Describe).ToArray(),
                known = Fights.Values.Where(f => f != null).Select(Describe).ToArray(),
            };
        }

        private static object Describe(Fight fight)
        {
            return new
            {
                trigger = fight.Trigger != null ? Dump.PathOf(fight.Trigger.transform) : fight.Name + " (gone)",
                fight.Pending,
                fight.Released,
                touched = Enumerable.Range(0, 2).Where(s => (fight.Touched & (1 << s)) != 0).Select(s => s + 1).ToArray(),
                firstIn = fight.FirstIn + 1,
                entry = fight.Entry != null ? Dump.PathOf(fight.Entry.transform) : null,
                lockedByUs = fight.LockedByUs.Where(d => d != null).Select(d => Dump.PathOf(d.transform)).ToArray(),
                held = fight.Blocked.Where(c => c != null).Select(c => c.GetType().Name).ToArray(),
                doors = fight.Doors.Where(d => d != null).Select(d => $"{Dump.PathOf(d.transform)} {(d.locked ? "locked" : "unlocked")} {(d.open ? "open" : "closed")}").ToArray(),
            };
        }

        private static bool Allow(Fight fight, Component component)
        {
            if (fight.Released)
            {
                return true;
            }
            // Not started by a player walking in (a level script, the test bridge): as the game does.
            if (fight.Touched == 0)
            {
                return true;
            }
            if (AllLivingIn(fight))
            {
                fight.Released = true;
                if (fight.Pending)
                {
                    PendingFights.Remove(fight);
                    fight.Pending = false;
                }
                Started++;
                return true;
            }
            if (!fight.Blocked.Contains(component))
            {
                fight.Blocked.Add(component);
            }
            if (!fight.Pending)
            {
                Hold(fight);
            }
            return false;
        }

        /// <summary>The first player is in: shut and lock the way on, keep the way in open, and wait.</summary>
        private static void Hold(Fight fight)
        {
            fight.Pending = true;
            PendingFights.Add(fight);
            fight.FirstIn = Enumerable.Range(0, 2).FirstOrDefault(s => (fight.Touched & (1 << s)) != 0 && Alive(s));
            int outside = 1 - fight.FirstIn;
            fight.Entry = ChooseEntry(fight, fight.FirstIn, outside, out string why);
            foreach (Door door in fight.Doors)
            {
                if (door == null || door == fight.Entry || door.locked)
                {
                    continue;
                }
                door.Lock();
                fight.LockedByUs.Add(door);
            }
            Plugin.Log.LogInfo($"Arenas: {fight.Name}: player {fight.FirstIn + 1} is in, waiting for player {outside + 1}; " +
                $"way in {(fight.Entry != null ? fight.Entry.name : "none")} ({why}) stays open, locked {fight.LockedByUs.Count} other door(s)");
        }

        private static void Release(Fight fight, string why)
        {
            fight.Pending = false;
            fight.Released = true;
            PendingFights.Remove(fight);
            Started++;
            Plugin.Log.LogInfo($"Arenas: {fight.Name}: the fight starts ({why})");
            releasing = true;
            try
            {
                foreach (Component held in fight.Blocked.ToArray())
                {
                    if (held is ActivateArena arena && arena != null && !arena.activated)
                    {
                        arena.Activate();
                    }
                    else if (held is ObjectActivator activator && activator != null)
                    {
                        activator.Activate(false);
                    }
                }
            }
            finally
            {
                releasing = false;
            }
            fight.Blocked.Clear();
            // The game has locked the room's doors itself now; the ones locked early are its to unlock.
            fight.LockedByUs.Clear();
        }

        private static void Cancel(Fight fight, string why)
        {
            foreach (Door door in fight.LockedByUs)
            {
                if (door != null && door.locked)
                {
                    door.Unlock();
                }
            }
            fight.LockedByUs.Clear();
            fight.Blocked.Clear();
            fight.Pending = false;
            fight.Touched = 0;
            PendingFights.Remove(fight);
            Plugin.Log.LogInfo($"Arenas: {fight.Name}: no longer waiting ({why})");
        }

        /// <summary>
        /// The room's way in: the door of the room the first player last walked through (if recent), or the one
        /// nearest to the partner, who is coming that way.
        /// </summary>
        private static Door ChooseEntry(Fight fight, int inside, int outside, out string why)
        {
            Door[] doors = fight.Doors.Where(d => d != null).ToArray();
            if (doors.Length == 0)
            {
                why = "no doors";
                return null;
            }
            Door last = SplitRooms.LastDoor(inside, 60f);
            if (last != null && doors.Contains(last))
            {
                why = $"player {inside + 1} came through it";
                return last;
            }
            NewMovement partner = session.Rigs[outside]?.Movement;
            if (partner != null)
            {
                why = $"nearest to player {outside + 1}";
                return doors.OrderBy(d => (d.transform.position - partner.transform.position).sqrMagnitude).First();
            }
            why = "first";
            return doors[0];
        }

        private static bool AllLivingIn(Fight fight)
        {
            bool anyone = false;
            for (int slot = 0; slot < 2; slot++)
            {
                if (!Alive(slot))
                {
                    continue;
                }
                anyone = true;
                if ((fight.Touched & (1 << slot)) == 0)
                {
                    return false;
                }
            }
            return anyone;
        }

        private static bool Alive(int slot)
        {
            NewMovement nm = session?.Rigs[slot]?.Movement;
            return nm != null && !nm.dead && nm.gameObject.activeInHierarchy;
        }

        /// <summary>The fight on a trigger object, or null if it isn't one (looked at once per object).</summary>
        private static Fight Get(GameObject trigger)
        {
            int id = trigger.GetInstanceID();
            if (Fights.TryGetValue(id, out Fight fight))
            {
                return fight;
            }
            fight = Classify(trigger);
            Fights[id] = fight;
            return fight;
        }

        /// <summary>
        /// A fight trigger: a trigger box with an arena that locks doors, or an event trigger that locks doors (or
        /// starts an arena that does). Rooms that don't lock anyone in (open fields, waves in a hallway) aren't.
        /// </summary>
        private static Fight Classify(GameObject trigger)
        {
            Collider box = trigger.GetComponent<Collider>();
            if (box == null || !box.isTrigger)
            {
                return null;
            }
            Fight fight = new Fight { Trigger = trigger, Name = trigger.name };
            HashSet<Door> doors = new HashSet<Door>();
            foreach (ActivateArena arena in trigger.GetComponents<ActivateArena>())
            {
                if (arena.forEnemy)
                {
                    continue;
                }
                fight.Arenas.Add(arena);
                if (arena.doors != null)
                {
                    doors.UnionWith(arena.doors.Where(d => d != null));
                }
            }
            foreach (ObjectActivator activator in trigger.GetComponents<ObjectActivator>())
            {
                if (activator.forEnemies || activator.disableOnExit)
                {
                    continue;
                }
                fight.Activators.Add(activator);
                doors.UnionWith(DoorsLockedBy(activator));
            }
            if (doors.Count == 0)
            {
                return null;
            }
            fight.Doors = doors.ToArray();
            Transform parent = trigger.transform.parent;
            fight.Name = (parent != null && parent.parent != null ? parent.parent.name + "/" : "") + trigger.name;
            return fight;
        }

        /// <summary>The doors an event trigger locks when it fires, directly or through the arenas it starts.</summary>
        public static Door[] DoorsLockedBy(ObjectActivator activator)
        {
            HashSet<Door> doors = new HashSet<Door>();
            UltrakillEvent events = activator.events;
            if (events == null)
            {
                return new Door[0];
            }
            foreach (Object target in PersistentTargets(events.onActivate, "Lock"))
            {
                if (target is Door door)
                {
                    doors.Add(door);
                }
            }
            foreach (Object target in PersistentTargets(events.onActivate, "Activate"))
            {
                if (target is ActivateArena arena && !arena.forEnemy && arena.doors != null)
                {
                    doors.UnionWith(arena.doors.Where(d => d != null));
                }
            }
            foreach (GameObject go in events.toActivateObjects ?? new GameObject[0])
            {
                if (go == null)
                {
                    continue;
                }
                foreach (ActivateArena arena in go.GetComponentsInChildren<ActivateArena>(true))
                {
                    if (arena.activateOnEnable && !arena.forEnemy && arena.doors != null)
                    {
                        doors.UnionWith(arena.doors.Where(d => d != null));
                    }
                }
            }
            return doors.ToArray();
        }

        private static IEnumerable<Object> PersistentTargets(UnityEventBase e, string method)
        {
            if (e == null)
            {
                yield break;
            }
            for (int i = 0; i < e.GetPersistentEventCount(); i++)
            {
                if (e.GetPersistentMethodName(i) == method && e.GetPersistentTarget(i) != null)
                {
                    yield return e.GetPersistentTarget(i);
                }
            }
        }
    }
}
