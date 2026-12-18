using System;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Input;
using VRage.Utils;
using static MinimapGpsHide.ReflectionHelpers;

namespace MinimapGpsHide
{
    /// <summary>
    /// Suppresses the vanilla Escape/main-menu action for one frame while the
    /// MiniMap fork's full-screen global map (UniverseMap) is open.
    ///
    /// State sources:
    ///  1. Mod message bus from MiniMap fork v1.5.17+:
    ///     channel 85624360121 (MiniMapTacticalState), payload bool mapOpen,
    ///     sent from UniverseMap.Show()/Hide()/Close() via SendModMessage.
    ///  2. Live reflection fallback: MiniMap.MiniMap -> UniverseMap -> IsActive
    ///     (same session component lookup as the rest of the plugin).
    /// Live reflection is preferred when readable; the mod message is the fallback.
    /// On any error IsUniverseMapOpen() returns false (fail open, normal vanilla input).
    ///
    /// The fork itself closes the map on raw Escape in MiniMap.HandleInput() ->
    /// Inputs.UpdateUniverseMap() -> UniverseMap.Hide(); our Harmony prefix only
    /// prevents MyGuiScreenGamePlay.HandleUnhandledInput from creating the pause menu
    /// in the same frame, so Escape still reaches the mod unchanged.
    /// </summary>
    internal static class MiniMapEscape
    {
        public const long UniverseMapStateChannel = 85624360121L;
        private const string ComponentTypeName = "MiniMap.MiniMap";
        private const string ComponentShortName = "MiniMap";
        private const int ComponentSearchIntervalMs = 500;
        private const int StatePollIntervalMs = 200;
        private const int ErrorThrottleMs = 10000;

        private static readonly Action<object> MessageHandler = OnMiniMapState;

        private static volatile bool _miniMapOpenFromBus;
        private static object _busSession;
        private static object _lastSession;
        private static object _component;
        private static int _lastComponentSearchTick = int.MinValue / 2;
        private static int _lastStatePollTick = int.MinValue / 2;
        private static bool _hasLoggedState;
        private static bool _lastLoggedOpen;
        private static string _lastLoggedSource = "";
        private static string _lastError;
        private static int _lastErrorTick = int.MinValue / 2;
        // Cached reflection members for ReadComponentState (reset on session change/unsubscribe).
        private static Type _componentMemberType;
        private static MemberInfo _universeMapMember;
        private static Type _universeMapMemberType;
        private static MemberInfo _isActiveMember;

        public static bool Subscribe()
        {
            try
            {
                MyAPIUtilities utilities = MyAPIUtilities.Static;
                if (utilities == null)
                    return false;
                utilities.RegisterMessageHandler(UniverseMapStateChannel, MessageHandler);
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
                    utilities.UnregisterMessageHandler(UniverseMapStateChannel, MessageHandler);
            }
            catch
            {
            }
            _miniMapOpenFromBus = false;
            _busSession = null;
            _lastSession = null;
            _component = null;
            _lastComponentSearchTick = int.MinValue / 2;
            _lastStatePollTick = int.MinValue / 2;
            _hasLoggedState = false;
            _lastLoggedOpen = false;
            _lastLoggedSource = "";
            _lastError = null;
            _lastErrorTick = int.MinValue / 2;
            _componentMemberType = null;
            _universeMapMember = null;
            _universeMapMemberType = null;
            _isActiveMember = null;
        }

        public static void OnMiniMapState(object payload)
        {
            try
            {
                if (!(payload is bool))
                    return;
                bool open = (bool)payload;
                bool changed = open != _miniMapOpenFromBus;
                _miniMapOpenFromBus = open;
                _busSession = MySession.Static;
                if (changed)
                {
                    MinimapVisibility.Log(
                        "MiniMap UniverseMap state from mod message: "
                        + (open ? "OPEN" : "CLOSED")
                        + " [channel="
                        + UniverseMapStateChannel
                        + "]"
                    );
                }
            }
            catch (Exception e)
            {
                LogError("OnMiniMapState", e);
            }
        }

        /// <summary>Called every frame from Plugin.Update; resets bus state on session change and logs transitions.</summary>
        public static void Tick()
        {
            try
            {
                object session = MySession.Static;
                CheckSession(session);
                if (session == null)
                    return;

                int now = Environment.TickCount;
                if (unchecked(now - _lastStatePollTick) < StatePollIntervalMs)
                    return;
                _lastStatePollTick = now;

                bool open;
                string source;
                GetState(session, now, out open, out source);
                LogTransition(open, source);
            }
            catch (Exception e)
            {
                LogError("Tick", e);
            }
        }

