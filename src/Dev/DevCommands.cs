using System;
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
            DevCounters.Register();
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
                // tp <player> <x> <y> <z> [yaw]: moves a player (and turns them) without sending any input.
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                Vector3 position = new Vector3(float.Parse(args[1]), float.Parse(args[2]), float.Parse(args[3]));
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
                Component component = rig.Root.GetComponentInChildren(type, true);
                if (component == null)
                {
                    throw new ArgumentException($"player {args[0]} has no {args[1]}");
                }
                return Read(component, args[2]);
            });
            DevBridge.Register("single", args =>
            {
                // single <Type> <member>: reads a member of a level-wide singleton (e.g. RumbleManager currentIntensity).
                Type type = typeof(NewMovement).Assembly.GetType(args[0]) ?? throw new ArgumentException("no type " + args[0]);
                MonoSingleton instance = MonoSingleton.GetInstance(type) ?? throw new ArgumentException("no instance of " + args[0]);
                return Read(instance, args[1]);
            });
            DevBridge.Register("weapon", args =>
            {
                // weapon <player> <slot>: switches that player to a weapon slot (0 = revolver), as that player.
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                GunControl gc = rig.Root.GetComponentInChildren<GunControl>(true);
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    gc.SwitchWeapon(int.Parse(args[1]));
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

        /// <summary>Reads a field or property path like "pendingVibrations.Count" from an object.</summary>
        private static object Read(object target, string path)
        {
            object value = target;
            foreach (string member in path.Split('.'))
            {
                HarmonyLib.Traverse traverse = HarmonyLib.Traverse.Create(value);
                value = traverse.Field(member).FieldExists() ? traverse.Field(member).GetValue() : traverse.Property(member).GetValue();
            }
            return value is UnityEngine.Object o ? (o ? o.name : "null") : value?.ToString();
        }

        private static string Name(Component c)
        {
            return c ? Dump.PathOf(c.transform) : null;
        }
    }
}
