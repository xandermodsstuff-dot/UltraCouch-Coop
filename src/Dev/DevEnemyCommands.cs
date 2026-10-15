using System;
using System.Linq;
using ULTRAKILL.Cheats;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>Test bridge commands for enemies: who they target, spawning them, explosions, cheats, friendly fire.</summary>
    internal static class DevEnemyCommands
    {
        private static EnemyIgnorePlayer ignoreCheat;
        private static BlindEnemies blindCheat;
        private static GameObject testZone;

        public static void Register()
        {
            DevBridge.Register("enemies", args => SplitEnemies.Describe());
            DevBridge.Register("settarget", args =>
            {
                // settarget <player> [nearestTo <player>]: makes every living enemy (or the one nearest to a player)
                // go after <player>, as if <player> had just hurt it.
                int slot = int.Parse(args[0]) - 1;
                EnemyIdentifier[] living = UnityEngine.Object.FindObjectsOfType<EnemyIdentifier>().Where(e => !e.dead).ToArray();
                if (args.Length > 2)
                {
                    Vector3 near = Rig(args[2]).Movement.transform.position;
                    living = living.OrderBy(e => (e.transform.position - near).sqrMagnitude).Take(1).ToArray();
                }
                foreach (EnemyIdentifier eid in living)
                {
                    SplitEnemies.HurtBy(eid, slot);
                }
                return living.Select(e => Dump.PathOf(e.transform) + " -> " + (SplitEnemies.TargetOf(e) + 1)).ToArray();
            });
            DevBridge.Register("spawnat", args =>
            {
                // spawnat <EnemyType> <x> <y> <z> [yaw]: spawns an enemy from the game's own enemy list (any type).
                EnemyType type = (EnemyType)Enum.Parse(typeof(EnemyType), args[0], true);
                GameObject prefab = MonoSingleton<DefaultReferenceManager>.Instance.GetEnemyPrefab(type) ?? throw new ArgumentException("no prefab for " + type);
                Vector3 position = new Vector3(float.Parse(args[1]), float.Parse(args[2]), float.Parse(args[3]));
                Quaternion rotation = Quaternion.Euler(0f, args.Length > 4 ? float.Parse(args[4]) : 0f, 0f);
                GameObject copy = UnityEngine.Object.Instantiate(prefab, position, rotation);
                copy.SetActive(true);
                EnemyIdentifier eid = copy.GetComponentInChildren<EnemyIdentifier>(true);
                return new { spawned = Dump.PathOf(copy.transform), target = SplitEnemies.TargetOf(eid) + 1 };
            });
            DevBridge.Register("setdead", args =>
            {
                // setdead <player> true|false: marks a player down or up without the death sequence (stage 7 adds that),
                // to see enemies leave a downed player alone.
                PlayerRig rig = Rig(args[0]);
                rig.Movement.dead = bool.Parse(args[1]);
                return rig.Movement.dead;
            });
            DevBridge.Register("explode", args =>
            {
                // explode <atPlayer> <1|2|enemy|level> [damage]: an explosion right at a player: player 1's or player
                // 2's (made by their current weapon), an enemy's, or the level's.
                PlayerRig at = Rig(args[0]);
                GameObject prefab = MonoSingleton<DefaultReferenceManager>.Instance.explosion;
                GameObject boom = UnityEngine.Object.Instantiate(prefab, at.Movement.transform.position + Vector3.up * 0.5f, Quaternion.identity);
                foreach (Explosion explosion in boom.GetComponentsInChildren<Explosion>(true))
                {
                    explosion.enemy = args[1] == "enemy";
                    explosion.sourceWeapon = args[1] == "1" || args[1] == "2" ? Rig(args[1]).Root.GetComponentInChildren<GunControl>(true).currentWeapon : null;
                    if (args.Length > 2)
                    {
                        explosion.damage = int.Parse(args[2]);
                    }
                }
                return new { at = args[0], by = args[1], damage = boom.GetComponentInChildren<Explosion>(true)?.damage };
            });
            DevBridge.Register("beamat", args =>
            {
                // beamat <shooterPlayer> <atPlayer>: fires one enemy turret beam at <atPlayer> from 8 m in front of them,
                // from code that's after <shooterPlayer> (as a turret targeting them would). The player the beam hits
                // must take the damage, whoever the shooter was after.
                PlayerRig shooter = Rig(args[0]);
                PlayerRig at = Rig(args[1]);
                Turret turret = MonoSingleton<DefaultReferenceManager>.Instance.turret.GetComponentInChildren<Turret>(true);
                RevolverBeam prefab = HarmonyLib.Traverse.Create(turret).Field("beam").GetValue<RevolverBeam>() ?? throw new InvalidOperationException("turret has no beam");
                Vector3 target = at.Movement.transform.position + Vector3.up * 0.5f;
                Vector3 from = target + at.Movement.transform.forward * 8f;
                int saved = PlayerContext.Save();
                PlayerContext.Enter(shooter.Slot);
                PlayerContext.Actor = PlayerContext.ActorKind.Hostile;
                try
                {
                    UnityEngine.Object.Instantiate(prefab.gameObject, from, Quaternion.LookRotation(target - from));
                }
                finally
                {
                    PlayerContext.Restore(saved);
                }
                return new { from = from.ToString("F1"), to = target.ToString("F1") };
            });
            DevBridge.Register("arena", args =>
            {
                // arena <path>: starts a level arena (its doors lock and its enemies wake), as walking into it does.
                string path = string.Join(" ", args);
                ActivateArena arena = UnityEngine.Object.FindObjectsOfType<ActivateArena>(true).FirstOrDefault(a => Dump.PathOf(a.transform) == path)
                    ?? throw new ArgumentException("no arena " + path);
                arena.Activate();
                return new { arena.activated, enemies = arena.enemies.Length };
            });
            DevBridge.Register("hurtzone", args =>
            {
                // hurtzone <atPlayer> <damage> | hurtzone off: a 3 m damage zone (like lava) where a player stands.
                if (args[0] == "off")
                {
                    UnityEngine.Object.Destroy(testZone);
                    return "removed";
                }
                UnityEngine.Object.Destroy(testZone);
                PlayerRig at = Rig(args[0]);
                testZone = new GameObject("Splitscreen test hurt zone");
                testZone.SetActive(false);
                testZone.transform.position = at.Movement.transform.position;
                BoxCollider box = testZone.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = Vector3.one * 3f;
                HurtZone zone = testZone.AddComponent<HurtZone>();
                zone.trigger = true;
                zone.setDamage = float.Parse(args[1]);
                zone.hurtCooldown = 1f;
                zone.affected = AffectedSubjects.All;
                testZone.SetActive(true);
                return testZone.transform.position.ToString("F1");
            });
            DevBridge.Register("cheat", args =>
            {
                // cheat ignoreplayer|blind on|off: the game's "enemies ignore player" / "blind enemies" cheats.
                bool on = args[1] == "on";
                if (args[0] == "ignoreplayer")
                {
                    ignoreCheat = ignoreCheat ?? new EnemyIgnorePlayer();
                    if (on) { ignoreCheat.Enable(null); } else { ignoreCheat.Disable(); }
                    return EnemyIgnorePlayer.Active;
                }
                blindCheat = blindCheat ?? new BlindEnemies();
                if (on) { blindCheat.Enable(null); } else { blindCheat.Disable(); }
                return BlindEnemies.Blind;
            });
            DevBridge.Register("friendlyfire", args =>
            {
                // friendlyfire true|false: the mod option.
                ModConfig.FriendlyFire.Value = bool.Parse(args[0]);
                return ModConfig.FriendlyFire.Value;
            });
        }

        private static PlayerRig Rig(string player)
        {
            return SplitSession.Current?.Rigs[int.Parse(player) - 1] ?? throw new InvalidOperationException("not split");
        }
    }
}
