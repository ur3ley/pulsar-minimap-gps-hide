using System;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Input;
using VRageMath;

namespace MinimapGpsHide
{
    /// <summary>
    /// v1.7: universal suppression of mouse-driven camera/head/orbit/turret rotation while
    /// the MiniMap fork's global map (UniverseMap) is open.
    ///
    /// Every gameplay look path reads the mouse through VRage.Input.MyInputExtensions:
    ///   GetRotation(IMyInput)          - MyCockpit.Rotate (first/third person seats),
    ///                                    MyCharacter.Rotate, camera blocks, turrets,
    ///                                    searchlights, MyGuiScreenGamePlay.MoveAndRotatePlayerOrCamera,
    ///                                    MyDX9Gui.HandleInputAfterSimulation, spectator camera.
    ///   GetLookAroundRotation(IMyInput) - Alt free-look / joystick-as-mouse path.
    /// Both methods return (mouse * 0.075 + keyboard/joystick controls) * 9.
    /// Postfixes subtract only the mouse part - (GetMouseYForGamePlayF, GetMouseXForGamePlayF) * 0.675 -
    /// while the map is open, so keyboard rotation/ship controls stay active and the map still
    /// receives raw cursor movement, clicks and wheel through the mod's own input handlers.
    ///
    /// Safety handshake with MiniMap fork v1.5.66+ (mod message channels 85624360123/85624360124):
    /// the mod disables its older compensating calls (extra MoveAndRotate mouse subtraction and
    /// seat head-angle pre-offset) only while this plugin reports that its patches are installed
    /// and its postfixes are active. With an older mod, or if a Harmony target is missing, the
    /// plugin leaves input untouched and the mod keeps its previous fallback behaviour.
    /// </summary>
    internal static class MouseCameraLock
    {
        public const long PluginStatusChannel = 85624360123L; // plugin -> mod: bool mouse lock active
        public const long ModReadyChannel = 85624360124L;     // mod -> plugin: bool ready to cooperate
        internal const float MouseRotationScale = 0.675f;     // 0.075 * 9, same as MyInputExtensions

        private static readonly Action<object> ReadyHandler = OnModReady;

        private static Harmony _harmony;
        private static bool _patchesInstalled;
        private static volatile bool _modReady;
        private static bool _subscribed;
        private static bool _loggedActive;
        private static object _lastSession;
        private static object _readySession;
        // Sentinel for ready=true received before MySession.Static exists.
        private static readonly object PendingSession = new object();

        public static bool IsInstalled
        {
            get { return _patchesInstalled; }
        }

        public static bool IsModReady
        {
            get { return _modReady; }
        }

        /// <summary>True only when the mod cooperates and the map is actually open.</summary>
        public static bool ShouldSuppressInput(bool patchesInstalled, bool modReady, bool mapOpen)
        {
            return patchesInstalled && modReady && mapOpen;
        }

        /// <summary>Subtracts the mouse-look part from a GetRotation-style vector (keeps keyboard/joystick).</summary>
        internal static Vector2 StripMouseContribution(Vector2 rotation, float mouseY, float mouseX)
        {
            return rotation - new Vector2(mouseY, mouseX) * MouseRotationScale;
        }

        public static bool Install(Harmony harmony)
        {
            _harmony = harmony;
            bool ok = true;
            ok &= PatchRotationMethod("GetRotation", nameof(GetRotationPostfix));
            ok &= PatchRotationMethod("GetLookAroundRotation", nameof(GetLookAroundRotationPostfix));
            _patchesInstalled = ok;
            return ok;
        }

        private static bool PatchRotationMethod(string methodName, string postfixName)
        {
            try
            {
                Type extensions = AccessTools.TypeByName("VRage.Input.MyInputExtensions");
                if (extensions == null)
                {
                    MinimapVisibility.Log("WARN: mouse lock target type VRage.Input.MyInputExtensions not found; " + methodName + " not patched");
                    return false;
                }
                MethodInfo target = AccessTools.Method(extensions, methodName, new Type[] { typeof(VRage.Input.IMyInput) });
                if (target == null)
                {
                    MinimapVisibility.Log("WARN: mouse lock target VRage.Input.MyInputExtensions." + methodName + "(IMyInput) not found");
                    return false;
                }
                MethodInfo postfix = AccessTools.Method(typeof(MouseCameraLock), postfixName);
                if (postfix == null)
                {
                    MinimapVisibility.Log("WARN: mouse lock postfix " + postfixName + " not found");
                    return false;
                }
                _harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                MinimapVisibility.Log(
                    "Harmony postfix installed on " + target.DeclaringType.FullName + "." + methodName
                    + "(IMyInput) (mouse look suppressed while MiniMap map open)"
                );
                return true;
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("WARN: failed to patch " + methodName + ": " + e.Message);
                return false;
            }
        }

