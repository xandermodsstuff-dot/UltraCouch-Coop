using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>The test bridge's commands. Each returns something JSON-serialisable.</summary>
    internal static class DevCommands
    {
        public static void RegisterAll()
        {
            DevInput.Register();
            DevKeyboardCommands.Register();
            DevCounters.Register();
            DevLevelCommands.Register();
            DevEnemyCommands.Register();
            DevDeathCommands.Register();
            DevLevelFlowCommands.Register();
            DevOptionsCommands.Register();
            DevRoomCommands.Register();
            DevStage9Commands.Register();
            DevColorCommands.Register();
            DevPerf.Register();
            DevPortalCommands.Register();
            DevModeCommands.Register();
            DevGoreCommands.Register();
            DevMethodTimer.Register();
            DevBridge.Register("ping", args => new { scene = SceneHelper.CurrentScene, frame = Time.frameCount, split = SplitRunner.IsSplit });
            DevBridge.Register("load", args =>
            {
                SceneHelper.LoadScene(string.Join(" ", args));
                return "loading " + string.Join(" ", args);
            });
            DevBridge.Register("dump", args => Dump.Write(args.Length > 0 ? args[0] : null));
            DevBridge.Register("state", args => State());
            DevBridge.Register("layout", args =>
            {
                ModConfig.Layout.Value = (SplitLayout)Enum.Parse(typeof(SplitLayout), args[0], true);
                return ModConfig.Layout.Value.ToString();
            });
            DevBridge.Register("find", args =>
            {
                // find <ComponentType>: every object with that component, with its layer and owner.
                Type type = typeof(NewMovement).Assembly.GetType(args[0]) ?? Type.GetType("UnityEngine." + args[0] + ", UnityEngine.CoreModule");
                if (type == null)
                {
                    throw new ArgumentException("no type " + args[0]);
                }
                return Resources.FindObjectsOfTypeAll(type).OfType<Component>().Where(c => c.gameObject.scene.IsValid()).Select(c => new
                {
                    path = Dump.PathOf(c.transform),
                    active = c.gameObject.activeInHierarchy,
                    layer = LayerMask.LayerToName(c.gameObject.layer) + "(" + c.gameObject.layer + ")",
                    owner = Owners.Of(c) + 1,
                    canvasLayer = c.GetComponentInParent<Canvas>() is Canvas canvas ? canvas.rootCanvas.gameObject.layer : -1,
                }).ToArray();
            });
            DevBridge.Register("tree", args => Dump.WriteTree(string.Join(" ", args)));
            DevBridge.Register("layers", args => Enumerable.Range(0, 32).Select(i => $"{i}:{LayerMask.LayerToName(i)}").ToArray());
            DevBridge.Register("refs", args => Dump.WriteExternalReferences());
            DevBridge.Register("tp", args =>
            {
                // tp <player> <x> <y> <z> [yaw]: moves a player (and turns them) without sending any input. Without
                // split-screen, "tp 1" moves the game's own player (for single-player comparisons).
                Vector3 position = new Vector3(float.Parse(args[1]), float.Parse(args[2]), float.Parse(args[3]));
                if (SplitSession.Current == null && args[0] == "1" && MonoSingleton<NewMovement>.Instance != null)
                {
                    NewMovement single = MonoSingleton<NewMovement>.Instance;
                    single.rb.position = position;
                    single.transform.position = position;
                    if (args.Length > 4)
                    {
                        float yaw = float.Parse(args[4]);
                        MonoSingleton<CameraController>.Instance.ResetCamera(yaw);
                        single.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                    }
                    return single.transform.position.ToString("F1");
                }
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                rig.Movement.rb.position = position;
                rig.Movement.transform.position = position;
                if (args.Length > 4)
                {
                    // The camera only applies its own rotation while activated, so set the transforms as well.
                    float yaw = float.Parse(args[4]);
                    rig.CameraController.ResetCamera(yaw);
                    rig.Movement.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                    rig.MainCamera.transform.localRotation = Quaternion.identity;
                }
                return rig.Movement.transform.position.ToString("F1");
            });
            DevBridge.Register("goto", args =>
            {
                // goto <player> <ComponentType> [index]: teleports a player onto an object with that component
                // (e.g. PlayerActivator, CheckPoint), as if they had walked there.
                Type type = typeof(NewMovement).Assembly.GetType(args[1]) ?? throw new ArgumentException("no type " + args[1]);
                Component[] found = UnityEngine.Object.FindObjectsOfType(type, true).OfType<Component>().OrderBy(c => Dump.PathOf(c.transform)).ToArray();
                Component target = found[args.Length > 2 ? int.Parse(args[2]) : 0];
                NewMovement nm = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1].Movement ?? MonoSingleton<NewMovement>.Instance;
                Vector3 position = target.transform.position;
                Collider trigger = target.GetComponent<Collider>();
                if (trigger != null)
                {
                    position = trigger.bounds.center;
                }
                nm.rb.position = position;
                nm.transform.position = position;
                return new { target = Dump.PathOf(target.transform), position = position.ToString("F1"), of = found.Length };
            });
            DevBridge.Register("get", args =>
            {
                // get <player> <ComponentType> <field or property>: reads a value from that player's component.
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                Type type = typeof(NewMovement).Assembly.GetType(args[1]) ?? throw new ArgumentException("no type " + args[1]);
                Component component = rig.Root.GetComponentInChildren(type, true)
                    ?? new Component[] { rig.Input, rig.Tracker, rig.Renderer, rig.Assists, rig.Wheel }.FirstOrDefault(h => h != null && type.IsInstanceOfType(h));
                if (component == null)
                {
                    throw new ArgumentException($"player {args[0]} has no {args[1]}");
                }
                // As that player, so per-player statics (auto-aim on/off) read as theirs.
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    return Read(component, args[2]);
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
            });
            DevBridge.Register("single", args =>
            {
                // single <Type> <member>: reads a member of a level-wide singleton (e.g. RumbleManager currentIntensity).
                Type type = typeof(NewMovement).Assembly.GetType(args[0]) ?? throw new ArgumentException("no type " + args[0]);
                MonoSingleton instance = MonoSingleton.GetInstance(type) ?? throw new ArgumentException("no instance of " + args[0]);
                return Read(instance, args[1]);
            });
            DevBridge.Register("lights", args => UnityEngine.Object.FindObjectsOfType<Light>(true)
                .Where(l => (l.cullingMask & (1 << 13)) != 0 || (l.cullingMask & (1 << 3)) != 0)
                .Select(l => new
                {
                    path = Dump.PathOf(l.transform),
                    on = l.isActiveAndEnabled,
                    type = l.type.ToString(),
                    lightsGun = (l.cullingMask & (1 << 13)) != 0,
                    lightsLayer3 = (l.cullingMask & (1 << 3)) != 0,
                    mask = l.cullingMask.ToString("X"),
                    components = string.Join(",", l.GetComponents<Component>().Select(c => c.GetType().Name)),
                }).Take(int.Parse(args.Length > 0 ? args[0] : "40")).ToArray());
            DevBridge.Register("screenfx", args => SplitShaderGlobals.Describe());
            DevBridge.Register("pref", args =>
            {
                // pref <float|bool|int> <key> [local]: the setting as each player's code reads it.
                bool local = args.Length > 2 && args[2] == "local";
                return Enumerable.Range(0, 2).Select(slot =>
                {
                    int previous = PlayerContext.Enter(slot);
                    try
                    {
                        return ReadPref(args[0], args[1], local);
                    }
                    finally
                    {
                        PlayerContext.Exit(previous);
                    }
                }).ToArray();
            });
            DevBridge.Register("menuset", args =>
            {
                // menuset <float|bool|int> <key> <value> [local]: changes a setting the way a settings-page item does,
                // as whoever shared code acts for right now (the pause menu's owner while paused).
                bool local = args.Length > 3 && args[3] == "local";
                PrefsManager prefs = MonoSingleton<PrefsManager>.Instance;
                switch (args[0])
                {
                    case "float":
                        if (local) { prefs.SetFloatLocal(args[1], float.Parse(args[2])); } else { prefs.SetFloat(args[1], float.Parse(args[2])); }
                        break;
                    case "bool":
                        if (local) { prefs.SetBoolLocal(args[1], bool.Parse(args[2])); } else { prefs.SetBool(args[1], bool.Parse(args[2])); }
                        break;
                    default:
                        if (local) { prefs.SetIntLocal(args[1], int.Parse(args[2])); } else { prefs.SetInt(args[1], int.Parse(args[2])); }
                        break;
                }
                return new { asPlayer = PlayerContext.Current + 1, now = ReadPref(args[0], args[1], local) };
            });
            DevBridge.Register("menuvalue", args =>
            {
                // menuvalue <key>: what the settings page shows for a setting right now (opens the options menu, as a
                // player would, so its pages exist).
                MonoSingleton<OptionsManager>.Instance.OpenOptions();
                Transform pages = SplitSession.Current?.Overlay?.Shared?.transform.Find("OptionsMenu/Pages");
                if (pages != null)
                {
                    foreach (Transform page in pages)
                    {
                        bool was = page.gameObject.activeSelf;
                        page.gameObject.SetActive(true);
                        page.gameObject.SetActive(was);
                    }
                }
                MonoSingleton<OptionsManager>.Instance.CloseOptions();
                foreach (SettingsMenu.Components.SettingsItemBuilder item in Resources.FindObjectsOfTypeAll<SettingsMenu.Components.SettingsItemBuilder>())
                {
                    if (item == null || !item.gameObject.scene.IsValid() || item.asset == null || item.asset.preferenceKey.key != args[0])
                    {
                        continue;
                    }
                    UnityEngine.UI.Slider slider = item.GetComponentInChildren<UnityEngine.UI.Slider>(true);
                    UnityEngine.UI.Toggle toggle = item.GetComponentInChildren<UnityEngine.UI.Toggle>(true);
                    return slider != null ? (object)slider.value : toggle != null ? (object)toggle.isOn : "no control";
                }
                return "not on any page";
            });
            DevBridge.Register("paused", args =>
            {
                OptionsManager options = MonoSingleton<OptionsManager>.Instance;
                SplitSession session = SplitSession.Current;
                Canvas shared = session?.Overlay?.Shared;
                return new
                {
                    options.paused,
                    owner = SplitMenu.Owner + 1,
                    baseline = PlayerContext.Baseline + 1,
                    current = PlayerContext.Current + 1,
                    p1Moving = session?.P1.Movement.enabled,
                    p2Moving = session?.P2.Movement.enabled,
                    p1Camera = session?.P1.CameraController.activated,
                    p2Camera = session?.P2.CameraController.activated,
                    pauseTitle = shared?.transform.Find("PauseMenu/Text")?.GetComponent<TMPro.TMP_Text>()?.text,
                    optionsTitle = shared?.transform.Find("OptionsMenu/Text")?.GetComponent<TMPro.TMP_Text>()?.text,
                };
            });
            DevBridge.Register("rebind2", args =>
            {
                // rebind2 <action> <controlPath> | rebind2 reset: changes player 2's controller binding for an action
                // (as the controls page would) and saves player 2's layout.
                InputManager manager = SplitSession.Current?.P2.Input ?? throw new InvalidOperationException("not split");
                int previous = PlayerContext.Enter(PlayerContext.P2);
                try
                {
                    if (args[0] == "reset")
                    {
                        manager.ResetToDefault();
                    }
                    else
                    {
                        UnityEngine.InputSystem.InputAction action = manager.InputSource.Actions.asset.FindAction(args[0], true);
                        string group = manager.InputSource.Actions.GamepadScheme.bindingGroup;
                        int index = action.bindings.ToList().FindIndex(b => b.groups != null && b.groups.Contains(group) && !b.isComposite && !b.isPartOfComposite);
                        UnityEngine.InputSystem.InputActionSetupExtensions.ChangeBinding(action, index).WithPath(args[1]);
                    }
                    manager.SaveBindings(manager.InputSource.Actions.asset);
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return manager.InputSource.Actions.asset.FindAction(args[0] == "reset" ? "Jump" : args[0]).bindings.Select(b => b.effectivePath).ToArray();
            });
            DevBridge.Register("controlsrows", args =>
            {
                // controlsrows open: opens the options menu's Controls tab as the current owner (like clicking it).
                // controlsrows read: next frame (the page swaps its rows within a frame), lists rows and closes.
                Transform shared = SplitSession.Current?.Overlay?.Shared?.transform;
                ControlsOptions page = Resources.FindObjectsOfTypeAll<ControlsOptions>().FirstOrDefault(c => c.gameObject.scene.IsValid() && shared != null && c.transform.IsChildOf(shared));
                if (page == null)
                {
                    return "no controls page";
                }
                if (args.Length == 0 || args[0] == "open")
                {
                    MonoSingleton<OptionsManager>.Instance.OpenOptions();
                    ControlsTabOpened.Clear();
                    for (Transform t = page.transform; t != null && t != shared; t = t.parent)
                    {
                        if (!t.gameObject.activeSelf)
                        {
                            ControlsTabOpened.Add(t.gameObject);
                            t.gameObject.SetActive(true);
                        }
                    }
                    if (!ControlsTabOpened.Contains(page.gameObject))
                    {
                        page.gameObject.SetActive(false);
                        page.gameObject.SetActive(true);
                    }
                    return "opened";
                }
                string[] rows = page.GetComponentsInChildren<ControlsOptionsKey>(true)
                    .Select(k => k.actionText.text + ": " + string.Join(" | ", k.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Where(t => t != k.actionText).Select(t => t.text)))
                    .Take(8).ToArray();
                foreach (GameObject go in ControlsTabOpened)
                {
                    go.SetActive(false);
                }
                MonoSingleton<OptionsManager>.Instance.CloseOptions();
                return rows;
            });
            DevBridge.Register("uimodule", args =>
            {
                // uimodule: which controls the menus' input module listens to.
                UnityEngine.InputSystem.UI.InputSystemUIInputModule module = UnityEngine.Object.FindObjectOfType<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
                if (module == null)
                {
                    return "none";
                }
                UnityEngine.InputSystem.InputActionAsset asset = module.actionsAsset;
                SplitSession session = SplitSession.Current;
                return new
                {
                    asset = asset != null ? asset.name : null,
                    assetId = asset != null ? asset.GetInstanceID() : 0,
                    isPlayer1Controls = session != null && session.P1.Input.InputSource.Actions.asset == asset,
                    isPlayer2Controls = session != null && session.P2.Input.InputSource.Actions.asset == asset,
                    isGameControls = MonoSingleton<InputManager>.Instance != null && MonoSingleton<InputManager>.Instance.InputSource.Actions.asset == asset,
                    move = module.move?.action?.name + ": " + string.Join(", ", module.move?.action?.controls.Select(c => c.path) ?? new string[0]),
                    submit = module.submit?.action?.name + ": " + string.Join(", ", module.submit?.action?.controls.Select(c => c.path) ?? new string[0]),
                    point = module.point?.action?.name,
                };
            });
            DevBridge.Register("hidehud", args =>
            {
                // hidehud true|false: what the level end does to the HUD (StatsManager.HideShit / UnhideShit).
                if (bool.Parse(args[0]))
                {
                    MonoSingleton<StatsManager>.Instance.HideShit();
                }
                else
                {
                    MonoSingleton<StatsManager>.Instance.UnhideShit();
                }
                SplitSession session = SplitSession.Current;
                return session?.Overlay == null ? null : new
                {
                    p1Crosshair = session.Overlay.Roots[0].transform.Find("Half/Crosshair Filler")?.gameObject.activeSelf,
                    p2Crosshair = session.Overlay.Roots[1].transform.Find("Half/Crosshair Filler")?.gameObject.activeSelf,
                    p1Guns = session.P1.Root.GetComponentsInChildren<HudController>(true).FirstOrDefault(h => !h.altHud)?.gunCanvas.activeSelf,
                    p2Guns = session.P2.Root.GetComponentsInChildren<HudController>(true).FirstOrDefault(h => !h.altHud)?.gunCanvas.activeSelf,
                };
            });
            DevBridge.Register("hurt", args =>
            {
                // hurt <player> <damage>: hurts a player, called from neutral code (as an enemy would).
                PlayerRig rig = Rig(args[0]);
                rig.Movement.GetHurt(int.Parse(args[1]), invincible: true);
                return rig.Movement.hp;
            });
            DevBridge.Register("heal", args =>
            {
                // heal <player> <hp> [silent]: heals a player as blood would. Without split-screen, "heal 1" heals the
                // game's own player (for single-player comparisons).
                bool silent = args.Length > 2 && args[2] == "silent";
                if (SplitSession.Current == null && args[0] == "1" && MonoSingleton<NewMovement>.Instance != null)
                {
                    MonoSingleton<NewMovement>.Instance.GetHealth(int.Parse(args[1]), silent);
                    return MonoSingleton<NewMovement>.Instance.hp;
                }
                PlayerRig rig = Rig(args[0]);
                rig.Movement.GetHealth(int.Parse(args[1]), silent);
                return rig.Movement.hp;
            });
            DevBridge.Register("spawnenemy", args =>
            {
                // spawnenemy <player> <distance> [EnemyType]: copies one of the level's own (sleeping) enemies and
                // wakes it up that far in front of a player. Default: a Filth.
                PlayerRig rig = Rig(args[0]);
                string wanted = args.Length > 2 ? args[2] : "Filth";
                // A level enemy is copied (it's set up for this level); other types come from the game's enemy list.
                EnemyIdentifier source = Resources.FindObjectsOfTypeAll<EnemyIdentifier>()
                    .Where(e => e.gameObject.scene.IsValid() && !e.dead && e.enemyType.ToString() == wanted)
                    .FirstOrDefault();
                GameObject original = source != null ? source.gameObject
                    : MonoSingleton<DefaultReferenceManager>.Instance.GetEnemyPrefab((EnemyType)Enum.Parse(typeof(EnemyType), wanted, true))
                    ?? throw new InvalidOperationException("no " + wanted + " in this level or the enemy list");
                Transform eye = rig.MainCamera.transform;
                Vector3 forward = Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized;
                Vector3 position = rig.Movement.transform.position + forward * float.Parse(args[1]);
                GameObject copy = UnityEngine.Object.Instantiate(original, position, Quaternion.LookRotation(-forward));
                copy.SetActive(true);
                EnemyIdentifier eid = copy.GetComponentInChildren<EnemyIdentifier>(true);
                return new { spawned = copy.name, position = position.ToString("F1"), target = SplitEnemies.TargetOf(eid) + 1, fromLevel = source != null };
            });
            DevBridge.Register("hitenemy", args =>
            {
                // hitenemy <player> <multiplier>: the nearest living enemy takes a hit from that player's current
                // weapon, delivered from neutral code (like a delayed explosion would).
                PlayerRig rig = Rig(args[0]);
                Vector3 from = rig.Movement.transform.position;
                EnemyIdentifier eid = UnityEngine.Object.FindObjectsOfType<EnemyIdentifier>()
                    .Where(e => !e.dead)
                    .OrderBy(e => (e.transform.position - from).sqrMagnitude)
                    .FirstOrDefault() ?? throw new InvalidOperationException("no living enemies");
                GameObject weapon = rig.Root.GetComponentInChildren<GunControl>(true).currentWeapon;
                eid.DeliverDamage(eid.gameObject, Vector3.zero, eid.transform.position, float.Parse(args[1]), false, 0f, weapon);
                return new { enemy = Dump.PathOf(eid.transform), eid.dead, weapon = weapon ? weapon.name : null };
            });
            DevBridge.Register("memory", args =>
            {
                // memory: the remembered weapon/arm in the game's prefs (registry) next to player 2's own copy.
                string[] keys = { "CurSlo", "CurVar", "LasSlo", "LasVar", "CurArm" };
                return keys.ToDictionary(k => k, k => new
                {
                    game = PlayerPrefs.GetInt(k, -1),
                    player2 = PlayerStore.For(PlayerContext.P2).GetInt(k, -1),
                });
            });
            DevBridge.Register("spawned", args =>
            {
                // spawned <ComponentType>: objects of that type outside the players' own trees, with their owner.
                Type type = typeof(NewMovement).Assembly.GetType(args[0]) ?? throw new ArgumentException("no type " + args[0]);
                return UnityEngine.Object.FindObjectsOfType(type).OfType<Component>()
                    .Where(c => Owners.BodyOf(c) < 0)
                    .Select(c => new { path = Dump.PathOf(c.transform), owner = Owners.Of(c) + 1, position = c.transform.position.ToString("F1"), id = c.GetInstanceID() }).ToArray();
            });
            DevBridge.Register("weapon", args =>
            {
                // weapon <player> <slot> [variation]: switches that player to a weapon slot (1 = revolvers, 2 = shotguns...), as that player.
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                GunControl gc = rig.Root.GetComponentInChildren<GunControl>(true);
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    gc.SwitchWeapon(int.Parse(args[1]), args.Length > 2 ? int.Parse(args[2]) : (int?)null);
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return gc.currentWeapon ? gc.currentWeapon.name : null;
            });
            DevBridge.Register("patches", args =>
            {
                // patches <Type> <method>: which patches a game method has (to see if the current-player switch wraps it).
                Type type = typeof(NewMovement).Assembly.GetType(args[0]) ?? throw new ArgumentException("no type " + args[0]);
                System.Reflection.MethodInfo method = HarmonyLib.AccessTools.Method(type, args[1]);
                HarmonyLib.Patches info = HarmonyLib.Harmony.GetPatchInfo(method);
                return info == null ? "not patched" : (object)new
                {
                    prefixes = info.Prefixes.Select(p => p.PatchMethod.DeclaringType.Name + "." + p.PatchMethod.Name).ToArray(),
                    postfixes = info.Postfixes.Select(p => p.PatchMethod.DeclaringType.Name + "." + p.PatchMethod.Name).ToArray(),
                    finalizers = info.Finalizers.Select(p => p.PatchMethod.DeclaringType.Name + "." + p.PatchMethod.Name).ToArray(),
                };
            });
            DevBridge.Register("owner", args =>
            {
                // owner <path>: which player an object acts for.
                GameObject go = GameObject.Find(string.Join(" ", args));
                return go == null ? "not found" : (object)(Owners.Of(go.transform) + 1);
            });
            DevBridge.Register("enable", args =>
            {
                // enable true|false: split-screen on or off from the next level load.
                ModConfig.Enabled.Value = bool.Parse(args[0]);
                return ModConfig.Enabled.Value;
            });
            DevBridge.Register("quit", args =>
            {
                Application.Quit();
                return "quitting";
            });
        }

        private static object State()
        {
            SplitSession session = SplitSession.Current;
            return new
            {
                scene = SceneHelper.CurrentScene,
                screen = $"{Screen.width}x{Screen.height}",
                fps = Mathf.RoundToInt(1f / Mathf.Max(0.0001f, Time.smoothDeltaTime)),
                split = session != null,
                layout = ModConfig.Layout.Value.ToString(),
                steamConnected = Steamworks.SteamClient.IsValid,
                leaderboardsBlocked = LeaderboardController.LeaderboardsBlocked,
                canSubmitScores = LeaderboardController.CanSubmitScores,
                switches = PlayerContext.SwitchCount,
                contextLeaks = SplitRunner.ContextLeaks,
                wrappedMethods = ContextPatcher.MethodCount,
                singletonsNow = new
                {
                    newMovement = Name(MonoSingleton<NewMovement>.Instance),
                    camera = Name(MonoSingleton<CameraController>.Instance),
                    input = Name(MonoSingleton<InputManager>.Instance),
                    renderer = Name(MonoSingleton<PostProcessV2_Handler>.Instance),
                },
                players = session?.Rigs.Select(rig => new
                {
                    slot = rig.Slot + 1,
                    position = rig.Movement ? rig.Movement.transform.position.ToString("F1") : null,
                    facing = rig.MainCamera ? rig.MainCamera.transform.forward.ToString("F2") : null,
                    yaw = rig.MainCamera ? rig.MainCamera.transform.eulerAngles.y : 0f,
                    hudCameraMask = rig.HudCamera ? rig.HudCamera.cullingMask : 0,
                    hp = rig.Movement ? rig.Movement.hp : -1,
                    dead = rig.Movement && rig.Movement.dead,
                    stamina = rig.Movement ? rig.Movement.boostCharge : 0f,
                    sliding = rig.Movement && rig.Movement.sliding,
                    velocity = rig.Movement ? rig.Movement.rb.velocity.ToString("F1") : null,
                    activated = rig.Movement && rig.Movement.activated,
                    viewport = rig.VirtualCamera ? rig.VirtualCamera.rect.ToString() : null,
                    aspect = rig.MainCamera ? rig.MainCamera.aspect : 0f,
                    picture = rig.Renderer && rig.Renderer.mainTex ? $"{rig.Renderer.mainTex.width}x{rig.Renderer.mainTex.height}" : null,
                    rendererCamera = rig.Renderer && rig.Renderer.mainCam ? Dump.PathOf(rig.Renderer.mainCam.transform) : null,
                    inputEnabled = rig.Input && rig.Input.InputSource != null && rig.Input.InputSource.Actions.asset.enabled,
                    inputDevices = rig.Input && rig.Input.InputSource != null && rig.Input.InputSource.Actions.asset.devices.HasValue
                        ? rig.Input.InputSource.Actions.asset.devices.Value.Select(d => d.name).ToArray()
                        : new[] { "(all)" },
                    lastDevice = rig.Input && rig.Input.LastButtonDevice != null ? rig.Input.LastButtonDevice.name : null,
                    weapon = rig.Root ? rig.Root.GetComponentInChildren<GunControl>(true)?.currentWeapon?.name : null,
                    cameraActivated = rig.CameraController && rig.CameraController.activated,
                }).ToArray(),
            };
        }

        private static readonly List<GameObject> ControlsTabOpened = new List<GameObject>();

        private static object ReadPref(string type, string key, bool local)
        {
            PrefsManager prefs = MonoSingleton<PrefsManager>.Instance;
            switch (type)
            {
                case "float":
                    return local ? prefs.GetFloatLocal(key) : prefs.GetFloat(key);
                case "bool":
                    return local ? prefs.GetBoolLocal(key) : prefs.GetBool(key);
                default:
                    return local ? prefs.GetIntLocal(key) : prefs.GetInt(key);
            }
        }

        private static PlayerRig Rig(string player)
        {
            return SplitSession.Current?.Rigs[int.Parse(player) - 1] ?? throw new InvalidOperationException("not split");
        }

        /// <summary>Reads a field or property path like "pendingVibrations.Count" from an object.</summary>
        private static object Read(object target, string path)
        {
            object value = target;
            foreach (string member in path.Split('.'))
            {
                HarmonyLib.Traverse traverse = HarmonyLib.Traverse.Create(value);
                value = traverse.Field(member).FieldExists() ? traverse.Field(member).GetValue() : traverse.Property(member).GetValue();
            }
            return value is Component c ? (c ? Dump.PathOf(c.transform) : "null") : value is GameObject g ? (g ? Dump.PathOf(g.transform) : "null") : value is UnityEngine.Object o ? (o ? o.name : "null") : value?.ToString();
        }

        private static string Name(Component c)
        {
            return c ? Dump.PathOf(c.transform) : null;
        }
    }
}
