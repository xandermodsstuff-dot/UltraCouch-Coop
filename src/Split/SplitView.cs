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
        /// <summary>The screen rectangle (0..1, origin bottom-left) for a player.</summary>
        public static Rect RectFor(int slot)
        {
            bool first = slot == PlayerContext.P1;
            if (ModConfig.Layout.Value == SplitLayout.TopAndBottom)
            {
                return first ? new Rect(0f, 0.5f, 1f, 0.5f) : new Rect(0f, 0f, 1f, 0.5f);
            }
            return first ? new Rect(0f, 0f, 0.5f, 1f) : new Rect(0.5f, 0f, 0.5f, 1f);
        }

        /// <summary>Pixel width of the current player's view (the whole screen when not split).</summary>
        public static int ScreenWidth()
        {
            if (!PlayerContext.Active)
            {
                return Screen.width;
            }
            return Mathf.Max(1, Mathf.RoundToInt(Screen.width * RectFor(PlayerContext.Current).width));
        }

        /// <summary>Pixel height of the current player's view (the whole screen when not split).</summary>
        public static int ScreenHeight()
        {
            if (!PlayerContext.Active)
            {
                return Screen.height;
            }
            return Mathf.Max(1, Mathf.RoundToInt(Screen.height * RectFor(PlayerContext.Current).height));
        }

        /// <summary>Puts each player's cameras on their half. Called every frame before rendering.</summary>
        public static void Apply(SplitSession session)
        {
            foreach (PlayerRig rig in session.Rigs)
            {
                if (rig == null || rig.MainCamera == null)
                {
                    continue;
                }
                Rect rect = RectFor(rig.Slot);
                float aspect = (Screen.width * rect.width) / Mathf.Max(1f, Screen.height * rect.height);
                rig.VirtualCamera.rect = rect;
                rig.MainCamera.aspect = aspect;
                rig.HudCamera.aspect = aspect;
                PlaceOnOverlay(rig.Wheel, rect);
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
            float fullAspect = (float)Screen.width / Mathf.Max(1, Screen.height);
            Rect rect = RectFor(slot);
            float halfAspect = (Screen.width * rect.width) / Mathf.Max(1f, Screen.height * rect.height);
            float horizontal = Camera.VerticalToHorizontalFieldOfView(cam.fieldOfView, fullAspect);
            fovCamera = cam;
            fovSaved = cam.fieldOfView;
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
            if (rig == null || rig.MainCamera == null)
            {
                return;
            }
            rig.VirtualCamera.rect = new Rect(0f, 0f, 1f, 1f);
            rig.MainCamera.ResetAspect();
            rig.HudCamera.ResetAspect();
            RestoreOverlay(rig.Wheel);
        }
    }
}
