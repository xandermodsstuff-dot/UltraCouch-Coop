using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Adds a "V1 Color" page to every shop terminal in a split-screen level, next to the game's own pages: a
    /// button in the terminal's menu, and a window made from a copy of a weapon's colour window (presets, or three
    /// custom colours with red, green, blue and metal sliders, and a spinning preview), showing V1 instead. It sets
    /// the colours of whoever is using the terminal (<see cref="V1ColorPage"/>). The weapon's own colour scripts are
    /// taken out of the copy, so nothing in it touches the weapons' colours or the game's prefs.
    /// </summary>
    internal static class V1ColorTerminal
    {
        public const string PageName = "Splitscreen V1 Color";
        private const string ButtonName = "Splitscreen V1 ColorButton";

        /// <summary>The terminal's own pages: our page closes when one of them opens, and they close when ours opens.</summary>
        private static readonly string[] OtherPages = { "Weapons", "Enemies", "The Cyber Grind", "Return from Cyber Grind", "Sandbox", "Tip of the Day" };

        /// <summary>Split-screen started: every terminal in the level gets the page (switched-off copies of rooms too).</summary>
        public static void Begin()
        {
            foreach (ShopZone zone in Resources.FindObjectsOfTypeAll<ShopZone>())
            {
                if (zone.gameObject.scene.IsValid())
                {
                    AddTo(zone);
                }
            }
        }

        /// <summary>Adds the page to one terminal, unless it has it already or isn't a normal shop.</summary>
        public static void AddTo(ShopZone zone)
        {
            Canvas canvas = zone != null ? zone.GetComponentInChildren<Canvas>(true) : null;
            Transform panel = canvas != null ? canvas.transform.Find("Background/Main Panel") : null;
            Transform buttons = panel != null ? panel.Find("Main Menu/Buttons") : null;
            Transform template = panel != null ? panel.Find("Weapons/Revolver Window/Color Screen") : null;
            Transform weaponsButton = buttons != null ? buttons.Find("WeaponsButton") : null;
            if (template == null || weaponsButton == null || panel.Find(PageName) != null)
            {
                return;
            }
            // Built as player 1 with no actor, so nothing in it is tagged as a player's (a terminal turning on runs
            // as the player who walked in).
            int saved = PlayerContext.Save();
            PlayerContext.Enter(PlayerContext.P1);
            PlayerContext.Actor = PlayerContext.ActorKind.None;
            try
            {
                GameObject page = BuildPage(panel, template);
                AddButton(panel, buttons, weaponsButton, page);
                Plugin.Log.LogInfo($"V1 colours: page added to the terminal {Dump.PathOf(zone.transform)}");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError($"V1 colours: couldn't add the page to {Dump.PathOf(zone.transform)}: {e}");
            }
            finally
            {
                PlayerContext.Restore(saved);
            }
        }

        private static GameObject BuildPage(Transform panel, Transform template)
        {
            // The template is switched off, so nothing in the copy wakes up while it's taken apart.
            GameObject page = Object.Instantiate(template.gameObject, panel, true);
            page.name = PageName;
            page.SetActive(false);
            page.transform.SetAsLastSibling();
            Transform window = page.transform.Find("Main Window");
            foreach (MonoBehaviour script in page.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (script is GunColorTypeGetter || script is GunColorSetter || script is GunColorLock || script is GunColorGetter)
                {
                    Object.DestroyImmediate(script);
                }
            }
            Transform preview = window.Find("Preview Window");
            Transform model = preview.Find("Weapon Model");
            Vector3 modelPlace = model != null ? model.localPosition : Vector3.zero;
            if (model != null)
            {
                Object.DestroyImmediate(model.gameObject);
            }
            Transform alternate = preview.Find("AlternateButton");
            if (alternate != null)
            {
                Object.DestroyImmediate(alternate.gameObject);
            }
            Transform locked = window.Find("Window/Custom/Locked");
            if (locked != null)
            {
                Object.DestroyImmediate(locked.gameObject);
            }
            window.Find("Window/Custom/Colors")?.gameObject.SetActive(true);
            // Every slider gets new, empty events (the copy's still name the removed colour scripts).
            foreach (Slider slider in page.GetComponentsInChildren<Slider>(true))
            {
                slider.onValueChanged = new Slider.SliderEvent();
            }
            Transform done = window.Find("Window/Done");
            Transform tip = panel.Find("Tip of the Day");
            if (done != null && done.GetComponent<ShopButton>() is ShopButton doneButton)
            {
                doneButton.toDeactivate = new[] { page };
                doneButton.toActivate = tip != null ? new[] { tip.gameObject } : new GameObject[0];
            }
            V1ColorPage component = page.AddComponent<V1ColorPage>();
            component.ModelPlace = modelPlace;
            return page;
        }

        private static void AddButton(Transform panel, Transform buttons, Transform weaponsButton, GameObject page)
        {
            Transform sandbox = buttons.Find("SandboxButton");
            GameObject button = Object.Instantiate((sandbox != null ? sandbox : weaponsButton).gameObject, buttons, false);
            button.name = ButtonName;
            button.transform.SetAsLastSibling();
            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = "V1 Color";
            }
            List<GameObject> others = new List<GameObject>();
            foreach (string name in OtherPages)
            {
                Transform other = panel.Find(name);
                if (other != null)
                {
                    others.Add(other.gameObject);
                }
            }
            ShopButton shopButton = button.GetComponent<ShopButton>();
            shopButton.toActivate = new[] { page };
            shopButton.toDeactivate = others.ToArray();
            shopButton.variationInfo = null;
            // The terminal's other menu buttons close the page, as they close each other's.
            foreach (ShopButton other in buttons.GetComponentsInChildren<ShopButton>(true))
            {
                if (other != shopButton)
                {
                    List<GameObject> closes = new List<GameObject>(other.toDeactivate ?? new GameObject[0]) { page };
                    other.toDeactivate = closes.ToArray();
                }
            }
        }
    }
}
