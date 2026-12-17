using System;

namespace MinimapGpsHide
{
    internal enum GpsHideMode
    {
        /// <summary>Hide all ordinary vanilla GPS on HUD at all times (default).</summary>
        Always = 0,

        /// <summary>Hide ordinary vanilla GPS only while MiniMap HUD minimap or TacMap full-screen map is active.</summary>
        OnlyWhenMapsVisible = 1,

        /// <summary>Never hide ordinary vanilla GPS (manual fallback; same as ShowVanillaGps toggle).</summary>
        Never = 2
    }

    /// <summary>
    /// Decides which vanilla GPS markers are suppressed by the AddGPS prefix.
    /// Objectives and contract/scenario GPS are never suppressed.
    /// Mode is read once from an optional MinimapGpsHide.cfg next to the plugin DLL;
    /// default is Always (ordinary GPS only visible on full-screen map).
    /// </summary>
    internal static class GpsFilter
    {
        public const string ConfigFileName = PluginConfig.FileName;
        public static GpsHideMode Mode = GpsHideMode.Always;

        public static bool ShouldSuppress(bool isObjective, long contractId, bool minimapVisible, bool tacMapActive, GpsHideMode mode)
        {
            // Keep objectives and contract/scenario GPS vanilla.
            if (isObjective || contractId != 0)
                return false;

            if (mode == GpsHideMode.Never)
                return false;

            if (mode == GpsHideMode.OnlyWhenMapsVisible)
                return minimapVisible || tacMapActive;

            // Always mode: ordinary vanilla HUD GPS are never shown.
            return true;
        }

        public static bool TryParseHideMode(string text, out GpsHideMode mode)
        {
            mode = GpsHideMode.Always;
            if (string.IsNullOrEmpty(text))
                return false;
            string value = text.Trim();
            if (string.Equals(value, "OnlyWhenMapsVisible", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "maps", StringComparison.OrdinalIgnoreCase))
            {
                mode = GpsHideMode.OnlyWhenMapsVisible;
                return true;
            }
            if (string.Equals(value, "Always", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "all", StringComparison.OrdinalIgnoreCase))
            {
                mode = GpsHideMode.Always;
                return true;
            }
            if (string.Equals(value, "Never", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "Off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "None", StringComparison.OrdinalIgnoreCase))
            {
                mode = GpsHideMode.Never;
                return true;
            }
            return false;
        }

        public static void LoadMode(string pluginDirectory)
        {
            PluginConfig.Load(pluginDirectory);
        }
    }
}
