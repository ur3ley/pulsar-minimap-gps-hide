using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;

internal static class TestRunner
{
    private static int _failed;
    private static int _passed;

    // Mock of TacMap's HoloMapSession fields used by TacMapVisibility.EvaluateComponentState.
    private sealed class FakeTacMapComponent
    {
        private bool _largeMapOpen;
        private bool _hudLargeMapCovering;

        public FakeTacMapComponent(bool largeMapOpen, bool hudLargeMapCovering)
        {
            _largeMapOpen = largeMapOpen;
            _hudLargeMapCovering = hudLargeMapCovering;
        }
    }

    // Mocks for MiniMap.MiniMap -> UniverseMap.IsActive reflection.
    private sealed class FakeUniverseMap
    {
        public bool IsActive;
    }

    private sealed class FakeMiniMapComponent
    {
        public FakeUniverseMap UniverseMap;

        public FakeMiniMapComponent(bool active)
        {
            UniverseMap = new FakeUniverseMap { IsActive = active };
        }
    }

    private sealed class FakeEmptyComponent
    {
    }

    // Mocks for MiniMap.MiniMap -> SaveDataBasic.ShowVanillaGps reflection.
    private sealed class FakeVanillaGpsSaveData
    {
        public bool ShowVanillaGps;
    }

    private sealed class FakeVanillaGpsComponent
    {
        public FakeVanillaGpsSaveData SaveDataBasic;

        public FakeVanillaGpsComponent(bool show)
        {
            SaveDataBasic = new FakeVanillaGpsSaveData { ShowVanillaGps = show };
        }
    }

    private sealed class FakeEmptyVanillaGpsComponent
    {
    }

    // Mocks for Rich HUD Master terminal window state (settingsMenu.Visible).
    private sealed class FakeRichSettings
    {
        public bool Visible { get; set; }
    }

    private sealed class FakeRichTerminal
    {
        private readonly FakeRichSettings settingsMenu;

        public FakeRichTerminal(bool visible)
        {
            settingsMenu = new FakeRichSettings { Visible = visible };
        }
    }

    // Mocks for Text HUD API FontTexture menu/dialog state.
    private sealed class FakeTextHud
    {
        private bool PlayerMenuActive;
        private bool AdminMenuActive;
        private static object ActiveDialog;

        public FakeTextHud(bool player, bool admin, bool dialog)
        {
            PlayerMenuActive = player;
            AdminMenuActive = admin;
            ActiveDialog = dialog ? new object() : null;
        }
    }

    private sealed class FakeEmptyTextHud
    {
    }

    // Stale RichHud terminal stand-in without _instance/Open: revalidation must replace it.
    private sealed class FakeAltRichTerminal
    {
    }

    // Mock with only the NativeMapCameraActive property fallback (no _largeMapOpen field).
    private sealed class FakeTacMapCameraOnly
    {
        private bool _active;

        public FakeTacMapCameraOnly(bool active)
        {
            _active = active;
        }

        private bool NativeMapCameraActive
        {
            get { return _active; }
        }
    }

