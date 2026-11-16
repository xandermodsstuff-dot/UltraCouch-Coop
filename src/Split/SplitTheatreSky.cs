using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Fraud's theatre sky (8-2, 8-3): a second camera (<c>FraudTheatreSkybox</c>) films a small model of the sky from
    /// a spot that follows "the" player's camera, into a full-screen picture the level's "void" surfaces show
    /// (<c>_VoidTex</c>). Player 2's half showed player 1's picture, turned the way player 1 looked. Player 2 now has
    /// a twin of each theatre camera that follows player 2's camera, and each player's camera shows its own
    /// picture. Both pictures are the size of a half (the game's was the whole screen), which also saves time.
    /// </summary>
    internal static class SplitTheatreSky
    {
        private static readonly AccessTools.FieldRef<FraudTheatreSkybox, RenderTexture> Picture = AccessTools.FieldRefAccess<FraudTheatreSkybox, RenderTexture>("skybox");
        private static readonly int VoidTexId = Shader.PropertyToID("_VoidTex");

        private sealed class Pair
        {
            public FraudTheatreSkybox Original;
            public FraudTheatreSkybox Twin;
        }

        private static readonly List<Pair> Pairs = new List<Pair>();
        private static SplitSession session;
        private static bool creating;

        /// <summary>For the test bridge: theatre skies with a twin, and pictures bound per camera.</summary>
        public static int Binds;

        public static int Count => Pairs.Count;

        public static void Begin(SplitSession current)
        {
            End();
            session = current;
            foreach (FraudTheatreSkybox sky in Resources.FindObjectsOfTypeAll<FraudTheatreSkybox>())
            {
                if (sky.gameObject.scene == current.P1.Root.scene)
                {
                    Add(sky);
                }
            }
            Camera.onPreCull += OnPreCull;
        }

        public static void End()
        {
            Camera.onPreCull -= OnPreCull;
            Pairs.Clear();
            session = null;
            Binds = 0;
        }

        /// <summary>A theatre sky that comes on (or was there at the start) gets player 2's twin.</summary>
        public static void Add(FraudTheatreSkybox original)
        {
            if (session == null || creating || original == null || IsTwin(original) || Pairs.Exists(p => p.Original == original))
            {
                return;
            }
            creating = true;
            GameObject holder = new GameObject("Splitscreen theatre sky (setup)");
            holder.SetActive(false);
            try
            {
                // Built under a switched-off holder, so it wakes as player 2 (its camera follows player 2's).
                GameObject copy = Object.Instantiate(original.gameObject, holder.transform);
                copy.name = original.gameObject.name + " (Player 2)";
                foreach (AudioListener listener in copy.GetComponentsInChildren<AudioListener>(true))
                {
                    Object.Destroy(listener);
                }
                Owners.Mark(copy, PlayerContext.P2);
                Owners.SetComponentOwner(original, PlayerContext.P1);
                ContextPatcher.PatchTypes(new[] { typeof(FraudTheatreSkybox) });
                session.Own(copy);
                FraudTheatreSkybox twin = copy.GetComponent<FraudTheatreSkybox>();
                Pairs.Add(new Pair { Original = original, Twin = twin });
                copy.SetActive(original.gameObject.activeSelf);
                int previous = PlayerContext.Enter(PlayerContext.P2);
                try
                {
                    copy.transform.SetParent(original.transform.parent, false);
                    copy.transform.SetPositionAndRotation(original.transform.position, original.transform.rotation);
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                Plugin.Log.LogInfo($"Theatre sky: player 2 has their own copy of {Dump.PathOf(original.transform)}");
            }
            finally
            {
                Object.Destroy(holder);
                creating = false;
            }
        }

        private static bool IsTwin(FraudTheatreSkybox sky)
        {
            foreach (Pair pair in Pairs)
            {
                if (pair.Twin == sky)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Every frame: each twin is on when its original is, and has the settings level scripts may have changed on
        /// the original (where the sky model starts, its speed, its fog).
        /// </summary>
        public static void Tick()
        {
            for (int i = Pairs.Count - 1; i >= 0; i--)
            {
                Pair pair = Pairs[i];
                if (pair.Original == null || pair.Twin == null)
                {
                    if (pair.Twin != null)
                    {
                        Object.Destroy(pair.Twin.gameObject);
                    }
                    Pairs.RemoveAt(i);
                    continue;
                }
                FraudTheatreSkybox from = pair.Original;
                FraudTheatreSkybox to = pair.Twin;
                bool on = from.gameObject.activeSelf;
                if (to.gameObject.activeSelf != on)
                {
                    int previous = PlayerContext.Enter(PlayerContext.P2);
                    try
                    {
                        to.gameObject.SetActive(on);
                    }
                    finally
                    {
                        PlayerContext.Exit(previous);
                    }
                }
                if (to.enabled != from.enabled)
                {
                    to.enabled = from.enabled;
                }
                to.playerStart = from.playerStart;
                to.fakeCamStart = from.fakeCamStart;
                to.speedScale = from.speedScale;
                to.lockMinimumHeight = from.lockMinimumHeight;
                to.useFogOverrides = from.useFogOverrides;
                to.overrideFogDistance = from.overrideFogDistance;
                to.fogStart = from.fogStart;
                to.fogEnd = from.fogEnd;
                to.overrideFogColor = from.overrideFogColor;
                to.fogColor = from.fogColor;
            }
        }

        /// <summary>Before a player's camera draws, the level's void surfaces show that player's theatre picture.</summary>
        private static void OnPreCull(Camera camera)
        {
            if (session == null || Pairs.Count == 0)
            {
                return;
            }
            int slot = camera == session.P1.MainCamera ? PlayerContext.P1 : camera == session.P2.MainCamera ? PlayerContext.P2 : -1;
            if (slot < 0)
            {
                return;
            }
            foreach (Pair pair in Pairs)
            {
                FraudTheatreSkybox sky = slot == PlayerContext.P1 ? pair.Original : pair.Twin;
                if (sky != null && sky.isActiveAndEnabled)
                {
                    RenderTexture picture = Picture(sky);
                    if (picture != null)
                    {
                        Shader.SetGlobalTexture(VoidTexId, picture);
                        Binds++;
                    }
                    return;
                }
            }
        }

        /// <summary>For the test bridge.</summary>
        public static object Describe()
        {
            List<object> list = new List<object>();
            foreach (Pair pair in Pairs)
            {
                RenderTexture a = pair.Original != null ? Picture(pair.Original) : null;
                RenderTexture b = pair.Twin != null ? Picture(pair.Twin) : null;
                list.Add(new
                {
                    original = pair.Original != null ? Dump.PathOf(pair.Original.transform) : null,
                    on = pair.Original != null && pair.Original.isActiveAndEnabled,
                    twinOn = pair.Twin != null && pair.Twin.isActiveAndEnabled,
                    pictures = new[] { a != null ? a.width + "x" + a.height : null, b != null ? b.width + "x" + b.height : null },
                    cameras = new[]
                    {
                        pair.Original != null ? pair.Original.transform.position.ToString("F1") : null,
                        pair.Twin != null ? pair.Twin.transform.position.ToString("F1") : null,
                    },
                });
            }
            return new { skies = list, binds = Binds };
        }
    }
}
