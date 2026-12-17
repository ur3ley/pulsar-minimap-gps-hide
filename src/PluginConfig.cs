using System;
using System.IO;
using System.Text;
using VRage.FileSystem;

namespace MinimapGpsHide
{
    /// <summary>
    /// Plugin config file MinimapGpsHide.cfg stored in the game's user data folder:
    ///   &lt;UserData&gt;/Storage/MinimapGpsHide.cfg
    /// (e.g. %APPDATA%\SpaceEngineers\Storage\MinimapGpsHide.cfg on Windows,
    /// ~/.config/SpaceEngineers/Storage/MinimapGpsHide.cfg on native Linux Pulsar).
    /// This survives Pulsar cache updates; the old "next to the DLL" path is read once
    /// for migration when the new file does not exist yet.
    /// Supports:
    ///   HideMode=Always|OnlyWhenMapsVisible|Never  (or legacy bare line "Always"/"OnlyWhenMapsVisible")
    ///   SignalDisplayMode=DefaultMode|FullDisplay|NoNames|Off (or 0..3)
    /// </summary>
    internal static class PluginConfig
    {
        public const string FileName = "MinimapGpsHide.cfg";
        private static string _storageDirectory;

        // Test hook: forces the storage directory instead of MyFileSystem.UserDataPath/Storage.
        internal static string StorageDirectoryOverride = null;

        public static string ConfigPath
        {
            get
            {
                return string.IsNullOrEmpty(_storageDirectory)
                    ? null
                    : Path.Combine(_storageDirectory, FileName);
            }
        }

        public static void Load(string pluginDirectory)
        {
            _storageDirectory = ResolveStorageDirectory(pluginDirectory);
            GpsFilter.Mode = GpsHideMode.Always;
            SignalModePersistence.SavedMode = SignalModePersistence.UnsetMode;

            string path = ConfigPath;
            if (string.IsNullOrEmpty(path))
                return;

            try
            {
                bool newExists = File.Exists(path);
                string readPath = path;
                if (!newExists)
                {
                    string legacy = GetLegacyPath(pluginDirectory);
                    if (string.IsNullOrEmpty(legacy) || !File.Exists(legacy))
                        return;
                    readPath = legacy;
                }

                string[] lines = File.ReadAllLines(readPath);
                bool hideModeSet = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0
                        || line.StartsWith("#", StringComparison.Ordinal)
                        || line.StartsWith("//", StringComparison.Ordinal))
                        continue;

                    int eq = line.IndexOf('=');
                    if (eq > 0)
                    {
                        string key = line.Substring(0, eq).Trim();
                        string value = line.Substring(eq + 1).Trim();

                        if (key.Equals("HideMode", StringComparison.OrdinalIgnoreCase)
                            || key.Equals("Mode", StringComparison.OrdinalIgnoreCase))
                        {
                            GpsHideMode parsedMode;
                            if (GpsFilter.TryParseHideMode(value, out parsedMode))
                            {
                                GpsFilter.Mode = parsedMode;
                                hideModeSet = true;
                            }
                        }
                        else if (key.Equals("SignalDisplayMode", StringComparison.OrdinalIgnoreCase)
                            || key.Equals("SignalMode", StringComparison.OrdinalIgnoreCase))
                        {
                            int parsedSignalMode;
                            if (SignalModePersistence.TryParseMode(value, out parsedSignalMode))
                                SignalModePersistence.SavedMode = parsedSignalMode;
                        }
                    }
                    else if (!hideModeSet)
                    {
                        // Backward compatibility with the old single-line file ("Always" / "OnlyWhenMapsVisible").
                        GpsHideMode legacyMode;
                        if (GpsFilter.TryParseHideMode(line, out legacyMode))
                        {
                            GpsFilter.Mode = legacyMode;
                            hideModeSet = true;
                        }
                    }
                }

                // One-time migration: copy the legacy config next to the DLL to the new location.
                if (!newExists && !string.Equals(Path.GetFullPath(readPath), Path.GetFullPath(path), StringComparison.Ordinal))
                    Save();
            }
            catch
            {
                GpsFilter.Mode = GpsHideMode.Always;
                SignalModePersistence.SavedMode = SignalModePersistence.UnsetMode;
            }
        }

        public static bool Save()
        {
            string path = ConfigPath;
            if (string.IsNullOrEmpty(path))
                return false;
            try
            {
                Directory.CreateDirectory(_storageDirectory);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# MinimapGpsHide config");
                sb.AppendLine("# HideMode: Always | OnlyWhenMapsVisible | Never");
                sb.AppendLine("HideMode=" + GpsFilter.Mode);
                sb.AppendLine("# Vanilla H signal display mode restored at session start:");
                sb.AppendLine("# DefaultMode | FullDisplay | NoNames | Off (or 0..3); remove line to disable");
                if (SignalModePersistence.SavedMode >= 0)
                    sb.AppendLine("SignalDisplayMode=" + SignalModePersistence.ModeName(SignalModePersistence.SavedMode));
                else
                    sb.AppendLine("# SignalDisplayMode=Off");
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string ResolveStorageDirectory(string pluginDirectory)
        {
            if (!string.IsNullOrEmpty(StorageDirectoryOverride))
                return StorageDirectoryOverride;

            try
            {
                string userDataPath = MyFileSystem.UserDataPath;
                if (!string.IsNullOrEmpty(userDataPath))
                    return Path.Combine(userDataPath, "Storage");
            }
            catch
            {
                // MyFileSystem is not initialized (offline tests / non-game host): fall back below.
            }

            // Fallback for hosts without MyFileSystem: keep the old behavior (next to the DLL).
            return pluginDirectory;
        }

        private static string GetLegacyPath(string pluginDirectory)
        {
            return string.IsNullOrEmpty(pluginDirectory)
                ? null
                : Path.Combine(pluginDirectory, FileName);
        }
    }
}
