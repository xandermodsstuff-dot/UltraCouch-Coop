using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using GameSettingsMenu = global::SettingsMenu.Components.SettingsMenu;
using SettingsButtonEvent = global::SettingsMenu.Components.SettingsButtonEvent;
using SettingsCategory = global::SettingsMenu.Models.SettingsCategory;
using SettingsDropdownType = global::SettingsMenu.Models.SettingsDropdownType;
using SettingsGroupInterrupt = global::SettingsMenu.Components.SettingsGroupInterrupt;
using SettingsItem = global::SettingsMenu.Models.SettingsItem;
using SettingsItemType = global::SettingsMenu.Models.SettingsItemType;
using SettingsLogicBase = global::SettingsMenu.Components.SettingsLogicBase;
using SettingsPage = global::SettingsMenu.Models.SettingsPage;
using SettingsPageBuilder = global::SettingsMenu.Components.SettingsPageBuilder;
using SliderConfig = global::SettingsMenu.Models.SliderConfig;
using SettingValueType = global::SettingsMenu.Models.ValueType;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// A SPLITSCREEN tab in the game's settings menu (main menu and pause menu) with the options both players share
    /// (<see cref="SplitOptions"/>): screen split, who has the keyboard, enemy and boss health, blood to revive, PvP and
    /// coins at players. It's built from the game's
    /// own settings system: a page described the way the game describes its pages, in a copy of the Assist tab's
    /// frame (scroll area, look, controller handling), and a copy of its button on the left. Added when a scene
    /// loads, before the menu is first opened.
    /// </summary>
    internal static class SplitOptionsTab
    {
        private const string TabName = "Splitscreen";

        private static readonly AccessTools.FieldRef<GameSettingsMenu, Transform> Rail = AccessTools.FieldRefAccess<GameSettingsMenu, Transform>("navigationRail");
        private static readonly AccessTools.FieldRef<GameSettingsMenu, Transform> Pages = AccessTools.FieldRefAccess<GameSettingsMenu, Transform>("pageContainer");
        private static readonly AccessTools.FieldRef<GameSettingsMenu, bool> Initialized = AccessTools.FieldRefAccess<GameSettingsMenu, bool>("initialized");
        private static readonly AccessTools.FieldRef<GameSettingsMenu, GameObject[]> PageObjects = AccessTools.FieldRefAccess<GameSettingsMenu, GameObject[]>("pageGameObjects");
        private static readonly AccessTools.FieldRef<SettingsPageBuilder, SettingsPage> BuilderPage = AccessTools.FieldRefAccess<SettingsPageBuilder, SettingsPage>("page");
        private static readonly AccessTools.FieldRef<ButtonHighlightParent, Image[]> HighlightButtons = AccessTools.FieldRefAccess<ButtonHighlightParent, Image[]>("buttons");

        private static SettingsPage page;

        /// <summary>The page, described once per game run (the game keeps such descriptions as assets).</summary>
        private static SettingsPage Page
        {
            get
            {
                if (page == null)
                {
                    page = Describe();
                }
                return page;
            }
        }

        /// <summary>Adds the tab to every settings menu in a scene that just loaded.</summary>
        public static void AddTo(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (GameSettingsMenu menu in root.GetComponentsInChildren<GameSettingsMenu>(true))
                {
                    try
                    {
                        AddTo(menu);
                    }
                    catch (Exception e)
                    {
                        Plugin.Log.LogWarning($"Options: couldn't add the SPLITSCREEN tab to {Dump.PathOf(menu.transform)}: {e}");
                    }
                }
            }
        }

        /// <summary>
        /// Adds the tab to one settings menu, if it hasn't got it yet. Also called just before a menu first opens,
        /// for menus that are made later (the platformer sections' own).
        /// </summary>
        public static void AddTo(GameSettingsMenu menu)
        {
            Transform rail = Rail(menu);
            Transform pages = Pages(menu);
            if (rail == null || pages == null || pages.Find(TabName) != null)
            {
                return;
            }
            Button sourceButton = rail.Find("Assist")?.GetComponent<Button>();
            Transform sourcePage = pages.Find("Assist");
            if (sourceButton == null || sourcePage == null || sourcePage.GetComponent<SettingsPageBuilder>() == null || sourcePage.Find("Scroll Rect/Contents") == null)
            {
                Plugin.Log.LogWarning($"Options: {Dump.PathOf(menu.transform)} has no Assist tab to copy; no SPLITSCREEN tab there");
                return;
            }

            GameObject pageObject = CopyPage(sourcePage.gameObject, pages);
            Button button = CopyButton(sourceButton, rail);
            Image buttonImage = button.GetComponent<Image>();
            ButtonHighlightParent highlight = rail.GetComponent<ButtonHighlightParent>();
            // The game's tab buttons show their page and mark themselves as the chosen tab.
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() =>
            {
                menu.SetActivePage(pageObject);
                // Before its first frame the highlighter hasn't listed its buttons yet (it marks one itself then).
                if (highlight != null && buttonImage != null && HighlightButtons(highlight) != null)
                {
                    highlight.ChangeButton(buttonImage);
                }
            });

            Link(button, sourceButton, sourcePage);
            SettingsPageBuilder builder = pageObject.GetComponent<SettingsPageBuilder>();
            builder.navigationButtonSelectable = button;
            // "Back" on a controller goes from the page to its tab button.
            Component back = pageObject.GetComponent("BackSelectEvent");
            System.Reflection.FieldInfo onBack = back != null ? AccessTools.Field(back.GetType(), "m_OnBack") : null;
            if (onBack != null)
            {
                UnityEvent toButton = new UnityEvent();
                toButton.AddListener(() => GameSettingsMenu.SetSelected(button));
                onBack.SetValue(back, toButton);
            }
            // A menu that was already opened has its list of pages; later ones find the new page themselves.
            if (Initialized(menu) && PageObjects(menu) != null)
            {
                PageObjects(menu) = PageObjects(menu).Concat(new[] { pageObject }).ToArray();
            }
            Plugin.Log.LogInfo($"Options: SPLITSCREEN tab added to {Dump.PathOf(menu.transform)} (Assist button: {DescribeClicks(sourceButton)}; navigation {sourceButton.navigation.mode})");
        }

        /// <summary>
        /// A copy of the Assist page's frame (copied while switched off, so the game doesn't build the Assist
        /// settings into it), with the game's page builder pointed at our page.
        /// </summary>
        private static GameObject CopyPage(GameObject source, Transform pages)
        {
            GameObject holder = new GameObject("Splitscreen tab (building)");
            holder.SetActive(false);
            try
            {
                GameObject copy = UnityEngine.Object.Instantiate(source, holder.transform);
                copy.name = TabName;
                copy.SetActive(false);
                // Only the scroll area: the Assist page's own extras (the major-assists warning) stay behind.
                foreach (Transform child in copy.transform.Cast<Transform>().ToArray())
                {
                    if (child.name != "Scroll Rect" && child.name != "Scrollbar")
                    {
                        UnityEngine.Object.DestroyImmediate(child.gameObject);
                    }
                }
                foreach (Transform row in copy.transform.Find("Scroll Rect/Contents").Cast<Transform>().ToArray())
                {
                    UnityEngine.Object.DestroyImmediate(row.gameObject);
                }
                foreach (SettingsLogicBase logic in copy.GetComponents<SettingsLogicBase>())
                {
                    UnityEngine.Object.DestroyImmediate(logic);
                }
                SettingsPageBuilder builder = copy.GetComponent<SettingsPageBuilder>();
                BuilderPage(builder) = Page;
                UnityEvent ask = new UnityEvent();
                ask.AddListener(SplitKeyboards.Forget);
                builder.buttonEvents = new List<SettingsButtonEvent> { new SettingsButtonEvent { buttonItem = AskAgain, onClickEvent = ask } };
                builder.groupInterrupts = new List<SettingsGroupInterrupt>();
                builder.customTopSelectables = new Selectable[0];
                builder.customBottomSelectables = new Selectable[0];
                copy.transform.SetParent(pages, false);
                copy.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
                return copy;
            }
            finally
            {
                UnityEngine.Object.Destroy(holder);
            }
        }

        /// <summary>A copy of the Assist tab's button, at the end of the first group of tabs (after SAVES).</summary>
        private static Button CopyButton(Button source, Transform rail)
        {
            GameObject copy = UnityEngine.Object.Instantiate(source.gameObject, rail);
            copy.name = TabName;
            Transform saves = rail.Find("Saves");
            copy.transform.SetSiblingIndex((saves != null ? saves : source.transform).GetSiblingIndex() + 1);
            TMP_Text label = copy.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = "SPLITSCREEN";
            }
            return copy.GetComponent<Button>();
        }

        /// <summary>
        /// The tab buttons are linked to each other by hand (up/down on a controller), so the new one is linked in
        /// below the button above it. Its sideways links are the copied button's, unless they lead into the Assist
        /// page.
        /// </summary>
        private static void Link(Button button, Button source, Transform sourcePage)
        {
            Navigation navigation = source.navigation;
            if (navigation.mode != Navigation.Mode.Explicit)
            {
                return;
            }
            Selectable above = null;
            for (int i = button.transform.GetSiblingIndex() - 1; i >= 0 && above == null; i--)
            {
                Selectable candidate = button.transform.parent.GetChild(i).GetComponent<Selectable>();
                if (candidate != null && candidate.gameObject.activeSelf)
                {
                    above = candidate;
                }
            }
            if (above == null)
            {
                return;
            }
            Navigation aboveNavigation = above.navigation;
            Selectable below = aboveNavigation.selectOnDown;
            navigation.selectOnUp = above;
            navigation.selectOnDown = below;
            if (navigation.selectOnLeft != null && sourcePage != null && navigation.selectOnLeft.transform.IsChildOf(sourcePage))
            {
                navigation.selectOnLeft = null;
            }
            if (navigation.selectOnRight != null && sourcePage != null && navigation.selectOnRight.transform.IsChildOf(sourcePage))
            {
                navigation.selectOnRight = null;
            }
            button.navigation = navigation;
            aboveNavigation.selectOnDown = button;
            above.navigation = aboveNavigation;
            if (below != null && below.navigation.selectOnUp == above)
            {
                Navigation belowNavigation = below.navigation;
                belowNavigation.selectOnUp = button;
                below.navigation = belowNavigation;
            }
        }

        /// <summary>What the copied button did, for the log (so a game update that changes it shows up there).</summary>
        private static string DescribeClicks(Button button)
        {
            int count = button.onClick.GetPersistentEventCount();
            return count == 0 ? "no clicks" : string.Join(", ", Enumerable.Range(0, count)
                .Select(i => $"{button.onClick.GetPersistentTarget(i)?.GetType().Name}.{button.onClick.GetPersistentMethodName(i)}"));
        }

        /// <summary>For two keyboards: asks both players again which keyboard and mouse are theirs.</summary>
        private static SettingsItem AskAgain
        {
            get
            {
                if (askAgain == null)
                {
                    askAgain = Item("", "Whose keyboard", SettingsItemType.Button);
                    askAgain.buttonLabel = "ASK AGAIN";
                    askAgain.noResetButton = true;
                }
                return askAgain;
            }
        }

        private static SettingsItem askAgain;

        /// <summary>The page, described the way the game describes its own settings pages.</summary>
        private static SettingsPage Describe()
        {
            SettingsCategory category = ScriptableObject.CreateInstance<SettingsCategory>();
            category.hideFlags = HideFlags.DontUnloadUnusedAsset;
            category.title = "Splitscreen options";
            category.titleDecorator = "--";
            category.description = "BOTH PLAYERS SHARE THESE";
            category.items = new List<SettingsItem>
            {
                Dropdown(SplitOptions.LayoutKey, "Screen split", "SIDE BY SIDE", "TOP AND BOTTOM"),
                // The other player has the controller; "both" needs two keyboards and two mice.
                Dropdown(SplitOptions.ControlsKey, "Keyboard and mouse", "PLAYER 1", "PLAYER 2", "BOTH PLAYERS"),
                AskAgain,
                Dropdown(SplitOptions.EnemyHealthKey, "Enemy and boss health", "NORMAL", "DOUBLE"),
                BloodSlider(),
                Dropdown(SplitOptions.PvpKey, "PvP", "OFF", "ON"),
                // Only while PvP is on. (A side note would take the reset button's place and doesn't fit.)
                Dropdown(SplitOptions.PvpCoinsKey, "Coins target players", "OFF", "ON"),
            };
            SettingsPage described = ScriptableObject.CreateInstance<SettingsPage>();
            described.hideFlags = HideFlags.DontUnloadUnusedAsset;
            described.categories = new[] { category };
            return described;
        }

        private static SettingsItem Dropdown(string key, string label, params string[] choices)
        {
            SettingsItem item = Item(key, label, SettingsItemType.Dropdown);
            item.dropdownType = SettingsDropdownType.List;
            item.dropdownList = choices;
            item.valueType = SettingValueType.Int;
            return item;
        }

        /// <summary>
        /// The slider moves in steps of 25 blood: it holds 1..20 and shows 25 times that, and the page saves the
        /// slider value divided by 1/25 (the blood amount).
        /// </summary>
        private static SettingsItem BloodSlider()
        {
            SettingsItem item = Item(SplitOptions.ReviveBloodKey, "Blood to revive", SettingsItemType.Slider);
            item.valueType = SettingValueType.Float;
            item.valueDisplayMultiplayer = 1f / SplitOptions.BloodStep;
            item.sliderConfig = new SliderConfig
            {
                minValue = SplitOptions.MinBlood / SplitOptions.BloodStep,
                maxValue = SplitOptions.MaxBlood / SplitOptions.BloodStep,
                wholeNumbers = true,
                textConfig = new SliderValueToTextConfig
                {
                    decimalType = DecimalType.NoDecimals,
                    multiplier = SplitOptions.BloodStep,
                    // The game shows these instead of the number when set; empty means "show the number".
                    suffix = "",
                    ifMax = "",
                    ifMin = "",
                },
            };
            return item;
        }

        private static SettingsItem Item(string key, string label, SettingsItemType type)
        {
            SettingsItem item = ScriptableObject.CreateInstance<SettingsItem>();
            item.hideFlags = HideFlags.DontUnloadUnusedAsset;
            item.label = label;
            item.itemType = type;
            item.preferenceKey = new global::SettingsMenu.Models.PreferenceKey { key = key, isLocal = false };
            item.sideNote = "";
            return item;
        }
    }
}
