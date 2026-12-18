using System;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using static MinimapGpsHide.ReflectionHelpers;

namespace MinimapGpsHide
{
    /// <summary>
    /// Receives the MiniMap fork's "Show vanilla GPS markers" toggle (v1.5.59).
    /// Primary source: mod message channel 85624360122, payload bool showVanillaGps.
    /// Fallback: live reflection on MiniMap.MiniMap.SaveDataBasic.ShowVanillaGps.
    /// Default false = hide ordinary vanilla HUD GPS as configured by HideMode.
    /// If the mod/plugin side is absent or errors, returns false (fail-safe default).
    /// </summary>
    internal static class MiniMapVanillaGps
    {
        public const long ShowVanillaGpsChannel = 85624360122L;
        private const string ComponentTypeName = "MiniMap.MiniMap";
        private const string ComponentShortName = "MiniMap";
        private const int ComponentSearchIntervalMs = 500;
        private const int StatePollIntervalMs = 200;
        private const int ErrorThrottleMs = 10000;

        private static readonly Action<object> MessageHandler = OnMiniMapVanillaGpsState;
        private static volatile bool _showFromBus;
        private static object _busSession;
        // Single cached state (v1.7.1): the result of the last GetState poll, returned
        // between polls and never mixed with a stale reflection/channel value.
        private static volatile bool _lastValue;
        private static object _lastSession;
        private static object _component;
        private static int _lastComponentSearchTick = int.MinValue / 2;
        private static int _lastStatePollTick = int.MinValue / 2;
        private static bool _hasLoggedState;
        private static bool _lastLoggedShow;
        private static string _lastLoggedSource = "";
        private static string _lastError;
        private static int _lastErrorTick = int.MinValue / 2;

        public static bool Subscribe()
        {
            try
            {
                MyAPIUtilities utilities = MyAPIUtilities.Static;
                if (utilities == null)
                    return false;
                utilities.RegisterMessageHandler(ShowVanillaGpsChannel, MessageHandler);
                return true;
            }
            catch (Exception e)
            {
                LogError("Subscribe", e);
                return false;
            }
        }

        public static void Unsubscribe()
        {
            try
            {
                MyAPIUtilities utilities = MyAPIUtilities.Static;
                if (utilities != null)
                    utilities.UnregisterMessageHandler(ShowVanillaGpsChannel, MessageHandler);
            }
            catch
            {
            }
            _showFromBus = false;
            _busSession = null;
            _lastValue = false;
            _lastSession = null;
            _component = null;
            _lastComponentSearchTick = int.MinValue / 2;
            _lastStatePollTick = int.MinValue / 2;
            _hasLoggedState = false;
            _lastLoggedShow = false;
            _lastLoggedSource = "";
            _lastError = null;
            _lastErrorTick = int.MinValue / 2;
        }

        private static void OnMiniMapVanillaGpsState(object payload)
        {
            try
            {
                if (!(payload is bool))
                    return;
                bool show = (bool)payload;
                bool changed = show != _showFromBus;
                _showFromBus = show;
                _busSession = MySession.Static;
                if (changed)
                {
                    MinimapVisibility.Log(
                        "MiniMap ShowVanillaGps state from mod message: "
                        + (show ? "ON" : "OFF")
                        + " [channel=" + ShowVanillaGpsChannel + "]"
                    );
                }
                _lastStatePollTick = int.MinValue / 2;
            }
            catch (Exception e)
            {
                LogError("OnMiniMapVanillaGpsState", e);
            }
        }

        public static void Tick()
        {
            try
            {
                IsShowVanillaGps();
            }
            catch
            {
            }
        }

        public static bool IsShowVanillaGps()
        {
            try
            {
                object session = MySession.Static;
                if (session == null)
                {
                    _lastSession = null;
                    _component = null;
                    _lastValue = false;
                    _showFromBus = false;
                    _busSession = null;
                    _lastComponentSearchTick = int.MinValue / 2;
                    _lastStatePollTick = int.MinValue / 2;
                    _hasLoggedState = false;
                    return false;
                }
                if (!ReferenceEquals(session, _lastSession))
                {
                    // Preserve a bus value received in this same session (the mod may send its
                    // initial state before the plugin's first poll); drop values from old sessions.
                    bool keepBus = _busSession != null && ReferenceEquals(_busSession, session);
                    _lastSession = session;
                    _component = null;
                    _lastComponentSearchTick = int.MinValue / 2;
                    _lastStatePollTick = int.MinValue / 2;
                    _lastValue = false;
                    _hasLoggedState = false;
                    if (!keepBus)
                    {
                        _showFromBus = false;
                        _busSession = null;
                    }
                }
                int now = Environment.TickCount;
                if (unchecked(now - _lastStatePollTick) < StatePollIntervalMs)
                    return _lastValue;

                _lastStatePollTick = now;
                string source;
                return UpdateState(session, now, out source);
            }
            catch (Exception e)
            {
                LogError("IsShowVanillaGps", e);
                return false;
            }
        }

        // Polls GetState once and stores exactly that result in the single cached field.
        // Testable: session is only used when _component is null.
        internal static bool UpdateState(object session, int now, out string source)
        {
            bool show;
            GetState(session, now, out show, out source);
            _lastValue = show;
            LogTransition(show, source);
            return show;
        }

        private static void GetState(object session, int now, out bool show, out string source)
        {
            if (_component == null && unchecked(now - _lastComponentSearchTick) >= ComponentSearchIntervalMs)
            {
                _lastComponentSearchTick = now;
                _component = FindSessionComponent(session, ComponentTypeName, ComponentShortName);
                if (_component != null)
                    MinimapVisibility.Log("Found live MiniMap component for vanilla GPS toggle: " + _component.GetType().FullName);
            }

            if (_component != null)
            {
                try
                {
                    Type compType = _component.GetType();
                    object sdb = GetMemberValue(compType, _component, "SaveDataBasic");
                    if (sdb != null)
                    {
                        object val = GetMemberValue(sdb.GetType(), sdb, "ShowVanillaGps");
                        if (val is bool)
                        {
                            show = (bool)val;
                            source = "component";
                            return;
                        }
                    }
                }
                catch
                {
                }
            }

            show = _showFromBus;
            source = "mod-message";
        }

        private static void LogTransition(bool show, string source)
        {
            if (_hasLoggedState
                && show == _lastLoggedShow
                && string.Equals(source, _lastLoggedSource, StringComparison.Ordinal))
                return;
            _hasLoggedState = true;
            _lastLoggedShow = show;
            _lastLoggedSource = source;
            MinimapVisibility.Log(
                "ShowVanillaGps: " + (show ? "ON" : "OFF") + " [source=" + source + "]"
            );
        }

        private static void LogError(string where, Exception e)
        {
            try
            {
                int now = Environment.TickCount;
                string msg = where + ": " + e.GetType().Name + ": " + e.Message;
                if (string.Equals(msg, _lastError, StringComparison.Ordinal)
                    && unchecked(now - _lastErrorTick) < ErrorThrottleMs)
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
