# Minimap GPS Hide (клиентский Pulsar-плагин)

## Назначение

**Основной целевой мод:** наш форк **SE MiniMap (RADAR) — GPS Inbox & Tracking Fork** (Workshop
`3857123420`). Плагин предназначен в основном для него: скрывает обычные ванильные HUD GPS-маркеры,
чтобы они не дублировались с отрисовкой GPS на HUD-миникарте форка, сохраняет ванильный H-режим
сигналов и делает первый `Escape` закрывающим окна мода (глобальную карту форка, а также Rich HUD
Master / Text HUD API) без открытия ванильного меню; совместим с форком и работает с ним из коробки.

**Совместимость с папками/дистанцией GPS:** плагин не читает и не меняет `Description`, имена,
теги папок и список GPS, поэтому **GPS Folders** (`StarCpt/SE-GpsFolders`) и наш форк
**GPS Distance Helper - GPS Folders Compatible** (Workshop `3856912495`, сохраняет префикс
`f:<folder>\n`) работают вместе с ним: обычные HUD-маркеры лишь пропускаются в
`MyHudMarkerRender.AddGPS`, а папки, список GPS в терминале и полноэкранные карты используют
нетронутые записи GPS. Цели Harmony-патчей (`MyHudMarkerRender.AddGPS`,
`MyHudMarkerRender.ChangeSignalMode`, `MyGuiScreenGamePlay.HandleUnhandledInput`) не пересекаются с
патчами SE-GpsFolders (`MyGpsCollection.ScanText`, `MyGps.ConvertToString`,
`MyTerminalGpsController.*`, `MyGuiScreenTerminal.CreateGpsPageControls`); GPS Distance Helper —
игровой скрипт, который только переписывает `IMyGps.Description`, Harmony-патчей у него нет.
Проверено по исходникам и совместной загрузкой всех трёх в одной сессии (лог Pulsar 2.4.3 Interim:
GPS Folders включён, GPS Distance Helper `3856912495` загружен, патчи MinimapGpsHide установлены);
отдельный игровой тест всех команд папок/дистанции вместе всё же рекомендуется.

Скрывает ванильные HUD GPS-маркеры (только обычные GPS: `ContractId == 0 && !IsObjective`).
**Режим по умолчанию — `Always`:** обычные ванильные GPS не показываются в основном игровом HUD
ВСЕГДА (не только при открытой миникарте/карте). Они остаются доступны на полноэкранных картах
(TacMap — список WAYPOINTS и 3D-карта; глобальная карта форка MiniMap) и в виде собственного
HUD-маркера активной цели TacMap (двойной клик в TacMap; рисуется оверлеем TacMap независимо от
ванильных GPS и `MyHudMarkerRender`). Цели и контрактные GPS всегда остаются ванильными.

**Новое в v1.7 (для MiniMap fork v1.5.66+):**
- **Универсальная блокировка мышиного вращения камеры/головы/орбиты/турели под открытой глобальной картой MiniMap:** Harmony-postfix на `VRage.Input.MyInputExtensions.GetRotation(IMyInput)` и `GetLookAroundRotation(IMyInput)` вычитает только мышиную часть `(GetMouseYForGamePlayF, GetMouseXForGamePlayF) * 0.675`, пока открыта карта форка (канал `85624360121` / живой `UniverseMap.IsActive`). Покрываются первое/третье лицо и орбитальный обзор во всех сиденьях (обычные кресла, DLC Jump Seat, складные/пассажирские, кровати, крио, столы), персонаж, камерные блоки, турели, прожекторы и спектатор; клавиатурное вращение/полёт/управление кораблём, курсор/клики/колесо карты не затрагиваются, после закрытия карты vanilla-обзор сразу возвращается.
- **Безопасный handshake с форком (каналы `85624360123`/`85624360124`):** плагин включает блокировку только после подтверждения мода, а мод пропускает свой старый seat pre-offset/повторный `MoveAndRotate` без мыши только пока плагин сообщает, что его патчи установлены. Старые пары мод/плагин сохраняют прежнее поведение (без двойного вычитания и регрессий).
- **Версия:** плагин `1.7`, `AssemblyVersion`/`FileVersion` `1.7.0.0`; офлайн-тесты: 191 passed на v1.7 (202 passed на v1.7.1, включая тесты Harmony-целей/сигнатур, математики мышиной части, handshake и кэша ShowVanillaGps).

