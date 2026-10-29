using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using GameSettingsMenu = global::SettingsMenu.Components.SettingsMenu;
using SettingsItemBuilder = global::SettingsMenu.Components.SettingsItemBuilder;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Test bridge commands for the fixes after the user's stage 8 test: the SPLITSCREEN settings tab and its options,
    /// the revive clock, the shared arsenal, and blood healing whoever touches it.
    /// </summary>
    internal static class DevOptionsCommands
    {
        public static void Register()
        {
            DevBridge.Register("options", args => new
            {
                layout = ModConfig.Layout.Value.ToString(),
                enemyHealth = ModConfig.EnemyHealth.Value.ToString(),
                multiplier = SplitOptions.EnemyHealthMultiplier,
                reviveBlood = SplitOptions.ReviveBlood,
                rects = new[] { SplitView.SplitRect(0).ToString("F2"), SplitView.SplitRect(1).ToString("F2") },
            });
            DevBridge.Register("optionstab", args => Menus().Select(Describe).ToArray());
            DevBridge.Register("texts", args =>
            {
                // texts <depth> <path>: the texts under an object (switched-off ones too), down to that depth.
                int depth = int.Parse(args[0]);
                string path = string.Join(" ", args.Skip(1));
                Transform root = Resources.FindObjectsOfTypeAll<Transform>().FirstOrDefault(t => t.gameObject.scene.IsValid() && Dump.PathOf(t) == path)
                    ?? throw new ArgumentException("not found: " + path);
                int baseDepth = Dump.PathOf(root).Count(c => c == '/');
                return root.GetComponentsInChildren<TMPro.TMP_Text>(true)
                    .Where(t => Dump.PathOf(t.transform).Count(c => c == '/') - baseDepth <= depth)
                    .Select(t => Dump.PathOf(t.transform).Substring(path.Length) + ": " + t.text).ToArray();
            });
            DevBridge.Register("optionsopen", args =>
            {
                // optionsopen: opens the settings menu and clicks the SPLITSCREEN tab, as a player would: in a level
                // that's from the pause menu. (Opening and closing it unpaused leaves the pause menu up in a running
                // game, which a player can't do, and player 1's clicks stop reaching the guns reliably.)
                OptionsManager options = MonoSingleton<OptionsManager>.Instance;
                if (!options.mainMenu && !options.paused)
                {
                    options.Pause();
                }
                options.OpenOptions();
                GameSettingsMenu menu = Menus().FirstOrDefault(m => m.gameObject.activeInHierarchy) ?? throw new InvalidOperationException("no settings menu open");
                Button tab = menu.transform.Find("Navigation Rail/Splitscreen")?.GetComponent<Button>() ?? throw new InvalidOperationException("no SPLITSCREEN tab");
                tab.onClick.Invoke();
                return Describe(menu);
            });
            DevBridge.Register("optionsclose", args =>
            {
                MonoSingleton<OptionsManager>.Instance.CloseOptions();
                return "closed";
            });
            DevBridge.Register("optionsitem", args =>
            {
                // optionsitem <key> <value>: moves the tab's control (dropdown choice, or slider position) as a player would.
                SettingsItemBuilder item = Item(args[0]);
                float value = float.Parse(args[1]);
                TMP_Dropdown dropdown = item.GetComponentInChildren<TMP_Dropdown>(true);
                Slider slider = item.GetComponentInChildren<Slider>(true);
                if (dropdown != null)
                {
                    dropdown.value = Mathf.RoundToInt(value);
                }
                else if (slider != null)
                {
                    slider.value = value;
                }
                return Control(item);
            });
            DevBridge.Register("optionsreset", args =>
            {
                // optionsreset <key>: presses the item's reset button.
                SettingsItemBuilder item = Item(args[0]);
                SettingsRestoreDefaultButton reset = item.GetComponentInChildren<SettingsRestoreDefaultButton>(true) ?? throw new InvalidOperationException("no reset button");
                reset.RestoreDefault();
                return Control(item);
            });
            DevBridge.Register("downtimer", args =>
            {
                // downtimer <seconds>: sets the seconds left to collect the blood for a downed player.
                SplitDeath.SetTimeLeft(float.Parse(args[0]));
                return SplitDeath.TimeLeft;
            });
            DevBridge.Register("loadout", args =>
            {
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                return session.Rigs.Select(rig =>
                {
                    GunControl gun = rig.Root.GetComponentInChildren<GunControl>(true);
                    FistControl fist = rig.Root.GetComponentInChildren<FistControl>(true);
                    return new
                    {
                        player = rig.Slot + 1,
                        slots = gun.slots.Select(s => s.Where(w => w != null).Select(w => w.name).ToArray()).ToArray(),
                        current = gun.currentWeapon != null ? gun.currentWeapon.name : null,
                        currentActive = gun.currentWeapon != null && gun.currentWeapon.activeSelf,
                        activeWeapons = gun.allWeapons.Count(w => w != null && w.activeSelf),
                        gun.activated,
                        gun.noWeapons,
                        arms = SpawnedArms(fist).Count(a => a != null),
                        armActive = SpawnedArms(fist).Count(a => a != null && a.activeSelf),
                        mirrored = SplitLoadout.Mirrored,
                    };
                }).ToArray();
            });
            DevBridge.Register("resetweapons", args =>
            {
                // resetweapons <player>: rebuilds that player's weapons, as an equip change at a shop terminal does.
                PlayerRig rig = Rig(args[0]);
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    rig.Root.GetComponentInChildren<GunSetter>(true).ResetWeapons();
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return SplitLoadout.Mirrored;
            });
            DevBridge.Register("resetfists", args =>
            {
                PlayerRig rig = Rig(args[0]);
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    rig.Root.GetComponentInChildren<FistControl>(true).ResetFists();
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return SplitLoadout.Mirrored;
            });
            DevBridge.Register("dropslot", args =>
            {
                // dropslot <player> <slot 1-5>: takes that player's weapons in a slot away (as if they didn't own them).
                PlayerRig rig = Rig(args[0]);
                GunControl gun = rig.Root.GetComponentInChildren<GunControl>(true);
                List<GameObject> slot = gun.slots[int.Parse(args[1]) - 1];
                foreach (GameObject weapon in slot)
                {
                    UnityEngine.Object.Destroy(weapon);
                }
                slot.Clear();
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    gun.UpdateWeaponList();
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return gun.slots.Select(s => s.Count).ToArray();
            });
            DevBridge.Register("taggedblood", args =>
            {
                // taggedblood <player> <hp> <ownerPlayer>: a splatter where a player stands that carries another
                // player's tag (as a pooled splatter first made during that player's kill used to).
                PlayerRig rig = Rig(args[0]);
                int owner = int.Parse(args[2]) - 1;
                GameObject gore = MonoSingleton<BloodsplatterManager>.Instance.GetGore(GoreType.Head);
                Bloodsplatter splatter = gore.GetComponent<Bloodsplatter>();
                Owners.MarkSpawned(gore, owner, true);
                ContextPatcher.EnsureTypesForSpawn(null, gore);
                splatter.hpAmount = int.Parse(args[1]);
                gore.transform.SetParent(null, true);
                gore.transform.position = rig.Movement.transform.position;
                splatter.GetReady();
                return new { owner = Owners.Of(splatter) + 1 };
            });
            DevBridge.Register("spawnblood", args =>
            {
                // spawnblood <asPlayer>: makes a new splatter (as the pool does when it runs dry) during that
                // player's own code, and says whether it got a player's tag.
                PlayerRig rig = Rig(args[0]);
                GameObject pooled = MonoSingleton<BloodsplatterManager>.Instance.GetGore(GoreType.Head);
                int saved = PlayerContext.Save();
                PlayerContext.Enter(rig.Slot);
                PlayerContext.Actor = PlayerContext.ActorKind.Player;
                GameObject made;
                try
                {
                    made = UnityEngine.Object.Instantiate(pooled);
                }
                finally
                {
                    PlayerContext.Restore(saved);
                }
                bool tagged = made.GetComponent<SplitOwner>() != null;
                UnityEngine.Object.Destroy(made);
                pooled.GetComponent<Bloodsplatter>().Repool();
                return new { tagged };
            });
            DevBridge.Register("capture", args =>
            {
                // capture <png path>: the game's own screenshot of the finished frame (works while the window is
                // covered or minimised, where a window capture can't see it). Written at the end of the frame.
                string path = string.Join(" ", args);
                ScreenCapture.CaptureScreenshot(path);
                return new { path, size = $"{Screen.width}x{Screen.height}" };
            });
            DevBridge.Register("gunstate", args =>
            {
                // gunstate <player>: the weapon that player holds right now, whether it's ready to fire, its
                // animation, and the game-wide input locks.
                PlayerRig rig = Rig(args[0]);
                GunControl gun = rig.Root.GetComponentInChildren<GunControl>(true);
                GameObject held = gun.currentWeapon;
                Animator anim = held != null ? held.GetComponentInChildren<Animator>() : null;
                Component weapon = held != null ? (Component)held.GetComponent<Revolver>() ?? (Component)held.GetComponent<Shotgun>() ?? held.GetComponent<Nailgun>() : null;
                AnimatorStateInfo? info = anim != null && anim.isActiveAndEnabled ? anim.GetCurrentAnimatorStateInfo(0) : (AnimatorStateInfo?)null;
                GameStateManager states = GameStateManager.Instance;
                return new
                {
                    weapon = held != null ? held.name : null,
                    active = held != null && held.activeInHierarchy,
                    gunReady = weapon != null ? HarmonyLib.Traverse.Create(weapon).Field("gunReady").GetValue() : null,
                    gun.activated,
                    animOn = anim != null && anim.isActiveAndEnabled,
                    animSpeed = anim != null ? anim.speed : 0f,
                    animTime = info?.normalizedTime,
                    animState = info?.shortNameHash,
                    animUpdate = anim != null ? anim.updateMode.ToString() : null,
                    inputLocked = states != null && states.PlayerInputLocked,
                    gameStates = states != null ? HarmonyLib.Traverse.Create(states).Field("stateOrder").GetValue<List<string>>()?.ToArray() : null,
                    Time.timeScale,
                };
            });
            DevBridge.Register("parry", args =>
            {
                // parry <player>: that player parries (as a punch into a projectile does); returns which halves' parry
                // flash is showing right after.
                PlayerRig rig = Rig(args[0]);
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    rig.Movement.Parry();
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return ParryFlashes();
            });
            DevBridge.Register("parryflash", args => ParryFlashes());
            DevBridge.Register("water", args =>
            {
                // water: the level's pools, and each player's water state (touching, under, the underwater look).
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                return new
                {
                    pools = UnityEngine.Object.FindObjectsOfType<Water>().Select(w => new
                    {
                        path = Dump.PathOf(w.transform),
                        center = w.GetComponentInChildren<Collider>() != null ? w.GetComponentInChildren<Collider>().bounds.center.ToString("F1") : null,
                        size = w.GetComponentInChildren<Collider>() != null ? w.GetComponentInChildren<Collider>().bounds.size.ToString("F0") : null,
                        playerTouching = w.isPlayerTouchingWater,
                    }).ToArray(),
                    players = session.Rigs.Select(r => new
                    {
                        player = r.Slot + 1,
                        touching = r.Movement.touchingWaters.Count,
                        under = r.Root.GetComponentInChildren<UnderwaterController>(true)?.inWater,
                    }).ToArray(),
                    screen = SplitShaderGlobals.Describe(),
                    muffled = HarmonyLib.Traverse.Create(MonoSingleton<AudioMixerController>.Instance).Field("isUnderWater").GetValue(),
                };
            });
            DevBridge.Register("dive", args =>
            {
                // dive <player> on|off: that player's head goes under (or comes out of) the level's first pool, as the
                // pool's trigger does it.
                PlayerRig rig = Rig(args[0]);
                Water pool = UnityEngine.Object.FindObjectsOfType<Water>(true).FirstOrDefault() ?? throw new InvalidOperationException("no water in this level");
                UnderwaterController under = rig.Root.GetComponentInChildren<UnderwaterController>(true);
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    if (args[1] == "on")
                    {
                        under.EnterWater(pool);
                    }
                    else
                    {
                        under.OutWater(pool);
                    }
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                return under.inWater;
            });
            DevBridge.Register("inspect", args =>
            {
                // inspect <ComponentType> <path...>: a level object's component settings: its fields, the objects
                // they point at, and what its events switch on, off or call. For reading level scripts.
                Type type = typeof(NewMovement).Assembly.GetType(args[0]) ?? throw new ArgumentException("no type " + args[0]);
                string path = string.Join(" ", args.Skip(1));
                Component component = Resources.FindObjectsOfTypeAll(type).OfType<Component>()
                    .FirstOrDefault(c => c.gameObject.scene.IsValid() && Dump.PathOf(c.transform) == path) ?? throw new ArgumentException("not found: " + path);
                return Fields(component, 0);
            });
            DevBridge.Register("freshness", args =>
            {
                // freshness <player> [reset]: how fresh (for style) that player's held weapon is; reset makes all fresh.
                PlayerRig rig = Rig(args[0]);
                StyleHUD style = rig.Root.GetComponentInChildren<StyleHUD>(true);
                GunControl gun = rig.Root.GetComponentInChildren<GunControl>(true);
                int previous = PlayerContext.Enter(rig.Slot);
                try
                {
                    if (args.Length > 1 && args[1] == "reset")
                    {
                        style.ResetAllFreshness();
                    }
                    return gun.currentWeapon != null ? style.GetFreshnessState(gun.currentWeapon).ToString() : null;
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
            });
            DevBridge.Register("sandbox", args => new { DevSandbox.On, DevSandbox.Writes });
            DevBridge.Register("enemyhealth", args => UnityEngine.Object.FindObjectsOfType<EnemyIdentifier>()
                .Select(e => new { name = e.name, e.health, e.totalHealthModifier, e.dead }).ToArray());
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<FistControl, List<GameObject>> SpawnedArms = HarmonyLib.AccessTools.FieldRefAccess<FistControl, List<GameObject>>("spawnedArms");

        private static object Fields(object target, int depth)
        {
            Dictionary<string, object> fields = new Dictionary<string, object>();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            for (Type t = target.GetType(); t != null && t != typeof(MonoBehaviour) && t != typeof(object); t = t.BaseType)
            {
                foreach (System.Reflection.FieldInfo field in t.GetFields(flags | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    if (!field.IsPublic && !field.IsDefined(typeof(SerializeField), false))
                    {
                        continue;
                    }
                    fields[field.Name] = Value(field.GetValue(target), depth);
                }
            }
            return fields;
        }

        private static object Value(object value, int depth)
        {
            switch (value)
            {
                case null:
                    return null;
                case UnityEngine.Object unity:
                    if (unity == null)
                    {
                        return "(destroyed)";
                    }
                    Transform t = unity is Component c ? c.transform : unity is GameObject g ? g.transform : null;
                    return t != null ? $"{unity.GetType().Name}: {Dump.PathOf(t)}{(t.gameObject.activeInHierarchy ? "" : " (off)")}" : unity.name;
                case UnityEngine.Events.UnityEventBase unityEvent:
                    return Enumerable.Range(0, unityEvent.GetPersistentEventCount()).Select(i =>
                    {
                        UnityEngine.Object callTarget = unityEvent.GetPersistentTarget(i);
                        string where = callTarget is Component cc ? Dump.PathOf(cc.transform) : callTarget is GameObject gg ? Dump.PathOf(gg.transform) : callTarget?.name;
                        return $"{callTarget?.GetType().Name} {where} . {unityEvent.GetPersistentMethodName(i)}";
                    }).ToArray();
                case string text:
                    return text;
                case System.Collections.IEnumerable list when !(value is string):
                    return list.Cast<object>().Take(40).Select(v => Value(v, depth + 1)).ToArray();
                default:
                    Type type = value.GetType();
                    if (depth < 2 && !type.IsPrimitive && !type.IsEnum && type.IsSerializable && type.Namespace == null)
                    {
                        return Fields(value, depth + 1);
                    }
                    return value.ToString();
            }
        }

        private static bool[] ParryFlashes()
        {
            PlayerOverlay overlay = SplitSession.Current?.Overlay;
            return Enumerable.Range(0, 2).Select(slot => overlay?.Piece(slot, "ParryFlash") is GameObject flash && flash.activeSelf).ToArray();
        }

        private static PlayerRig Rig(string player)
        {
            SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
            return session.Rigs[int.Parse(player) - 1];
        }

        private static IEnumerable<GameSettingsMenu> Menus()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                foreach (GameObject root in SceneManager.GetSceneAt(i).GetRootGameObjects())
                {
                    foreach (GameSettingsMenu menu in root.GetComponentsInChildren<GameSettingsMenu>(true))
                    {
                        yield return menu;
                    }
                }
            }
        }

        private static SettingsItemBuilder Item(string key)
        {
            foreach (GameSettingsMenu menu in Menus())
            {
                foreach (SettingsItemBuilder item in menu.GetComponentsInChildren<SettingsItemBuilder>(true))
                {
                    if (item.asset != null && item.asset.preferenceKey.key == key && (menu.gameObject.activeInHierarchy || !Menus().Any(m => m.gameObject.activeInHierarchy)))
                    {
                        return item;
                    }
                }
            }
            throw new InvalidOperationException("no item " + key + " (open the tab first: optionsopen)");
        }

        private static object Control(SettingsItemBuilder item)
        {
            TMP_Dropdown dropdown = item.GetComponentInChildren<TMP_Dropdown>(true);
            Slider slider = item.GetComponentInChildren<Slider>(true);
            SliderValueToText shown = item.GetComponentInChildren<SliderValueToText>(true);
            SettingsRestoreDefaultButton reset = item.GetComponentInChildren<SettingsRestoreDefaultButton>(true);
            return new
            {
                key = item.asset.preferenceKey.key,
                label = item.GetComponentInChildren<TMP_Text>(true)?.text,
                choice = dropdown != null ? dropdown.options[dropdown.value].text : null,
                slider = slider != null ? slider.value : (float?)null,
                shown = shown != null ? shown.GetComponent<TMP_Text>()?.text : null,
                resetShown = reset != null && reset.buttonContainer != null && reset.buttonContainer.activeSelf,
            };
        }

        private static object Describe(GameSettingsMenu menu)
        {
            Transform rail = menu.transform.Find("Navigation Rail");
            Transform page = menu.transform.Find("Pages/Splitscreen");
            return new
            {
                path = Dump.PathOf(menu.transform),
                open = menu.gameObject.activeInHierarchy,
                rail = rail != null ? rail.Cast<Transform>().Select(t => t.name).ToArray() : null,
                button = rail?.Find("Splitscreen")?.GetComponentInChildren<TMP_Text>(true)?.text,
                // Controller links: the tab's up and down, and its neighbours' links back to it.
                links = rail == null ? null : rail.GetComponentsInChildren<Selectable>(true).Select(b => $"{b.name}: up {b.navigation.selectOnUp?.name}, down {b.navigation.selectOnDown?.name}").ToArray(),
                pages = menu.transform.Find("Pages")?.Cast<Transform>().Where(t => t.gameObject.activeSelf).Select(t => t.name).ToArray(),
                tabShown = page != null && page.gameObject.activeInHierarchy,
                title = page?.GetComponentsInChildren<TMP_Text>(true).Select(t => t.text).FirstOrDefault(),
                items = page != null ? page.GetComponentsInChildren<SettingsItemBuilder>(true).Select(Control).ToArray() : null,
            };
        }
    }
}
