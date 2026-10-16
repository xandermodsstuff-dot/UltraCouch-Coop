using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Screen zones (the shop terminals) with two players. The game's zone remembers one gun and one arm (from
    /// whoever walked in first), one "someone's inside" flag and one "gun lowered" flag. So player 1 using a shop
    /// player 2 had walked into earlier lowered and locked player 2's gun, and nothing gave it back. Here each
    /// player has their own copy of that state. While the zone's code runs for a player, its fields hold that
    /// player's copy; the rest of the time they hold a summary ("anyone inside", nobody's gun).
    /// </summary>
    internal static class SplitZones
    {
        /// <summary>One player's view of one zone: the zone's own fields, per player.</summary>
        private sealed class PlayerState
        {
            public bool InZone;
            public bool TouchMode;
            public GunControl Gun;
            public FistControl Fist;
        }

        private static readonly AccessTools.FieldRef<ScreenZone, bool> InZone = AccessTools.FieldRefAccess<ScreenZone, bool>("inZone");
        private static readonly AccessTools.FieldRef<ScreenZone, bool> TouchMode = AccessTools.FieldRefAccess<ScreenZone, bool>("touchMode");
        private static readonly AccessTools.FieldRef<ScreenZone, GunControl> Gun = AccessTools.FieldRefAccess<ScreenZone, GunControl>("gc");
        private static readonly AccessTools.FieldRef<ScreenZone, FistControl> Fist = AccessTools.FieldRefAccess<ScreenZone, FistControl>("pun");

        private static readonly Dictionary<ScreenZone, PlayerState[]> States = new Dictionary<ScreenZone, PlayerState[]>();

        public static void End()
        {
            States.Clear();
        }

        /// <summary>
        /// The player using a terminal's screen (in its zone, looking at it, gun lowered), and which zone: player 1 if
        /// they are, else player 2; -1 if nobody is.
        /// </summary>
        public static int TerminalUser(out ScreenZone used)
        {
            used = null;
            int user = -1;
            foreach (KeyValuePair<ScreenZone, PlayerState[]> pair in States)
            {
                if (pair.Key == null || !pair.Key.isActiveAndEnabled)
                {
                    continue;
                }
                for (int slot = 0; slot < pair.Value.Length; slot++)
                {
                    if (pair.Value[slot].InZone && pair.Value[slot].TouchMode && (user < 0 || slot < user))
                    {
                        user = slot;
                        used = pair.Key;
                    }
                }
            }
            return user;
        }

        /// <summary>Who's inside a zone, for the test bridge: one entry per player.</summary>
        public static bool[] Inside(ScreenZone zone)
        {
            return States.TryGetValue(zone, out PlayerState[] states) ? new[] { states[0].InZone, states[1].InZone } : new bool[2];
        }

        /// <summary>
        /// A player walked in. The first one in runs the game's own code (shop screen on, music); someone joining
        /// a zone that's already in use only gets their own state, so nothing restarts.
        /// Returns whether the game's code should run, and for whom (<paramref name="slot"/>, or -1).
        /// </summary>
        public static bool BeforeEnter(ScreenZone zone, Collider other, int playerSlot, out int slot)
        {
            PlayerState[] states = For(zone);
            bool someoneElseInside = SomeoneInside(states, playerSlot);
            Load(zone, states[playerSlot]);
            if (!someoneElseInside)
            {
                slot = playerSlot;
                return true;
            }
            if (Gun(zone) == null)
            {
                Gun(zone) = other.GetComponentInChildren<GunControl>();
            }
            if (Fist(zone) == null)
            {
                Fist(zone) = other.GetComponentInChildren<FistControl>();
            }
            InZone(zone) = true;
            Save(zone, states[playerSlot]);
            Rest(zone, states);
            slot = -1;
            return false;
        }

        /// <summary>
        /// A player walked out. They get their gun and arm back; the zone itself (shop screen, music) only turns
        /// off when the last player leaves.
        /// </summary>
        public static bool BeforeExit(ScreenZone zone, int playerSlot, out int slot)
        {
            PlayerState[] states = For(zone);
            bool someoneElseInside = SomeoneInside(states, playerSlot);
            Load(zone, states[playerSlot]);
            if (!someoneElseInside)
            {
                slot = playerSlot;
                return true;
            }
            InZone(zone) = false;
            zone.UpdatePlayerState(false);
            Save(zone, states[playerSlot]);
            Rest(zone, states);
            slot = -1;
            return false;
        }

        /// <summary>After the game's own enter/exit code ran for <paramref name="slot"/>.</summary>
        public static void After(ScreenZone zone, int slot)
        {
            PlayerState[] states = For(zone);
            Save(zone, states[slot]);
            Rest(zone, states);
        }

        /// <summary>
        /// The zone's frame: its "lower the gun while looking at the screen" check runs once for each player inside,
        /// as that player (their camera, their gun). Returns false when it handled the frame itself.
        /// </summary>
        public static bool Update(ScreenZone zone)
        {
            if (!States.TryGetValue(zone, out PlayerState[] states))
            {
                return true;
            }
            bool ran = false;
            for (int slot = 0; slot < states.Length; slot++)
            {
                if (!states[slot].InZone)
                {
                    continue;
                }
                Load(zone, states[slot]);
                int previous = PlayerContext.Enter(slot);
                try
                {
                    ScreenZoneOriginal.Update(zone);
                }
                finally
                {
                    PlayerContext.Exit(previous);
                    Save(zone, states[slot]);
                }
                ran = true;
            }
            Rest(zone, states);
            if (!ran)
            {
                // Nobody inside: the rest of the frame (music volume) still runs once.
                ScreenZoneOriginal.Update(zone);
            }
            return false;
        }

        /// <summary>The zone switching off gives every player inside their gun and arm back.</summary>
        public static bool OnDisable(ScreenZone zone)
        {
            if (!States.TryGetValue(zone, out PlayerState[] states))
            {
                return true;
            }
            if (zone.gameObject.scene.isLoaded)
            {
                foreach (PlayerState state in states)
                {
                    if (state.InZone)
                    {
                        Load(zone, state);
                        zone.UpdatePlayerState(false);
                        Save(zone, state);
                    }
                }
            }
            Rest(zone, states);
            return false;
        }

        private static PlayerState[] For(ScreenZone zone)
        {
            if (!States.TryGetValue(zone, out PlayerState[] states))
            {
                // The zone's current fields are player 1's: single-player code may have run before the split.
                states = new[] { new PlayerState(), new PlayerState() };
                Save(zone, states[PlayerContext.P1]);
                States[zone] = states;
            }
            return states;
        }

        private static bool SomeoneInside(PlayerState[] states, int except)
        {
            for (int slot = 0; slot < states.Length; slot++)
            {
                if (slot != except && states[slot].InZone)
                {
                    return true;
                }
            }
            return false;
        }

        private static void Load(ScreenZone zone, PlayerState state)
        {
            InZone(zone) = state.InZone;
            TouchMode(zone) = state.TouchMode;
            Gun(zone) = state.Gun;
            Fist(zone) = state.Fist;
        }

        private static void Save(ScreenZone zone, PlayerState state)
        {
            state.InZone = InZone(zone);
            state.TouchMode = TouchMode(zone);
            state.Gun = Gun(zone);
            state.Fist = Fist(zone);
        }

        /// <summary>
        /// Between calls: "inside" means anyone is (the shop checks it when it's switched back on), and no gun is
        /// remembered, so code that isn't per player can't lower someone's gun.
        /// </summary>
        private static void Rest(ScreenZone zone, PlayerState[] states)
        {
            InZone(zone) = SomeoneInside(states, -1);
            TouchMode(zone) = false;
            Gun(zone) = null;
            Fist(zone) = null;
        }
    }
}