**Новое в v1.8 (для MiniMap fork v1.5.69+):**
- **Цель Jump Drive из INBOX (`Alt+RMB`):** форк создаёт/находит рабочую GPS с уже скорректированными координатами (недопрыг: гравитация/планета/луна — 50 км по умолчанию, астероид/ORE в космосе — 1 км, космос/станция — 0; смещения настраиваются в Player Menu и `/map jdgrav` / `/map jdspace`) и отправляет hash/имя/координаты GPS + EntityId работающих доступных Jump Drive на контролируемом гриде по каналу `85624360125`. Плагин повторяет выбор цели терминала через reflection на `Sandbox.Game.Entities.MyJumpDrive`: `m_selectedGps` = GPS игрока, вызов приватного `SelectTarget()` (устанавливает `m_targetSync.Value = gps.Hash` и `m_selectedBeaconId.Value = 0`), проверка/fallback sync-значения и установка `m_jumpTarget`; `Jump()`/автопилот не вызываются. Ответ на канале `85624360126`: `JDOK|seq|count`, `JDERR|seq|reason`, `JDWAIT|seq|count` (если только что созданная GPS ещё не пришла в список игрока — ретраи до 5 с). Затрагиваются только свои/доступные работающие Jump Drive; меняется только штатное синхронизируемое состояние выбора цели (сеть — обычной синхронизацией игры, своих сетевых вызовов и записи сейвов нет).
- **Усиление по ревью (2026-12-19):** состояние готовности mouse-lock сбрасывается при смене мира/сессии, reflection состояния карты не вызывается без handshake и установленных патчей, фактический статус handshake всегда отправляется моду; pending-запросы Jump Drive привязаны к сессии и отменяются новым запросом; состояние из mod-message привязано к сессии; fallback Rich HUD и reflection-поиски кэшируются/троттлятся; шаги `Init` завершаются независимо.
- **Версия:** плагин `1.8`, `AssemblyVersion`/`FileVersion` `1.8.0.0`; офлайн `./test.sh`: 261 passed, 0 failed без внешних фикстур (273 passed с ними).

**Исправления v1.7.1:**
- `Description` в `MinimapGpsHide.xml`/PluginHub-манифесте сокращён до 964 символов (лимит Pulsar 1000), `Tooltip` — до одной короткой фразы (110 символов).
- `MiniMapVanillaGps.IsShowVanillaGps` кэширует единственное значение последнего опроса `GetState` (`_lastValue`), поэтому между опросами не возвращает устаревшее reflection-значение при fallback на канал (нет мигания при переименовании поля `SaveDataBasic.ShowVanillaGps`).
- README синхронизирован с кодом: полный список Harmony-патчей (AddGPS, ChangeSignalMode, HandleUnhandledInput, 7 zoom-префиксов, 2 mouse-rotation postfix), алиасы `HideMode=Never`/`Off`/`None` (и ключ `Mode`), отписка в Dispose от обоих каналов `85624360121`/`85624360122` и handshake `85624360124`.
- Версия `1.7.1`, `AssemblyVersion`/`FileVersion` `1.7.1.0`; офлайн `./test.sh`: 202 passed, 0 failed (включая новые тесты кэша ShowVanillaGps и `HideMode=Never`/`Off`/`None`).

**Новое в v1.6 (для MiniMap fork v1.5.59+):**
- **«Show vanilla GPS markers»:** переключатель в меню игрока форка MiniMap (и команда `/map vanillagps on|off`, сохраняется в конфиге мира; по умолчанию выключен) приходит в плагин по каналу mod-message `85624360122` (bool; резервно — reflection `SaveDataBasic.ShowVanillaGps` живого компонента `MiniMap.MiniMap`). Пока включён — плагин НЕ скрывает обычные ванильные GPS (H-режим/цели/контракты не задействованы); выключение сразу возвращает скрытие. Если мода/переключателя нет — плагин работает как раньше, без ошибок. Ручной fallback в конфиге: `HideMode=Never`.
- **Подавление зума колесом под открытой глобальной картой MiniMap:** Harmony-префиксы на `MyCameraBlock.ChangeZoom/ChangeZoomPrecise`, `MyLargeTurretBase.ChangeZoom/ChangeZoomPrecise`, `MySearchlight.ChangeZoom/ChangeZoomPrecise`, `MyThirdPersonSpectator.UpdateZoom` возвращают false, пока открыта карта форка (канал `85624360121` / reflection `UniverseMap.IsActive`). Колесо над картой работает только для карты/инбокса; после закрытия карты обычный зум возвращается.