        private static void CheckSession(object session)
        {
            if (ReferenceEquals(session, _lastSession))
                return;
            _lastSession = session;
            // Keep the bus value only when it was received in this same session (a new mod
            // instance may send its initial state before the plugin's first poll); drop it
            // when it came from an older session or when the session was null.
            bool keepBus = session != null
                && _busSession != null
                && ReferenceEquals(_busSession, session);
            if (!keepBus)
            {
                _miniMapOpenFromBus = false;
                _busSession = null;
            }
            _component = null;
            _lastComponentSearchTick = int.MinValue / 2;
            _lastStatePollTick = int.MinValue / 2;
            _hasLoggedState = false;
            _componentMemberType = null;
            _universeMapMember = null;
            _universeMapMemberType = null;
            _isActiveMember = null;
            if (session != null)
                MinimapVisibility.Log("Session changed, resetting MiniMap UniverseMap state cache");
        }

        public static bool IsUniverseMapOpen()
        {
            try
            {
                object session = MySession.Static;
                if (session == null)
                    return false;
                CheckSession(session);
                int now = Environment.TickCount;
                bool open;
                string source;
                GetState(session, now, out open, out source);
                return open;
            }
            catch (Exception e)
            {
                LogError("IsUniverseMapOpen", e);
                return false;
            }
        }

        private static void GetState(object session, int now, out bool open, out string source)
        {
            if (_component == null && unchecked(now - _lastComponentSearchTick) >= ComponentSearchIntervalMs)
            {
                _lastComponentSearchTick = now;
                _component = FindSessionComponent(session, ComponentTypeName, ComponentShortName);
                if (_component != null)
                    MinimapVisibility.Log("Found live MiniMap component for Escape handling: " + _component.GetType().FullName);
            }

            if (_component != null)
            {
                bool success;
                bool reflectedOpen;
                ReadComponentState(_component, out success, out reflectedOpen);
                if (success)
                {
                    open = reflectedOpen;
                    source = "component";
                    return;
                }
            }

            open = _miniMapOpenFromBus;
            source = "mod-message";
        }

        internal static void ReadComponentState(object component, out bool success, out bool open)
        {
            success = false;
            open = false;
            try
            {
                if (component == null)
                    return;
                Type compType = component.GetType();
                if (!ReferenceEquals(_componentMemberType, compType))
                {
                    _componentMemberType = compType;
                    _universeMapMember = ResolveReadableMember(compType, "UniverseMap");
                }
                object universeMap;
                if (!TryReadMemberValue(_universeMapMember, component, out universeMap) || universeMap == null)
                    return;
                Type universeType = universeMap.GetType();
                if (!ReferenceEquals(_universeMapMemberType, universeType))
                {
                    _universeMapMemberType = universeType;
                    _isActiveMember = ResolveReadableMember(universeType, "IsActive");
                }
                object isActive;
                if (TryReadMemberValue(_isActiveMember, universeMap, out isActive) && isActive is bool)
                {
                    open = (bool)isActive;
                    success = true;
                }
            }
            catch
            {
                success = false;
            }
        }

        private static MemberInfo ResolveReadableMember(Type type, string name)
        {
            if (type == null)
                return null;
            FieldInfo field = FindField(type, name);
            if (field != null)
                return field;
            PropertyInfo prop = FindProperty(type, name);
            if (prop != null && prop.CanRead && prop.GetIndexParameters().Length == 0)
                return prop;
            return null;
        }

        private static bool TryReadMemberValue(MemberInfo member, object instance, out object value)
        {
            value = null;
            if (member == null)
                return false;
            try
            {
                FieldInfo field = member as FieldInfo;
                if (field != null)
                {
                    value = field.IsStatic ? field.GetValue(null) : field.GetValue(instance);
                    return true;
                }
                PropertyInfo prop = member as PropertyInfo;
                if (prop != null && prop.CanRead && prop.GetIndexParameters().Length == 0)
                {
                    MethodInfo getter = prop.GetGetMethod(true);
                    if (getter != null && getter.IsStatic)
                        value = prop.GetValue(null, null);
                    else
                        value = prop.GetValue(instance, null);
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>
        /// Returns true (suppress vanilla HandleUnhandledInput this frame) only when the fork's
        /// UniverseMap is open and Escape or the MAIN_MENU control was newly pressed.
        /// </summary>
        internal static bool ShouldSuppress(bool mapOpen, bool escapeNewPress, bool mainMenuNewPress)
        {
            return mapOpen && (escapeNewPress || mainMenuNewPress);
        }

        private static void LogTransition(bool open, string source)
        {
            if (_hasLoggedState
                && open == _lastLoggedOpen
                && string.Equals(source, _lastLoggedSource, StringComparison.Ordinal))
                return;
            _hasLoggedState = true;
            _lastLoggedOpen = open;
            _lastLoggedSource = source;
            MinimapVisibility.Log(
                "MiniMap UniverseMap state: "
                + (open ? "OPEN" : "CLOSED")
                + " [source="
                + source
                + "]"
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
