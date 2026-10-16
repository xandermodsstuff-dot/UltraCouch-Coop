using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Both players carry the same arsenal (PLAN.md 3.5: the loadout is shared). The game rebuilds "the player's"
    /// weapons or arms when one is picked up, bought or equipped at a shop terminal, or forced by the level, and only
    /// for whoever did it (or whoever a shop terminal first saw), so the other player only got it at the next
    /// restart. Here the partner's arsenal is rebuilt right after, from the same (shared) settings.
    /// </summary>
    internal static class SplitLoadout
    {
        private static readonly AccessTools.FieldRef<FistControl, InputManager> FistInput = AccessTools.FieldRefAccess<FistControl, InputManager>("inman");

        private static bool mirroring;

        /// <summary>True while a FistControl runs its own Start (its first build of the arms isn't a change).</summary>
        public static int FistStarting;

        public static int Mirrored { get; private set; }

        public static void Begin()
        {
            Mirrored = 0;
            FistStarting = 0;
            mirroring = false;
        }

        /// <summary>A player's weapons were rebuilt: rebuild the partner's too.</summary>
        public static void WeaponsReset(GunSetter source, bool firstTime)
        {
            if (mirroring || firstTime || !PlayerContext.Active || !TryPartner(source, out PlayerRig partner))
            {
                return;
            }
            GunSetter target = partner.Root.GetComponentInChildren<GunSetter>(true);
            if (target == null || target == source)
            {
                return;
            }
            target.forcedLoadout = source.forcedLoadout;
            if (target.gunc == null)
            {
                // Never started: in a level that starts unarmed (0-1) it's switched off until a weapon is picked up.
                // The pickup switched the other player's on and rebuilt it; the same happens here.
                if (!source.enabled)
                {
                    return;
                }
                target.gunc = target.GetComponent<GunControl>();
                target.enabled = true;
            }
            Mirror(partner, () =>
            {
                GunControl gun = target.gunc;
                bool holding = gun.activated && !gun.noWeapons;
                target.ResetWeapons();
                // The weapon in their hands was just replaced: draw its new copy, unless their gun is put away
                // (in a shop, at the level end).
                if (holding && !gun.noWeapons && (gun.currentWeapon == null || !gun.allWeapons.Contains(gun.currentWeapon)))
                {
                    gun.currentWeapon = null;
                    gun.YesWeapon();
                }
            });
            Plugin.Log.LogInfo($"Loadout: player {partner.Slot + 1}'s weapons rebuilt to match player {2 - partner.Slot}'s");
        }

        /// <summary>A player's arms were rebuilt: rebuild the partner's too.</summary>
        public static void FistsReset(FistControl source)
        {
            if (mirroring || FistStarting > 0 || !PlayerContext.Active || !TryPartner(source, out PlayerRig partner))
            {
                return;
            }
            FistControl target = partner.Root.GetComponentInChildren<FistControl>(true);
            if (target == null || target == source)
            {
                return;
            }
            target.forcedLoadout = source.forcedLoadout;
            if (FistInput(target) == null)
            {
                return;
            }
            Mirror(partner, target.ResetFists);
            Plugin.Log.LogInfo($"Loadout: player {partner.Slot + 1}'s arms rebuilt to match player {2 - partner.Slot}'s");
        }

        private static bool TryPartner(Component source, out PlayerRig partner)
        {
            partner = null;
            SplitSession session = SplitSession.Current;
            int slot = Owners.BodyOf(source);
            if (session == null || slot < 0)
            {
                return false;
            }
            partner = session.Rigs[1 - slot];
            return partner?.Root != null;
        }

        private static void Mirror(PlayerRig partner, System.Action rebuild)
        {
            mirroring = true;
            int previous = PlayerContext.Enter(partner.Slot);
            try
            {
                rebuild();
                Mirrored++;
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError($"Loadout: couldn't rebuild player {partner.Slot + 1}'s arsenal: {e}");
            }
            finally
            {
                PlayerContext.Exit(previous);
                mirroring = false;
            }
        }
    }
}