Дополнительно поддерживается режим `OnlyWhenMapsVisible` (прежнее поведение): обычные GPS скрываются
только пока видима HUD-миникарта SE MiniMap (workshop `1939217705` / форк `minimap-gps-fix`) ИЛИ
открыта полноэкранная 3D-карта TacMap (workshop `3837188421`). Режим задаётся в
`<UserData>/Storage/MinimapGpsHide.cfg` — это `%APPDATA%\SpaceEngineers\Storage\MinimapGpsHide.cfg`
(Windows/Proton) или `~/.config/SpaceEngineers/Storage/MinimapGpsHide.cfg` (native Linux Pulsar),
не в кэше плагина, поэтому настройки переживают обновления/пересборку Pulsar: `HideMode=Always`
(по умолчанию), `HideMode=OnlyWhenMapsVisible` или `HideMode=Never` (алиасы `all`, `maps`, `Off`, `None`; ключ `Mode`; старая однострочная форма
`Always`/`OnlyWhenMapsVisible` тоже читается). Если нового файла ещё нет, плагин один раз читает старый
`MinimapGpsHide.cfg` рядом с DLL (миграция) и сохраняет в `Storage`; каталог `Storage` создаётся
автоматически. Если файла нет — `Always`.

**Сохранение режима H:** плагин запоминает и восстанавливает ванильный режим отображения сигналов H
(`MyHudMarkerRender.SignalDisplayMode`) в `MinimapGpsHide.cfg` (`SignalDisplayMode=...`) и применяет его
при загрузке мира/сессии (и при смене мира). В SE 1.211.19 у H **четыре** состояния (enum `SignalMode`):
`DefaultMode` (0, стандартный/минимальный — с затуханием и группировкой), `FullDisplay` (1 — все сигналы
сразу, без затухания), `NoNames` (2 — маркеры без имён) и `Off` (3 — все ванильные сигналы скрыты);
`H` переключает их по кругу `0 → 1 → 2 → 3 → 0` (и radial-menu action Toggle Signals делает то же).
Плагин сохраняет именно текущее enum-значение, поэтому после перезахода восстанавливается ровно
выбранное состояние (full/minimal/hidden/NoNames) и то же ванильное поведение с галочкой `Always
Visible`: в `DefaultMode`/`FullDisplay`/`NoNames` POI с `AlwaysVisible` остаётся видимым (в `NoNames`
имя тоже остаётся у `AlwaysVisible`), в `Off` ванильные POI не создаются вообще. Наши обычные GPS
(`ContractId == 0 && !IsObjective`) всё равно скрываются фильтром плагина всегда (включая `Always
Visible`) — это не конфликтует с H: H сохраняется и влияет на остальные ванильные сигналы, цели и
контракты (они не подавляются нашим фильтром). Кнопка `H` для скрытия GPS **больше не нужна** —
обычные GPS скрыты плагином; `H` управляет прочими ванильными сигналами (маяки, антенны и т.п.), и
TacMap может один раз показать свою подсказку про H — она безвредна.

Форк MiniMap сам рисует GPS на HUD (в радиусе `MapRange` — иконки на радаре, за радиусом — стрелки по
ободку/окружности) и на своей глобальной карте. TacMap на полноэкранной 3D-карте сам рисует GPS-ромбы и
список WAYPOINTS. Плагин нужен только чтобы ванильные маркеры не дублировались и не засоряли экран.
С оригинальным (не форкнутым) MiniMap обычные GPS на HUD будут скрыты без замены — используйте плагин
с форком, который рисует GPS.

## Escape при открытых окнах MiniMap / Rich HUD Master / Text HUD API

Harmony **Prefix** на `Sandbox.Game.Gui.MyGuiScreenGamePlay.HandleUnhandledInput(bool)` подавляет
открытие ванильного меню/паузы по raw `Escape`/`MAIN_MENU` на один кадр, если открыто любое из:

