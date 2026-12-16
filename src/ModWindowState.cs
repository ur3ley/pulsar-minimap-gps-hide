using System;
using System.Reflection;
using Sandbox.Game.World;
using static MinimapGpsHide.ReflectionHelpers;

namespace MinimapGpsHide
{
    /// <summary>
    /// Detects open HUD windows from other mods that close themselves on Escape, so the
    /// HandleUnhandledInput prefix can suppress the vanilla pause/main menu for that one frame:
    ///  - MiniMap fork UniverseMap (via MiniMapEscape: mod message + reflection);
    ///  - Rich HUD Master / RichHudFramework (1965654081):
    ///      F2 toggles RichHudFramework.UI.Server.RichHudTerminal (MasterBinds.ToggleTerminal,
    ///      TerminalWindow.ToggleMenu). Open state: static RichHudTerminal._instance != null and
    ///      settingsMenu.Visible (public static Open property) OR RebindDialog.Open (popup).
    ///      Escape closes it in TerminalWindow via SharedBinds.Escape.NewPressed -> CloseMenu()
    ///      (BindManager.HandleInput in MySession.HandleInput, after HandleUnhandledInput).
    ///  - Text HUD API (758597413), UIFun:
    ///      F2 (while chat entry visible) opens PlayerMenuActive; F10+Alt opens AdminMenuActive;
    ///      mod dialogs use static FontTexture.ActiveDialog. Escape is handled in FontTexture.DialogProcess
    ///      on IsNewKeyReleased(Escape) (release frame) -> closes menu/dialog.
    ///      State: session component UIFun.ModUI -> FontUI (UIFun.FontTexture), fields
    ///      PlayerMenuActive / AdminMenuActive (private bool) and static ActiveDialog != null.
    /// Live reflection is best-effort; disabled/unloaded mods simply read as "not open".
    /// </summary>
    internal static class ModWindowState
    {
        private const string RichHudTerminalTypeName = "RichHudFramework.UI.Server.RichHudTerminal";
        private const string RichHudRebindTypeName = "RichHudFramework.UI.Server.RebindDialog";
        private const string TextHudComponentTypeName = "UIFun.ModUI";
        private const string TextHudFontTypeName = "UIFun.FontTexture";

        private const int PollIntervalMs = 200;
        private const int ErrorThrottleMs = 10000;

        private static object _lastSession;
        private static int _lastPollTick = int.MinValue / 2;
        private static bool _hasLogged;
        private static string _lastLoggedReason;
        private static Type _richTerminalType;
        private static Type _richRebindType;
        private static Type _textHudFontType;
        private static string _lastError;
        private static int _lastErrorTick = int.MinValue / 2;

        public struct OpenState
        {
            public bool MiniMapUniverseMap;
            public bool RichHudTerminal;
            public bool RichHudRebindDialog;
            public bool TextHudPlayerMenu;
            public bool TextHudAdminMenu;
            public bool TextHudDialog;
        }

        public static void Tick()
        {
            try
            {
                object session = MySession.Static;
                EnsureSession(session);
                if (session == null)
                {
                    LogTransition(null);
                    return;
                }
                int now = Environment.TickCount;
                if (unchecked(now - _lastPollTick) < PollIntervalMs)
                    return;
                _lastPollTick = now;
                string reason;
                IsAnyWindowOpen(session, out reason);
                LogTransition(reason);
            }
            catch (Exception e)
            {
                LogError("Tick", e);
            }
        }

        private static void EnsureSession(object session)
        {
            if (ReferenceEquals(session, _lastSession))
                return;
            _lastSession = session;
            _richTerminalType = null;
            _richRebindType = null;
            _textHudFontType = null;
            _lastPollTick = int.MinValue / 2;
            _hasLogged = false;
            _lastLoggedReason = null;
        }

        public static bool IsAnyWindowOpen(out string reason)
        {
            try
            {
                object session = MySession.Static;
                EnsureSession(session);
                return IsAnyWindowOpen(session, out reason);
            }
            catch (Exception e)
            {
                LogError("IsAnyWindowOpen", e);
                reason = null;
                return false;
            }
        }

        private static bool IsAnyWindowOpen(object session, out string reason)
        {
            reason = null;
            if (session == null)
                return false;

            OpenState state = new OpenState();
            try
            {
                state.MiniMapUniverseMap = MiniMapEscape.IsUniverseMapOpen();
            }
            catch
            {
            }
            try
            {
                ReadRichHudState(out state.RichHudTerminal, out state.RichHudRebindDialog);
            }
            catch
            {
            }
            try
            {
                ReadTextHudState(session, out state.TextHudPlayerMenu, out state.TextHudAdminMenu, out state.TextHudDialog);
            }
            catch
            {
            }

            reason = BuildReason(state);
            return reason != null;
        }

        internal static string BuildReason(OpenState state)
        {
            if (state.MiniMapUniverseMap)
                return "MiniMapUniverseMap";
            if (state.RichHudTerminal)
                return "RichHudTerminal";
            if (state.RichHudRebindDialog)
                return "RichHudRebindDialog";
            if (state.TextHudPlayerMenu)
                return "TextHudPlayerMenu";
            if (state.TextHudAdminMenu)
                return "TextHudAdminMenu";
            if (state.TextHudDialog)
                return "TextHudDialog";
            return null;
        }

