using System;
using System.Linq;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>Test bridge commands for stage 9: sound for both players, power-ups, level stats.</summary>
    internal static class DevStage9Commands
    {
        private static GameObject testSound;
        private static GameObject testFog;
        private static readonly HarmonyLib.AccessTools.FieldRef<VirtualAudioFilter, ulong> SoundGain = HarmonyLib.AccessTools.FieldRefAccess<VirtualAudioFilter, ulong>("_gain");

        /// <summary>What the terminals' pointer hits and from which camera.</summary>
        private static string PointerText()
        {
            Type type = HarmonyLib.AccessTools.TypeByName("ControllerPointer");
            object best = HarmonyLib.AccessTools.Field(type, "bestResult").GetValue(null);
            UnityEngine.UI.GraphicRaycaster raycaster = HarmonyLib.AccessTools.Field(type, "raycaster").GetValue(null) as UnityEngine.UI.GraphicRaycaster;
            string hit = best is UnityEngine.EventSystems.RaycastResult result && result.gameObject != null ? result.gameObject.name : "nothing";
            string camera = raycaster != null && raycaster.eventCamera != null ? Dump.PathOf(raycaster.eventCamera.transform) + " " + raycaster.eventCamera.pixelWidth + "x" + raycaster.eventCamera.pixelHeight : "none";
            return $"hits {hit} from {camera}";
        }

        public static void Register()
        {
            DevBridge.Register("audio", args => SplitAudio.Describe());
            DevBridge.Register("soundat", args =>
            {
                // soundat <player> <metres ahead>|off: a looping sound that far in front of that player, played through
                // the game's mixer. soundgain reads how loud the mixer makes it (left, right).
                UnityEngine.Object.Destroy(testSound);
                if (args[0] == "off")
                {
                    return "removed";
                }
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                Transform head = rig.MainCamera.transform;
                testSound = new GameObject("Splitscreen test sound");
                testSound.transform.position = head.position + head.forward * float.Parse(args[1]);
                AudioSource source = testSound.AddComponent<AudioSource>();
                source.clip = AudioClip.Create("Splitscreen test tone", 4410, 1, 44100, false);
                source.loop = true;
                source.volume = 0f;
                source.spatialBlend = 1f;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = 1f;
                source.maxDistance = 40f;
                source.Play(tracked: true);
                return testSound.transform.position.ToString("F1");
            });
            DevBridge.Register("soundgain", args =>
            {
                VirtualAudioFilter filter = testSound != null ? testSound.GetComponent<VirtualAudioFilter>() : null;
                if (filter == null)
                {
                    return null;
                }
                ulong gain = SoundGain(filter);
                byte[] bytes = BitConverter.GetBytes(gain);
                return new[] { BitConverter.ToSingle(bytes, 0), BitConverter.ToSingle(bytes, 4) };
            });
            DevBridge.Register("stage9", args =>
            {
                // stage9: the stage 9 pieces at a glance: sound, skies, power-up meters, level stats, messages, terminals.
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                return new
                {
                    audio = SplitAudio.Describe(),
                    skyDrawsForPlayer2 = SkyboxPlayer2CameraPatch.Drawn,
                    limboSkies = UnityEngine.Object.FindObjectsOfType<LimboSkybox>().Length,
                    spaceSkies = UnityEngine.Object.FindObjectsOfType<SpaceSkybox>().Length,
                    portals = UnityEngine.Object.FindObjectsOfType<ULTRAKILL.Portal.Portal>(true).Length,
                    powerUpMeters = session.Rigs.Select(rig => PlayerContext.InstanceFor(typeof(PowerUpMeter), rig.Slot) != null).ToArray(),
                    levelStats = new[] { SplitLevelStats.Shows(0), SplitLevelStats.Shows(1) },
                    perPlayerMessages = SplitHudText.PerPlayerMessages,
                    terminalUser = ShopPointerPatch.LastUser + 1,
                    terminalUserNow = SplitZones.TerminalUser(out ScreenZone zone) + 1,
                    terminal = zone != null ? Dump.PathOf(zone.transform) : null,
                    pointerRuns = ShopPointerPatch.Runs,
                    pointer = PointerText(),
                    fog = SplitFog.Describe(),
                };
            });
            DevBridge.Register("lookat", args =>
            {
                // lookat <player> <path> [u v]: turns that player's view to look straight at an object (a terminal's
                // button): the middle of a UI element, or the point (u, v) across it (0..1 from its bottom left).
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                bool at = args.Length > 3 && float.TryParse(args[args.Length - 2], out float u) & float.TryParse(args[args.Length - 1], out float v);
                string path = string.Join(" ", args.Skip(1).Take(args.Length - 1 - (at ? 2 : 0)));
                Transform target = Resources.FindObjectsOfTypeAll<Transform>().Where(t => t.gameObject.scene.IsValid() && Dump.PathOf(t) == path)
                    .OrderByDescending(t => t.gameObject.activeInHierarchy).FirstOrDefault() ?? throw new ArgumentException("not found: " + path);
                Vector3 point = target.position;
                if (target is RectTransform rect)
                {
                    Rect r = rect.rect;
                    point = rect.TransformPoint(at ? new Vector2(r.xMin + r.width * float.Parse(args[args.Length - 2]), r.yMin + r.height * float.Parse(args[args.Length - 1])) : r.center);
                }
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
            DevBridge.Register("fogarea", args =>
            {
                // fogarea <player> on <start> <end> | off | remove: a fog area (3 m box) where that player stands, which
                // sets thick red fog from start to end metres (or turns fog off), as a level's fog area does. The player
                // standing there walks into it straight away. fog shows each player's fog.
                UnityEngine.Object.Destroy(testFog);
                if (args[0] == "remove")
                {
                    return "removed";
                }
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                testFog = new GameObject("Splitscreen test fog area");
                testFog.SetActive(false);
                testFog.transform.position = rig.Movement.transform.position;
                BoxCollider box = testFog.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = Vector3.one * 3f;
                FogEnabler area = testFog.AddComponent<FogEnabler>();
                area.disable = args[1] == "off";
                if (!area.disable)
                {
                    area.changeFogSettings = true;
                    area.fogColor = new Color(0.6f, 0f, 0f);
                    area.fogMinimum = float.Parse(args[2]);
                    area.fogMaximum = float.Parse(args[3]);
                }
                testFog.SetActive(true);
                return Dump.PathOf(testFog.transform);
            });
            DevBridge.Register("fog", args => SplitFog.Describe());
            DevBridge.Register("platformer", args =>
            {
                // platformer fps|platformer: player 1 changes to V1 or to the platformer character, as 4-S's level does.
                PlayerTracker tracker = (PlayerTracker)PlayerContext.InstanceFor(typeof(PlayerTracker), PlayerContext.P1) ?? throw new InvalidOperationException("not split");
                int previous = PlayerContext.Enter(PlayerContext.P1);
                try
                {
                    if (args[0] == "fps")
                    {
                        tracker.ChangeToFPS();
                    }
                    else
                    {
                        tracker.ChangeToPlatformer();
                    }
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return tracker.playerType.ToString();
            });
            DevBridge.Register("powerup", args =>
            {
                // powerup <player> [maker]: a dual-wield power-up where that player stands, picked up as they walk into
                // it. With a maker, it appears during that player's own action (their kill switching a room on, or
                // their Sandbox arm placing it).
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                GameObject effect = new GameObject("Splitscreen test power-up effect");
                effect.SetActive(false);
                GameObject pickup = new GameObject("Splitscreen test power-up");
                pickup.SetActive(false);
                pickup.transform.position = rig.Movement.transform.position;
                SphereCollider sphere = pickup.AddComponent<SphereCollider>();
                sphere.isTrigger = true;
                sphere.radius = 2f;
                DualWieldPickup dual = pickup.AddComponent<DualWieldPickup>();
                dual.pickUpEffect = effect;
                dual.juiceAmount = 30f;
                if (args.Length > 1)
                {
                    int saved = PlayerContext.Save();
                    PlayerContext.Enter(int.Parse(args[1]) - 1);
                    PlayerContext.Actor = PlayerContext.ActorKind.Player;
                    try
                    {
                        // As the game makes them: a new copy of a prefab.
                        GameObject made = UnityEngine.Object.Instantiate(pickup);
                        if (made.GetComponent<SplitOwner>() == null)
                        {
                            // This template sits in the scene, unlike a prefab: mark the copy as a prefab's would be.
                            Owners.MarkSpawned(made, int.Parse(args[1]) - 1, true);
                        }
                        ContextPatcher.EnsureTypesForSpawn(null, made);
                        UnityEngine.Object.Destroy(pickup);
                        pickup = made;
                    }
                    finally
                    {
                        PlayerContext.Restore(saved);
                    }
                }
                pickup.SetActive(true);
                UnityEngine.Object.Destroy(pickup, 5f);
                UnityEngine.Object.Destroy(effect, 5f);
                return "placed";
            });
            DevBridge.Register("powerups", args =>
            {
                // powerups: each player's power-up meter (juice left) and dual-wield copies of their gun.
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                return session.Rigs.Select(rig =>
                {
                    PowerUpMeter meter = session.Overlay?.Roots[rig.Slot].GetComponentInChildren<PowerUpMeter>(true);
                    return new
                    {
                        player = rig.Slot + 1,
                        juice = meter != null ? meter.juice : -1f,
                        dualWields = rig.Root.GetComponentsInChildren<DualWield>(true).Length,
                        instanceIsTheirs = PlayerContext.InstanceFor(typeof(PowerUpMeter), rig.Slot) == meter,
                    };
                }).ToArray();
            });
        }
    }
}
