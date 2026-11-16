using HarmonyLib;
using ULTRAKILL.Cheats;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The Sandbox with two players. Its spawner arm is a cheat that builds arms for "the player" only, and its spawn
    /// menu (one, on the shared screen) hands what's picked to that cheat. In split-screen:
    /// <list type="bullet">
    /// <item>Player 2 gets their own spawner arms (a second copy of the cheat, switched on and off with the game's).</item>
    /// <item>The spawn menu belongs to whoever opened it: their device moves through it, their pause button closes it,
    /// and what they pick goes to their own arm.</item>
    /// <item>The menu stops both players while it's open (it covers the whole screen), as the pause menu does.</item>
    /// <item>The cheat menu is owned by whoever opened it (their device moves through it).</item>
    /// </list>
    /// </summary>
    internal static class SplitSandbox
    {
        private static readonly AccessTools.FieldRef<OptionsManager, NewMovement> FreezeMovement = AccessTools.FieldRefAccess<OptionsManager, NewMovement>("nm");
        private static readonly AccessTools.FieldRef<OptionsManager, GunControl> FreezeGuns = AccessTools.FieldRefAccess<OptionsManager, GunControl>("gc");
        private static readonly AccessTools.FieldRef<OptionsManager, FistControl> FreezeFists = AccessTools.FieldRefAccess<OptionsManager, FistControl>("fc");
        private static readonly AccessTools.FieldRef<OptionsManager, bool> PreviousWeaponState = AccessTools.FieldRefAccess<OptionsManager, bool>("previousWeaponState");

        private static SummonSandboxArm player2Arms;
        private static bool busy;
        private static bool freezing;
        private static readonly bool[] FrozenWithWeapon = new bool[2];
        private static readonly bool[] Frozen = new bool[2];
        private static int armUser = Owners.None;
        private static int armUserFrame = -1;

        /// <summary>Who has the spawn menu open, or -1.</summary>
        public static int MenuOwner { get; private set; } = Owners.None;

        /// <summary>For the test bridge: player 2's copy of the spawner-arm cheat.</summary>
        public static SummonSandboxArm Player2Arms => player2Arms;

        public static void Begin(SplitSession session)
        {
            player2Arms = null;
            MenuOwner = Owners.None;
            armUser = Owners.None;
            Frozen[0] = Frozen[1] = false;
            SummonSandboxArm main = MainArms();
            if (main != null && main.IsActive)
            {
                // The Sandbox hands out the spawner arm as it starts, before player 2 existed.
                Player2ArmsOn(MonoSingleton<CheatsManager>.Instance);
            }
        }

        public static void End()
        {
            player2Arms = null;
            MenuOwner = Owners.None;
            busy = false;
            freezing = false;
        }

        private static SummonSandboxArm MainArms()
        {
            CheatsManager cheats = MonoSingleton<CheatsManager>.Instance;
            return cheats != null ? cheats.GetCheatInstance<SummonSandboxArm>() : null;
        }

        /// <summary>The copy of the spawner-arm cheat that builds and picks a player's arms.</summary>
        public static SummonSandboxArm ArmsFor(int slot)
        {
            return slot == PlayerContext.P2 ? player2Arms : MainArms();
        }

        public static bool IsPlayer2Arms(SummonSandboxArm arms)
        {
            return arms != null && ReferenceEquals(arms, player2Arms);
        }

        /// <summary>The game switched the spawner arm on (for player 1): player 2 gets theirs.</summary>
        public static void AfterEnable(SummonSandboxArm arms, CheatsManager manager)
        {
            if (busy || SplitSession.Current == null || IsPlayer2Arms(arms))
            {
                return;
            }
            Player2ArmsOn(manager);
        }

        /// <summary>The game switched the spawner arm off: player 2's go too.</summary>
        public static void AfterDisable(SummonSandboxArm arms)
        {
            if (busy || SplitSession.Current == null || IsPlayer2Arms(arms) || player2Arms == null || !player2Arms.IsActive)
            {
                return;
            }
            busy = true;
            int previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                player2Arms.Disable();
            }
            finally
            {
                PlayerContext.Exit(previous);
                busy = false;
            }
            Plugin.Log.LogInfo("Sandbox: player 2's spawner arms removed");
        }

        private static void Player2ArmsOn(CheatsManager manager)
        {
            SplitSession session = SplitSession.Current;
            if (session?.P2.Root == null || manager == null)
            {
                return;
            }
            SpawnMenu menu = MonoSingleton<CanvasController>.Instance?.GetComponentInChildren<SpawnMenu>(true);
            SummonSandboxArm keep = menu != null ? menu.armManager : null;
            if (player2Arms == null)
            {
                player2Arms = new SummonSandboxArm();
            }
            else if (player2Arms.IsActive)
            {
                // Already out: switching the game's on again would build a second set.
                return;
            }
            busy = true;
            int previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                player2Arms.Enable(manager);
            }
            finally
            {
                PlayerContext.Exit(previous);
                busy = false;
            }
            // The menu keeps talking to the game's own copy; picks are routed by who opened it.
            if (menu != null)
            {
                menu.armManager = keep ?? MainArms();
            }
            Plugin.Log.LogInfo("Sandbox: player 2 has their own spawner arms");
        }

        /// <summary>A spawner arm's frame is running: remember whose, in case it opens the spawn menu.</summary>
        public static void ArmUpdating(Component arm)
        {
            armUser = Owners.Of(arm);
            armUserFrame = Time.frameCount;
        }

        /// <summary>The spawn menu opened: it's the opener's until it closes.</summary>
        public static void MenuOpened()
        {
            if (SplitSession.Current == null)
            {
                return;
            }
            MenuOwner = armUserFrame == Time.frameCount && armUser >= 0 ? armUser
                : PlayerContext.Active ? PlayerContext.Current : PlayerContext.P1;
            SplitMenu.GiveMenuTo(MenuOwner);
            Plugin.Log.LogInfo($"Sandbox: spawn menu opened by player {MenuOwner + 1}");
        }

        public static void MenuClosed()
        {
            if (MenuOwner < 0)
            {
                return;
            }
            MenuOwner = Owners.None;
            SplitMenu.GiveMenuTo(Owners.None);
        }

        /// <summary>The player the spawn menu acts for (its frame, its picks).</summary>
        public static int MenuSlot => MenuOwner >= 0 ? MenuOwner : PlayerContext.P1;

        /// <summary>
        /// OptionsManager.Freeze / UnFreeze (the spawn and cheat menus): done for each player in turn, as that
        /// player. The game keeps the frozen player's movement, guns and "had a weapon out" in single fields, filled
        /// once; here each player gets their own. A downed player is left alone. False skips the game's own call.
        /// </summary>
        public static bool FreezeEach(OptionsManager options, bool freeze)
        {
            SplitSession session = SplitSession.Current;
            if (freezing || session == null || !PlayerContext.Active)
            {
                return true;
            }
            freezing = true;
            try
            {
                foreach (PlayerRig rig in session.Rigs)
                {
                    if (rig?.Movement == null || (freeze && rig.Movement.dead) || (!freeze && !Frozen[rig.Slot]))
                    {
                        continue;
                    }
                    int previous = PlayerContext.Enter(rig.Slot);
                    try
                    {
                        FreezeMovement(options) = rig.Movement;
                        FreezeGuns(options) = rig.Movement.GetComponentInChildren<GunControl>();
                        FreezeFists(options) = rig.Movement.GetComponentInChildren<FistControl>();
                        if (freeze)
                        {
                            options.Freeze();
                            FrozenWithWeapon[rig.Slot] = PreviousWeaponState(options);
                            Frozen[rig.Slot] = true;
                        }
                        else
                        {
                            PreviousWeaponState(options) = FrozenWithWeapon[rig.Slot];
                            options.UnFreeze();
                            Frozen[rig.Slot] = false;
                        }
                    }
                    finally
                    {
                        PlayerContext.Exit(previous);
                    }
                }
                // Anything else that reads these fields gets player 1's, as before.
                FreezeMovement(options) = session.P1.Movement;
                FreezeGuns(options) = session.P1.Movement.GetComponentInChildren<GunControl>();
                FreezeFists(options) = session.P1.Movement.GetComponentInChildren<FistControl>();
                options.frozen = freeze;
            }
            finally
            {
                freezing = false;
            }
            return false;
        }
    }
}
