using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltrakillSplitscreen
{
    /// <summary>An enemy switching on picks its target before its own code runs (<see cref="SplitEnemies"/>).</summary>
    [HarmonyPatch(typeof(EnemyIdentifier), "OnEnable")]
    internal static class EnemyActivatedPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(EnemyIdentifier __instance)
        {
            if (PlayerContext.Active && SplitSession.Current != null)
            {
                SplitEnemies.Activated(__instance);
            }
        }
    }

    /// <summary>
    /// Ray attacks hurt the player their ray hit (<see cref="SplitDamage.HitPlayer"/>). Their "is it the player?"
    /// checks are rewritten to remember which player it was; the damage that follows goes to that player.
    /// </summary>
    [HarmonyPatch]
    internal static class RayAttackPatch
    {
        private static readonly MethodInfo CompareTag = AccessTools.Method(typeof(GameObject), nameof(GameObject.CompareTag), new[] { typeof(string) });
        private static readonly MethodInfo ObjectEquals = AccessTools.Method(typeof(Object), "op_Equality", new[] { typeof(Object), typeof(Object) });

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(RevolverBeam), nameof(RevolverBeam.ExecuteHits));
            yield return AccessTools.Method(typeof(ContinuousBeam), "FixedUpdate");
            yield return AccessTools.Method(typeof(BeamgunBeam), "Update");
            yield return AccessTools.Method(typeof(MinosPrime), "AirRaycastAttack");
            yield return AccessTools.Method(typeof(SisyphusPrime), "DropAttackActivate");
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(CompareTag))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(SplitDamage), nameof(SplitDamage.CompareTag));
                    replaced++;
                }
                else if (instruction.Calls(ObjectEquals))
                {
                    instruction.operand = AccessTools.Method(typeof(SplitDamage), nameof(SplitDamage.SamePlayer));
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced == 0)
            {
                Plugin.Log.LogWarning($"{original.DeclaringType.Name}.{original.Name}: no player-hit checks found; it hurts its target only");
            }
        }

        private static void Prefix(out int __state)
        {
            __state = SplitDamage.HitPlayer;
            SplitDamage.HitPlayer = Owners.None;
        }

        private static Exception Finalizer(Exception __exception, int __state)
        {
            SplitDamage.HitPlayer = __state;
            return __exception;
        }
    }

    /// <summary>Damage to a player: friendly fire and ray attacks decide who (if anyone) takes it.</summary>
    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.GetHurt))]
    internal static class PlayerHurtPatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(NewMovement __instance, int damage, bool invincible, float scoreLossMultiplier, bool explosion, bool instablack, float hardDamageMultiplier, bool ignoreInvincibility)
        {
            return SplitDamage.BeforeHurt(__instance, damage, invincible, scoreLossMultiplier, explosion, instablack, hardDamageMultiplier, ignoreInvincibility);
        }
    }

    /// <summary>
    /// An explosion hits each player once (the game remembers one "hit the player"), and a player's explosion
    /// only hurts the other player with friendly fire or PvP on. With PvP, an explosion the game makes harmless to
    /// players (rockets: rocket jumps are free) deals the other player its enemy damage (<see cref="SplitPvp.ExplosionHit"/>).
    /// </summary>
    [HarmonyPatch(typeof(Explosion), "Collide")]
    internal static class ExplosionHitPatch
    {
        private static readonly AccessTools.FieldRef<Explosion, bool> HasHitPlayer = AccessTools.FieldRefAccess<Explosion, bool>("hasHitPlayer");

        private static void Prefix(Explosion __instance, Collider other, out int __state)
        {
            int slot = PlayerContext.Active ? Owners.BodyOf(other) : Owners.None;
            __state = (SplitDamage.Source + 1) | ((slot + 1) << 4);
            if (!PlayerContext.Active)
            {
                return;
            }
            SplitDamage.Source = __instance.enemy ? Owners.None : SplitDamage.OwnerOfDamage(__instance, __instance.sourceWeapon);
            // Whose explosion it is, and whether it had already hit this player, for PvP afterwards.
            __state |= (SplitDamage.Source + 1) << 8;
            if (slot >= 0)
            {
                bool already = SplitDamage.AlreadyHit(__instance, slot);
                HasHitPlayer(__instance) = already;
                if (already)
                {
                    __state |= 1 << 12;
                }
            }
        }

        private static Exception Finalizer(Explosion __instance, Exception __exception, int __state)
        {
            int slot = ((__state >> 4) & 15) - 1;
            if (slot >= 0 && __instance != null)
            {
                bool hit = HasHitPlayer(__instance);
                SplitDamage.SetHit(__instance, slot, hit);
                int owner = ((__state >> 8) & 15) - 1;
                if (hit && (__state & (1 << 12)) == 0 && owner >= 0 && owner != slot && __exception == null)
                {
                    SplitPvp.ExplosionHit(__instance, owner, slot);
                }
            }
            SplitDamage.Source = (__state & 15) - 1;
            return __exception;
        }
    }

    /// <summary>
    /// A shockwave (a stomp, a slam) hits each player once. The one a player's own held slam makes starts out marked
    /// "has hit the player", which is how the game keeps it from ever launching them: it hits neither player.
    /// </summary>
    [HarmonyPatch(typeof(PhysicalShockwave), "CheckCollision")]
    internal static class ShockwaveHitPatch
    {
        private static void Prefix(PhysicalShockwave __instance, Collider col, out int __state)
        {
            __state = PlayerContext.Active ? Owners.BodyOf(col) : Owners.None;
            if (__state < 0)
            {
                return;
            }
            if (!SplitDamage.Tracked(__instance))
            {
                bool harmless = __instance.hasHurtPlayer;
                SplitDamage.SetHit(__instance, PlayerContext.P1, harmless);
                SplitDamage.SetHit(__instance, PlayerContext.P2, harmless);
            }
            __instance.hasHurtPlayer = SplitDamage.AlreadyHit(__instance, __state);
        }

        private static Exception Finalizer(PhysicalShockwave __instance, Exception __exception, int __state)
        {
            if (__state >= 0 && __instance != null)
            {
                SplitDamage.SetHit(__instance, __state, __instance.hasHurtPlayer);
                // Its copies on the other side of a portal read the flag before asking: true only once both are hit.
                __instance.hasHurtPlayer = SplitDamage.AlreadyHit(__instance, PlayerContext.P1) && SplitDamage.AlreadyHit(__instance, PlayerContext.P2);
            }
            return __exception;
        }
    }

    /// <summary>A melee swing remembers the first player it hit; each hit now looks at the player it touched.</summary>
    [HarmonyPatch(typeof(SwingCheck2), "CheckCollision")]
    internal static class SwingHitPatch
    {
        private static readonly AccessTools.FieldRef<SwingCheck2, NewMovement> Player = AccessTools.FieldRefAccess<SwingCheck2, NewMovement>("nmov");

        private static void Prefix(SwingCheck2 __instance, Collider other)
        {
            if (PlayerContext.Active && Owners.BodyOf(other) >= 0)
            {
                Player(__instance) = null;
            }
        }
    }

    /// <summary>A thrown sword's hit lands a moment after it touches a player: on the player it touched.</summary>
    [HarmonyPatch(typeof(ThrownSword), "OnTriggerEnter")]
    internal static class ThrownSwordTouchPatch
    {
        private static void Postfix(ThrownSword __instance, Collider other)
        {
            int slot = PlayerContext.Active ? Owners.BodyOf(other) : Owners.None;
            if (slot >= 0)
            {
                SplitDamage.SetTouched(__instance, slot);
            }
        }
    }

    [HarmonyPatch(typeof(ThrownSword), "RecheckPlayerHit")]
    internal static class ThrownSwordHitPatch
    {
        private static void Prefix(ThrownSword __instance, out int __state)
        {
            __state = SplitDamage.HitPlayer;
            if (PlayerContext.Active)
            {
                SplitDamage.HitPlayer = SplitDamage.TouchedBy(__instance);
            }
        }

        private static Exception Finalizer(Exception __exception, int __state)
        {
            SplitDamage.HitPlayer = __state;
            return __exception;
        }
    }

    /// <summary>
    /// A Hideous Mass spear sticks into the player it touched (it hurts them and slows them, a moment later), not
    /// into the Mass's target.
    /// </summary>
    [HarmonyPatch(typeof(MassSpear), "OnTriggerEnter")]
    internal static class MassSpearTouchPatch
    {
        private static void Postfix(MassSpear __instance, Collider other)
        {
            int slot = PlayerContext.Active ? Owners.BodyOf(other) : Owners.None;
            if (slot >= 0)
            {
                SplitDamage.SetTouched(__instance, slot);
            }
        }
    }

    [HarmonyPatch(typeof(MassSpear), "DelayedPlayerCheck")]
    internal static class MassSpearHitPatch
    {
        private static bool Prefix(MassSpear __instance)
        {
            int slot = PlayerContext.Active ? SplitDamage.TouchedBy(__instance) : Owners.None;
            if (slot < 0)
            {
                return true;
            }
            int previous = PlayerContext.Enter(slot);
            try
            {
                MassSpearOriginal.DelayedPlayerCheck(__instance);
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
            return false;
        }
    }

    /// <summary>The game's own MassSpear.DelayedPlayerCheck, unpatched, so it can run as the player the spear hit.</summary>
    [HarmonyPatch]
    internal static class MassSpearOriginal
    {
        [HarmonyReversePatch]
        [HarmonyPatch(typeof(MassSpear), "DelayedPlayerCheck")]
        public static void DelayedPlayerCheck(MassSpear instance)
        {
            throw new NotImplementedException("replaced by Harmony with MassSpear.DelayedPlayerCheck");
        }
    }

    /// <summary>Damage zones (lava, acid, spikes) hurt each player inside them (<see cref="SplitHurtZones"/>).</summary>
    [HarmonyPatch(typeof(HurtZone), "Enter")]
    internal static class HurtZoneEnterPatch
    {
        private static bool Prefix(HurtZone __instance, Collider other)
        {
            return !PlayerContext.Active || SplitSession.Current == null || other == null || SplitHurtZones.Touched(__instance, other, true);
        }
    }

    [HarmonyPatch(typeof(HurtZone), "Exit")]
    internal static class HurtZoneExitPatch
    {
        private static bool Prefix(HurtZone __instance, Collider other)
        {
            return !PlayerContext.Active || SplitSession.Current == null || other == null || SplitHurtZones.Touched(__instance, other, false);
        }
    }

    [HarmonyPatch(typeof(HurtZone), "FixedUpdate")]
    internal static class HurtZoneStepPatch
    {
        private static bool Prefix(HurtZone __instance)
        {
            if (!PlayerContext.Active || SplitSession.Current == null)
            {
                return true;
            }
            SplitHurtZones.FixedUpdate(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(HurtZone), "OnDisable")]
    internal static class HurtZoneDisablePatch
    {
        private static void Postfix(HurtZone __instance)
        {
            SplitHurtZones.Disabled(__instance);
        }
    }

    /// <summary>The game's own HurtZone.FixedUpdate, unpatched, so it can run once per player.</summary>
    [HarmonyPatch]
    internal static class HurtZoneOriginal
    {
        [HarmonyReversePatch]
        [HarmonyPatch(typeof(HurtZone), "FixedUpdate")]
        public static void FixedUpdate(HurtZone instance)
        {
            throw new NotImplementedException("replaced by Harmony with HurtZone.FixedUpdate");
        }
    }

    /// <summary>Flames remember when they last burned each player, not "the player" (<see cref="SplitHurtZones"/>).</summary>
    [HarmonyPatch(typeof(HurtCooldownCollection), nameof(HurtCooldownCollection.TryHurtCheckPlayer))]
    internal static class FlameCooldownPatch
    {
        private static bool Prefix(HurtCooldownCollection __instance, bool autoUpdate, ref bool __result)
        {
            if (!PlayerContext.Active)
            {
                return true;
            }
            __result = SplitHurtZones.TryHurtPlayer(__instance, autoUpdate);
            return false;
        }
    }

    [HarmonyPatch(typeof(HurtCooldownCollection), nameof(HurtCooldownCollection.ResetPlayerCooldown))]
    internal static class FlameCooldownResetPatch
    {
        private static void Postfix(HurtCooldownCollection __instance)
        {
            SplitHurtZones.ResetPlayerCooldown(__instance);
        }
    }

    /// <summary>
    /// A shot an enemy fired (at either player) that a player punches back becomes that player's: its hits, kills
    /// and style are theirs, and friendly fire treats it as theirs.
    /// </summary>
    [HarmonyPatch]
    internal static class ParriedShotPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Punch), "ParryProjectile");
            yield return AccessTools.Method(typeof(Cannonball), nameof(Cannonball.Launch));
        }

        private static void Postfix(object[] __args, object __instance)
        {
            if (!PlayerContext.Active || PlayerContext.Actor != PlayerContext.ActorKind.Player)
            {
                return;
            }
            Component shot = __instance as Cannonball ?? (__args.Length > 0 ? __args[0] as Component : null);
            if (shot == null)
            {
                return;
            }
            Owners.MarkSpawned(shot.gameObject, PlayerContext.Current, true);
            if (PlayerContext.Current == PlayerContext.P2)
            {
                ContextPatcher.PatchTypesUnder(shot.gameObject);
            }
        }
    }

    /// <summary>
    /// The "enemy and boss health" option: on Double, every enemy and boss takes twice the damage to kill. It scales
    /// the game's own health buff (the one radiance uses), which the game recomputes every frame and divides all
    /// damage by, so boss bars simply go down at half speed.
    /// </summary>
    [HarmonyPatch(typeof(EnemyIdentifier), "UpdateModifiers")]
    internal static class EnemyHealthOptionPatch
    {
        private static void Postfix(EnemyIdentifier __instance)
        {
            if (PlayerContext.Active)
            {
                __instance.totalHealthModifier *= SplitOptions.EnemyHealthMultiplier;
            }
        }
    }

    /// <summary>
    /// Remembers the enemy hit and how hard while its damage is dealt, so <see cref="DoubleHealthBloodPatch"/> can
    /// give the blood the size the hit would have had at normal health.
    /// </summary>
    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.DeliverDamage))]
    internal static class DoubleHealthHitPatch
    {
        private static void Prefix(EnemyIdentifier __instance, GameObject target, float multiplier, float critMultiplier, bool ignoreTotalDamageTakenMultiplier, out bool __state)
        {
            __state = false;
            if (PlayerContext.Active && SplitOptions.EnemyHealthMultiplier > 1f)
            {
                DoubleHealthBlood.Push(__instance, target, multiplier, critMultiplier, ignoreTotalDamageTakenMultiplier);
                __state = true;
            }
        }

        private static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                DoubleHealthBlood.Pop();
            }
            return __exception;
        }
    }

    /// <summary>
    /// The DOUBLE enemy health option divides every hit by two (<see cref="EnemyHealthOptionPatch"/>), and each enemy
    /// picks its blood from the divided hit: anything under one point of damage only makes the smallest spray (10 blood
    /// instead of 20-50). So enemies barely bled on DOUBLE, and a revive (blood collected) took several times as long.
    /// A small spray from a hit that would have made a full one at normal health is made full again.
    /// </summary>
    [HarmonyPatch(typeof(BloodsplatterManager), nameof(BloodsplatterManager.GetGore),
        new[] { typeof(GoreType), typeof(bool), typeof(bool), typeof(bool), typeof(EnemyIdentifier), typeof(bool) })]
    internal static class DoubleHealthBloodPatch
    {
        private static void Prefix(ref GoreType got, bool isSandified, bool isBlessed, EnemyIdentifier eid)
        {
            if (got == GoreType.Small && !isSandified && !isBlessed && eid != null && PlayerContext.Active)
            {
                got = DoubleHealthBlood.FullSize(eid, got);
            }
        }
    }
}