        public static bool Subscribe()
        {
            try
            {
                MyAPIUtilities utilities = MyAPIUtilities.Static;
                if (utilities == null)
                    return false;
                utilities.RegisterMessageHandler(ModReadyChannel, ReadyHandler);
                _subscribed = true;
                // Report the actual effective state (not ready during Init until the mod says ready).
                SendStatus(_modReady && _patchesInstalled);
                return true;
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("WARN: failed to subscribe to mod mouse-lock channel " + ModReadyChannel + ": " + e.Message);
                return false;
            }
        }

        public static void Unsubscribe()
        {
            try
            {
                MyAPIUtilities utilities = MyAPIUtilities.Static;
                if (utilities != null)
                {
                    if (_patchesInstalled)
                        utilities.SendModMessage(PluginStatusChannel, (object)false);
                    if (_subscribed)
                        utilities.UnregisterMessageHandler(ModReadyChannel, ReadyHandler);
                }
            }
            catch
            {
            }
            _subscribed = false;
            _modReady = false;
            _loggedActive = false;
            _lastSession = null;
            _readySession = null;
            _patchesInstalled = false;
        }

        /// <summary>Called every frame from Plugin.Update; resets handshake state on session change.</summary>
        public static void Tick()
        {
            try
            {
                ApplySession(MySession.Static);
            }
            catch
            {
            }
        }

        /// <summary>
        /// Applies a session transition. Keeps mod-ready when the mod sent ready=true in this
        /// same new session before the first plugin Tick (BeforeStart runs during MySession.Load),
        /// otherwise resets handshake state and tells the mod so it re-enables its legacy fallback.
        /// </summary>
        internal static void ApplySession(object session)
        {
            if (ReferenceEquals(session, _lastSession))
                return;
            bool pendingReady = session != null && ReferenceEquals(_readySession, PendingSession);
            bool keepReady = session != null
                && _readySession != null
                && (ReferenceEquals(_readySession, session) || pendingReady);
            bool wasReady = _modReady;
            bool wasActive = _loggedActive;
            _lastSession = session;
            _loggedActive = false;
            if (keepReady)
            {
                if (pendingReady)
                    _readySession = session;
                if (wasActive)
                    MinimapVisibility.Log("Session changed; mouse camera lock handshake kept for the current session");
                return;
            }
            _modReady = false;
            _readySession = null;
            if (wasReady || wasActive)
                MinimapVisibility.Log("Session changed, resetting mouse camera lock handshake state");
            if (wasReady || _patchesInstalled)
                SendStatus(false);
        }

        private static void SendStatus(bool active)
        {
            try
            {
                MyAPIUtilities utilities = MyAPIUtilities.Static;
                if (utilities != null)
                    utilities.SendModMessage(PluginStatusChannel, (object)active);
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("WARN: failed to send mouse-lock status: " + e.Message);
            }
        }

        private static void OnModReady(object payload)
        {
            try
            {
                if (!(payload is bool))
                    return;
                bool ready = (bool)payload;
                bool was = _modReady;
                _modReady = ready;
                _readySession = ready ? (MySession.Static ?? PendingSession) : null;
                if (ready)
                {
                    if (!was)
                    {
                        MinimapVisibility.Log(
                            "MiniMap fork handshake: mod ready; universal mouse camera lock enabled (channels "
                            + PluginStatusChannel + "/" + ModReadyChannel + ")"
                        );
                        if (!_patchesInstalled)
                            MinimapVisibility.Log("WARN: mod ready but mouse lock patches are not installed; reporting inactive status to mod");
                    }
                }
                else if (was)
                {
                    MinimapVisibility.Log("MiniMap fork handshake: mod no longer ready; mouse camera lock fallback");
                }
                // Always report the effective state so the mod enables its legacy compensation
                // whenever the plugin cannot actually suppress mouse rotation (patches missing or mod not ready).
                SendStatus(_modReady && _patchesInstalled);
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("WARN: OnModReady failed: " + e.Message);
            }
        }

        private static bool IsActiveForInput()
        {
            try
            {
                bool mapOpen = _patchesInstalled && _modReady && MiniMapEscape.IsUniverseMapOpen();
                bool active = ShouldSuppressInput(_patchesInstalled, _modReady, mapOpen);
                if (active != _loggedActive)
                {
                    _loggedActive = active;
                    MinimapVisibility.Log("Universal mouse camera lock: " + (active ? "ACTIVE" : "off"));
                }
                return active;
            }
            catch
            {
                return false;
            }
        }

        private static void GetRotationPostfix(VRage.Input.IMyInput self, ref Vector2 __result)
        {
            SubtractMouse(self, ref __result);
        }

        private static void GetLookAroundRotationPostfix(VRage.Input.IMyInput self, ref Vector2 __result)
        {
            SubtractMouse(self, ref __result);
        }

        private static void SubtractMouse(VRage.Input.IMyInput self, ref Vector2 result)
        {
            try
            {
                if (self == null || !IsActiveForInput())
                    return;
                float mouseY = self.GetMouseYForGamePlayF();
                float mouseX = self.GetMouseXForGamePlayF();
                result = StripMouseContribution(result, mouseY, mouseX);
            }
            catch
            {
                // Fail open: leave vanilla rotation untouched on any error.
            }
        }
    }
}
