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
        private const int TypeSearchIntervalMs = 2000;
        private const int ComponentSearchIntervalMs = 2000;
        private const int ErrorThrottleMs = 10000;
        private const int NeverTick = int.MinValue / 2;

        private static object _lastSession;
        private static int _lastPollTick = NeverTick;
        private static bool _hasLogged;
        private static string _lastLoggedReason;
        private static Type _richTerminalType;
        private static Type _richRebindType;
        private static Type _textHudFontType;
        private static bool _richTerminalTypeSearched;
        private static bool _richRebindTypeSearched;
        private static bool _textHudFontTypeSearched;
        private static bool _textHudComponentSearched;
        private static int _lastRichTerminalTypeSearchTick = NeverTick;
        private static int _lastRichRebindTypeSearchTick = NeverTick;
        private static int _lastTextHudFontTypeSearchTick = NeverTick;
        private static object _textHudComponent;
        private static int _lastTextHudComponentSearchTick = NeverTick;
        private static Type _richTerminalMemberType;
        private static FieldInfo _richTerminalInstanceField;
        private static PropertyInfo _richTerminalOpenProperty;
        private static Type _richRebindMemberType;
        private static PropertyInfo _richRebindOpenProperty;
        private static Type _textHudComponentMemberType;
        private static MemberInfo _textHudFontUiMember;
        private static Type _textHudFontMemberType;
        private static FieldInfo _textHudFontInstanceField;
        private static Type _textHudStateType;
        private static MemberInfo _textHudPlayerMember;
        private static MemberInfo _textHudAdminMember;
        private static MemberInfo _textHudDialogMember;
        private static string _lastError;
        private static int _lastErrorTick = NeverTick;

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
            _richTerminalTypeSearched = false;
            _richRebindTypeSearched = false;
            _textHudFontTypeSearched = false;
            _textHudComponentSearched = false;
            _lastRichTerminalTypeSearchTick = NeverTick;
            _lastRichRebindTypeSearchTick = NeverTick;
            _lastTextHudFontTypeSearchTick = NeverTick;
            _textHudComponent = null;
            _lastTextHudComponentSearchTick = NeverTick;
            _richTerminalMemberType = null;
            _richTerminalInstanceField = null;
            _richTerminalOpenProperty = null;
            _richRebindMemberType = null;
            _richRebindOpenProperty = null;
            _textHudComponentMemberType = null;
            _textHudFontUiMember = null;
            _textHudFontMemberType = null;
            _textHudFontInstanceField = null;
            _textHudStateType = null;
            _textHudPlayerMember = null;
            _textHudAdminMember = null;
            _textHudDialogMember = null;
            _lastPollTick = NeverTick;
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

            int now = Environment.TickCount;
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
                ReadRichHudState(now, out state.RichHudTerminal, out state.RichHudRebindDialog);
            }
            catch
            {
            }
            try
            {
                ReadTextHudState(session, now, out state.TextHudPlayerMenu, out state.TextHudAdminMenu, out state.TextHudDialog);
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

        /// <summary>
        /// Finds/refreshes a script-mod type at most once per TypeSearchIntervalMs.
        /// Returns true when the cached type changed (including found/cleared).
        /// </summary>
        private static bool RefreshTypeIfDue(ref Type current, ref bool searched, ref int lastSearchTick,
            string typeName, int now, string label)
        {
            if (searched && unchecked(now - lastSearchTick) < TypeSearchIntervalMs)
                return false;
            searched = true;
            lastSearchTick = now;
            Type found = FindLoadedType(typeName);
            if (ReferenceEquals(found, current))
                return false;
            current = found;
            if (found != null)
                MinimapVisibility.Log("Found " + label + " type: " + found.FullName);
            return true;
        }

        private static bool ReadRichTerminalState(Type terminalType, out bool confirmed)
        {
            confirmed = false;
            if (terminalType == null)
                return false;
            if (!ReferenceEquals(_richTerminalMemberType, terminalType))
            {
                _richTerminalMemberType = terminalType;
                _richTerminalInstanceField = FindField(terminalType, "_instance");
                _richTerminalOpenProperty = terminalType.GetProperty(
                    "Open",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
                );
            }

            object instance = null;
            try
            {
                if (_richTerminalInstanceField != null)
                    instance = _richTerminalInstanceField.GetValue(null);
            }
            catch
            {
            }

            bool open = false;
            if (instance != null)
            {
                bool success;
                ReadRichHudTerminalInstance(instance, out success, out open);
                if (success)
                {
                    confirmed = true;
                    return open;
                }
                open = false;
            }

            // Fallback to the public static Open property when no instance is available
            // or the instance layout could not be read.
            try
            {
                if (_richTerminalOpenProperty != null)
                {
                    object value = _richTerminalOpenProperty.GetValue(null, null);
                    if (value is bool)
                        open = (bool)value;
                }
            }
            catch
            {
            }
            return open;
        }

        private static bool ReadRichRebindState(Type rebindType, out bool confirmed)
        {
            confirmed = false;
            if (rebindType == null)
                return false;
            if (!ReferenceEquals(_richRebindMemberType, rebindType))
            {
                _richRebindMemberType = rebindType;
                _richRebindOpenProperty = rebindType.GetProperty(
                    "Open",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
                );
            }
            try
            {
                if (_richRebindOpenProperty != null)
                {
                    object value = _richRebindOpenProperty.GetValue(null, null);
                    if (value is bool)
                    {
                        bool open = (bool)value;
                        confirmed = open;
                        return open;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static void ReadRichHudState(int now, out bool terminalOpen, out bool rebindOpen)
        {
            terminalOpen = false;
            rebindOpen = false;

            bool terminalConfirmed = false;
            if (_richTerminalType != null)
            {
                bool confirmed;
                terminalOpen = ReadRichTerminalState(_richTerminalType, out confirmed);
                terminalConfirmed = confirmed;
            }
            if (!terminalConfirmed
                && RefreshTypeIfDue(ref _richTerminalType, ref _richTerminalTypeSearched,
                    ref _lastRichTerminalTypeSearchTick, RichHudTerminalTypeName, now, "RichHudTerminal"))
            {
                if (_richTerminalType != null)
                {
                    bool confirmed;
                    terminalOpen = ReadRichTerminalState(_richTerminalType, out confirmed);
                }
                else
                {
                    terminalOpen = false;
                }
            }

            bool rebindConfirmed = false;
            if (_richRebindType != null)
            {
                bool confirmed;
                rebindOpen = ReadRichRebindState(_richRebindType, out confirmed);
                rebindConfirmed = confirmed;
            }
            if (!rebindConfirmed
                && RefreshTypeIfDue(ref _richRebindType, ref _richRebindTypeSearched,
                    ref _lastRichRebindTypeSearchTick, RichHudRebindTypeName, now, "RichHudRebindDialog"))
            {
                if (_richRebindType != null)
                {
                    bool confirmed;
                    rebindOpen = ReadRichRebindState(_richRebindType, out confirmed);
                }
                else
                {
                    rebindOpen = false;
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

        private static void ReadTextHudState(object session, int now, out bool playerMenu, out bool adminMenu, out bool dialog)
        {
            playerMenu = false;
            adminMenu = false;
            dialog = false;

            object fontTexture = null;
            object modUi = null;
            try
            {
                modUi = _textHudComponent;
                if (modUi == null
                    && (!_textHudComponentSearched || unchecked(now - _lastTextHudComponentSearchTick) >= ComponentSearchIntervalMs))
                {
                    _textHudComponentSearched = true;
                    _lastTextHudComponentSearchTick = now;
                    _textHudComponent = FindSessionComponent(session, TextHudComponentTypeName, null);
                    modUi = _textHudComponent;
                }
                if (modUi != null)
                {
                    Type modUiType = modUi.GetType();
                    if (!ReferenceEquals(_textHudComponentMemberType, modUiType))
                    {
                        _textHudComponentMemberType = modUiType;
                        _textHudFontUiMember = ResolveReadableMember(modUiType, "FontUI");
                    }
                    fontTexture = ReadMember(_textHudFontUiMember, modUi);
                }
            }
            catch
            {
            }

            if (fontTexture == null)
            {
                // Prefer the FontTexture type from the live UIFun.ModUI component's assembly:
                // script assemblies are rebuilt every session and older ones stay loaded.
                Type fontType = null;
                if (modUi != null)
                {
                    try
                    {
                        fontType = modUi.GetType().Assembly.GetType(TextHudFontTypeName, false);
                    }
                    catch
                    {
                    }
                }
                if (fontType == null)
                {
                    RefreshTypeIfDue(ref _textHudFontType, ref _textHudFontTypeSearched,
                        ref _lastTextHudFontTypeSearchTick, TextHudFontTypeName, now, "TextHUD FontTexture");
                    fontType = _textHudFontType;
                }
                if (fontType != null)
                {
                    if (!ReferenceEquals(_textHudFontMemberType, fontType))
                    {
                        _textHudFontMemberType = fontType;
                        _textHudFontInstanceField = FindField(fontType, "instance");
                    }
                    try
                    {
                        if (_textHudFontInstanceField != null)
                            fontTexture = _textHudFontInstanceField.GetValue(null);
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
                if (!ReferenceEquals(_textHudStateType, type))
                {
                    _textHudStateType = type;
                    _textHudPlayerMember = ResolveReadableMember(type, "PlayerMenuActive");
                    _textHudAdminMember = ResolveReadableMember(type, "AdminMenuActive");
                    _textHudDialogMember = ResolveReadableMember(type, "ActiveDialog");
                }
                object player = ReadMember(_textHudPlayerMember, fontTexture);
                object admin = ReadMember(_textHudAdminMember, fontTexture);
                if (player is bool || admin is bool)
                {
                    playerMenu = player is bool && (bool)player;
                    adminMenu = admin is bool && (bool)admin;
                    success = true;
                }
                if (_textHudDialogMember != null)
                {
                    dialog = ReadMember(_textHudDialogMember, fontTexture) != null;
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

        private static object ReadMember(MemberInfo member, object instance)
        {
            if (member == null)
                return null;
            try
            {
                FieldInfo field = member as FieldInfo;
                if (field != null)
                    return field.IsStatic ? field.GetValue(null) : field.GetValue(instance);
                PropertyInfo prop = member as PropertyInfo;
                if (prop != null && prop.CanRead && prop.GetIndexParameters().Length == 0)
                {
                    MethodInfo getter = prop.GetGetMethod(true);
                    if (getter != null && getter.IsStatic)
                        return prop.GetValue(null, null);
                    return prop.GetValue(instance, null);
                }
            }
            catch
            {
            }
            return null;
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
