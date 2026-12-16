using System;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Utils;
using static MinimapGpsHide.ReflectionHelpers;

namespace MinimapGpsHide
{
    /// <summary>
    /// Tracks whether the TacMap (workshop 3837188421) full-screen 3D map is open.
    ///
    /// TacMap is a single session script: namespace HoloMap, class HoloMap.HoloMapSession
    /// ([MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]). The full-screen map
    /// (M key) state is the private bool field _largeMapOpen (HoloMapLargeMapControls.cs:99,
    /// toggled in ToggleLargeMap(), drawn in HoloMapSession.Draw()). _hudLargeMapCovering is
    /// the optional HoloHUD integration flag; when true HoloMap closes / does not draw.
    ///
    /// Primary source: live component via MySession.GetComponentByTypeName("HoloMap.HoloMapSession")
    /// (then "HoloMapSession", then scan of m_sessionComponents).
    /// Fallbacks: private property NativeMapCameraActive on the same component; then the
    /// native overhead camera helper grid name "TacMap_Native_Overhead_Camera_Helper"
    /// on the current camera controller entity. Fail-open on errors.
    /// </summary>
    internal static class TacMapVisibility
    {
        private const string ComponentTypeName = "HoloMap.HoloMapSession";
        private const string ComponentShortName = "HoloMapSession";
        private const string CameraHelperGridName = "TacMap_Native_Overhead_Camera_Helper";

        private const int RefreshIntervalMs = 120;
        private const int ComponentSearchIntervalMs = 250;
        private const int ErrorThrottleMs = 10000;

        private static int _lastRefreshTick = int.MinValue / 2;
        private static int _lastComponentSearchTick = int.MinValue / 2;
        private static int _lastErrorTick = int.MinValue / 2;

        private static object _lastSession;
        private static object _component;
        private static bool _active;
        private static bool _hasState;
        private static bool _hasLoggedState;
        private static bool _lastLoggedActive;
        private static string _lastLoggedSource = "";
        private static string _lastError;

        public static bool IsActive()
        {
            try
            {
                int now = Environment.TickCount;
                if (!_hasState || unchecked(now - _lastRefreshTick) >= RefreshIntervalMs)
                {
                    _lastRefreshTick = now;
                    Refresh(now);
                }
                return _active;
            }
            catch (Exception e)
            {
                LogError("IsActive", e);
                return false;
            }
        }

        public static void Tick()
        {
            try
            {
                IsActive();
            }
            catch
            {
            }
        }

        private static void Refresh(int now)
        {
            object session = MySession.Static;
            if (session == null)
            {
                _lastSession = null;
                _component = null;
                SetState(false, "no-session", null);
                return;
            }

            if (!ReferenceEquals(session, _lastSession))
            {
                _lastSession = session;
                _component = null;
                _lastComponentSearchTick = int.MinValue / 2;
                Log("Session changed, resetting TacMap state cache");
            }

            if (_component == null && unchecked(now - _lastComponentSearchTick) >= ComponentSearchIntervalMs)
            {
                _lastComponentSearchTick = now;
                _component = FindSessionComponent(session, ComponentTypeName, ComponentShortName);
                if (_component != null)
                    Log("Found live TacMap component: " + _component.GetType().FullName);
            }

            if (_component != null)
            {
                bool success;
                bool active;
                string detail;
                EvaluateComponentState(_component, out success, out active, out detail);
                if (success)
                {
                    SetState(active, "component", detail);
                    return;
                }
                // Unexpected component layout: keep the component reference (do not re-log
                // "Found..." every tick) and use the camera-helper fallback.
            }

            bool helperActive;
            string helperDetail;
            DetectCameraHelper(out helperActive, out helperDetail);
            SetState(helperActive, "camera-helper", helperDetail);
        }

        internal static void EvaluateComponentState(object comp, out bool success, out bool active, out string detail)
        {
            success = false;
            active = false;
            detail = null;
            try
            {
                if (comp == null)
                    return;

                Type type = comp.GetType();
                object largeOpenObj = GetMemberValue(type, comp, "_largeMapOpen");
                if (largeOpenObj is bool)
                {
                    bool largeOpen = (bool)largeOpenObj;
                    bool covering = GetBool(type, comp, "_hudLargeMapCovering", false);
                    active = EvaluateState(largeOpen, covering);
                    detail = "largeMapOpen=" + largeOpen + ", hudLargeMapCovering=" + covering;
                    success = true;
                    return;
                }

                // Fallback inside the component: private property NativeMapCameraActive
                // (true after the native map camera has actually become active).
                object nativeActiveObj = GetMemberValue(type, comp, "NativeMapCameraActive");
                if (nativeActiveObj is bool)
                {
                    active = (bool)nativeActiveObj;
                    detail = "NativeMapCameraActive=" + active + " (_largeMapOpen unavailable)";
                    success = true;
                    return;
                }
            }
            catch (Exception e)
            {
                LogError("EvaluateComponentState", e);
                success = false;
            }
        }

        internal static bool EvaluateState(bool largeMapOpen, bool hudLargeMapCovering)
        {
            return largeMapOpen && !hudLargeMapCovering;
        }

        private static void DetectCameraHelper(out bool active, out string detail)
        {
            active = false;
            detail = null;
            try
            {
                if (MyAPIGateway.Session == null)
                    return;
                object controller = MyAPIGateway.Session.CameraController;
                if (controller == null)
                    return;

                object current = GetMemberValue(controller.GetType(), controller, "Entity");
                for (int i = 0; i < 16 && current != null; i++)
                {
                    string displayName = GetMemberValue(current.GetType(), current, "DisplayName") as string;
                    if (string.Equals(displayName, CameraHelperGridName, StringComparison.Ordinal))
                    {
                        active = true;
                        detail = "cameraController="
                            + controller.GetType().FullName
                            + ", helperGrid="
                            + CameraHelperGridName;
                        return;
                    }
                    object parent = GetMemberValue(current.GetType(), current, "Parent");
                    if (parent == null)
                        parent = GetMemberValue(current.GetType(), current, "CubeGrid");
                    current = parent;
                }
            }
            catch (Exception e)
            {
                LogError("DetectCameraHelper", e);
            }
        }

        private static void SetState(bool active, string source, string detail)
        {
            _active = active;
            _hasState = true;

            if (!_hasLoggedState
                || active != _lastLoggedActive
                || !string.Equals(source, _lastLoggedSource, StringComparison.Ordinal))
            {
                _hasLoggedState = true;
                _lastLoggedActive = active;
                _lastLoggedSource = source;

                string msg = "TacMap fullscreen map "
                    + (active ? "ACTIVE: hiding vanilla ordinary GPS markers" : "CLOSED: vanilla GPS markers not suppressed by TacMap")
                    + " [source=" + source + (string.IsNullOrEmpty(detail) ? "" : ", " + detail) + "]";
                Log(msg);
            }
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
                MyLog.Default.WriteLineAndConsole("[MinimapGpsHide] ERROR " + msg);
            }
            catch
            {
            }
        }

        private static void Log(string message)
        {
            MinimapVisibility.Log(message);
        }
    }
}
