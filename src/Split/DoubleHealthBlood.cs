using System.Collections.Generic;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Keeps the DOUBLE enemy health option from shrinking blood. The game picks a hit's blood from its damage after
    /// health buffs: under one point it's the smallest spray, from one point up a full one (head, limb or body, by
    /// where it hit). DOUBLE halves that damage, so most body and limb hits fell under one point. This works out what
    /// the hit would have done at normal health, the way the game's enemies do: the weapon's damage, times the
    /// enemy's damage-taken multiplier, divided by its own health buffs, times 1 + crit for the head and 1 + crit / 2
    /// for limbs.
    /// </summary>
    internal static class DoubleHealthBlood
    {
        private struct Hit
        {
            public EnemyIdentifier Enemy;
            public GameObject Target;
            public float Multiplier;
            public float Crit;
            public bool IgnoreTaken;
        }

        // Hits can nest (a hit that sets off an explosion that hits again), so the latest is on top.
        private static readonly List<Hit> Hits = new List<Hit>();

        public static void Push(EnemyIdentifier enemy, GameObject target, float multiplier, float crit, bool ignoreTaken)
        {
            Hits.Add(new Hit { Enemy = enemy, Target = target, Multiplier = multiplier, Crit = crit, IgnoreTaken = ignoreTaken });
        }

        public static void Pop()
        {
            if (Hits.Count > 0)
            {
                Hits.RemoveAt(Hits.Count - 1);
            }
        }

        /// <summary>The blood a hit on this enemy would have made at normal health, or <paramref name="got"/> as it was.</summary>
        public static GoreType FullSize(EnemyIdentifier enemy, GoreType got)
        {
            if (Hits.Count == 0)
            {
                return got;
            }
            Hit hit = Hits[Hits.Count - 1];
            if ((object)hit.Enemy != enemy || hit.Target == null || enemy.hitter == "explosion" || enemy.hitter == "fire")
            {
                return got;
            }
            float ours = SplitOptions.EnemyHealthMultiplier;
            float health = enemy.totalHealthModifier / ours;
            if (ours <= 1f || health <= 0f)
            {
                return got;
            }
            float damage = hit.Multiplier * (hit.IgnoreTaken ? 1f : enemy.totalDamageTakenMultiplier) / health;
            bool head = hit.Target.CompareTag("Head");
            bool limb = !head && (hit.Target.CompareTag("Limb") || hit.Target.CompareTag("EndLimb"));
            damage *= 1f + (head ? 1f : limb ? 0.5f : 0f) * hit.Crit;
            if (damage < 1f)
            {
                return got;
            }
            return head ? GoreType.Head : limb ? GoreType.Limb : GoreType.Body;
        }
    }
}
