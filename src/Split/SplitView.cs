using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Where each player's picture goes on screen, and the camera settings that follow from it. Each player's
    /// "Virtual Camera" (which puts their finished picture on screen) draws into their half; their world and HUD
    /// cameras draw into render textures sized to that half.
    /// </summary>
    internal static class SplitView
    {
        /// <summary>Why the screen is showing one player's view on the whole screen.</summary>
        [System.Flags]
        public enum FullScreenReason
        {
            None = 0,

            /// <summary>The level is over: the results screen sits in player 1's HUD.</summary>
            LevelEnd = 1,

            /// <summary>A camera that isn't a player's is drawing (a cutscene).</summary>
            Cutscene = 2,
        }

        private static FullScreenReason fullScreenReasons;
        private static int appliedFullScreen = -1;
        private static readonly bool[] HiddenVirtualCamera = new bool[2];
        private static readonly bool[] PausedCameras = new bool[2];
        private static string player2CameraTag;
        private static readonly System.Reflection.MethodInfo SetupRTs = HarmonyLib.AccessTools.Method(typeof(PostProcessV2_Handler), "SetupRTs");

        /// <summary>The player whose view fills the screen (level end, cutscenes), or -1 while the screen is split.</summary>
        public static int FullScreenSlot => fullScreenReasons != FullScreenReason.None && PlayerContext.Active ? PlayerContext.P1 : -1;

        public static FullScreenReason FullScreenReasons => fullScreenReasons;

        /// <summary>Asks for (or drops) one view on the whole screen. It's player 1's: the game's own results screen and cutscene HUD are theirs.</summary>
        public static void SetFullScreen(FullScreenReason reason, bool on)
        {
            FullScreenReason before = fullScreenReasons;
            fullScreenReasons = on ? fullScreenReasons | reason : fullScreenReasons & ~reason;
            if (before != fullScreenReasons)
            {
                Plugin.Log.LogInfo($"View: {(fullScreenReasons == FullScreenReason.None ? "split again" : "one full-screen view (" + fullScreenReasons + ")")}");
            }
        }

        /// <summary>The screen rectangle (0..1, origin bottom-left) for a player. Zero for a player hidden by the full-screen view.</summary>
        public static Rect RectFor(int slot)
        {
            int full = FullScreenSlot;
            if (full >= 0)
            {
                return slot == full ? new Rect(0f, 0f, 1f, 1f) : new Rect(0f, 0f, 0f, 0f);
            }
            return SplitRect(slot);
        }

        /// <summary>A player's half of the screen, whatever the full-screen view is doing.</summary>
        public static Rect SplitRect(int slot)
        {
            bool first = slot == PlayerContext.P1;
            if (ModConfig.Layout.Value == SplitLayout.TopAndBottom)
            {
                return first ? new Rect(0f, 0.5f, 1f, 0.5f) : new Rect(0f, 0f, 1f, 0.5f);
            }
            return first ? new Rect(0f, 0f, 0.5f, 1f) : new Rect(0.5f, 0f, 0.5f, 1f);
        }

        /// <summary>The rectangle a player's picture is rendered at: their half, or the whole screen while it's theirs.</summary>
        private static Rect SizeRect(int slot)
        {
            return slot == FullScreenSlot ? new Rect(0f, 0f, 1f, 1f) : SplitRect(slot);
        }

        /// <summary>Pixel width of the current player's view (the whole screen when not split).</summary>
        public static int ScreenWidth()
        {
            if (!PlayerContext.Active)
            {
                return Screen.width;
            }
            return Mathf.Max(1, Mathf.RoundToInt(Screen.width * SizeRect(PlayerContext.Current).width));
        }

        /// <summary>Pixel height of the current player's view (the whole screen when not split).</summary>
        public static int ScreenHeight()
        {
            if (!PlayerContext.Active)
            {
                return Screen.height;
            }
            return Mathf.Max(1, Mathf.RoundToInt(Screen.height * SizeRect(PlayerContext.Current).height));
        }

        /// <summary>Puts each player's cameras on their half. Called every frame before rendering.</summary>
        public static void Apply(SplitSession session)
        {
            int full = FullScreenSlot;
            if (full != appliedFullScreen)
            {
                int previous = appliedFullScreen;
                appliedFullScreen = full;
                // The player who gets (or gives back) the whole screen renders at the new size.
                Resize(session, full >= 0 ? full : previous);
            }
            foreach (PlayerRig rig in session.Rigs)
            {
                if (rig == null || rig.MainCamera == null)
                {
                    continue;
                }
                bool hidden = full >= 0 && rig.Slot != full;
                if (hidden != HiddenVirtualCamera[rig.Slot] && rig.VirtualCamera != null)
                {
                    rig.VirtualCamera.enabled = !hidden;
                    HiddenVirtualCamera[rig.Slot] = hidden;
                }
                // A picture nobody sees isn't drawn: the hidden player's, and a downed player's (their half shows
                // their partner's picture). That's a whole world and HUD render saved each frame.
                bool paused = hidden || (SplitDeath.DownSlot == rig.Slot && !SplitDeath.BothDown);
                if (paused != PausedCameras[rig.Slot])
                {
                    PauseCameras(session, rig, paused);
                }
                Rect rect = hidden ? SplitRect(rig.Slot) : RectFor(rig.Slot);
                float aspect = (Screen.width * rect.width) / Mathf.Max(1f, Screen.height * rect.height);
                if (!hidden)
                {
                    rig.VirtualCamera.rect = rect;
                }
                rig.MainCamera.aspect = aspect;
                rig.HudCamera.aspect = aspect;
                PlaceOnOverlay(rig.Wheel, RectFor(rig.Slot));
            }
        }

        /// <summary>
        /// Stops or restarts a player's world and HUD cameras. While player 1's are stopped, player 2's world camera
        /// carries the "MainCamera" tag, so Unity's "the main camera" still finds a camera that's drawing.
        /// </summary>
        private static void PauseCameras(SplitSession session, PlayerRig rig, bool paused)
        {
            PausedCameras[rig.Slot] = paused;
            rig.MainCamera.enabled = !paused;
            rig.HudCamera.enabled = !paused;
            Camera other = session.P2.MainCamera;
            if (rig.Slot == PlayerContext.P1 && other != null)
            {
                if (paused)
                {
                    player2CameraTag = other.tag;
                    other.tag = "MainCamera";
                }
                else if (player2CameraTag != null)
                {
                    other.tag = player2CameraTag;
                    player2CameraTag = null;
                }
            }
            Plugin.Log.LogInfo($"View: player {rig.Slot + 1}'s cameras {(paused ? "paused (nobody sees their picture)" : "drawing again")}");
        }

        /// <summary>Remakes a player's render textures at the size of the view they have now.</summary>
        private static void Resize(SplitSession session, int slot)
        {
            PostProcessV2_Handler renderer = slot >= 0 ? session.Rigs[slot]?.Renderer : null;
            if (renderer == null || SetupRTs == null)
            {
                return;
            }
            int previous = PlayerContext.Enter(slot);
            try
            {
                SetupRTs.Invoke(renderer, null);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning($"View: couldn't resize player {slot + 1}'s picture: {e.GetBaseException().Message}");
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
        }

        private struct OverlayLayout
        {
            public Vector2 AnchorMin;
            public Vector2 AnchorMax;
            public Vector3 Scale;
        }

        private static readonly System.Collections.Generic.Dictionary<int, OverlayLayout> OriginalLayouts =
            new System.Collections.Generic.Dictionary<int, OverlayLayout>();

        /// <summary>
        /// Centres a full-screen overlay element (like the weapon wheel) on a player's half, shrunk to fit it.
        /// </summary>
        private static void PlaceOnOverlay(Component element, Rect rect)
        {
            if (element == null || !(element.transform is RectTransform rt))
            {
                return;
            }
            int id = rt.GetInstanceID();
            if (!OriginalLayouts.TryGetValue(id, out OverlayLayout original))
            {
                original = new OverlayLayout { AnchorMin = rt.anchorMin, AnchorMax = rt.anchorMax, Scale = rt.localScale };
                OriginalLayouts[id] = original;
            }
            Vector2 centre = rect.center;
            Vector2 offset = centre - new Vector2(0.5f, 0.5f);
            rt.anchorMin = original.AnchorMin + offset;
            rt.anchorMax = original.AnchorMax + offset;
            float fit = Mathf.Min(1f, Mathf.Min(rect.width * Screen.width, rect.height * Screen.height) / Mathf.Max(1f, Screen.height));
            rt.localScale = original.Scale * fit;
        }

        private static void RestoreOverlay(Component element)
        {
            if (element == null || !(element.transform is RectTransform rt) || !OriginalLayouts.TryGetValue(rt.GetInstanceID(), out OverlayLayout original))
            {
                return;
            }
            rt.anchorMin = original.AnchorMin;
            rt.anchorMax = original.AnchorMax;
            rt.localScale = original.Scale;
            OriginalLayouts.Remove(rt.GetInstanceID());
        }

        private static SplitSession fovSession;
        private static Camera fovCamera;
        private static float fovSaved;

        /// <summary>
        /// Makes each half look like a crop of a normal full-screen view. Unity's field of view is vertical, so
        /// side-by-side halves keep the game's value. Top-and-bottom halves are very wide, so there the field of
        /// view is narrowed until the horizontal view matches full screen. It's changed only while the camera
        /// draws (and put back right after), so the game's own FOV logic (zoom, dash) never sees it.
        /// </summary>
        public static void BeginFov(SplitSession session)
        {
            EndFov();
            fovSession = session;
            Camera.onPreCull += OnPreCull;
            Camera.onPostRender += OnPostRender;
        }

        public static void EndFov()
        {
            Camera.onPreCull -= OnPreCull;
            Camera.onPostRender -= OnPostRender;
            fovSession = null;
            fovCamera = null;
        }

        private static void OnPreCull(Camera cam)
        {
            if (fovSession == null || ModConfig.Layout.Value != SplitLayout.TopAndBottom || !IsPlayerCamera(cam, out int slot))
            {
                return;
            }
            fovCamera = cam;
            fovSaved = cam.fieldOfView;
            ApplyDrawFov(cam, slot);
        }

        /// <summary>
        /// Gives a player's world camera the field of view it draws with (narrower on a top-and-bottom half). The caller
        /// puts the old value back. Code that works out the view before the camera draws (portal views) needs it too.
        /// </summary>
        public static void ApplyDrawFov(Camera cam, int slot)
        {
            if (fovSession == null || ModConfig.Layout.Value != SplitLayout.TopAndBottom || cam == null)
            {
                return;
            }
            float fullAspect = (float)Screen.width / Mathf.Max(1, Screen.height);
            Rect rect = RectFor(slot);
            float halfAspect = (Screen.width * rect.width) / Mathf.Max(1f, Screen.height * rect.height);
            float horizontal = Camera.VerticalToHorizontalFieldOfView(cam.fieldOfView, fullAspect);
            cam.fieldOfView = Camera.HorizontalToVerticalFieldOfView(horizontal, halfAspect);
        }

        private static void OnPostRender(Camera cam)
        {
            if (cam == fovCamera && cam != null)
            {
                cam.fieldOfView = fovSaved;
                fovCamera = null;
            }
        }

        /// <summary>
        /// Only the world camera. The HUD camera keeps its own field of view: cropping it would cut the 3D HUD
        /// (health, stamina) off the bottom of a top-and-bottom half. On a wide half the game lays the HUD out
        /// as it does on an ultrawide screen.
        /// </summary>
        private static bool IsPlayerCamera(Camera cam, out int slot)
        {
            foreach (PlayerRig rig in fovSession.Rigs)
            {
                if (rig != null && cam == rig.MainCamera)
                {
                    slot = rig.Slot;
                    return true;
                }
            }
            slot = -1;
            return false;
        }

        /// <summary>Gives the cameras back the whole screen (split-screen ending).</summary>
        public static void Reset(PlayerRig rig)
        {
            fullScreenReasons = FullScreenReason.None;
            appliedFullScreen = -1;
            HiddenVirtualCamera[0] = HiddenVirtualCamera[1] = false;
            if (rig == null || rig.MainCamera == null)
            {
                PausedCameras[0] = PausedCameras[1] = false;
                return;
            }
            if (PausedCameras[rig.Slot])
            {
                rig.MainCamera.enabled = true;
                rig.HudCamera.enabled = true;
            }
            PausedCameras[0] = PausedCameras[1] = false;
            player2CameraTag = null;
            if (rig.VirtualCamera != null)
            {
                rig.VirtualCamera.enabled = true;
            }
            rig.VirtualCamera.rect = new Rect(0f, 0f, 1f, 1f);
            rig.MainCamera.ResetAspect();
            rig.HudCamera.ResetAspect();
            RestoreOverlay(rig.Wheel);
        }
    }
}