1. **Глобальная карта форка MiniMap** (`UniverseMap`): состояние из живого компонента
   `MiniMap.MiniMap` → `UniverseMap.IsActive` (reflection) или из mod-сообщения канала `85624360121`
   (`MiniMapTacticalState`, `bool mapOpen`, форк v1.5.17+). Мод сам закрывает карту по raw Escape в
   `MiniMap.HandleInput()` → `Inputs.UpdateUniverseMap()` → `UniverseMap.Hide()`.
2. **Rich HUD Master / RichHudFramework (1965654081):**
   - `F2` (`MasterBinds.ToggleTerminal`) открывает **Rich HUD Terminal** — окно настроек/терминал
     (`RichHudFramework.UI.Server.RichHudTerminal`, `TerminalWindow`, `Open` = `settingsMenu.Visible`;
     страницы модов, включая HUD-редакторы, живут внутри этого же окна); `F1` при открытом чате —
     старая привязка.
   - Внутри него может открываться **RebindDialog** (`RichHudFramework.UI.Server.RebindDialog.Open`).
   - Закрытие по Escape: `TerminalWindow` подписан на `SharedBinds.Escape.NewPressed → CloseMenu()`,
     `RebindDialog.HandleInput` проверяет `escape.IsPressed` → `Exit()`. Обработка идёт в
     `RichHudCore.HandleInput` (модуль `BindManager` в `MySession.HandleInput`), т.е. **после**
     `HandleUnhandledInput` — поэтому Prefix видит окно ещё открытым, подавляет меню, а затем мод
     закрывает окно.
   - Определение открытости (reflection): тип `RichHudFramework.UI.Server.RichHudTerminal` →
     статическое поле `_instance` (если null — окно не инициализировано/закрыто) → приватное поле
     `settingsMenu` → свойство `Visible` (fallback: публичное статическое `Open`); плюс
     `RebindDialog.Open`.
3. **Text HUD API (758597413, UIFun):**
   - Session-компонент `UIFun.ModUI` (`[MySessionComponentDescriptor(AfterSimulation)]`) держит
     `FontUI` (`UIFun.FontTexture`). По `F2` (когда открыт чат, `ChatEntryVisible`) включается
     `PlayerMenuActive` — меню настроек модов «Mod Settings» (`EscMenu`); по `Alt+F10` —
     `AdminMenuActive` (`F11Menu`); диалоги API (color picker/keybind/text/slider/screen input)
     используют статическое поле `FontTexture.ActiveDialog`.
   - Escape обрабатывается в `FontTexture.DialogProcess()` по `IsNewKeyReleased(MyKeys.Escape)`
     (**отпускание** клавиши): сбрасывает `PlayerMenuActive`/`AdminMenuActive` и вызывает
     `ActiveDialog.Cancel()`. На кадре нажатия Escape окно ещё активно → Prefix подавляет ванильное
     меню; на кадре отпускания ванильное меню не срабатывает (оно проверяет только новое нажатие), а
     Text HUD API закрывает окно.
   - Определение открытости (reflection): `MySession.Static.GetComponentByTypeName("UIFun.ModUI")` →
     поле `FontUI` (fallback — статическое поле `FontTexture.instance`) → `PlayerMenuActive`,
     `AdminMenuActive` и статическое `ActiveDialog != null`.
4. Все проверки — в `src/ModWindowState.cs` (плюс `src/MiniMapEscape.cs` для MiniMap), в `try/catch`,
   fail-open: при ошибке/отсутствии мода окно считается закрытым. Если ни одно окно не открыто,
   Prefix возвращает `true` — обычный Escape открывает ванильное меню/паузу как раньше.
5. Взаимодействие с фильтром GPS (`AddGPS`) и сохранением H-режима (`ChangeSignalMode`) отсутствует —
   это отдельный патч ввода; моды получают Escape без изменений.

## Как работает

