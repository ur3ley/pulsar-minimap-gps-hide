using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.World;

namespace MinimapGpsHide
{
    /// <summary>
    /// Persists SE's vanilla H-key signal display mode (MyHudMarkerRender.SignalDisplayMode,
    /// enum SignalMode: 0 DefaultMode, 1 FullDisplay, 2 NoNames, 3 Off).
    ///
    /// In SE 1.211.19 this is a static property backed by a static auto-property field and it is
    /// only changed by MyHudMarkerRender.ChangeSignalMode() (called from the TOGGLE_SIGNALS control
    /// in MyHudMarkerRender.Update and from radial menu MyActionToggleSignals). The game does not
    /// save it, so it resets to DefaultMode on every process start.
    ///
    /// Changes are detected by a Harmony postfix on ChangeSignalMode (instant) and by polling in
    /// Update (safety net for direct sets). The saved value is applied once per session start.
    /// </summary>
    internal static class SignalModePersistence
    {
        public const int UnsetMode = -1;
        public const int MinMode = 0; // DefaultMode
        public const int MaxMode = 3; // Off

        public static int SavedMode = UnsetMode;

        private const int ReflectionRetryMs = 10000;

        private static int _lastObservedMode = UnsetMode;
        private static object _lastSession;
        private static bool _sessionStarted;
        private static PropertyInfo _property;
        private static bool _hasPropertyLookup;
        private static int _lastPropertyLookupTick;
        private static bool _missingWarned;
        private static string _lastError;
        private static int _lastErrorTick = int.MinValue / 2;

        public static string ModeName(int mode)
        {
            switch (mode)
            {
                case 0:
                    return "DefaultMode";
                case 1:
                    return "FullDisplay";
                case 2:
                    return "NoNames";
                case 3:
                    return "Off";
                default:
                    return mode.ToString(CultureInfo.InvariantCulture);
            }
        }

        public static bool TryParseMode(string text, out int mode)
        {
            mode = UnsetMode;
            if (string.IsNullOrEmpty(text))
                return false;
            string value = text.Trim();
            if (value.Length == 0)
                return false;

            int numeric;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out numeric))
            {
                if (numeric >= MinMode && numeric <= MaxMode)
                {
                    mode = numeric;
                    return true;
                }
                return false;
            }

