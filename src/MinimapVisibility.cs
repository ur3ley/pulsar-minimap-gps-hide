using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Utils;
using static MinimapGpsHide.ReflectionHelpers;

namespace MinimapGpsHide
{
    /// <summary>
    /// Tracks whether the SE MiniMap (1939217705) HUD minimap is currently visible.
    /// Primary source: live MiniMap.MiniMap session component found through
    /// MySession.Static.GetComponentByTypeName (with a scan of m_sessionComponents as fallback).
    /// Fallback: MiniMapBaseConfig.cfg / MiniMapAdminConfig.cfg in the world save Storage,
    /// only when the current session actually has a MiniMap-like mod loaded.
    /// All game/mod access is best-effort and fails open (reports not visible on errors).
    /// </summary>
    internal static class MinimapVisibility
    {
        private const string ComponentTypeName = "MiniMap.MiniMap";
        private const string ModStorageFolder = "1939217705.sbm_MiniMap";
        private const string BaseConfigFile = "MiniMapBaseConfig.cfg";
        private const string AdminConfigFile = "MiniMapAdminConfig.cfg";

        private const int RefreshIntervalMs = 120;
        private const int ComponentSearchIntervalMs = 500;
        private const int TypeScanIntervalMs = 2000;
        private const int ConfigRefreshIntervalMs = 750;
        private const int ErrorThrottleMs = 10000;

        private static int _lastRefreshTick = int.MinValue / 2;
        private static int _lastComponentSearchTick = int.MinValue / 2;
        private static int _lastTypeScanTick = int.MinValue / 2;
        private static int _configLastReadTick = int.MinValue / 2;
        private static int _lastErrorTick = int.MinValue / 2;

        private static object _lastSession;
        private static object _component;
        private static bool _minimapTypeLoaded;
        private static bool _visible;
        private static bool _hasState;
        private static bool _hasLoggedState;
        private static bool _lastLoggedVisible;
        private static string _lastLoggedSource = "";
        private static MinimapConfig _config;
        private static string _configKey;
        private static DateTime _configBaseWrite = DateTime.MinValue;
        private static DateTime _configAdminWrite = DateTime.MinValue;
        private static string _lastError;

        private struct ConfigEvaluation
        {
            public bool Visible;
            public string Detail;

            public ConfigEvaluation(bool visible, string detail)
            {
                Visible = visible;
                Detail = detail;
            }
        }

        public static bool IsVisible()
        {
            try
            {
                int now = Environment.TickCount;
                if (!_hasState || unchecked(now - _lastRefreshTick) >= RefreshIntervalMs)
                {
                    _lastRefreshTick = now;
                    Refresh(now);
                }
                return _visible;
            }
            catch (Exception e)
            {
                LogError("IsVisible", e);
                return false;
            }
        }

        public static void Tick()
        {
            try
            {
                IsVisible();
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
                _lastTypeScanTick = int.MinValue / 2;
                _config = null;
                _configKey = null;
                _configBaseWrite = DateTime.MinValue;
                _configAdminWrite = DateTime.MinValue;
                Log("Session changed, resetting MiniMap state cache");
            }

            if (_component == null && unchecked(now - _lastComponentSearchTick) >= ComponentSearchIntervalMs)
            {
                _lastComponentSearchTick = now;
                _component = FindSessionComponent(session, ComponentTypeName, "MiniMap");
                if (_component != null)
                    Log("Found live MiniMap component: " + _component.GetType().FullName);
            }

            if (_component != null)
            {
                bool success;
                bool visible;
                string detail;
                EvaluateComponent(_component, out success, out visible, out detail);
                if (success)
                {
                    SetState(visible, "component", detail);
                    return;
                }
                // Unexpected component layout (mod update?): keep the component reference
                // (avoid re-logging "Found..." every tick) and fall through to config fallback.
            }

            // Do not use stale Storage config when the MiniMap mod is not part of this session.
            if (!IsMinimapModLoaded(session, now))
            {
                SetState(false, "mod-not-loaded", null);
                return;
            }

            MinimapConfig cfg = GetConfig(session, now);
            if (cfg == null)
            {
                SetState(false, "no-session-path", null);
                return;
            }

            ConfigEvaluation result = EvaluateConfig(cfg);
            SetState(result.Visible, "config", result.Detail);
        }

