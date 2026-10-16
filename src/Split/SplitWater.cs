using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Water with two players. The game's pools and its electricity-in-water code think of one player in the water
    /// (patches in LevelPatches.cs); here is who's actually in which pool, from each player's own list of the waters
    /// they touch (<c>NewMovement.touchingWaters</c>).
    /// </summary>
    internal static class SplitWater
    {
        /// <summary>Players a zap still has to shock after the game's own code shocked one of them.</summary>
        public static int ZapSecond;

        /// <summary>Whether any player touches <paramref name="water"/>.</summary>
        public static bool AnyPlayerIn(Water water)
        {
            return PlayersIn(water, null) != 0;
        }

        /// <summary>The players (as a bit mask) touching <paramref name="water"/>, or any water the enemy touches.</summary>
        public static int PlayersIn(Water water, EnemyIdentifier enemy)
        {
            SplitSession session = SplitSession.Current;
            if (session == null)
            {
                return 0;
            }
            int mask = 0;
            foreach (PlayerRig rig in session.Rigs)
            {
                NewMovement nm = rig?.Movement;
                if (nm == null || nm.dead)
                {
                    continue;
                }
                bool inIt = water != null && nm.touchingWaters.Contains(water);
                if (!inIt && enemy != null)
                {
                    foreach (Water touched in enemy.touchingWaters)
                    {
                        if (touched != null && nm.touchingWaters.Contains(touched))
                        {
                            inIt = true;
                            break;
                        }
                    }
                }
                if (inIt)
                {
                    mask |= 1 << rig.Slot;
                }
            }
            return mask;
        }

        /// <summary>A zap's shock for one player, as the game gives it (50 damage, a spark at them).</summary>
        public static void Shock(int slot, Vector3 from)
        {
            PlayerRig rig = SplitSession.Current?.Rigs[slot];
            if (rig?.Movement == null || rig.Movement.dead)
            {
                return;
            }
            int previous = PlayerContext.Enter(slot);
            try
            {
                NewMovement nm = rig.Movement;
                nm.GetHurt(50, invincible: true, 1f, explosion: false, instablack: false, 1f);
                DefaultReferenceManager refs = MonoSingleton<DefaultReferenceManager>.Instance;
                if (refs != null)
                {
                    LineRenderer line = Object.Instantiate(refs.electricLine, Vector3.Lerp(from, nm.transform.position, 0.5f), Quaternion.identity);
                    line.SetPosition(0, from);
                    line.SetPosition(1, nm.transform.position);
                    Object.Instantiate(refs.zapImpactParticle, nm.transform.position, Quaternion.identity);
                }
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
        }
    }
}