        internal static string BuildReason(
            bool miniMapUniverseMap,
            bool richHudTerminal,
            bool richHudRebindDialog,
            bool textHudPlayerMenu,
            bool textHudAdminMenu,
            bool textHudDialog)
        {
            OpenState state = new OpenState
            {
                MiniMapUniverseMap = miniMapUniverseMap,
                RichHudTerminal = richHudTerminal,
                RichHudRebindDialog = richHudRebindDialog,
                TextHudPlayerMenu = textHudPlayerMenu,
                TextHudAdminMenu = textHudAdminMenu,
                TextHudDialog = textHudDialog,
            };
            return BuildReason(state);
        }

        private static void ReadRichHudState(out bool terminalOpen, out bool rebindOpen)
        {
            terminalOpen = false;
            rebindOpen = false;

            if (_richTerminalType == null)
                _richTerminalType = FindLoadedType(RichHudTerminalTypeName);
            Type terminalType = _richTerminalType;
            if (terminalType != null)
            {
                object instance = null;
                try
                {
                    FieldInfo instField = FindField(terminalType, "_instance");
                    if (instField != null)
                        instance = instField.GetValue(null);
                }
                catch
                {
                }

                if (instance != null)
                {
                    bool success;
                    bool open;
                    ReadRichHudTerminalInstance(instance, out success, out open);
                    if (success)
                        terminalOpen = open;
                    else
                    {
                        try
                        {
                            PropertyInfo openProp = terminalType.GetProperty("Open", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                            if (openProp != null)
                            {
                                object value = openProp.GetValue(null, null);
                                if (value is bool)
                                    terminalOpen = (bool)value;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }

            if (_richRebindType == null)
                _richRebindType = FindLoadedType(RichHudRebindTypeName);
            Type rebindType = _richRebindType;
            if (rebindType != null)
            {
                try
                {
                    PropertyInfo openProp = rebindType.GetProperty("Open", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (openProp != null)
                    {
                        object value = openProp.GetValue(null, null);
                        if (value is bool)
                            rebindOpen = (bool)value;
                    }
                }
                catch
                {
                }
            }
        }

        internal static void ReadRichHudTerminalInstance(object terminalInstance, out bool success, out bool open)
        {
            success = false;
            open = false;
            try
            {
                if (terminalInstance == null)
                    return;
                object settingsMenu = GetMemberValue(terminalInstance.GetType(), terminalInstance, "settingsMenu");
                if (settingsMenu == null)
                    return;
                object visible = GetMemberValue(settingsMenu.GetType(), settingsMenu, "Visible");
                if (visible is bool)
                {
                    open = (bool)visible;
                    success = true;
                }
            }
            catch
            {
                success = false;
            }
        }

        private static void ReadTextHudState(object session, out bool playerMenu, out bool adminMenu, out bool dialog)
        {
            playerMenu = false;
            adminMenu = false;
            dialog = false;

            object fontTexture = null;
            try
            {
                object modUi = FindSessionComponent(session, TextHudComponentTypeName, null);
                if (modUi != null)
                    fontTexture = GetMemberValue(modUi.GetType(), modUi, "FontUI");
            }
            catch
            {
            }

            if (fontTexture == null)
            {
                if (_textHudFontType == null)
                    _textHudFontType = FindLoadedType(TextHudFontTypeName);
                Type fontType = _textHudFontType;
                if (fontType != null)
                {
                    try
                    {
                        FieldInfo instField = FindField(fontType, "instance");
                        if (instField != null)
                            fontTexture = instField.GetValue(null);
                    }
                    catch
                    {
                    }
                }
            }

            if (fontTexture == null)
                return;

            bool success;
            ReadTextHudState(fontTexture, out success, out playerMenu, out adminMenu, out dialog);
            if (!success)
            {
                playerMenu = false;
                adminMenu = false;
                dialog = false;
            }
        }

        internal static void ReadTextHudState(object fontTexture, out bool success, out bool playerMenu, out bool adminMenu, out bool dialog)
        {
            success = false;
            playerMenu = false;
            adminMenu = false;
            dialog = false;
            try
            {
                if (fontTexture == null)
                    return;
                Type type = fontTexture.GetType();
                object player = GetMemberValue(type, fontTexture, "PlayerMenuActive");
                object admin = GetMemberValue(type, fontTexture, "AdminMenuActive");
                if (player is bool || admin is bool)
                {
                    playerMenu = player is bool && (bool)player;
                    adminMenu = admin is bool && (bool)admin;
                    success = true;
                }
                FieldInfo dialogField = FindField(type, "ActiveDialog");
                if (dialogField != null)
                {
                    dialog = dialogField.GetValue(null) != null;
                    success = true;
                }
            }
            catch
            {
                success = false;
            }
        }

        public static void LogSuppression(string reason, bool escapeNewPress, bool mainMenuNewPress)
        {
            MinimapVisibility.Log(
                "Suppressed vanilla Escape main menu: "
                + reason
                + " is open (escape="
                + escapeNewPress
                + ", mainMenu="
                + mainMenuNewPress
                + "); the mod handles Escape and closes its window"
            );
        }

        private static void LogTransition(string reason)
        {
            string value = reason ?? "none";
            if (_hasLogged && string.Equals(value, _lastLoggedReason, StringComparison.Ordinal))
                return;
            _hasLogged = true;
            _lastLoggedReason = value;
            MinimapVisibility.Log("Mod HUD window state: " + value);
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
