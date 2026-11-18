using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ULTRAKILL.Portal;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Portals and mirrors (Fraud, layer 8) for two players. The game's portal system was written for one camera and
    /// one player:
    /// - Drawing. Each frame one portal renderer (<c>PortalRenderV2</c>) works out what "the" camera sees through every
    ///   portal, renders those views into textures made from "the" renderer's, and a command buffer on the main camera
    ///   draws them onto the portal surfaces. Player 2's camera had none of that: portals showed whatever was behind
    ///   them. Player 2 now has a second portal renderer (with its own portal camera and textures, sized to their
    ///   half), set up for player 2's camera right after the game sets up player 1's, and drawn just before player 2's
    ///   camera draws. Each camera binds its own renderer's textures before it draws, and the portal manager's
    ///   <c>render</c> field follows the current player like a per-player singleton (player 2's auto-aim reads player
    ///   2's portal views).
    /// - Walking through. The portal manager checks one "player traveller" each physics step and frame; player 2 is
    ///   checked the same way right after player 1.
    /// Nothing changes in levels without portals (every level has the portal manager, most have no portals).
    /// </summary>
    internal static class SplitPortals
    {
        private static readonly AccessTools.FieldRef<PortalManagerV2, IPortalTraveller> PlayerTraveller =
            AccessTools.FieldRefAccess<PortalManagerV2, IPortalTraveller>("playerTraveller");

        private static readonly AccessTools.FieldRef<PortalManagerV2, Dictionary<int, Vector3>> LastPositions =
            AccessTools.FieldRefAccess<PortalManagerV2, Dictionary<int, Vector3>>("lastTravellerPositions");

        private static readonly AccessTools.FieldRef<PortalManagerV2, bool> ManagerInitialized =
            AccessTools.FieldRefAccess<PortalManagerV2, bool>("initialized");

        private delegate bool CheckPlayerTraversalsCall(PortalManagerV2 self, out ValueTuple<IPortalTraveller, PortalTravelDetails> result);

        private static readonly CheckPlayerTraversalsCall CheckPlayerTraversals = (CheckPlayerTraversalsCall)Delegate.CreateDelegate(
            typeof(CheckPlayerTraversalsCall), null, AccessTools.Method(typeof(PortalManagerV2), "CheckPlayerTraversals"));

        // The portal renderer's own textures, which each camera binds before it draws (see BindTextures).
        private static readonly AccessTools.FieldRef<PortalRenderV2, RenderTexture> CompositeColor = AccessTools.FieldRefAccess<PortalRenderV2, RenderTexture>("portalCompositeColor");
        private static readonly AccessTools.FieldRef<PortalRenderV2, RenderTargetIdentifier[]> CompositeIds = AccessTools.FieldRefAccess<PortalRenderV2, RenderTargetIdentifier[]>("portalCompositeIdentifiers");
        private static readonly AccessTools.FieldRef<PortalRenderV2, RenderTargetIdentifier> OcclusionId = AccessTools.FieldRefAccess<PortalRenderV2, RenderTargetIdentifier>("portalOcclusionDataIdentifier");
        private static readonly AccessTools.FieldRef<PortalRenderV2, RenderTargetIdentifier[]> CompositeOcclusionIds = AccessTools.FieldRefAccess<PortalRenderV2, RenderTargetIdentifier[]>("portalCompositeOcclusionDataIdentifiers");
        private static readonly AccessTools.FieldRef<PortalRenderV2, int> BitsetMaxMip = AccessTools.FieldRefAccess<PortalRenderV2, int>("bitsetMaxMip");
        private static readonly AccessTools.FieldRef<PortalRenderV2, PostProcessV2_Handler> RendererOf = AccessTools.FieldRefAccess<PortalRenderV2, PostProcessV2_Handler>("pph");

        // Lights on the far side of portals, which the portal surfaces and nearby geometry are lit by: each renderer
        // works them out for its own player and sets them as shader globals, so they're bound per camera too.
        private static readonly AccessTools.FieldRef<PortalRenderV2, int> LightCount = AccessTools.FieldRefAccess<PortalRenderV2, int>("portalLightCount");
        private static readonly AccessTools.FieldRef<PortalRenderV2, Vector4[]> LightPositions = AccessTools.FieldRefAccess<PortalRenderV2, Vector4[]>("globalPortalLightPositions");
        private static readonly AccessTools.FieldRef<PortalRenderV2, Vector4[]> LightDirs = AccessTools.FieldRefAccess<PortalRenderV2, Vector4[]>("globalPortalLightDirs");
        private static readonly AccessTools.FieldRef<PortalRenderV2, Vector4[]> LightColors = AccessTools.FieldRefAccess<PortalRenderV2, Vector4[]>("globalPortalLightColors");
        private static readonly AccessTools.FieldRef<PortalRenderV2, Vector4[]> LightAttens = AccessTools.FieldRefAccess<PortalRenderV2, Vector4[]>("globalPortalLightAttens");
        private static readonly AccessTools.FieldRef<PortalRenderV2, Vector4[]> LightPlanes = AccessTools.FieldRefAccess<PortalRenderV2, Vector4[]>("globalPortalLightPlanes");
        private static readonly int LightCountId = Shader.PropertyToID("_PortalLightCount");
        private static readonly int LightPositionsId = Shader.PropertyToID("_PortalLightPositions");
        private static readonly int LightDirsId = Shader.PropertyToID("_PortalLightDirs");
        private static readonly int LightColorsId = Shader.PropertyToID("_PortalLightColors");
        private static readonly int LightAttensId = Shader.PropertyToID("_PortalLightAttens");
        private static readonly int LightPlanesId = Shader.PropertyToID("_PortalLightPlanes");

        /// <summary>Test bridge: bind each player's portal lights per camera (on), or leave the last renderer's for both.</summary>
        public static bool BindLights = true;

        /// <summary>Test bridge: bind each player's stain pictures for their portal views (on), or not (the red tint).</summary>
        public static bool BindStains = true;

        private static readonly int BloodstainTexId = Shader.PropertyToID("_BloodstainTex");
        private static readonly int OilStainTexId = Shader.PropertyToID("_OilStainTex");
        private static readonly int WorldNormalId = Shader.PropertyToID("_WorldNormal");
        private static readonly int ProjectionParamsNonObliqueId = Shader.PropertyToID("_ProjectionParams_NonOblique");
        private static readonly int InvProjectionNonObliqueId = Shader.PropertyToID("_InvProjection_NonOblique");
        private static readonly int ZBufferParamsNonObliqueId = Shader.PropertyToID("_ZBufferParams_NonOblique");

        private static readonly int PortalDepthId = Shader.PropertyToID("_PortalDepth");
        private static readonly int PortalOcclusionDataId = Shader.PropertyToID("_PortalOcclusionData");
        private static readonly int PortalCompositeColorId = Shader.PropertyToID("_PortalCompositeColor");
        private static readonly int PortalCompositeOutlineId = Shader.PropertyToID("_PortalCompositeOutlineData");
        private static readonly int PortalCompositeOcclusionId = Shader.PropertyToID("_PortalCompositeOcclusion");

        /// <summary>Settings player 2's portal renderer copies from the level's.</summary>
        private static readonly string[] CopiedRenderFields =
        {
            "doOcclusionPass", "portalCompositeMaterial", "portalMaterial", "portalBitset64DownsampleMat", "fakeRecursionCopy",
            "obliqueCutoff", "minPortalPixelArea", "occluderMesh",
        };

        // The renderer keeps one working list in a static field: player 2's renderer keeps its own copy out of it.
        private static readonly FieldInfo ViewStack = AccessTools.Field(typeof(PortalRenderV2), "portalViewStack");

        /// <summary>
        /// Portals smaller than this share of a player's picture don't get their own view in split-screen (the game's
        /// limit is 2 pixels). Each view is a whole extra render, and a corridor of portal doors has dozens a few
        /// pixels across: at 1/10000 (about 20 x 20 pixels on a 4K half) a portal-heavy corridor in 8-2 went from 145
        /// to 167 fps with no visible change.
        /// </summary>
        private const float MinPortalShare = 1f / 10000f;

        private static float gameMinPortalArea = 2f;

        private static SplitSession session;
        private static PortalManagerV2 manager;
        private static readonly PortalRenderV2[] Renders = new PortalRenderV2[2];
        private static Camera player2PortalCamera;
        private static readonly CommandBuffer BindBuffer = new CommandBuffer { name = "Splitscreen portal textures" };

        private static object sharedViewStack;
        private static object player2ViewStack;

        // Player 2's renderer until it's destroyed (which can come after split-screen ends).
        private static PortalRenderV2 player2RenderObject;

        // Player 2's portal check: where they were at the last check.
        private static NewMovement player2Traveller;
        private static Vector3 player2Last;
        private static bool player2LastValid;

        /// <summary>Test bridge only: player 2's portal handling off, as before (for before/after pictures).</summary>
        public static bool DevOff;

        /// <summary>True while the level has a portal manager and player 2 has their own portal renderer.</summary>
        public static bool Active { get; private set; }

        /// <summary>Player 2's portal renderer has started (it needs player 2's picture to exist).</summary>
        public static bool Player2RenderStarted { get; private set; }

        /// <summary>The level has portals switched on at some point (most levels have none).</summary>
        public static bool HasPortals => Active && (object)manager != null && manager != null && manager.portalCount > 0;

        /// <summary>For the test bridge: portal crossings per player, and player 2's portal set-ups and draws.</summary>
        public static readonly int[] Travels = new int[2];
        public static int Player2Setups;
        public static int Player2Draws;
        private static bool loggedSetupError;

        public static void Begin(SplitSession current)
        {
            End();
            session = current;
            manager = MonoSingleton<PortalManagerV2>.Instance;
            if (manager == null)
            {
                return;
            }
            Renders[PlayerContext.P1] = manager.render != null ? manager.render : manager.GetComponent<PortalRenderV2>();
            if (Renders[PlayerContext.P1] == null || manager.portalCamera == null)
            {
                Plugin.Log.LogWarning("Portals: the level's portal manager has no renderer or portal camera; portals stay player 1's");
                return;
            }
            gameMinPortalArea = Renders[PlayerContext.P1].minPortalPixelArea;

            Scene scene = session.P1.Root.scene;
            GameObject holder = new GameObject("Splitscreen Player 2 Portal Render");
            holder.SetActive(false);
            SceneManager.MoveGameObjectToScene(holder, scene);
            PortalRenderV2 render = holder.AddComponent<PortalRenderV2>();
            foreach (string name in CopiedRenderFields)
            {
                FieldInfo field = AccessTools.Field(typeof(PortalRenderV2), name);
                if (field == null)
                {
                    Plugin.Log.LogWarning($"Portals: the portal renderer has no {name} in this game version; player 2's portals may look wrong");
                    continue;
                }
                field.SetValue(render, field.GetValue(Renders[PlayerContext.P1]));
            }

            // Its own portal camera: the game's renders each portal view through it, moving and re-aiming it each time.
            GameObject cameraObject = new GameObject("Splitscreen Player 2 Portal Camera");
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            player2PortalCamera = cameraObject.AddComponent<Camera>();
            player2PortalCamera.CopyFrom(manager.portalCamera);
            player2PortalCamera.enabled = manager.portalCamera.enabled;

            Owners.Mark(holder, PlayerContext.P2);
            Owners.Mark(cameraObject, PlayerContext.P2);
            // Its Start, Render and the rest run as player 2, so it takes player 2's renderer (picture, buffers).
            ContextPatcher.PatchTypes(new[] { typeof(PortalRenderV2) });
            session.Own(holder);
            session.Own(cameraObject);
            Renders[PlayerContext.P2] = render;
            player2RenderObject = render;
            int previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                holder.SetActive(true);
            }
            finally
            {
                PlayerContext.Exit(previous);
            }

            Active = true;
            PlayerContext.Switched = OnSwitch;
            OnSwitch(PlayerContext.Current);
            string extras = string.Join(", ", manager.portalCamera.GetComponents<Component>().Select(c => c.GetType().Name));
            Plugin.Log.LogInfo($"Portals: player 2 has their own portal renderer ({manager.portalCount} portals so far; level portal camera has {extras})");
        }

        public static void End()
        {
            if (Active && (object)manager != null && manager != null)
            {
                manager.render = Renders[PlayerContext.P1];
                if (Renders[PlayerContext.P1] != null)
                {
                    Renders[PlayerContext.P1].minPortalPixelArea = gameMinPortalArea;
                }
            }
            PlayerContext.Switched = null;
            Active = false;
            session = null;
            manager = null;
            Renders[0] = Renders[1] = null;
            player2PortalCamera = null;
            player2Traveller = null;
            player2LastValid = false;
            Player2RenderStarted = false;
            Travels[0] = Travels[1] = 0;
            Player2Setups = Player2Draws = 0;
            loggedSetupError = false;
            DevOff = false;
            DevKeepGameMinArea = false;
        }

        /// <summary>The portal manager's renderer is the current player's (the switch calls this).</summary>
        private static void OnSwitch(int slot)
        {
            PortalRenderV2 render = Renders[slot];
            if ((object)render != null && (object)manager != null)
            {
                manager.render = render;
            }
        }

        public static bool IsPlayer2Render(PortalRenderV2 render)
        {
            return (object)render != null && (object)render == Renders[PlayerContext.P2];
        }

        /// <summary>Player 2's renderer, also after split-screen ended (it's destroyed later).</summary>
        public static bool IsPlayer2RenderObject(PortalRenderV2 render)
        {
            return (object)render != null && (object)render == player2RenderObject;
        }

        public static PortalRenderV2 RenderOf(int slot)
        {
            return Renders[slot];
        }

        // ---- Player 2's renderer's lifecycle -------------------------------------------------------------------------

        /// <summary>Before player 2's renderer starts: it replaces the shared working list; keep the level's.</summary>
        public static void BeforePlayer2Start()
        {
            player2ViewStack = null;
            sharedViewStack = ViewStack?.GetValue(null);
        }

        public static void AfterPlayer2Start(bool started)
        {
            if (ViewStack != null)
            {
                player2ViewStack = ViewStack.GetValue(null);
                ViewStack.SetValue(null, sharedViewStack);
            }
            sharedViewStack = null;
            Player2RenderStarted = started;
            if (started)
            {
                Plugin.Log.LogInfo("Portals: player 2's portal renderer started");
            }
        }

        /// <summary>
        /// Before player 2's renderer is destroyed: it disposes the shared working list, so it gets its own copy back
        /// for that. False if it never started (it would dispose lists it never made).
        /// </summary>
        public static bool BeforePlayer2Destroy()
        {
            if (player2ViewStack == null)
            {
                return false;
            }
            sharedViewStack = ViewStack.GetValue(null);
            ViewStack.SetValue(null, player2ViewStack);
            return true;
        }

        public static void AfterPlayer2Destroy()
        {
            if (player2ViewStack != null)
            {
                ViewStack.SetValue(null, sharedViewStack);
                player2ViewStack = null;
            }
            sharedViewStack = null;
            player2RenderObject = null;
        }

        // ---- Walking through portals ----------------------------------------------------------------------------------

        /// <summary>The portal manager keeps one player; player 2's V1 registering itself is kept here instead.</summary>
        public static bool TakePlayer2(IPortalTraveller traveller)
        {
            SplitSession current = SplitSession.Current;
            if (current == null || !(traveller is NewMovement movement) || movement != current.P2.Movement)
            {
                return false;
            }
            player2Traveller = movement;
            player2LastValid = false;
            return true;
        }

        /// <summary>Player 2's crouch moved them through a portal and told the manager where they are now.</summary>
        public static void Player2Updated(IPortalTraveller traveller)
        {
            if ((object)traveller == player2Traveller && player2Traveller != null)
            {
                player2Last = player2Traveller.travellerPosition;
                player2LastValid = true;
            }
        }

        /// <summary>
        /// Player 2's portal check, the same as the game's for its one player: in the physics step (from where they
        /// were at the last step) and in the frame (if they didn't travel this frame already).
        /// </summary>
        public static void CheckPlayer2(PortalManagerV2 portalManager, bool frame)
        {
            NewMovement p2 = player2Traveller;
            if (p2 == null || portalManager.portalCount == 0 || DevOff)
            {
                return;
            }
            if (!player2LastValid || p2.dead || !p2.gameObject.activeInHierarchy)
            {
                player2Last = p2.travellerPosition;
                player2LastValid = true;
                return;
            }
            if (frame && Time.frameCount == p2.lastTraversalFrame)
            {
                return;
            }
            Dictionary<int, Vector3> last = LastPositions(portalManager);
            ref IPortalTraveller traveller = ref PlayerTraveller(portalManager);
            IPortalTraveller player1 = traveller;
            int id = p2.id;
            last[id] = player2Last;
            traveller = p2;
            int saved = PlayerContext.Save();
            PlayerContext.Enter(PlayerContext.P2);
            PlayerContext.Actor = PlayerContext.ActorKind.None;
            bool travelled = false;
            try
            {
                if (CheckPlayerTraversals(portalManager, out ValueTuple<IPortalTraveller, PortalTravelDetails> result))
                {
                    Traverse(portalManager, result.Item1, result.Item2);
                    travelled = true;
                }
            }
            finally
            {
                PlayerContext.Restore(saved);
                traveller = player1;
                last.Remove(id);
            }
            if (!frame || travelled)
            {
                player2Last = p2.travellerPosition;
            }
        }

        /// <summary>What the manager does with a crossing it found (the same steps as its own TraverseAndCallBack).</summary>
        private static void Traverse(PortalManagerV2 portalManager, IPortalTraveller traveller, PortalTravelDetails details)
        {
            if (details.blocked)
            {
                traveller.OnTeleportBlocked(details);
                return;
            }
            bool? passed = traveller.OnTravel(details);
            if (passed == true)
            {
                portalManager.TravellerCallback(in traveller, in details);
            }
            else if (passed == false)
            {
                traveller.OnTeleportBlocked(details);
            }
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        /// <summary>Before a player's portal views are worked out: the smallest portal that gets a view, for their picture's size.</summary>
        public static void SizeLimit(int slot)
        {
            PortalRenderV2 render = Renders[slot];
            PostProcessV2_Handler renderer = session?.Rigs[slot]?.Renderer;
            if (render == null || renderer == null || renderer.mainTex == null || DevKeepGameMinArea)
            {
                return;
            }
            render.minPortalPixelArea = Mathf.Max(gameMinPortalArea, renderer.mainTex.width * renderer.mainTex.height * MinPortalShare);
        }

        /// <summary>Test bridge only: leave the smallest-portal limit as set (portalminarea).</summary>
        public static bool DevKeepGameMinArea;

        /// <summary>True when player 1's picture isn't drawn (they're down): the game's portal set-up for them can wait.</summary>
        public static bool Player1Hidden()
        {
            Camera camera = session?.P1.MainCamera;
            return camera != null && !camera.enabled;
        }

        /// <summary>
        /// Works out what player 2's camera sees through every portal and renders its portal depth pass, right after
        /// the game did the same for player 1 (end of the portal manager's frame).
        /// </summary>
        public static void SetupPlayer2(PortalManagerV2 portalManager)
        {
            PortalRenderV2 render = Renders[PlayerContext.P2];
            PlayerRig rig = session?.P2;
            if (!Player2RenderStarted || DevOff || render == null || rig == null || portalManager.portalCount == 0 || !ManagerInitialized(portalManager))
            {
                return;
            }
            if (rig.MainCamera == null || !rig.MainCamera.enabled || rig.Renderer == null || rig.Renderer.mainTex == null || rig.Renderer.depthBuffer == null)
            {
                return;
            }
            int saved = PlayerContext.Save();
            PlayerContext.Enter(PlayerContext.P2);
            float fov = rig.MainCamera.fieldOfView;
            bool ownFog = SplitFog.PushOwn(PlayerContext.P2);
            try
            {
                SplitView.ApplyDrawFov(rig.MainCamera, PlayerContext.P2);
                SizeLimit(PlayerContext.P2);
                render.Setup(portalManager.Scene, rig.MainCamera, player2PortalCamera);
                Player2Setups++;
            }
            catch (Exception e)
            {
                if (!loggedSetupError)
                {
                    loggedSetupError = true;
                    Plugin.Log.LogError($"Portals: player 2's portal set-up failed (logged once): {e}");
                }
            }
            finally
            {
                rig.MainCamera.fieldOfView = fov;
                if (ownFog)
                {
                    SplitFog.PopOwn();
                }
                PlayerContext.Restore(saved);
            }
        }

        /// <summary>Which player's camera this is (their world camera), or -1.</summary>
        public static int SlotOfCamera(Camera camera)
        {
            if (session == null || camera == null)
            {
                return -1;
            }
            if (camera == session.P1.MainCamera)
            {
                return PlayerContext.P1;
            }
            return camera == session.P2.MainCamera ? PlayerContext.P2 : -1;
        }

        /// <summary>
        /// Points the portal textures the main camera's portal surfaces read at this player's own (both renderers set
        /// them during their set-up, so after player 2's they'd be player 2's for both cameras).
        /// </summary>
        public static void BindTextures(int slot)
        {
            PortalRenderV2 render = Renders[slot];
            if (render == null || CompositeColor(render) == null)
            {
                return;
            }
            RenderTargetIdentifier[] composite = CompositeIds(render);
            RenderTargetIdentifier[] occlusion = CompositeOcclusionIds(render);
            PostProcessV2_Handler renderer = RendererOf(render);
            if (composite == null || composite.Length < 2 || occlusion == null || occlusion.Length == 0 || renderer == null || renderer.depthBuffer == null)
            {
                return;
            }
            int maxMip = BitsetMaxMip(render);
            BindBuffer.Clear();
            BindBuffer.SetGlobalTexture(PortalDepthId, renderer.depthBuffer.depthBuffer);
            BindBuffer.SetGlobalTexture(PortalOcclusionDataId, render.doOcclusionPass && maxMip > 0 && maxMip <= occlusion.Length ? occlusion[maxMip - 1] : OcclusionId(render));
            BindBuffer.SetGlobalTexture(PortalCompositeColorId, composite[0]);
            BindBuffer.SetGlobalTexture(PortalCompositeOutlineId, composite[1]);
            BindBuffer.SetGlobalTexture(PortalCompositeOcclusionId, occlusion[0]);
            // Portal views are drawn with the blood and oil stains laid over them, read from the stain picture the
            // camera's own stain pass names in shader globals (with its normals and projection). Those globals hold
            // whichever camera's pass ran last: player 2's, whose stain picture is left cleared to white, and the stain
            // overlay then turned player 1's portal views red. Each camera's portal views get their own player's.
            if (BindStains && renderer.reusableBufferB != null && renderer.mainCam != null)
            {
                Camera cam = renderer.mainCam;
                BindBuffer.SetGlobalTexture(BloodstainTexId, renderer.reusableBufferB.colorBuffer);
                BindBuffer.SetGlobalTexture(OilStainTexId, renderer.reusableBufferB.colorBuffer);
                if (renderer.viewNormal != null)
                {
                    BindBuffer.SetGlobalTexture(WorldNormalId, renderer.viewNormal.colorBuffer);
                }
                BindBuffer.SetGlobalVector(ProjectionParamsNonObliqueId, PostProcessV2_Handler.GetProjectionParams(cam));
                BindBuffer.SetGlobalMatrix(InvProjectionNonObliqueId, cam.projectionMatrix.inverse);
                BindBuffer.SetGlobalVector(ZBufferParamsNonObliqueId, PostProcessV2_Handler.ZBufferParams(cam));
            }
            if (BindLights && LightPositions(render) != null)
            {
                BindBuffer.SetGlobalFloat(LightCountId, LightCount(render));
                BindBuffer.SetGlobalVectorArray(LightPositionsId, LightPositions(render));
                BindBuffer.SetGlobalVectorArray(LightDirsId, LightDirs(render));
                BindBuffer.SetGlobalVectorArray(LightColorsId, LightColors(render));
                BindBuffer.SetGlobalVectorArray(LightAttensId, LightAttens(render));
                BindBuffer.SetGlobalVectorArray(LightPlanesId, LightPlanes(render));
            }
            Graphics.ExecuteCommandBuffer(BindBuffer);
        }

        /// <summary>For the test bridge: each renderer's portal lights, and what's bound now.</summary>
        public static object DescribeLights()
        {
            return new
            {
                bind = BindLights,
                bound = Shader.GetGlobalFloat(LightCountId),
                renderers = Renders.Select((r, i) => r == null ? null : new
                {
                    player = i + 1,
                    count = LightCount(r),
                    colors = (LightColors(r) ?? new Vector4[0]).Take(LightCount(r)).Select(c => c.ToString("F2")).ToArray(),
                    positions = (LightPositions(r) ?? new Vector4[0]).Take(LightCount(r)).Select(c => c.ToString("F0")).ToArray(),
                }).ToArray(),
            };
        }

        /// <summary>For the test bridge.</summary>
        public static object Describe()
        {
            PortalManagerV2 m = MonoSingleton<PortalManagerV2>.Instance;
            return new
            {
                active = Active,
                manager = m != null,
                portals = m != null ? m.portalCount : 0,
                renderPortals = m != null && m.Scene != null && m.Scene.nativeScene.renderPortals.IsCreated ? m.Scene.nativeScene.renderPortals.Length : 0,
                initialized = m != null && ManagerInitialized(m),
                traveller = m != null ? DescribeTraveller(PlayerTraveller(m)) : null,
                player2Traveller = player2Traveller != null,
                player2RenderStarted = Player2RenderStarted,
                travels = Travels.ToArray(),
                player2Setups = Player2Setups,
                player2Draws = Player2Draws,
                occlusionPass = Renders[0] != null && Renders[0].doOcclusionPass,
                views = Renders.Select(r => r != null && r.renderDatas.IsCreated ? r.renderDatas.Length : -1).ToArray(),
                textures = Renders.Select(r => r != null && CompositeColor(r) != null ? CompositeColor(r).width + "x" + CompositeColor(r).height : null).ToArray(),
                renderNow = m != null && m.render != null ? (IsPlayer2Render(m.render) ? 2 : 1) : 0,
            };
        }

        private static string DescribeTraveller(IPortalTraveller traveller)
        {
            if (traveller is NewMovement movement)
            {
                return session != null && movement == session.P2.Movement ? "player 2" : "player 1";
            }
            return traveller?.GetType().Name;
        }
    }
}
