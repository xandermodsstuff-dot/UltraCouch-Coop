using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Rooms with two players (PLAN.md 3.11). The game turns whole rooms off to save work, assuming one player who
    /// can't see them any more: walking up to a door turns off the rooms listed on it (<c>Door.deactivatedRooms</c>)
    /// and opening it turns its listed rooms on (<c>Door.activatedRooms</c>); invisible event triggers do the same
    /// (<c>ObjectActivator</c>: "turn these off", "turn these on"), and most levels use them more than doors.
    /// With two players apart, the other player could be in one of those rooms, or looking at it.
    /// Each player has their own view of the rooms: what the doors and event triggers they walked through would have
    /// left on or off for them alone. A room goes off only when it's off in every living player's view and nobody is
    /// inside it; a room a player hasn't met a door or trigger for counts as on for them. A room kept on that way
    /// ("pending") is checked a few times a second and goes off once nobody can see it any more (the other player
    /// walked through a door or trigger that turns it off, or was moved next to their partner).
    /// History: the first version switched a room off once the other player was 15 m away from it, even when they
    /// could still see it; the second gave doors per-player views but left level events with "only the floor under
    /// the other player stays" (the user's "parts of the level still disappear for one player", 2026-10-16).
    /// A door's trigger also remembers one "player inside" flag; it now stays set while either player is in it, so a
    /// door can't close on one player because the other walked out.
    /// </summary>
    internal static class SplitRooms
    {
        /// <summary>How close (outside its bounds) a player has to be for something kept on without a known trigger to count as "near".</summary>
        public const float Margin = 15f;

        /// <summary>How close (outside its bounds) counts as "inside" a room.</summary>
        private const float InsideMargin = 2f;

        private const float TickSeconds = 0.25f;

        /// <summary>How long a player who touched an event trigger counts as "at" it.</summary>
        private const float TouchSeconds = 15f;

        /// <summary>
        /// Level rooms are named "&lt;number&gt; - &lt;name&gt;" ("1 - First Room", "B1-C Lava Staircase", "R1 - Courtyard",
        /// "4-2 Connector", "S - Secret Fight", "8B Contents").
        /// </summary>
        private static readonly Regex RoomName = new Regex(@"^(?:[A-Z]{0,3}\d+[A-Za-z]{0,3}(?:-[A-Z0-9]+)?|[A-Z]{1,2}) +(?:- *)?[A-Za-z]", RegexOptions.Compiled);

        /// <summary>Something the game wanted off that is kept on because a player can still see it.</summary>
        private sealed class PendingRoom
        {
            public string Why;

            /// <summary>Not a room: the floor under these players (it goes once they've left it).</summary>
            public int FloorPlayers;

            /// <summary>How far outside its bounds still counts as "inside".</summary>
            public float Margin = InsideMargin;

            /// <summary>Trigger boxes of the events that turned it off: walking through one counts even if it's gone.</summary>
            public readonly List<Bounds> Triggers = new List<Bounds>();
        }

        // Each player's view of the rooms: room -> on or off, as their own doors and event triggers left it. A room
        // isn't in a player's table until one of their doors or triggers decides it (it counts as on).
        private static readonly Dictionary<GameObject, bool>[] Views = { new Dictionary<GameObject, bool>(), new Dictionary<GameObject, bool>() };

        private static readonly Dictionary<GameObject, PendingRoom> Pending = new Dictionary<GameObject, PendingRoom>();
        private static readonly Dictionary<GameObject, Bounds> RoomBounds = new Dictionary<GameObject, Bounds>();
        private static readonly Dictionary<GameObject, bool> RoomChecks = new Dictionary<GameObject, bool>();
        private static HashSet<GameObject> doorRooms;

        // Door trigger -> players inside it, as a bit mask.
        private static readonly Dictionary<DoorController, int> DoorUsers = new Dictionary<DoorController, int>();

        // The last door each player walked into, and when.
        private static readonly Door[] LastDoors = new Door[2];
        private static readonly float[] LastDoorTimes = new float[2];

        // Event trigger object -> when each player last walked into it.
        private static readonly Dictionary<int, float[]> ActivatorTouches = new Dictionary<int, float[]>();

        // One-time event triggers whose events each player has had (fired for them, or walked through after it fired).
        private static readonly HashSet<int>[] ActivatorsPassed = { new HashSet<int>(), new HashSet<int>() };

        // Watching for rooms that vanish some other way: the room each player stands in, and where it was.
        private static readonly GameObject[] Floors = new GameObject[2];
        private static readonly Vector3[] FloorPositions = new Vector3[2];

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

        /// <summary>Rooms (and floors) a level event would have turned off that stayed on for another player.</summary>
        public static int EventRoomsKept { get; private set; }

        /// <summary>Rooms kept on that went off later, once nobody could see them.</summary>
        public static int RoomsTurnedOffLater { get; private set; }

        /// <summary>Rooms turned on for a player walking through a door or one-time trigger their partner had already set off.</summary>
        public static int RoomsTurnedOnPassing { get; private set; }

        /// <summary>Rooms that went off under a player by something other than these rules (logged as warnings).</summary>
        public static int RoomsLostUnderPlayer { get; private set; }

        public static void End()
        {
            Views[0].Clear();
            Views[1].Clear();
            Pending.Clear();
            RoomBounds.Clear();
            RoomChecks.Clear();
            doorRooms = null;
            DoorUsers.Clear();
            ActivatorTouches.Clear();
            ActivatorsPassed[0].Clear();
            ActivatorsPassed[1].Clear();
            LastDoors[0] = LastDoors[1] = null;
            Floors[0] = Floors[1] = null;
            RunningController = null;
            OpeningDoor = null;
            RunningActivator = null;
            RoomsKept = 0;
            DoorsKeptOpen = 0;
            EventRoomsKept = 0;
            RoomsTurnedOffLater = 0;
            RoomsTurnedOnPassing = 0;
            RoomsLostUnderPlayer = 0;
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
            ActivatorsPassed[slot].UnionWith(ActivatorsPassed[partner]);
            Floors[slot] = null;
            // And the partner's fog: they're in the same place now.
            SplitFog.MovedNextTo(slot, partner);
        }

        /// <summary>A checkpoint restart rebuilt the rooms around both players: both views start afresh.</summary>
        public static void RestartViews()
        {
            Views[0].Clear();
            Views[1].Clear();
            Pending.Clear();
            Floors[0] = Floors[1] = null;
            SplitFog.Restart();
        }

        /// <summary>
        /// Whether an object is a level room (big level geometry the game turns on and off to save work), as opposed
        /// to a gameplay object (a blocker, a wall a fight breaks, a boss intro's props, enemies, lights) whose
        /// switching the game relies on. Rooms: what doors list; level geometry named like a room ("1 - First Room",
        /// "Interiors", "Walkway Arena"); and other big pieces of geometry. Levels keep gameplay objects under
        /// "&lt;n&gt; Stuff" and geometry under "&lt;n&gt; Nonstuff": nothing under a "Stuff" is a room.
        /// </summary>
        public static bool IsRoom(GameObject go)
        {
            if (go == null)
            {
                return false;
            }
            if (RoomChecks.TryGetValue(go, out bool known))
            {
                return known;
            }
            bool room = DoorRooms().Contains(go);
            if (!room && go.GetComponent<Door>() == null && go.GetComponent<DoorController>() == null && !UnderStuff(go.transform))
            {
                string name = go.name.Replace("(Clone)", "").Trim();
                int meshes = go.GetComponentsInChildren<MeshFilter>(true).Length;
                room = RoomName.IsMatch(name)
                    || (meshes >= 3 && RoomWord.IsMatch(name))
                    || (meshes >= 20 && (meshes >= 100 || go.GetComponentInChildren<Door>(true) == null)
                        && LocalBounds(go, out Bounds bounds) && Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z) >= 20f);
            }
            RoomChecks[go] = room;
            return room;
        }

        /// <summary>Names of level areas that don't follow the numbering ("Interiors", "Walkway Arena", "Intro D - Third Cave").</summary>
        private static readonly Regex RoomWord = new Regex(
            @"\b(?i:exterior|interior|outdoor|indoor|room|hall|arena|section|cave|tunnel|corridor|courtyard|district)|(?<=[a-z])(?:Exterior|Interior|Outdoor|Indoor|Room|Hall|Arena|Section|Cave|Tunnel|Corridor|Courtyard|District)",
            RegexOptions.Compiled);

        /// <summary>The object is, or is inside, a level's gameplay container ("3 Stuff", "Boss Stuff", "InteriorStuff").</summary>
        private static bool UnderStuff(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                string name = t.name.Replace("(Clone)", "").Trim();
                if (name.EndsWith("Stuff", System.StringComparison.OrdinalIgnoreCase) && !name.EndsWith("Nonstuff", System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Every room a door lists (the level's own idea of a room).</summary>
        private static HashSet<GameObject> DoorRooms()
        {
            if (doorRooms == null)
            {
                doorRooms = new HashSet<GameObject>();
                foreach (Door door in Object.FindObjectsOfType<Door>(true))
                {
                    doorRooms.UnionWith((door.activatedRooms ?? new GameObject[0]).Where(r => r != null));
                    doorRooms.UnionWith((door.deactivatedRooms ?? new GameObject[0]).Where(r => r != null));
                }
            }
            return doorRooms;
        }

        /// <summary>A checkpoint's saved copy of a room (moved 10 km away, switched off): never turned back on here.</summary>
        private static bool IsCheckpointCopy(GameObject room)
        {
            return Object.FindObjectsOfType<CheckPoint>(true).Any(c => c.defaultRooms != null && c.defaultRooms.Contains(room));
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
                    PassedOpenDoor(door, slot, UsersOf(controller) | (1 << slot));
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
                if (room == null)
                {
                    continue;
                }
                Views[slot][room] = true;
                Pending.Remove(room);
                // Opening the door would have turned it on (it may have gone off since the door opened).
                if (!room.activeSelf && !IsCheckpointCopy(room))
                {
                    room.SetActive(true);
                    RoomsTurnedOnPassing++;
                    Plugin.Log.LogInfo($"Rooms: turned {room.name} on for player {slot + 1} (they walked through {door.name}, which was already open)");
                }
            }
            foreach (GameObject room in door.deactivatedRooms ?? new GameObject[0])
            {
                if (room == null)
                {
                    continue;
                }
                Views[slot][room] = false;
                if (!room.activeSelf)
                {
                    continue;
                }
                if (PlayersSeeing(room, inDoorway, true) == 0)
                {
                    TurnOff(room, $"player {slot + 1} left it behind too");
                }
                else
                {
                    Keep(room, "door", InsideMargin);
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
                if (controller != null && UsersOf(controller) != 0)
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

        private static void ForgetTouch(GameObject trigger, int slot)
        {
            if (ActivatorTouches.TryGetValue(trigger.GetInstanceID(), out float[] times))
            {
                times[slot] = float.NegativeInfinity;
            }
        }

        /// <summary>
        /// After a player walked into an event trigger: if it didn't fire for them (it's one-time and already fired,
        /// or their partner is still inside it), they get its rooms as if it had: in single-player it fires for
        /// whoever reaches it. Rooms it turns on come on for them (their partner may have left them behind and let
        /// them go off); rooms it turns off go off once nobody else can see them.
        /// </summary>
        public static void AfterTouchedActivator(ObjectActivator activator, int slot)
        {
            if (!activator.activated || activator.IsInvoking("Activate") || activator.events == null || SplitSession.Current == null)
            {
                return;
            }
            if (activator.oneTime && !ActivatorsPassed[slot].Add(activator.GetInstanceID()))
            {
                return;
            }
            // This touch is used up: it mustn't make them "at" the trigger the next time it fires for their partner.
            ForgetTouch(activator.gameObject, slot);
            foreach (GameObject room in activator.events.toActivateObjects ?? new GameObject[0])
            {
                if (!IsRoom(room))
                {
                    continue;
                }
                Views[slot][room] = true;
                Pending.Remove(room);
                if (!room.activeSelf && !IsCheckpointCopy(room))
                {
                    room.SetActive(true);
                    RoomsTurnedOnPassing++;
                    Plugin.Log.LogInfo($"Rooms: turned {room.name} on for player {slot + 1} (they walked through {activator.name}, which had already gone off for their partner)");
                }
            }
            foreach (GameObject room in activator.events.toDisActivateObjects ?? new GameObject[0])
            {
                if (!IsRoom(room))
                {
                    continue;
                }
                Views[slot][room] = false;
                if (room.activeInHierarchy)
                {
                    Keep(room, "level event", InsideMargin).Triggers.Add(BoxOf(activator));
                }
            }
        }

        /// <summary>
        /// A level event is about to turn objects off (<paramref name="ev"/>'s "turn these off"). Rooms go off in the
        /// view of the players at its trigger; a room another player can still see (their view has it on, or they're
        /// in it) stays on until they can't. Other objects go off, except the floor under a player who isn't at the
        /// trigger (they'd fall through the world). A room swapped for another version of it (a damaged room, an
        /// alternative) goes for everyone. Returns the objects that may go off now, or null to leave the list as it is.
        /// </summary>
        public static GameObject[] FilterEventRooms(UltrakillEvent ev)
        {
            SplitSession session = SplitSession.Current;
            if (session == null)
            {
                return null;
            }
            int atTrigger = 0;
            if (RunningActivator != null)
            {
                atTrigger = PlayersAtActivator(RunningActivator);
            }
            else if (PlayerContext.Actor == PlayerContext.ActorKind.Player)
            {
                // A player's own action (breaking something) set it off: they're "at" it.
                atTrigger = 1 << PlayerContext.Current;
            }
            // An event nobody walked into (a script, a fight ending) is for everyone, except a player still in or near
            // the room, who keeps it until they've left (and their view doesn't take it back).
            bool known = atTrigger != 0;
            int decided = known ? atTrigger : AllPlayers;
            int exempt = known ? atTrigger : 0;
            foreach (GameObject on in ev.toActivateObjects ?? new GameObject[0])
            {
                if (IsRoom(on))
                {
                    SetViews(on, decided, true);
                    Pending.Remove(on);
                }
            }
            GameObject[] toTurnOff = ev.toDisActivateObjects;
            if (toTurnOff == null || toTurnOff.Length == 0)
            {
                return null;
            }
            List<GameObject> keep = new List<GameObject>();
            foreach (GameObject target in toTurnOff)
            {
                if (target == null || !target.activeInHierarchy)
                {
                    continue;
                }
                if (IsRoom(target))
                {
                    SetViews(target, decided, false);
                    if (Swapped(target, ev.toActivateObjects))
                    {
                        SetViews(target, AllPlayers, false);
                        continue;
                    }
                    int seeing = known ? PlayersSeeing(target, exempt, true) : Seeing(target, Margin);
                    if (seeing != 0)
                    {
                        keep.Add(target);
                        PendingRoom pending = Keep(target, "level event", known ? InsideMargin : Margin);
                        if (RunningActivator != null)
                        {
                            pending.Triggers.Add(BoxOf(RunningActivator));
                        }
                        EventRoomsKept++;
                        Plugin.Log.LogInfo($"Rooms: a level event left {target.name} on (player {SlotsText(seeing)} can still see it)");
                    }
                    continue;
                }
                if (RunningActivator == null)
                {
                    // Not a trigger the players walk through (a breakable floor, a script): the game's own result.
                    continue;
                }
                int standing = 0;
                for (int slot = 0; slot < 2; slot++)
                {
                    NewMovement nm = session.Rigs[slot]?.Movement;
                    if ((exempt & (1 << slot)) == 0 && Living(nm) && StandsOn(nm, target) && !Swapped(target, ev.toActivateObjects))
                    {
                        standing |= 1 << slot;
                    }
                }
                if (standing != 0)
                {
                    keep.Add(target);
                    PendingRoom pending = Keep(target, "floor", Margin);
                    pending.FloorPlayers |= standing;
                    EventRoomsKept++;
                    Plugin.Log.LogInfo($"Rooms: a level event left {target.name} on (player {SlotsText(standing)} is standing on it)");
                }
            }
            if (keep.Count == 0)
            {
                return null;
            }
            return toTurnOff.Where(r => !keep.Contains(r)).ToArray();
        }

        /// <summary>A level event was undone (an event trigger's "turn back"): what it turns back on is the game's again.</summary>
        public static void EventReverted(UltrakillEvent ev)
        {
            foreach (GameObject on in ev.toDisActivateObjects ?? new GameObject[0])
            {
                if (IsRoom(on))
                {
                    Pending.Remove(on);
                    SetViews(on, AllPlayers, true);
                }
            }
            foreach (GameObject off in ev.toActivateObjects ?? new GameObject[0])
            {
                if (off != null)
                {
                    Pending.Remove(off);
                }
            }
        }

        /// <summary>Players inside an event trigger's box, or who walked into it in the last few seconds.</summary>
        private static int PlayersAtActivator(ObjectActivator activator)
        {
            // One firing can run several events (its own and those it calls): they all get the same answer.
            if (activator == lastAtActivator && Time.frameCount == lastAtFrame)
            {
                return lastAtMask;
            }
            lastAtActivator = activator;
            lastAtFrame = Time.frameCount;
            lastAtMask = FindPlayersAtActivator(activator);
            return lastAtMask;
        }

        private static ObjectActivator lastAtActivator;
        private static int lastAtFrame = -1;
        private static int lastAtMask;

        private static int FindPlayersAtActivator(ObjectActivator activator)
        {
            SplitSession session = SplitSession.Current;
            ActivatorTouches.TryGetValue(activator.gameObject.GetInstanceID(), out float[] touches);
            Collider box = activator.GetComponent<Collider>();
            int mask = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session?.Rigs[slot]?.Movement;
                if (nm == null)
                {
                    continue;
                }
                if ((touches != null && Time.time - touches[slot] < TouchSeconds) || (box != null && box.enabled && box.bounds.Contains(nm.transform.position)))
                {
                    mask |= 1 << slot;
                    // Each walk into a trigger counts for one firing (a later one, for their partner, isn't theirs).
                    if (touches != null)
                    {
                        touches[slot] = float.NegativeInfinity;
                    }
                    if (activator.oneTime)
                    {
                        // They've had this trigger's events: walking through it again gives them nothing more.
                        ActivatorsPassed[slot].Add(activator.GetInstanceID());
                    }
                }
            }
            return mask;
        }

        private static Bounds BoxOf(ObjectActivator activator)
        {
            Collider box = activator.GetComponent<Collider>();
            return box != null ? box.bounds : new Bounds(activator.transform.position, Vector3.zero);
        }

        private static void SetViews(GameObject room, int players, bool on)
        {
            for (int slot = 0; slot < 2; slot++)
            {
                if ((players & (1 << slot)) != 0)
                {
                    Views[slot][room] = on;
                }
            }
        }

        /// <summary>
        /// The event turns on another version of the room going off (a damaged room, an alternative layout): a swap
        /// goes ahead for everyone, or both versions would show.
        /// </summary>
        private static bool Swapped(GameObject room, GameObject[] toTurnOn)
        {
            if (toTurnOn == null || toTurnOn.Length == 0)
            {
                return false;
            }
            Bounds? measured = BoundsOf(room);
            string name = room.name.Replace("(Clone)", "").Trim();
            foreach (GameObject other in toTurnOn)
            {
                if (other == null || other == room)
                {
                    continue;
                }
                string otherName = other.name.Replace("(Clone)", "").Trim();
                if (name.Length >= 4 && otherName.Length >= 4
                    && (otherName.IndexOf(name, System.StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf(otherName, System.StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }
                if (!measured.HasValue || !LocalBounds(other, out Bounds bounds))
                {
                    continue;
                }
                float shared = Volume(Intersection(measured.Value, bounds));
                float larger = Mathf.Max(Volume(measured.Value), Volume(bounds));
                float smaller = Mathf.Min(Volume(measured.Value), Volume(bounds));
                if (shared >= 0.4f * larger || (room.transform.parent != null && room.transform.parent == other.transform.parent && shared >= 0.5f * smaller))
                {
                    return true;
                }
            }
            return false;
        }

        private static Bounds Intersection(Bounds a, Bounds b)
        {
            Vector3 min = Vector3.Max(a.min, b.min);
            Vector3 max = Vector3.Min(a.max, b.max);
            if (min.x >= max.x || min.y >= max.y || min.z >= max.z)
            {
                return new Bounds(min, Vector3.zero);
            }
            Bounds result = default;
            result.SetMinMax(min, max);
            return result;
        }

        // Flat boxes still get some volume, so a floor and a slab can be compared; no overlap is no volume.
        private static float Volume(Bounds b)
        {
            return b.size == Vector3.zero ? 0f : (b.size.x + 1f) * (b.size.y + 1f) * (b.size.z + 1f);
        }

        /// <summary>The player's floor (what's right below them) is part of <paramref name="room"/>.</summary>
        private static bool StandsOn(NewMovement nm, GameObject room)
        {
            Vector3 from = nm.transform.position + Vector3.up * 0.5f;
            return Physics.Raycast(from, Vector3.down, out RaycastHit hit, 8f, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore)
                && hit.collider.transform.IsChildOf(room.transform);
        }

        /// <summary>Bounds of a switched-off object's meshes (switched-off renderers report none).</summary>
        internal static bool LocalBounds(GameObject room, out Bounds bounds)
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
            return UsersOf(controller) != 0;
        }

        public static void ClearDoor(DoorController controller)
        {
            DoorUsers.Remove(controller);
        }

        /// <summary>
        /// Door.Optimize: the players at the door (walking through it) see its listed rooms go off, as the game
        /// intends. A room actually goes off only if nobody else can see it.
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
                SetViews(room, atDoor, false);
                if (!room.activeSelf)
                {
                    continue;
                }
                int seeing = PlayersSeeing(room, atDoor, true);
                if (seeing == 0)
                {
                    StoreBounds(room);
                    room.SetActive(false);
                    Pending.Remove(room);
                }
                else
                {
                    RoomsKept++;
                    Keep(room, "door", InsideMargin);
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
            int atDoor = RunningController != null ? UsersOf(RunningController) : 0;
            if (atDoor == 0)
            {
                atDoor = AllPlayers;
            }
            foreach (GameObject room in door.activatedRooms)
            {
                if (room == null)
                {
                    continue;
                }
                SetViews(room, atDoor, true);
                Pending.Remove(room);
            }
        }

        /// <summary>
        /// The living players for whom a room is on: their doors and triggers haven't turned it off, or they're
        /// inside it anyway (moved there some other way: a teleport the level made, a fall; with
        /// <paramref name="takeBack"/> their view takes it back). The players at the door or trigger
        /// (<paramref name="exempt"/>) get the game's own result: a trigger sits on the edge of the rooms it turns off.
        /// </summary>
        private static int PlayersSeeing(GameObject room, int exempt, bool takeBack)
        {
            SplitSession session = SplitSession.Current;
            int mask = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session?.Rigs[slot]?.Movement;
                if (!Living(nm))
                {
                    continue;
                }
                if (!Views[slot].TryGetValue(room, out bool on) || on)
                {
                    mask |= 1 << slot;
                }
                else if ((exempt & (1 << slot)) == 0 && Inside(room, nm.transform.position, InsideMargin))
                {
                    if (takeBack)
                    {
                        Views[slot][room] = true;
                    }
                    mask |= 1 << slot;
                }
            }
            return mask;
        }

        /// <summary>The living players who see a room now: their view has it on, or they're in or near it. Nothing changes.</summary>
        private static int Seeing(GameObject room, float margin)
        {
            SplitSession session = SplitSession.Current;
            int mask = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session?.Rigs[slot]?.Movement;
                if (Living(nm) && ((!Views[slot].TryGetValue(room, out bool on) || on) || Inside(room, nm.transform.position, margin)))
                {
                    mask |= 1 << slot;
                }
            }
            return mask;
        }

        private static bool Living(NewMovement nm)
        {
            return nm != null && !nm.dead && nm.gameObject.activeInHierarchy;
        }

        private static bool Inside(GameObject room, Vector3 position, float margin)
        {
            // Rooms don't move: measured once (measuring walks every renderer in the room).
            if (!RoomBounds.TryGetValue(room, out Bounds bounds) && !TryMeasure(room, out bounds))
            {
                return false;
            }
            bounds.Expand(margin * 2f);
            return bounds.Contains(position);
        }

        private static PendingRoom Keep(GameObject room, string why, float margin)
        {
            StoreBounds(room);
            if (!Pending.TryGetValue(room, out PendingRoom pending))
            {
                pending = new PendingRoom { Why = why, Margin = margin };
                Pending[room] = pending;
            }
            pending.Margin = Mathf.Max(pending.Margin, margin);
            return pending;
        }

        private static void TurnOff(GameObject room, string why)
        {
            StoreBounds(room);
            room.SetActive(false);
            Pending.Remove(room);
            Plugin.Log.LogInfo($"Rooms: turned {room.name} off ({why})");
        }

        /// <summary>
        /// A few times a second: rooms kept on go off once nobody can see them (walking through a trigger that's gone
        /// counts too), floors kept on go off once their players have left them; and a check that no room vanished
        /// from under a player some other way.
        /// </summary>
        public static void Tick()
        {
            if (Time.unscaledTime < nextTick)
            {
                return;
            }
            nextTick = Time.unscaledTime + TickSeconds;
            SplitSession session = SplitSession.Current;
            if (session == null || (!Living(session.P1.Movement) && !Living(session.P2.Movement)))
            {
                return;
            }
            foreach (KeyValuePair<GameObject, PendingRoom> pair in Pending.ToArray())
            {
                GameObject room = pair.Key;
                PendingRoom pending = pair.Value;
                if (room == null || !room.activeSelf)
                {
                    Pending.Remove(room);
                    continue;
                }
                if (pending.FloorPlayers != 0)
                {
                    if (PlayersNear(room, pending.FloorPlayers) == 0)
                    {
                        RoomsTurnedOffLater++;
                        TurnOff(room, "for a level event, once everyone had left it");
                    }
                    continue;
                }
                for (int slot = 0; slot < 2; slot++)
                {
                    NewMovement nm = session.Rigs[slot]?.Movement;
                    if (Living(nm) && pending.Triggers.Any(b => b.size != Vector3.zero && Expanded(b, 0.5f).Contains(nm.transform.position)))
                    {
                        Views[slot][room] = false;
                    }
                }
                if (Seeing(room, pending.Margin) == 0)
                {
                    RoomsTurnedOffLater++;
                    TurnOff(room, $"{pending.Why}: nobody can see it now");
                }
            }
            WatchFloors(session);
        }

        /// <summary>
        /// Remembers the room each player stands in; if it has gone off since (while their view had it on), something
        /// other than these rules switched it off under them: a warning in the log, for the next bug report.
        /// </summary>
        private static void WatchFloors(SplitSession session)
        {
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session.Rigs[slot]?.Movement;
                GameObject last = Floors[slot];
                // A checkpoint keeps the room it was in as a saved copy (switched off, moved 10 km): not a vanishing.
                if (last != null && !last.activeInHierarchy && Living(nm) && (last.transform.position - FloorPositions[slot]).sqrMagnitude < 1000f * 1000f
                    && (!Views[slot].TryGetValue(last, out bool on) || on))
                {
                    RoomsLostUnderPlayer++;
                    Plugin.Log.LogWarning($"Rooms: {Dump.PathOf(last.transform)} went off while player {slot + 1} was in it, and not by a door or event trigger they walked through");
                }
                Floors[slot] = null;
                if (!Living(nm) || !Physics.Raycast(nm.transform.position + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 8f, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                for (Transform t = hit.collider.transform; t != null; t = t.parent)
                {
                    if (IsRoom(t.gameObject))
                    {
                        Floors[slot] = t.gameObject;
                    }
                }
                if (Floors[slot] != null)
                {
                    FloorPositions[slot] = Floors[slot].transform.position;
                }
            }
        }

        private static Bounds Expanded(Bounds b, float by)
        {
            b.Expand(by * 2f);
            return b;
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
                // Each player's view: the rooms their doors and triggers turned off.
                offFor = Views.Select(v => v.Where(p => p.Key != null && !p.Value).Select(p => p.Key.name).OrderBy(n => n).ToArray()).ToArray(),
                roomsKept = RoomsKept,
                pending = Pending.Where(p => p.Key != null).Select(p => $"{Dump.PathOf(p.Key.transform)} ({p.Value.Why}{(p.Value.FloorPlayers != 0 ? ", floor of player " + SlotsText(p.Value.FloorPlayers) : "")})").ToArray(),
                eventRoomsKept = EventRoomsKept,
                turnedOffLater = RoomsTurnedOffLater,
                turnedOnPassing = RoomsTurnedOnPassing,
                lostUnderPlayer = RoomsLostUnderPlayer,
                doorsKeptOpen = DoorsKeptOpen,
                floors = Floors.Select(f => f != null ? f.name : null).ToArray(),
                lastDoors = LastDoors.Select((d, i) => d != null ? $"player {i + 1}: {d.name} {Time.time - LastDoorTimes[i]:F0} s ago" : null).ToArray(),
                doorUsers = DoorUsers.Where(p => p.Key != null && p.Value != 0).Select(p => Dump.PathOf(p.Key.transform) + ": " + SlotsText(p.Value)).ToArray(),
            };
        }

        private static int AllPlayers => (1 << PlayerContext.P1) | (1 << PlayerContext.P2);

        /// <summary>
        /// The players in a door trigger. A player who left it without the game noticing (moved out by a teleport, a
        /// revive, a restart) doesn't count: the trigger's box has to be near them.
        /// </summary>
        private static int UsersOf(DoorController controller)
        {
            if (!DoorUsers.TryGetValue(controller, out int mask) || mask == 0)
            {
                return 0;
            }
            SplitSession session = SplitSession.Current;
            Collider box = controller != null ? controller.GetComponent<Collider>() : null;
            if (controller == null || !controller.gameObject.activeInHierarchy || (box != null && !box.enabled))
            {
                // A trigger switched off (levels switch off a door's trigger once it's used) reports nobody leaving.
                DoorUsers[controller] = 0;
                return 0;
            }
            if (session == null || box == null)
            {
                return mask;
            }
            Bounds near = Expanded(box.bounds, 2f);
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session.Rigs[slot]?.Movement;
                if ((mask & (1 << slot)) != 0 && (nm == null || !near.Contains(nm.transform.position)))
                {
                    mask &= ~(1 << slot);
                }
            }
            return mask;
        }

        /// <summary>Players inside the door trigger that's turning rooms off (or, if unknown, within 10 m of the door).</summary>
        private static int PlayersAtDoor(Door door)
        {
            int mask = RunningController != null ? UsersOf(RunningController) : 0;
            if (mask != 0)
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
                if ((mask & (1 << slot)) != 0 && Living(nm) && bounds.Contains(nm.transform.position))
                {
                    near |= 1 << slot;
                }
            }
            return near;
        }

        /// <summary>A room's bounds can only be measured while it's on, so they're remembered before it's turned off.</summary>
        private static void StoreBounds(GameObject room)
        {
            if (!RoomBounds.ContainsKey(room))
            {
                TryMeasure(room, out _);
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
