using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Formatters.Binary;
using HarmonyLib;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Testing only (on whenever the test bridge is): the game's save files and Prefs.json / LocalPrefs.json aren't
    /// written. Saves the game writes are kept in memory and read back from there, so a test that picks up a weapon,
    /// finishes a level or changes a setting behaves as in the game, but the user's files stay exactly as they were.
    /// Restoring them after a test instead made Steam Cloud see a conflict (it had already uploaded the test's
    /// versions), which only the user can resolve.
    /// </summary>
    internal static class DevSandbox
    {
        public static bool On;

        // Full path -> the save the game wrote, serialized (read back as fresh objects, as from the disk).
        private static readonly Dictionary<string, byte[]> Saves = new Dictionary<string, byte[]>();

        public static int Writes { get; private set; }

        public static void Write(string path, object data)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                new BinaryFormatter().Serialize(stream, data);
                Saves[Path.GetFullPath(path)] = stream.ToArray();
            }
            Writes++;
        }

        public static bool TryRead(string path, out object data)
        {
            data = null;
            if (!Saves.TryGetValue(Path.GetFullPath(path), out byte[] bytes))
            {
                return false;
            }
            using (MemoryStream stream = new MemoryStream(bytes))
            {
                data = new BinaryFormatter().Deserialize(stream);
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(GameProgressSaver), "WriteFile")]
    internal static class SandboxSaveWritePatch
    {
        private static bool Prefix(string path, object data)
        {
            if (!DevSandbox.On)
            {
                return true;
            }
            DevSandbox.Write(path, data);
            return false;
        }
    }

    [HarmonyPatch(typeof(GameProgressSaver), "ReadFile")]
    internal static class SandboxSaveReadPatch
    {
        private static bool Prefix(string path, ref object __result)
        {
            if (DevSandbox.On && DevSandbox.TryRead(path, out object data))
            {
                __result = data;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(PrefsManager), "CommitPrefs")]
    internal static class SandboxPrefsPatch
    {
        private static bool Prefix()
        {
            return !DevSandbox.On;
        }
    }
}
