using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Teleports (PLAN.md 3.11).
    /// <list type="bullet">
    /// <item>A level teleport (a level script moving "the player" to the next part of the level) moves both players:
    /// the other one lands next to them.</item>
    /// <item>A teleport trigger a player walks into (an endless corridor, a pit that drops you somewhere) moves only
    /// that player; the other walks into it themselves.</item>
    /// <item>Out of bounds moves only the player who fell: next to their partner when the partner is standing
    /// somewhere safe, else where the game would put them (the checkpoint).</item>
    /// </list>
    /// </summary>
    internal static class SplitTeleports
    {
        /// <summary>Teleports by a level script that moved a player away from where they were.</summary>
        public static int LevelTeleports { get; private set; }

        /// <summary>Falls out of bounds that put the player next to their partner.</summary>
        public static int OutOfBoundsToPartner { get; private set; }

        /// <summary>Distance that counts as "moved" (anything less is a nudge, not a teleport).</summary>
        private const float Moved = 3f;

        public static void Begin()
        {
            LevelTeleports = 0;
            OutOfBoundsToPartner = 0;
        }

        /// <summary>A level script moved player <paramref name="slot"/> from <paramref name="before"/>: the other one follows.</summary>
        public static void LevelMoved(int slot, Vector3 before)
        {
            SplitSession session = SplitSession.Current;
            if (session == null || slot < 0)
            {
                return;
            }
            PlayerRig moved = session.Rigs[slot];
            PlayerRig other = session.Rigs[1 - slot];
            if (Vector3.Distance(moved.Movement.transform.position, before) < Moved || other.Movement.dead || !other.Movement.gameObject.activeInHierarchy)
            {
                return;
            }
            // Only once this frame's physics knows where the moved player is.
            Physics.SyncTransforms();
            SplitRegroup.MoveTo(other, SplitDeath.SpotBeside(moved, other), moved.MainCamera.transform.eulerAngles.y);
            SplitRooms.MovedNextTo(other.Slot, slot);
            LevelTeleports++;
            Plugin.Log.LogInfo($"Teleports: the level moved player {slot + 1}; player {other.Slot + 1} came along");
        }

        /// <summary>
        /// Player <paramref name="slot"/> fell out of bounds and the game moved them back from <paramref name="before"/>.
        /// If their partner is standing on solid ground (alive, playing), they go next to the partner instead.
        /// </summary>
        public static void FellOut(int slot, Vector3 before)
        {
            SplitSession session = SplitSession.Current;
            if (session == null || slot < 0)
            {
                return;
            }
            PlayerRig fell = session.Rigs[slot];
            PlayerRig partner = session.Rigs[1 - slot];
            NewMovement p = partner.Movement;
            if (Vector3.Distance(fell.Movement.transform.position, before) < Moved || fell.Movement.dead)
            {
                return;
            }
            if (p.dead || !p.activated || p.levelOver || !p.gameObject.activeInHierarchy || p.gc == null || !p.gc.onGround)
            {
                Plugin.Log.LogInfo($"Teleports: player {slot + 1} fell out of bounds; back where the game puts them (player {partner.Slot + 1} isn't standing anywhere safe)");
                return;
            }
            Physics.SyncTransforms();
            SplitRegroup.MoveTo(fell, SplitDeath.SpotBeside(partner, fell), partner.MainCamera.transform.eulerAngles.y);
            OutOfBoundsToPartner++;
            SplitArenas.JoinedPartner(slot, partner.Slot);
            SplitRooms.MovedNextTo(slot, partner.Slot);
            Plugin.Log.LogInfo($"Teleports: player {slot + 1} fell out of bounds; back next to player {partner.Slot + 1}");
        }
    }
}
