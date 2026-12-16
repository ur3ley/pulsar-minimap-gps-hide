using System;
using System.IO;
using System.Text;

namespace MinimapGpsHide
{
    /// <summary>
    /// Plugin config file MinimapGpsHide.cfg next to the DLL.
    /// Supports:
    ///   HideMode=Always|OnlyWhenMapsVisible  (or legacy bare line "Always"/"OnlyWhenMapsVisible")
    ///   SignalDisplayMode=DefaultMode|FullDisplay|NoNames|Off (or 0..3)
    /// </summary>
    internal static class PluginConfig
    {
        public const string FileName = "MinimapGpsHide.cfg";
        private static string _directory;

        public static string DirectoryPath
        {
            get { return _directory; }
        }

        public static void Load(string pluginDirectory)
        {
            _directory = pluginDirectory;
            GpsFilter.Mode = GpsHideMode.Always;
            SignalModePersistence.SavedMode = SignalModePersistence.UnsetMode;

            if (string.IsNullOrEmpty(pluginDirectory))
                return;

            try
            {
                string path = Path.Combine(pluginDirectory, FileName);
                if (!File.Exists(path))
                    return;

                string[] lines = File.ReadAllLines(path);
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
            }
            catch
            {
                GpsFilter.Mode = GpsHideMode.Always;
                SignalModePersistence.SavedMode = SignalModePersistence.UnsetMode;
            }
        }

        public static bool Save()
        {
            if (string.IsNullOrEmpty(_directory))
                return false;
            try
            {
                Directory.CreateDirectory(_directory);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# MinimapGpsHide config");
                sb.AppendLine("# HideMode: Always | OnlyWhenMapsVisible");
                sb.AppendLine("HideMode=" + GpsFilter.Mode);
                sb.AppendLine("# Vanilla H signal display mode restored at session start:");
                sb.AppendLine("# DefaultMode | FullDisplay | NoNames | Off (or 0..3); remove line to disable");
                if (SignalModePersistence.SavedMode >= 0)
                    sb.AppendLine("SignalDisplayMode=" + SignalModePersistence.ModeName(SignalModePersistence.SavedMode));
                else
                    sb.AppendLine("# SignalDisplayMode=Off");
                File.WriteAllText(Path.Combine(_directory, FileName), sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