    private static void Check(bool condition, string name)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine("PASS  " + name);
        }
        else
        {
            _failed++;
            Console.WriteLine("FAIL  " + name);
        }
    }

    private static object GetField(object instance, Type type, string name)
    {
        FieldInfo f = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (f == null)
            throw new Exception("field not found: " + name);
        return f.GetValue(instance);
    }

    private static void Main(string[] args)
    {
        string pluginDll = args.Length > 0 ? args[0] : "dist/MinimapGpsHide.dll";
        string realBaseConfig = args.Length > 1 ? args[1] : "";

        Assembly asm = Assembly.LoadFrom(Path.GetFullPath(pluginDll));
        // In the game Sandbox.Game is already loaded; in this offline runner load it explicitly so
        // AccessTools.TypeByName can find game types for the persistence/property tests.
        if (args.Length > 2 && File.Exists(args[2]))
            Assembly.LoadFrom(Path.GetFullPath(args[2]));

        Type cfgType = asm.GetType("MinimapGpsHide.MinimapConfig");
        Type visType = asm.GetType("MinimapGpsHide.MinimapVisibility");
        Check(cfgType != null, "MinimapConfig type loaded");
        Check(visType != null, "MinimapVisibility type loaded");

        // --- ReflectionHelpers.FindLoadedType prefers the newest loaded assembly.
        Type reflectHelpersType = asm.GetType("MinimapGpsHide.ReflectionHelpers");
        MethodInfo findLoadedType = reflectHelpersType != null
            ? reflectHelpersType.GetMethod("FindLoadedType", BindingFlags.Public | BindingFlags.Static)
            : null;
        Check(findLoadedType != null, "ReflectionHelpers.FindLoadedType hook present");
        if (findLoadedType != null)
        {
            try
            {
                AssemblyBuilder lateAssembly = AppDomain.CurrentDomain.DefineDynamicAssembly(
                    new AssemblyName("MinimapGpsHideLateProbe" + Guid.NewGuid().ToString("N")),
                    AssemblyBuilderAccess.Run);
                ModuleBuilder lateModule = lateAssembly.DefineDynamicModule("Main");
                TypeBuilder lateTypeBuilder = lateModule.DefineType("TestRunner", TypeAttributes.Public | TypeAttributes.Class);
                Type lateType = lateTypeBuilder.CreateType();
                Type foundType = (Type)findLoadedType.Invoke(null, new object[] { "TestRunner" });
                Check(foundType != null && foundType.Assembly == lateAssembly,
                    "FindLoadedType prefers the newest loaded assembly for duplicate type names");
                Check(foundType == lateType, "FindLoadedType returned the newest probe type");
            }
            catch (Exception e)
            {
                Check(false, "FindLoadedType reverse-scan test failed: " + e.Message);
            }
        }
        if (cfgType == null || visType == null)
        {
            Environment.Exit(1);
        }

        MethodInfo load = cfgType.GetMethod("Load", BindingFlags.Public | BindingFlags.Static);
        MethodInfo evaluate = visType.GetMethod("EvaluateCore", BindingFlags.NonPublic | BindingFlags.Static);

        // --- 1. Optional external MiniMap config parse smoke test (no assumptions about its contents).
        if (!string.IsNullOrEmpty(realBaseConfig) && File.Exists(realBaseConfig))
        {
            object cfg = load.Invoke(null, new object[] { realBaseConfig, null });
            Check(cfg != null && (bool)GetField(cfg, cfgType, "BaseFileExists"), "real config: parsed and BaseFileExists");
        }
        else
        {
            Console.WriteLine("SKIP  real config not provided or not found: " + realBaseConfig);
        }

        // --- 2. Synthetic configs in several encodings.
        string xmlBase =
            "<?xml version=\"1.0\" encoding=\"utf-16\"?><BaseSaveData>"
            + "<ShowMap>false</ShowMap>"
            + "<HideMapWithHUD>false</HideMapWithHUD>"
            + "<HideMapInMenus>true</HideMapInMenus>"
            + "<ShowOnlyInCockpit>true</ShowOnlyInCockpit>"
            + "<TSSMode>true</TSSMode>"
            + "<MapRange>4321</MapRange>"
            + "<Origin x=\"0.5\" y=\"0.25\" />"
            + "</BaseSaveData>";
        string xmlAdmin =
            "<?xml version=\"1.0\" encoding=\"utf-16\"?><AdminSaveData>"
            + "<TSSModeOnly>true</TSSModeOnly>"
            + "<CockpitModeOnly>true</CockpitModeOnly>"
            + "</AdminSaveData>";

        string tmp = Path.Combine(Path.GetTempPath(), "minimapcfgtest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            Tuple<string, byte[]>[] cases = new[]
            {
                Tuple.Create("utf8_ascii",
                    Encoding.UTF8.GetBytes(xmlBase)),
                Tuple.Create("utf8_bom",
                    Concat(new byte[] { 0xEF, 0xBB, 0xBF }, Encoding.UTF8.GetBytes(xmlBase))),
                Tuple.Create("utf16le_bom",
                    Concat(new byte[] { 0xFF, 0xFE }, Encoding.Unicode.GetBytes(xmlBase))),
                Tuple.Create("utf16be_bom",
                    Concat(new byte[] { 0xFE, 0xFF }, Encoding.BigEndianUnicode.GetBytes(xmlBase))),
                Tuple.Create("utf16le_nobom",
                    Encoding.Unicode.GetBytes(xmlBase)),
            };

            foreach (Tuple<string, byte[]> c in cases)
            {
                string basePath = Path.Combine(tmp, c.Item1 + "_base.cfg");
                string adminPath = Path.Combine(tmp, c.Item1 + "_admin.cfg");
                File.WriteAllBytes(basePath, c.Item2);
                File.WriteAllBytes(adminPath, Encoding.Unicode.GetBytes(xmlAdmin));

                object cfg = load.Invoke(null, new object[] { basePath, adminPath });
                bool ok = (bool)GetField(cfg, cfgType, "BaseFileExists")
                    && (bool)GetField(cfg, cfgType, "ShowMap") == false
                    && (bool)GetField(cfg, cfgType, "HideMapWithHUD") == false
                    && (bool)GetField(cfg, cfgType, "HideMapInMenus") == true
                    && (bool)GetField(cfg, cfgType, "ShowOnlyInCockpit") == true
                    && (bool)GetField(cfg, cfgType, "TSSMode") == true
                    && Math.Abs((double)GetField(cfg, cfgType, "MapRange") - 4321) < 0.001
                    && Math.Abs((float)GetField(cfg, cfgType, "OriginX") - 0.5f) < 1e-5f
                    && Math.Abs((float)GetField(cfg, cfgType, "OriginY") - 0.25f) < 1e-5f
                    && (bool)GetField(cfg, cfgType, "TSSModeOnly") == true
                    && (bool)GetField(cfg, cfgType, "CockpitModeOnly") == true;
                Check(ok, "config decode: " + c.Item1);
            }

            // Missing file -> mod defaults.
            object missing = load.Invoke(null, new object[] { Path.Combine(tmp, "nope.cfg"), null });
            Check((bool)GetField(missing, cfgType, "BaseFileExists") == false
                && (bool)GetField(missing, cfgType, "ShowMap") == true
                && (bool)GetField(missing, cfgType, "HideMapWithHUD") == true
                && (bool)GetField(missing, cfgType, "HideMapInMenus") == false
                && (bool)GetField(missing, cfgType, "ShowOnlyInCockpit") == false
                && (bool)GetField(missing, cfgType, "TSSMode") == false
                && Math.Abs((double)GetField(missing, cfgType, "MapRange") - 2500) < 0.001,
                "missing config -> defaults");
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }

        // --- 3. EvaluateCore truth table (showMap, hideWithHud, hideInMenus, cockpitOnly, tss, isHidden, universe, hudState, inCockpit, inMenu)
        Check(Eval(evaluate, true, false, false, false, false, false, false, 1, false, false), "visible: normal HUD map");
        Check(!Eval(evaluate, false, false, false, false, false, false, false, 1, false, false), "hidden: ShowMap=false");
        Check(!Eval(evaluate, true, false, false, false, true, false, false, 1, false, false), "hidden: TSS");
        Check(!Eval(evaluate, true, false, false, false, false, true, false, 1, false, false), "hidden: _isHidden");
        Check(!Eval(evaluate, true, false, false, false, false, false, true, 1, false, false), "hidden: UniverseMap active");
        Check(!Eval(evaluate, true, true, false, false, false, false, false, 0, false, false), "hidden: HideMapWithHUD + HUD Hidden");
        Check(Eval(evaluate, true, true, false, false, false, false, false, 1, false, false), "visible: HideMapWithHUD + HUD Full");
        Check(Eval(evaluate, true, true, false, false, false, false, false, 2, false, false), "visible: HideMapWithHUD + HUD Minimal");
        Check(!Eval(evaluate, true, false, false, true, false, false, false, 1, false, false), "hidden: cockpit only on foot");
        Check(Eval(evaluate, true, false, false, true, false, false, false, 1, true, false), "visible: cockpit only in cockpit");
        Check(!Eval(evaluate, true, false, true, false, false, false, false, 1, false, true), "hidden: HideMapInMenus in menu");
        Check(Eval(evaluate, true, false, true, false, false, false, false, 1, false, false), "visible: HideMapInMenus outside menu");

        // --- 4. TacMap full-screen map state (HoloMap.HoloMapSession._largeMapOpen).
        Type tacType = asm.GetType("MinimapGpsHide.TacMapVisibility");
        Check(tacType != null, "TacMapVisibility type loaded");
        if (tacType != null)
        {
            MethodInfo evalState = tacType.GetMethod("EvaluateState", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo evalComp = tacType.GetMethod("EvaluateComponentState", BindingFlags.NonPublic | BindingFlags.Static);
            Check(evalState != null && evalComp != null, "TacMapVisibility test hooks present");
            if (evalState != null && evalComp != null)
            {
                // Truth table: only open and not covered by HoloHUD.
                Check((bool)evalState.Invoke(null, new object[] { true, false }), "tacmap state: open -> active");
                Check(!(bool)evalState.Invoke(null, new object[] { false, false }), "tacmap state: closed -> inactive");
                Check(!(bool)evalState.Invoke(null, new object[] { true, true }), "tacmap state: open but HoloHUD covering -> inactive");
                Check(!(bool)evalState.Invoke(null, new object[] { false, true }), "tacmap state: closed/covered -> inactive");

                // Reflection evaluation on mock component layouts.
                CheckTacComp(evalComp, new FakeTacMapComponent(true, false), true, true, "tacmap component: _largeMapOpen=true -> active");
                CheckTacComp(evalComp, new FakeTacMapComponent(false, false), true, false, "tacmap component: _largeMapOpen=false -> inactive");
                CheckTacComp(evalComp, new FakeTacMapComponent(true, true), true, false, "tacmap component: covered -> inactive");
                CheckTacComp(evalComp, new FakeTacMapCameraOnly(true), true, true, "tacmap component: NativeMapCameraActive=true fallback -> active");
                CheckTacComp(evalComp, new FakeTacMapCameraOnly(false), true, false, "tacmap component: NativeMapCameraActive=false fallback -> inactive");
                CheckTacComp(evalComp, new object(), false, false, "tacmap component: unknown layout -> fallback");
            }
        }

        // --- 5. GpsFilter: default Always hides ordinary GPS unconditionally; objectives/contracts stay vanilla.
        Type filterType = asm.GetType("MinimapGpsHide.GpsFilter");
        Type modeType = asm.GetType("MinimapGpsHide.GpsHideMode");
        FieldInfo modeField = filterType != null ? filterType.GetField("Mode", BindingFlags.Public | BindingFlags.Static) : null;
        Check(filterType != null && modeType != null, "GpsFilter/GpsHideMode types loaded");
        if (filterType != null && modeType != null)
        {
            Check(modeField != null && modeField.GetValue(null).ToString() == "Always", "GpsFilter default mode = Always");
            MethodInfo shouldSuppress = filterType.GetMethod("ShouldSuppress", BindingFlags.Public | BindingFlags.Static);
            MethodInfo loadMode = filterType.GetMethod("LoadMode", BindingFlags.Public | BindingFlags.Static);
            object modeAlways = Enum.Parse(modeType, "Always");
            object modeMaps = Enum.Parse(modeType, "OnlyWhenMapsVisible");
            Check(shouldSuppress != null, "GpsFilter.ShouldSuppress present");

            if (shouldSuppress != null)
            {
                Check(Gps(shouldSuppress, false, 0L, false, false, modeAlways), "Always: ordinary GPS, no maps -> suppressed");
                Check(Gps(shouldSuppress, false, 0L, true, false, modeAlways), "Always: ordinary GPS, minimap visible -> suppressed");
                Check(Gps(shouldSuppress, false, 0L, false, true, modeAlways), "Always: ordinary GPS, TacMap active -> suppressed");
                Check(!Gps(shouldSuppress, true, 0L, false, false, modeAlways), "Always: objective -> NOT suppressed");
                Check(!Gps(shouldSuppress, true, 0L, true, true, modeAlways), "Always: objective with maps -> NOT suppressed");
                Check(!Gps(shouldSuppress, false, 42L, false, false, modeAlways), "Always: contract GPS -> NOT suppressed");
                Check(!Gps(shouldSuppress, false, 42L, true, true, modeAlways), "Always: contract GPS with maps -> NOT suppressed");

                Check(!Gps(shouldSuppress, false, 0L, false, false, modeMaps), "OnlyWhenMapsVisible: ordinary GPS, no maps -> shown");
                Check(Gps(shouldSuppress, false, 0L, true, false, modeMaps), "OnlyWhenMapsVisible: ordinary GPS, minimap visible -> suppressed");
                Check(Gps(shouldSuppress, false, 0L, false, true, modeMaps), "OnlyWhenMapsVisible: ordinary GPS, TacMap active -> suppressed");
                Check(!Gps(shouldSuppress, true, 0L, true, true, modeMaps), "OnlyWhenMapsVisible: objective -> NOT suppressed");
                Check(!Gps(shouldSuppress, false, 42L, true, true, modeMaps), "OnlyWhenMapsVisible: contract GPS -> NOT suppressed");

                object modeNever = Enum.Parse(modeType, "Never");
                Check(!Gps(shouldSuppress, false, 0L, false, false, modeNever), "Never: ordinary GPS -> NOT suppressed");
                Check(!Gps(shouldSuppress, false, 0L, true, true, modeNever), "Never: ordinary GPS with maps -> NOT suppressed");
                Check(!Gps(shouldSuppress, true, 0L, false, false, modeNever), "Never: objective -> NOT suppressed");
            }

            if (loadMode != null && modeField != null)
            {
                string tmpCfgDir = Path.Combine(Path.GetTempPath(), "minimapmode_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmpCfgDir);
                try
                {
                    string cfgPath = Path.Combine(tmpCfgDir, "MinimapGpsHide.cfg");
                    File.WriteAllText(cfgPath, "# comment\nOnlyWhenMapsVisible\n");
                    loadMode.Invoke(null, new object[] { tmpCfgDir });
                    Check(modeField.GetValue(null).ToString() == "OnlyWhenMapsVisible", "Mode cfg: OnlyWhenMapsVisible parsed");
                    File.WriteAllText(cfgPath, "Always\n");
                    loadMode.Invoke(null, new object[] { tmpCfgDir });
                    Check(modeField.GetValue(null).ToString() == "Always", "Mode cfg: Always parsed");
                    File.WriteAllText(cfgPath, "maps\n");
                    loadMode.Invoke(null, new object[] { tmpCfgDir });
                    Check(modeField.GetValue(null).ToString() == "OnlyWhenMapsVisible", "Mode cfg: maps alias parsed");
                    File.WriteAllText(cfgPath, "HideMode=Never\n");
                    loadMode.Invoke(null, new object[] { tmpCfgDir });
                    Check(modeField.GetValue(null).ToString() == "Never", "Mode cfg: Never parsed");
                    File.WriteAllText(cfgPath, "HideMode=Off\n");
                    loadMode.Invoke(null, new object[] { tmpCfgDir });
                    Check(modeField.GetValue(null).ToString() == "Never", "Mode cfg: Off alias parsed");
                    File.WriteAllText(cfgPath, "HideMode=None\n");
                    loadMode.Invoke(null, new object[] { tmpCfgDir });
                    Check(modeField.GetValue(null).ToString() == "Never", "Mode cfg: None alias parsed");
                    File.Delete(cfgPath);
                    loadMode.Invoke(null, new object[] { tmpCfgDir });
                    Check(modeField.GetValue(null).ToString() == "Always", "Mode cfg: missing file -> Always");
                }
                finally
                {
                    try { Directory.Delete(tmpCfgDir, true); } catch { }
                }
            }
        }

        // --- 5b. MiniMap ShowVanillaGps cache: single state field, no channel/reflection split (v1.7.1).
        Type vanillaGpsType = asm.GetType("MinimapGpsHide.MiniMapVanillaGps");
        Check(vanillaGpsType != null, "MiniMapVanillaGps type loaded");
        if (vanillaGpsType != null)
        {
            MethodInfo updateState = vanillaGpsType.GetMethod("UpdateState", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo compField = vanillaGpsType.GetField("_component", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo lastValueField = vanillaGpsType.GetField("_lastValue", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo showFromBusField = vanillaGpsType.GetField("_showFromBus", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo lastCompSearchField = vanillaGpsType.GetField("_lastComponentSearchTick", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo oldReflectedField = vanillaGpsType.GetField("_lastReflectedValue", BindingFlags.NonPublic | BindingFlags.Static);
            Check(updateState != null && compField != null && lastValueField != null
                && showFromBusField != null && oldReflectedField == null,
                "vanilla gps cache: single _lastValue field (no _lastReflectedValue split)");
            if (updateState != null && compField != null && lastValueField != null && showFromBusField != null)
            {
                try
                {
                    if (lastCompSearchField != null) lastCompSearchField.SetValue(null, Environment.TickCount);
                    compField.SetValue(null, new FakeVanillaGpsComponent(true));
                    showFromBusField.SetValue(null, false);
                    object[] invokeArgs = new object[] { null, Environment.TickCount, null };
                    bool res = (bool)updateState.Invoke(null, invokeArgs);
                    Check(res && (string)invokeArgs[2] == "component" && (bool)lastValueField.GetValue(null),
                        "vanilla gps cache: component ShowVanillaGps=true -> returned and cached true");

                    // Reflection now fails: GetState falls back to the channel value (false).
                    // The cache must follow that same result, not keep the stale true.
                    compField.SetValue(null, new FakeEmptyVanillaGpsComponent());
                    showFromBusField.SetValue(null, false);
                    invokeArgs = new object[] { null, Environment.TickCount, null };
                    res = (bool)updateState.Invoke(null, invokeArgs);
                    Check(!res && (string)invokeArgs[2] == "mod-message" && !(bool)lastValueField.GetValue(null),
                        "vanilla gps cache: failed reflection -> channel value replaces cache (no stale true)");

                    // Channel value true while reflection fails -> cached true as well.
                    showFromBusField.SetValue(null, true);
                    invokeArgs = new object[] { null, Environment.TickCount, null };
                    res = (bool)updateState.Invoke(null, invokeArgs);
                    Check(res && (string)invokeArgs[2] == "mod-message" && (bool)lastValueField.GetValue(null),
                        "vanilla gps cache: failed reflection -> channel true caches true");
                }
                finally
                {
                    try
                    {
                        compField.SetValue(null, null);
                        showFromBusField.SetValue(null, false);
                        lastValueField.SetValue(null, false);
                        if (lastCompSearchField != null) lastCompSearchField.SetValue(null, int.MinValue / 2);
                    }
                    catch { }
                }
            }

            // v1.8 fixes: Unsubscribe clears all static state; null session drops bus state.
            MethodInfo vgSubscribe = vanillaGpsType.GetMethod("Subscribe", BindingFlags.Public | BindingFlags.Static);
            MethodInfo vgUnsubscribe = vanillaGpsType.GetMethod("Unsubscribe", BindingFlags.Public | BindingFlags.Static);
            MethodInfo vgIsShow = vanillaGpsType.GetMethod("IsShowVanillaGps", BindingFlags.Public | BindingFlags.Static);
            FieldInfo busSessionField = vanillaGpsType.GetField("_busSession", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo lastSessionField = vanillaGpsType.GetField("_lastSession", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo hasLoggedField = vanillaGpsType.GetField("_hasLoggedState", BindingFlags.NonPublic | BindingFlags.Static);
            Check(vgSubscribe != null && vgUnsubscribe != null && vgIsShow != null
                && busSessionField != null && lastSessionField != null,
                "MiniMapVanillaGps session/Unsubscribe hooks present");
            if (vgSubscribe != null && vgUnsubscribe != null && vgIsShow != null
                && busSessionField != null && lastSessionField != null)
            {
                try
                {
                    bool subscribed = (bool)vgSubscribe.Invoke(null, null);
                    Check(subscribed, "vanilla gps channel subscribed for reset test");
                    showFromBusField.SetValue(null, true);
                    lastValueField.SetValue(null, true);
                    lastSessionField.SetValue(null, new object());
                    busSessionField.SetValue(null, new object());
                    if (compField != null) compField.SetValue(null, new object());
                    if (hasLoggedField != null) hasLoggedField.SetValue(null, true);
                    vgUnsubscribe.Invoke(null, null);
                    Check(!(bool)showFromBusField.GetValue(null)
                        && !(bool)lastValueField.GetValue(null)
                        && lastSessionField.GetValue(null) == null
                        && busSessionField.GetValue(null) == null
                        && (compField == null || compField.GetValue(null) == null)
                        && (hasLoggedField == null || !(bool)hasLoggedField.GetValue(null)),
                        "MiniMapVanillaGps.Unsubscribe resets all static state");
                    showFromBusField.SetValue(null, true);
                    busSessionField.SetValue(null, null);
                    lastSessionField.SetValue(null, null);
                    bool show = (bool)vgIsShow.Invoke(null, null);
                    Check(!show && !(bool)showFromBusField.GetValue(null),
                        "MiniMapVanillaGps: null session resets bus state");
                }
                catch (Exception e)
                {
                    Check(false, "MiniMapVanillaGps reset test failed: " + e.Message);
                }
            }
        }

        // --- 6. Vanilla H signal display mode persistence (MyHudMarkerRender.SignalDisplayMode).
        Type signalType = asm.GetType("MinimapGpsHide.SignalModePersistence");
        Type configType = asm.GetType("MinimapGpsHide.PluginConfig");
        Check(signalType != null && configType != null, "SignalModePersistence/PluginConfig types loaded");
        if (signalType != null && configType != null)
        {
            MethodInfo modeName = signalType.GetMethod("ModeName", BindingFlags.Public | BindingFlags.Static);
            MethodInfo tryParseMode = signalType.GetMethod("TryParseMode", BindingFlags.Public | BindingFlags.Static);
            MethodInfo decideApply = signalType.GetMethod("DecideModeToApply", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo getSignal = signalType.GetMethod("GetSignalMode", BindingFlags.Public | BindingFlags.Static);
            MethodInfo setSignal = signalType.GetMethod("SetSignalMode", BindingFlags.Public | BindingFlags.Static);
            MethodInfo onChanged = signalType.GetMethod("OnSignalModeChanged", BindingFlags.Public | BindingFlags.Static);
            FieldInfo savedField = signalType.GetField("SavedMode", BindingFlags.Public | BindingFlags.Static);
            MethodInfo cfgLoad = configType.GetMethod("Load", BindingFlags.Public | BindingFlags.Static);
            MethodInfo cfgSave = configType.GetMethod("Save", BindingFlags.Public | BindingFlags.Static);
            Check(modeName != null && tryParseMode != null && decideApply != null && getSignal != null
                && setSignal != null && onChanged != null && savedField != null && cfgLoad != null && cfgSave != null,
                "SignalModePersistence/PluginConfig test hooks present");

            if (modeName != null && tryParseMode != null && decideApply != null && getSignal != null
                && setSignal != null && onChanged != null && savedField != null && cfgLoad != null && cfgSave != null)
            {
                // Enum mapping (SE 1.211.19 actually has FOUR SignalMode states, not three).
                Check((string)modeName.Invoke(null, new object[] { 0 }) == "DefaultMode", "SignalMode 0 name = DefaultMode");
                Check((string)modeName.Invoke(null, new object[] { 1 }) == "FullDisplay", "SignalMode 1 name = FullDisplay");
                Check((string)modeName.Invoke(null, new object[] { 2 }) == "NoNames", "SignalMode 2 name = NoNames");
                Check((string)modeName.Invoke(null, new object[] { 3 }) == "Off", "SignalMode 3 name = Off");

                int parsedMode;
                Check(TryParseMode(tryParseMode, "DefaultMode", out parsedMode) && parsedMode == 0, "parse SignalMode: DefaultMode -> 0");
                Check(TryParseMode(tryParseMode, "FullDisplay", out parsedMode) && parsedMode == 1, "parse SignalMode: FullDisplay -> 1");
                Check(TryParseMode(tryParseMode, "NoNames", out parsedMode) && parsedMode == 2, "parse SignalMode: NoNames -> 2");
                Check(TryParseMode(tryParseMode, "Off", out parsedMode) && parsedMode == 3, "parse SignalMode: Off -> 3");
                Check(TryParseMode(tryParseMode, "3", out parsedMode) && parsedMode == 3, "parse SignalMode: numeric 3 -> 3");
                Check(TryParseMode(tryParseMode, "full", out parsedMode) && parsedMode == 1, "parse SignalMode: alias full -> 1");
                Check(!TryParseMode(tryParseMode, "Bogus", out parsedMode), "parse SignalMode: invalid rejected");
                Check(!TryParseMode(tryParseMode, "", out parsedMode), "parse SignalMode: empty rejected");

                // Apply-on-session-start decision (saved Unset=-1 or same mode -> nothing to apply).
                Check((int)decideApply.Invoke(null, new object[] { 0, -1 }) == -1, "DecideModeToApply unset -> -1");
                Check((int)decideApply.Invoke(null, new object[] { 0, 0 }) == -1, "DecideModeToApply same -> -1");
                Check((int)decideApply.Invoke(null, new object[] { 0, 3 }) == 3, "DecideModeToApply Default->Off -> 3");
                Check((int)decideApply.Invoke(null, new object[] { 3, 1 }) == 1, "DecideModeToApply Off->Full -> 1");
                Check((int)decideApply.Invoke(null, new object[] { 2, 4 }) == -1, "DecideModeToApply invalid saved -> -1");

                // Real Sandbox.Game property read/write (loaded in this process).
                Check((int)getSignal.Invoke(null, null) == 0, "game SignalDisplayMode readable (initial DefaultMode=0)");
                Check((bool)setSignal.Invoke(null, new object[] { 3 }) && (int)getSignal.Invoke(null, null) == 3,
                    "game SignalDisplayMode set Off=3");
                Check((bool)setSignal.Invoke(null, new object[] { 2 }) && (int)getSignal.Invoke(null, null) == 2,
                    "game SignalDisplayMode set NoNames=2");
                Check((bool)setSignal.Invoke(null, new object[] { 1 }) && (int)getSignal.Invoke(null, null) == 1,
                    "game SignalDisplayMode set FullDisplay=1");
                Check((bool)setSignal.Invoke(null, new object[] { 0 }) && (int)getSignal.Invoke(null, null) == 0,
                    "game SignalDisplayMode set DefaultMode=0");

                FieldInfo smPropField = signalType.GetField("_property", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo smHasLookupField = signalType.GetField("_hasPropertyLookup", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo smLookupTickField = signalType.GetField("_lastPropertyLookupTick", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo smMissingWarnedField = signalType.GetField("_missingWarned", BindingFlags.NonPublic | BindingFlags.Static);
                Check(smPropField != null && smHasLookupField != null && smLookupTickField != null
                    && smMissingWarnedField != null,
                    "SignalModePersistence negative cache hooks present");
                if (smPropField != null && smHasLookupField != null && smLookupTickField != null
                    && smMissingWarnedField != null)
                {
                    smPropField.SetValue(null, null);
                    smHasLookupField.SetValue(null, true);
                    smLookupTickField.SetValue(null, Environment.TickCount);
                    smMissingWarnedField.SetValue(null, false);
                    Check((int)getSignal.Invoke(null, null) == -1,
                        "SignalModePersistence negative cache throttles missing property lookup");
                    smHasLookupField.SetValue(null, false);
                    smMissingWarnedField.SetValue(null, true);
                    Check((int)getSignal.Invoke(null, null) == 0,
                        "SignalModePersistence retries reflection after throttle and recovers");
                    Check(!(bool)smMissingWarnedField.GetValue(null),
                        "SignalModePersistence clears missing-warning flag after recovery");
                }

                // Verify enum in installed Sandbox.Game.dll has exactly the 4 expected states.
                Type mhrType = null;
                try { mhrType = AccessTools.TypeByName("Sandbox.Game.GUI.HudViewers.MyHudMarkerRender"); } catch { }
                if (mhrType != null)
                {
                    PropertyInfo mhrProp = mhrType.GetProperty("SignalDisplayMode", BindingFlags.Public | BindingFlags.Static);
                    Type enumType = mhrProp != null ? mhrProp.PropertyType : null;
                    Check(enumType != null && enumType.IsEnum
                        && Enum.GetName(enumType, 0) == "DefaultMode"
                        && Enum.GetName(enumType, 1) == "FullDisplay"
                        && Enum.GetName(enumType, 2) == "NoNames"
                        && Enum.GetName(enumType, 3) == "Off",
                        "Sandbox.Game SignalMode enum: DefaultMode/FullDisplay/NoNames/Off");
                }

                // Config parsing: new key=value format + legacy bare line + save round-trip.
                string tmpSigDir = Path.Combine(Path.GetTempPath(), "minimapsig_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmpSigDir);
                try
                {
                    string cfgPath = Path.Combine(tmpSigDir, "MinimapGpsHide.cfg");

                    File.WriteAllText(cfgPath,
                        "# cfg\nHideMode=OnlyWhenMapsVisible\nSignalDisplayMode=Off\n");
                    cfgLoad.Invoke(null, new object[] { tmpSigDir });
                    Check(modeField.GetValue(null).ToString() == "OnlyWhenMapsVisible", "key=value cfg: HideMode parsed");
                    Check((int)savedField.GetValue(null) == 3, "key=value cfg: SignalDisplayMode=Off parsed (3)");

                    File.WriteAllText(cfgPath, "Always\n");
                    cfgLoad.Invoke(null, new object[] { tmpSigDir });
                    Check(modeField.GetValue(null).ToString() == "Always", "legacy cfg: Always parsed");
                    Check((int)savedField.GetValue(null) == -1, "legacy cfg: SignalDisplayMode unset (-1)");

                    // Postfix path: game mode changed to NoNames -> OnSignalModeChanged saves it.
                    File.WriteAllText(cfgPath, "HideMode=OnlyWhenMapsVisible\nSignalDisplayMode=Off\n");
                    cfgLoad.Invoke(null, new object[] { tmpSigDir });
                    setSignal.Invoke(null, new object[] { 2 });
                    onChanged.Invoke(null, null);
                    string savedText = File.ReadAllText(cfgPath);
                    Check(savedText.Contains("HideMode=OnlyWhenMapsVisible"), "save keeps HideMode after H change");
                    Check(savedText.Contains("SignalDisplayMode=NoNames"), "save after H change: NoNames persisted");

                    // Cycling back to DefaultMode (0) must be saved as 0, not treated as unset.
                    setSignal.Invoke(null, new object[] { 0 });
                    onChanged.Invoke(null, null);
                    savedText = File.ReadAllText(cfgPath);
                    Check(savedText.Contains("SignalDisplayMode=DefaultMode"), "save after H change: DefaultMode (0) persisted");
                    cfgLoad.Invoke(null, new object[] { tmpSigDir });
                    Check((int)savedField.GetValue(null) == 0, "DefaultMode (0) reloaded as saved mode 0");

                    // FullDisplay and Off save/reload too.
                    setSignal.Invoke(null, new object[] { 1 });
                    onChanged.Invoke(null, null);
                    cfgLoad.Invoke(null, new object[] { tmpSigDir });
                    Check((int)savedField.GetValue(null) == 1, "FullDisplay (1) saved/reloaded");

                    setSignal.Invoke(null, new object[] { 3 });
                    onChanged.Invoke(null, null);
                    cfgLoad.Invoke(null, new object[] { tmpSigDir });
                    Check((int)savedField.GetValue(null) == 3, "Off (3) saved/reloaded");

                    setSignal.Invoke(null, new object[] { 0 });

                    // Storage location + one-time migration from the legacy "next to DLL" file.
                    FieldInfo storeOverride = configType.GetField(
                        "StorageDirectoryOverride", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    Check(storeOverride != null, "PluginConfig.StorageDirectoryOverride test hook present");
                    string tmpLegacyDir = Path.Combine(Path.GetTempPath(), "minimaplegacy_" + Guid.NewGuid().ToString("N"));
                    string tmpStoreDir = Path.Combine(Path.GetTempPath(), "minimapstore_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tmpLegacyDir);
                    try
                    {
                        if (storeOverride != null)
                        {
                            string legacyCfg = Path.Combine(tmpLegacyDir, "MinimapGpsHide.cfg");
                            string newCfg = Path.Combine(tmpStoreDir, "MinimapGpsHide.cfg");

                            File.WriteAllText(legacyCfg, "HideMode=OnlyWhenMapsVisible\nSignalDisplayMode=Off\n");
                            storeOverride.SetValue(null, tmpStoreDir);
                            cfgLoad.Invoke(null, new object[] { tmpLegacyDir });
                            Check(modeField.GetValue(null).ToString() == "OnlyWhenMapsVisible", "migration: legacy cfg next to DLL parsed");
                            Check((int)savedField.GetValue(null) == 3, "migration: legacy SignalDisplayMode parsed");
                            Check(File.Exists(newCfg), "migration: config copied to Storage");
                            string migrated = File.Exists(newCfg) ? File.ReadAllText(newCfg) : "";
                            Check(migrated.Contains("HideMode=OnlyWhenMapsVisible") && migrated.Contains("SignalDisplayMode=Off"),
                                "migration: saved config content");

                            // New Storage file takes precedence; legacy file is ignored.
                            File.WriteAllText(legacyCfg, "HideMode=Always\n");
                            File.WriteAllText(newCfg, "HideMode=OnlyWhenMapsVisible\n");
                            cfgLoad.Invoke(null, new object[] { tmpLegacyDir });
                            Check(modeField.GetValue(null).ToString() == "OnlyWhenMapsVisible", "storage cfg takes precedence over legacy");

                            // Save creates a missing Storage directory (including parents).
                            string nestedStore = Path.Combine(tmpStoreDir, "nested", "deeper");
                            storeOverride.SetValue(null, nestedStore);
                            File.Delete(newCfg);
                            cfgLoad.Invoke(null, new object[] { Path.Combine(tmpStoreDir, "no-legacy") });
                            Check(modeField.GetValue(null).ToString() == "Always", "missing cfg -> default Always");
                            Check((bool)cfgSave.Invoke(null, null), "Save succeeds with missing Storage directory");
                            Check(File.Exists(Path.Combine(nestedStore, "MinimapGpsHide.cfg")), "Save creates Storage directory");
                        }
                    }
                    finally
                    {
                        if (storeOverride != null) storeOverride.SetValue(null, null);
                        try { Directory.Delete(tmpLegacyDir, true); } catch { }
                        try { Directory.Delete(tmpStoreDir, true); } catch { }
                    }
                }
                finally
                {
                    try { Directory.Delete(tmpSigDir, true); } catch { }
                    try { cfgLoad.Invoke(null, new object[] { Path.Combine(tmpSigDir, "gone") }); } catch { }
                }
            }
        }

        // --- 7. MiniMap UniverseMap Escape suppression + mod message channel.
        Type escapeType = asm.GetType("MinimapGpsHide.MiniMapEscape");
        Check(escapeType != null, "MiniMapEscape type loaded");
        if (escapeType != null)
        {
            MethodInfo shouldSuppress = escapeType.GetMethod("ShouldSuppress", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo readComp = escapeType.GetMethod("ReadComponentState", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo subscribe = escapeType.GetMethod("Subscribe", BindingFlags.Public | BindingFlags.Static);
            MethodInfo unsubscribe = escapeType.GetMethod("Unsubscribe", BindingFlags.Public | BindingFlags.Static);
            MethodInfo isOpen = escapeType.GetMethod("IsUniverseMapOpen", BindingFlags.Public | BindingFlags.Static);
            FieldInfo busField = escapeType.GetField("_miniMapOpenFromBus", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo checkSession = escapeType.GetMethod("CheckSession", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo lastSessionField = escapeType.GetField("_lastSession", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo busSessionField = escapeType.GetField("_busSession", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo componentField = escapeType.GetField("_component", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo hasLoggedField = escapeType.GetField("_hasLoggedState", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo componentMemberTypeField = escapeType.GetField("_componentMemberType", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo universeMapMemberField = escapeType.GetField("_universeMapMember", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo isActiveMemberField = escapeType.GetField("_isActiveMember", BindingFlags.NonPublic | BindingFlags.Static);
            Check(shouldSuppress != null && readComp != null && subscribe != null && unsubscribe != null
                && isOpen != null && busField != null, "MiniMapEscape test hooks present");
            Check(componentMemberTypeField != null && universeMapMemberField != null && isActiveMemberField != null,
                "MiniMapEscape reflection cache hooks present");
            Check(checkSession != null && lastSessionField != null && busSessionField != null
                && componentField != null && hasLoggedField != null,
                "MiniMapEscape session reset hooks present");

            if (shouldSuppress != null)
            {
                Check((bool)shouldSuppress.Invoke(null, new object[] { true, true, false }), "escape: map open + Escape -> suppress");
                Check((bool)shouldSuppress.Invoke(null, new object[] { true, false, true }), "escape: map open + MAIN_MENU -> suppress");
                Check((bool)shouldSuppress.Invoke(null, new object[] { true, true, true }), "escape: map open + both -> suppress");
                Check(!(bool)shouldSuppress.Invoke(null, new object[] { true, false, false }), "escape: map open, no Escape press -> pass");
                Check(!(bool)shouldSuppress.Invoke(null, new object[] { false, true, false }), "escape: map closed + Escape -> pass (vanilla)");
                Check(!(bool)shouldSuppress.Invoke(null, new object[] { false, false, true }), "escape: map closed + MAIN_MENU -> pass (vanilla)");
            }

            if (readComp != null)
            {
                CheckEscapeComp(readComp, new FakeMiniMapComponent(true), true, true, "escape reflection: UniverseMap.IsActive=true");
                CheckEscapeComp(readComp, new FakeMiniMapComponent(false), true, false, "escape reflection: UniverseMap.IsActive=false");
                CheckEscapeComp(readComp, new FakeEmptyComponent(), false, false, "escape reflection: unknown layout -> fallback");
                object missingUniverse = new object();
                CheckEscapeComp(readComp, missingUniverse, false, false, "escape reflection: object without UniverseMap -> fallback");
            }

            if (subscribe != null && unsubscribe != null && busField != null && isOpen != null)
            {
                try
                {
                    bool subscribed = (bool)subscribe.Invoke(null, null);
                    Check(subscribed, "mod message channel 85624360121 subscribed");
                    if (subscribed)
                    {
                        Sandbox.ModAPI.MyAPIUtilities.Static.SendModMessage(85624360121L, (object)true);
                        Check((bool)busField.GetValue(null), "mod message true -> bus state open");
                        Sandbox.ModAPI.MyAPIUtilities.Static.SendModMessage(85624360121L, (object)false);
                        Check(!(bool)busField.GetValue(null), "mod message false -> bus state closed");
                        Sandbox.ModAPI.MyAPIUtilities.Static.SendModMessage(85624360121L, (object)true);
                        Sandbox.ModAPI.MyAPIUtilities.Static.SendModMessage(85624360121L, (object)"ignored");
                        Check((bool)busField.GetValue(null), "mod message non-bool ignored");
                        if (lastSessionField != null) lastSessionField.SetValue(null, new object());
                        if (componentField != null) componentField.SetValue(null, new object());
                        if (hasLoggedField != null) hasLoggedField.SetValue(null, true);
                        unsubscribe.Invoke(null, null);
                        Check(!(bool)busField.GetValue(null), "MiniMapEscape.Unsubscribe resets bus state");
                        Check(lastSessionField == null || lastSessionField.GetValue(null) == null,
                            "MiniMapEscape.Unsubscribe resets last session");
                        Check(componentField == null || componentField.GetValue(null) == null,
                            "MiniMapEscape.Unsubscribe resets cached component");
                        Check(hasLoggedField == null || !(bool)hasLoggedField.GetValue(null),
                            "MiniMapEscape.Unsubscribe resets logged state");
                        Check(componentMemberTypeField == null || componentMemberTypeField.GetValue(null) == null,
                            "MiniMapEscape.Unsubscribe resets cached component member type");
                        Check(universeMapMemberField == null || universeMapMemberField.GetValue(null) == null,
                            "MiniMapEscape.Unsubscribe resets cached UniverseMap member");
                        Check(isActiveMemberField == null || isActiveMemberField.GetValue(null) == null,
                            "MiniMapEscape.Unsubscribe resets cached IsActive member");
                        Sandbox.ModAPI.MyAPIUtilities.Static.SendModMessage(85624360121L, (object)true);
                        Check(!(bool)busField.GetValue(null), "after Unsubscribe no more message updates");
                    }
                    Check(!(bool)isOpen.Invoke(null, null), "no session: IsUniverseMapOpen()=false (fail open)");

                    // Bus state is preserved only when it was received in the same new session.
                    if (checkSession != null && lastSessionField != null && busSessionField != null)
                    {
                        object oldSession = new object();
                        object newSession = new object();
                        lastSessionField.SetValue(null, oldSession);
                        busSessionField.SetValue(null, newSession);
                        busField.SetValue(null, true);
                        checkSession.Invoke(null, new object[] { newSession });
                        Check(ReferenceEquals(lastSessionField.GetValue(null), newSession) && (bool)busField.GetValue(null),
                            "escape session change keeps bus state from the same new session");

                        lastSessionField.SetValue(null, oldSession);
                        busSessionField.SetValue(null, oldSession);
                        busField.SetValue(null, true);
                        checkSession.Invoke(null, new object[] { newSession });
                        Check(!(bool)busField.GetValue(null) && busSessionField.GetValue(null) == null,
                            "escape session change drops bus state from an older session");

                        lastSessionField.SetValue(null, oldSession);
                        busSessionField.SetValue(null, oldSession);
                        busField.SetValue(null, true);
                        checkSession.Invoke(null, new object[] { null });
                        Check(!(bool)busField.GetValue(null), "escape transition to null session clears bus state");

                        lastSessionField.SetValue(null, null);
                        busSessionField.SetValue(null, null);
                        busField.SetValue(null, true);
                        checkSession.Invoke(null, new object[] { newSession });
                        Check(!(bool)busField.GetValue(null),
                            "escape bus state received with null session dropped on new session");

                        lastSessionField.SetValue(null, null);
                        busSessionField.SetValue(null, null);
                        busField.SetValue(null, false);
                        if (componentField != null) componentField.SetValue(null, null);
                        if (hasLoggedField != null) hasLoggedField.SetValue(null, false);
                    }
                }
                catch (Exception e)
                {
                    Check(false, "mod message test failed: " + e.Message);
                }
            }
        }

        // MiniMap fork source checks (v1.5.17 bus + Escape handling).
        string forkDir = args.Length > 4 ? args[4] : "";
        if (!string.IsNullOrEmpty(forkDir) && Directory.Exists(forkDir))
        {
            string busPath = Path.Combine(forkDir, "SessionComp", "UniverseMapStateBus.cs");
            string busSrc = File.Exists(busPath) ? File.ReadAllText(busPath) : "";
            Check(busSrc.Contains("85624360121L") && busSrc.Contains("SendModMessage"),
                "MiniMap fork: UniverseMapStateBus channel 85624360121 SendModMessage");

            string umPath = Path.Combine(forkDir, "NavMap", "UniverseMap.cs");
            string umSrc = File.Exists(umPath) ? File.ReadAllText(umPath) : "";
            Check(umSrc.Contains("NotifyUniverseMapState(true)") && umSrc.Contains("NotifyUniverseMapState(false)"),
                "MiniMap fork: UniverseMap Show/Hide/Close sends mapOpen true/false");
            Check(umSrc.Contains("PluginMouseLockActive") && umSrc.Contains("if (!PluginMouseLockActive)")
                && umSrc.Contains("if (PluginMouseLockActive)"),
                "MiniMap fork v1.5.66: seat pre-offset skipped while plugin mouse lock active");

            string inputsPath = Path.Combine(forkDir, "Input", "Inputs.cs");
            string inputsSrc = File.Exists(inputsPath) ? File.ReadAllText(inputsPath) : "";
            bool handlesEscape = inputsSrc.Contains("IsNewKeyPressed(MyKeys.Escape)")
                && inputsSrc.Contains("uMap.Hide()");
            Check(handlesEscape, "MiniMap fork: Inputs.UpdateUniverseMap handles raw Escape and calls Hide()");
            Check(inputsSrc.Contains("!uMap.PluginMouseLockActive")
                && inputsSrc.Contains("SuppressGameMouseRotation();"),
                "MiniMap fork v1.5.66: legacy MoveAndRotate mouse subtraction skipped while plugin lock active");

            string mmPath = Path.Combine(forkDir, "SessionComp", "MiniMap.cs");
            string mmSrc = File.Exists(mmPath) ? File.ReadAllText(mmPath) : "";
            Check(busSrc.Contains("MouseLockStatusBusChannel = 85624360123L")
                && busSrc.Contains("MouseLockReadyBusChannel = 85624360124L")
                && busSrc.Contains("RegisterMessageHandler(MouseLockStatusBusChannel")
                && busSrc.Contains("SendModMessage(MouseLockReadyBusChannel"),
                "MiniMap fork v1.5.66: mouse-lock handshake channels 85624360123/85624360124 wired");
            Check(mmSrc.Contains("RegisterMouseLockHandshake()") && mmSrc.Contains("SendMouseLockReady()")
                && mmSrc.Contains("UnregisterMouseLockHandshake()"),
                "MiniMap fork v1.5.66: handshake registered/sent/unregistered with session lifecycle");
            Check(mmSrc.Contains("public override void HandleInput()") && mmSrc.Contains("Input?.UpdateUniverseMap(UniverseMap)"),
                "MiniMap fork: session HandleInput dispatches UpdateUniverseMap every frame");
        }
        else
        {
            Console.WriteLine("SKIP  MiniMap fork source dir not found: " + forkDir);
        }

        // --- 7b. Mod HUD windows (Rich HUD Master / Text HUD API) escape suppression.
        Type windowType = asm.GetType("MinimapGpsHide.ModWindowState");
        Check(windowType != null, "ModWindowState type loaded");
        if (windowType != null)
        {
            MethodInfo buildReason = windowType.GetMethod(
                "BuildReason",
                BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) },
                null);
            MethodInfo readTerminal = windowType.GetMethod("ReadRichHudTerminalInstance", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo readText = windowType.GetMethod(
                "ReadTextHudState",
                BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(object), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType() },
                null);
            MethodInfo isAnyOpen = windowType.GetMethod("IsAnyWindowOpen", BindingFlags.Public | BindingFlags.Static);
            Check(buildReason != null && readTerminal != null && readText != null && isAnyOpen != null,
                "ModWindowState test hooks present");

            if (buildReason != null)
            {
                Check((string)buildReason.Invoke(null, new object[] { false, false, false, false, false, false }) == null,
                    "window reason: none -> null");
                Check((string)buildReason.Invoke(null, new object[] { true, false, false, false, false, false }) == "MiniMapUniverseMap",
                    "window reason: MiniMap UniverseMap");
                Check((string)buildReason.Invoke(null, new object[] { false, true, false, false, false, false }) == "RichHudTerminal",
                    "window reason: Rich HUD Terminal");
                Check((string)buildReason.Invoke(null, new object[] { false, false, true, false, false, false }) == "RichHudRebindDialog",
                    "window reason: Rich HUD RebindDialog");
                Check((string)buildReason.Invoke(null, new object[] { false, false, false, true, false, false }) == "TextHudPlayerMenu",
                    "window reason: Text HUD player menu");
                Check((string)buildReason.Invoke(null, new object[] { false, false, false, false, true, false }) == "TextHudAdminMenu",
                    "window reason: Text HUD admin menu");
                Check((string)buildReason.Invoke(null, new object[] { false, false, false, false, false, true }) == "TextHudDialog",
                    "window reason: Text HUD dialog");
                Check((string)buildReason.Invoke(null, new object[] { true, true, true, true, true, true }) == "MiniMapUniverseMap",
                    "window reason priority: MiniMap first");
                Check((string)buildReason.Invoke(null, new object[] { false, true, true, true, true, true }) == "RichHudTerminal",
                    "window reason priority: RichHudTerminal before others");
            }

            if (readTerminal != null)
            {
                CheckWindowTerminal(readTerminal, new FakeRichTerminal(true), true, true, "RichHud terminal reflection: Visible=true -> open");
                CheckWindowTerminal(readTerminal, new FakeRichTerminal(false), true, false, "RichHud terminal reflection: Visible=false -> closed");
                CheckWindowTerminal(readTerminal, new FakeEmptyTextHud(), false, false, "RichHud terminal reflection: unknown layout -> fallback");
                CheckWindowTerminal(readTerminal, null, false, false, "RichHud terminal reflection: null instance -> fallback");
            }

            if (readText != null)
            {
                CheckWindowText(readText, new FakeTextHud(false, false, false), true, false, false, false, "TextHUD reflection: closed");
                CheckWindowText(readText, new FakeTextHud(true, false, false), true, true, false, false, "TextHUD reflection: PlayerMenuActive=true");
                CheckWindowText(readText, new FakeTextHud(false, true, false), true, false, true, false, "TextHUD reflection: AdminMenuActive=true");
                CheckWindowText(readText, new FakeTextHud(false, false, true), true, false, false, true, "TextHUD reflection: ActiveDialog != null");
                CheckWindowText(readText, new FakeTextHud(true, true, true), true, true, true, true, "TextHUD reflection: menu + dialog");
                CheckWindowText(readText, new FakeEmptyTextHud(), false, false, false, false, "TextHUD reflection: unknown layout -> fallback");
            }

            MethodInfo readRichState = windowType.GetMethod(
                "ReadRichHudState",
                BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(int), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType() },
                null);
            Check(readRichState != null, "ModWindowState.RichHud state hook present");
            if (readRichState != null)
            {
                try
                {
                    RichHudFramework.UI.Server.RichHudTerminal.Open = true;
                    RichHudFramework.UI.Server.RebindDialog.Open = false;
                    object[] ra = new object[] { Environment.TickCount, null, null };
                    readRichState.Invoke(null, ra);
                    Check((bool)ra[1] && !(bool)ra[2],
                        "RichHUD fallback: static Open read when instance is null");

                    FieldInfo instField = typeof(RichHudFramework.UI.Server.RichHudTerminal).GetField(
                        "_instance", BindingFlags.NonPublic | BindingFlags.Static);
                    instField.SetValue(null, new FakeEmptyTextHud());
                    ra = new object[] { Environment.TickCount, null, null };
                    readRichState.Invoke(null, ra);
                    Check((bool)ra[1] && !(bool)ra[2],
                        "RichHUD fallback: static Open read when instance layout unreadable");
                    instField.SetValue(null, null);

                    RichHudFramework.UI.Server.RichHudTerminal.Open = false;
                    RichHudFramework.UI.Server.RebindDialog.Open = true;
                    ra = new object[] { Environment.TickCount, null, null };
                    readRichState.Invoke(null, ra);
                    Check(!(bool)ra[1] && (bool)ra[2],
                        "RichHUD RebindDialog static Open read");
                    RichHudFramework.UI.Server.RebindDialog.Open = false;

                    // Stale cached type from an older script assembly: throttled revalidation.
                    FieldInfo richTypeField = windowType.GetField("_richTerminalType", BindingFlags.NonPublic | BindingFlags.Static);
                    FieldInfo richSearchedField = windowType.GetField("_richTerminalTypeSearched", BindingFlags.NonPublic | BindingFlags.Static);
                    FieldInfo richTickField = windowType.GetField("_lastRichTerminalTypeSearchTick", BindingFlags.NonPublic | BindingFlags.Static);
                    FieldInfo richMemberTypeField = windowType.GetField("_richTerminalMemberType", BindingFlags.NonPublic | BindingFlags.Static);
                    Check(richTypeField != null && richSearchedField != null
                        && richTickField != null && richMemberTypeField != null,
                        "ModWindowState type revalidation hooks present");
                    if (richTypeField != null && richSearchedField != null
                        && richTickField != null && richMemberTypeField != null)
                    {
                        Type altType = typeof(FakeAltRichTerminal);
                        richTypeField.SetValue(null, altType);
                        richSearchedField.SetValue(null, true);
                        richMemberTypeField.SetValue(null, altType);
                        richTickField.SetValue(null, Environment.TickCount);
                        ra = new object[] { Environment.TickCount, null, null };
                        readRichState.Invoke(null, ra);
                        Check(!(bool)ra[1] && ReferenceEquals(richTypeField.GetValue(null), altType),
                            "RichHUD stale type revalidation is throttled");

                        RichHudFramework.UI.Server.RichHudTerminal.Open = true;
                        richTickField.SetValue(null, Environment.TickCount - 3000);
                        ra = new object[] { Environment.TickCount, null, null };
                        readRichState.Invoke(null, ra);
                        Type currentRichType = typeof(RichHudFramework.UI.Server.RichHudTerminal);
                        Check((bool)ra[1]
                            && ReferenceEquals(richTypeField.GetValue(null), currentRichType)
                            && ReferenceEquals(richMemberTypeField.GetValue(null), currentRichType),
                            "RichHUD stale type revalidates after throttle and refreshes member cache");
                        RichHudFramework.UI.Server.RichHudTerminal.Open = false;
                    }

                    MethodInfo refreshTypeIfDue = windowType.GetMethod("RefreshTypeIfDue", BindingFlags.NonPublic | BindingFlags.Static);
                    Check(refreshTypeIfDue != null, "ModWindowState.RefreshTypeIfDue hook present");
                    if (refreshTypeIfDue != null)
                    {
                        int now = Environment.TickCount;
                        string richTypeName = "RichHudFramework.UI.Server.RichHudTerminal";
                        object[] fa = new object[] { typeof(FakeAltRichTerminal), true, now - 3000, richTypeName, now, "Test" };
                        bool changed = (bool)refreshTypeIfDue.Invoke(null, fa);
                        Check(changed && ReferenceEquals(fa[0], typeof(RichHudFramework.UI.Server.RichHudTerminal))
                            && (bool)fa[1] && (int)fa[2] == now,
                            "RefreshTypeIfDue refreshes cached type after interval");

                        object[] ta = new object[] { typeof(FakeAltRichTerminal), true, now, richTypeName, now, "Test" };
                        bool changedFresh = (bool)refreshTypeIfDue.Invoke(null, ta);
                        Check(!changedFresh && ReferenceEquals(ta[0], typeof(FakeAltRichTerminal)),
                            "RefreshTypeIfDue throttles cached type revalidation");
                    }
                }
                catch (Exception e)
                {
                    Check(false, "RichHUD fallback test failed: " + e.Message);
                }
            }

            if (isAnyOpen != null)
            {
                object[] openArgs = new object[] { null };
                bool open = (bool)isAnyOpen.Invoke(null, openArgs);
                Check(!open && openArgs[0] == null, "no session: ModWindowState.IsAnyWindowOpen()=false");
            }
        }

        // Source-level checks for Rich HUD Master and Text HUD API (if local workshop sources are available).
        string richHudDir = args.Length > 5 ? args[5] : "";
        if (!string.IsNullOrEmpty(richHudDir) && Directory.Exists(richHudDir))
        {
            string masterBinds = ReadIfExists(Path.Combine(richHudDir, "Master", "Config", "MasterBinds.cs"));
            string sharedBinds = ReadIfExists(Path.Combine(richHudDir, "Shared", "UI", "SharedBinds.cs"));
            string terminal = ReadIfExists(Path.Combine(richHudDir, "Master", "UI", "SettingsMenu", "RichHudTerminal.cs"));
            string terminalWindow = ReadIfExists(Path.Combine(richHudDir, "Master", "UI", "SettingsMenu", "TerminalWindow.cs"));
            string rebind = ReadIfExists(Path.Combine(richHudDir, "Master", "UI", "BindManager", "RebindDialog.cs"));
            Check(masterBinds.Contains("{ \"ToggleTerminal\", MyKeys.F2 }"),
                "RichHUD source: F2 bound to ToggleTerminal");
            Check(sharedBinds.Contains("{ \"escape\", RichHudControls.Escape"),
                "RichHUD source: SharedBinds escape control");
            Check(terminal.Contains("public static bool Open") && terminal.Contains("TerminalWindow settingsMenu"),
                "RichHUD source: RichHudTerminal.Open / settingsMenu state");
            Check(terminalWindow.Contains("SharedBinds.Escape.NewPressed") && terminalWindow.Contains("CloseMenu()"),
                "RichHUD source: Escape closes TerminalWindow");
            Check(rebind.Contains("public static bool Open") && rebind.Contains("escape.IsPressed"),
                "RichHUD source: RebindDialog.Open / Escape closes dialog");
        }
        else
        {
            Console.WriteLine("SKIP  RichHUD source dir not found: " + richHudDir);
        }

        string textHudDir = args.Length > 6 ? args[6] : "";
        if (!string.IsNullOrEmpty(textHudDir) && Directory.Exists(textHudDir))
        {
            string modUi = ReadIfExists(Path.Combine(textHudDir, "ModUI.cs"));
            string fontTexture = ReadIfExists(Path.Combine(textHudDir, "FontTexture.cs"));
            Check(modUi.Contains("MySessionComponentDescriptor") && modUi.Contains("UIFun") && modUi.Contains("FontUI"),
                "TextHUD source: UIFun.ModUI session component with FontUI");
            Check(fontTexture.Contains("bool AdminMenuActive") && fontTexture.Contains("bool PlayerMenuActive")
                && fontTexture.Contains("static DialogBox ActiveDialog"),
                "TextHUD source: PlayerMenuActive / AdminMenuActive / ActiveDialog state");
            Check(fontTexture.Contains("IsNewKeyReleased(MyKeys.F2)") && fontTexture.Contains("ChatEntryVisible"),
                "TextHUD source: F2 (with chat visible) opens player menu");
            Check(fontTexture.Contains("IsNewKeyReleased(VRage.Input.MyKeys.F10)"),
                "TextHUD source: F10+Alt opens admin menu");
            Check(fontTexture.Contains("IsNewKeyReleased(VRage.Input.MyKeys.Escape)")
                && fontTexture.Contains("PlayerMenuActive = false;") && fontTexture.Contains("ActiveDialog.Cancel()"),
                "TextHUD source: Escape release closes menu/dialog");
        }
        else
        {
            Console.WriteLine("SKIP  TextHUD source dir not found: " + textHudDir);
        }

        // --- 8. TacMap active destination HUD marker is drawn by TacMap's own overlay, not MyHudMarkerRender.
        string tacDir = args.Length > 3 ? args[3] : "";
        if (!string.IsNullOrEmpty(tacDir) && Directory.Exists(tacDir))
        {
            StringBuilder allSources = new StringBuilder();
            foreach (string file in Directory.GetFiles(tacDir, "*.cs"))
                allSources.Append(File.ReadAllText(file));
            string joined = allSources.ToString();
            Check(!joined.Contains("MyHudMarkerRender") && !joined.Contains("AddGPS("),
                "TacMap sources: no MyHudMarkerRender/AddGPS usage (own overlay renderer)");
            string wpPath = Path.Combine(tacDir, "TacMapWaypointFocus.cs");
            string wp = File.Exists(wpPath) ? File.ReadAllText(wpPath) : "";
            Check(wp.Contains("void DrawTacMapActiveGpsHud()"), "TacMap active destination HUD renderer exists");
            Check(wp.Contains("DrawTacMapGpsDiamond("), "TacMap active destination uses own diamond drawing");
            string sessionPath = Path.Combine(tacDir, "HoloMapSession.cs");
            string sessionSrc = File.Exists(sessionPath) ? File.ReadAllText(sessionPath) : "";
            int drawIdx = sessionSrc.IndexOf("public override void Draw()");
            int largeBranchIdx = drawIdx >= 0 ? sessionSrc.IndexOf("if (_largeMapOpen)", drawIdx) : -1;
            int activeCallIdx = drawIdx >= 0 ? sessionSrc.IndexOf("DrawTacMapActiveGpsHud();", drawIdx) : -1;
            Check(drawIdx >= 0 && largeBranchIdx > drawIdx && activeCallIdx > largeBranchIdx,
                "TacMap Draw calls DrawTacMapActiveGpsHud outside _largeMapOpen branch (works when map closed)");
        }
        else
        {
            Console.WriteLine("SKIP  TacMap source dir not found: " + tacDir);
        }

        // --- 8. Fail-open without a live session: neither detector suppresses GPS.
        try
        {
            MethodInfo minVisible = visType.GetMethod("IsVisible", BindingFlags.Public | BindingFlags.Static);
            MethodInfo tacActive = tacType != null ? tacType.GetMethod("IsActive", BindingFlags.Public | BindingFlags.Static) : null;
            bool min = minVisible != null && (bool)minVisible.Invoke(null, null);
            bool tac = tacActive != null && (bool)tacActive.Invoke(null, null);
            Check(!min, "no session: MinimapVisibility.IsVisible()=false (fail open)");
            Check(!tac, "no session: TacMapVisibility.IsActive()=false (fail open)");
        }
        catch (Exception e)
        {
            Check(false, "no session fail-open test threw: " + e.Message);
        }

        // --- 9. Harmony target preflight against installed game assembly.
        try
        {
            MethodInfo addGps = AccessTools.Method("Sandbox.Game.GUI.HudViewers.MyHudMarkerRender:AddGPS");
            Check(addGps != null, "Harmony target MyHudMarkerRender.AddGPS exists");
            if (addGps != null)
            {
                ParameterInfo[] ps = addGps.GetParameters();
                Check(ps.Length == 1 && ps[0].ParameterType.FullName == "Sandbox.Game.Screens.Helpers.MyGps",
                    "AddGPS signature: (MyGps gps)");
            }

            MethodInfo unhandled = AccessTools.Method("Sandbox.Game.Gui.MyGuiScreenGamePlay:HandleUnhandledInput");
            Check(unhandled != null && !unhandled.IsStatic && unhandled.ReturnType == typeof(void)
                && unhandled.GetParameters().Length == 1 && unhandled.GetParameters()[0].ParameterType == typeof(bool),
                "Harmony target MyGuiScreenGamePlay.HandleUnhandledInput exists: instance void (bool)");

            Type pluginTypeCheck = asm.GetType("MinimapGpsHide.Plugin");
            MethodInfo escapePrefixMethod = pluginTypeCheck != null
                ? pluginTypeCheck.GetMethod("HandleUnhandledInputPrefix", BindingFlags.NonPublic | BindingFlags.Static)
                : null;
            Check(escapePrefixMethod != null && escapePrefixMethod.ReturnType == typeof(bool) && escapePrefixMethod.GetParameters().Length == 0,
                "Plugin.HandleUnhandledInputPrefix exists: static bool ()");

            MethodInfo changeSignal = AccessTools.Method("Sandbox.Game.GUI.HudViewers.MyHudMarkerRender:ChangeSignalMode");
            Check(changeSignal != null && changeSignal.IsStatic && changeSignal.GetParameters().Length == 0
                && changeSignal.ReturnType == typeof(void),
                "Harmony target MyHudMarkerRender.ChangeSignalMode exists: static void ()");

            Type pluginType = asm.GetType("MinimapGpsHide.Plugin");
            MethodInfo postfix = pluginType != null
                ? pluginType.GetMethod("ChangeSignalModePostfix", BindingFlags.NonPublic | BindingFlags.Static)
                : null;
            Check(postfix != null && postfix.ReturnType == typeof(void) && postfix.GetParameters().Length == 0,
                "Plugin.ChangeSignalModePostfix exists: static void ()");

            // --- 9b. v1.7 universal mouse camera lock: Harmony target preflight and helpers.
            Type mouseLockType = asm.GetType("MinimapGpsHide.MouseCameraLock");
            Check(mouseLockType != null, "MouseCameraLock type loaded (v1.7)");
            if (mouseLockType != null)
            {
                MethodInfo getRotPostfix = mouseLockType.GetMethod("GetRotationPostfix", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo lookRotPostfix = mouseLockType.GetMethod("GetLookAroundRotationPostfix", BindingFlags.NonPublic | BindingFlags.Static);
                Check(getRotPostfix != null && getRotPostfix.ReturnType == typeof(void) && getRotPostfix.GetParameters().Length == 2
                    && getRotPostfix.GetParameters()[1].ParameterType.IsByRef,
                    "MouseCameraLock.GetRotationPostfix exists: static void (IMyInput, ref Vector2)");
                Check(lookRotPostfix != null && lookRotPostfix.ReturnType == typeof(void) && lookRotPostfix.GetParameters().Length == 2
                    && lookRotPostfix.GetParameters()[1].ParameterType.IsByRef,
                    "MouseCameraLock.GetLookAroundRotationPostfix exists: static void (IMyInput, ref Vector2)");

                Type inputExt = AccessTools.TypeByName("VRage.Input.MyInputExtensions");
                Check(inputExt != null, "Harmony target type VRage.Input.MyInputExtensions exists");
                MethodInfo getRotation = inputExt != null
                    ? AccessTools.Method(inputExt, "GetRotation", new Type[] { typeof(VRage.Input.IMyInput) })
                    : null;
                MethodInfo getLookRotation = inputExt != null
                    ? AccessTools.Method(inputExt, "GetLookAroundRotation", new Type[] { typeof(VRage.Input.IMyInput) })
                    : null;
                Check(getRotation != null && getRotation.IsStatic && getRotation.ReturnType.FullName == "VRageMath.Vector2",
                    "Harmony target MyInputExtensions.GetRotation(IMyInput) exists: static Vector2");
                Check(getLookRotation != null && getLookRotation.IsStatic && getLookRotation.ReturnType.FullName == "VRageMath.Vector2",
                    "Harmony target MyInputExtensions.GetLookAroundRotation(IMyInput) exists: static Vector2");

                MethodInfo strip = mouseLockType.GetMethod("StripMouseContribution", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo shouldSuppress = mouseLockType.GetMethod("ShouldSuppressInput", BindingFlags.Public | BindingFlags.Static);
                Check(strip != null && shouldSuppress != null, "MouseCameraLock helpers exposed for tests");
                if (strip != null)
                {
                    VRageMath.Vector2 keyboard = new VRageMath.Vector2(1.25f, -3.5f);
                    VRageMath.Vector2 mouse = new VRageMath.Vector2(10f, -4f) * 0.675f;
                    VRageMath.Vector2 result = (VRageMath.Vector2)strip.Invoke(null, new object[] { keyboard + mouse, 10f, -4f });
                    Check(Math.Abs(result.X - keyboard.X) < 1e-4f && Math.Abs(result.Y - keyboard.Y) < 1e-4f,
                        "StripMouseContribution removes only mouse part (keyboard preserved)");
                }
                if (shouldSuppress != null)
                {
                    Check((bool)shouldSuppress.Invoke(null, new object[] { true, true, true }), "mouse lock: installed+ready+map open -> suppress");
                    Check(!(bool)shouldSuppress.Invoke(null, new object[] { false, true, true }), "mouse lock: patches missing -> fail open");
                    Check(!(bool)shouldSuppress.Invoke(null, new object[] { true, false, true }), "mouse lock: mod not cooperating -> fail open (old mod safe)");
                    Check(!(bool)shouldSuppress.Invoke(null, new object[] { true, true, false }), "mouse lock: map closed -> vanilla input");
                }

                // Handshake receive on channel 85624360124 and status on unsubscribe.
                MethodInfo mlSubscribe = mouseLockType.GetMethod("Subscribe", BindingFlags.Public | BindingFlags.Static);
                MethodInfo mlUnsubscribe = mouseLockType.GetMethod("Unsubscribe", BindingFlags.Public | BindingFlags.Static);
                MethodInfo mlTick = mouseLockType.GetMethod("Tick", BindingFlags.Public | BindingFlags.Static);
                FieldInfo modReadyField = mouseLockType.GetField("_modReady", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo patchesField = mouseLockType.GetField("_patchesInstalled", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo loggedActiveField = mouseLockType.GetField("_loggedActive", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo lastSessionFieldMl = mouseLockType.GetField("_lastSession", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo readySessionField = mouseLockType.GetField("_readySession", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo pendingSessionField = mouseLockType.GetField("PendingSession", BindingFlags.NonPublic | BindingFlags.Static);
                Check(mlTick != null && mlTick.ReturnType == typeof(void) && mlTick.GetParameters().Length == 0,
                    "MouseCameraLock.Tick exists: static void ()");
                Check(patchesField != null && loggedActiveField != null && lastSessionFieldMl != null
                    && readySessionField != null && pendingSessionField != null,
                    "MouseCameraLock session reset hooks present");
                try
                {
                    bool sub = mlSubscribe != null && (bool)mlSubscribe.Invoke(null, null);
                    Check(sub, "MouseCameraLock subscribed to mod ready channel 85624360124");
                    if (sub && modReadyField != null)
                    {
                        object lastStatus = null;
                        Action<object> statusHandler = delegate(object p) { lastStatus = p; };
                        bool statusRegistered = false;
                        try
                        {
                            Sandbox.ModAPI.MyAPIUtilities.Static.RegisterMessageHandler(85624360123L, statusHandler);
                            statusRegistered = true;
                        }
                        catch
                        {
                        }
                        try
                        {
                            if (patchesField != null) patchesField.SetValue(null, false);
                            lastStatus = null;
                            Sandbox.ModAPI.MyAPIUtilities.Static.SendModMessage(85624360124L, (object)true);
                            Check((bool)modReadyField.GetValue(null), "handshake: mod ready true -> plugin mod-ready state");
                            if (pendingSessionField != null && readySessionField != null)
                                Check(ReferenceEquals(readySessionField.GetValue(null), pendingSessionField.GetValue(null)),
                                    "handshake: mod ready with null session stores pending sentinel");
                            if (statusRegistered)
                                Check(lastStatus is bool && !(bool)lastStatus,
                                    "handshake: mod ready without patches reports inactive status to mod");
                            lastStatus = null;
                            Sandbox.ModAPI.MyAPIUtilities.Static.SendModMessage(85624360124L, (object)false);
                            Check(!(bool)modReadyField.GetValue(null), "handshake: mod ready false -> plugin fallback state");
                            if (readySessionField != null)
                                Check(readySessionField.GetValue(null) == null,
                                    "handshake: mod not ready clears ready session");
                            if (statusRegistered)
                                Check(lastStatus is bool && !(bool)lastStatus,
                                    "handshake: mod not ready reports inactive status to mod");
                            if (loggedActiveField != null) loggedActiveField.SetValue(null, true);
                            mlUnsubscribe.Invoke(null, null);
                            Check(!(bool)modReadyField.GetValue(null), "handshake: unsubscribe resets mod-ready state");
                            Check(patchesField == null || !(bool)patchesField.GetValue(null),
                                "handshake: unsubscribe resets patches-installed state");
                            Check(loggedActiveField == null || !(bool)loggedActiveField.GetValue(null),
                                "handshake: unsubscribe resets logged active state");
                            Check(lastSessionFieldMl == null || lastSessionFieldMl.GetValue(null) == null,
                                "handshake: unsubscribe resets last session");
                            Check(readySessionField == null || readySessionField.GetValue(null) == null,
                                "handshake: unsubscribe resets ready session");

                            if (patchesField != null && mlSubscribe != null)
                            {
                                patchesField.SetValue(null, true);
                                modReadyField.SetValue(null, false);
                                lastStatus = null;
                                bool sub2 = (bool)mlSubscribe.Invoke(null, null);
                                if (statusRegistered)
                                    Check(sub2 && lastStatus is bool && !(bool)lastStatus,
                                        "handshake: Subscribe reports actual inactive status at init (no premature true)");
                                else
                                    Check(sub2, "handshake: Subscribe succeeds (status not captured)");
                                mlUnsubscribe.Invoke(null, null);
                                Check(!(bool)patchesField.GetValue(null),
                                    "handshake: unsubscribe after init status test resets patches");
                            }
                        }
                        finally
                        {
                            if (statusRegistered)
                            {
                                try { Sandbox.ModAPI.MyAPIUtilities.Static.UnregisterMessageHandler(85624360123L, statusHandler); }
                                catch { }
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Check(false, "mouse lock handshake test failed: " + e.Message);
                }

                // Regression: ready=true sent during BeforeStart (same session) must survive the first Tick.
                MethodInfo applySession = mouseLockType.GetMethod("ApplySession", BindingFlags.NonPublic | BindingFlags.Static);
                Check(applySession != null && readySessionField != null,
                    "MouseCameraLock.ApplySession hooks present");
                if (applySession != null && modReadyField != null && lastSessionFieldMl != null
                    && readySessionField != null && patchesField != null)
                {
                    object lastStatus = null;
                    Action<object> statusHandler = delegate(object p) { lastStatus = p; };
                    bool statusRegistered = false;
                    try
                    {
                        try
                        {
                            Sandbox.ModAPI.MyAPIUtilities.Static.RegisterMessageHandler(85624360123L, statusHandler);
                            statusRegistered = true;
                        }
                        catch
                        {
                        }

                        object sessionA = new object();
                        object sessionB = new object();
                        modReadyField.SetValue(null, true);
                        readySessionField.SetValue(null, sessionA);
                        lastSessionFieldMl.SetValue(null, null);
                        if (loggedActiveField != null) loggedActiveField.SetValue(null, true);
                        applySession.Invoke(null, new object[] { sessionA });
                        Check((bool)modReadyField.GetValue(null)
                            && ReferenceEquals(lastSessionFieldMl.GetValue(null), sessionA)
                            && ReferenceEquals(readySessionField.GetValue(null), sessionA)
                            && (loggedActiveField == null || !(bool)loggedActiveField.GetValue(null)),
                            "handshake: mod ready before first Tick for same session is preserved");

                        patchesField.SetValue(null, true);
                        lastStatus = null;
                        applySession.Invoke(null, new object[] { sessionB });
                        Check(!(bool)modReadyField.GetValue(null)
                            && readySessionField.GetValue(null) == null
                            && ReferenceEquals(lastSessionFieldMl.GetValue(null), sessionB),
                            "handshake: session switch resets mod-ready");
                        if (statusRegistered)
                            Check(lastStatus is bool && !(bool)lastStatus,
                                "handshake: session switch reports inactive status to mod");

                        if (pendingSessionField != null)
                        {
                            object sessionC = new object();
                            object sentinel = pendingSessionField.GetValue(null);
                            modReadyField.SetValue(null, true);
                            readySessionField.SetValue(null, sentinel);
                            lastSessionFieldMl.SetValue(null, null);
                            applySession.Invoke(null, new object[] { sessionC });
                            Check((bool)modReadyField.GetValue(null)
                                && ReferenceEquals(readySessionField.GetValue(null), sessionC)
                                && ReferenceEquals(lastSessionFieldMl.GetValue(null), sessionC),
                                "handshake: pending ready sentinel resolves to first real session");
                        }
                    }
                    catch (Exception e)
                    {
                        Check(false, "mouse lock ApplySession test failed: " + e.Message);
                    }
                    finally
                    {
                        if (statusRegistered)
                        {
                            try { Sandbox.ModAPI.MyAPIUtilities.Static.UnregisterMessageHandler(85624360123L, statusHandler); }
                            catch { }
                        }
                        try { mlUnsubscribe.Invoke(null, null); } catch { }
                    }
                }

                // Tick resets handshake state on session switch and Plugin.Update calls Tick.
                if (mlTick != null && modReadyField != null && lastSessionFieldMl != null)
                {
                    try
                    {
                        modReadyField.SetValue(null, true);
                        if (loggedActiveField != null) loggedActiveField.SetValue(null, true);
                        lastSessionFieldMl.SetValue(null, new object());
                        if (readySessionField != null) readySessionField.SetValue(null, null);
                        mlTick.Invoke(null, null);
                        Check(!(bool)modReadyField.GetValue(null)
                            && lastSessionFieldMl.GetValue(null) == null
                            && (loggedActiveField == null || !(bool)loggedActiveField.GetValue(null)),
                            "MouseCameraLock.Tick resets handshake state on session change/null");

                        Type pluginUpdateType = asm.GetType("MinimapGpsHide.Plugin");
                        MethodInfo pluginUpdate = pluginUpdateType != null
                            ? pluginUpdateType.GetMethod("Update", BindingFlags.Public | BindingFlags.Instance)
                            : null;
                        Check(pluginUpdate != null, "Plugin.Update exists");
                        if (pluginUpdate != null)
                        {
                            object pluginInstance = Activator.CreateInstance(pluginUpdateType);
                            modReadyField.SetValue(null, true);
                            if (readySessionField != null) readySessionField.SetValue(null, null);
                            lastSessionFieldMl.SetValue(null, new object());
                            pluginUpdate.Invoke(pluginInstance, null);
                            Check(!(bool)modReadyField.GetValue(null)
                                && lastSessionFieldMl.GetValue(null) == null,
                                "Plugin.Update calls MouseCameraLock.Tick");
                        }
                    }
                    catch (Exception e)
                    {
                        Check(false, "mouse lock Tick test failed: " + e.Message);
                    }
                }
            }

            // --- 9c. v1.8 Jump Drive target channel/reflection helpers.
            Type jdTargetType = asm.GetType("MinimapGpsHide.JumpDriveTarget");
            Check(jdTargetType != null, "JumpDriveTarget type loaded (v1.8)");
            if (jdTargetType != null)
            {
                MethodInfo parse = jdTargetType.GetMethod("TryParseRequest", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo buildResp = jdTargetType.GetMethod("BuildResponse", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo extractSeq = jdTargetType.GetMethod("ExtractSeqOrZero", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo pendingTimeoutField = jdTargetType.GetField("PendingTimeoutMs", BindingFlags.NonPublic | BindingFlags.Static);
                Check(parse != null && buildResp != null && extractSeq != null,
                    "JumpDriveTarget parse/response hooks present");
                int pendingTimeoutMs = -1;
                if (pendingTimeoutField != null)
                {
                    try { pendingTimeoutMs = Convert.ToInt32(pendingTimeoutField.GetRawConstantValue()); }
                    catch { }
                }
                Check(pendingTimeoutMs == 5000,
                    "JumpDriveTarget PendingTimeoutMs is 5000 (below mod ~10s wait)");
                if (extractSeq != null)
                {
                    Check((int)extractSeq.Invoke(null, new object[] { "JDTARGET|17|1|x|0|0|0|1" }) == 17,
                        "ExtractSeqOrZero parses valid payload seq");
                    Check((int)extractSeq.Invoke(null, new object[] { "BAD|42|xyz" }) == 42,
                        "ExtractSeqOrZero parses seq from malformed payload");
                    Check((int)extractSeq.Invoke(null, new object[] { "BAD" }) == 0
                        && (int)extractSeq.Invoke(null, new object[] { "" }) == 0
                        && (int)extractSeq.Invoke(null, new object[] { null }) == 0,
                        "ExtractSeqOrZero falls back to 0");
                }
                MethodInfo onRequestHook = jdTargetType.GetMethod("OnRequest", BindingFlags.NonPublic | BindingFlags.Static);
                if (onRequestHook != null)
                {
                    object lastResponse = null;
                    int responseCount = 0;
                    Action<object> responseHandler = delegate(object p) { lastResponse = p; responseCount++; };
                    bool responseRegistered = false;
                    try
                    {
                        Sandbox.ModAPI.MyAPIUtilities.Static.RegisterMessageHandler(85624360126L, responseHandler);
                        responseRegistered = true;
                    }
                    catch
                    {
                    }
                    try
                    {
                        onRequestHook.Invoke(null, new object[] { "BAD|42|xyz" });
                        Check(responseCount == 1 && lastResponse is string
                            && (string)lastResponse == "JDERR|42|bad format",
                            "JumpDriveTarget parse error replies once with extracted seq");

                        responseCount = 0;
                        lastResponse = null;
                        onRequestHook.Invoke(null, new object[] { "" });
                        Check(responseCount == 0, "JumpDriveTarget empty payload produces no response");
                    }
                    catch (Exception e)
                    {
                        Check(false, "JumpDriveTarget parse error seq test failed: " + e.Message);
                    }
                    finally
                    {
                        if (responseRegistered)
                        {
                            try { Sandbox.ModAPI.MyAPIUtilities.Static.UnregisterMessageHandler(85624360126L, responseHandler); }
                            catch { }
                        }
                    }
                }
                if (parse != null)
                {
                    string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("Target (JD)"));
                    string payload = "JDTARGET|7|-123456|" + b64 + "|100.5|-200.25|300.75|12345,67890";
                    object[] pa = new object[] { payload, 0, 0, "", default(VRageMath.Vector3D), null, "" };
                    bool ok = (bool)parse.Invoke(null, pa);
                    long[] ids = pa[5] as long[];
                    VRageMath.Vector3D v = (VRageMath.Vector3D)pa[4];
                    Check(ok && (int)pa[1] == 7 && (int)pa[2] == -123456 && (string)pa[3] == "Target (JD)"
                        && Math.Abs(v.X - 100.5) < 1e-6 && Math.Abs(v.Y + 200.25) < 1e-6 && Math.Abs(v.Z - 300.75) < 1e-6
                        && ids != null && ids.Length == 2 && ids[0] == 12345 && ids[1] == 67890,
                        "JumpDriveTarget.TryParseRequest parses seq/hash/name/coords/ids");

                    object[] paBad = new object[] { "BAD|1|2|x|0|0|0|1", 0, 0, "", default(VRageMath.Vector3D), null, "" };
                    Check(!(bool)parse.Invoke(null, paBad), "JumpDriveTarget.TryParseRequest rejects bad prefix");
                    object[] paNoIds = new object[] { "JDTARGET|1|2|" + b64 + "|0|0|0|", 0, 0, "", default(VRageMath.Vector3D), null, "" };
                    Check(!(bool)parse.Invoke(null, paNoIds), "JumpDriveTarget.TryParseRequest rejects missing drive ids");
                    object[] paBadCoords = new object[] { "JDTARGET|1|2|" + b64 + "|x|0|0|1", 0, 0, "", default(VRageMath.Vector3D), null, "" };
                    Check(!(bool)parse.Invoke(null, paBadCoords), "JumpDriveTarget.TryParseRequest rejects bad coords");
                }
                if (buildResp != null)
                {
                    Check((string)buildResp.Invoke(null, new object[] { true, false, 7, "2" }) == "JDOK|7|2",
                        "JumpDriveTarget.BuildResponse JDOK format");
                    Check((string)buildResp.Invoke(null, new object[] { false, false, 7, "no drive" }) == "JDERR|7|no drive",
                        "JumpDriveTarget.BuildResponse JDERR format");
                    Check((string)buildResp.Invoke(null, new object[] { false, true, 7, "2" }) == "JDWAIT|7|2",
                        "JumpDriveTarget.BuildResponse JDWAIT format");
                }

                MethodInfo sub = jdTargetType.GetMethod("Subscribe", BindingFlags.Public | BindingFlags.Static);
                MethodInfo unsub = jdTargetType.GetMethod("Unsubscribe", BindingFlags.Public | BindingFlags.Static);
                FieldInfo subField = jdTargetType.GetField("_subscribed", BindingFlags.NonPublic | BindingFlags.Static);
                if (sub != null && unsub != null && subField != null)
                {
                    try
                    {
                        bool subscribed = (bool)sub.Invoke(null, null);
                        Check(subscribed && (bool)subField.GetValue(null), "JumpDriveTarget subscribed to mod channel 85624360125");
                        unsub.Invoke(null, null);
                        Check(!(bool)subField.GetValue(null), "JumpDriveTarget unsubscribe clears subscription");
                    }
                    catch (Exception e)
                    {
                        Check(false, "JumpDriveTarget subscribe test failed: " + e.Message);
                    }
                }

                MethodInfo validateTargets = jdTargetType.GetMethod("ValidateReflectionTargets", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo ensureReflection = jdTargetType.GetMethod("EnsureReflection", BindingFlags.NonPublic | BindingFlags.Static);
                Check(validateTargets != null && ensureReflection != null,
                    "JumpDriveTarget reflection validation hooks present");
                if (validateTargets != null && ensureReflection != null)
                {
                    try
                    {
                        ensureReflection.Invoke(null, null);
                        string validationError = (string)validateTargets.Invoke(null, null);
                        Check(validationError == null,
                            "MyJumpDrive reflection targets validate on installed SE"
                            + (validationError == null ? "" : ": " + validationError));
                    }
                    catch (Exception e)
                    {
                        Check(false, "JumpDriveTarget validation test failed: " + e.Message);
                    }
                }

                MethodInfo jdTick = jdTargetType.GetMethod("Tick", BindingFlags.Public | BindingFlags.Static);
                MethodInfo onRequest = jdTargetType.GetMethod("OnRequest", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo hasPendingField = jdTargetType.GetField("_hasPending", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo pendingPayloadField = jdTargetType.GetField("_pendingPayload", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo pendingSeqField = jdTargetType.GetField("_pendingSeq", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo pendingSessionField = jdTargetType.GetField("_pendingSession", BindingFlags.NonPublic | BindingFlags.Static);
                Check(jdTick != null && onRequest != null && hasPendingField != null
                    && pendingPayloadField != null && pendingSeqField != null && pendingSessionField != null,
                    "JumpDriveTarget pending session hooks present");
                if (jdTick != null && onRequest != null && hasPendingField != null
                    && pendingPayloadField != null && pendingSeqField != null && pendingSessionField != null)
                {
                    try
                    {
                        hasPendingField.SetValue(null, true);
                        pendingPayloadField.SetValue(null, "JDTARGET|1|2|x|0|0|0|1");
                        pendingSeqField.SetValue(null, 1);
                        pendingSessionField.SetValue(null, new object());
                        jdTick.Invoke(null, null);
                        Check(!(bool)hasPendingField.GetValue(null)
                            && pendingPayloadField.GetValue(null) == null
                            && pendingSessionField.GetValue(null) == null,
                            "JumpDriveTarget.Tick clears pending on session change without response");

                        hasPendingField.SetValue(null, true);
                        pendingPayloadField.SetValue(null, "OLD");
                        pendingSeqField.SetValue(null, 42);
                        pendingSessionField.SetValue(null, null);
                        onRequest.Invoke(null, new object[] { "BAD|1|2" });
                        Check(!(bool)hasPendingField.GetValue(null) && pendingPayloadField.GetValue(null) == null,
                            "JumpDriveTarget new request cancels previous pending before parsing");

                        string b64v = Convert.ToBase64String(Encoding.UTF8.GetBytes("Wait me"));
                        string waitPayload = "JDTARGET|7|123|" + b64v + "|0|0|0|12345";
                        onRequest.Invoke(null, new object[] { waitPayload });
                        Check((bool)hasPendingField.GetValue(null)
                            && (int)pendingSeqField.GetValue(null) == 7
                            && (string)pendingPayloadField.GetValue(null) == waitPayload,
                            "JumpDriveTarget request with missing GPS creates pending");
                        jdTick.Invoke(null, null);
                        Check(!(bool)hasPendingField.GetValue(null)
                            && pendingSessionField.GetValue(null) == null,
                            "JumpDriveTarget.Tick clears pending when session is null");
                    }
                    catch (Exception e)
                    {
                        Check(false, "JumpDriveTarget pending test failed: " + e.Message);
                    }
                    finally
                    {
                        try
                        {
                            hasPendingField.SetValue(null, false);
                            pendingPayloadField.SetValue(null, null);
                            pendingSeqField.SetValue(null, 0);
                            pendingSessionField.SetValue(null, null);
                        }
                        catch { }
                    }
                }

                Type jdGameType = AccessTools.TypeByName("Sandbox.Game.Entities.MyJumpDrive");
                Check(jdGameType != null, "Harmony/reflection target MyJumpDrive exists");
                if (jdGameType != null)
                {
                    const BindingFlags pFlags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                    Check(jdGameType.GetField("m_selectedGps", pFlags) != null
                        && jdGameType.GetField("m_targetSync", pFlags) != null
                        && jdGameType.GetField("m_selectedBeaconId", pFlags) != null
                        && jdGameType.GetField("m_jumpTarget", pFlags) != null
                        && jdGameType.GetMethod("SelectTarget", pFlags, null, Type.EmptyTypes, null) != null,
                        "MyJumpDrive reflection targets: m_selectedGps/m_targetSync/m_selectedBeaconId/m_jumpTarget/SelectTarget");
                }
            }

            Version pluginVersion = asm.GetName().Version;
            Check(pluginVersion != null && pluginVersion.Major == 1 && pluginVersion.Minor == 8 && pluginVersion.Build == 0 && pluginVersion.Revision == 0,
                "assembly version is 1.8.0.0");
        }
        catch (Exception e)
        {
            Console.WriteLine("note: Harmony preflight could not run: " + e.Message);
        }

        Console.WriteLine();
        Console.WriteLine("Passed: " + _passed + ", Failed: " + _failed);
        Environment.Exit(_failed == 0 ? 0 : 1);
    }

    private static void CheckEscapeComp(MethodInfo readComp, object component, bool expectedSuccess, bool expectedOpen, string name)
    {
        object[] args = new object[] { component, null, null };
        readComp.Invoke(null, args);
        bool success = (bool)args[1];
        bool open = (bool)args[2];
        Check(success == expectedSuccess && open == expectedOpen, name);
    }

    private static string ReadIfExists(string path)
    {
        return File.Exists(path) ? File.ReadAllText(path) : "";
    }

    private static void CheckWindowTerminal(MethodInfo readTerminal, object instance, bool expectedSuccess, bool expectedOpen, string name)
    {
        object[] args = new object[] { instance, null, null };
        readTerminal.Invoke(null, args);
        Check((bool)args[1] == expectedSuccess && (bool)args[2] == expectedOpen, name);
    }

    private static void CheckWindowText(MethodInfo readText, object instance, bool expectedSuccess, bool player, bool admin, bool dialog, string name)
    {
        object[] args = new object[] { instance, null, null, null, null };
        readText.Invoke(null, args);
        Check((bool)args[1] == expectedSuccess
            && (bool)args[2] == player
            && (bool)args[3] == admin
            && (bool)args[4] == dialog, name);
    }

    private static bool TryParseMode(MethodInfo tryParse, string text, out int mode)
    {
        object[] args = new object[] { text, null };
        bool ok = (bool)tryParse.Invoke(null, args);
        mode = args[1] is int ? (int)args[1] : -1;
        return ok;
    }

    private static bool Gps(MethodInfo shouldSuppress, bool isObjective, long contractId, bool minimapVisible, bool tacMapActive, object mode)
    {
        return (bool)shouldSuppress.Invoke(null, new object[] { isObjective, contractId, minimapVisible, tacMapActive, mode });
    }

    private static bool Eval(MethodInfo evaluate, bool showMap, bool hideWithHud, bool hideInMenus, bool cockpitOnly, bool tss, bool isHidden, bool universeActive, int hudState, bool inCockpit, bool inMenu)
    {
        object result = evaluate.Invoke(null, new object[] { showMap, hideWithHud, hideInMenus, cockpitOnly, tss, isHidden, universeActive, hudState, inCockpit, inMenu });
        return (bool)result;
    }

    private static void CheckTacComp(MethodInfo evalComp, object component, bool expectedSuccess, bool expectedActive, string name)
    {
        object[] args = new object[] { component, null, null, null };
        evalComp.Invoke(null, args);
        bool success = (bool)args[1];
        bool active = (bool)args[2];
        Check(success == expectedSuccess && active == expectedActive, name);
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        byte[] r = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, r, 0, a.Length);
        Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
        return r;
    }
}

// Offline stand-ins for the Rich HUD Master static Open fallback check.
namespace RichHudFramework.UI.Server
{
    public class RichHudTerminal
    {
        private static object _instance;

        public static bool Open { get; set; }
    }

    public class RebindDialog
    {
        public static bool Open { get; set; }
    }
}