- Harmony **Prefix** на `Sandbox.Game.GUI.HudViewers.MyHudMarkerRender.AddGPS(MyGps gps)`:
  возвращает `false` (пропускает оригинал), если GPS обычный и `GpsFilter.ShouldSuppress(...)`:
  - `Always` (по умолчанию): всегда `true` для обычных GPS; `false` для целей (`IsObjective`) и
    контрактных (`ContractId != 0`);
  - `OnlyWhenMapsVisible`: `true` только если `MinimapVisibility.IsVisible()` ИЛИ
    `TacMapVisibility.IsActive()`.
  В режиме `Always` детекторы MiniMap/TacMap не опрашиваются в каждом кадре (только логируется режим
  при инициализации). `AddGPS` в SE 1.211.19 вызывается только из
  `MyGuiScreenHudSpace.DrawGpsMarkers` (проверено по IL). `HideMode=Never` (алиасы `Off`/`None`) — обычные GPS не скрываются (ручной fallback, эквивалент тумблера «Show vanilla GPS markers»).
- Harmony **Postfix** на `MyHudMarkerRender.ChangeSignalMode()` сохраняет H-режим сразу при нажатии H; плюс опрос в `Update` (подробно ниже).
- Harmony **Prefix** на `Sandbox.Game.Gui.MyGuiScreenGamePlay.HandleUnhandledInput(bool)` подавляет ванильное меню по первому Escape, пока открыто окно мода (подробно в разделе Escape выше).
- Harmony **Prefixes (7)** подавляют зум колесом под открытой глобальной картой MiniMap: `MyCameraBlock.ChangeZoom/ChangeZoomPrecise`, `MyLargeTurretBase.ChangeZoom/ChangeZoomPrecise`, `MySearchlight.ChangeZoom/ChangeZoomPrecise`, `MyThirdPersonSpectator.UpdateZoom`.
- Harmony **Postfixes (2, v1.7)** на `VRage.Input.MyInputExtensions.GetRotation(IMyInput)` и `GetLookAroundRotation(IMyInput)`: пока открыта глобальная карта MiniMap, вычитается только мышиная часть `(GetMouseYForGamePlayF, GetMouseXForGamePlayF) * 0.675`; клавиатура/джойстик/карта не затронуты. Покрыты первое/третье лицо и орбита во всех сиденьях (включая DLC Jump Seat, складные/пассажирские, кровать/крио/стол), персонаж, камерные блоки, турели, прожекторы и спектатор. Handshake с форком v1.5.66+ по каналам `85624360123`/`85624360124` отключает старый fallback мода, пока патчи плагина установлены (без двойного вычитания); старый мод/ошибка патча — fail open.
- «Show vanilla GPS markers»: канал `85624360122` + reflection fallback `SaveDataBasic.ShowVanillaGps`; `IsShowVanillaGps` опрашивает `GetState` не чаще 200 мс и кэширует ровно один результат в `_lastValue` (v1.7.1) — без рассинхрона канала и reflection между опросами.
- `Dispose`: отписка от всех mod-message каналов (`85624360121` состояние карты, `85624360122` ShowVanillaGps, `85624360124` handshake с финальным статусом в `85624360123`, `85624360125` Jump Drive target / ответ `85624360126`), сброс состояния mouse-lock/bus/pending и снятие только своих Harmony-патчей (`UnpatchAll(_harmony.Id)`).
- Видимость HUD-миникарты (SE MiniMap/форк) — используется в режиме `OnlyWhenMapsVisible`:
  1. Основной путь — живой session-компонент `MiniMap.MiniMap` через
     `MySession.Static.GetComponentByTypeName("MiniMap.MiniMap")` (+ fallback `"MiniMap"` и скан
     `MySession.m_sessionComponents`). По рефлексии читаются `IsInit`, `DrawAPI.Heartbeat`,
     `SaveDataBasic` (`ShowMap`, `HideMapWithHUD`, `HideMapInMenus`, `ShowOnlyInCockpit`, `TSSMode`,
     `MapRange`, `Origin`), `SaveDataAdmin` (`TSSModeOnly`, `CockpitModeOnly`), `_isHidden`,
     `UniverseMap.IsActive`, `MyHudState`; плюс живые условия `MyAPIGateway.Session.Config.HudState`,
     `MyAPIGateway.Gui.GetCurrentScreen`, `ControlledObject.Entity is IMyShipController`.
  2. Fallback — чтение `Storage/1939217705.sbm_MiniMap/MiniMapBaseConfig.cfg` и `MiniMapAdminConfig.cfg`
     из папки текущего сейва (`MySession.Static.CurrentPath`). XML декодируется вручную (UTF-8/ASCII,
     UTF-16LE/BE с BOM и без; SE пишет декларацию `encoding="utf-16"`, но байты могут быть ASCII).
     Fallback используется только если в текущей сессии реально загружен мод MiniMap (тип
     `MiniMap.MiniMap` найден в загруженных сборках и мод есть в `MySession.Static.Mods`) — иначе
     устаревший конфиг в Storage удалённого мода не подавит GPS.
