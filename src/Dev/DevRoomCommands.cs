using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Test bridge commands for rooms: which level scripts can switch big pieces of the level off, and what each
    /// player's view of the rooms is. Used to find the ways part of the map can vanish for one player.
    /// </summary>
    internal static class DevRoomCommands
    {
        private static readonly Dictionary<Type, FieldInfo[]> FieldsByType = new Dictionary<Type, FieldInfo[]>();

        public static void Register()
        {
            DevBridge.Register("roomsurvey", args =>
            {
                // roomsurvey [minSize] [all]: every scene object a level script holds in an object list (or an
                // event's "turn these on/off") that is big level geometry (at least minSize m across, default 8),
                // grouped by script and field. "all" also lists the door and event lists the mod already handles.
                float minSize = args.Length > 0 && float.TryParse(args[0], out float m) ? m : 8f;
                bool all = args.Contains("all");
                Dictionary<GameObject, string> sizes = new Dictionary<GameObject, string>();
                List<object> found = new List<object>();
                Dictionary<string, int> summary = new Dictionary<string, int>();
                foreach (MonoBehaviour behaviour in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
                {
                    if (behaviour == null || !behaviour.gameObject.scene.IsValid() || behaviour.GetType().Assembly != typeof(Door).Assembly
                        || behaviour.GetComponentInParent<NewMovement>(true) != null)
                    {
                        continue;
                    }
                    foreach (FieldInfo field in Fields(behaviour.GetType()))
                    {
                        object value = field.GetValue(behaviour);
                        foreach ((string what, GameObject target) in Targets(field, value))
                        {
                            if (target == null || !target.scene.IsValid() || target.transform.IsChildOf(behaviour.transform) && what == field.Name)
                            {
                                continue;
                            }
                            string size = Size(target, minSize, sizes);
                            if (size == null)
                            {
                                continue;
                            }
                            string key = behaviour.GetType().Name + "." + what;
                            if (!all && (key == "Door.deactivatedRooms" || key == "Door.activatedRooms"))
                            {
                                continue;
                            }
                            summary.TryGetValue(key, out int count);
                            summary[key] = count + 1;
                            found.Add(new
                            {
                                key,
                                holder = Dump.PathOf(behaviour.transform),
                                holderActive = behaviour.isActiveAndEnabled,
                                target = Dump.PathOf(target.transform),
                                targetActive = target.activeSelf,
                                size,
                                room = SplitRooms.IsRoom(target),
                                trigger = TriggerText(behaviour),
                            });
                        }
                    }
                }
                return new { summary = summary.OrderByDescending(p => p.Value).Select(p => $"{p.Key}: {p.Value}").ToArray(), found };
            });
            DevBridge.Register("roomevent", args =>
            {
                // roomevent <player|script> <oneTime> <offRoom|-> [onRoom|swap]: an event trigger (3 m box) where
                // that player stands, which turns one level room off and another on, as a level's trigger does; it
                // fires for that player straight away. "script" runs the same event without a trigger (as a level
                // script does). "swap" turns on a stand-in for another version of the room (same place and size).
                // roomevent off removes them. Returns the trigger's path.
                UnityEngine.Object.Destroy(testTrigger);
                UnityEngine.Object.Destroy(testReplacement);
                if (args[0] == "off")
                {
                    return "removed";
                }
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                GameObject off = args[2] == "-" ? null : FindLevelRoom(args[2]);
                GameObject on = null;
                if (args.Length > 3 && args[3] == "swap")
                {
                    Bounds bounds = SplitRooms.BoundsOf(off) ?? throw new InvalidOperationException("room never measured");
                    testReplacement = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    testReplacement.name = "Splitscreen test replacement";
                    UnityEngine.Object.Destroy(testReplacement.GetComponent<Collider>());
                    testReplacement.GetComponent<MeshRenderer>().enabled = false;
                    testReplacement.transform.position = bounds.center;
                    testReplacement.transform.localScale = bounds.size;
                    testReplacement.SetActive(false);
                    on = testReplacement;
                }
                else if (args.Length > 3)
                {
                    on = FindLevelRoom(args[3]);
                }
                UltrakillEvent events = new UltrakillEvent
                {
                    toDisActivateObjects = off != null ? new[] { off } : new GameObject[0],
                    toActivateObjects = on != null ? new[] { on } : new GameObject[0],
                };
                if (args[0] == "script")
                {
                    events.Invoke();
                    return "invoked";
                }
                PlayerRig rig = session.Rigs[int.Parse(args[0]) - 1];
                testTrigger = new GameObject("Splitscreen test room trigger");
                testTrigger.SetActive(false);
                testTrigger.transform.position = rig.Movement.transform.position;
                BoxCollider box = testTrigger.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = Vector3.one * 3f;
                ObjectActivator activator = testTrigger.AddComponent<ObjectActivator>();
                activator.oneTime = bool.Parse(args[1]);
                activator.events = events;
                testTrigger.SetActive(true);
                return Dump.PathOf(testTrigger.transform);
            });
            DevBridge.Register("isroom", args =>
            {
                // isroom <name>: whether the mod treats that level object as a room (and its view per player).
                GameObject go = FindLevelRoom(string.Join(" ", args), false);
                return new { path = Dump.PathOf(go.transform), room = SplitRooms.IsRoom(go), go.activeSelf };
            });
        }

        private static GameObject testTrigger;
        private static GameObject testReplacement;

        /// <summary>A level object by name (not a checkpoint's saved copy 10 km away); with <paramref name="roomsOnly"/>, only rooms.</summary>
        private static GameObject FindLevelRoom(string name, bool roomsOnly = true)
        {
            return Resources.FindObjectsOfTypeAll<Transform>()
                .Where(t => t.gameObject.scene.IsValid() && t.name == name && t.position.x < 5000f && (!roomsOnly || SplitRooms.IsRoom(t.gameObject)))
                .Select(t => t.gameObject).OrderBy(g => g.transform.parent != null).FirstOrDefault()
                ?? throw new ArgumentException("no room " + name);
        }

        /// <summary>How the holder fires: its trigger box and flags (event triggers), or "-".</summary>
        private static string TriggerText(MonoBehaviour behaviour)
        {
            Collider box = behaviour.GetComponent<Collider>();
            string text = box != null ? $"box {box.bounds.size.x:F0}x{box.bounds.size.y:F0}x{box.bounds.size.z:F0} trigger={box.isTrigger} enabled={box.enabled}" : "no box";
            if (behaviour is ObjectActivator activator)
            {
                text += $" oneTime={activator.oneTime} disableOnExit={activator.disableOnExit} delay={activator.delay} onEnable={!activator.dontActivateOnEnable} activated={activator.activated}";
            }
            return text;
        }

        private static FieldInfo[] Fields(Type type)
        {
            if (!FieldsByType.TryGetValue(type, out FieldInfo[] fields))
            {
                List<FieldInfo> list = new List<FieldInfo>();
                for (Type t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                {
                    list.AddRange(t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(f => Interesting(f.FieldType)));
                }
                fields = list.ToArray();
                FieldsByType[type] = fields;
            }
            return fields;
        }

        private static bool Interesting(Type type)
        {
            return type == typeof(GameObject) || type == typeof(GameObject[]) || type == typeof(List<GameObject>)
                || type == typeof(UltrakillEvent) || type == typeof(UltrakillEvent[]) || type == typeof(List<UltrakillEvent>);
        }

        /// <summary>Scene objects a field points at, labelled with the field (and, for events, which list).</summary>
        private static IEnumerable<(string, GameObject)> Targets(FieldInfo field, object value)
        {
            switch (value)
            {
                case GameObject single:
                    yield return (field.Name, single);
                    break;
                case UltrakillEvent ev:
                    foreach ((string, GameObject) t in EventTargets(field.Name, ev))
                    {
                        yield return t;
                    }
                    break;
                case IEnumerable list when !(value is string):
                    foreach (object item in list)
                    {
                        if (item is GameObject go)
                        {
                            yield return (field.Name, go);
                        }
                        else if (item is UltrakillEvent ev2)
                        {
                            foreach ((string, GameObject) t in EventTargets(field.Name, ev2))
                            {
                                yield return t;
                            }
                        }
                    }
                    break;
            }
        }

        private static IEnumerable<(string, GameObject)> EventTargets(string name, UltrakillEvent ev)
        {
            foreach (GameObject go in ev.toDisActivateObjects ?? new GameObject[0])
            {
                yield return (name + ".off", go);
            }
            foreach (GameObject go in ev.toActivateObjects ?? new GameObject[0])
            {
                yield return (name + ".on", go);
            }
        }

        /// <summary>"WxHxD m, N meshes" if the object is big level geometry, else null.</summary>
        private static string Size(GameObject target, float minSize, Dictionary<GameObject, string> cache)
        {
            if (cache.TryGetValue(target, out string text))
            {
                return text;
            }
            text = null;
            int meshes = target.GetComponentsInChildren<MeshFilter>(true).Length;
            if (meshes >= 3 && SplitRooms.LocalBounds(target, out Bounds bounds) && Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z) >= minSize)
            {
                text = $"{bounds.size.x:F0}x{bounds.size.y:F0}x{bounds.size.z:F0} m, {meshes} meshes";
            }
            cache[target] = text;
            return text;
        }
    }
}
