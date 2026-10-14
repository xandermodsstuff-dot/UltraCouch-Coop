using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// A player's own saved values, in BepInEx\config\UltrakillSplitscreen\player&lt;n&gt;.json (never the game's
    /// prefs or registry). Stage 3 keeps player 2's remembered weapon and arm here; stage 5 adds their settings.
    /// A value that was never saved falls back to the game's own value, so player 2 starts out like player 1.
    /// </summary>
    internal sealed class PlayerStore
    {
        private static readonly PlayerStore[] Stores = new PlayerStore[2];

        private readonly string path;
        private readonly Dictionary<string, JToken> values = new Dictionary<string, JToken>();
        private bool dirty;

        public static string Folder => Path.Combine(Paths.ConfigPath, "UltrakillSplitscreen");

        private PlayerStore(int slot)
        {
            this.path = Path.Combine(Folder, $"player{slot + 1}.json");
            if (File.Exists(this.path))
            {
                try
                {
                    foreach (KeyValuePair<string, JToken> pair in JObject.Parse(File.ReadAllText(this.path)))
                    {
                        this.values[pair.Key] = pair.Value;
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError($"Couldn't read {this.path}, starting from the game's values: {e.Message}");
                }
            }
        }

        public static PlayerStore For(int slot)
        {
            return Stores[slot] ?? (Stores[slot] = new PlayerStore(slot));
        }

        public bool TryGet(string key, out JToken value)
        {
            return this.values.TryGetValue(key, out value) && value != null && value.Type != JTokenType.Null;
        }

        public void Set(string key, JToken value)
        {
            if (this.values.TryGetValue(key, out JToken old) && JToken.DeepEquals(old, value))
            {
                return;
            }
            this.values[key] = value;
            this.dirty = true;
        }

        public string FilePath => this.path;

        public int GetInt(string key, int fallback)
        {
            return this.values.TryGetValue(key, out JToken token) && token.Type == JTokenType.Integer ? token.Value<int>() : fallback;
        }

        public void SetInt(string key, int value)
        {
            if (this.values.TryGetValue(key, out JToken token) && token.Type == JTokenType.Integer && token.Value<int>() == value)
            {
                return;
            }
            this.values[key] = value;
            this.dirty = true;
        }

        /// <summary>Writes changes to disk. Called every few seconds and when a level ends.</summary>
        public void Flush()
        {
            if (!this.dirty)
            {
                return;
            }
            this.dirty = false;
            try
            {
                Directory.CreateDirectory(Folder);
                JObject json = new JObject();
                foreach (KeyValuePair<string, JToken> pair in this.values)
                {
                    json[pair.Key] = pair.Value;
                }
                File.WriteAllText(this.path, json.ToString(Formatting.Indented));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't save {this.path}: {e.Message}");
            }
        }

        public static void FlushAll()
        {
            foreach (PlayerStore store in Stores)
            {
                store?.Flush();
            }
        }
    }

    /// <summary>
    /// The game remembers the last weapon, variation and arm in PlayerPrefs (the registry). While player 2 is
    /// current those reads and writes go to player 2's own store instead, so player 2's choices never change
    /// what the normal game remembers.
    /// </summary>
    internal static class SplitPrefs
    {
        public static int GetInt(string key, int defaultValue)
        {
            int game = PlayerPrefs.GetInt(key, defaultValue);
            if (PlayerContext.Active && PlayerContext.Current == PlayerContext.P2)
            {
                return PlayerStore.For(PlayerContext.P2).GetInt(key, game);
            }
            return game;
        }

        public static void SetInt(string key, int value)
        {
            if (PlayerContext.Active && PlayerContext.Current == PlayerContext.P2)
            {
                PlayerStore.For(PlayerContext.P2).SetInt(key, value);
                return;
            }
            PlayerPrefs.SetInt(key, value);
        }
    }
}
