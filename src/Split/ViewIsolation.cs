using System.Collections.Generic;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Each player's HUD camera draws the "AlwaysOnTop" layer: their gun, arms and 3D HUD, floating in front of
    /// their face. Without this, each HUD camera would also draw the other player's floating gun and HUD whenever
    /// they're in view. Player 2's AlwaysOnTop objects move to the one unused layer (3), and player 2's HUD camera
    /// draws only that layer, while player 1's keeps drawing AlwaysOnTop as usual. Objects spawned into player 2's
    /// tree (weapons are spawned at runtime) move as they spawn; a regular sweep of what's switched on catches the
    /// game moving things back to AlwaysOnTop (a held object, the whiplash's hook).
    /// Every light that lights AlwaysOnTop must light layer 3 too, or player 2's gun goes dark: the level's lights
    /// at the start, lights spawned later, and lights the game re-masks while playing (the sun outdoors).
    /// </summary>
    internal static class ViewIsolation
    {
        public const int Player2Layer = 3;
        private static int alwaysOnTop = -1;
        private static bool ready;
        private static int frame;

        // Spawned prefab -> whether it has gun-lighting lights, so most spawns cost one lookup.
        private static readonly Dictionary<int, bool> SpawnedLights = new Dictionary<int, bool>();

        // Reused by every sweep, so sweeping makes no garbage.
        private static readonly List<Transform> SweepTransforms = new List<Transform>();
        private static readonly List<Light> SweepLights = new List<Light>();

        public static void Begin(SplitSession session)
        {
            alwaysOnTop = LayerMask.NameToLayer("AlwaysOnTop");
            if (!string.IsNullOrEmpty(LayerMask.LayerToName(Player2Layer)))
            {
                Plugin.Log.LogError($"Layer {Player2Layer} is used by the game now ({LayerMask.LayerToName(Player2Layer)}); player 2's HUD may show in player 1's view");
                return;
            }
            session.P2.HudCamera.cullingMask = 1 << Player2Layer;
            ready = true;
            player2Root = session.P2.Root;

            // Lights that light the gun and arms must light player 2's copies too.
            foreach (Light light in Object.FindObjectsOfType<Light>(true))
            {
                light.cullingMask = WithPlayer2(light.cullingMask);
            }
            Sweep(session.P2.Root, true);
        }

        public static void End()
        {
            ready = false;
            player2Root = null;
            SpawnedLights.Clear();
            SweepTransforms.Clear();
            SweepLights.Clear();
        }

        private static GameObject player2Root;

        /// <summary>A light mask that lights the gun layer also lights player 2's gun layer.</summary>
        public static int WithPlayer2(int mask)
        {
            return ready && PlayerContext.Active && (mask & (1 << alwaysOnTop)) != 0 ? mask | (1 << Player2Layer) : mask;
        }

        /// <summary>Replaces the game's "light.cullingMask = mask" where it re-masks lights while playing.</summary>
        public static void SetLightMask(Light light, int mask)
        {
            light.cullingMask = WithPlayer2(mask);
        }

        /// <summary>Lights in something just spawned (any player's, or the level's).</summary>
        public static void FixSpawnedLights(Object original, GameObject spawned)
        {
            if (!ready)
            {
                return;
            }
            // Weapons spawned inside a player's own tree: player 2's go to layer 3 before they first draw.
            int body = Owners.BodyOf(spawned.transform);
            if (body >= 0)
            {
                if (body == PlayerContext.P2 && player2Root != null)
                {
                    Sweep(spawned, true);
                }
                return;
            }
            int id = original != null ? original.GetInstanceID() : 0;
            if (id != 0 && SpawnedLights.TryGetValue(id, out bool hasLights) && !hasLights)
            {
                return;
            }
            bool found = false;
            foreach (Light light in spawned.GetComponentsInChildren<Light>(true))
            {
                if ((light.cullingMask & (1 << alwaysOnTop)) != 0)
                {
                    light.cullingMask |= 1 << Player2Layer;
                    found = true;
                }
            }
            if (id != 0)
            {
                SpawnedLights[id] = found;
            }
        }

        /// <summary>Called every frame; re-layers player 2's objects every few frames.</summary>
        public static void Tick(SplitSession session)
        {
            if (++frame % 10 == 0 && session.P2.Root != null)
            {
                Sweep(session.P2.Root, false);
            }
        }

        /// <summary>Moves player 2's AlwaysOnTop objects under <paramref name="root"/> to layer 3 (switched-off ones too, if asked).</summary>
        private static void Sweep(GameObject root, bool includeInactive)
        {
            if (alwaysOnTop < 0)
            {
                return;
            }
            root.GetComponentsInChildren(includeInactive, SweepTransforms);
            foreach (Transform t in SweepTransforms)
            {
                GameObject go = t.gameObject;
                if (go.layer == alwaysOnTop && go.GetComponent<Collider>() == null)
                {
                    go.layer = Player2Layer;
                }
            }
            SweepTransforms.Clear();
            // Weapon lights that light only the gun layer (the railcannon's charge glow) must light player 2's gun.
            root.GetComponentsInChildren(includeInactive, SweepLights);
            foreach (Light light in SweepLights)
            {
                if (light.cullingMask == 1 << alwaysOnTop)
                {
                    light.cullingMask = 1 << Player2Layer;
                }
                else if ((light.cullingMask & (1 << alwaysOnTop)) != 0)
                {
                    light.cullingMask |= 1 << Player2Layer;
                }
            }
            SweepLights.Clear();
        }
    }
}