            if (string.Equals(value, "DefaultMode", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "Default", StringComparison.OrdinalIgnoreCase))
            {
                mode = 0;
                return true;
            }
            if (string.Equals(value, "FullDisplay", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "Full", StringComparison.OrdinalIgnoreCase))
            {
                mode = 1;
                return true;
            }
            if (string.Equals(value, "NoNames", StringComparison.OrdinalIgnoreCase))
            {
                mode = 2;
                return true;
            }
            if (string.Equals(value, "Off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "Hidden", StringComparison.OrdinalIgnoreCase))
            {
                mode = 3;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Returns the mode that should be applied on session start, or -1 when nothing should change.
        /// </summary>
        internal static int DecideModeToApply(int currentMode, int savedMode)
        {
            if (savedMode < MinMode || savedMode > MaxMode)
                return -1;
            if (currentMode == savedMode)
                return -1;
            return savedMode;
        }

        private static PropertyInfo GetProperty()
        {
            if (_property != null)
                return _property;
            int now = Environment.TickCount;
            if (_hasPropertyLookup && unchecked(now - _lastPropertyLookupTick) < ReflectionRetryMs)
                return null;
            _hasPropertyLookup = true;
            _lastPropertyLookupTick = now;
            try
            {
                Type type = AccessTools.TypeByName("Sandbox.Game.GUI.HudViewers.MyHudMarkerRender");
                if (type == null)
                {
                    WarnMissingOnce("MyHudMarkerRender type not found");
                    return null;
                }
                PropertyInfo prop = type.GetProperty(
                    "SignalDisplayMode",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance
                );
                if (prop != null && prop.CanRead && prop.CanWrite && prop.GetIndexParameters().Length == 0)
                {
                    _property = prop;
                    if (_missingWarned)
                    {
                        _missingWarned = false;
                        Log("Vanilla H signal mode persistence recovered: MyHudMarkerRender.SignalDisplayMode found");
                    }
                    return _property;
                }
                WarnMissingOnce("MyHudMarkerRender.SignalDisplayMode property not found or unusable");
            }
            catch (Exception e)
            {
                WarnMissingOnce("SignalDisplayMode reflection failed: " + e.Message);
            }
            return _property;
        }

        private static void WarnMissingOnce(string reason)
        {
            if (_missingWarned)
                return;
            _missingWarned = true;
            Log("WARN: vanilla H signal mode persistence inactive: " + reason + " (retrying every " + (ReflectionRetryMs / 1000) + "s)");
        }

        public static int GetSignalMode()
        {
            try
            {
                PropertyInfo prop = GetProperty();
                if (prop == null)
                    return UnsetMode;
                object value = prop.GetValue(null, null);
                if (value == null)
                    return UnsetMode;
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return UnsetMode;
            }
        }

        public static bool SetSignalMode(int mode)
        {
            try
            {
                if (mode < MinMode || mode > MaxMode)
                    return false;
                PropertyInfo prop = GetProperty();
                if (prop == null)
                    return false;
                object value = Enum.ToObject(prop.PropertyType, mode);
                prop.SetValue(null, value, null);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Called every frame from Plugin.Update.</summary>
        public static void Tick()
        {
            try
            {
                object session = MySession.Static;
                if (session == null)
                {
                    _lastSession = null;
                    _sessionStarted = false;
                    return;
                }

                if (!ReferenceEquals(session, _lastSession))
                {
                    _lastSession = session;
                    _sessionStarted = false;
                }

                int current = GetSignalMode();
                if (current < MinMode || current > MaxMode)
                    return;

                if (!_sessionStarted)
                {
                    _sessionStarted = true;
                    int saved = SavedMode;
                    int toApply = DecideModeToApply(current, saved);
                    if (toApply >= 0)
                    {
                        if (SetSignalMode(toApply))
                        {
                            Log("Applied saved vanilla H signal mode: " + ModeName(toApply) + " (" + toApply + ")");
                            current = GetSignalMode();
                        }
                        else
                        {
                            Log("ERROR: failed to apply saved vanilla H signal mode " + ModeName(toApply) + " (" + toApply + ")");
                        }
                    }
                    else if (saved >= MinMode && saved <= MaxMode)
                    {
                        Log("Vanilla H signal mode already matches saved value: " + ModeName(saved) + " (" + saved + ")");
                    }
                    else
                    {
                        Log("No saved vanilla H signal mode yet; current mode: " + ModeName(current) + " (" + current + ")");
                    }
                    _lastObservedMode = current;
                    return;
                }

                if (current != _lastObservedMode)
                {
                    _lastObservedMode = current;
                    RecordMode(current, "poll");
                }
            }
            catch (Exception e)
            {
                LogError("Tick", e);
            }
        }

        /// <summary>Harmony postfix on Sandbox.Game.GUI.HudViewers.MyHudMarkerRender.ChangeSignalMode().</summary>
        public static void OnSignalModeChanged()
        {
            try
            {
                int current = GetSignalMode();
                if (current < MinMode || current > MaxMode)
                    return;
                _lastObservedMode = current;
                RecordMode(current, "ChangeSignalMode postfix");
            }
            catch (Exception e)
            {
                LogError("OnSignalModeChanged", e);
            }
        }

        private static void RecordMode(int mode, string source)
        {
            if (mode < MinMode || mode > MaxMode)
                return;
            if (SavedMode == mode)
                return;
            SavedMode = mode;
            bool saved = PluginConfig.Save();
            Log(
                "Vanilla H signal mode changed to "
                + ModeName(mode)
                + " ("
                + mode
                + ") ["
                + source
                + "]; "
                + (saved ? "saved to " + PluginConfig.FileName : "saving failed")
            );
        }

        private static void Log(string message)
        {
            MinimapVisibility.Log(message);
        }

        private static void LogError(string where, Exception e)
        {
            try
            {
                int now = Environment.TickCount;
                string msg = where + ": " + e.GetType().Name + ": " + e.Message;
                if (string.Equals(msg, _lastError, StringComparison.Ordinal)
                    && unchecked(now - _lastErrorTick) < 10000)
                    return;
                _lastError = msg;
                _lastErrorTick = now;
                MinimapVisibility.Log("ERROR " + msg);
            }
            catch
            {
            }
        }
    }
}
