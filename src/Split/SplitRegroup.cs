using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The leash (PLAN.md 3.11): a player who is stuck (fell somewhere with no way back, left outside a combat
    /// room, lost) holds the level-stats button (Tab / the controller's View button) for <see cref="HoldSeconds"/>
    /// to come back next to their partner. It counts as walking into any combat room the partner is waiting in.
    /// </summary>
    internal static class SplitRegroup
    {
        public const float HoldSeconds = 2f;

        /// <summary>Holding shorter than this shows nothing (a quick tap is just the stats panel).</summary>
        private const float ShowAfter = 0.3f;

        private static readonly float[] Held = new float[2];
        private static readonly bool[] Done = new bool[2];
        private static SplitSession session;

        public static int Count { get; private set; }

        public static void Begin(SplitSession current)
        {
            session = current;
            Held[0] = Held[1] = 0f;
            Done[0] = Done[1] = false;
            Count = 0;
        }

        public static void End()
        {
            pendingAfterPlatformer = 0f;
            session = null;
        }

        /// <summary>
        /// Player 2 sits out a platformer section (4-S: player 1 plays it on the whole screen); when player 1 is back
        /// in V1, player 2 is brought next to them, once the screen has split again.
        /// </summary>
        public static void AfterPlatformer()
        {
            pendingAfterPlatformer = Time.unscaledTime + 10f;
        }

        private static float pendingAfterPlatformer;

        /// <summary>Every frame: counts how long each player holds the button, and regroups them at 2 s.</summary>
        public static void Tick()
        {
            if (pendingAfterPlatformer > 0f && session != null)
            {
                if (Time.unscaledTime > pendingAfterPlatformer)
                {
                    pendingAfterPlatformer = 0f;
                }
                else if (SplitView.FullScreenSlot < 0 && Regroup(PlayerContext.P2))
                {
                    pendingAfterPlatformer = 0f;
                    Plugin.Log.LogInfo("Platformer: the platformer part is over; player 2 is back next to player 1");
                }
            }
            if (session == null)
            {
                return;
            }
            OptionsManager options = MonoSingleton<OptionsManager>.Instance;
            bool blocked = (options != null && options.paused) || SplitView.FullScreenSlot >= 0 || SplitLevelEnd.Ended;
            for (int slot = 0; slot < 2; slot++)
            {
                bool holding = !blocked && Pressed(slot) && CanRegroup(slot);
                if (!holding)
                {
                    Held[slot] = 0f;
                    Done[slot] = false;
                    continue;
                }
                if (Done[slot])
                {
                    continue;
                }
                Held[slot] += Time.unscaledDeltaTime;
                if (Held[slot] >= HoldSeconds)
                {
                    Done[slot] = true;
                    Regroup(slot);
                }
                else if (Held[slot] >= ShowAfter)
                {
                    int left = Mathf.CeilToInt(HoldSeconds - Held[slot]);
                    HintHud.Show(slot, $"REGROUPING WITH PLAYER {2 - slot}... {left}\n<size=70%>KEEP HOLDING {KeyName(slot)}</size>", 10);
                }
            }
        }

        /// <summary>Puts a player next to their partner, facing the same way, as if they'd walked there.</summary>
        public static bool Regroup(int slot)
        {
            if (session == null || !CanRegroup(slot))
            {
                return false;
            }
            PlayerRig rig = session.Rigs[slot];
            PlayerRig partner = session.Rigs[1 - slot];
            Vector3 spot = SplitDeath.SpotBeside(partner, rig);
            float yaw = partner.MainCamera.transform.eulerAngles.y;
            MoveTo(rig, spot, yaw);
            Count++;
            SplitArenas.JoinedPartner(slot, partner.Slot);
            SplitRooms.MovedNextTo(slot, partner.Slot);
            Plugin.Log.LogInfo($"Regroup: player {slot + 1} joined player {partner.Slot + 1} at {spot:F1}");
            return true;
        }

        /// <summary>Moves a living player to a spot (stopping a slide, a rocket ride and their speed), facing <paramref name="yaw"/>.</summary>
        public static void MoveTo(PlayerRig rig, Vector3 spot, float yaw)
        {
            NewMovement nm = rig.Movement;
            int previous = PlayerContext.Enter(rig.Slot);
            try
            {
                if (nm.ridingRocket != null)
                {
                    nm.ridingRocket.PlayerRideEnd();
                }
                if (nm.sliding)
                {
                    nm.StopSlide();
                }
                if (nm.transform.parent != null && nm.transform.parent.GetComponentInParent<GoreZone>() != null)
                {
                    nm.transform.SetParent(null, true);
                }
                nm.rb.velocity = Vector3.zero;
                nm.transform.position = spot;
                nm.rb.position = spot;
                nm.gc.heavyFall = false;
                rig.CameraController.ResetCamera(yaw);
                rig.CameraController.ApplyRotations();
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
        }

        /// <summary>The name of a player's regroup button: their level-stats key or button.</summary>
        public static string KeyName(int slot)
        {
            InputAction action = session?.Rigs[slot]?.Input?.InputSource?.Stats?.Action;
            bool keyboard = slot == SplitInput.KeyboardSlot;
            string fallback = keyboard ? "TAB" : "VIEW";
            if (action == null)
            {
                return fallback;
            }
            foreach (InputBinding binding in action.bindings)
            {
                string path = binding.effectivePath ?? "";
                bool mine = keyboard
                    ? path.StartsWith("<Keyboard>") || path.StartsWith("<Mouse>")
                    : path.StartsWith("<Gamepad>");
                if (!binding.isComposite && mine)
                {
                    string name = InputControlPath.ToHumanReadableString(path, InputControlPath.HumanReadableStringOptions.OmitDevice);
                    if (!keyboard && name.ToLowerInvariant() == "select")
                    {
                        // The Xbox controller calls it View.
                        name = "VIEW";
                    }
                    return string.IsNullOrEmpty(name) ? fallback : name.ToUpperInvariant();
                }
            }
            return fallback;
        }

        /// <summary>For the test bridge: how long each player has held the button.</summary>
        public static float[] HeldSeconds => Held.ToArray();

        private static bool Pressed(int slot)
        {
            InputManager input = session.Rigs[slot]?.Input;
            return input != null && input.InputSource != null && input.InputSource.Stats != null && input.InputSource.Stats.IsPressed
                && (slot == SplitInput.KeyboardSlot || SplitInput.Pad != null);
        }

        private static bool CanRegroup(int slot)
        {
            NewMovement nm = session.Rigs[slot]?.Movement;
            NewMovement partner = session.Rigs[1 - slot]?.Movement;
            return nm != null && partner != null && !nm.dead && !partner.dead && nm.activated && !nm.levelOver
                && nm.gameObject.activeInHierarchy && partner.gameObject.activeInHierarchy;
        }
    }
}
