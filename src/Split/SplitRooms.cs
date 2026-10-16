using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Rooms and doors with two players (PLAN.md 3.11). The game turns whole rooms off to save work: walking up to
    /// a door turns off the rooms listed on it (<c>Door.deactivatedRooms</c>), the ones the player can't see from
    /// the other side, and opening a door turns its listed rooms on (<c>Door.activatedRooms</c>). With two players
    /// apart, the other player could be in one of those rooms, or looking at it.
    /// Each player has their own view of these rooms: what the doors they walked through would have left on or off
    /// for them alone. A room goes off only when it's off in both players' views; a room a player hasn't met a door
    /// for yet counts as on for them. So nobody's part of the map vanishes because of where the other player went
    /// (the first version of this switched a room off once the other player was 15 m away from it, even when they
    /// could still see it, and on again when they came back: the user's "map disappearing").
    /// A player moved next to their partner (regroup, revive) takes the partner's view; a checkpoint restart starts
    /// both afresh. A door's trigger also remembers one "player inside" flag; it now stays set while either player
    /// is in it, so a door can't close on one player because the other walked out.
    /// </summary>
    internal static class SplitRooms
    {
        /// <summary>How close (outside its bounds) a player has to be for a room a level event kept on to count as "near".</summary>
        public const float Margin = 15f;

        private const float TickSeconds = 0.25f;

        // Each player's view of the rooms doors manage: room -> on or off, as their own doors left it. A room isn't
        // in a player's table until one of their doors decides it (it counts as on).
        private static readonly Dictionary<GameObject, bool>[] Views = { new Dictionary<GameObject, bool>(), new Dictionary<GameObject, bool>() };

        // Rooms a level event turned off while a player stood in them -> those players: turned off for good once
        // they've left.
        private static readonly Dictionary<GameObject, int> KeptOn = new Dictionary<GameObject, int>();
        private static readonly HashSet<GameObject> EventRooms = new HashSet<GameObject>();
        private static readonly Dictionary<GameObject, Bounds> RoomBounds = new Dictionary<GameObject, Bounds>();

        // Door trigger -> players inside it, as a bit mask.
        private static readonly Dictionary<DoorController, int> DoorUsers = new Dictionary<DoorController, int>();

        // The last door each player walked into, and when.
        private static readonly Door[] LastDoors = new Door[2];
        private static readonly float[] LastDoorTimes = new float[2];

        // Event trigger object -> when each player last walked into it.
        private static readonly Dictionary<int, float[]> ActivatorTouches = new Dictionary<int, float[]>();

        private static readonly AccessTools.FieldRef<DoorController, Door> ControllerDoor = AccessTools.FieldRefAccess<DoorController, Door>("dc");
        private static readonly AccessTools.FieldRef<DoorController, bool> ControllerOpen = AccessTools.FieldRefAccess<DoorController, bool>("open");

        /// <summary>The door trigger whose frame is running (it's the one that turns rooms off), or null.</summary>
        public static DoorController RunningController;

        /// <summary>The door being opened right now (opening one closes the others), or null.</summary>
        public static Door OpeningDoor;

        /// <summary>The event trigger whose events are running right now, or null.</summary>
        public static ObjectActivator RunningActivator;

        private static float nextTick;

        /// <summary>Rooms a door would have turned off that stayed on for the other player's view.</summary>
        public static int RoomsKept { get; private set; }

        /// <summary>Doors kept open because a player stood in them while another door opened.</summary>
        public static int DoorsKeptOpen { get; private set; }

        /// <summary>Rooms a level event would have turned off under a player's feet.</summary>
        public static int EventRoomsKept { get; private set; }

        public static void End()
        {
            Views[0].Clear();
            Views[1].Clear();
            KeptOn.Clear();
            RoomBounds.Clear();
            EventRooms.Clear();
            DoorUsers.Clear();
            ActivatorTouches.Clear();
            LastDoors[0] = LastDoors[1] = null;
            RunningController = null;
            OpeningDoor = null;
            RunningActivator = null;
            RoomsKept = 0;
            DoorsKeptOpen = 0;
            EventRoomsKept = 0;
        }

        /// <summary>A player was put next to their partner (regroup, revive, a fall): they see what the partner sees.</summary>
        public static void MovedNextTo(int slot, int partner)
        {
            if (slot < 0 || partner < 0 || slot == partner)
            {
                return;
            }
            Views[slot].Clear();
            foreach (KeyValuePair<GameObject, bool> pair in Views[partner])
            {
                Views[slot][pair.Key] = pair.Value;
            }
        }

        /// <summary>A checkpoint restart rebuilt the rooms around both players: both views start afresh.</summary>
        public static void RestartViews()
        {
            Views[0].Clear();
            Views[1].Clear();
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
                // The partner standing in the doorway keeps it open, so the game won't run the door's room switching
                // for this player: do it for them now.
                if (ControllerOpen(controller) && !door.locked && SplitSession.Current != null)
                {
                    PassedOpenDoor(door, slot, DoorUsers[controller]);
                }
            }
        }

        /// <summary>
        /// A player walked through a door that was already open: their view changes as it would have. Everyone in the
        /// doorway (<paramref name="inDoorway"/>) is at the door, so the rooms it turns off are behind them.
        /// </summary>
        private static void PassedOpenDoor(Door door, int slot, int inDoorway)
        {
            foreach (GameObject room in door.activatedRooms ?? new GameObject[0])
            {
                if (room != null)
                {
                    Views[slot][room] = true;
                }
            }
            foreach (GameObject room in door.deactivatedRooms ?? new GameObject[0])
            {
                if (room == null)
                {
                    continue;
                }
                Views[slot][room] = false;
                if (room.activeSelf && PlayersSeeing(room, inDoorway) == 0)
                {
                    StoreBounds(room);
                    room.SetActive(false);
                    Plugin.Log.LogInfo($"Rooms: turned {room.name} off (player {slot + 1} left it behind too)");
                }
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
        /// Door.Optimize: the players at the door (walking through it) see its listed rooms go off, as the game
        /// intends. A room actually goes off only if it's off in the other player's view too.
        /// </summary>
        public static void Optimize(Door door)
        {
            int atDoor = PlayersAtDoor(door);
            foreach (GameObject room in door.deactivatedRooms)
            {
                if (room == null)
                {
                    continue;
                }
                for (int slot = 0; slot < 2; slot++)
                {
                    if ((atDoor & (1 << slot)) != 0)
                    {
                        Views[slot][room] = false;
                    }
                }
                if (!room.activeSelf)
                {
                    continue;
                }
                int seeing = PlayersSeeing(room, atDoor);
                if (seeing == 0)
                {
                    StoreBounds(room);
                    room.SetActive(false);
                }
                else
                {
                    RoomsKept++;
                    Plugin.Log.LogInfo($"Rooms: kept {room.name} on (player {SlotsText(seeing)} hasn't left it behind)");
                }
            }
        }

        /// <summary>
        /// Door.Open turns its listed rooms on: on in the view of the players at the door, or of everyone when nobody
        /// is (an enemy or a level script opened it, and the game turns them on for whoever comes).
        /// </summary>
        public static void Opened(Door door)
        {
            int atDoor = RunningController != null && DoorUsers.TryGetValue(RunningController, out int mask) && mask != 0 ? mask : AllPlayers;
            foreach (GameObject room in door.activatedRooms)
            {
                if (room == null)
                {
                    continue;
                }
                for (int slot = 0; slot < 2; slot++)
                {
                    if ((atDoor & (1 << slot)) != 0)
                    {
                        Views[slot][room] = true;
                    }
                }
            }
        }

        /// <summary>
        /// The players for whom a room is on: their doors haven't turned it off, or they're inside it anyway (moved
        /// there some other way: a teleport the level made, a fall). The players walking through the door get the
        /// game's own result: a door's trigger sits on the edge of the rooms it turns off.
        /// </summary>
        private static int PlayersSeeing(GameObject room, int atDoor)
        {
            SplitSession session = SplitSession.Current;
            int mask = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session?.Rigs[slot]?.Movement;
                if (nm == null)
                {
                    continue;
                }
                if (!Views[slot].TryGetValue(room, out bool on) || on)
                {
                    mask |= 1 << slot;
                }
                else if ((atDoor & (1 << slot)) == 0 && Inside(room, nm.transform.position))
                {
                    Views[slot][room] = true;
                    mask |= 1 << slot;
                }
            }
            return mask;
        }

        private static bool Inside(GameObject room, Vector3 position)
        {
            if (!TryMeasure(room, out Bounds bounds))
            {
                return false;
            }
            bounds.Expand(2f);
            return bounds.Contains(position);
        }

        /// <summary>A few times a second: a room a level event left on under a player goes off once they've left it.</summary>
        public static void Tick()
        {
            if (Time.unscaledTime < nextTick || KeptOn.Count == 0)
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
                    EventRooms.Remove(room);
                    // The level event wanted it off for good; walking back doesn't bring it back.
                    Plugin.Log.LogInfo($"Rooms: turned {room.name} off for the level event (everyone left)");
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
                // Each player's view: the rooms their doors turned off.
                offFor = Views.Select(v => v.Where(p => p.Key != null && !p.Value).Select(p => p.Key.name).OrderBy(n => n).ToArray()).ToArray(),
                roomsKept = RoomsKept,
                keptOn = KeptOn.Where(p => p.Key != null).Select(p => Dump.PathOf(p.Key.transform)).ToArray(),
                eventRooms = EventRooms.Where(r => r != null).Select(r => Dump.PathOf(r.transform)).ToArray(),
                eventRoomsKept = EventRoomsKept,
                doorsKeptOpen = DoorsKeptOpen,
                lastDoors = LastDoors.Select((d, i) => d != null ? $"player {i + 1}: {d.name} {Time.time - LastDoorTimes[i]:F0} s ago" : null).ToArray(),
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