- Активность полноэкранной карты TacMap (`HoloMap.HoloMapSession`) — используется в режиме
  `OnlyWhenMapsVisible`:
  1. Основной путь — живой session-компонент `HoloMap.HoloMapSession` через
     `MySession.Static.GetComponentByTypeName` (+ fallback `"HoloMapSession"` и скан
     `m_sessionComponents`). Читается приватное поле `_largeMapOpen` (bool, `HoloMapLargeMapControls.cs:99`,
     переключается в `ToggleLargeMap()` по `M`; пока true, `HoloMapSession.Draw()` рисует оверлей 3D-карты)
     и `_hudLargeMapCovering` (флаг интеграции с HoloHUD; при true HoloMap карту не рисует). Карта активна
     при `_largeMapOpen && !_hudLargeMapCovering`.
  2. Fallback внутри компонента: приватное свойство `NativeMapCameraActive` (если поле `_largeMapOpen`
     недоступно).
  3. Fallback без компонента: проверка текущего `MyAPIGateway.Session.CameraController.Entity` и его
     родителей (`Parent`/`CubeGrid`) на `DisplayName == "TacMap_Native_Overhead_Camera_Helper"` — скрытую
     локальную камеру-грид, которую TacMap создаёт на время открытой 3D-карты.
  Собственная HUD-миникарта TacMap (`_visible`) не учитывается — по договорённости HUD-миникарта остаётся
  за SE MiniMap/форком, а TacMap нужен только ради полноэкранной 3D-карты.
- Проверено по исходникам TacMap: активная точка назначения рисуется `DrawTacMapActiveGpsHud()` в
  `HoloMapSession.Draw()` (вне ветки `_largeMapOpen`, т.е. и при закрытой карте) собственными
  биллбордами/`HudRect/HudStroke/HudText`/`MyTransparentGeometry`; TacMap нигде не использует
  `MyHudMarkerRender`/`AddGPS` и не меняет `ShowOnHud` при активации. Поэтому скрытие ванильных GPS
  плагином не влияет на активную цель TacMap.
- **Сохранение/восстановление H (`src/SignalModePersistence.cs`, `src/PluginConfig.cs`):**
  - H (клавиша `MyControlsSpace.TOGGLE_SIGNALS`) обрабатывается в
    `MyHudMarkerRender.Update()`: при нажатии вызывается `public static void ChangeSignalMode()`, который
    (если HUD не minimal) делает `SignalDisplayMode = (SignalDisplayMode + 1) % 4`; тот же метод зовёт
    radial-menu `MyActionToggleSignals.ExecuteAction()`. Поле `SignalDisplayMode` — статическое
    auto-свойство (`<SignalDisplayMode>k__BackingField`) и игра его не сохраняет, поэтому после
    перезапуска оно сбрасывается в `DefaultMode` (0).
  - Harmony **Postfix** на `MyHudMarkerRender.ChangeSignalMode()` (`ChangeSignalModePostfix`) сразу читает
    текущее `SignalDisplayMode` и сохраняет в `<UserData>/Storage/MinimapGpsHide.cfg` строку
    `SignalDisplayMode=<DefaultMode|FullDisplay|NoNames|Off>` (плюс fallback-опрос значения в `Update`).
  - При старте сессии/смене мира (`SignalModePersistence.Tick`, один раз на сессию) сохранённое значение
    применяется через публичный setter `SignalDisplayMode`; если сохранённого значения ещё нет —
    текущий режим не трогается (и запоминается при первом нажатии H). Чтение/запись свойства — через
    кэшированный `PropertyInfo`, `Enum.ToObject`, всё в `try/catch`.
- Все обращения обёрнуты в `try/catch`, ошибки не ломают игру и не подавляют маркеры (fail open).
- Лог в `MyLog.Default` с префиксом `[MinimapGpsHide]`: инициализация/режим/патч, найденные компоненты,
  переходы видимости MiniMap и состояния TacMap (в режиме `OnlyWhenMapsVisible`), ошибки с троттлингом.

