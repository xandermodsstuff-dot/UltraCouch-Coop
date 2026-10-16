using System.Linq;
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

        /// <summary>
        /// Weapon builders this class switched on and built before their own first frame: their Start would build
        /// them again and throw away what the pickup just added.
        /// </summary>
        public static readonly System.Collections.Generic.HashSet<GunSetter> Prebuilt = new System.Collections.Generic.HashSet<GunSetter>();

        public static void Begin()
        {
            Mirrored = 0;
            FistStarting = 0;
            mirroring = false;
            Prebuilt.Clear();
            Pending.Clear();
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
                Prebuilt.Add(target);
            }
            Mirror(partner, () =>
            {
                GunControl gun = target.gunc;
                bool holding = gun.activated && !gun.noWeapons;
                bool unarmed = gun.noWeapons;
                target.ResetWeapons();
                // The weapon in their hands was just replaced: draw its new copy, unless their gun is put away
                // (in a shop, at the level end).
                if (holding && !gun.noWeapons && (gun.currentWeapon == null || !gun.allWeapons.Contains(gun.currentWeapon)))
                {
                    gun.currentWeapon = null;
                    gun.YesWeapon();
                }
                else if (unarmed && !gun.noWeapons && gun.activated)
                {
                    // Their first weapons (a level that starts unarmed): one goes in their hands, as the picker's does.
                    if (gun.currentSlotIndex < 1 || gun.currentSlotIndex > gun.slots.Count || gun.slots[gun.currentSlotIndex - 1].Count == 0)
                    {
                        gun.currentSlotIndex = gun.slots.FindIndex(slot => slot.Count > 0) + 1;
                        gun.currentVariationIndex = 0;
                    }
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

        private static readonly AccessTools.FieldRef<WeaponPickUp, int> PickupSlot = AccessTools.FieldRefAccess<WeaponPickUp, int>("tempSlot");

        private struct PendingPickup
        {
            public GameObject Weapon;
            public int Slot;
            public int Picker;
            public int Frame;
        }

        private static readonly System.Collections.Generic.List<PendingPickup> Pending = new System.Collections.Generic.List<PendingPickup>();

        /// <summary>
        /// A weapon pickup ran for <paramref name="picker"/>. Most rebuild the arsenal from the save, and the partner's
        /// follows (above). Some also hand the picker a copy of the pickup's own weapon, which no rebuild makes (and a
        /// weapon builder's first frame may throw away again). Two frames later, once that has settled, the partner
        /// gets a copy too if the picker still has one.
        /// </summary>
        public static void PickedUp(WeaponPickUp pickup, int picker)
        {
            if (SplitSession.Current == null || picker < 0 || pickup.arm || pickup.weapon == null)
            {
                return;
            }
            Pending.Add(new PendingPickup { Weapon = pickup.weapon, Slot = PickupSlot(pickup), Picker = picker, Frame = Time.frameCount + 2 });
        }

        /// <summary>Every frame: hands out the pickup copies that are due.</summary>
        public static void Tick()
        {
            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                if (Time.frameCount < Pending[i].Frame)
                {
                    continue;
                }
                PendingPickup due = Pending[i];
                Pending.RemoveAt(i);
                GiveCopy(due);
            }
        }

        private static void GiveCopy(PendingPickup due)
        {
            SplitSession session = SplitSession.Current;
            PlayerRig picker = session?.Rigs[due.Picker];
            PlayerRig partner = session?.Rigs[1 - due.Picker];
            GunControl pickerGun = picker?.Root != null ? picker.Root.GetComponentInChildren<GunControl>(true) : null;
            GunControl gun = partner?.Root != null ? partner.Root.GetComponentInChildren<GunControl>(true) : null;
            if (due.Weapon == null || pickerGun == null || gun == null || due.Slot < 0 || due.Slot >= gun.slots.Count || due.Slot >= pickerGun.slots.Count)
            {
                return;
            }
            string copyName = due.Weapon.name + "(Clone)";
            if (!pickerGun.slots[due.Slot].Any(w => w != null && w.name == copyName) || gun.slots[due.Slot].Any(w => w != null && w.name == copyName))
            {
                return;
            }
            bool emptyHanded = gun.noWeapons || gun.currentWeapon == null;
            Mirror(partner, () =>
            {
                GameObject copy = Object.Instantiate(due.Weapon, gun.transform);
                gun.slots[due.Slot].Add(copy);
                gun.noWeapons = false;
                gun.UpdateWeaponList();
                if (emptyHanded)
                {
                    gun.ForceWeapon(due.Weapon);
                }
                else
                {
                    copy.SetActive(false);
                }
            });
            Plugin.Log.LogInfo($"Loadout: player {partner.Slot + 1} got their own {due.Weapon.name} (player {due.Picker + 1} picked it up)");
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
