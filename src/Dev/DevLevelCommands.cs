using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>Test bridge commands for level objects: shop zones, rooms and doors, lights, per-player statics.</summary>
    internal static class DevLevelCommands
    {
        public static void Register()
        {
            DevBridge.Register("arms", args => Enumerable.Range(0, 2).Select(slot =>
            {
                // arms: each player's gun and arm state (lowered by a shop, able to switch).
                PlayerRig rig = SplitSession.Current?.Rigs[slot] ?? throw new InvalidOperationException("not split");
                GunControl gc = rig.Root.GetComponentInChildren<GunControl>(true);
                FistControl fist = rig.Root.GetComponentInChildren<FistControl>(true);
                return new
                {
                    player = slot + 1,
                    gunActivated = gc.activated,
                    gunShown = gc.currentWeapon != null && gc.currentWeapon.activeSelf,
                    weapon = gc.currentWeapon ? gc.currentWeapon.name : null,
                    shopping = fist.shopping,
                };
            }).ToArray());
            DevBridge.Register("zones", args => UnityEngine.Object.FindObjectsOfType<ScreenZone>(true).Select(z => new
            {
                // zones: every screen zone (shop terminal) and who's inside it.
                path = Dump.PathOf(z.transform),
                type = z.GetType().Name,
                active = z.isActiveAndEnabled,
                position = z.transform.position.ToString("F1"),
                inside = SplitZones.Inside(z),
            }).ToArray());
            DevBridge.Register("rooms", args =>
            {
                // rooms [all]: doors that turn rooms off, with each room's state, and what SplitRooms is managing.
                bool all = args.Length > 0 && args[0] == "all";
                return new
                {
                    managed = SplitRooms.Describe(),
                    doors = UnityEngine.Object.FindObjectsOfType<Door>(true)
                        .Where(d => all || (d.deactivatedRooms != null && d.deactivatedRooms.Length > 0))
                        .OrderBy(d => Dump.PathOf(d.transform))
                        .Select(d => new
                        {
                            path = Dump.PathOf(d.transform),
                            position = d.transform.position.ToString("F1"),
                            open = d.open,
                            controllers = d.docons?.Length ?? 0,
                            turnsOff = d.deactivatedRooms?.Where(r => r != null).Select(r => r.name + (r.activeSelf ? "" : " (off)")).ToArray(),
                            turnsOn = d.activatedRooms?.Where(r => r != null).Select(r => r.name + (r.activeSelf ? "" : " (off)")).ToArray(),
                        }).ToArray(),
                };
            });
            DevBridge.Register("active", args =>
            {
                // active <path>: whether an object (found even while off) is active.
                string path = string.Join(" ", args);
                GameObject go = Resources.FindObjectsOfTypeAll<Transform>().Where(t => t.gameObject.scene.IsValid() && Dump.PathOf(t) == path).Select(t => t.gameObject).FirstOrDefault();
                return go == null ? "not found" : (object)new { activeSelf = go.activeSelf, inHierarchy = go.activeInHierarchy, position = go.transform.position.ToString("F1") };
            });
            DevBridge.Register("doorpass", args =>
            {
                // doorpass <player> <doorPath> [trigger]: teleports that player into one of the door's triggers, as if
                // they had walked up to it (the door then turns rooms off and opens, unless it's locked).
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                Door door = FindDoor(args[1]);
                DoorController[] controllers = door.docons?.Where(c => c != null).ToArray() ?? new DoorController[0];
                if (controllers.Length == 0)
                {
                    throw new ArgumentException("door has no trigger");
                }
                DoorController controller = controllers[args.Length > 2 ? int.Parse(args[2]) : 0];
                Vector3 position = controller.GetComponent<Collider>().bounds.center;
                rig.Movement.rb.position = position;
                rig.Movement.transform.position = position;
                return new { controller = Dump.PathOf(controller.transform), position = position.ToString("F1"), door.locked, triggers = controllers.Length };
            });
            DevBridge.Register("tproom", args =>
            {
                // tproom <player> <roomName>: teleports that player onto the floor of a room (from its measured
                // bounds; a room that's off uses the bounds remembered when it was turned off).
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                GameObject room = FindRoom(string.Join(" ", args.Skip(1)));
                Bounds bounds = SplitRooms.BoundsOf(room) ?? throw new InvalidOperationException("room never measured (it has to be on once)");
                Vector3 top = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
                Vector3 position = Physics.Raycast(top, Vector3.down, out RaycastHit hit, bounds.size.y + 1f, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore)
                    ? hit.point + Vector3.up * 1.5f
                    : bounds.center;
                rig.Movement.rb.velocity = Vector3.zero;
                rig.Movement.rb.position = position;
                rig.Movement.transform.position = position;
                return new { room = room.name, position = position.ToString("F1"), bounds = bounds.ToString("F0") };
            });
            DevBridge.Register("room", args =>
            {
                // room <roomName>: whether a room (a door's room, or one an event trigger switches) is on.
                GameObject room = FindRoom(string.Join(" ", args));
                return new { room.activeSelf, bounds = SplitRooms.BoundsOf(room)?.ToString("F0") };
            });
            DevBridge.Register("sun", args =>
            {
                // sun add|remove|state: a player walking out of / into a building (the outdoor light's mask).
                OutdoorLightMaster master = MonoSingleton<OutdoorLightMaster>.Instance ?? throw new InvalidOperationException("this level has no outdoor light");
                if (args.Length > 0 && args[0] == "add")
                {
                    master.AddRequest();
                }
                else if (args.Length > 0 && args[0] == "remove")
                {
                    master.RemoveRequest();
                }
                return master.GetComponentsInChildren<Light>(true).Concat(master.extraLights ?? new Light[0]).Where(l => l != null).Select(l => new
                {
                    path = Dump.PathOf(l.transform),
                    lightsGun = (l.cullingMask & (1 << 13)) != 0,
                    lightsLayer3 = (l.cullingMask & (1 << ViewIsolation.Player2Layer)) != 0,
                }).ToArray();
            });
            DevBridge.Register("spawnlight", args =>
            {
                // spawnlight: spawns a copy of a gun-lighting light (as an explosion would) and reports its mask.
                Light source = UnityEngine.Object.FindObjectsOfType<Light>(true).FirstOrDefault(l => (l.cullingMask & (1 << 13)) != 0 && Owners.BodyOf(l) < 0)
                    ?? throw new InvalidOperationException("no gun-lighting light in this level");
                GameObject prefab = new GameObject("Splitscreen test light");
                prefab.SetActive(false);
                Light light = prefab.AddComponent<Light>();
                light.cullingMask = source.cullingMask & ~(1 << ViewIsolation.Player2Layer);
                GameObject copy = UnityEngine.Object.Instantiate(prefab);
                int mask = copy.GetComponent<Light>().cullingMask;
                UnityEngine.Object.Destroy(copy);
                UnityEngine.Object.Destroy(prefab);
                return new { lightsGun = (mask & (1 << 13)) != 0, lightsLayer3 = (mask & (1 << ViewIsolation.Player2Layer)) != 0 };
            });
            DevBridge.Register("killenemies", args =>
            {
                // killenemies: kills every living, active enemy (to clean up after a test).
                EnemyIdentifier[] living = UnityEngine.Object.FindObjectsOfType<EnemyIdentifier>().Where(e => !e.dead).ToArray();
                foreach (EnemyIdentifier eid in living)
                {
                    eid.InstaKill();
                }
                return living.Length;
            });
            DevBridge.Register("statics", args =>
            {
                // statics: static fields (not constants) on the game types that run per player, to audit for values
                // that should be per player.
                return ContextPatcher.WrappedTypes
                    .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                        .Where(f => !f.IsLiteral && !f.IsInitOnly && !f.Name.Contains("<"))
                        .Select(f => $"{t.Name}.{f.Name}: {f.FieldType.Name}"))
                    .OrderBy(s => s).ToArray();
            });
        }

        /// <summary>A door by path; "path#n" picks the n-th (from 0) of doors sharing that path, nearest the level start first.</summary>
        public static Door FindDoor(string path)
        {
            int index = 0;
            int hash = path.LastIndexOf('#');
            if (hash > 0 && int.TryParse(path.Substring(hash + 1), out int n))
            {
                index = n;
                path = path.Substring(0, hash);
            }
            Door[] doors = UnityEngine.Object.FindObjectsOfType<Door>(true).Where(d => Dump.PathOf(d.transform) == path)
                .OrderBy(d => d.transform.position.z).ThenBy(d => d.transform.position.x).ToArray();
            return index < doors.Length ? doors[index] : throw new ArgumentException("no door " + path + (index > 0 ? " #" + index : ""));
        }

        /// <summary>A room by name: one a door lists, else a level room an event trigger switches (not a checkpoint's saved copy).</summary>
        private static GameObject FindRoom(string name)
        {
            return UnityEngine.Object.FindObjectsOfType<Door>(true)
                .SelectMany(d => (d.activatedRooms ?? new GameObject[0]).Concat(d.deactivatedRooms ?? new GameObject[0]))
                .FirstOrDefault(r => r != null && r.name == name)
                ?? Resources.FindObjectsOfTypeAll<Transform>()
                    .Where(t => t.gameObject.scene.IsValid() && t.name == name && t.position.x < 5000f && SplitRooms.IsRoom(t.gameObject))
                    .Select(t => t.gameObject).OrderBy(g => g.transform.parent != null).FirstOrDefault()
                ?? throw new ArgumentException("no room " + name);
        }
    }
}