## Сборка

Проверено офлайн 2026-12-19 (локальная машина, SE 1.211.19, Pulsar 2.4.3, Mono csc 3.9 / Mono 6.12)
для v1.8; игровая проверка v1.8 в логе Pulsar — 2026-12-18 (CoreCLR):

```bash
./build.sh          # -> dist/MinimapGpsHide.dll + MinimapGpsHide.xml/plugin.xml + MinimapGpsHide.cfg
./test.sh           # офлайн-тесты (GpsFilter, H SignalDisplayMode, Escape/MiniMap/RichHUD/TextHUD, TacMap, AddGPS, zoom/mouse patches, handshake/session reset, Jump Drive target, ShowVanillaGps cache)
```

`build.sh` также генерирует `dist/plugin.xml` (локальный дескриптор Pulsar) из `MinimapGpsHide.xml`.
`build.sh` и `test.sh` поддерживают env-override `SE_DIR`, `BIN64`, `PULSAR`, `HARMONY`, `MONO_API`,
`CSC`; внешние фикстуры в `test.sh` опциональны (`REAL_CFG`, `TACMAP_DIR`, `FORK_DIR`, `RICHHUD_DIR`,
`TEXTHUD_DIR`) — без них соответствующие проверки дают SKIP. Тесты пишут только игнорируемый
`tests/TestRunner.exe` и временные файлы в системном temp. Результат v1.8: 261 passed, 0 failed без
внешних фикстур; 273 passed с ними.

`build.sh` использует `csc` (Mono), ссылается на `Bin64/*.dll` установленного SE и
`Pulsar/Libraries/Legacy/0Harmony.dll` (2.4.2.0). Результирующая сборка ссылается на `mscorlib 4.0.0.0`
(совместима с Pulsar Legacy runtime `CLR`). `MinimapGpsHide.csproj` — эквивалентный SDK-проект
(`net48`) для сборки через `dotnet build` при наличии .NET SDK / reference assemblies.

## Установка в Pulsar (локальная копия)

1. Создать папку `Pulsar/Legacy/Local/MinimapGpsHide/` (на native Linux локальный плагин кладётся
   плоско в `~/.local/share/Pulsar/Legacy/Local/`: `MinimapGpsHide.dll`, `MinimapGpsHide.xml`,
   опционально `MinimapGpsHide.cfg`).
2. Скопировать туда собранный `MinimapGpsHide.dll` и локальный XML-дескриптор (Pulsar ищет `plugin.dll`
   или `<ИмяПапки>.dll`; XML берётся из `<DllName>.xml`). Prebuilt `dist/`/`plugin.xml` в git-репозитории
   больше не хранятся (см. ревью PluginHub); при необходимости сборка прикладывается к GitHub Release.
   `MinimapGpsHide.cfg` теперь хранится в `<UserData>/Storage/` (старый файл рядом с DLL
   мигрируется автоматически). Без cfg действует режим `Always`.
3. Запустить игру через Pulsar, открыть меню плагинов, включить **Minimap GPS Hide** (появится как
   prebuilt local plugin), перезапустить/зайти в мир.
4. Проверить лог игры: строки `[MinimapGpsHide] Harmony prefix installed on ...AddGPS(MyGps)`,
   `Harmony postfix installed on ...MyHudMarkerRender.ChangeSignalMode()`,
   `Harmony prefix installed on Sandbox.Game.Gui.MyGuiScreenGamePlay.HandleUnhandledInput(bool)`,
   `Subscribed to MiniMap UniverseMap state channel 85624360121`,
   `Subscribed to MiniMap Jump Drive target channel 85624360125`,
   `Initialized; hideMode=Always; savedSignalDisplayMode=...`. При открытых окнах MiniMap/Rich HUD/Text HUD
   в логе будут `Mod HUD window state: MiniMapUniverseMap|RichHudTerminal|RichHudRebindDialog|TextHudPlayerMenu|TextHudAdminMenu|TextHudDialog`
   (или `none`) и при нажатии Escape `Suppressed vanilla Escape main menu: <окно> is open ...`. При нажатии H в логе появится
   `Vanilla H signal mode changed to ...; saved to MinimapGpsHide.cfg`, а при следующем входе в мир —
   `Applied saved vanilla H signal mode: ...`.