        private static void EvaluateComponent(object comp, out bool success, out bool visible, out string detail)
        {
            success = false;
            visible = false;
            detail = null;

            try
            {
                Type type = comp.GetType();

                object isInitObj = GetMemberValue(type, comp, "IsInit");
                if (!(isInitObj is bool))
                    return; // unexpected layout
                if (!(bool)isInitObj)
                {
                    success = true;
                    visible = false;
                    detail = "component not initialized";
                    return;
                }

                object drawApi = GetMemberValue(type, comp, "DrawAPI");
                if (drawApi == null)
                {
                    success = true;
                    visible = false;
                    detail = "DrawAPI=null";
                    return;
                }
                object heartbeatObj = GetMemberValue(drawApi.GetType(), drawApi, "Heartbeat");
                if (heartbeatObj is bool && !(bool)heartbeatObj)
                {
                    success = true;
                    visible = false;
                    detail = "DrawAPI.Heartbeat=false";
                    return;
                }

                object sdb = GetMemberValue(type, comp, "SaveDataBasic");
                if (sdb == null)
                    return; // not usable -> fallback

                Type sdbType = sdb.GetType();
                bool showMap = GetBool(sdbType, sdb, "ShowMap", true);
                bool hideMapWithHud = GetBool(sdbType, sdb, "HideMapWithHUD", true);
                bool hideInMenus = GetBool(sdbType, sdb, "HideMapInMenus", false);
                bool showOnlyInCockpit = GetBool(sdbType, sdb, "ShowOnlyInCockpit", false);
                bool tssMode = GetBool(sdbType, sdb, "TSSMode", false);
                double mapRange = GetDouble(sdbType, sdb, "MapRange", 2500);

                float originX = 0f;
                float originY = 0f;
                object originObj = GetMemberValue(sdbType, sdb, "Origin");
                if (originObj != null)
                {
                    originX = (float)GetDouble(originObj.GetType(), originObj, "X", 0);
                    originY = (float)GetDouble(originObj.GetType(), originObj, "Y", 0);
                }

                object sda = GetMemberValue(type, comp, "SaveDataAdmin");
                bool tssModeOnly = sda != null && GetBool(sda.GetType(), sda, "TSSModeOnly", false);
                bool cockpitModeOnly = sda != null && GetBool(sda.GetType(), sda, "CockpitModeOnly", false);
                bool isHidden = GetBool(type, comp, "_isHidden", false);

                bool universeActive = false;
                object universeMap = GetMemberValue(type, comp, "UniverseMap");
                if (universeMap != null)
                    universeActive = GetBool(universeMap.GetType(), universeMap, "IsActive", false);

                int myHudState = -1;
                object myHudStateObj = GetMemberValue(type, comp, "MyHudState");
                if (myHudStateObj != null)
                {
                    try
                    {
                        myHudState = Convert.ToInt32(myHudStateObj, CultureInfo.InvariantCulture);
                    }
                    catch
                    {
                        myHudState = -1;
                    }
                }

                int hudState = myHudState >= 0 ? myHudState : GetHudState();
                bool inCockpit = IsInCockpit();
                bool inMenu = IsInMenu();
                bool cockpitOnly = showOnlyInCockpit || cockpitModeOnly;
                bool tss = tssMode || tssModeOnly;

                visible = EvaluateCore(
                    showMap,
                    hideMapWithHud,
                    hideInMenus,
                    cockpitOnly,
                    tss,
                    isHidden,
                    universeActive,
                    hudState,
                    inCockpit,
                    inMenu
                );

                detail = string.Format(
                    CultureInfo.InvariantCulture,
                    "range={0:0.#}, origin=({1:0.###},{2:0.###}), showMap={3}, tss={4}, isHidden={5}, hideWithHud={6}, hudState={7}, hideInMenus={8}, inMenu={9}, cockpitOnly={10}, inCockpit={11}, universeMap={12}",
                    mapRange,
                    originX,
                    originY,
                    showMap,
                    tss,
                    isHidden,
                    hideMapWithHud,
                    hudState,
                    hideInMenus,
                    inMenu,
                    cockpitOnly,
                    inCockpit,
                    universeActive
                );
                success = true;
            }
            catch (Exception e)
            {
                LogError("EvaluateComponent", e);
                success = false;
            }
        }

