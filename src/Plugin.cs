using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.Screens.Helpers;
using VRage.Input;
using VRage.Plugins;

namespace MinimapGpsHide
{
    /// <summary>
    /// Client-side Pulsar plugin, designed primarily for SE MiniMap (RADAR) - GPS Inbox and Tracking Fork
    /// (Workshop 3857123420, our fork): hides ordinary vanilla HUD GPS so they do not duplicate the fork HUD minimap.
    /// Compatible with GPS Folders (SE-GpsFolders) and GPS Distance Helper - GPS Folders Compatible (3856912495):
    /// they store folders/distance in MyGps.Description, which this plugin never reads or modifies.
    /// 1) Default mode (Always): ordinary vanilla HUD GPS markers (ContractId == 0 && !IsObjective)
    ///    are never shown in the normal HUD; objectives/contracts stay vanilla.
    /// 2) Persists and restores the vanilla H-key signal display mode
    ///    (MyHudMarkerRender.SignalDisplayMode: DefaultMode/FullDisplay/NoNames/Off),
    ///    which the game itself does not save across restarts.
    /// </summary>
    public class Plugin : IPlugin, IDisposable
    {
        public const string Name = "MinimapGpsHide";

        private Harmony _harmony;
        private bool _patched;
        private bool _subscribedEscapeChannel;
        private bool _subscribedVanillaGpsChannel;
        private bool _subscribedMouseLockChannel;
        private bool _subscribedJumpDriveChannel;

        public void Init(object gameInstance)
        {
            try
            {
                string pluginDir = null;
                try
                {
                    pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                }
                catch
                {
                }
                PluginConfig.Load(pluginDir);
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("ERROR in Init (config): " + e.Message);
            }

            try
            {
                _harmony = new Harmony(Name);
            }
            catch (Exception e)
            {
                _harmony = null;
                MinimapVisibility.Log("ERROR in Init (Harmony): " + e.Message);
            }

            PatchAddGps();
            PatchChangeSignalMode();
            PatchHandleUnhandledInput();

            // Patch 4: suppress game camera/turret/searchlight/third-person wheel zoom while
            // the MiniMap fork's global map is open (raw wheel paths bypass input controls).
            try
            {
                PatchNoWheelZoom("Sandbox.Game.Entities.MyCameraBlock", "ChangeZoom", new Type[] { typeof(int) });
                PatchNoWheelZoom("Sandbox.Game.Entities.MyCameraBlock", "ChangeZoomPrecise", new Type[] { typeof(float) });
                PatchNoWheelZoom("Sandbox.Game.Weapons.MyLargeTurretBase", "ChangeZoom", new Type[] { typeof(int) });
                PatchNoWheelZoom("Sandbox.Game.Weapons.MyLargeTurretBase", "ChangeZoomPrecise", new Type[] { typeof(float) });
                PatchNoWheelZoom("SpaceEngineers.Game.Entities.Blocks.MySearchlight", "ChangeZoom", new Type[] { typeof(int) });
                PatchNoWheelZoom("SpaceEngineers.Game.Entities.Blocks.MySearchlight", "ChangeZoomPrecise", new Type[] { typeof(float) });
                PatchNoWheelZoom("Sandbox.Engine.Utils.MyThirdPersonSpectator", "UpdateZoom", Type.EmptyTypes);
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("ERROR: zoom patches failed: " + e.Message);
            }

            // Patch 5 (v1.7): universal mouse camera/head/orbit/turret rotation suppression
            // while the MiniMap fork's global map is open, coordinated with fork v1.5.66+.
            InitMouseCameraLock();

            // Subscribe to MiniMapTacticalState mod message channel (fork v1.5.17+).
            try
            {
                _subscribedEscapeChannel = MiniMapEscape.Subscribe();
            }
            catch (Exception e)
            {
                _subscribedEscapeChannel = false;
                MinimapVisibility.Log("ERROR: MiniMap UniverseMap channel subscribe failed: " + e.Message);
            }
            MinimapVisibility.Log(
                _subscribedEscapeChannel
                    ? "Subscribed to MiniMap UniverseMap state channel " + MiniMapEscape.UniverseMapStateChannel
                    : "WARN: failed to subscribe to MiniMap UniverseMap state channel; using reflection fallback"
            );

            // Subscribe to MiniMap ShowVanillaGps channel (fork v1.5.59+).
            try
            {
                _subscribedVanillaGpsChannel = MiniMapVanillaGps.Subscribe();
            }
            catch (Exception e)
            {
                _subscribedVanillaGpsChannel = false;
                MinimapVisibility.Log("ERROR: MiniMap ShowVanillaGps channel subscribe failed: " + e.Message);
            }
            MinimapVisibility.Log(
                _subscribedVanillaGpsChannel
                    ? "Subscribed to MiniMap ShowVanillaGps channel " + MiniMapVanillaGps.ShowVanillaGpsChannel
                    : "WARN: failed to subscribe to MiniMap ShowVanillaGps channel; using reflection fallback"
            );

            // Subscribe to MiniMap Jump Drive target channel (fork v1.5.69+).
            try
            {
                _subscribedJumpDriveChannel = JumpDriveTarget.Subscribe();
            }
            catch (Exception e)
            {
                _subscribedJumpDriveChannel = false;
                MinimapVisibility.Log("ERROR: MiniMap Jump Drive target channel subscribe failed: " + e.Message);
            }
            if (!_subscribedJumpDriveChannel)
                MinimapVisibility.Log("WARN: failed to subscribe to MiniMap Jump Drive target channel " + JumpDriveTarget.RequestChannel);

            MinimapVisibility.Log(
                "Initialized; hideMode="
                + GpsFilter.Mode
                + "; savedSignalDisplayMode="
                + (SignalModePersistence.SavedMode >= 0
                    ? SignalModePersistence.ModeName(SignalModePersistence.SavedMode) + " (" + SignalModePersistence.SavedMode + ")"
                    : "unset")
            );
        }

