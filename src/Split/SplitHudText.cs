using System;
using TMPro;
using UnityEngine.InputSystem;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Level messages that name a control ("PRESS SHIFT TO DASH") show each player their own key or button. The game
    /// writes the message once, with the keys of the player who walked into it, on the one shared message box
    /// (<c>HudMessageReceiver</c>), and each half shows a copy (<see cref="SharedHudMirror"/>). When such a message
    /// starts, each player's version is worked out with their own controls; while the box types the message out, each
    /// half's copy shows as much of its own version.
    /// </summary>
    internal static class SplitHudText
    {
        // The versions worked out for the message about to be shown, and for the one showing now.
        private static string[] prepared;
        private static string preparedFor;
        private static string[] shown;
        private static string shownFor;
        private static TMP_Text box;

        /// <summary>Messages that showed a different control on each half, for the test bridge.</summary>
        public static int PerPlayerMessages { get; private set; }

        public static void End()
        {
            prepared = shown = null;
            preparedFor = shownFor = null;
            box = null;
            PerPlayerMessages = 0;
        }

        /// <summary>
        /// A level message is about to be sent with one control in it (<paramref name="action"/>, between
        /// <paramref name="before"/> and <paramref name="after"/>), or several (<paramref name="actions"/> filling a
        /// format's {0}, {1}...). Works out each player's version, as the message box will put it together.
        /// </summary>
        public static void Prepare(string before, InputActionReference action, string after, string format, InputActionReference[] actions)
        {
            prepared = null;
            if (!PlayerContext.Active)
            {
                return;
            }
            string[] versions = new string[2];
            for (int slot = 0; slot < 2; slot++)
            {
                int previous = PlayerContext.Enter(slot);
                try
                {
                    if (actions != null)
                    {
                        string[] bindings = new string[actions.Length];
                        for (int i = 0; i < actions.Length; i++)
                        {
                            bindings[i] = Binding(actions[i]);
                        }
                        versions[slot] = string.Format(format, bindings);
                    }
                    else
                    {
                        versions[slot] = string.Format(before + "{0}" + after, Binding(action));
                    }
                }
                catch (FormatException)
                {
                    return;
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
                versions[slot] = versions[slot].Replace('$', '\n');
            }
            if (versions[0] != versions[1])
            {
                prepared = versions;
                preparedFor = versions[PlayerContext.Current];
            }
        }

        /// <summary>
        /// The game's two messages that name a key in their own text rather than through a level message: the shop's
        /// "cycle through equipped variations with 'E'" (a key name looked up by the message box) and the level
        /// stats tip "Hold TAB to see current stats" (TAB written into the text). Each player gets their own key or
        /// button. Returns the text the message box itself should show (the current player's), or null to leave
        /// the message as it is.
        /// </summary>
        public static string PrepareFixedKeys(string message, string input, string message2)
        {
            const string StatsKey = "<color=orange>TAB</color>";
            bool variation = input == "ChangeVariation";
            bool stats = string.IsNullOrEmpty(input) && message != null && message.StartsWith("Hold " + StatsKey, StringComparison.Ordinal);
            if (!PlayerContext.Active || !(variation || stats))
            {
                return null;
            }
            string[] versions = new string[2];
            for (int slot = 0; slot < 2; slot++)
            {
                int previous = PlayerContext.Enter(slot);
                try
                {
                    PlayerInput source = MonoSingleton<InputManager>.Instance?.InputSource;
                    InputAction action = variation ? source?.NextVariation?.Action : source?.Stats?.Action;
                    if (action == null)
                    {
                        return null;
                    }
                    string key = MonoSingleton<InputManager>.Instance.GetBindingString(action.id);
                    key = string.IsNullOrEmpty(key) ? "NO BINDING" : key;
                    string text = variation ? message + key + message2 : message.Replace(StatsKey, "<color=orange>" + key + "</color>");
                    versions[slot] = text.Replace('$', '\n');
                }
                finally
                {
                    PlayerContext.Exit(previous);
                }
            }
            if (versions[0] != versions[1])
            {
                prepared = versions;
                preparedFor = versions[PlayerContext.Current];
            }
            return versions[PlayerContext.Current];
        }

        private static string Binding(InputActionReference action)
        {
            string text = action != null && action.action != null ? MonoSingleton<InputManager>.Instance.GetBindingString(action.action.id) : null;
            return string.IsNullOrEmpty(text) ? "NO BINDING" : text;
        }

        /// <summary>Whether a text is the message box's (its copies may show each player's version).</summary>
        public static bool IsMessageBox(TMP_Text text)
        {
            return box != null && text == box;
        }

        /// <summary>The message box put its message together: if it's the one prepared, its copies show each player's version.</summary>
        public static void Showing(TMP_Text messageBox, string fullMessage)
        {
            box = messageBox;
            if (prepared != null && fullMessage != null && Array.IndexOf(prepared, fullMessage) >= 0)
            {
                shown = prepared;
                shownFor = fullMessage;
                PerPlayerMessages++;
            }
            else
            {
                shown = null;
                shownFor = null;
            }
            prepared = null;
            preparedFor = null;
        }

        /// <summary>
        /// What a half's copy of the message box shows, given what the box shows now (all or part of the message,
        /// typed out letter by letter, maybe with a cursor block at the end).
        /// </summary>
        public static string ForHalf(int slot, string boxText)
        {
            if (shown == null || boxText == null)
            {
                return boxText;
            }
            string target = shown[slot];
            if (boxText == shownFor)
            {
                return target;
            }
            bool cursor = boxText.EndsWith("█");
            string typed = cursor ? boxText.Substring(0, boxText.Length - 1) : boxText;
            if (!shownFor.StartsWith(typed, StringComparison.Ordinal))
            {
                return boxText;
            }
            // Up to where the two versions differ, they're the same text; after it, the rest lines up from the end.
            int same = 0;
            while (same < shownFor.Length && same < target.Length && shownFor[same] == target[same])
            {
                same++;
            }
            int count = typed.Length <= same ? typed.Length : Math.Max(same, Math.Min(target.Length, typed.Length + target.Length - shownFor.Length));
            string part = target.Substring(0, count);
            return cursor && count < target.Length ? part + "█" : part;
        }
    }
}
