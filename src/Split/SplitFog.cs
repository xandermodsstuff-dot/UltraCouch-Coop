using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Fog for two players. Fog is one world setting (<c>RenderSettings</c>), changed by fog areas a player walks into
    /// (<c>FogEnabler</c>: a cooling chamber's thick fog, a room's fog colour), so with the players in different areas
    /// both got the fog of whichever area was walked into last. Each player now has their own fog: what the fog areas
    /// they walked into would have left them with. The world setting follows the last area walked into (with the game's
    /// own fading in and out); a player whose own fog is different gets it while their camera draws, and the world
    /// setting back afterwards. A fog change nobody walked into (a script, a room coming on) is for both.
    /// </summary>
    internal static class SplitFog
    {
        private struct Fog
        {
            public bool On;
            public Color Color;
            public float Start;
            public float End;

            public static Fog Now()
            {
                return new Fog { On = RenderSettings.fog, Color = RenderSettings.fogColor, Start = RenderSettings.fogStartDistance, End = RenderSettings.fogEndDistance };
            }

            public void Apply()
            {
                if (RenderSettings.fog != this.On) RenderSettings.fog = this.On;
                if (RenderSettings.fogColor != this.Color) RenderSettings.fogColor = this.Color;
                if (RenderSettings.fogStartDistance != this.Start) RenderSettings.fogStartDistance = this.Start;
                if (RenderSettings.fogEndDistance != this.End) RenderSettings.fogEndDistance = this.End;
            }

            public bool Same(Fog other)
            {
                return this.On == other.On && (!this.On || (this.Color == other.Color && this.Start == other.Start && this.End == other.End));
            }

            public override string ToString()
            {
                return this.On ? $"on {this.Start:F0}-{this.End:F0} m #{ColorUtility.ToHtmlStringRGB(this.Color)}" : "off";
            }
        }

        private static readonly AccessTools.FieldRef<FogEnabler, bool> Activated = AccessTools.FieldRefAccess<FogEnabler, bool>("activated");

        // Each player's own fog, when it isn't the world setting's.
        private static readonly Fog?[] Own = new Fog?[2];

        // Where the world setting is heading (the last fog area's, once its fade is done).
        private static Fog worldTarget;
        private static SplitSession session;

        // The player whose walking into a fog area is running now, and whether it changed the world setting.
        private static int touching = -1;
        private static bool changedWorld;

        // The world setting while a player's camera draws with their own.
        private static Fog world;
        private static Camera swappedFor;

        /// <summary>Times a camera drew with its player's own fog, for the test bridge.</summary>
        public static int OwnFogDraws { get; private set; }

        public static void Begin(SplitSession current)
        {
            session = current;
            worldTarget = Fog.Now();
            Own[0] = Own[1] = null;
            Camera.onPreCull += OnPreCull;
            Camera.onPostRender += OnPostRender;
        }

        public static void End()
        {
            Camera.onPreCull -= OnPreCull;
            Camera.onPostRender -= OnPostRender;
            if (swappedFor != null)
            {
                world.Apply();
                swappedFor = null;
            }
            if (pushed)
            {
                PopOwn();
            }
            session = null;
            Own[0] = Own[1] = null;
            touching = -1;
            OwnFogDraws = 0;
        }

        /// <summary>A player was put next to their partner: they have the partner's fog.</summary>
        public static void MovedNextTo(int slot, int partner)
        {
            if (slot >= 0 && partner >= 0 && slot != partner)
            {
                Own[slot] = Own[partner];
            }
        }

        /// <summary>A checkpoint restart: both players have the world's fog.</summary>
        public static void Restart()
        {
            Own[0] = Own[1] = null;
        }

        public static void BeforeTouch(int slot)
        {
            touching = slot;
            changedWorld = false;
        }

        /// <summary>
        /// After a player walked into a fog area: if it didn't change the world setting for them (one-time, and their
        /// partner already set it off), they still get its fog.
        /// </summary>
        public static void AfterTouch(FogEnabler area, int slot)
        {
            if (!changedWorld && slot >= 0)
            {
                Fog target = TargetOf(area);
                Own[slot] = target.Same(worldTarget) ? (Fog?)null : target;
            }
            touching = -1;
        }

        /// <summary>
        /// A fog area is about to change the world setting. Walked into by a player: the other player keeps the fog
        /// they had. Set off some other way: it's for both.
        /// </summary>
        public static void BeforeActivate(FogEnabler area)
        {
            if (session == null || (area.oneTime && Activated(area)))
            {
                return;
            }
            Fog target = TargetOf(area);
            if (touching >= 0)
            {
                int other = 1 - touching;
                if (Own[other] == null && !target.Same(worldTarget))
                {
                    Own[other] = worldTarget;
                }
                Own[touching] = null;
                changedWorld = true;
            }
            else
            {
                Own[0] = Own[1] = null;
            }
            worldTarget = target;
        }

        /// <summary>
        /// A player walked through a portal that sets the fog on the far side (<c>Portal.SetUpdatedSkyFog</c>): the world
        /// setting becomes that, for them; the other player keeps the fog they had.
        /// </summary>
        public static void PlayerChanged(int slot, bool on, Color color, float start, float end)
        {
            if (session == null || slot < 0)
            {
                return;
            }
            Fog target = new Fog { On = on, Color = color, Start = start, End = end };
            int other = 1 - slot;
            if (Own[other] == null && !target.Same(worldTarget))
            {
                Own[other] = worldTarget;
            }
            Own[slot] = null;
            worldTarget = target;
            if (pushed)
            {
                pushedWorld = target;
            }
        }

        private static bool pushed;
        private static Fog pushedWorld;

        /// <summary>
        /// Gives the world setting a player's own fog while the portal system works out that player's portal views
        /// (it reads the fog then, and puts it back after each portal it draws). False if the player has none.
        /// </summary>
        public static bool PushOwn(int slot)
        {
            if (session == null || pushed || swappedFor != null || !(Own[slot] is Fog own))
            {
                return false;
            }
            pushedWorld = Fog.Now();
            pushed = true;
            own.Apply();
            return true;
        }

        public static void PopOwn()
        {
            if (pushed)
            {
                pushed = false;
                pushedWorld.Apply();
            }
        }

        /// <summary>
        /// The portal system draws each portal's view with its own fog and then puts back the fog it read when it set
        /// up: the player's own fog goes back on before their camera draws.
        /// </summary>
        public static void Reapply(Camera camera)
        {
            if (swappedFor != null && camera == swappedFor)
            {
                for (int slot = 0; slot < 2; slot++)
                {
                    if (Own[slot] is Fog own && camera == session?.Rigs[slot]?.MainCamera)
                    {
                        own.Apply();
                        return;
                    }
                }
            }
        }

        /// <summary>The fog a fog area leaves its player with (as its Activate sets it, once any fade is done).</summary>
        private static Fog TargetOf(FogEnabler area)
        {
            Fog fog = worldTarget;
            fog.On = !area.disable;
            if (area.changeFogSettings)
            {
                fog.Color = area.fogColor;
                fog.Start = area.fogMinimum;
                fog.End = area.fogMaximum;
            }
            return fog;
        }

        private static void OnPreCull(Camera camera)
        {
            if (session == null || swappedFor != null)
            {
                return;
            }
            for (int slot = 0; slot < 2; slot++)
            {
                if (Own[slot] is Fog own && camera == session.Rigs[slot]?.MainCamera)
                {
                    world = Fog.Now();
                    own.Apply();
                    swappedFor = camera;
                    OwnFogDraws++;
                    return;
                }
            }
        }

        private static void OnPostRender(Camera camera)
        {
            if (swappedFor != null && camera == swappedFor)
            {
                world.Apply();
                swappedFor = null;
            }
        }

        /// <summary>For the test bridge: each player's fog, and where the world setting is heading.</summary>
        public static object Describe()
        {
            return new
            {
                world = Fog.Now().ToString(),
                worldTarget = worldTarget.ToString(),
                own = new[] { Own[0]?.ToString(), Own[1]?.ToString() },
                ownFogDraws = OwnFogDraws,
            };
        }
    }
}