        private void PatchAddGps()
        {
            try
            {
                if (_harmony == null)
                    return;
                // Patch 1: suppress vanilla ordinary GPS markers.
                MethodInfo addGpsTarget = AccessTools.Method("Sandbox.Game.GUI.HudViewers.MyHudMarkerRender:AddGPS");
                if (addGpsTarget == null)
                {
                    MinimapVisibility.Log("ERROR: target Sandbox.Game.GUI.HudViewers.MyHudMarkerRender.AddGPS not found; GPS hiding inactive");
                    return;
                }
                ParameterInfo[] parameters = addGpsTarget.GetParameters();
                if (parameters.Length != 1)
                {
                    MinimapVisibility.Log("ERROR: unexpected AddGPS signature: " + addGpsTarget + "; GPS hiding inactive");
                    return;
                }
                MethodInfo prefixMethod = AccessTools.Method(typeof(Plugin), nameof(AddGpsPrefix));
                if (prefixMethod == null)
                    return;
                _harmony.Patch(addGpsTarget, prefix: new HarmonyMethod(prefixMethod));
                _patched = true;
                MinimapVisibility.Log(
                    "Harmony prefix installed on "
                    + addGpsTarget.DeclaringType.FullName
                    + "."
                    + addGpsTarget.Name
                    + "("
                    + parameters[0].ParameterType.FullName
                    + ")"
                );
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("ERROR: AddGPS patch failed: " + e.Message);
            }
        }

        private void PatchChangeSignalMode()
        {
            try
            {
                if (_harmony == null)
                    return;
                // Patch 2: save vanilla H signal mode immediately when ChangeSignalMode runs.
                MethodInfo changeSignalTarget = AccessTools.Method("Sandbox.Game.GUI.HudViewers.MyHudMarkerRender:ChangeSignalMode");
                if (changeSignalTarget == null)
                {
                    MinimapVisibility.Log("WARN: MyHudMarkerRender.ChangeSignalMode not found; H mode will be tracked by polling only");
                    return;
                }
                MethodInfo postfixMethod = AccessTools.Method(typeof(Plugin), nameof(ChangeSignalModePostfix));
                if (postfixMethod == null)
                    return;
                _harmony.Patch(changeSignalTarget, postfix: new HarmonyMethod(postfixMethod));
                MinimapVisibility.Log("Harmony postfix installed on " + changeSignalTarget.DeclaringType.FullName + "." + changeSignalTarget.Name + "()");
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("ERROR: ChangeSignalMode patch failed: " + e.Message);
            }
        }