## Ограничения и риски

- Клиентский плагин без собственного сетевого кода и без записи сейвов; скрытие GPS, Escape/зум/мышь и H-режим локальны. Выбор цели Jump Drive (v1.8) меняет штатное синхронизируемое состояние блока, как это делает терминал, поэтому игра синхронизирует выбор с сервером и другими игроками.
- Подавляются только обычные GPS (`ContractId == 0 && !IsObjective`); цели/контракты остаются ванильными.
- Обычные ванильные GPS (`ContractId == 0 && !IsObjective`) скрываются фильтром `AddGPS` в режиме `Always` (по умолчанию), независимо от открытой карты; тумблер форка «Show vanilla GPS markers» / `HideMode=Never` (`Off`/`None`) отключает скрытие. Цели и контракты остаются ванильными; H управляет прочими ванильными сигналами.
- Зависит от внутренних полей мода `MiniMap.MiniMap` (`IsInit`, `SaveDataBasic`, `_isHidden`,
  `UniverseMap`, `DrawAPI`, `SaveDataAdmin`, `MyHudState`). При обновлении мода/форка с переименованием
  полей сработает fallback на конфиг; при полной несовместимости плагин перестанет подавлять (fail open).
- Зависит от приватного поля `_largeMapOpen` (и `_hudLargeMapCovering`) TacMap `HoloMap.HoloMapSession`.
  При обновлении TacMap с переименованием сработают fallback `NativeMapCameraActive` и проверка
  камеры-helper `TacMap_Native_Overhead_Camera_Helper`; при полной несовместимости плагин перестанет
  подавлять маркеры на карте TacMap (fail open, ошибки в логе).
- TacMap — обычный workshop-мод, его нужно добавить и на сервер, и клиентам (серверный профиль + мир).
- `MyHudMarkerRender.AddGPS` в SE 1.211.19 вызывается только из `DrawGpsMarkers`; после обновления игры
  проверить лог инициализации (`target ... not found`).
- Несовместимости с `GPS Marker Scaling` (патчит `PointOfInterest.Draw`) нет — мы патчим `AddGPS`, а также ввод/зум (v1.6/v1.7); цели этих патчей с `GPS Marker Scaling` и `GPS Folders` (папки/описание GPS не трогаем) не пересекаются.
- Требует, чтобы мод MiniMap/форк был включён в мире; с оригинальным модом без отрисовки GPS обычные
  GPS будут скрыты на HUD (использовать только с форком).

## Публикация в PluginHub и GitHub (подготовлено 2026-12-16)

- Английский README и лицензия: `README.md`, `LICENSE` (MIT).
- Дескриптор PluginHub: `MinimapGpsHide.xml` в корне и копия для PR в
  `pluginhub/Plugins/MinimapGpsHide.xml` (`Id` = GUID `F8ECA89E-C810-4337-9937-931B2BAF43E0`,
  `RepoId` = `ur3ley/pulsar-minimap-gps-hide`, `SourceDirectories` = `src`, `Runtimes` = `CLR,CoreCLR,Mono`).
- Инструкция по публикации (создание репо, push, PR в `StarCpt/PluginHub`) — `pluginhub/PUBLISH.md`;
  текст PR — `pluginhub/PR.md`; подстановка commit SHA — `pluginhub/set-commit.sh <sha>`.
- Ничего не создавалось и не пушилось; для PluginHub после push нужно заменить placeholder `Commit`
  на реальный 40-символьный SHA и убедиться, что `gh` авторизован под нужным аккаунтом (сейчас
  `ur3ley`, скоупы `gist, read:org, repo`, без `workflow`).

## Откат

- В Pulsar: выключить плагин **Minimap GPS Hide** в меню плагинов (или удалить папку
  `Pulsar/Legacy/Local/MinimapGpsHide/`).
- Файлы игры/мода/сейва плагин не изменяет; удаление папки полностью возвращает ванильное поведение.
- Настройки плагина: `<SpaceEngineers user data>/Storage/MinimapGpsHide.cfg` (`HideMode`, `SignalDisplayMode`); удаление файла возвращает `HideMode=Always` и отключает восстановление H.
