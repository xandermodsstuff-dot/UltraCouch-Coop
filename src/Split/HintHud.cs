using TMPro;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// A short line of help at the top of a player's half, for things only split-screen has: "waiting for player 2
    /// before the fight starts", "player 1 is waiting in a combat room", "regrouping...". Each player has one line;
    /// whoever sets it last each frame wins, so callers set it every frame they want it shown.
    /// </summary>
    internal static class HintHud
    {
        private static readonly TextMeshProUGUI[] Lines = new TextMeshProUGUI[2];
        private static readonly string[] Wanted = new string[2];
        private static readonly int[] WantedPriority = new int[2];

        public static void Begin(SplitSession session)
        {
            if (session.Overlay == null)
            {
                return;
            }
            TMP_FontAsset font = ReviveHud.FindFont(session.Overlay.Shared);
            for (int slot = 0; slot < 2; slot++)
            {
                RectTransform half = session.Overlay.Half(slot);
                if (half == null)
                {
                    continue;
                }
                GameObject go = new GameObject("Splitscreen Hint", typeof(RectTransform));
                go.layer = half.gameObject.layer;
                RectTransform rt = (RectTransform)go.transform;
                rt.SetParent(half, false);
                // Near the top of the half, above the revive meter and clear of the crosshair.
                rt.anchorMin = new Vector2(0f, 0.9f);
                rt.anchorMax = new Vector2(1f, 0.98f);
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
                TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
                if (font != null)
                {
                    text.font = font;
                }
                text.fontSize = 26f;
                text.enableAutoSizing = true;
                text.fontSizeMin = 12f;
                text.fontSizeMax = 26f;
                text.color = new Color(1f, 0.85f, 0.2f);
                text.alignment = TextAlignmentOptions.Center;
                text.raycastTarget = false;
                text.enableWordWrapping = true;
                text.outlineWidth = 0.15f;
                text.outlineColor = new Color32(0, 0, 0, 255);
                text.text = "";
                go.SetActive(false);
                Lines[slot] = text;
            }
        }

        public static void End()
        {
            for (int slot = 0; slot < 2; slot++)
            {
                if (Lines[slot] != null)
                {
                    Object.Destroy(Lines[slot].gameObject);
                }
                Lines[slot] = null;
                Wanted[slot] = null;
                WantedPriority[slot] = 0;
            }
        }

        /// <summary>Asks for a line on a player's half this frame. A higher priority wins over a lower one.</summary>
        public static void Show(int slot, string text, int priority = 0)
        {
            if (slot < 0 || slot > 1 || (Wanted[slot] != null && priority < WantedPriority[slot]))
            {
                return;
            }
            Wanted[slot] = text;
            WantedPriority[slot] = priority;
        }

        /// <summary>End of the frame: shows what was asked for this frame and clears the requests.</summary>
        public static void Apply()
        {
            for (int slot = 0; slot < 2; slot++)
            {
                TextMeshProUGUI line = Lines[slot];
                string text = Wanted[slot];
                Wanted[slot] = null;
                WantedPriority[slot] = 0;
                if (line == null)
                {
                    continue;
                }
                bool show = !string.IsNullOrEmpty(text);
                if (line.gameObject.activeSelf != show)
                {
                    line.gameObject.SetActive(show);
                }
                // The level stats panel sits at the top left: the line moves right of it while it's open.
                float left = SplitLevelStats.Shows(slot) ? 0.38f : 0f;
                if (line.rectTransform.anchorMin.x != left)
                {
                    line.rectTransform.anchorMin = new Vector2(left, line.rectTransform.anchorMin.y);
                }
                if (show && line.text != text)
                {
                    line.text = text;
                }
            }
        }

        /// <summary>For the test bridge: what each half's line says (empty when hidden).</summary>
        public static string[] Describe()
        {
            return new[] { Text(0), Text(1) };
        }

        private static string Text(int slot)
        {
            TextMeshProUGUI line = Lines[slot];
            return line != null && line.gameObject.activeInHierarchy ? line.text : "";
        }
    }
}