        private void PatchHandleUnhandledInput()
        {
            try
            {
                if (_harmony == null)
                    return;
                // Patch 3: when MiniMap fork's UniverseMap is open, suppress vanilla Escape -> main menu
                // for that frame; the mod still receives raw Escape and closes the map itself.
                MethodInfo unhandledInputTarget = AccessTools.Method("Sandbox.Game.Gui.MyGuiScreenGamePlay:HandleUnhandledInput");
                if (unhandledInputTarget == null)
                {
                    MinimapVisibility.Log("WARN: MyGuiScreenGamePlay.HandleUnhandledInput not found; Escape suppression inactive");
                    return;
                }
                ParameterInfo[] inputParams = unhandledInputTarget.GetParameters();
                if (inputParams.Length != 1 || inputParams[0].ParameterType != typeof(bool))
                {
                    MinimapVisibility.Log("WARN: unexpected HandleUnhandledInput signature: " + unhandledInputTarget + "; Escape suppression inactive");
                    return;
                }
                MethodInfo escapePrefix = AccessTools.Method(typeof(Plugin), nameof(HandleUnhandledInputPrefix));
                if (escapePrefix == null)
                    return;
                _harmony.Patch(unhandledInputTarget, prefix: new HarmonyMethod(escapePrefix));
                MinimapVisibility.Log("Harmony prefix installed on " + unhandledInputTarget.DeclaringType.FullName + "." + unhandledInputTarget.Name + "(bool)");
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("ERROR: HandleUnhandledInput patch failed: " + e.Message);
            }
        }

        private void InitMouseCameraLock()
        {
            try
            {
                if (_harmony == null)
                    return;
                if (!MouseCameraLock.Install(_harmony))
                {
                    MinimapVisibility.Log("WARN: universal mouse camera lock not installed; mod fallback stays active");
                    return;
                }
                try
                {
                    _subscribedMouseLockChannel = MouseCameraLock.Subscribe();
                }
                catch (Exception e)
                {
                    _subscribedMouseLockChannel = false;
                    MinimapVisibility.Log("WARN: mouse camera lock handshake subscribe failed: " + e.Message);
                }
                if (!_subscribedMouseLockChannel)
                {
                    MinimapVisibility.Log("WARN: mouse camera lock patched but handshake channel subscription failed; mod fallback stays active");
                }
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("ERROR: mouse camera lock init failed: " + e.Message);
            }
        }

        public void Dispose()
        {
            if (_subscribedMouseLockChannel)
            {
                MouseCameraLock.Unsubscribe();
                _subscribedMouseLockChannel = false;
            }
            if (_subscribedEscapeChannel)
            {
                MiniMapEscape.Unsubscribe();
                _subscribedEscapeChannel = false;
            }
            if (_subscribedVanillaGpsChannel)
            {
                MiniMapVanillaGps.Unsubscribe();
                _subscribedVanillaGpsChannel = false;
            }
            if (_subscribedJumpDriveChannel)
            {
                JumpDriveTarget.Unsubscribe();
                _subscribedJumpDriveChannel = false;
            }
            if (_harmony != null)
            {
                try
                {
                    // Remove only our own patches (our Harmony id), never other plugins' patches.
                    _harmony.UnpatchAll(_harmony.Id);
                }
                catch
                {
                }
            }
            _harmony = null;
            _patched = false;
        }

        public void Update()
        {
            try
            {
                SignalModePersistence.Tick();
                MiniMapEscape.Tick();
                MouseCameraLock.Tick();
                MiniMapVanillaGps.Tick();
                JumpDriveTarget.Tick();
                ModWindowState.Tick();
                if (_patched && GpsFilter.Mode == GpsHideMode.OnlyWhenMapsVisible)
                {
                    MinimapVisibility.Tick();
                    TacMapVisibility.Tick();
                }
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("ERROR in Update: " + e.Message);
            }
        }

