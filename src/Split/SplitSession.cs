using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UltrakillSplitscreen
{
    /// <summary>One player's objects: the V1 tree and the per-player helpers that live outside it.</summary>
    internal sealed class PlayerRig
    {
        public int Slot;
        public GameObject Root;
        public NewMovement Movement;
        public CameraController CameraController;
        public Camera MainCamera;
        public Camera HudCamera;
        public Camera VirtualCamera;
        public InputManager Input;
        public PlayerTracker Tracker;
        public PostProcessV2_Handler Renderer;
        public WeaponWheel Wheel;
        public AssistController Assists;
    }

    /// <summary>
    /// A two-player level. Created when a level loads (before anything in it has had its first frame): clones
    /// player 1's V1 into player 2, gives player 2 its own input manager, player tracker and renderer, and turns
    /// on the "current player" switch.
    /// </summary>
    internal sealed class SplitSession
    {
        /// <summary>
        /// Level-wide singletons that happen to sit inside the player's tree. Player 2's copies are removed, so
        /// there's still exactly one of each and it stays player 1's.
        /// </summary>
        private static readonly HashSet<Type> SharedSingletonsInRig = new HashSet<Type>
        {
            typeof(CheatsController),
            typeof(FinalRank),
            typeof(ChallengeManager),
            typeof(WorkshopMapEndRating),
        };

        public static SplitSession Current { get; private set; }

        /// <summary>Each player's flat HUD overlay (crosshair, hurt flash...), or null if the level has none.</summary>
        public PlayerOverlay Overlay { get; private set; }

        /// <summary>Each half's copy of the level messages, subtitles and boss bars, or null without an overlay.</summary>
        public SharedHudMirror HudMirror { get; private set; }

        public readonly PlayerRig[] Rigs = new PlayerRig[2];
        private readonly List<GameObject> ownedObjects = new List<GameObject>();

        public PlayerRig P1 => this.Rigs[PlayerContext.P1];
        public PlayerRig P2 => this.Rigs[PlayerContext.P2];

        public static SplitSession Start(NewMovement p1Movement)
        {
            End();
            SplitSession session = new SplitSession();
            session.Create(p1Movement);
            Current = session;
            // Needs the session to be current (player 2's spawner arms are built as player 2).
            try
            {
                SplitSandbox.Begin(session);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Sandbox: couldn't give player 2 their own spawner arms: {e}");
            }
            try
            {
                SplitPvp.Begin(session);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"PvP: couldn't set up the players' hit-boxes; PvP hits won't land: {e}");
                SplitPvp.End();
            }
            return session;
        }

        public static void End()
        {
            if (Current == null)
            {
                return;
            }
            SplitArenas.End();
            SplitCyberGrind.End();
            SplitSandbox.End();
            SplitPvp.End();
            SplitTriggerLoops.End();
            SplitRegroup.End();
            SplitLevelEnd.End();
            SplitCutscenes.End();
            HintHud.End();
            KeyboardSetupHud.End();
            Current.HudMirror?.End();
            SplitLevelFlowStats.Reset();
            SplitInput.End();
            BodyVisibility.End();
            V1Colors.End();
            SplitShaderGlobals.End();
            SplitMenu.End();
            SplitZones.End();
            SplitRooms.End();
            SplitAudio.End();
            SplitFog.End();
            SplitHudText.End();
            SplitLevelStats.End();
            SkyboxPlayer2CameraPatch.Drawn = 0;
            ShopPointerPatch.End();
            SplitEnemies.End();
            SplitDamage.End();
            SplitHurtZones.End();
            SplitDeath.End();
            SplitPortals.End();
            SplitTheatreSky.End();
            ParryFlashPatch.Shown.Clear();
            ViewIsolation.End();
            ContextWarmUp.End();
            ContextPatcher.ResetTouches();
            PlayerContext.End();
            SplitSettings.End();
            Owners.Clear();
            SplitView.EndFov();
            SplitView.Reset(Current.P1);
            Current.Overlay?.End();
            PlayerStore.FlushAll();
            foreach (GameObject go in Current.ownedObjects)
            {
                if (go != null)
                {
                    UnityEngine.Object.Destroy(go);
                }
            }
            Current = null;
        }

        private void Create(NewMovement p1Movement)
        {
            GameObject p1Root = p1Movement.gameObject;
            Scene scene = p1Root.scene;

            // Anything instantiated under an inactive parent stays asleep (no Awake) until we choose.
            GameObject holder = new GameObject("Splitscreen Player 2 (setup)");
            SceneManager.MoveGameObjectToScene(holder, scene);
            holder.SetActive(false);

            GameObject p2Root = UnityEngine.Object.Instantiate(p1Root, holder.transform);
            p2Root.name = "Player 2";
            p2Root.transform.SetPositionAndRotation(SpawnBeside(p1Root.transform), p1Root.transform.rotation);

            // Some of these hide their own object when they start (the results panel does), so without them their
            // object would stay visible: switch it off too, unless it's V1 itself.
            foreach (MonoSingleton shared in p2Root.GetComponentsInChildren<MonoSingleton>(true).Where(s => SharedSingletonsInRig.Contains(s.GetType())))
            {
                if (shared.gameObject != p2Root)
                {
                    shared.gameObject.SetActive(false);
                }
                UnityEngine.Object.DestroyImmediate(shared);
            }

            PlayerRig p1 = Describe(PlayerContext.P1, p1Root);
            PlayerRig p2 = Describe(PlayerContext.P2, p2Root);
            p1.Input = MonoSingleton<InputManager>.Instance;
            p1.Tracker = MonoSingleton<PlayerTracker>.Instance;
            p1.Renderer = MonoSingleton<PostProcessV2_Handler>.Instance;

            // One pair of ears, and Camera.main stays player 1's.
            foreach (AudioListener listener in p2Root.GetComponentsInChildren<AudioListener>(true))
            {
                listener.enabled = false;
            }
            p2.MainCamera.tag = "Untagged";
            p2.CameraController.cam = p2.MainCamera;

            p2.Input = this.AddHelper<InputManager>(holder, "Player 2 Input");
            SplitSettings.Player2Manager = p2.Input;
            p2.Tracker = this.AddHelper<PlayerTracker>(holder, "Player 2 Tracker");
            CopyTrackerSettings(p1.Tracker, p2.Tracker);
            p2.Renderer = this.AddHelper<PostProcessV2_Handler>(holder, "Player 2 Renderer");
            CopyRendererSettings(p1.Renderer, p2.Renderer, p2);

            // Assists: player 2's own copy reads player 2's assist settings. The world-wide ones are
            // copied over from player 1's every frame (SharedAssistFields).
            p1.Assists = MonoSingleton<AssistController>.Instance;
            if (p1.Assists != null)
            {
                p2.Assists = this.AddHelper<AssistController>(holder, "Player 2 Assists");
                p2.Assists.punchAssistFrames = p1.Assists.punchAssistFrames;
            }

            // The controller weapon wheel sits on the shared full-screen overlay; player 2 gets a copy beside it
            // (placed in their half by SplitView). Active before waking, so its Start hides it on the first frame
            // exactly as the original's does.
            p1.Wheel = Resources.FindObjectsOfTypeAll<WeaponWheel>().FirstOrDefault(w => w.gameObject.scene == scene);
            GameObject p2WheelObject = null;
            if (p1.Wheel != null)
            {
                p2WheelObject = UnityEngine.Object.Instantiate(p1.Wheel.gameObject, holder.transform);
                p2WheelObject.name = p1.Wheel.name + " (Player 2)";
                p2WheelObject.SetActive(true);
                p2.Wheel = p2WheelObject.GetComponent<WeaponWheel>();
                Owners.Mark(p2WheelObject, PlayerContext.P2);
            }
            else
            {
                Plugin.Log.LogWarning("No weapon wheel in this level; player 2 won't have one");
            }

            // Player 2's flat HUD pieces (crosshair, hurt flash...) and every player 2 reference that pointed at
            // player 1's pieces on the shared overlay.
            ReferenceRemap remap = new ReferenceRemap();
            remap.AddTree(p1Root.transform, p2Root.transform);
            if (p2WheelObject != null)
            {
                remap.AddTree(p1.Wheel.transform, p2WheelObject.transform);
            }
            Canvas sharedOverlay = FindSharedOverlay(p1Movement);
            if (sharedOverlay != null)
            {
                this.Overlay = PlayerOverlay.Create(sharedOverlay, holder, remap);
                Owners.Mark(this.Overlay.Roots[1], PlayerContext.P2);
            }
            int rewritten = remap.Apply(p2Root)
                + (this.Overlay != null ? remap.Apply(this.Overlay.Roots[1]) : 0)
                + (p2WheelObject != null ? remap.Apply(p2WheelObject) : 0);
            Plugin.Log.LogInfo($"Player 2's references to player 1's objects re-pointed: {rewritten}");

            Owners.Mark(p1Root, PlayerContext.P1, body: true);
            Owners.Mark(p2Root, PlayerContext.P2, body: true);
            this.Rigs[0] = p1;
            this.Rigs[1] = p2;

            // Which singletons switch: every one found in player 1's tree (minus the level-wide ones), plus the helpers.
            Dictionary<Type, MonoSingleton[]> perPlayer = new Dictionary<Type, MonoSingleton[]>();
            foreach (MonoSingleton s1 in p1Root.GetComponentsInChildren<MonoSingleton>(true))
            {
                Type type = s1.GetType();
                if (SharedSingletonsInRig.Contains(type) || perPlayer.ContainsKey(type))
                {
                    continue;
                }
                MonoSingleton s2 = (MonoSingleton)p2Root.GetComponentInChildren(type, true);
                if (s2 == null)
                {
                    Plugin.Log.LogWarning($"Player 2 has no {type.Name}; it stays shared");
                    continue;
                }
                perPlayer[type] = new[] { s1, s2 };
            }
            perPlayer[typeof(InputManager)] = new MonoSingleton[] { p1.Input, p2.Input };
            perPlayer[typeof(PlayerTracker)] = new MonoSingleton[] { p1.Tracker, p2.Tracker };
            perPlayer[typeof(PostProcessV2_Handler)] = new MonoSingleton[] { p1.Renderer, p2.Renderer };
            if (p2.Assists != null)
            {
                perPlayer[typeof(AssistController)] = new MonoSingleton[] { p1.Assists, p2.Assists };
            }
            if (p2.Wheel != null)
            {
                perPlayer[typeof(WeaponWheel)] = new MonoSingleton[] { p1.Wheel, p2.Wheel };
            }
            // The power-up meter sits in each player's crosshair (their overlay), not in their V1: a power-up one player
            // picks up (dual wield) fills their own meter.
            PowerUpMeter meter1 = this.Overlay?.Roots[0].GetComponentInChildren<PowerUpMeter>(true);
            PowerUpMeter meter2 = this.Overlay?.Roots[1].GetComponentInChildren<PowerUpMeter>(true);
            if (meter1 != null && meter2 != null)
            {
                perPlayer[typeof(PowerUpMeter)] = new MonoSingleton[] { meter1, meter2 };
            }

            ContextPatcher.PatchTypesUnder(p1Root, p2Root, holder);
            ContextPatcher.PatchTypes(perPlayer.Keys);

            Dictionary<Type, MonoSingleton> before = SnapshotSingletons();
            PlayerContext.Begin(perPlayer);

            // Wake player 2 up as player 2: its Awake/OnEnable run right here, with player 2 current. The helpers go
            // first, because V1's OnEnable subscribes to its input manager's controls.
            int previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                foreach (Component helper in new Component[] { p2.Input, p2.Tracker, p2.Renderer, p2.Assists }.Where(h => h != null))
                {
                    Owners.Mark(helper.gameObject, PlayerContext.P2);
                    helper.transform.SetParent(null, false);
                    this.ownedObjects.Add(helper.gameObject);
                }
                p2Root.transform.SetParent(null, true);
                if (p2WheelObject != null)
                {
                    p2WheelObject.transform.SetParent(p1.Wheel.transform.parent, false);
                    this.ownedObjects.Add(p2WheelObject);
                }
                if (this.Overlay != null)
                {
                    this.Overlay.Roots[1].transform.SetParent(null, false);
                }
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
            this.ownedObjects.Add(p2Root);
            UnityEngine.Object.Destroy(holder);

            RestoreHijackedSingletons(before, p2Root);

            // Player 1's helpers live on shared objects; tag just those components, so per-player setting changes
            // and calls reach them as player 1's.
            foreach (Component helper in new Component[] { p1.Input, p1.Tracker, p1.Renderer, p1.Assists })
            {
                Owners.SetComponentOwner(helper, PlayerContext.P1);
            }
            SplitSettings.LoadPlayer2Bindings(p2.Input);
            Physics.IgnoreCollision(p1Movement.GetComponent<Collider>(), p2.Movement.GetComponent<Collider>(), true);
            IgnoreCollisionsBetween(p1Root, p2Root);

            ViewIsolation.Begin(this);
            SplitView.BeginFov(this);
            SplitInput.Begin(this);
            BodyVisibility.Begin(this);
            V1Colors.Begin(this);
            V1ColorTerminal.Begin();
            SplitShaderGlobals.Begin(this);
            ContextPatcher.WrapPhysicsCallbacks();
            SplitEnemies.Begin(this, remap);
            ContextWarmUp.Begin();
            SplitDeath.Begin(this);
            HintHud.Begin(this);
            KeyboardSetupHud.Begin(this);
            SplitArenas.Begin(this);
            SplitRegroup.Begin(this);
            SplitLevelEnd.Begin(this);
            SplitCutscenes.Begin(this);
            SplitTeleports.Begin();
            SplitLoadout.Begin();
            SplitCyberGrind.Begin();
            SplitLevelFlowStats.Reset();
            // The level's Limbo or space sky came on before player 2's renderer existed: player 2's draws it too.
            SkyboxBothRenderersPatch.AddExisting(p2.Renderer);
            // Fraud's portals, mirrors and theatre sky for player 2: if these fail (a game update), the level still
            // plays split, with portals and the theatre sky as player 1 sees them.
            try
            {
                SplitPortals.Begin(this);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Portals: couldn't give player 2 their own portal views; they see player 1's: {e}");
                SplitPortals.End();
            }
            try
            {
                SplitTheatreSky.Begin(this);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Theatre sky: couldn't give player 2 their own; they see player 1's: {e}");
                SplitTheatreSky.End();
            }
            SplitFog.Begin(this);
            if (this.Overlay != null)
            {
                try
                {
                    this.HudMirror = SharedHudMirror.Create(this.Overlay);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError($"Shared HUD: couldn't copy the level messages onto each half; they stay across the middle: {e}");
                }
            }

            Plugin.Log.LogInfo($"Split-screen started in {SceneHelper.CurrentScene}: {perPlayer.Count} per-player singletons ({string.Join(", ", perPlayer.Keys.Select(t => t.Name))})");
        }

        /// <summary>True once player 2 has been activated by a level-start trigger (or caught up with player 1).</summary>
        public bool Player2EverActivated { get; private set; }

        /// <summary>
        /// Does for player 2 what a level-start trigger (PlayerActivator) does for "the" player: lets them move and
        /// look, and, unless the trigger only activates movement, brings out the gun, fist and HUD.
        /// </summary>
        public void ActivatePlayer2(bool withWeaponsAndHud)
        {
            NewMovement nm = this.P2.Movement;
            if (nm == null || nm.dead)
            {
                return;
            }
            int previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                if (!nm.activated)
                {
                    nm.activated = true;
                    nm.cc.activated = true;
                    nm.cc.enabled = true;
                }
                if (withWeaponsAndHud)
                {
                    MonoSingleton<GunControl>.Instance.YesWeapon();
                    PlayerActivatorRelay relay = MonoSingleton<PlayerActivatorRelay>.Instance;
                    relay.ResetIndex();
                    relay.Activate();
                }
                MonoSingleton<FistControl>.Instance.YesFist();
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
            this.Player2EverActivated = true;
        }

        /// <summary>
        /// Some levels activate the player some other way than a PlayerActivator; when player 1 is active and
        /// player 2 never was, bring player 2 along once.
        /// </summary>
        public void CatchUpActivation()
        {
            if (!this.Player2EverActivated && this.P1.Movement != null && this.P1.Movement.activated)
            {
                this.ActivatePlayer2(!this.P1.Root.GetComponentInChildren<GunControl>(true).noWeapons);
                Plugin.Log.LogInfo("Player 2 activated to match player 1");
            }
        }

        /// <summary>The game's shared overlay canvas: where player 1's hurt screen sits.</summary>
        private static Canvas FindSharedOverlay(NewMovement p1Movement)
        {
            Component hurtScreen = AccessTools.Field(typeof(NewMovement), "hurtScreen")?.GetValue(p1Movement) as Component;
            Canvas canvas = hurtScreen != null ? hurtScreen.GetComponentInParent<Canvas>(true) : null;
            if (canvas == null)
            {
                Plugin.Log.LogWarning("No shared overlay canvas found; the crosshair and hurt flash stay shared");
                return null;
            }
            return canvas.rootCanvas;
        }

        /// <summary>
        /// The level end hides "the" HUD (StatsManager.HideShit: combo, gun, crosshair, gun panel) and shows it
        /// again on the next activation (UnhideShit). Player 2's HUD follows player 1's.
        /// </summary>
        public void SetPlayer2HudHidden(bool hidden)
        {
            int previous = PlayerContext.Enter(PlayerContext.P2);
            try
            {
                if (hidden)
                {
                    MonoSingleton<StyleHUD>.Instance?.ComboOver();
                    MonoSingleton<GunControl>.Instance?.NoWeapon();
                }
                Transform crosshair = this.Overlay?.Roots[1].transform.Find("Half/Crosshair Filler");
                if (crosshair != null)
                {
                    crosshair.gameObject.SetActive(!hidden);
                }
                HudController hud = this.P2.Root.GetComponentsInChildren<HudController>(true).FirstOrDefault(h => !h.altHud);
                if (hud != null && hud.gunCanvas != null)
                {
                    hud.gunCanvas.SetActive(!hidden);
                }
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
        }

        /// <summary>The player whose camera is closest to a point (for level objects that switch on and off by distance).</summary>
        public int NearestSlot(Vector3 position)
        {
            int nearest = PlayerContext.P1;
            float best = float.MaxValue;
            foreach (PlayerRig rig in this.Rigs)
            {
                if (rig?.MainCamera == null)
                {
                    continue;
                }
                float distance = (rig.MainCamera.transform.position - position).sqrMagnitude;
                if (distance < best)
                {
                    best = distance;
                    nearest = rig.Slot;
                }
            }
            return nearest;
        }

        /// <summary>World-wide assists (game speed, boss difficulty override, cheats) are the same for both players.</summary>
        public void SyncSharedAssists()
        {
            if (this.P1.Assists == null || this.P2.Assists == null)
            {
                return;
            }
            this.P2.Assists.gameSpeed = this.P1.Assists.gameSpeed;
            this.P2.Assists.difficultyOverride = this.P1.Assists.difficultyOverride;
            this.P2.Assists.cheatsEnabled = this.P1.Assists.cheatsEnabled;
        }

        /// <summary>An object the mod made for this level, destroyed when split-screen ends.</summary>
        public void Own(GameObject go)
        {
            this.ownedObjects.Add(go);
        }

        private T AddHelper<T>(GameObject holder, string name) where T : MonoBehaviour
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(holder.transform, false);
            return go.AddComponent<T>();
        }

        private static PlayerRig Describe(int slot, GameObject root)
        {
            PlayerRig rig = new PlayerRig
            {
                Slot = slot,
                Root = root,
                Movement = root.GetComponent<NewMovement>(),
                CameraController = root.GetComponentInChildren<CameraController>(true),
            };
            rig.MainCamera = rig.CameraController.GetComponent<Camera>();
            rig.HudCamera = rig.MainCamera.transform.Find("HUD Camera").GetComponent<Camera>();
            rig.VirtualCamera = rig.MainCamera.transform.Find("Virtual Camera").GetComponent<Camera>();
            return rig;
        }

        /// <summary>A spot 1.5 m to the side of player 1 that isn't inside a wall; player 1's own spot if none is free.</summary>
        private static Vector3 SpawnBeside(Transform p1)
        {
            Vector3 origin = p1.position;
            foreach (Vector3 direction in new[] { p1.right, -p1.right, -p1.forward, p1.forward })
            {
                if (!Physics.SphereCast(origin, 0.5f, direction, out _, 1.5f, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore))
                {
                    return origin + direction * 1.5f;
                }
            }
            return origin;
        }

        private static void CopyTrackerSettings(PlayerTracker from, PlayerTracker to)
        {
            to.playerType = PlayerType.FPS;
            to.cameraType = from.cameraType;
            to.platformerPlayerPrefab = null;
            to.platformerFailSafes = new GameObject[0];
            // The level start (OnLevelStart, platformer switch) belongs to player 1's tracker; player 2's must never repeat it.
            to.levelStarted = true;
        }

        /// <summary>
        /// Gives player 2's renderer player 1's settings (shaders, textures, materials) but its own screen material,
        /// cameras and render textures.
        /// </summary>
        private static void CopyRendererSettings(PostProcessV2_Handler from, PostProcessV2_Handler to, PlayerRig rig)
        {
            foreach (FieldInfo field in typeof(PostProcessV2_Handler).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                bool serialized = field.IsPublic || field.IsDefined(typeof(SerializeField), false);
                if (!serialized || field.IsNotSerialized || typeof(Delegate).IsAssignableFrom(field.FieldType))
                {
                    continue;
                }
                if (typeof(Texture).IsAssignableFrom(field.FieldType) && typeof(RenderTexture).IsAssignableFrom(field.FieldType))
                {
                    continue;
                }
                field.SetValue(to, field.GetValue(from));
            }
            to.postProcessV2_VSRM = new Material(from.postProcessV2_VSRM) { name = from.postProcessV2_VSRM.name + " (Player 2)" };
            to.buffers = new RenderBuffer[3];
            to.mainTex = to.reusableBufferA = to.reusableBufferB = to.depthBuffer = to.viewNormal = to.portalMask = null;
            to.mainCam = rig.MainCamera;
            to.hudCam = rig.HudCamera;
            to.virtualCam = rig.VirtualCamera;
            to.onReinitialize = null;

            // The Virtual Camera only draws the "Virtual Screen" layer: its own quad, which shows the finished picture.
            // Both players' quads are on that layer, so when the players stand in the same spot each Virtual Camera
            // would also see the other's quad. Player 2's camera and quad move 10 km out of the world instead.
            rig.VirtualCamera.transform.localPosition += new Vector3(0f, 10000f, 0f);

            // Player 2's screen quad draws player 2's picture.
            MeshRenderer quad = rig.VirtualCamera.GetComponentInChildren<MeshRenderer>(true);
            if (quad != null)
            {
                quad.sharedMaterial = to.postProcessV2_VSRM;
            }
            else
            {
                Plugin.Log.LogError("Player 2's Virtual Camera has no screen quad");
            }
        }

        private static Dictionary<Type, MonoSingleton> SnapshotSingletons()
        {
            Dictionary<Type, MonoSingleton> table = Traverse.Create(typeof(MonoSingleton)).Field("s_Instances").GetValue<Dictionary<Type, MonoSingleton>>();
            return new Dictionary<Type, MonoSingleton>(table);
        }

        /// <summary>
        /// Waking player 2 makes its components "the" instance of their type. The switch puts per-player types back;
        /// this puts back any other type player 2 took over, and logs it (it means a shared singleton was missed).
        /// </summary>
        private static void RestoreHijackedSingletons(Dictionary<Type, MonoSingleton> before, GameObject p2Root)
        {
            HashSet<Type> switched = new HashSet<Type>(PlayerContext.SwitchedTypes);
            Dictionary<Type, MonoSingleton> now = SnapshotSingletons();
            foreach (KeyValuePair<Type, MonoSingleton> pair in now)
            {
                if (switched.Contains(pair.Key) || pair.Value == null || !pair.Value.transform.IsChildOf(p2Root.transform))
                {
                    continue;
                }
                if (before.TryGetValue(pair.Key, out MonoSingleton old) && old != null)
                {
                    old.MakeCurrent();
                    Plugin.Log.LogWarning($"Player 2's {pair.Key.Name} took over the level's; put player 1's back");
                }
            }
        }

        private static void IgnoreCollisionsBetween(GameObject a, GameObject b)
        {
            Collider[] collidersA = a.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger).ToArray();
            Collider[] collidersB = b.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger).ToArray();
            foreach (Collider ca in collidersA)
            {
                foreach (Collider cb in collidersB)
                {
                    Physics.IgnoreCollision(ca, cb, true);
                }
            }
        }
    }
}
