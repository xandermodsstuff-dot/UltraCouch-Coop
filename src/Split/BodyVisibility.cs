using System.Collections.Generic;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Each V1 carries a third-person body (PlayerAnimations: animated, holding the current weapon), on the
    /// "Portal" layer that player cameras don't draw, so you never see your own body. In split-screen each player
    /// should see the other: just before a player's world camera draws, the other player's body moves to the
    /// Default layer, and it goes back right after that camera has drawn.
    /// </summary>
    internal static class BodyVisibility
    {
        private sealed class Body
        {
            public int Slot;
            public Camera OwnCamera;
            public GameObject Root;
            public readonly List<GameObject> Parts = new List<GameObject>();
            public readonly List<int> Layers = new List<int>();
            public float NextRefresh;
        }

        private static readonly List<Body> Bodies = new List<Body>();
        private static readonly List<Body> Shown = new List<Body>();

        // The camera the shown bodies are for: other cameras drawing in the middle of its draw (the portal cameras,
        // which draw each portal's view just before it) mustn't put them back.
        private static Camera shownFor;

        public static void Begin(SplitSession session)
        {
            End();
            foreach (PlayerRig rig in session.Rigs)
            {
                PlayerAnimations animations = rig.Root.GetComponentInChildren<PlayerAnimations>(true);
                if (animations == null)
                {
                    Plugin.Log.LogWarning($"Player {rig.Slot + 1} has no third-person body; the other player won't see them");
                    continue;
                }
                Bodies.Add(new Body { Slot = rig.Slot, OwnCamera = rig.MainCamera, Root = animations.gameObject });
            }
            Camera.onPreCull += OnPreCull;
            Camera.onPostRender += OnPostRender;
        }

        public static void End()
        {
            Camera.onPreCull -= OnPreCull;
            Camera.onPostRender -= OnPostRender;
            RestoreShown();
            Bodies.Clear();
        }

        private static void OnPreCull(Camera cam)
        {
            Body viewer = null;
            foreach (Body body in Bodies)
            {
                if (body.OwnCamera == cam)
                {
                    viewer = body;
                }
            }
            if (viewer == null)
            {
                return;
            }
            if (Shown.Count > 0)
            {
                // The last viewer's camera never finished drawing: put its bodies back before showing new ones.
                RestoreShown();
            }
            foreach (Body body in Bodies)
            {
                if (body == viewer || body.Root == null)
                {
                    continue;
                }
                Refresh(body);
                body.Layers.Clear();
                foreach (GameObject part in body.Parts)
                {
                    body.Layers.Add(part != null ? part.layer : 0);
                    if (part != null)
                    {
                        part.layer = 0;
                    }
                }
                Shown.Add(body);
            }
            shownFor = cam;
        }

        private static void OnPostRender(Camera cam)
        {
            if (Shown.Count > 0 && (cam == shownFor || shownFor == null))
            {
                RestoreShown();
            }
        }

        private static void RestoreShown()
        {
            foreach (Body body in Shown)
            {
                for (int i = 0; i < body.Parts.Count && i < body.Layers.Count; i++)
                {
                    if (body.Parts[i] != null)
                    {
                        body.Parts[i].layer = body.Layers[i];
                    }
                }
            }
            Shown.Clear();
            shownFor = null;
        }

        /// <summary>The body's renderers (its held weapon changes, so this is refreshed now and then).</summary>
        private static void Refresh(Body body)
        {
            if (Time.unscaledTime < body.NextRefresh && body.Parts.Count > 0)
            {
                return;
            }
            body.NextRefresh = Time.unscaledTime + 0.5f;
            body.Parts.Clear();
            foreach (Renderer renderer in body.Root.GetComponentsInChildren<Renderer>(false))
            {
                body.Parts.Add(renderer.gameObject);
            }
        }
    }
}
