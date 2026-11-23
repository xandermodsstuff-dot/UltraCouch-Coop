using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Which player each enemy goes after (PLAN.md 3.9). Each enemy is tagged with a <see cref="SplitOwner"/> that
    /// follows its target, so all its own code (aiming, distance checks, movement prediction, "the player" in every
    /// form) runs as that player. The target is the nearest living player it can see, looked at again about once a
    /// second; it only switches for a clearly better choice, straight away to a player who hurts it, and always to
    /// the living player when the other is down.
    /// </summary>
    internal static class SplitEnemies
    {
        /// <summary>How much closer the other player must be (as a fraction of the distance) to take an enemy's attention.</summary>
        private const float Stickiness = 0.6f;

        /// <summary>After being hurt, an enemy stays on its attacker at least this long.</summary>
        private const float GrudgeSeconds = 3f;

        private sealed class Enemy
        {
            public EnemyIdentifier Eid;
            public SplitOwner Owner;
            public float NextCheck;
            public float GrudgeUntil;
            public int Switches;

            /// <summary>Checks in a row its target was out of sight (one blocked look isn't enough to switch).</summary>
            public int Unseen;
        }

        private static readonly Dictionary<EnemyIdentifier, Enemy> Enemies = new Dictionary<EnemyIdentifier, Enemy>();
        private static readonly Dictionary<Type, FieldInfo[]> PlayerFields = new Dictionary<Type, FieldInfo[]>();

        // Spawned prefab -> whether it holds enemies, so most spawns (bullets, gore) cost one lookup.
        private static readonly Dictionary<int, bool> HasEnemies = new Dictionary<int, bool>();

        // Enemies woken this frame inside code acting for another player, and that player.
        private static readonly List<KeyValuePair<Enemy, int>> Woken = new List<KeyValuePair<Enemy, int>>();
        private static readonly Assembly GameAssembly = typeof(NewMovement).Assembly;
        private static readonly System.Random Jitter = new System.Random();

        // Player 1's objects -> player 2's twins, and back (the V1 trees and the helpers).
        private static readonly Dictionary<Object, Object>[] Twins = { new Dictionary<Object, Object>(), new Dictionary<Object, Object>() };

        private static SplitSession session;
        private static float nextSweep;

        public static int Count => Enemies.Count;

        /// <summary>A two-player level started: every enemy in it (asleep or not) follows a target from now on.</summary>
        public static void Begin(SplitSession current, ReferenceRemap remap)
        {
            session = current;
            Enemies.Clear();
            Twins[0].Clear();
            Twins[1].Clear();
            foreach (KeyValuePair<Object, Object> pair in remap.Pairs)
            {
                Twins[PlayerContext.P1][pair.Key] = pair.Value;
                Twins[PlayerContext.P2][pair.Value] = pair.Key;
            }
            AddTwins(current.P1.Input, current.P2.Input);
            AddTwins(current.P1.Tracker, current.P2.Tracker);
            AddTwins(current.P1.Renderer, current.P2.Renderer);
            AddTwins(current.P1.Assists, current.P2.Assists);
            EnemyIdentifier[] all = Resources.FindObjectsOfTypeAll<EnemyIdentifier>().Where(e => e != null && e.gameObject.scene.IsValid()).ToArray();
            ContextPatcher.PatchTypesUnder(all.Select(e => e.gameObject).ToArray());
            foreach (EnemyIdentifier eid in all)
            {
                Register(eid, PlayerContext.P1);
            }
            Plugin.Log.LogInfo($"Enemies: {all.Length} follow a target player");
        }

        public static void End()
        {
            Enemies.Clear();
            HasEnemies.Clear();
            Woken.Clear();
            Twins[0].Clear();
            Twins[1].Clear();
            session = null;
        }

        /// <summary>The player an enemy is after, or -1 if it isn't known.</summary>
        public static int TargetOf(EnemyIdentifier eid)
        {
            return eid != null && Enemies.TryGetValue(eid, out Enemy enemy) ? enemy.Owner.Slot : Owners.None;
        }

        /// <summary>
        /// Something was just spawned: enemies in it (a copy of an enemy, a spawner's wave) get their own target.
        /// Their Awake ran inside Instantiate, as whoever spawned them.
        /// </summary>
        public static void OnSpawned(Object original, GameObject spawned)
        {
            if (session == null)
            {
                return;
            }
            int id = original != null ? original.GetInstanceID() : 0;
            if (id != 0 && HasEnemies.TryGetValue(id, out bool has) && !has)
            {
                return;
            }
            EnemyIdentifier[] found = spawned.GetComponentsInChildren<EnemyIdentifier>(true);
            if (id != 0)
            {
                HasEnemies[id] = found.Length > 0;
            }
            if (found.Length == 0)
            {
                return;
            }
            // Only the enemies' own trees act for a player; the rest of a spawned room copy stays the level's.
            ContextPatcher.PatchTypesUnder(found.Select(e => e.gameObject).ToArray());
            foreach (EnemyIdentifier eid in found)
            {
                // Its Awake ran inside Instantiate as the spawning player; what it remembered there is re-pointed.
                int spawnedAs = PlayerContext.Current;
                Enemy enemy = Register(eid, spawnedAs);
                int slot = Choose(enemy, true, out string reason);
                Retarget(enemy, slot, "spawned, " + reason);
                RepointFrom(enemy, spawnedAs);
            }
        }

        /// <summary>
        /// An enemy is switching on (its room opened, its wave started). It picks a target now rather than in a
        /// second: the player whose own action woke it, or else the nearest one. Its parts wake up right after this,
        /// some of them inside other game code that's acting for someone else; whatever they remember about that
        /// player is re-pointed at the end of the frame (<see cref="RepointWoken"/>).
        /// </summary>
        public static void Activated(EnemyIdentifier eid)
        {
            if (!Enemies.TryGetValue(eid, out Enemy enemy))
            {
                enemy = Register(eid, PlayerContext.Current);
            }
            string reason = "woken by player " + (PlayerContext.Current + 1);
            int slot = PlayerContext.Actor == PlayerContext.ActorKind.Player ? PlayerContext.Current : Choose(enemy, true, out reason);
            Retarget(enemy, slot, "woke up, " + reason);
            if (PlayerContext.Depth > 0 && PlayerContext.Current != slot)
            {
                Woken.Add(new KeyValuePair<Enemy, int>(enemy, PlayerContext.Current));
            }
            enemy.NextCheck = Time.time + 1f;
        }

        /// <summary>Enemies woken inside code acting for the other player: re-point what their parts remembered.</summary>
        public static void RepointWoken()
        {
            if (Woken.Count == 0)
            {
                return;
            }
            foreach (KeyValuePair<Enemy, int> pair in Woken)
            {
                RepointFrom(pair.Key, pair.Value);
            }
            Woken.Clear();
        }

        /// <summary>An enemy was hurt by a player: it turns on them and stays on them for a few seconds.</summary>
        public static void HurtBy(EnemyIdentifier eid, int slot)
        {
            if (slot < 0 || eid == null || eid.dead || !Enemies.TryGetValue(eid, out Enemy enemy) || !Alive(slot))
            {
                return;
            }
            enemy.GrudgeUntil = Time.time + GrudgeSeconds;
            if (enemy.Owner.Slot != slot)
            {
                Retarget(enemy, slot, $"hurt by player {slot + 1} ({eid.hitter})");
            }
        }

        /// <summary>Every frame, before enemies run: a few enemies look again at who to go after.</summary>
        public static void Tick()
        {
            if (session == null)
            {
                return;
            }
            RepointWoken();
            float now = Time.time;
            if (Time.unscaledTime >= nextSweep)
            {
                nextSweep = Time.unscaledTime + 2f;
                Sweep();
            }
            foreach (Enemy enemy in Enemies.Values)
            {
                if (now < enemy.NextCheck)
                {
                    continue;
                }
                enemy.NextCheck = now + 1f + (float)Jitter.NextDouble() * 0.25f;
                if (enemy.Eid == null || enemy.Eid.dead || !enemy.Eid.isActiveAndEnabled)
                {
                    continue;
                }
                int slot = Choose(enemy, false, out string reason);
                if (slot != enemy.Owner.Slot)
                {
                    Retarget(enemy, slot, reason);
                }
            }
        }

        /// <summary>For the test bridge: every living, active enemy and who it's after.</summary>
        public static object Describe()
        {
            return Enemies.Values.Where(e => e.Eid != null && !e.Eid.dead && e.Eid.isActiveAndEnabled).Select(e => new
            {
                path = Dump.PathOf(e.Eid.transform),
                type = e.Eid.enemyType.ToString(),
                target = e.Owner.Slot + 1,
                gameTarget = e.Eid.target == null ? null : e.Eid.target.isPlayer ? "player " + (Owners.BodyOf(e.Eid.target.targetTransform) + 1) : e.Eid.target.ToString(),
                switches = e.Switches,
                position = e.Eid.transform.position.ToString("F1"),
                distances = session?.Rigs.Select(r => Vector3.Distance(Eye(e.Eid), r.MainCamera.transform.position)).Select(d => (float)Math.Round(d, 1)).ToArray(),
                sees = session?.Rigs.Select(r => CanSee(e.Eid, r.Slot)).ToArray(),
            }).ToArray();
        }

        private static Enemy Register(EnemyIdentifier eid, int slot)
        {
            if (Enemies.TryGetValue(eid, out Enemy enemy) && enemy.Owner != null)
            {
                return enemy;
            }
            enemy = new Enemy
            {
                Eid = eid,
                Owner = Owners.MarkEnemy(eid.gameObject, slot < 0 ? PlayerContext.P1 : slot),
                NextCheck = Time.time + (float)Jitter.NextDouble(),
            };
            Enemies[eid] = enemy;
            return enemy;
        }

        /// <summary>Enemies that appeared some other way (a scene piece loaded later) are picked up every few seconds.</summary>
        private static void Sweep()
        {
            foreach (EnemyIdentifier gone in Enemies.Keys.Where(e => e == null).ToArray())
            {
                Enemies.Remove(gone);
            }
            foreach (EnemyIdentifier eid in Object.FindObjectsOfType<EnemyIdentifier>())
            {
                if (!Enemies.ContainsKey(eid) && Owners.BodyOf(eid) < 0)
                {
                    ContextPatcher.PatchTypesUnder(eid.gameObject);
                    Enemy enemy = Register(eid, PlayerContext.P1);
                    int slot = Choose(enemy, true, out string reason);
                    if (slot != enemy.Owner.Slot)
                    {
                        Retarget(enemy, slot, reason);
                    }
                    Plugin.Log.LogInfo($"Enemies: picked up {Dump.PathOf(eid.transform)} late");
                }
            }
        }

        /// <summary>
        /// Who an enemy should be after. Only living players count; with one alive, it's them. Otherwise: a player it
        /// can see beats one it can't, and the nearer one wins, but the current target keeps it unless the other is
        /// much nearer (or it was hurt by its target recently).
        /// </summary>
        private static int Choose(Enemy enemy, bool fresh, out string reason)
        {
            int current = enemy.Owner.Slot;
            bool alive1 = Alive(PlayerContext.P1);
            bool alive2 = Alive(PlayerContext.P2);
            reason = "the other player is down";
            if (alive1 != alive2)
            {
                return alive1 ? PlayerContext.P1 : PlayerContext.P2;
            }
            reason = "no change";
            if (!alive1 || session == null)
            {
                return current;
            }
            if (!fresh && Time.time < enemy.GrudgeUntil)
            {
                return current;
            }
            Vector3 eye = Eye(enemy.Eid);
            float[] distance = new float[2];
            bool[] sees = new bool[2];
            for (int slot = 0; slot < 2; slot++)
            {
                distance[slot] = Vector3.Distance(eye, session.Rigs[slot].MainCamera.transform.position);
                sees[slot] = CanSee(enemy.Eid, slot);
            }
            if (fresh)
            {
                // The nearer player, unless it can only see the other one and they're almost as near.
                int near = distance[0] <= distance[1] ? PlayerContext.P1 : PlayerContext.P2;
                int far = 1 - near;
                if (!sees[near] && sees[far] && distance[far] < distance[near] * 1.5f)
                {
                    reason = $"sees only player {far + 1}";
                    return far;
                }
                reason = $"nearest ({distance[0]:F0} m / {distance[1]:F0} m)";
                return near;
            }
            int other = 1 - current;
            enemy.Unseen = sees[current] ? 0 : enemy.Unseen + 1;
            if (sees[other] && !sees[current] && enemy.Unseen >= 2)
            {
                reason = $"lost sight of player {current + 1}, sees player {other + 1}";
                return other;
            }
            if (sees[other] == sees[current] && distance[other] < distance[current] * Stickiness)
            {
                reason = $"player {other + 1} much nearer ({distance[other]:F0} m vs {distance[current]:F0} m)";
                return other;
            }
            return current;
        }

        private static bool Alive(int slot)
        {
            NewMovement nm = session?.Rigs[slot]?.Movement;
            return nm != null && !nm.dead && nm.gameObject.activeInHierarchy;
        }

        private static Vector3 Eye(EnemyIdentifier eid)
        {
            Collider collider = eid.GetComponent<Collider>();
            return collider != null && collider.enabled ? collider.bounds.center : eid.transform.position + Vector3.up;
        }

        /// <summary>A clear line from the enemy to the player's eyes or to the middle of their body.</summary>
        private static bool CanSee(EnemyIdentifier eid, int slot)
        {
            Vector3 from = Eye(eid);
            PlayerRig rig = session.Rigs[slot];
            return Clear(from, rig.MainCamera.transform.position) || Clear(from, rig.Movement.transform.position);
        }

        /// <summary>
        /// Nothing in the way: no level geometry, and no closed door (some doors sit on the invisible-wall layer,
        /// which doesn't block sight otherwise: an invisible wall can be seen through).
        /// </summary>
        private static bool Clear(Vector3 from, Vector3 to)
        {
            if (Physics.Linecast(from, to, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            if (InvisibleLayer >= 0 && Physics.Linecast(from, to, out RaycastHit hit, 1 << InvisibleLayer, QueryTriggerInteraction.Ignore))
            {
                Door door = hit.collider.GetComponentInParent<Door>();
                return door == null || door.open;
            }
            return true;
        }

        private static readonly int InvisibleLayer = LayerMask.NameToLayer("Invisible");

        /// <summary>
        /// Points an enemy at another player. Its code acts for the new player from its next frame. Anything it
        /// remembered about the old player (some enemies keep "the player" from when they woke up) is pointed at the
        /// new player's twin, and a target it holds for the old player is made again for the new one.
        /// </summary>
        private static void Retarget(Enemy enemy, int slot, string reason)
        {
            int from = enemy.Owner.Slot;
            if (from == slot || enemy.Eid == null)
            {
                return;
            }
            enemy.Owner.Slot = slot;
            enemy.Switches++;
            if (enemy.Eid.isActiveAndEnabled)
            {
                Plugin.Log.LogInfo($"Enemies: {enemy.Eid.name} now after player {slot + 1}: {reason}");
            }
            RepointFrom(enemy, from);
        }

        /// <summary>Points what an enemy's parts remember about player <paramref name="from"/> at its current target's twins.</summary>
        private static void RepointFrom(Enemy enemy, int from)
        {
            int slot = enemy.Owner.Slot;
            if (from < 0 || from == slot || enemy.Eid == null)
            {
                return;
            }
            int previous = PlayerContext.Enter(slot);
            try
            {
                foreach (MonoBehaviour behaviour in enemy.Eid.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour != null && Owners.OwnerOf(behaviour) == enemy.Owner)
                    {
                        Repoint(behaviour, from);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Enemies: couldn't fully switch {enemy.Eid.name} to player {slot + 1}: {e.Message}");
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
        }

        private static void Repoint(MonoBehaviour behaviour, int from)
        {
            foreach (FieldInfo field in FieldsOf(behaviour.GetType()))
            {
                object value = field.GetValue(behaviour);
                if (value is EnemyTarget target)
                {
                    if (target.isPlayer && target.targetTransform != null && Owners.BodyOf(target.targetTransform) == from)
                    {
                        field.SetValue(behaviour, EnemyTarget.TrackPlayer());
                    }
                }
                else if (value is Object obj && obj != null && TwinOf(obj, from) is Object twin && field.FieldType.IsInstanceOfType(twin))
                {
                    field.SetValue(behaviour, twin);
                }
            }
        }

        /// <summary>The other player's twin of one of <paramref name="from"/>'s objects, or null.</summary>
        private static Object TwinOf(Object obj, int from)
        {
            if (Twins[from].TryGetValue(obj, out Object twin))
            {
                return twin;
            }
            // The trackers' "player" and "target" points are made when first used, after the twins were listed.
            PlayerTracker mine = session.Rigs[from].Tracker;
            PlayerTracker theirs = session.Rigs[1 - from].Tracker;
            if (mine != null && theirs != null)
            {
                Transform t = obj as Transform ?? (obj as GameObject)?.transform;
                if (t != null && t == mine.GetPlayer())
                {
                    return obj is GameObject ? (Object)theirs.GetPlayer().gameObject : theirs.GetPlayer();
                }
                if (t != null && t == mine.GetTarget())
                {
                    return obj is GameObject ? (Object)theirs.GetTarget().gameObject : theirs.GetTarget();
                }
            }
            return null;
        }

        /// <summary>A type's fields that can hold a player's object or a target (cached per type).</summary>
        private static FieldInfo[] FieldsOf(Type type)
        {
            if (PlayerFields.TryGetValue(type, out FieldInfo[] fields))
            {
                return fields;
            }
            List<FieldInfo> list = new List<FieldInfo>();
            for (Type t = type; t != null && t.Assembly == GameAssembly; t = t.BaseType)
            {
                foreach (FieldInfo field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType == typeof(EnemyTarget) || (typeof(Object).IsAssignableFrom(field.FieldType) && !typeof(ScriptableObject).IsAssignableFrom(field.FieldType)))
                    {
                        list.Add(field);
                    }
                }
            }
            return PlayerFields[type] = list.ToArray();
        }

        /// <summary>Player helpers: only the components (player 1's sit on shared objects).</summary>
        private static void AddTwins(Component a, Component b)
        {
            if (a != null && b != null)
            {
                Twins[PlayerContext.P1][a] = b;
                Twins[PlayerContext.P2][b] = a;
            }
        }
    }
}
