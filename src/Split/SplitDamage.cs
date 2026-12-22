using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Which player an attack hurts. Touch attacks already act for the player touched. This class
    /// covers the rest:
    /// <list type="bullet">
    /// <item>Ray attacks (enemy revolver beams, continuous lasers, the primes' dive attacks) check "did I hit the
    /// player?" and then hurt their target. While such code runs, the player its ray actually hit is remembered
    /// (<see cref="HitPlayer"/>) and the damage goes to them.</item>
    /// <item>Friendly fire: while a player's explosion is hitting someone, <see cref="Source"/> is that player; the
    /// other player isn't hurt unless friendly fire or PvP is on. Your own explosions still hurt you.</item>
    /// <item>Explosions and shockwaves that only ever hit "the player" once now hit each player once.</item>
    /// </list>
    /// </summary>
    internal static class SplitDamage
    {
        /// <summary>The player a ray attack hit, while its code runs; -1 when none.</summary>
        public static int HitPlayer = Owners.None;

        /// <summary>The player whose weapon is doing the damage right now (their explosion); -1 when not a player's.</summary>
        public static int Source = Owners.None;

        // Per attack object, which players it already hit (bit mask), for attacks that remember one "hit the player".
        private static readonly Dictionary<int, int> HitMasks = new Dictionary<int, int>();

        // Per thrown object (sword, spear), the player it touched, for the delayed hit that follows.
        private static readonly Dictionary<int, int> Touched = new Dictionary<int, int>();

        /// <summary>
        /// "Hit" names the game gives a hit on an enemy, for hits that come from a player even when no weapon is
        /// named (punches, parried shots, coins...). Enemy, fire and environment hits aren't here.
        /// </summary>
        private static readonly HashSet<string> PlayerHitters = new HashSet<string>
        {
            "punch", "heavypunch", "revolver", "hook", "projectile", "ground slam", "coin", "cannonball", "zapper",
            "terminalvelocity", "shotgunzone", "sawblade", "railcannon", "nail", "harpoon", "hammerzone", "hammer",
            "drillpunch", "drill", "chainsawzone", "chainsawprojectile", "aftershock", "breaker", "shotgun", "chainsaw",
        };

        public static void End()
        {
            HitPlayer = Owners.None;
            Source = Owners.None;
            HitMasks.Clear();
            Touched.Clear();
        }

        public static bool IsPlayerHitter(string hitter)
        {
            return hitter != null && PlayerHitters.Contains(hitter);
        }

        /// <summary>Replaces GameObject.CompareTag in ray attacks: a "Player" match remembers which player was hit.</summary>
        public static bool CompareTag(GameObject gameObject, string tag)
        {
            bool match = gameObject.CompareTag(tag);
            if (match && PlayerContext.Active && tag == "Player")
            {
                int slot = Owners.BodyOf(gameObject);
                if (slot >= 0)
                {
                    HitPlayer = slot;
                }
            }
            return match;
        }

        /// <summary>
        /// Replaces "==" in ray attacks that ask "is what I hit the player?" by comparing with the one player object:
        /// either player's V1 counts as "the player", and the one hit is remembered. Any other comparison is unchanged.
        /// </summary>
        public static bool SamePlayer(Object a, Object b)
        {
            bool equal = a == b;
            if (!PlayerContext.Active || a == null || b == null)
            {
                return equal;
            }
            int slotA = RootSlot(a);
            if (slotA >= 0 && (equal || RootSlot(b) >= 0))
            {
                HitPlayer = slotA;
                return true;
            }
            return equal;
        }

        /// <summary>The player whose V1 object (the one with NewMovement) this is, or -1.</summary>
        private static int RootSlot(Object obj)
        {
            SplitSession session = SplitSession.Current;
            GameObject go = obj as GameObject ?? (obj as Component)?.gameObject;
            if (session == null || go == null)
            {
                return Owners.None;
            }
            foreach (PlayerRig rig in session.Rigs)
            {
                if (rig.Root == go)
                {
                    return rig.Slot;
                }
            }
            return Owners.None;
        }

        /// <summary>
        /// The player who owns an explosion (or other damaging object): the owner of the weapon it names, or the
        /// player who spawned it. -1 for enemies' and the level's.
        /// </summary>
        public static int OwnerOfDamage(Component damager, GameObject sourceWeapon)
        {
            SplitOwner owner = sourceWeapon != null ? Owners.OwnerOf(sourceWeapon.transform) : null;
            if ((object)owner == null)
            {
                owner = Owners.OwnerOf(damager);
            }
            return (object)owner != null && !owner.FollowsTarget ? owner.Slot : Owners.None;
        }

        /// <summary>
        /// Before NewMovement.GetHurt: false to drop or redirect the damage. Friendly fire off drops a player's
        /// explosion hitting the other player; a ray attack that hit the other player hurts them instead.
        /// </summary>
        public static bool BeforeHurt(NewMovement player, int damage, bool invincible, float scoreLossMultiplier, bool explosion, bool instablack, float hardDamageMultiplier, bool ignoreInvincibility)
        {
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null)
            {
                return true;
            }
            int hurt = Owners.BodyOf(player);
            if (hurt < 0)
            {
                return true;
            }
            // PvP includes friendly fire: the other player's explosions hurt.
            if (Source >= 0 && Source != hurt && !ModConfig.FriendlyFire.Value && !SplitOptions.Pvp)
            {
                return false;
            }
            if (HitPlayer >= 0 && HitPlayer != hurt)
            {
                NewMovement other = session.Rigs[HitPlayer].Movement;
                if (other != null)
                {
                    other.GetHurt(damage, invincible, scoreLossMultiplier, explosion, instablack, hardDamageMultiplier, ignoreInvincibility);
                }
                return false;
            }
            return true;
        }

        /// <summary>Whether an attack already hit this player (for attacks that keep one "hit the player" flag).</summary>
        public static bool AlreadyHit(Object attack, int slot)
        {
            return HitMasks.TryGetValue(attack.GetInstanceID(), out int mask) && (mask & (1 << slot)) != 0;
        }

        public static void SetHit(Object attack, int slot, bool hit)
        {
            int id = attack.GetInstanceID();
            HitMasks.TryGetValue(id, out int mask);
            HitMasks[id] = hit ? mask | (1 << slot) : mask & ~(1 << slot);
            if (HitMasks.Count > 4096)
            {
                // Attacks live a few seconds; forgetting old ones at worst lets one hit a player a second time.
                HitMasks.Clear();
            }
        }

        /// <summary>Whether <see cref="SetHit"/> was ever called for this attack.</summary>
        public static bool Tracked(Object attack)
        {
            return HitMasks.ContainsKey(attack.GetInstanceID());
        }

        /// <summary>A thrown sword or spear touched a player; its hit lands a moment later.</summary>
        public static void SetTouched(Object thrown, int slot)
        {
            Touched[thrown.GetInstanceID()] = slot;
        }

        public static int TouchedBy(Object thrown)
        {
            return Touched.TryGetValue(thrown.GetInstanceID(), out int slot) ? slot : Owners.None;
        }
    }
}
