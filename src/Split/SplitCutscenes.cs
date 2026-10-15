using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Cutscenes (PLAN.md 3.2, 3.11). While a camera that isn't a player's draws to the screen (a cutscene camera),
    /// the screen shows one full-screen view (player 1's, under the cutscene, as in the normal game) and goes back
    /// to split when it stops. Level scripts that freeze, hide or deactivate "the player" for a cutscene do the same
    /// to both players (they only ever reached player 1).
    /// </summary>
    internal static class SplitCutscenes
    {
        private const int CheckEveryFrames = 5;

        private static SplitSession session;
        private static Camera[] cameras = new Camera[16];

        /// <summary>The cutscene camera drawing right now, or null.</summary>
        public static Camera Active { get; private set; }

        /// <summary>Set while this mod's own code activates a player (a revive, a restart): not a level script.</summary>
        public static int OwnCalls;

        public static void Begin(SplitSession current)
        {
            session = current;
            Active = null;
            showing = false;
            OwnCalls = 0;
        }

        public static void End()
        {
            session = null;
            Active = null;
            showing = false;
        }

        /// <summary>A few times a second: is a non-player camera drawing to the screen?</summary>
        public static void Tick()
        {
            if (session == null || Time.frameCount % CheckEveryFrames != 0)
            {
                return;
            }
            Camera found = Find();
            // A destroyed camera compares equal to null, so the state is kept as a flag, not by comparing cameras.
            bool on = found != null;
            if (on != showing)
            {
                showing = on;
                Plugin.Log.LogInfo(on ? $"Cutscene: {Dump.PathOf(found.transform)} is drawing; one full-screen view" : "Cutscene: over; split again");
                SplitView.SetFullScreen(SplitView.FullScreenReason.Cutscene, on);
            }
            Active = found;
        }

        private static bool showing;

        private static Camera Find()
        {
            int count = Camera.allCamerasCount;
            if (cameras.Length < count)
            {
                cameras = new Camera[count * 2];
            }
            count = Camera.GetAllCameras(cameras);
            Camera found = null;
            for (int i = 0; i < count; i++)
            {
                Camera cam = cameras[i];
                if (cam == null || IsPlayers(cam) || cam.targetTexture != null || cam.rect.width < 0.9f || cam.rect.height < 0.9f)
                {
                    continue;
                }
                // Cameras that draw into a menu or shop screen (weapon previews), and the portal and sky helpers.
                if (cam.GetComponentInParent<Canvas>() != null || cam.name == "Portal Camera" || cam.name.Contains("SkyCam"))
                {
                    continue;
                }
                found = cam;
                break;
            }
            for (int i = 0; i < count; i++)
            {
                cameras[i] = null;
            }
            return found;
        }

        private static bool IsPlayers(Camera cam)
        {
            foreach (PlayerRig rig in session.Rigs)
            {
                if (rig != null && (cam == rig.MainCamera || cam == rig.HudCamera || cam == rig.VirtualCamera))
                {
                    return true;
                }
            }
            return Owners.BodyOf(cam) >= 0;
        }

        /// <summary>
        /// A level script froze, unfroze, hid or showed player <paramref name="done"/> ("the player": player 1, or
        /// player 2 while player 1 is down): the other player gets the same. A downed player isn't brought back by it.
        /// </summary>
        public static void Mirror(string what, int done)
        {
            if (session == null || OwnCalls > 0 || done < 0)
            {
                return;
            }
            int other = 1 - done;
            PlayerRig rig = session.Rigs[other];
            NewMovement nm = rig?.Movement;
            if (nm == null || nm.dead || SplitLevelEnd.Ended)
            {
                return;
            }
            int previous = PlayerContext.Enter(other);
            OwnCalls++;
            try
            {
                switch (what)
                {
                    case "freeze":
                        nm.enabled = false;
                        nm.rb.isKinematic = true;
                        rig.CameraController.activated = false;
                        break;
                    case "unfreeze":
                        nm.enabled = true;
                        nm.rb.isKinematic = false;
                        rig.CameraController.activated = true;
                        break;
                    case "disable":
                        nm.gameObject.SetActive(false);
                        break;
                    case "enable":
                        nm.gameObject.SetActive(true);
                        break;
                    case "deactivate":
                        nm.DeactivatePlayer();
                        break;
                    case "activate":
                        nm.ActivatePlayer();
                        break;
                }
            }
            finally
            {
                OwnCalls--;
                PlayerContext.Exit(previous);
            }
            Plugin.Log.LogInfo($"Cutscene: a level script did '{what}' to player {done + 1}; player {other + 1} too");
        }
    }
}
