using TMPro;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// With a keyboard and mouse for each player, asks whose is whose: on each player's half in turn, "PLAYER 1:
    /// PRESS ANY KEY ON YOUR KEYBOARD, CLICK YOUR MOUSE". Shown until both players have theirs, and again if one is
    /// unplugged (<see cref="SplitKeyboards"/>).
    /// </summary>
    internal static class KeyboardSetupHud
    {
        private const string Ready = "<color=#7CFC7C>";

        private static readonly TextMeshProUGUI[] Texts = new TextMeshProUGUI[2];

        public static void Begin(SplitSession session)
        {
            if (session.Overlay == null)
            {
                Plugin.Log.LogWarning("No player overlays; the keyboard and mouse prompts won't show");
                return;
            }
            TMP_FontAsset font = ReviveHud.FindFont(session.Overlay.Shared);
            for (int slot = 0; slot < Texts.Length; slot++)
            {
                RectTransform half = session.Overlay.Half(slot);
                if (half != null)
                {
                    Texts[slot] = ReviveHud.MakeText(half, "Splitscreen Keyboard Setup", font, new Vector2(0.5f, 0.7f), 34f, Color.white);
                    Texts[slot].gameObject.SetActive(false);
                }
            }
        }

        public static void End()
        {
            for (int slot = 0; slot < Texts.Length; slot++)
            {
                if (Texts[slot] != null)
                {
                    Object.Destroy(Texts[slot].gameObject);
                }
                Texts[slot] = null;
            }
        }

        /// <summary>Every frame: shows, updates and hides the prompts.</summary>
        public static void Tick()
        {
            int turn = SplitKeyboards.Turn;
            for (int slot = 0; slot < Texts.Length; slot++)
            {
                TextMeshProUGUI text = Texts[slot];
                if (text == null)
                {
                    continue;
                }
                string wanted = turn < 0 ? null : TextFor(slot, turn);
                if (text.gameObject.activeSelf != (wanted != null))
                {
                    text.gameObject.SetActive(wanted != null);
                }
                if (wanted != null && text.text != wanted)
                {
                    text.text = wanted;
                }
            }
        }

        private static string TextFor(int slot, int turn)
        {
            if (slot == turn)
            {
                string keyboard = SplitKeyboards.NeedsKeyboard(slot) ? "PRESS ANY KEY ON YOUR KEYBOARD" : Ready + "KEYBOARD READY</color>";
                string mouse = SplitKeyboards.NeedsMouse(slot) ? "CLICK YOUR MOUSE" : Ready + "MOUSE READY</color>";
                return $"<size=150%>PLAYER {slot + 1}</size>\n{keyboard}\n{mouse}";
            }
            bool waiting = SplitKeyboards.NeedsKeyboard(slot) || SplitKeyboards.NeedsMouse(slot);
            return waiting ? $"<size=150%>PLAYER {slot + 1}</size>\nYOU'RE NEXT" : null;
        }

        /// <summary>For the test bridge: what each half says (null: nothing).</summary>
        public static string[] Describe()
        {
            return new[] { Shown(0), Shown(1) };
        }

        private static string Shown(int slot)
        {
            return Texts[slot] != null && Texts[slot].gameObject.activeInHierarchy ? Texts[slot].text : null;
        }
    }
}
