using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;

namespace UltrakillSplitscreen
{
    /// <summary>Test bridge commands for level flow: arenas, the shared overlay's pieces, non-player cameras.</summary>
    internal static class DevLevelFlowCommands
    {
        private static GameObject testCamera;
        private static GameObject testZone;
        private static GameObject testFloor;
        private static GameObject testActivator;
        private static GameObject testPit;

        public static void Register()
        {
            DevBridge.Register("arenas", args =>
            {
                // arenas [all]: every arena trigger (ActivateArena) and event trigger (ObjectActivator) that wakes
                // enemies or locks doors, with its doors and trigger box.
                bool all = args.Length > 0 && args[0] == "all";
                List<object> found = new List<object>();
                foreach (ActivateArena arena in Resources.FindObjectsOfTypeAll<ActivateArena>().Where(a => a != null && a.gameObject.scene.IsValid()))
                {
                    if (!all && (arena.forEnemy || arena.doors == null || arena.doors.Length == 0))
                    {
                        continue;
                    }
                    Collider box = arena.GetComponent<Collider>();
                    found.Add(new
                    {
                        kind = "ActivateArena",
                        path = Dump.PathOf(arena.transform),
                        active = arena.gameObject.activeInHierarchy,
                        arena.activated,
                        arena.forEnemy,
                        arena.onlyWave,
                        arena.waitForStatus,
                        arena.activateOnEnable,
                        trigger = box != null ? $"{box.bounds.center:F1} size {box.bounds.size:F1} trigger={box.isTrigger}" : "none",
                        enemies = arena.enemies?.Length ?? 0,
                        doors = DoorsText(arena.doors),
                        gate = SplitArenas.Describe(arena),
                    });
                }
                foreach (ObjectActivator activator in Resources.FindObjectsOfTypeAll<ObjectActivator>().Where(a => a != null && a.gameObject.scene.IsValid()))
                {
                    int enemies = (activator.events?.toActivateObjects ?? new GameObject[0]).Where(g => g != null).Sum(g => g.GetComponentsInChildren<EnemyIdentifier>(true).Length);
                    string[] calls = Calls(activator.events?.onActivate);
                    Door[] locks = SplitArenas.DoorsLockedBy(activator);
                    if (!all && enemies == 0 && locks.Length == 0)
                    {
                        continue;
                    }
                    Collider box = activator.GetComponent<Collider>();
                    found.Add(new
                    {
                        kind = "ObjectActivator",
                        path = Dump.PathOf(activator.transform),
                        active = activator.gameObject.activeInHierarchy,
                        activator.activated,
                        activator.oneTime,
                        activator.disableOnExit,
                        activator.forEnemies,
                        activator.delay,
                        trigger = box != null ? $"{box.bounds.center:F1} size {box.bounds.size:F1} trigger={box.isTrigger}" : "none",
                        enemies,
                        toActivate = (activator.events?.toActivateObjects ?? new GameObject[0]).Where(g => g != null).Select(g => g.name).Take(8).ToArray(),
                        toDisActivate = (activator.events?.toDisActivateObjects ?? new GameObject[0]).Where(g => g != null).Select(g => g.name).Take(8).ToArray(),
                        calls,
                        doors = DoorsText(locks),
                        gate = SplitArenas.Describe(activator),
                    });
                }
                return found;
            });
            DevBridge.Register("sealsurvey", args =>
            {
                // sealsurvey: every trigger box with an arena or event trigger that locks or closes doors or
                // switches on solid geometry, and whether the combat-room gate counts it as a fight.
                HashSet<GameObject> boxes = new HashSet<GameObject>();
                foreach (Component c in Resources.FindObjectsOfTypeAll<ActivateArena>().Cast<Component>().Concat(Resources.FindObjectsOfTypeAll<ObjectActivator>()))
                {
                    if (c != null && c.gameObject.scene.IsValid() && c.GetComponent<Collider>() is Collider col && col.isTrigger && c.transform.position.x < 5000f)
                    {
                        boxes.Add(c.gameObject);
                    }
                }
                List<object> found = new List<object>();
                foreach (GameObject box in boxes)
                {
                    bool any = box.GetComponents<ObjectActivator>().Any(a => !a.forEnemies && !a.disableOnExit
                            && (SplitArenas.DoorsLockedBy(a).Length > 0 || SplitArenas.DoorsClosedBy(a).Length > 0 || SplitArenas.WallsSwitchedOnBy(a).Length > 0))
                        || box.GetComponents<ActivateArena>().Any(a => !a.forEnemy && a.doors != null && a.doors.Any(d => d != null));
                    if (!any)
                    {
                        continue;
                    }
                    found.Add(new { path = Dump.PathOf(box.transform), info = SplitArenas.Survey(box) });
                }
                return found;
            });
            DevBridge.Register("overlay", args =>
            {
                // overlay: the shared overlay's pieces (and their children one level down), with where they sit.
                Canvas shared = SplitSession.Current?.Overlay?.Shared ?? throw new InvalidOperationException("no shared overlay");
                return shared.transform.Cast<Transform>().Select(t => new
                {
                    name = t.name,
                    active = t.gameObject.activeSelf,
                    rect = RectText(t as RectTransform),
                    components = string.Join(",", t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => c.GetType().Name)),
                    children = t.Cast<Transform>().Select(c => $"{c.name}{(c.gameObject.activeSelf ? "" : " (off)")} {RectText(c as RectTransform)}").Take(12).ToArray(),
                }).ToArray();
            });
            DevBridge.Register("uifind", args =>
            {
                // uifind <ComponentType>: where that UI piece sits (canvas, path, anchors, size).
                Type type = typeof(NewMovement).Assembly.GetType(args[0]) ?? throw new ArgumentException("no type " + args[0]);
                return Resources.FindObjectsOfTypeAll(type).OfType<Component>().Where(c => c.gameObject.scene.IsValid()).Select(c => new
                {
                    path = Dump.PathOf(c.transform),
                    active = c.gameObject.activeInHierarchy,
                    canvas = c.GetComponentInParent<Canvas>(true) is Canvas canvas ? Dump.PathOf(canvas.rootCanvas.transform) + " " + canvas.rootCanvas.renderMode : null,
                    rect = RectText(c.transform as RectTransform),
                    parent = c.transform.parent != null ? RectText(c.transform.parent as RectTransform) : null,
                    screen = c.transform is RectTransform rt ? ScreenRect(rt) : null,
                }).ToArray();
            });
            DevBridge.Register("cameras", args =>
            {
                // cameras: every camera in the level that isn't one of the players' own, on or off.
                SplitSession session = SplitSession.Current;
                return Resources.FindObjectsOfTypeAll<Camera>()
                    .Where(c => c.gameObject.scene.IsValid() && (session == null || Owners.BodyOf(c) < 0))
                    .Select(c => new
                    {
                        path = Dump.PathOf(c.transform),
                        on = c.isActiveAndEnabled,
                        c.depth,
                        rect = c.rect.ToString(),
                        target = c.targetTexture ? c.targetTexture.name : "screen",
                        clear = c.clearFlags.ToString(),
                        mask = c.cullingMask.ToString("X"),
                        tag = c.tag,
                    }).ToArray();
            });
            DevBridge.Register("gate", args => SplitArenas.DescribeAll());
            DevBridge.Register("gotopath", args =>
            {
                // gotopath <player> <path>: puts a player in the middle of an object's trigger box (an arena's,
                // a checkpoint's), as if they'd walked in. Objects that are on are preferred to their switched-off twins.
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                string path = string.Join(" ", args.Skip(1));
                Transform target = Resources.FindObjectsOfTypeAll<Transform>().Where(t => t.gameObject.scene.IsValid() && Dump.PathOf(t) == path)
                    .OrderByDescending(t => t.gameObject.activeInHierarchy).FirstOrDefault() ?? throw new ArgumentException("not found: " + path);
                Collider box = target.GetComponent<Collider>();
                Vector3 position = box != null && box.enabled && target.gameObject.activeInHierarchy ? box.bounds.center : target.position;
                rig.Movement.rb.velocity = Vector3.zero;
                rig.Movement.rb.position = position;
                rig.Movement.transform.position = position;
                return new { position = position.ToString("F1"), active = target.gameObject.activeInHierarchy, size = box != null ? box.bounds.size.ToString("F1") : null };
            });
            DevBridge.Register("doorstate", args =>
            {
                // doorstate <path[#n]>: whether a door is open and locked.
                Door door = DevLevelCommands.FindDoor(string.Join(" ", args));
                return new { door.open, door.locked, position = door.transform.position.ToString("F1"), fullyClosed = door.isFullyClosed, fullyOpen = door.isFullyOpened };
            });
            DevBridge.Register("playerutil", args =>
            {
                // playerutil freeze|unfreeze|disable|enable|deactivate|activate: what a cutscene's level script does to
                // "the player" (PlayerUtilities, or the player's own Deactivate/ActivatePlayer).
                GameObject go = new GameObject("Splitscreen test player utilities");
                PlayerUtilities utilities = go.AddComponent<PlayerUtilities>();
                try
                {
                    switch (args[0])
                    {
                        case "freeze": utilities.FreezePlayer(); break;
                        case "unfreeze": utilities.UnfreezePlayer(); break;
                        case "disable": utilities.DisablePlayer(); break;
                        case "enable": utilities.EnablePlayer(); break;
                        case "deactivate": SplitSession.Current.P1.Movement.DeactivatePlayer(); break;
                        case "activate": SplitSession.Current.P1.Movement.ActivatePlayer(); break;
                        default: throw new ArgumentException("unknown " + args[0]);
                    }
                }
                finally
                {
                    UnityEngine.Object.Destroy(go);
                }
                return args[0];
            });
            DevBridge.Register("music", args =>
            {
                // music: whether the arena (battle) music is on.
                MusicManager music = MonoSingleton<MusicManager>.Instance;
                return music == null ? null : new { music.requestedThemes, battle = HarmonyLib.Traverse.Create(music).Field("arenaMode").GetValue() };
            });
            DevBridge.Register("levelflow", args =>
            {
                // levelflow: the full-screen view, the level end, cutscenes, regroups, teleports, hints, rooms.
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                return new
                {
                    fullScreen = SplitView.FullScreenSlot + 1,
                    fullScreenReasons = SplitView.FullScreenReasons.ToString(),
                    viewports = session.Rigs.Select(r => new { player = r.Slot + 1, rect = r.VirtualCamera.rect.ToString(), on = r.VirtualCamera.isActiveAndEnabled, picture = r.Renderer && r.Renderer.mainTex ? $"{r.Renderer.mainTex.width}x{r.Renderer.mainTex.height}" : null }).ToArray(),
                    overlays = session.Overlay?.Roots.Select(r => r != null && r.GetComponent<Canvas>().enabled).ToArray(),
                    levelEnded = SplitLevelEnd.Ended,
                    finisher = SplitLevelEnd.Finisher + 1,
                    timeKept = SplitLevelEnd.TimeKept,
                    cutscene = SplitCutscenes.Active != null ? Dump.PathOf(SplitCutscenes.Active.transform) : null,
                    regroups = SplitRegroup.Count,
                    regroupHeld = SplitRegroup.HeldSeconds,
                    regroupKeys = new[] { SplitRegroup.KeyName(0), SplitRegroup.KeyName(1) },
                    levelTeleports = SplitTeleports.LevelTeleports,
                    outOfBoundsToPartner = SplitTeleports.OutOfBoundsToPartner,
                    hints = HintHud.Describe(),
                    checkpoint = SplitLevelFlowStats.LastCheckpoint != null ? SplitLevelFlowStats.LastCheckpoint.name : null,
                    checkpointTakenBy = SplitLevelFlowStats.CheckpointTakenBy + 1,
                    rooms = SplitRooms.Describe(),
                    players = session.Rigs.Select(r => new
                    {
                        player = r.Slot + 1,
                        position = r.Movement.transform.position.ToString("F1"),
                        r.Movement.activated,
                        r.Movement.levelOver,
                        r.Movement.dead,
                        moving = r.Movement.enabled,
                        active = r.Movement.gameObject.activeInHierarchy,
                        kinematic = r.Movement.rb.isKinematic,
                        cameraActivated = r.CameraController.activated,
                    }).ToArray(),
                };
            });
            DevBridge.Register("mirror", args => SplitSession.Current?.HudMirror?.Describe() ?? throw new InvalidOperationException("no shared HUD copies"));
            DevBridge.Register("hudmessage", args =>
            {
                // hudmessage <text> | hudmessage tip stats|variation: a level/tutorial message, as a level script sends
                // one; or one of the game's two tips that name a key in their text (the level stats tip, the shop's
                // variation tip), sent as the game sends them.
                HudMessageReceiver receiver = MonoSingleton<HudMessageReceiver>.Instance;
                if (args.Length == 2 && args[0] == "tip")
                {
                    if (args[1] == "variation")
                    {
                        receiver.SendHudMessage("Cycle through <color=orange>EQUIPPED</color> variations with '<color=orange>", "ChangeVariation", "</color>'.");
                    }
                    else
                    {
                        receiver.SendHudMessage("Hold <color=orange>TAB</color> to see current stats when <color=orange>REPLAYING</color> a level.\n<color=orange>DOUBLE TAP</color> to keep open.");
                    }
                    return "sent";
                }
                receiver.SendHudMessage(string.Join(" ", args));
                return "sent";
            });
            DevBridge.Register("keymessage", args =>
            {
                // keymessage [Jump|Slide|Dodge|...]: a tutorial message naming a control ("PRESS ... TO JUMP"), sent as a
                // level's message trigger sends it. mirror shows what each half says.
                string name = args.Length > 0 ? args[0] : "Jump";
                InputActionState state = (InputActionState)typeof(PlayerInput).GetField(name).GetValue(MonoSingleton<InputManager>.Instance.InputSource);
                GameObject go = new GameObject("Splitscreen test key message");
                go.SetActive(false);
                HudMessage message = go.AddComponent<HudMessage>();
                message.message = "PRESS <color=orange>";
                message.message2 = "</color> TO " + name.ToUpperInvariant();
                message.actionReference = UnityEngine.InputSystem.InputActionReference.Create(state.Action);
                message.timed = true;
                go.SetActive(true);
                UnityEngine.Object.Destroy(go, 10f);
                return "sent";
            });
            DevBridge.Register("subtitle", args =>
            {
                // subtitle <text>: a subtitle line, as a voice line shows one.
                MonoSingleton<SubtitleController>.Instance.DisplaySubtitle(string.Join(" ", args), null, ignoreSetting: true);
                return "shown";
            });
            DevBridge.Register("regroup", args => SplitRegroup.Regroup(int.Parse(args[0]) - 1));
            DevBridge.Register("bossbar", args =>
            {
                // bossbar <x> <y> <z>: a Filth with a boss health bar (as a level's boss has), to see the bar.
                GameObject prefab = MonoSingleton<DefaultReferenceManager>.Instance.GetEnemyPrefab(EnemyType.Filth) ?? throw new InvalidOperationException("no Filth prefab");
                GameObject enemy = UnityEngine.Object.Instantiate(prefab, new Vector3(float.Parse(args[0]), float.Parse(args[1]), float.Parse(args[2])), Quaternion.identity);
                enemy.SetActive(true);
                EnemyIdentifier eid = enemy.GetComponentInChildren<EnemyIdentifier>(true);
                BossHealthBar bar = eid.gameObject.AddComponent<BossHealthBar>();
                bar.bossName = "SPLITSCREEN TEST BOSS";
                return Dump.PathOf(eid.transform);
            });
            DevBridge.Register("cutscenecam", args =>
            {
                // cutscenecam on|off: a camera that isn't a player's drawing to the whole screen, as a cutscene's.
                UnityEngine.Object.Destroy(testCamera);
                if (args[0] == "off")
                {
                    return "removed";
                }
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                testCamera = new GameObject("Splitscreen test cutscene camera");
                testCamera.transform.position = session.P1.MainCamera.transform.position + Vector3.up * 10f;
                testCamera.transform.rotation = Quaternion.Euler(60f, 0f, 0f);
                Camera cam = testCamera.AddComponent<Camera>();
                cam.depth = 5f;
                return Dump.PathOf(testCamera.transform);
            });
            DevBridge.Register("levelteleport", args =>
            {
                // levelteleport <x> <y> <z>: a level script teleporting "the player" there (TeleportPlayer, by event).
                GameObject go = new GameObject("Splitscreen test level teleport");
                go.SetActive(false);
                TeleportPlayer teleport = go.AddComponent<TeleportPlayer>();
                teleport.notRelative = true;
                teleport.objectivePosition = new Vector3(float.Parse(args[0]), float.Parse(args[1]), float.Parse(args[2]));
                teleport.onTeleportPlayer = new UltrakillEvent();
                teleport.PerformTheTeleport();
                UnityEngine.Object.Destroy(go);
                return SplitSession.Current?.Rigs.Select(r => r.Movement.transform.position.ToString("F1")).ToArray();
            });
            DevBridge.Register("oob", args =>
            {
                // oob <player> | oob off: an out-of-bounds zone where a player stands (as falling off the map would).
                UnityEngine.Object.Destroy(testZone);
                if (args[0] == "off")
                {
                    return "removed";
                }
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                testZone = new GameObject("Splitscreen test out of bounds");
                testZone.SetActive(false);
                testZone.transform.position = rig.Movement.transform.position;
                BoxCollider box = testZone.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = Vector3.one * 3f;
                OutOfBounds oob = testZone.AddComponent<OutOfBounds>();
                oob.toActivate = new GameObject[0];
                oob.toDisactivate = new GameObject[0];
                oob.toUnlock = new Door[0];
                testZone.SetActive(true);
                return testZone.transform.position.ToString("F1");
            });
            DevBridge.Register("eventroom", args =>
            {
                // eventroom <standingPlayer> <triggeringPlayer>: a floor under one player that a level event (an event
                // trigger the other player walks into) turns off. eventroom off removes them. Returns the floor's path.
                UnityEngine.Object.Destroy(testFloor);
                UnityEngine.Object.Destroy(testActivator);
                if (args[0] == "off")
                {
                    return "removed";
                }
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                PlayerRig standing = session.Rigs[int.Parse(args[0]) - 1];
                PlayerRig triggering = session.Rigs[int.Parse(args[1]) - 1];
                testFloor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                testFloor.name = "Splitscreen test floor";
                testFloor.layer = 8;
                testFloor.transform.position = standing.Movement.transform.position + new Vector3(0f, 30f, 0f);
                testFloor.transform.localScale = new Vector3(6f, 1f, 6f);
                Vector3 onTop = testFloor.transform.position + Vector3.up * 2f;
                standing.Movement.rb.velocity = Vector3.zero;
                standing.Movement.rb.position = onTop;
                standing.Movement.transform.position = onTop;
                testActivator = new GameObject("Splitscreen test event trigger");
                testActivator.SetActive(false);
                testActivator.transform.position = triggering.Movement.transform.position;
                BoxCollider box = testActivator.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = Vector3.one * 3f;
                ObjectActivator activator = testActivator.AddComponent<ObjectActivator>();
                activator.oneTime = true;
                activator.events = new UltrakillEvent { toDisActivateObjects = new[] { testFloor }, toActivateObjects = new GameObject[0] };
                testActivator.SetActive(true);
                return Dump.PathOf(testFloor.transform);
            });
            DevBridge.Register("pits", args => Resources.FindObjectsOfTypeAll<FinalPit>().Where(p => p.gameObject.scene.IsValid()).Select(p => new
            {
                // pits: every level-end pit, on or off.
                path = Dump.PathOf(p.transform),
                active = p.gameObject.activeInHierarchy,
                position = p.transform.position.ToString("F1"),
                p.fakeEnd,
                p.secondPit,
                p.rankless,
            }).ToArray());
            DevBridge.Register("setactive", args =>
            {
                // setactive <path> true|false: switches an object (found even while off) and all its parents on.
                bool on = bool.Parse(args[args.Length - 1]);
                string path = string.Join(" ", args.Take(args.Length - 1));
                GameObject go = Resources.FindObjectsOfTypeAll<Transform>().Where(t => t.gameObject.scene.IsValid() && Dump.PathOf(t) == path).Select(t => t.gameObject).FirstOrDefault()
                    ?? throw new ArgumentException("not found: " + path);
                if (on)
                {
                    for (Transform t = go.transform; t != null; t = t.parent)
                    {
                        t.gameObject.SetActive(true);
                    }
                }
                else
                {
                    go.SetActive(false);
                }
                return go.activeInHierarchy;
            });
            DevBridge.Register("intopit", args =>
            {
                // intopit <player> <pitPath>: drops a player into a level-end pit's trigger, as if they'd jumped in.
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                string path = string.Join(" ", args.Skip(1));
                FinalPit pit = Resources.FindObjectsOfTypeAll<FinalPit>().FirstOrDefault(p => p.gameObject.scene.IsValid() && Dump.PathOf(p.transform) == path)
                    ?? throw new ArgumentException("no pit " + path);
                Collider box = pit.GetComponent<Collider>();
                Vector3 position = box != null ? box.bounds.center : pit.transform.position;
                rig.Movement.rb.velocity = Vector3.zero;
                rig.Movement.rb.position = position;
                rig.Movement.transform.position = position;
                return position.ToString("F1");
            });
            DevBridge.Register("fakepit", args =>
            {
                // fakepit <player>: a "fake" level-end pit where a player stands (the level carries on after the fall).
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                UnityEngine.Object.Destroy(testPit);
                testPit = new GameObject("Splitscreen test fake pit");
                testPit.SetActive(false);
                testPit.transform.position = rig.Movement.transform.position;
                BoxCollider box = testPit.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = Vector3.one * 3f;
                FinalPit pit = testPit.AddComponent<FinalPit>();
                pit.fakeEnd = true;
                testPit.SetActive(true);
                return Dump.PathOf(testPit.transform);
            });
            DevBridge.Register("playeractivator", args =>
            {
                // playeractivator: a level-start trigger activating "the player" (as walking into the next section does).
                UnityEngine.Object.Destroy(testPit);
                GameObject go = new GameObject("Splitscreen test player activator");
                PlayerActivator activator = go.AddComponent<PlayerActivator>();
                activator.Activate();
                UnityEngine.Object.Destroy(go);
                return "activated";
            });
            DevBridge.Register("rankdata", args =>
            {
                // rankdata: what the save holds for this level (ranks, secrets) and the slot's level progress and money.
                RankData rank = GameProgressSaver.GetRank(returnNull: true);
                int difficulty = MonoSingleton<PrefsManager>.Instance.GetInt("difficulty");
                return new
                {
                    level = MonoSingleton<StatsManager>.Instance.levelNumber,
                    difficulty,
                    ranks = rank?.ranks,
                    stats = rank?.stats?.Select(s => s == null ? null : $"{s.time:F1}s {s.kills} kills {s.style} style").ToArray(),
                    secrets = rank?.secretsFound,
                    rank?.challenge,
                    progress = GameProgressSaver.GetProgress(difficulty),
                    money = GameProgressSaver.GetMoney(),
                };
            });
            DevBridge.Register("saverank", args =>
            {
                // saverank <rank> <seconds>: the level end's save, as if the run had ended with that rank (0-6, 12 = P)
                // and time. Writes the save: snapshot it first.
                StatsManager stats = MonoSingleton<StatsManager>.Instance;
                stats.rankScore = int.Parse(args[0]);
                stats.seconds = float.Parse(args[1]);
                GameProgressSaver.SaveRank();
                return SplitLevelEnd.TimeKept;
            });
            DevBridge.Register("doorlayers", args => UnityEngine.Object.FindObjectsOfType<Door>(true)
                .SelectMany(d => d.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger))
                .GroupBy(c => LayerMask.LayerToName(c.gameObject.layer) + "(" + c.gameObject.layer + ")")
                .ToDictionary(g => g.Key, g => g.Count()));
        }

        private static string[] DoorsText(Door[] doors)
        {
            return (doors ?? new Door[0]).Where(d => d != null).Select(d => $"{Dump.PathOf(d.transform)} @{d.transform.position:F0} {(d.locked ? "locked" : "unlocked")} {(d.open ? "open" : "closed")}").ToArray();
        }

        private static string[] Calls(UnityEventBase e)
        {
            if (e == null)
            {
                return new string[0];
            }
            return Enumerable.Range(0, e.GetPersistentEventCount())
                .Select(i => $"{(e.GetPersistentTarget(i) != null ? e.GetPersistentTarget(i).GetType().Name + ":" + e.GetPersistentTarget(i).name : "null")}.{e.GetPersistentMethodName(i)}")
                .ToArray();
        }

        private static string RectText(RectTransform rt)
        {
            return rt == null ? "" : $"anchors {rt.anchorMin:F2}-{rt.anchorMax:F2} pos {rt.anchoredPosition:F0} size {rt.sizeDelta:F0} pivot {rt.pivot:F2} scale {rt.localScale.x:F2}";
        }

        private static string ScreenRect(RectTransform rt)
        {
            Vector3[] corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            return $"{corners[0].x:F0},{corners[0].y:F0} - {corners[2].x:F0},{corners[2].y:F0}";
        }
    }
}
