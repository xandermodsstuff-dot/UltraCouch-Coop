using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The revive meter (PLAN.md 3.10), on both halves while a player is down: "DOWN" and "WAITING FOR PLAYER 1" on
    /// the downed player's half, "REVIVE PLAYER 2: 120 / 200" with "GET BLOOD" and the seconds left on the living
    /// player's, and a blood bar with a time bar under it on both. Once the time is up, both halves say the downed
    /// player comes back at the next checkpoint. Built on each player's own overlay (<see cref="PlayerOverlay"/>),
    /// in the game's own font.
    /// </summary>
    internal static class ReviveHud
    {
        private sealed class Half
        {
            public GameObject Root;
            public TextMeshProUGUI Down;
            public TextMeshProUGUI Label;
            public GameObject Bars;
            public RectTransform Fill;
            public RectTransform Clock;
        }

        private static readonly Half[] Halves = new Half[2];
        private static SplitSession session;

        public static void Begin(SplitSession current)
        {
            session = current;
            if (current.Overlay == null)
            {
                Plugin.Log.LogWarning("No player overlays; the revive meter won't show");
                return;
            }
            TMP_FontAsset font = FindFont(current.Overlay.Shared);
            for (int slot = 0; slot < 2; slot++)
            {
                Transform half = current.Overlay.Roots[slot]?.transform.Find("Half");
                if (half != null)
                {
                    Halves[slot] = Build((RectTransform)half, font);
                }
            }
            Refresh();
        }

        public static void End()
        {
            for (int slot = 0; slot < 2; slot++)
            {
                if (Halves[slot]?.Root != null)
                {
                    Object.Destroy(Halves[slot].Root);
                }
                Halves[slot] = null;
            }
            session = null;
        }

        /// <summary>Shows, hides and fills the meter for the current down state.</summary>
        public static void Refresh()
        {
            int down = SplitDeath.DownSlot;
            int meter = Mathf.FloorToInt(SplitDeath.Meter);
            int cost = Mathf.RoundToInt(SplitDeath.ReviveCost);
            bool waiting = SplitDeath.WaitingForCheckpoint;
            int seconds = Mathf.CeilToInt(SplitDeath.TimeLeft);
            string left = seconds == 1 ? "1 SECOND LEFT" : $"{seconds} SECONDS LEFT";
            for (int slot = 0; slot < 2; slot++)
            {
                Half half = Halves[slot];
                if (half?.Root == null)
                {
                    continue;
                }
                bool show = session != null && down >= 0;
                half.Root.SetActive(show);
                if (!show)
                {
                    continue;
                }
                bool isDown = slot == down;
                half.Down.gameObject.SetActive(isDown);
                half.Bars.SetActive(!waiting);
                if (waiting && SplitRunner.InCyberGrind)
                {
                    // The Cyber Grind's checkpoint is the next wave.
                    half.Label.text = isDown
                        ? $"BACK AT THE NEXT WAVE\n<size=70%>WHEN PLAYER {2 - down} CLEARS THIS ONE</size>"
                        : $"PLAYER {down + 1} IS DOWN\n<size=70%>THEY COME BACK AT THE NEXT WAVE</size>";
                    continue;
                }
                if (waiting)
                {
                    half.Label.text = isDown
                        ? $"BACK AT THE NEXT CHECKPOINT\n<size=70%>WHEN PLAYER {2 - down} REACHES IT</size>"
                        : $"PLAYER {down + 1} IS DOWN\n<size=70%>THEY COME BACK AT THE NEXT CHECKPOINT</size>";
                    continue;
                }
                half.Label.text = isDown
                    ? $"WAITING FOR PLAYER {2 - down}\n<size=70%>BLOOD {meter} / {cost}: {left}</size>"
                    : $"REVIVE PLAYER {down + 1}: {meter} / {cost}\n<size=70%>GET BLOOD FROM ENEMIES: {left}</size>";
                half.Fill.anchorMax = new Vector2(Mathf.Clamp01(SplitDeath.Meter / SplitDeath.ReviveCost), 1f);
            }
            UpdateClock();
        }

        /// <summary>Every frame while the clock runs: the time bar under the blood bar shrinks.</summary>
        public static void UpdateClock()
        {
            float fraction = Mathf.Clamp01(SplitDeath.TimeLeft / SplitDeath.ReviveWindow);
            foreach (Half half in Halves)
            {
                if (half?.Clock != null)
                {
                    half.Clock.anchorMax = new Vector2(fraction, 1f);
                }
            }
        }

        /// <summary>For the test bridge: what each half shows.</summary>
        public static object Describe()
        {
            return new[] { Describe(0), Describe(1) };
        }

        private static object Describe(int slot)
        {
            Half half = Halves[slot];
            return half?.Root == null ? null : new
            {
                visible = half.Root.activeInHierarchy,
                down = half.Down.gameObject.activeSelf,
                label = half.Label.text,
                bars = half.Bars.activeSelf,
                fill = half.Fill.anchorMax.x,
                clock = half.Clock.anchorMax.x,
            };
        }

        private static Half Build(RectTransform parent, TMP_FontAsset font)
        {
            Half half = new Half();
            half.Root = new GameObject("Splitscreen Revive", typeof(RectTransform));
            half.Root.layer = parent.gameObject.layer;
            RectTransform root = (RectTransform)half.Root.transform;
            root.SetParent(parent, false);
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = Vector2.zero;
            root.offsetMax = Vector2.zero;

            // Near the top of the half, clear of the crosshair and the game's HUD panels.
            half.Down = MakeText(root, "Down", font, new Vector2(0.5f, 0.64f), 110f, new Color(0.9f, 0.1f, 0.1f));
            half.Down.text = "DOWN";
            half.Label = MakeText(root, "Label", font, new Vector2(0.5f, 0.85f), 32f, Color.white);

            RectTransform bars = new GameObject("Bars", typeof(RectTransform)).GetComponent<RectTransform>();
            bars.gameObject.layer = root.gameObject.layer;
            bars.SetParent(root, false);
            bars.anchorMin = Vector2.zero;
            bars.anchorMax = Vector2.one;
            bars.offsetMin = Vector2.zero;
            bars.offsetMax = Vector2.zero;
            half.Bars = bars.gameObject;
            RectTransform bar = MakeImage(bars, "Bar", new Color(0f, 0f, 0f, 0.65f));
            bar.anchorMin = bar.anchorMax = new Vector2(0.5f, 0.785f);
            bar.sizeDelta = new Vector2(500f, 18f);
            half.Fill = MakeImage(bar, "Blood", new Color(0.85f, 0.05f, 0.05f, 0.95f));
            half.Fill.anchorMin = Vector2.zero;
            half.Fill.anchorMax = new Vector2(0f, 1f);
            half.Fill.offsetMin = new Vector2(3f, 3f);
            half.Fill.offsetMax = new Vector2(-3f, -3f);
            // The time left, a thin white bar just under the blood bar.
            RectTransform clock = MakeImage(bars, "Time", new Color(0f, 0f, 0f, 0.65f));
            clock.anchorMin = clock.anchorMax = new Vector2(0.5f, 0.785f);
            clock.anchoredPosition = new Vector2(0f, -17f);
            clock.sizeDelta = new Vector2(500f, 8f);
            half.Clock = MakeImage(clock, "Left", new Color(1f, 1f, 1f, 0.9f));
            half.Clock.anchorMin = Vector2.zero;
            half.Clock.anchorMax = Vector2.one;
            half.Clock.offsetMin = new Vector2(2f, 2f);
            half.Clock.offsetMax = new Vector2(-2f, -2f);
            half.Root.SetActive(false);
            return half;
        }

        private static TextMeshProUGUI MakeText(RectTransform parent, string name, TMP_FontAsset font, Vector2 anchor, float size, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = anchor;
            rt.sizeDelta = new Vector2(1100f, 200f);
            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            if (font != null)
            {
                text.font = font;
            }
            text.fontSize = size;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            text.enableWordWrapping = false;
            text.outlineWidth = 0.15f;
            text.outlineColor = new Color32(0, 0, 0, 255);
            return text;
        }

        private static RectTransform MakeImage(RectTransform parent, string name, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            Image image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return rt;
        }

        /// <summary>The game's HUD font, from a text on its overlay (the pause menu's title).</summary>
        public static TMP_FontAsset FindFont(Canvas shared)
        {
            if (shared != null)
            {
                Transform title = shared.transform.Find("PauseMenu/Text");
                TMP_Text text = title != null ? title.GetComponent<TMP_Text>() : null;
                if (text == null)
                {
                    text = shared.GetComponentInChildren<TMP_Text>(true);
                }
                if (text != null && text.font != null)
                {
                    return text.font;
                }
            }
            return TMP_Settings.defaultFontAsset;
        }
    }
}
