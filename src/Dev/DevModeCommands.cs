using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Test bridge commands for the options added after stage 9's Fraud work: PvP (and coins at players), which
    /// player has the keyboard, the Cyber Grind and the Sandbox.
    /// </summary>
    internal static class DevModeCommands
    {
        private static Coin lastCoin;

        public static void Register()
        {
            DevBridge.Register("pvp", args => SplitPvp.Describe());
            DevBridge.Register("triggerloops", args => new { held = SplitTriggerLoops.Held, last = SplitTriggerLoops.LastHeld });
            DevBridge.Register("rendersettings", args =>
            {
                // rendersettings: the world's lighting settings and every light that's on (colour, intensity, range).
                Vector3 at = (SplitSession.Current?.P1.Movement ?? MonoSingleton<NewMovement>.Instance).transform.position;
                return new
                {
                    ambientMode = RenderSettings.ambientMode.ToString(),
                    ambientLight = RenderSettings.ambientLight.ToString("F2"),
                    ambientSky = RenderSettings.ambientSkyColor.ToString("F2"),
                    ambientEquator = RenderSettings.ambientEquatorColor.ToString("F2"),
                    ambientGround = RenderSettings.ambientGroundColor.ToString("F2"),
                    ambientIntensity = RenderSettings.ambientIntensity,
                    skybox = RenderSettings.skybox != null ? RenderSettings.skybox.name : null,
                    fog = $"{RenderSettings.fog} #{ColorUtility.ToHtmlStringRGB(RenderSettings.fogColor)} {RenderSettings.fogMode} {RenderSettings.fogStartDistance:F0}-{RenderSettings.fogEndDistance:F0} density {RenderSettings.fogDensity:F3}",
                    splitFog = SplitSession.Current != null ? SplitFog.Describe() : null,
                    lights = UnityEngine.Object.FindObjectsOfType<Light>().Where(l => l.isActiveAndEnabled && l.intensity > 0f)
                        .OrderBy(l => l.type == LightType.Directional ? 0f : (l.transform.position - at).sqrMagnitude)
                        .Take(args.Length > 0 ? int.Parse(args[0]) : 15)
                        .Select(l => $"{Dump.PathOf(l.transform)} {l.type} #{ColorUtility.ToHtmlStringRGB(l.color)} x{l.intensity:F1} r{l.range:F0} @{l.transform.position:F0} mask {l.cullingMask:X}")
                        .ToArray(),
                };
            });
            DevBridge.Register("fogreset", args =>
            {
                // fogreset: both players take the world's fog (as after a checkpoint restart).
                SplitFog.Restart();
                return SplitFog.Describe();
            });
            DevBridge.Register("component", args =>
            {
                // component <path> <Type> [true|false]: whether a component is switched on (and switches it).
                Transform t = Resources.FindObjectsOfTypeAll<Transform>().FirstOrDefault(x => x.gameObject.scene.IsValid() && Dump.PathOf(x) == args[0])
                    ?? throw new ArgumentException("not found: " + args[0]);
                Behaviour behaviour = t.GetComponents<Behaviour>().FirstOrDefault(b => b.GetType().Name == args[1]) ?? throw new ArgumentException("no " + args[1]);
                if (args.Length > 2)
                {
                    behaviour.enabled = bool.Parse(args[2]);
                }
                return behaviour.enabled;
            });
            DevBridge.Register("fullscreen", args =>
            {
                // fullscreen on|off: player 1's view on the whole screen (as at a level end), or split again.
                SplitView.SetFullScreen(SplitView.FullScreenReason.LevelEnd, args[0] == "on");
                return SplitView.FullScreenReasons.ToString();
            });
            DevBridge.Register("endsplit", args =>
            {
                // endsplit: ends split-screen where the players are (player 2 goes, player 1 plays on single-player),
                // to see the game's own picture of a spot the split brought them to.
                SplitSession.End();
                return "single-player";
            });
            DevBridge.Register("pvpoption", args =>
            {
                // pvpoption <pvp|coins> <true|false>: the SPLITSCREEN tab's option, as the menu sets it (writes the
                // mod config: put it back after the test).
                string key = args[0] == "coins" ? SplitOptions.PvpCoinsKey : SplitOptions.PvpKey;
                SplitOptions.TrySet(key, bool.Parse(args[1]));
                return new { pvp = ModConfig.Pvp.Value, coins = ModConfig.PvpCoins.Value };
            });
            DevBridge.Register("aimat", args =>
            {
                // aimat <player> [head]: turns that player's view to their partner's chest (or head).
                PlayerRig rig = Rig(args[0]);
                PlayerRig partner = SplitSession.Current.Rigs[1 - rig.Slot];
                Vector3 point = args.Length > 1 && args[1] == "head"
                    ? partner.MainCamera.transform.position
                    : partner.Movement.transform.position + partner.Movement.transform.up * 0.25f;
                Vector3 look = (point - rig.MainCamera.transform.position).normalized;
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    rig.CameraController.rotationY = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
                    rig.CameraController.rotationX = Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg;
                    rig.CameraController.ApplyRotations();
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return new { forward = rig.MainCamera.transform.forward.ToString("F2"), wanted = look.ToString("F2") };
            });
            DevBridge.Register("pvpcoin", args =>
            {
                // pvpcoin <shooter> [height]: a coin of <shooter>'s (from their revolver) tossed up above them.
                // pvpcoin shoot: shoots that coin, as if its owner's revolver had hit it (a coin must have started
                // first, a frame or more after it's thrown).
                if (args[0] == "shoot")
                {
                    if (lastCoin == null)
                    {
                        throw new InvalidOperationException("no coin");
                    }
                    lastCoin.DelayedReflectRevolver(lastCoin.transform.position);
                    return "shot";
                }
                PlayerRig rig = Rig(args[0]);
                float height = args.Length > 1 ? float.Parse(args[1]) : 3f;
                Revolver revolver = rig.Root.GetComponentsInChildren<Revolver>(true).FirstOrDefault(r => r.coin != null)
                    ?? throw new InvalidOperationException("no revolver with coins");
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    GameObject made = UnityEngine.Object.Instantiate(revolver.coin, rig.MainCamera.transform.position + rig.Movement.transform.up * height, Quaternion.identity);
                    made.SetActive(true);
                    // The bridge isn't the player's own code: mark it as theirs, as their revolver's throw would be.
                    Owners.MarkSpawned(made, rig.Slot, true);
                    Coin coin = made.GetComponent<Coin>();
                    coin.sourceWeapon = revolver.gameObject;
                    coin.power = 2f;
                    // Tossed upwards like a thrown coin (a coin that stops moving is cleared away at once).
                    Rigidbody body = made.GetComponent<Rigidbody>();
                    if (body != null)
                    {
                        body.velocity = rig.Movement.transform.up * 15f;
                    }
                    lastCoin = coin;
                    return new { coin = Dump.PathOf(made.transform), owner = Owners.Of(coin) + 1 };
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
            });
            DevBridge.Register("controls", args =>
            {
                // controls [1|2|both]: who has the keyboard and mouse (and sets it, as the option does).
                if (args.Length > 0)
                {
                    SplitOptions.TrySet(SplitOptions.ControlsKey, args[0] == "both" ? 2 : args[0] == "2" ? 1 : 0);
                }
                SplitSession session = SplitSession.Current;
                return new
                {
                    option = ModConfig.Controls.Value.ToString(),
                    both = SplitInput.BothKeyboards,
                    keyboardPlayer = SplitInput.BothKeyboards ? 0 : 2 - SplitInput.PadSlot,
                    controllerPlayer = SplitInput.PadSlot + 1,
                    pad = SplitInput.Pad?.name,
                    players = session?.Rigs.Select(r => new
                    {
                        player = r.Slot + 1,
                        devices = r.Input?.InputSource?.Actions.asset.devices?.Select(d => d.name).ToArray(),
                        lastDevice = r.Input?.LastButtonDevice?.name,
                        enabled = r.Input?.InputSource?.Actions.asset.enabled,
                        jump = r.Input?.InputSource?.Jump.Action.bindings.Where(b => !b.isComposite).Select(b => b.effectivePath).ToArray(),
                    }).ToArray(),
                };
            });
            DevBridge.Register("cybergrind", args =>
            {
                // cybergrind [start]: the run's state; "start" walks player 1 into the arena's start trigger.
                EndlessGrid grid = MonoSingleton<EndlessGrid>.Instance ?? throw new InvalidOperationException("not in the Cyber Grind");
                if (args.Length > 0 && args[0] == "start")
                {
                    Collider box = grid.GetComponent<Collider>();
                    if (box != null && box.enabled)
                    {
                        grid.SendMessage("OnTriggerEnter", SplitSession.Current.P1.Movement.playerCollider, SendMessageOptions.DontRequireReceiver);
                    }
                }
                return new
                {
                    wave = grid.currentWave,
                    enemiesLeft = grid.enemyAmount,
                    splitWaves = SplitCyberGrind.Waves,
                    gameOvers = SplitCyberGrind.GameOvers,
                    over = SplitCyberGrind.Over,
                    view = SplitView.FullScreenReasons.ToString(),
                    players = SplitSession.Current?.Rigs.Select(r => new { player = r.Slot + 1, hp = r.Movement.hp, dead = r.Movement.dead, position = r.Movement.transform.position.ToString("F1") }).ToArray(),
                    down = SplitDeath.DownSlot + 1,
                    waitingForWave = SplitDeath.WaitingForCheckpoint,
                };
            });
            DevBridge.Register("sandbox2", args =>
            {
                // sandbox2: player 2's spawner arms and who has the spawn menu.
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                SpawnMenu menu = MonoSingleton<CanvasController>.Instance?.GetComponentInChildren<SpawnMenu>(true);
                return new
                {
                    player2Arms = SplitSandbox.Player2Arms != null && SplitSandbox.Player2Arms.IsActive,
                    menuOpen = menu != null && menu.gameObject.activeInHierarchy,
                    menuOwner = SplitSandbox.MenuOwner + 1,
                    frozen = MonoSingleton<OptionsManager>.Instance.frozen,
                    uiDevices = UnityEngine.Object.FindObjectOfType<UnityEngine.InputSystem.UI.InputSystemUIInputModule>()?.actionsAsset?.devices?.Select(d => d.name).ToArray(),
                    players = session.Rigs.Select(r =>
                    {
                        GunControl gc = r.Root.GetComponentInChildren<GunControl>(true);
                        return new
                        {
                            player = r.Slot + 1,
                            slot6 = gc.slot6.Where(g => g != null).Select(g => g.name).ToArray(),
                            current = gc.currentWeapon != null ? gc.currentWeapon.name : null,
                            camera = r.CameraController.activated,
                            gunEnabled = gc.enabled,
                        };
                    }).ToArray(),
                };
            });
            DevBridge.Register("spawnmenu", args =>
            {
                // spawnmenu <player> | close | pick <n>: opens the spawn menu as that player's arm would, closes it,
                // or picks its n-th button (as a click would).
                SpawnMenu menu = MonoSingleton<CanvasController>.Instance?.GetComponentInChildren<SpawnMenu>(true) ?? throw new InvalidOperationException("no spawn menu");
                if (args[0] == "close")
                {
                    menu.gameObject.SetActive(false);
                    return "closed";
                }
                if (args[0] == "pick")
                {
                    UnityEngine.UI.Button[] buttons = menu.GetComponentsInChildren<UnityEngine.UI.Button>(false);
                    UnityEngine.UI.Button button = buttons.Skip(int.Parse(args[1])).FirstOrDefault() ?? throw new ArgumentException($"only {buttons.Length} buttons");
                    button.onClick.Invoke();
                    return new { pressed = Dump.PathOf(button.transform), of = buttons.Length };
                }
                PlayerRig rig = Rig(args[0]);
                Sandbox.Arm.SandboxArm arm = rig.Root.GetComponentInChildren<Sandbox.Arm.SandboxArm>(false) ?? throw new InvalidOperationException("that player isn't holding a spawner arm");
                SplitSandbox.ArmUpdating(arm);
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    menu.gameObject.SetActive(true);
                    MonoSingleton<OptionsManager>.Instance.Freeze();
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return new { owner = SplitSandbox.MenuOwner + 1 };
            });
        }

        private static PlayerRig Rig(string player)
        {
            return SplitSession.Current?.Rigs[int.Parse(player) - 1] ?? throw new InvalidOperationException("not split");
        }
    }
}