        private static ConfigEvaluation EvaluateConfig(MinimapConfig cfg)
        {
            int hudState = GetHudState();
            bool inCockpit = IsInCockpit();
            bool inMenu = IsInMenu();
            bool cockpitOnly = cfg.ShowOnlyInCockpit || cfg.CockpitModeOnly;
            bool tss = cfg.TSSMode || cfg.TSSModeOnly;

            bool visible = EvaluateCore(
                cfg.ShowMap,
                cfg.HideMapWithHUD,
                cfg.HideMapInMenus,
                cockpitOnly,
                tss,
                false,
                false,
                hudState,
                inCockpit,
                inMenu
            );

            string detail = string.Format(
                CultureInfo.InvariantCulture,
                "range={0:0.#}, origin=({1:0.###},{2:0.###}), showMap={3}, hideWithHud={4}, tss={5}, hideInMenus={6}, cockpitOnly={7}, baseFile={8}, adminFile={9}, path={10}",
                cfg.MapRange,
                cfg.OriginX,
                cfg.OriginY,
                cfg.ShowMap,
                cfg.HideMapWithHUD,
                tss,
                cfg.HideMapInMenus,
                cockpitOnly,
                cfg.BaseFileExists,
                cfg.AdminFileExists,
                cfg.BasePath
            );
            return new ConfigEvaluation(visible, detail);
        }

        /// <summary>
        /// Mirrors MiniMap.UpdateMiniMap() visibility conditions:
        /// ShowMap &amp;&amp; (!HideMapWithHUD || HUD not hidden) &amp;&amp; (!ShowOnlyInCockpit || shipController != null)
        /// &amp;&amp; (!HideMapInMenus || terminal screen == None), with TSS / hidden / UniverseMap checks.
        /// </summary>
        internal static bool EvaluateCore(
            bool showMap,
            bool hideWithHud,
            bool hideInMenus,
            bool cockpitOnly,
            bool tssMode,
            bool isHidden,
            bool universeActive,
            int hudState,
            bool inCockpit,
            bool inMenu
        )
        {
            if (!showMap)
                return false;
            if (tssMode)
                return false;
            if (isHidden)
                return false;
            if (universeActive)
                return false;
            if (hideWithHud && hudState == 0)
                return false;
            if (cockpitOnly && !inCockpit)
                return false;
            if (hideInMenus && inMenu)
                return false;
            return true;
        }

        private static MinimapConfig GetConfig(object session, int now)
        {
            string savePath = null;
            try
            {
                MySession ms = session as MySession;
                if (ms != null)
                {
                    savePath = ms.CurrentPath;
                    if (string.IsNullOrEmpty(savePath))
                        savePath = ms.WorldSavePath;
                }
            }
            catch
            {
            }

            if (string.IsNullOrEmpty(savePath))
                return null;

            string dir = Path.Combine(Path.Combine(savePath, "Storage"), ModStorageFolder);
            string basePath = Path.Combine(dir, BaseConfigFile);
            string adminPath = Path.Combine(dir, AdminConfigFile);
            string key = basePath + "|" + adminPath;

            DateTime baseWrite = DateTime.MinValue;
            DateTime adminWrite = DateTime.MinValue;
            try
            {
                if (File.Exists(basePath))
                    baseWrite = File.GetLastWriteTimeUtc(basePath);
            }
            catch
            {
            }
            try
            {
                if (File.Exists(adminPath))
                    adminWrite = File.GetLastWriteTimeUtc(adminPath);
            }
            catch
            {
            }

            bool stale = _config == null
                || !string.Equals(key, _configKey, StringComparison.Ordinal)
                || unchecked(now - _configLastReadTick) >= ConfigRefreshIntervalMs;
            bool fileChanged = baseWrite != _configBaseWrite || adminWrite != _configAdminWrite;

            if (stale || fileChanged)
            {
                _configLastReadTick = now;
                _configBaseWrite = baseWrite;
                _configAdminWrite = adminWrite;
                _configKey = key;
                _config = MinimapConfig.Load(basePath, adminPath);
            }

            return _config;
        }

