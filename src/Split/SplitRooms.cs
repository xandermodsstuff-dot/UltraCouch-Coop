using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Rooms and doors with two players (PLAN.md 3.11). The game turns whole rooms off to save work: walking up to
    /// a door turns off the rooms listed on it (<c>Door.deactivatedRooms</c>), which by design are never the room the
    /// player is in. With two players apart, the other player can be standing in one of them, and their part of the
    /// map vanished. Here a room the game turns off stays on while a player who wasn't at the door is in or near it,
    /// and it's turned off once they've left. If such a player walks back to a room that was turned off while they
    /// were away from the door, it's turned back on, as walking back through its door would.
    /// A door's trigger also remembers one "player inside" flag; it now stays set while either player is in it, so a
    /// door can't close on one player because the other walked out.
    /// </summary>
    internal static class SplitRooms
    {
        /// <summary>How close (outside its bounds) a player has to be for a room to count as "near".</summary>
        public const float Margin = 15f;

        private const float TickSeconds = 0.25f;

        // Room -> players it's kept on (or watched) for, as a bit mask.
        private static readonly Dictionary<GameObject, int> KeptOn = new Dictionary<GameObject, int>();
        private static readonly Dictionary<GameObject, int> TurnedOff = new Dictionary<GameObject, int>();
        private static readonly Dictionary<GameObject, Bounds> RoomBounds = new Dictionary<GameObject, Bounds>();

        // Where a room was when it was turned off: a checkpoint moves its saved copy of a room 10 km away and keeps it
        // off, and that copy must never be turned back on.
        private static readonly Dictionary<GameObject, Vector3> OffPosition = new Dictionary<GameObject, Vector3>();

        // Rooms a level event turned off while a player stood in them: turned off for good once they've left.
        private static readonly HashSet<GameObject> EventRooms = new HashSet<GameObject>();

        // Door trigger -> players inside it, as a bit mask.
        private static readonly Dictionary<DoorController, int> DoorUsers = new Dictionary<DoorController, int>();

        // The last door each player walked into, and when.
        private static readonly Door[] LastDoors = new Door[2];
        private static readonly float[] LastDoorTimes = new float[2];

        // Event trigger object -> when each player last walked into it.
        private static readonly Dictionary<int, float[]> ActivatorTouches = new Dictionary<int, float[]>();

        private static readonly AccessTools.FieldRef<DoorController, Door> ControllerDoor = AccessTools.FieldRefAccess<DoorController, Door>("dc");

        /// <summary>The door trigger whose frame is running (it's the one that turns rooms off), or null.</summary>
        public static DoorController RunningController;

        /// <summary>The door being opened right now (opening one closes the others), or null.</summary>
        public static Door OpeningDoor;

        /// <summary>The event trigger whose events are running right now, or null.</summary>
        public static ObjectActivator RunningActivator;

        private static float nextTick;

        public static int KeptOnCount => KeptOn.Count;

        /// <summary>Doors kept open because a player stood in them while another door opened.</summary>
        public static int DoorsKeptOpen { get; private set; }

        /// <summary>Rooms a level event would have turned off under a player's feet.</summary>
        public static int EventRoomsKept { get; private set; }

        public static void End()
        {
            KeptOn.Clear();
            TurnedOff.Clear();
            RoomBounds.Clear();
            OffPosition.Clear();
            EventRooms.Clear();
            DoorUsers.Clear();
            ActivatorTouches.Clear();
            LastDoors[0] = LastDoors[1] = null;
            RunningController = null;
            OpeningDoor = null;
            RunningActivator = null;
            DoorsKeptOpen = 0;
            EventRoomsKept = 0;
        }

        /// <summary>A player walked into a door trigger.</summary>
        public static void EnteredDoor(DoorController controller, int slot)
        {
            DoorUsers.TryGetValue(controller, out int mask);
            DoorUsers[controller] = mask | (1 << slot);
            Door door = ControllerDoor(controller) ?? controller.GetComponentInParent<Door>();
            if (door == null && controller.transform.parent != null)
            {
                door = controller.transform.parent.GetComponentInChildren<Door>();
            }
            if (door != null)
            {
                LastDoors[slot] = door;
                LastDoorTimes[slot] = Time.time;
            }
        }

        /// <summary>The last door a player walked into, if it was within <paramref name="seconds"/>.</summary>
        public static Door LastDoor(int slot, float seconds)
        {
            return slot >= 0 && LastDoors[slot] != null && Time.time - LastDoorTimes[slot] <= seconds ? LastDoors[slot] : null;
        }

        /// <summary>
        /// Opening a door closes the other open doors (the game expects one player, who's walking through this
        /// one). A door with a player standing in it stays open.
        /// </summary>
        public static bool MayClose(Door door, bool force)
        {
            if (force || OpeningDoor == null || OpeningDoor == door || door.docons == null)
            {
                return true;
            }
            foreach (DoorController controller in door.docons)
            {
                if (controller != null && DoorUsers.TryGetValue(controller, out int mask) && mask != 0)
                {
                    DoorsKeptOpen++;
                    Plugin.Log.LogInfo($"Rooms: kept {door.name} open (a player is in it) while {OpeningDoor.name} opened");
                    return false;
                }
            }
            return true;
        }

        /// <summary>A player walked into an event trigger (remembered so its events know who's at it).</summary>
        public static void TouchedActivator(GameObject trigger, int slot)
        {
            int id = trigger.GetInstanceID();
            if (!ActivatorTouches.TryGetValue(id, out float[] times))
            {
                times = new[] { float.NegativeInfinity, float.NegativeInfinity };
                ActivatorTouches[id] = times;
            }
            times[slot] = Time.time;
        }

        /// <summary>
        /// A level event is about to turn objects off. An object with the floor of a player who isn't at the
        /// event's trigger under their feet is left on (they'd fall through the world), unless the same event turns
        /// on a replacement where they stand (a room swapped for its damaged version). It's turned off once they've
        /// left it. Returns the objects that may go off, or null to leave the list as it is.
        /// </summary>
        public static GameObject[] FilterEventRooms(GameObject[] toTurnOff, GameObject[] toTurnOn)
        {
            SplitSession session = SplitSession.Current;
            if (session == null || RunningActivator == null || toTurnOff == null || toTurnOff.Length == 0)
            {
                return null;
            }
            int protectedPlayers = 0;
            ActivatorTouches.TryGetValue(RunningActivator.gameObject.GetInstanceID(), out float[] touches);
            Collider box = RunningActivator.GetComponent<Collider>();
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session.Rigs[slot]?.Movement;
                if (nm == null || nm.dead || !nm.gameObject.activeInHierarchy)
                {
                    continue;
                }
                bool atTrigger = (touches != null && Time.time - touches[slot] < 15f)
                    || (box != null && box.enabled && box.bounds.Contains(nm.transform.position));
                if (!atTrigger)
                {
                    protectedPlayers |= 1 << slot;
                }
            }
            if (protectedPlayers == 0)
            {
                return null;
            }
            List<GameObject> keep = new List<GameObject>();
            foreach (GameObject room in toTurnOff)
            {
                if (room == null || !room.activeInHierarchy)
                {
                    continue;
                }
                int standing = 0;
                for (int slot = 0; slot < 2; slot++)
                {
                    if ((protectedPlayers & (1 << slot)) != 0 && StandsOn(session.Rigs[slot].Movement, room) && !Replaced(session.Rigs[slot].Movement, toTurnOn))
                    {
                        standing |= 1 << slot;
                    }
                }
                if (standing != 0)
                {
                    keep.Add(room);
                    StoreBounds(room);
                    KeptOn[room] = standing;
                    EventRooms.Add(room);
                    EventRoomsKept++;
                    Plugin.Log.LogInfo($"Rooms: a level event left {room.name} on (player {SlotsText(standing)} is standing in it)");
                }
            }
            if (keep.Count == 0)
            {
                return null;
            }
            return toTurnOff.Where(r => !keep.Contains(r)).ToArray();
        }

        /// <summary>The player's floor (what's right below them) is part of <paramref name="room"/>.</summary>
        private static bool StandsOn(NewMovement nm, GameObject room)
        {
            Vector3 from = nm.transform.position + Vector3.up * 0.5f;
            return Physics.Raycast(from, Vector3.down, out RaycastHit hit, 8f, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore)
                && hit.collider.transform.IsChildOf(room.transform);
        }

        /// <summary>A room the event turns on surrounds the player: it replaces the one going off.</summary>
        private static bool Replaced(NewMovement nm, GameObject[] toTurnOn)
        {
            if (toTurnOn == null)
            {
                return false;
            }
            foreach (GameObject room in toTurnOn)
            {
                if (room != null && !room.activeSelf && LocalBounds(room, out Bounds bounds))
                {
                    bounds.Expand(2f);
                    if (bounds.Contains(nm.transform.position))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Bounds of a switched-off object's meshes (switched-off renderers report none).</summary>
        private static bool LocalBounds(GameObject room, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (MeshFilter filter in room.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                {
                    continue;
                }
                Bounds local = filter.sharedMesh.bounds;
                Matrix4x4 matrix = filter.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 world = matrix.MultiplyPoint3x4(corner);
                    if (!any)
                    {
                        bounds = new Bounds(world, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        bounds.Encapsulate(world);
                    }
                }
            }
            return any;
        }

        /// <summary>A player walked out of a door trigger. True if another player is still inside it.</summary>
        public static bool LeftDoor(DoorController controller, int slot)
        {
            DoorUsers.TryGetValue(controller, out int mask);
            mask &= ~(1 << slot);
            DoorUsers[controller] = mask;
            return mask != 0;
        }

        public static void ClearDoor(DoorController controller)
        {
            DoorUsers.Remove(controller);
        }

        /// <summary>
        /// Door.Optimize: turns off the door's listed rooms, except those a player who isn't at the door is in or
        /// near. Players at the door are the ones walking through it; the rooms were chosen with them in mind.
        /// </summary>
        public static void Optimize(Door door)
        {
            int atDoor = PlayersAtDoor(door);
            int others = ~atDoor & AllPlayers;
            foreach (GameObject room in door.deactivatedRooms)
            {
                if (room == null || !room.activeSelf)
                {
                    continue;
                }
                if (others == 0)
                {
                    room.SetActive(false);
                    continue;
                }
                int near = PlayersNear(room, others);
                if (near != 0)
                {
                    KeptOn[room] = others;
                    TurnedOff.Remove(room);
                    Plugin.Log.LogInfo($"Rooms: kept {room.name} on (player {SlotsText(near)} is there)");
                }
                else
                {
                    StoreBounds(room);
                    room.SetActive(false);
                    TurnedOff[room] = others;
                    OffPosition[room] = room.transform.position;
                    KeptOn.Remove(room);
                }
            }
        }

        /// <summary>Door.Open turns its rooms on: the game wants them on, so they're no longer this class's to manage.</summary>
        public static void Opened(Door door)
        {
            foreach (GameObject room in door.activatedRooms)
            {
                if (room != null)
                {
                    KeptOn.Remove(room);
                    TurnedOff.Remove(room);
                }
            }
        }

        /// <summary>A few times a second: turn kept rooms off once their players left, and back on when they return.</summary>
        public static void Tick()
        {
            if (Time.unscaledTime < nextTick || (KeptOn.Count == 0 && TurnedOff.Count == 0))
            {
                return;
            }
            nextTick = Time.unscaledTime + TickSeconds;
            foreach (KeyValuePair<GameObject, int> pair in KeptOn.ToArray())
            {
                GameObject room = pair.Key;
                if (room == null || !room.activeSelf)
                {
                    KeptOn.Remove(room);
                    EventRooms.Remove(room);
                }
                else if (PlayersNear(room, pair.Value) == 0)
                {
                    StoreBounds(room);
                    room.SetActive(false);
                    KeptOn.Remove(room);
                    if (EventRooms.Remove(room))
                    {
                        // A level event wanted it off for good; walking back doesn't bring it back.
                        Plugin.Log.LogInfo($"Rooms: turned {room.name} off for the level event (everyone left)");
                        continue;
                    }
                    TurnedOff[room] = pair.Value;
                    OffPosition[room] = room.transform.position;
                    Plugin.Log.LogInfo($"Rooms: turned {room.name} off (everyone left)");
                }
            }
            foreach (KeyValuePair<GameObject, int> pair in TurnedOff.ToArray())
            {
                GameObject room = pair.Key;
                if (room == null || room.activeSelf || (OffPosition.TryGetValue(room, out Vector3 was) && (room.transform.position - was).sqrMagnitude > 1f))
                {
                    // Gone, the game turned it back on itself, or a checkpoint moved it away as its saved copy.
                    TurnedOff.Remove(room);
                    OffPosition.Remove(room);
                }
                else
                {
                    int near = PlayersNear(room, pair.Value);
                    if (near != 0)
                    {
                        room.SetActive(true);
                        TurnedOff.Remove(room);
                        KeptOn[room] = pair.Value;
                        Plugin.Log.LogInfo($"Rooms: turned {room.name} back on (player {SlotsText(near)} came back)");
                    }
                }
            }
        }

        /// <summary>A room's bounds: measured now if it's on, else as remembered when it was turned off.</summary>
        public static Bounds? BoundsOf(GameObject room)
        {
            return TryMeasure(room, out Bounds bounds) || RoomBounds.TryGetValue(room, out bounds) ? bounds : (Bounds?)null;
        }

        /// <summary>For the test bridge: what this class is doing with each room it manages.</summary>
        public static object Describe()
        {
            return new
            {
                keptOn = KeptOn.Where(p => p.Key != null).Select(p => Dump.PathOf(p.Key.transform)).ToArray(),
                eventRooms = EventRooms.Where(r => r != null).Select(r => Dump.PathOf(r.transform)).ToArray(),
                eventRoomsKept = EventRoomsKept,
                doorsKeptOpen = DoorsKeptOpen,
                lastDoors = LastDoors.Select((d, i) => d != null ? $"player {i + 1}: {d.name} {Time.time - LastDoorTimes[i]:F0} s ago" : null).ToArray(),
                turnedOff = TurnedOff.Where(p => p.Key != null).Select(p => Dump.PathOf(p.Key.transform)).ToArray(),
                doorUsers = DoorUsers.Where(p => p.Key != null && p.Value != 0).Select(p => Dump.PathOf(p.Key.transform) + ": " + SlotsText(p.Value)).ToArray(),
            };
        }

        private static int AllPlayers => (1 << PlayerContext.P1) | (1 << PlayerContext.P2);

        /// <summary>Players inside the door trigger that's turning rooms off (or, if unknown, within 10 m of the door).</summary>
        private static int PlayersAtDoor(Door door)
        {
            if (RunningController != null && DoorUsers.TryGetValue(RunningController, out int mask) && mask != 0)
            {
                return mask;
            }
            int near = 0;
            SplitSession session = SplitSession.Current;
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session?.Rigs[slot]?.Movement;
                if (nm != null && Vector3.Distance(nm.transform.position, door.transform.position) < 10f)
                {
                    near |= 1 << slot;
                }
            }
            return near != 0 ? near : AllPlayers;
        }

        /// <summary>Which of <paramref name="mask"/>'s players are inside the room's bounds, or within <see cref="Margin"/> of them.</summary>
        private static int PlayersNear(GameObject room, int mask)
        {
            SplitSession session = SplitSession.Current;
            if (session == null || !RoomBounds.TryGetValue(room, out Bounds bounds) && !TryMeasure(room, out bounds))
            {
                return 0;
            }
            bounds.Expand(Margin * 2f);
            int near = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session.Rigs[slot]?.Movement;
                if ((mask & (1 << slot)) != 0 && nm != null && bounds.Contains(nm.transform.position))
                {
                    near |= 1 << slot;
                }
            }
            return near;
        }

        /// <summary>A room's bounds can only be measured while it's on, so they're remembered before it's turned off.</summary>
        private static void StoreBounds(GameObject room)
        {
            if (!RoomBounds.ContainsKey(room) && TryMeasure(room, out Bounds bounds))
            {
                RoomBounds[room] = bounds;
            }
        }

        private static bool TryMeasure(GameObject room, out Bounds bounds)
        {
            bounds = default;
            if (!room.activeInHierarchy)
            {
                return false;
            }
            bool any = false;
            // The room's own geometry (not effects or enemies, which move and stretch the box).
            foreach (MeshRenderer renderer in room.GetComponentsInChildren<MeshRenderer>())
            {
                if (!any)
                {
                    bounds = renderer.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }
            foreach (Collider collider in room.GetComponentsInChildren<Collider>())
            {
                if (collider.isTrigger)
                {
                    continue;
                }
                if (!any)
                {
                    bounds = collider.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(collider.bounds);
                }
            }
            if (any)
            {
                RoomBounds[room] = bounds;
            }
            return any;
        }

        private static string SlotsText(int mask)
        {
            return string.Join(" and ", Enumerable.Range(0, 2).Where(s => (mask & (1 << s)) != 0).Select(s => (s + 1).ToString()));
        }
    }
}