        private void PatchNoWheelZoom(string typeName, string methodName, Type[] parameters)
        {
            try
            {
                if (_harmony == null)
                    return;
                Type type = AccessTools.TypeByName(typeName);
                if (type == null)
                {
                    MinimapVisibility.Log("WARN: zoom patch target type not found: " + typeName + "." + methodName);
                    return;
                }
                MethodInfo target = AccessTools.Method(type, methodName, parameters);
                if (target == null)
                {
                    MinimapVisibility.Log("WARN: zoom patch target method not found: " + typeName + "." + methodName);
                    return;
                }
                MethodInfo prefix = AccessTools.Method(typeof(Plugin), nameof(SuppressWheelZoomPrefix));
                if (prefix == null)
                    return;
                _harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                MinimapVisibility.Log("Harmony prefix installed on " + type.FullName + "." + methodName + " (wheel zoom blocked while MiniMap map open)");
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("WARN: failed to patch zoom target " + typeName + "." + methodName + ": " + e.Message);
            }
        }

        // Returns false (skip original zoom method) while the MiniMap global map is open.
        private static bool SuppressWheelZoomPrefix()
        {
            try
            {
                return !MiniMapEscape.IsUniverseMapOpen();
            }
            catch
            {
                return true;
            }
        }

        // Harmony prefix on MyHudMarkerRender.AddGPS(MyGps gps).
        // Return false to skip the original method (no vanilla POI is created for this GPS).
        private static bool AddGpsPrefix(MyGps gps)
        {
            try
            {
                if (gps == null)
                    return true;

                // Mod toggle "Show vanilla GPS markers" (MiniMap fork v1.5.59+): skip hiding
                // entirely while enabled; H (SignalDisplayMode) still works normally.
                if (MiniMapVanillaGps.IsShowVanillaGps())
                    return true;

                GpsHideMode mode = GpsFilter.Mode;
                bool minimapVisible = false;
                bool tacMapActive = false;
                if (mode == GpsHideMode.OnlyWhenMapsVisible)
                {
                    minimapVisible = MinimapVisibility.IsVisible();
                    tacMapActive = TacMapVisibility.IsActive();
                }

                // Objectives/contracts are never suppressed here; they still obey the restored
                // vanilla SignalDisplayMode (e.g. Off hides them, AlwaysVisible works in vanilla modes).
                if (GpsFilter.ShouldSuppress(gps.IsObjective, gps.ContractId, minimapVisible, tacMapActive, mode))
                    return false;

                return true;
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("ERROR in AddGpsPrefix: " + e.Message);
                return true; // fail open: keep vanilla marker
            }
        }

        // Harmony postfix on MyHudMarkerRender.ChangeSignalMode().
        private static void ChangeSignalModePostfix()
        {
            SignalModePersistence.OnSignalModeChanged();
        }

        // Harmony prefix on MyGuiScreenGamePlay.HandleUnhandledInput(bool).
        // Only swallows the raw Escape / MAIN_MENU press while the fork's UniverseMap is open;
        // returns true for every other frame/state so vanilla handling is untouched.
        private static bool HandleUnhandledInputPrefix()
        {
            try
            {
                IMyInput input = MyInput.Static;
                if (input == null)
                    return true;

                bool escape = input.IsNewKeyPressed(MyKeys.Escape);
                bool mainMenu = input.IsNewGameControlPressed(Sandbox.Game.MyControlsSpace.MAIN_MENU);
                if (!escape && !mainMenu)
                    return true;

                string windowReason;
                if (!ModWindowState.IsAnyWindowOpen(out windowReason))
                    return true;

                ModWindowState.LogSuppression(windowReason, escape, mainMenu);
                return false;
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("ERROR in HandleUnhandledInputPrefix: " + e.Message);
                return true; // fail open: normal vanilla Escape handling
            }
        }
    }
}