        private static bool IsMinimapModLoaded(object session, int now)
        {
            if (!IsMinimapTypeLoaded(now))
                return false;
            return IsMinimapInSessionMods(session);
        }

        private static bool IsMinimapTypeLoaded(int now)
        {
            if (unchecked(now - _lastTypeScanTick) >= TypeScanIntervalMs)
            {
                _lastTypeScanTick = now;
                bool found = false;
                try
                {
                    Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < assemblies.Length; i++)
                    {
                        try
                        {
                            if (assemblies[i].GetType(ComponentTypeName, false) != null)
                            {
                                found = true;
                                break;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                }
                _minimapTypeLoaded = found;
            }
            return _minimapTypeLoaded;
        }

        private static bool IsMinimapInSessionMods(object session)
        {
            try
            {
                MySession ms = session as MySession;
                if (ms == null)
                    return false;
                var mods = ms.Mods;
                if (mods == null)
                    return false;
                for (int i = 0; i < mods.Count; i++)
                {
                    var mod = mods[i];
                    if (mod.PublishedFileId == 1939217705UL)
                        return true;
                    string name = (mod.Name ?? "") + " " + (mod.FriendlyName ?? "");
                    if (name.IndexOf("minimap", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            catch
            {
            }
            return false;
        }

        private static int GetHudState()
        {
            try
            {
                if (MyAPIGateway.Session == null || MyAPIGateway.Session.Config == null)
                    return 0;
                return MyAPIGateway.Session.Config.HudState;
            }
            catch
            {
                return 0;
            }
        }

        private static bool IsInCockpit()
        {
            try
            {
                if (MyAPIGateway.Session == null)
                    return false;
                var controlled = MyAPIGateway.Session.ControlledObject;
                if (controlled == null)
                    return false;
                return controlled.Entity is IMyShipController;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsInMenu()
        {
            try
            {
                if (MyAPIGateway.Gui == null)
                    return false;
                return MyAPIGateway.Gui.GetCurrentScreen != MyTerminalPageEnum.None;
            }
            catch
            {
                return false;
            }
        }

        private static void SetState(bool visible, string source, string detail)
        {
            _visible = visible;
            _hasState = true;

            if (!_hasLoggedState || visible != _lastLoggedVisible || !string.Equals(source, _lastLoggedSource, StringComparison.Ordinal))
            {
                _hasLoggedState = true;
                _lastLoggedVisible = visible;
                _lastLoggedSource = source;

                string msg = "MiniMap HUD " + (visible ? "VISIBLE: hiding vanilla ordinary GPS markers" : "HIDDEN: vanilla GPS markers shown")
                    + " [source=" + source + (string.IsNullOrEmpty(detail) ? "" : ", " + detail) + "]";
                Log(msg);
            }
        }

        public static void Log(string message)
        {
            try
            {
                MyLog.Default.WriteLineAndConsole("[MinimapGpsHide] " + message);
            }
            catch
            {
            }
        }

        private static void LogError(string where, Exception e)
        {
            try
            {
                int now = Environment.TickCount;
                string msg = where + ": " + e.GetType().Name + ": " + e.Message;
                if (string.Equals(msg, _lastError, StringComparison.Ordinal) && unchecked(now - _lastErrorTick) < ErrorThrottleMs)
                    return;
                _lastError = msg;
                _lastErrorTick = now;
                MyLog.Default.WriteLineAndConsole("[MinimapGpsHide] ERROR " + msg);
            }
            catch
            {
            }
        }
    }
}
