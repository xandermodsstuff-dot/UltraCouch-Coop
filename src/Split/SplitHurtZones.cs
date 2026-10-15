using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Damage zones (lava, acid, spikes, saws) and flames with two players. A hurt zone counts "players inside" in
    /// one number and hurts the one player it remembered when it started, so player 2 standing in lava hurt player 1.
    /// Flames keep one "burned the player recently" timer, so with both players in a flame only one was ever burned.
    /// Here player 1 keeps the zone's own fields and player 2 gets a copy; the zone's damage step runs once for each
    /// player inside, as that player. Flame timers are kept per player.
    /// </summary>
    internal static class SplitHurtZones
    {
        /// <summary>Player 2's copy of a zone's player fields.</summary>
        private sealed class Player2State
        {
            public int Inside;
            public float Cooldown;
            public bool IgnoringDash;
        }

        private static readonly AccessTools.FieldRef<HurtZone, int> HurtingPlayer = AccessTools.FieldRefAccess<HurtZone, int>("hurtingPlayer");
        private static readonly AccessTools.FieldRef<HurtZone, float> PlayerHurtCooldown = AccessTools.FieldRefAccess<HurtZone, float>("playerHurtCooldown");
        private static readonly AccessTools.FieldRef<HurtZone, bool> IgnoringDash = AccessTools.FieldRefAccess<HurtZone, bool>("ignoringDash");
        private static readonly AccessTools.FieldRef<HurtZone, NewMovement> ZonePlayer = AccessTools.FieldRefAccess<HurtZone, NewMovement>("newMovement");
        private static readonly AccessTools.FieldRef<HurtZone, List<HurtZoneEnemyTracker>> ZoneEnemies = AccessTools.FieldRefAccess<HurtZone, List<HurtZoneEnemyTracker>>("enemies");

        private static readonly Dictionary<HurtZone, Player2State> Player2 = new Dictionary<HurtZone, Player2State>();
        private static readonly List<HurtZoneEnemyTracker> NoEnemies = new List<HurtZoneEnemyTracker>();

        // Per flame (cooldown collection), when each player was last burned.
        private static readonly ConditionalWeakTable<HurtCooldownCollection, float[]> Burned = new ConditionalWeakTable<HurtCooldownCollection, float[]>();

        public static void End()
        {
            Player2.Clear();
        }

        /// <summary>Who's inside a zone, for the test bridge.</summary>
        public static int[] Inside(HurtZone zone)
        {
            return new[] { HurtingPlayer(zone), Player2.TryGetValue(zone, out Player2State state) ? state.Inside : 0 };
        }

        /// <summary>A player touching a zone: player 2 is counted in their own copy (player 1 as the game does).</summary>
        public static bool Touched(HurtZone zone, Collider other, bool entering)
        {
            if (zone.affected == AffectedSubjects.EnemiesOnly || !other.CompareTag("Player") || Owners.BodyOf(other) != PlayerContext.P2)
            {
                return true;
            }
            Player2State state = For(zone);
            if (entering)
            {
                state.Inside++;
            }
            else if (state.Inside > 0)
            {
                state.Inside--;
            }
            return false;
        }

        /// <summary>
        /// The zone's physics step: once for player 1 (with the zone's own fields, and the enemies in it), then, if
        /// player 2 is inside or cooling down, once more for player 2 with their copy and no enemies, so enemies
        /// aren't hurt twice. Both run as their player.
        /// </summary>
        public static void FixedUpdate(HurtZone zone)
        {
            SplitSession session = SplitSession.Current;
            ZonePlayer(zone) = session.P1.Movement;
            int previous = PlayerContext.Enter(PlayerContext.P1);
            try
            {
                HurtZoneOriginal.FixedUpdate(zone);
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
            if (!Player2.TryGetValue(zone, out Player2State state) || (state.Inside == 0 && state.Cooldown <= 0f && !(zone.ignoreDashingPlayer && !zone.trigger)))
            {
                return;
            }
            int inside = HurtingPlayer(zone);
            float cooldown = PlayerHurtCooldown(zone);
            bool ignoring = IgnoringDash(zone);
            List<HurtZoneEnemyTracker> enemies = ZoneEnemies(zone);
            HurtingPlayer(zone) = state.Inside;
            PlayerHurtCooldown(zone) = state.Cooldown;
            IgnoringDash(zone) = state.IgnoringDash;
            ZonePlayer(zone) = session.P2.Movement;
            ZoneEnemies(zone) = NoEnemies;
            previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                HurtZoneOriginal.FixedUpdate(zone);
            }
            finally
            {
                PlayerContext.Exit(previous);
                state.Inside = HurtingPlayer(zone);
                state.Cooldown = PlayerHurtCooldown(zone);
                state.IgnoringDash = IgnoringDash(zone);
                HurtingPlayer(zone) = inside;
                PlayerHurtCooldown(zone) = cooldown;
                IgnoringDash(zone) = ignoring;
                ZonePlayer(zone) = session.P1.Movement;
                ZoneEnemies(zone) = enemies;
                NoEnemies.Clear();
            }
        }

        public static void Disabled(HurtZone zone)
        {
            if (Player2.TryGetValue(zone, out Player2State state))
            {
                state.Inside = 0;
            }
        }

        /// <summary>A flame's "burned the player recently" check, for the player it's touching now.</summary>
        public static bool TryHurtPlayer(HurtCooldownCollection flame, bool autoUpdate)
        {
            float[] last = Burned.GetValue(flame, _ => new[] { float.NegativeInfinity, float.NegativeInfinity });
            int slot = PlayerContext.Current;
            if (Time.time - last[slot] < 0.5f)
            {
                return false;
            }
            if (autoUpdate)
            {
                last[slot] = Time.time;
            }
            return true;
        }

        public static void ResetPlayerCooldown(HurtCooldownCollection flame)
        {
            Burned.Remove(flame);
        }

        private static Player2State For(HurtZone zone)
        {
            if (!Player2.TryGetValue(zone, out Player2State state))
            {
                state = new Player2State();
                Player2[zone] = state;
            }
            return state;
        }
    }
}
