using System.Collections.Generic;
using System.Linq;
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

        // Door trigger -> players inside it, as a bit mask.
        private static readonly Dictionary<DoorController, int> DoorUsers = new Dictionary<DoorController, int>();

        /// <summary>The door trigger whose frame is running (it's the one that turns rooms off), or null.</summary>
        public static DoorController RunningController;

        private static float nextTick;

        public static int KeptOnCount => KeptOn.Count;

        public static void End()
        {
            KeptOn.Clear();
            TurnedOff.Clear();
            RoomBounds.Clear();
            DoorUsers.Clear();
            RunningController = null;
        }

        /// <summary>A player walked into a door trigger.</summary>
        public static void EnteredDoor(DoorController controller, int slot)
        {
            DoorUsers.TryGetValue(controller, out int mask);
            DoorUsers[controller] = mask | (1 << slot);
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
                }
                else if (PlayersNear(room, pair.Value) == 0)
                {
                    StoreBounds(room);
                    room.SetActive(false);
                    KeptOn.Remove(room);
                    TurnedOff[room] = pair.Value;
                    Plugin.Log.LogInfo($"Rooms: turned {room.name} off (everyone left)");
                }
            }
            foreach (KeyValuePair<GameObject, int> pair in TurnedOff.ToArray())
            {
                GameObject room = pair.Key;
                if (room == null || room.activeSelf)
                {
                    // Gone, or the game turned it back on itself.
                    TurnedOff.Remove(room);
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
