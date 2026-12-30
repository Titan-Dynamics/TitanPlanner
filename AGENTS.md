# AGENTS.md

This file provides guidance to coding agents (Claude Code, Codex, Copilot and others) working with code in this repository.

## What this is

Mission Planner is the ArduPilot Ground Control Station (GCS): a large C# / .NET Framework
Windows Forms desktop application for configuring, flashing, planning missions for, and
monitoring ArduPilot/PX4 vehicles over the MAVLink protocol. The same source also targets
Android (Xamarin) and macOS/iOS via a cross-platform library build.

## Build & run

Building is **Windows + Visual Studio 2022 + MSBuild only**. There is no supported build on
Linux/macOS (those platforms only *run* the prebuilt binaries via Mono). Do not expect to
compile this repo in a Linux container.

```bat
git submodule update --init          :: required once; pulls ExtLibs/mono and others
.nuget\nuget.exe restore MissionPlanner.sln
msbuild -v:m -restore -t:Build -p:Configuration=Release MissionPlanner.sln
```

- The main app is built from **`MissionPlanner.sln`** → `MissionPlanner.csproj` (`net472`, `WinExe`).
- Output goes to **`bin\Release\net461\`** (or `bin\Debug\net461\`) — the `net461` folder name is
  intentional (`AppendTargetFrameworkToOutputPath=false`), it is *not* a separate target.
- `build.bat`, `build - debug.bat`, `build - Clean.bat` are the maintainer's local build scripts
  (they also do appx packaging/signing/rsync — not needed for plain builds).
- To import the exact VS workload/component set, use `vs2022.vsconfig` (or `vs2019`/`vs2026`).

### Cross-platform library build (Android / Mac)

`MissionPlannerLib.csproj` (`netstandard2.0`, `library`) recompiles the same sources with
`DefineConstants=...;LIB`. Android packaging is done via `build - Lib.ps1` and
`ExtLibs/Xamarin/Xamarin.Android`. See the `LIB` conditional-compilation note below — it is the
single most important thing to understand before touching shared code.

### CI

GitHub Actions (`.github/workflows/main.yml` = "DotNet Build", plus `android.yml`, `linux.yml`,
`mac.yml`). `main.yml` builds the solution on Windows, runs the `Sysid32Tests`, packages an MSI
and `TitanPlanner.zip` with `checksums.txt` / `version.txt`, and publishes a `development-build`
prerelease on pushes to `development` and a `TitanPlanner-<version>` release on pushes to
`master`; the in-app updater reads those. Release notes (body and the `ChangeLog.txt` asset) come
from `.github/scripts/release-notes.sh`: every commit since the last `TitanPlanner-*` release (for
the development build, what it has that the newest release doesn't), fork commits separated from
upstream's. A pull request merged from a branch of its own is one line, its title, with its commits
collapsed after the list: merge one with a merge commit, not a squash, so its commits stay in the
history. The Linux/macOS workflows build but only publish
releases when running in the upstream ArduPilot repository.

## Tests

`MissionPlannerTests/` is an MSTest project (`MSTest.TestFramework` 2.2.10, `net472`) that
references the main projects. Tests use `[TestClass]` / `[TestMethod]` and `Assert`.

```bat
:: build then run via the VS Test Explorer, or:
vstest.console.exe bin\Release\net461\MissionPlannerTests.dll
:: single test:
vstest.console.exe MissionPlannerTests.dll /Tests:DetectBoardTest
```

Coverage is light and focused on pure logic (board detection, firmware parsing, downloads). CI
runs only the MAVLink `Sysid32Tests`; run the rest locally. When adding tests, mirror the existing
folder layout (`MissionPlannerTests/Utilities`, `/GCSViews`, ...).

## Architecture (the big picture)

The dependency flow is: **transport → protocol → vehicle state → UI**.

- **`Program.cs`** — process entry point and crash/exception handling.
- **`MainV2.cs`** — the main `Form` and central hub. It owns the active connection as the static
  `MainV2.comPort` (a `MAVLinkInterface`), hosts the menu, and swaps the `GCSViews` screens in and
  out of the main window. Most global state hangs off `MainV2`. This file is ~190 KB; navigate by
  symbol, don't read top-to-bottom.
- **`GCSViews/`** — the top-level screens the menu switches between: `FlightData` (HUD/telemetry/
  map), `FlightPlanner` (waypoint/mission editor), `InitialSetup`, `ConfigurationView` (Config/
  Tuning + the many `Config*.cs` sub-panels), `SITL`, `Help`.

### Connection & telemetry stack (in `ExtLibs/`)

- **`ExtLibs/Comms/`** — transport layer implementing `ICommsSerial`: `SerialPort` (`CommsSerialPort.cs`),
  `TcpSerial`, `UdpSerial`, `UdpSerialConnect`, `WebSocket`, `CommsBLE`, `CommsNTRIP`, etc. Pick a transport, hand it
  to the interface.
- **`ExtLibs/Mavlink/` (`MAVLink.csproj`)** — the MAVLink protocol: generated message structs,
  `MavlinkParse` (frame parse/serialize), CRC. Largely machine-generated.
- **`ExtLibs/ArduPilot/Mavlink/`** — the live link logic:
  - `MAVLinkInterface` (`: MAVLink, IMAVLinkInterface`) — reads/writes packets over a transport,
    exposes high-level operations (get/set params, mission up/download, command_long, etc.).
  - `MAVState` — represents a single connected vehicle (sysid/compid) and holds `cs`, its
    `CurrentState`. `MAVList` tracks multiple vehicles on one link.
  - `CurrentState` (`ExtLibs/ArduPilot/CurrentState.cs`) — the decoded, UI-facing telemetry model
    (attitude, position, battery, mode...). Forms/controls bind to `MainV2.comPort.MAV.cs`.
- **`ExtLibs/ArduPilot/`** — the vehicle/domain layer beyond telemetry: firmware
  (`APFirmware`, `Firmwares`), geofences, `BoardDetect`, mission packing.

### Other notable `ExtLibs/` (each is its own csproj; there are ~90)

`Controls/` (custom WinForms controls), `Core/` + `Interfaces/` (shared primitives, the
`ServiceLocator` DI registry, `ICommsSerial`), `Maps/` + `GMap.NET.*` (mapping), `GDAL`/`ProjNet`/
`SharpKml` (geo/projection/KML), `DroneCAN`/`UAVCANFlasher`, `Comms`, plus many vendored DLLs.
The solution has ~93 projects; treat `ExtLibs/` as the bulk of the real functionality.

### Plugins & scripting

- **`Plugin/`** (`Plugin` base class + `PluginLoader`) and **`Plugins/`** (built-in plugins plus
  `exampleNN-*.cs` templates) — plugins are loaded at runtime to extend the UI/behavior.
- **`Script.cs` + `Scripts/`** — IronPython scripting host exposed to users (`cs`, `Script.*` API).

## Conventions & gotchas

- **`LIB` conditional compilation is the #1 trap.** Shared code is compiled both into the desktop
  `Exe` (full `System.Drawing` / `System.Windows.Forms`) and into the netstandard `LIB` build for
  Android/Mac. You will see `extern alias Drawing;` guarded by `#if !LIB`, and `ZZZLibShims.cs`
  provides cross-platform shims (e.g. `MissionPlanner.Drawing`) for the `LIB` build. When adding
  code that touches drawing, WinForms, P/Invoke, or other desktop-only APIs, guard it with
  `#if !LIB` or it will break the Android/Mac build.
- **American spelling.** Write American English everywhere in the repo, never British: UI text, identifiers,
  comments, tests, commit messages and docs (center, centerline, meter, color, gray, behavior, recognize,
  initialize, canceled, modeling). Use the American form when touching text that has the British one.
- **Localization.** Each Form has an English `Name.resx` (the source of truth) plus per-culture
  siblings like `FlightData.ko-KR.resx`, `MainV2.zh-Hans.resx`. App strings go through `Strings.resx`
  / the `L10N` class (`Strings.Culture` is set from the `language` setting). Translations are
  managed via Crowdin (`crowdin.bat`) — **do not hand-edit the non-English `.resx`**; edit the
  English resource and let translation flow back.
- **Update the translations when you add or change a text.** Spanish, French and German are the fork's own catalogs,
  `ExtLibs/Utilities/Translations/{es,fr,de}.po`: the English text as the code has it, and what it is in the language. A text
  that shows (a literal, an interpolated one, or a neutral `.resx`'s) and is new or reworded needs its entry in **all three**
  in the same change, as the English is the key: a reworded one shows in English until its entry is reworded too. Run
  `python ExtLibs/Utilities/Translations/texts.py`, which says what each lacks, has too much of or has wrong, and
  `texts.py missing es` prints the entries to fill in. Values are `{0}`, `{1}`... in the order they come. Keep to the words
  the catalog has already (search it for the term), about as short as the English, and leave ArduPilot parameter names,
  flight modes and units as they are. What is found but isn't a text goes in `skip.txt`.
- **How the catalogs are used.** With one for the language (`L10N.UseCatalog`), the resources load in English and their own
  Spanish, French and German aren't used on the desktop; code goes on with the English and only what shows is translated
  (`Translations.Of`, cached, with patterns for texts that have values in them). `TextRenderer` in the app's namespaces is
  the fork's (`ExtLibs/Controls/TextRenderer.cs`), which translates what it draws and measures: what is typed and flight modes
  go in a `using (TextRenderer.AsIs())` (`ChoiceCell.AsIs`, `DropItem.AsIs`). `Utilities/NativeTexts`, in the theme pass, sets
  the text of what Windows draws (labels, ticks, titles, menus, tooltips), so don't compare a label's `Text` or use it as a key.
  Wrap the text yourself for `Graphics.DrawString` and a tooltip set later, search with `Translations.Has`, and in the HUD only
  whole known texts are translated (`Translations.Exact`), as the vehicle's messages show there. Write a text as a whole
  phrase, not put together from words.
- **WinForms file triplets.** A screen is `Foo.cs` (logic) + `Foo.Designer.cs` (generated layout) +
  `Foo.resx` (embedded resources). Edit the `Designer.cs` through intent, not by hand where possible.
- **`createproj.bat`** regenerates the `<Compile>`/`<EmbeddedResource>` item lists for the csproj by
  scanning the tree — useful when files are added/removed but kept out of sync with the project.
- **`ServiceLocator`** (`ExtLibs/Interfaces/ServiceLocator.cs`) is the lightweight DI used to inject
  platform-specific implementations (resolve with `ServiceLocator.Get<T>()`).
- **Keyboard shortcuts** are methods marked `[KeyboardShortcut(keys, description)]` (`Utilities/KeyboardShortcuts.cs`),
  run by the class's `ProcessCmdKey` through `KeyboardShortcuts.Handle` and listed by the Planner settings page
  under the class's `[KeyboardShortcutScope]`. Add a shortcut that way, not as a `keyData ==` check, or it won't
  be listed; `KeyboardShortcuts.Label` puts a shortcut's keys in a label or tooltip. Plugins' `ProcessCmdKeyCallback`
  handlers each get the key after the shortcuts (`MainV2.PluginsTakeKey`): one that throws is logged, and one built
  against an older planner, which can't run, is dropped.
- **`.editorconfig`** intentionally downgrades many `CAxxxx` analyzer rules to suggestion/silent —
  don't treat those as actionable warnings.
- **`Resources/`** holds icons/images; themes are `*.mpsystheme` files driven by `ThemeManager.cs`.

## TitanPlanner fork notes

This repository is the Titan Dynamics fork of Mission Planner. `CHANGES.md` is the feature-level
summary of everything the fork adds over upstream; update it (and `README.md` if user-facing)
whenever a change lands. It is not a changelog: it describes what the fork does differently today,
in short user-facing lines, so a reader can quickly see the major features and fixes. Leave out root
causes, timings, implementation details and history (no "no longer", "used to", "was removed");
the git log has those. `ChangeLog.txt` is upstream's and is not maintained here.

- **Upstream sync.** `upstream` = `ArduPilot/MissionPlanner`. Merge `upstream/master` into
  `development`, resolve conflicts in favour of the fork's UI (HUD layout, `FlightDataActions`,
  Motor Setup, Battery Monitor, Radio Calibration, themed tabs) while taking upstream's fixes,
  then update the "Upstream Base" section of `CHANGES.md` (the date, and upstream capabilities users
  may notice). Upstream's Servo/Relay and Aux Function tabs are boxes in `FlightDataActions` here, and the
  HUD's right-click Video menu is the Video tab (`FlightPlannerVideoOptions`), so upstream changes to
  them belong there, not back in `FlightData.Designer.cs`. Expect upstream's mechanical changes (e.g. the `byte` → `uint` sysid widening) to also
  apply to fork-only code. Upstream PRs taken before they merge get a line in "Reliability Fixes Over
  Upstream" naming the PR.
- **Line endings.** The repo stores a mix of CRLF and LF blobs and `core.autocrlf=true` is in use.
  Before staging, compare `git diff --stat` with `--ignore-cr-at-eol`; a whole-file rewrite means
  the line endings changed, not the code. Files whose HEAD blob is CRLF must be staged as CRLF.
- **Build gotchas.** `MissionPlannerLib.csproj` builds into `obj2\`; `MissionPlanner.csproj` must
  keep its `obj\` / `obj2\` excludes or the Xamarin-generated `FirmwareSelection.xaml.g.cs` is
  compiled twice. Keep `GenerateResourceUsePreserializedResources` on, or `dotnet build`/`dotnet test`
  fail. Both `plugins\` and `Plugins\` exist on disk; the csproj excludes both.
- **Product identity and data folders.** The app is "TitanPlanner": its own MSI upgrade code and install
  folder (`wix/Program.cs`) and its own data folders via `Settings.AppConfigName` (`app.config` for the
  log files). On first launch
  `DataFolderMigration` copies the previous folders (`Settings.PreviousAppConfigNames`, "Mission
  Planner") into the new ones. The NextVision edition sets these to "TitanPlanner-NextVision" and
  `{ "TitanPlanner", "Mission Planner" }`, so those lines differ between the two repos by design.
- **3D map.** `Controls/Map3D/` is the 3D view (excluded from the LIB build). `Terrain/` streams satellite
  terrain: `TerrainQuadtree` picks tiles by screen-space error, up to a finest zoom set by the camera's height
  (`SelectionParams.MaxZoomFor`), `TileLoader` fetches imagery (through the shared GMap cache), samples SRTM
  (`srtm.GetCell`) and builds meshes on worker threads, and `TerrainEngine` uploads and draws them on the render
  thread. A tile gives way to its four children only once all are loaded, so the ones out of view rank as in view, and
  the levels below are asked for with them (`AskAhead`, to zoom 18). Until then a coarse tile is faded out where it is
  only a smear (`TerrainTile.FadesOut`), which with ground not there yet (`HasGaps`) shows `GroundGridRenderer`'s floor;
  in normal flight neither happens. A hidden map (`Map3D.Suspend`) keeps its terrain for a minute. `Rendering/` holds
  the GL helpers and GLSL 1.10/ES 2.0 shaders, `Overlays/` the mission, vehicle and
  ADS-B drawing (with `FenceOverlay`, the fence's exclusions as walls, and `PointsOverlay`, the POIs and rally points in the
  2D maps' pictures: `GMapMarkerPOI.Picture`, `GMapMarkerRallyPt.Picture`, `POI.Snapshot`; like the traffic, it keeps where
  each was drawn for the tooltip, `HitTest`), `Scene/` the UTM frame, camera and pose smoothing. FlightData feeds it
  every vehicle with a position
  (`Map3D.SetVehicles`): a fresh GPS fix or position estimate (`Map3D.HasPosition`, `Scene/VehiclePosition`), not
  `CurrentState`'s last latitude and longitude, at the ground at home plus its height above home. That is the height
  `MissionOverlay`'s relative altitudes count from; it draws each waypoint by its frame (`MissionAltitude`), legs into
  terrain-frame ones following the ground. `Map3D.Vehicles.cs` gives each vehicle its own tracker, trail and model,
  follows the selected one and draws the rest as the 2D map does (`GMapMarkerBase.InactiveDisplayStyle`), marked by
  `VehicleMarkerOverlay`'s beacon. `QuadRenderer` quads take an opacity, which the beacon and the waypoint markers' fade near the vehicle use.
  `VehicleTracker` dead-reckons and Kalman-filters the pose (MAVLink velocity is north, east, down); the trail and
  ADS-B prediction smooth too, and `Map3DSettings.SmoothMovement` turns all of it off for raw telemetry, as a telemetry
  log playing does (`Map3D.SmoothMovement`; FlightData feeds a log's vehicle as a link's, `HasVehicleData`). A tailsitter's
  attitude arrives in its hover frame (90° plus `Q_TRIM_PITCH` nose down from the airframe) from the end of the
  transition into hover to the end of the one out of it; `Scene/TailsitterFrame` finds which frame each report is in (the
  vehicle's VTOL state or mode, and the 90° jump the report makes at a transition's end), and the tracker gives the model
  the airframe's attitude (`NoseUp`, then `ModelRoll`/`ModelPitch`/`ModelYaw`) while the cameras and lines keep the
  reported one. The chase camera comes no nearer along the ground than the model's bounds reach from its
  origin (`STLModelLoader.Least` and `Most`), its longest side, and a margin (`Scene/ChaseClearance`, tested): one
  distance for the model however it is turned, which a distance set nearer is drawn from and the wheel stops at.
  `CloudRenderer` draws the layers `Scene/CloudField` defines (a tiling noise texture, heights kept above the
  vehicle, and the coverage thresholds for a cloud density, measured on the texture with the shader's sampling) as
  quads shaded in the fragment shader. Selection, loading and the cloud field are pure logic with tests in
  `MissionPlannerTests/Controls/`.
- **2D maps.** Setting `GMapControl.Position` or `Zoom` re-projects every overlay and repaints synchronously,
  and `GMapControl.Invalidate` is throttled to about 9 fps. The DATA map pans with `myGMAP.Pan` plus
  `((Control)map).Invalidate()` (dragging and the autopan timer in `FlightData`). Zoom from user input goes
  through `myGMAP.AnimateZoom` / `SetZoom`, and zoom controls sync to `ZoomTarget`, not `Zoom`, so the
  write-back doesn't cut the animation short. Hidden shapes are skipped by that re-projection, which is why
  `FlightData.UpdateOverlayVisibility` hides the no-fly shapes (`NoFly/*.kmz`, ~200k points worldwide) away
  from the view. The DATA map's settings gear (`MapButton.GearBitmap`, the 3D map's too), Follow button, mission
  progress, zoom, wind compass and the vehicle's position (`FlightData.PositionReadout`, `Coords.Text`; the scale bar
  is raised over it) are drawn on it by `Controls/DataMapOverlay`, its
  `myGMAP.OverlayPanel` (which takes the mouse over them, with `Controls/HoverTip` tooltips); the designer's `windDir1`,
  `TRK_zoom`, `Zoomlevel` and `distanceBar1` are hidden and only hold values (the progress is
  `DistanceBar.GetProgress`). The PLAN map's is `Controls/PlanMapOverlay` (cards of tools, round buttons, the
  mission's estimate and the pointer's readings), set up by `GCSViews/FlightPlanner.MapOverlay.cs`: the designer's
  labels, mission type box (`cmb_missiontype`, chosen from in the table's bar) and right-hand `panelAction` are hidden
  there too, hold the values and lend the tools their texts and handlers,
  so add a tool to a card with `AddRow`, not a control on that panel. Its app buttons are that panel's `MyButton`s
  painting themselves on the map (`MyButton.DrawAt`). Read and Write go the way
  chosen beside them (`TransferBy`; `chk_usemavftp` is hidden and holds MAVFTP). Both overlays have the zoom as a `MapZoom` and their look from
  `MapButton`, and the PLAN map's menus and lists are drawn by `ThemedMenuRenderer` and `DropList`. A map takes one
  `OverlayPanel`, so each gives it a `MapPanels` with all of its panels, topmost first (on
  PLAN the zoom, the cards and the terrain profile), which sends the mouse to the one under it. What zooms the PLAN map
  to something goes through `ZoomToOverlay` or `ZoomToPoint`, which have it in the part that is clear of them
  (`Utilities/MapFit`, tested). Follow (`FlightData.SetFollow`, saved under the old Auto Pan key `CHK_autopan`) runs
  `AutoPanTick`; a drag on the map turns it off without saving. The legend of the vehicle's lines is in its settings,
  which are `Controls/Map2DSettingsDialog` (the gear, or Config, Planner's 2D Map Settings; it took over Config,
  Planner's Map & Display group and keeps its setting keys, whose designer controls are left unshown) and
  `Controls/Map2DSettings` for its own (wind, mission progress, the position and its coordinates, Double-click to go
  there, Click on a waypoint to go there: `FlightData.WaypointAt` / `GoToWaypoint`, set current then Auto after
  `Common.MessageShowAgain`; upstream's Alt AMSL, `AltAmsl`, which `FlightData.ShowAltAmsl` keeps to home's height).
  Its Clear Track is `FlightData.ClearTrack`, and its Map Type is PLAN's `comboBoxMapType`, whose handler sets both maps.
  Under the map is a second `ThemedTabStrip` (`_mapTabStrip`): its tabs, a `Closable`
  `Controls/FlatTabs`, are in the designer's `panel1`, whose `tableMap` row grows with the rows they wrap onto
  (`FlatTabs.PreferredHeight`; there is no overflow menu), and its pages in `splitContainer1`'s lower pane, open while a
  tab is (`FlightData.UpdateSplitContainerLayout`); FlightData takes the designer's outlines off `MainH`, `SubMainLeft` and
  `tableMap`'s cells, so the maps meet the screen's edges. Both strips hold the screen's tabs (`TabListOriginal`, Live Data
  and the 3D map tabs built in code), each on one side or removed: dragged between them (`DragGroup`,
  `FlatTabs.TabDropped`), Remove on a tab's right-click, the + (`ShowAdd`) adding a removed one back.
  `Utilities/TabArrangement` (tested in `MissionPlannerTests/Utilities/TabArrangementTests.cs`) reads the sides
  from `FlightData_HudTabs`, `FlightData_MapTabs` and `FlightData_RemovedTabs`, and the one open under the map is
  `FlightData_MapTabOpen`. Until they are kept (a new install, an upgrade) each side is `FlightData.HudTabDefaults` /
  `MapTabDefaults` with the 3D map open, and `RemovedTabDefaults` start removed; the old `tabcontrolactions` is
  written for plugins but not read. Reset Tabs (a right-click off the tabs, `FlatTabs.EmptyRightClicked`) forgets
  the four keys and keeps the defaults. A tab's page is started as it shows and stopped as it hides
  (`tabControl1_SelectedIndexChanged`, `TabShown` / `TabHidden`), not on every change of the other side.
  The Status tab is `Controls/StatusControl`, every property of `CurrentState` in its group, and `DisplayThisForm`
  (where values are picked for the HUD, Live Data and the tuning graph) is the same control with only the numbers, a
  box on each: the HUD's User Items read theirs as a number. Live Data is a `MAVLinkFieldGraph` following several Status
  values (`FollowStatus(names, labels)`), kept under the
  old tuning graph's `Tuning_Graph_Selected`; the designer's `zg1` and its `list1`..`list20` code, and its graph and
  parameters split (`splitContainer2`), are left hidden.
- **TFRs.** `ExtLibs/Utilities/nfz/ustfr.cs` (`USTFR`) asks the FAA for the US TFRs: the map server behind
  tfr.faa.gov's own map for every notice's outlines in one request, then each notice's `detail_*.xml` for its areas
  and times (UTC, whatever time zone it names; `isTimeSeparate` is hours of each day), once for each
  `LAST_MODIFICATION_DATETIME`. Neither is documented. What isn't known counts as in effect. It is kept in
  `ustfr.json`, and `NoFly/TfrLayer` refreshes it every 15 minutes while the DATA map is over the US (`Covers`) and
  draws it on `FlightData.tfrpolygons`, apart from the no-fly zones. The parsing and times have tests in
  `MissionPlannerTests/Utilities/USTFRTests.cs`. It began as upstream PR #3957, whose `ustfr.cs` read its author's
  copy of the data and whose part of `NoFly.cs` isn't here: keep the fork's when upstream merges it.
- **GMap fractional zoom.** A fractional zoom is drawn scaled (and rotated) about `Core.renderOffset`, which
  is the view centre only after a whole-level zoom or a `Position` set; a `Core.DragOffset` pan moves it, and
  `Core.FromLocalToLatLng` / `FromLatLngToLocal` leave the scale out. Pan with `myGMAP.Pan` (keeps
  `Position` on the centre), measure with `myGMAP.FromLatLngToMapLocal`, and zoom through `myGMAP`, which
  moves the pivot back to the centre first. A rotated map turns its tiles about that point but its overlays
  about the view centre, so there `Pan` moves `Position` itself (re-centring and re-projecting each step). The DATA update loop changes overlays on its own thread and GMap's
  collections don't lock, so UI-thread code that walks overlays has to survive a collection changing under it. New
  overlay changes from that loop go to the UI thread instead (`BeginInvokeIfRequired`), as the guided target's
  (`FlightPlanner.UpdateGuidedMarker`) and the camera footprint's (`ShowCameraBounds`) do.
- **PLAN waypoint table.** `GCSViews/FlightPlanner.Table.cs` puts the designer's map and waypoint panels in a
  `SplitContainer` with the FLY screen's `SplitterBar` (its `splitter1` and `splitter2` stay hidden; `FP_docking` is which
  side, named for the old right-hand panel's) and gives the `Commands` grid to `Controls/WaypointTable`, which paints it as
  `LogIndexList` draws itself. It is still the DataGridView the screen edits, finds by column and raises
  `CellContentClick` from, by the columns' indexes: their order on screen is `DisplayIndex`. A new column is hidden from
  the layout until it is added there (`Add`: its kind, least width and share of the width). Columns aren't sortable, as a row's place is its place in the mission. The bar over it is a
  `Controls/ToolBarRow` of Mission, Fence or Rally (a `SegmentBox` over `cmb_missiontype`), the designer's text boxes in
  `FieldBox`es named by their (hidden) labels, its check boxes drawn by `Tick`, and its buttons; `CMB_altmode` stays hidden behind its `FieldBox`, so show or hide `altModeField`, not it. `ShowSettings` shows each
  setting for the plans and vehicles it does something for, and `FollowVehicle`, on the screen's timer, has them and the
  radii follow the vehicle that connects. A mission's rows have a right-click menu (`InitRowMenu`) that adds a waypoint
  above or below one, where `Utilities/NewWaypoint` places it (tested in
  `MissionPlannerTests/Utilities/NewWaypointTests.cs`).
- **PLAN polygons.** `GCSViews/FlightPlanner.Polygons.cs`: the polygons are `drawnpolygonsoverlay`'s, and in Fence mode the
  fence's, which are rows of the table (`ReadFencePolygons`, read again at the end of every `writeKML`). One is selected
  (`SelectPolygon`, `SelectFence`), which shows its box (`Controls/PolygonPanel`) and closes the autoland's; only that
  one has corner markers, so the map's `grid1`.. tags are `drawnpolygon`'s, the last one selected or drawn, which surveys
  and plugins take (`Host.FPDrawnPolygon`). The corners are `Controls/GMapMarkerCorner` dots, which `WPOverlay` draws a
  fence's with too (`WPOverlay.FenceCorner`, set in `MainV2`; the DATA map's has none, `FenceCorners`). A change to one is
  told to `RememberPolygon` first, for Undo. The geometry and the `.poly` files are `Utilities/MapPolygons`, tested in
  `MissionPlannerTests/Utilities/MapPolygonsTests.cs`.
  While one is drawn (`polygongridmode`, in `GCSViews/FlightPlanner.PolygonDrawing.cs`) it is hidden and
  `PaintPolygonDrawing` draws it, its last side following the mouse; set the property, never the field, so it shows
  again. The round button's menu is the right-click menu's Polygon too.
- **Clicks that close a menu.** Windows Forms passes the press that closes a menu on to what is under it. `myGMAP` drops it
  (`ExtLibs/Controls/MenuDismissal`), for any ToolStripDropDown open, before the screen's mouse handlers or the
  `OverlayPanel` hear of it.
- **One look.** What the app draws itself it draws with `Controls/Look` (fonts, measures, colors, and the parts: a
  field, its arrow, a tick, a button, a slider, a bar, a card): use those, and add a part there rather than draw
  another of your own. There is one drop-down list, `Controls/DropList` (sections, ticks, small buttons at a row's
  right, search in long ones): open it for anything chosen from a list. A box's suggestions are that list too, in a
  window that leaves the keyboard with the box (`DropList.Suggest`, which `PlaceholderTextBox.SetAutoCompleteSource`
  opens), not Windows' autocomplete (`AutoCompleteMode`), which Windows draws in its own colors whatever the theme.
  `MyButton` and the progress bars are in ExtLibs, which can't see `Look`: they draw with `ExtLibs/Controls/Flat`,
  which `Look` uses too. A card, a bar or a heading is `Look.Surface`, darker than the theme's `ControlBGColor`, on
  which dim text doesn't read; don't use that for one. A button with a glyph in place of its text (an arrow, a menu's
  lines) takes it as `MyButton.Arrow`.
- **Looks from the theme pass.** `ThemeManager.ThemeParts` has Windows' own controls drawn in the look, each kind by
  its class, once however often the theme is applied, and leaves them the controls they were (items, events, names,
  size), so upstream's code merges as it is: `ComboLook` (a field that opens the `DropList`), `TableLook` (every plain
  grid), `TreeLook`, `ListLook`, `TabLook` (the app's `FlatTabs` in a TabControl) and `ControlLook` (group boxes as
  cards, tick boxes, text and number boxes, bars, sliders, lists). Don't style or paint one of these yourself: say
  more of it through what the class returns (`TableLook.Of(grid).Column(c)`: `Dim`, `Icon`, `Draw`;
  `TreeLook.Apply(tree)`: `TextOf`, `DrawAfter`). A control with a Paint handler or an OnPaint of its own, or the Tag
  "custom", is left alone. One made later needs theming, or its class's `Apply`. `TableLook`'s paint must not touch
  `Rows[i]`, which unshares the rows of virtual grids.
- **Settings pages.** A page is a `CardPage` of `ActionCard`s, `SettingsCard`s (a row for each setting, its name and its
  cells) and `SettingsTable`s (PLAN's table, for a few dozen rows). A `Controls/Cells.cs` `Cell` has no window: the
  `CellSurface` draws it, gives it the mouse and keys, and makes a text box only for the one being typed in, so a page of
  hundreds opens at once. `Cell.Of(control)` takes a page's own control off the page and shows it as a cell: the control goes
  on holding the value with its events, so upstream's code for it merges and works as it is, and what it does to its
  Enabled, Visible, Text or colors shows. Off the page, `Controls.Find` doesn't find it: give its window a property for
  it (`ParamCompare.ContinueText`). Take it right after `InitializeComponent`: a combo box off a page has no items of
  its data source until then. Data bindings don't run on one (it has no window): show a live value with a function
  (`Cell.Value`, `Cell.Bar`) and call `RefreshLive` from the page's timer. `Cell.Param` is a cell for a parameter by its name.
  No explanations: a setting is its name, value and units, with its parameter's documentation as a tooltip where it has
  some. A page's title has a subtitle of a few words, with no period, on what the page is for ("For advanced users"),
  and nothing more: don't add hint lines (`WithHint`), descriptions under a card's title, or text rows on what something
  is for; a row's `Hint` is only for what just happened or went wrong. A warning is short, and only for what can hurt
  someone or break something.
  The layout goes in the page's `.Layout.cs` (`ConfigESCCalibration` is a short one), the designer's file staying as it is.
  Fill a card or page before giving it a parent: they lay out only once they have one. A row for a parameter behind an enable
  stays hidden until the vehicle has it: ask for the names with `ParamWriteByName.ReadBatch`, then call `ReadParams`
  (`ConfigADSB`), or use `Controls/PageParams` (`Cells(on, names)`, `Open`/`Close` in Activate/Deactivate, its `Reboot`
  card), which does that for the settings behind a sensor's type. `CardGrid` has the ways cards go side by side (`Packed`
  for ones whose rows come and go, `Tiled`, `Shares`; a hidden card gives its room to the others, or with `KeepsColumns`
  leaves them as wide, as for a search), `CardStack` one under another, `CellBar` a bar at a page's foot, `CellRow` cells on the page itself with no card, `PictureTile` a
  thing to pick by its picture, and `CardFrame` a control of another kind among cards (a map, graph, table or log; in a card
  of its own given a title, empty for none, and what it is for, where a `SettingsTable` takes the card's colors and grows
  with its rows). `CardPage.LeastWidth` keeps its rows from going narrower, scrolling sideways (Servo Output's table). A
  small window is a `CardWindow` (fill `Page`, then `SetUp` with the bar's buttons; `LinkWindow`
  adds a link's port, speed and rate). Where a page's designer file is gone, take upstream's logic for it, not its layout;
  its English .resx keeps the texts under upstream's names, so the translations still apply.
- **Hardware pages of cards.** Airspeed, Range Finder, Optical Flow, Parachute and GeoFence show only what the type chosen
  uses (`PageParams`); they, PX4Flow, OSD, CAN GPS Order and Compass/Motor have no designer file. `ConfigMount` (Camera
  Gimbal) reads and writes each setting by whichever name the vehicle has (MNT1_/CAM1_, or the older MNT_/CAM_ with limits in
  hundredths of a degree): give a new one both, and list it in `GimbalSettings` or `CameraSettings`, which are asked for by
  name as the vehicle hides them while the type is None. `TrackerGeneric` works on `TrackerUI.Fields`, not `Controls`, and
  `ConfigAntennaTracker` takes the outputs set to functions 71 and 72. `ConfigTradHeli4` (Heli Setup) shows its cards by
  `H_RSC_MODE`, `H_TAIL_TYPE` and `H_SW_TYPE`; an `H_` or `IM_` parameter without a row of its own comes under Other.
- **Sik Radio and RTK/GPS Inject.** `Radio/Sikradio.Layout.cs` is reached through partial methods (`BuildPage`,
  `ShowSettings`, `ShowProgress`), as `SikRadio.csproj` links `Sikradio.cs` but not the layout or the kit, and the designer's
  controls are found by name through `_controlsOf`. `ConfigSerialInjectGPS.Layout.cs` shows what upstream drew in `panel1`
  and its status labels from `Heard`, `Satellites` and `msgseen`, on the page's timer (`ShowLive`).
- **DroneCAN pages.** `ConfigDroneCAN.Layout.cs` and `DroneCANParams.Layout.cs` lay out upstream's logic; the node
  parameters share the Parameters page's tree (`ConfigRawParams.BuildTree`) and its menu button. The Inspector keys messages
  by ID and kind (`KeyOf`), as one ID can be a message, a request and an answer, and graphs a field through
  `MAVLinkFieldGraph.Follow` and `Add`. SITL has no CAN nodes: feed a fake SLCAN bus through `CommsInjection` to see them.
- **Small windows and the Tools window.** The link outputs, Follow Me, Moving Base, Connect Another Vehicle, the status
  windows (EKF, Vibration, Link Stats), signing keys and a joystick button's settings are `CardWindow`s. The Warning Manager
  and the preflight checklist editor are `SettingsTable`s over `WarningEngine.warnings` and `CheckListControl.CheckListItems`
  (upstream's `WarningControl`, `CheckListInput` and their designers are gone: their changes go into the tables), and
  the PreFlight tab (`CheckListControl`) is a `SettingsTable` of the checks, its designer's panel left unused. The Tools
  window (`temp`) has its catalog in `temp.Layout.cs`: each designer button becomes its row's, keeping its handler, and one
  not in `Catalog()` is listed under Other. A website in a window of its own (the log viewer, Motor Setup's guide) is a
  `Controls/WebWindow` (`WebWindow.Open`, one window for each site), its page a `ConfigWebPage` in a WebView2, which only
  Windows has: elsewhere (`NativeLook.IsWindows`) they open in the browser.
- **Windows round a map.** `Controls/WindowMap.LayOut` gives Survey, Simple Grid, Face Map, SIMULATION and Geotag Photos
  their map edge to edge beside a pane of cards, with FLY's imagery (`FollowDataMap`), zoom and scale; the three surveys
  share `Grid/SurveyCards`. SIMULATION's pane is at the map's left, and what the simulators print takes the map's place
  while one runs (`WindowMap.LayOutLeft`): every simulator starts through `SITL.Launch`, which reads its output in place
  of a window of its own (a swarm's a tab per vehicle), with the Options card's wind and logging in defaults files
  (`Defaults`; the wind set again once connected, as saved values outlast defaults), and `KillSimulators` stops them as
  the app exits. They are stopped as Stop does once every link to them (this computer, port 5760 and 10 on for each) has
  closed with a vehicle heard on one since they started (`WatchLinks`). A survey's trigger radio buttons stay in the
  designer's `groupBox3`, off the window, which keeps only one on (Geotag's are in a panel of their own). Face Map is
  `plugins/FaceMap` in git but `Plugins/FaceMap` on disk: add a file there by the lowercase path.
- **Graphs and long lists.** `Controls/GraphLook` is every graph's look (`Style`, `Lines`); `ThemedGraph` is a
  ZedGraphControl in it, which the theme pass leaves alone, and `GraphBar` the tools over a window's graphs (FFT,
  Spectrogram). A second scale copies the first's font family, size and color, not its FontSpec, whose angle differs.
  `Controls/SettingsList` (Standard and Advanced Params) makes a setting's cells only near the view and drops them once
  scrolled away, so what a row has to remember, such as its Undo, belongs to the page. `Cell.Param` gives a
  `MavlinkComboBox` only where the options are all a parameter can be; one with a wider range, or options such as 0.1, is a
  `ChoiceCell` that can be typed in.
- **Messages and prompts.** `CustomMessageBox`, `InputBox`, `AltInputBox` and `Common.MessageShowAgain` are all an
  `ExtLibs/Controls/DialogForm`: fill it (`AddContent`, `AddButton`, `AddAtLeft`), theme it, then `LayOut`. The main
  window themes a form again as it activates (`MainV2.WndProc`, WM_NCACTIVATE), so the dialog's foot keeps what is on it
  in its own color through any theme pass. Its text is `MessageText`, a read-only `RichTextBox`, as a read-only
  `TextBox` paints in Windows' colors whatever its own: it can be selected and copied. Without a title, the window has
  the app's name. The main bar's panel (`panel1`, which the bar fills) comes out shorter than the screen buttons, so
  `MainV2` gives it their height (`panel1.MinimumSize`): the connection corner's two rows (`ConnectionControl`) fill 47 px.
  Not connected they are the port box (split for TCP's and UDP's port number) over the baud box, TCP's address or a box
  that is off; connected, the vehicle list over `LinkStatsButton`. Only the baud box is typed in: the port box is a
  `Controls/PortBox`, which puts a name it is given that its list lacks (a port not plugged in yet) in the list, after
  the ports. Its fields hold what TCP and UDP open with (the settings they ask with), and `MainV2.Connect` has their
  questions answered so (`ConnectionControl.AnswerPrompts`).
  `SikRadio.csproj` links the files of ExtLibs/Controls it uses one by one, so what `MyButton` or `CustomMessageBox`
  comes to need goes there too.
- **Right-click menus.** `ThemeManager.ApplyThemeTo` gives every `ContextMenuStrip` on what it themes, or given to it, the
  `DropList`'s look (`Controls/ThemedMenuRenderer`), which also fits the room for ticks and pictures to what is in it, a
  submenu again as it opens, after `DropDownOpening` has ticked what is chosen (without the room no tick is drawn): a menu
  made later, or shown from code, needs theming or `ThemedMenuRenderer.Apply`. The DATA map's is put in order by
  `FlightData.ArrangeMapMenu`, the designer's list left as upstream's: an item upstream adds goes in there, and its
  Flight Planner and Takeoff are hidden. Its Misc, at the bottom, has Jump to tag and the Stats and External Guided plugins'
  items, which they add once loaded and `MovePluginItemsToMisc` moves there by their names as the menu opens.
- **PLAN right-click menu.** Auto WP is in the menu itself in the designer, where plugins look for it to add theirs to it
  (`Host.FPMenuMap.Items`), and is moved under Insert as the menu first opens (`ArrangeInsertMenu`), which also has Insert
  for the plan being edited.
- **POIs.** `Utilities/POI` has them, in `poi.txt` (position, name and, where one was picked, color; the rest are in the
  theme's accent), and tells both 2D maps when they change; each makes its markers again
  (`UpdateOverlay`), so a `GMapMarkerPOI` is found by the POI it stands for (`Point`). `Controls/PoiMenu`
  fills both maps' POI menu, and has the one a POI has in place of the map's when right-clicked, shown from that menu's
  Opening; `Controls/PoiDialog` places and edits them.
- **PLAN mission, fence and rally.** The table has one of the three at a time (`cmb_missiontype`).
  `GCSViews/FlightPlanner.Plans.cs` keeps the rows of the others as they were left, each with its undo `history` and
  what was `undone`, and puts them back; the vehicle's copy
  (`MAV.wps`, `fencepoints`, `rallypoints`) is shown the first time, and where the plan wasn't changed here
  (`Utilities/PlanItems`, tested) and has been read again since. What needs one the table doesn't have asks
  `ChangedPlan` before the vehicle's copy.
- **Old fence and rally menus.** The Geo-Fence and Rally Points menus, `geofenceoverlay` and `rallypointoverlay` are for
  vehicles without `MISSION_FENCE` (before ArduPilot 4.0), which have these by a protocol of their own and can't write the
  Fence and Rally tabs. `ShowOldFence` shows all four only while one is connected (`HasOldFence`). A fence for the rest is
  rows of the table, its return point too (`SetFenceReturn`).
- **PLAN undo.** A `PlanStep` has what a change changed as it was: the table's items, home, polygons. Every change to the
  table gets one, from `updateUndoBuffer` before it or from `NoteChange`, which each `writeKML` asks for and which compares
  the items with the last known ones once the change is done (typed cells, loads, plugins). Home's is `RememberHome`
  before it is moved by hand, a polygon's `RememberPolygon`. Putting a step back leaves its opposite in the other list, so
  a new kind of change needs adding to `NowOf`, `IsSame` and `PutBack`.
- **PLAN terrain profile.** `Controls/TerrainProfile/` (excluded from the LIB build): `MissionProfile` is the pure
  route logic (mission order from home, altitudes AMSL by each item's frame, terrain-frame legs following the
  ground, takeoff/landing/RTL, rally points, spline and arc legs from `MissionSegmentizer` as WPOverlay2 draws them) and
  `MissionFence` the fence rules ported from upstream PR #3813 (limits, circle, polygon areas, `FENCE_ACTION` /
  `FENCE_AUTOENABLE` / SYS_STATUS state), with tests in `MissionPlannerTests/Controls/TerrainProfileTests.cs`;
  `TerrainProfilePanel` draws it over `MainMap` from its Paint event and takes the mouse and wheel through
  the map's `MapPanels`. `FlightPlanner.UpdateTerrainProfile` hands it a `ProfileInput` after each edit and on
  `timer1` (the grid for the type being edited, the others as they were left or the vehicle's while connected, the fence
  parameters); an unchanged signature rebuilds nothing. It rebuilds on a worker thread, taking the ground from a
  loaded GeoTIFF elevation model first (as `srtm.getAltitude` does), else `srtm.GetCell`, and retries while tiles
  download. It replaces upstream's `ElevationProfile` dialog.
- **Mission overlay.** `WPOverlay2` (upstream PR #3668, with fixes of the fork's: keep them when upstream merges it)
  draws what `ExtLibs/Utilities/Mission/` works out, all of it pure: `MissionGraph` the ways from item to item (jumps
  followed through jumps, nothing after a landing or RTL but a takeoff), `MissionSegmentizer` their lines, splines, arcs
  and loiter circles, and `CommandUtils` what each command does, as ArduPilot's own code has it for the vehicle's class:
  which loiters are circles and how wide (`TryGetOrbit`), where a takeoff starts (`GetTakeoffLocations`), where splines
  stop. Check a change there against ArduPilot's source, not the MAVLink description. Lines that look alike share a pen
  (`PenFor`), so don't change a route's. `Utilities/MissionProgress` is the DATA map's progress along it. Tested in
  `MissionPlannerTests/Utilities/` (`MissionSegmentizerTests`, `WPOverlay2Tests`, `MissionProgressTests`).
- **Mission estimate.** `ExtLibs/Utilities/Mission/MissionEstimate` is how far a mission is to fly over the ground and how
  long it takes, pure and tested in `MissionPlannerTests/Utilities/MissionEstimateTests.cs`: it runs the items as ArduPilot
  does (jumps repeated, RTL and `RTL_AUTOLAND`, speeds, waits) along `MissionSegmentizer`'s lines and round the loiters.
  `Vehicle.Of` has the vehicle's speeds from its parameters, by their names before and after ArduPilot's change to meters.
  The PLAN map's Mission card shows it (`FlightPlanner.MeasureMission`, after each edit and as those parameters change), not
  `WPOverlay2.PathDistance`, upstream's, which counts each drawn line once.
- **Fixed wing autoland.** `Utilities/AutolandPattern` is the pure logic (the eight rows from the inputs, recognizing
  them in a mission, handle drags), tested in `MissionPlannerTests/Utilities/AutolandPatternTests.cs`. The grid stays
  the mission: `GCSViews/FlightPlanner.Autoland.cs` writes the rows, finds the sequences again at the end of every
  `writeKML`, and draws the box and handles (`Controls/Autoland/`, excluded from the LIB build) with the editing panel.
  The panel opens only for a click on one of the sequence's waypoints (`AutolandMouseDown`) or a row of it picked in the
  grid (`PickAutolandRow`), and any other closes it. The pointer over a waypoint on the map goes to its row too
  (`ShowRowOf`), which isn't picking it.
- **Fixed-wing Motor Setup.** A plane without Q_ENABLE gets `ConfigFixedWingMotorTest` (same menu name as `ConfigMotorTest`):
  its motors are the outputs set to Throttle, Throttle Left or Throttle Right (`Utilities/FixedWingMotors`, tested in
  `MissionPlannerTests/Utilities/FixedWingMotorsTests.cs`). ArduPlane's MAV_CMD_DO_MOTOR_TEST is the quadplane's only, so a
  spin borrows the output: SERVOn_FUNCTION to 0, DO_SET_SERVO for the test, then the function back. The borrowed outputs
  are kept in the settings (`FixedWingMotorTest_Borrowed`) until set back, and the page sets back any left over on open.
- **Motor Setup.** `ConfigMotorTest` (its look in `ConfigMotorTest.Layout.cs`) and `ConfigFixedWingMotorTest` are a
  `CardPage` over a `CellBar` with the Stop. The autopilot doesn't report how a DO_MOTOR_TEST goes, so what shows as
  spinning is `Utilities/MotorTestRun`, which repeats what ArduPilot does with the commands it accepted; commands go
  through `Tell`, one after another, and a Stop drops the spins still waiting. The frame is drawn by
  `Controls/MotorFrameCard` from `Utilities/MotorFrame`, which reads ArduPilot's SVG diagram by the names of its
  groups; both are tested in `MissionPlannerTests/Utilities/MotorFrameTests.cs`. Motor output functions aren't one
  range: 1 to 8 are 33 to 40, 9 to 12 are 82 to 85 (`ConfigMotorTest.MotorOf`). A motor's Reverse is its output's bit in
  `SERVO_BLH_RVMASK` (`Utilities/MotorReversal`, tested in `MissionPlannerTests/Utilities/MotorReversalTests.cs`), which
  stays with the output when a motor is moved: from its start the autopilot sends that output's ESC DShot command 21
  every second while disarmed, the other way from the direction the ESC has saved. That needs the output on DShot and
  `SERVO_DSHOT_ESC` not None (the page sets 1, which has None's timing). ArduPilot sends an ESC no other command, so
  unlike Betaflight's (7 or 8, then 12 to save) nothing is saved in the ESC: a change takes a reboot, and an ESC that
  was reversed turns its own way again only once it is powered off (AM32 restarts once its signal is gone for 2 s).
- **Compass pages.** `ConfigHWCompass2` and `ConfigHWCompass` (no COMPASS_PRIO1_ID) share `CompassCalibration`, which
  shows only what the vehicle says (MAG_CAL_PROGRESS, MAG_CAL_REPORT): upstream's changes to the calibration in either
  page go there. What the vehicle keeps of a compass (orientation, offsets) goes by its place when it last started
  (`COMPASS_DEV_ID`s), not by `COMPASS_PRIO`, so `ReadIfMoved` asks for the places again before an orientation is
  written. ArduPilot refuses to calibrate after a `COMPASS_PRIO` change until it is rebooted, and doesn't arm once a
  calibration has been started until then.
- **Accel and Radio Calibration.** Both are `ActionCard`s: Accel lights the position asked for in a grid in the card's
  `Body`, and Radio says each step (`Say`). The vehicle asks for each accelerometer position every second and goes on
  repeating how the last calibration ended, so an end counts only once a position has been asked for. `ConfigRadioInput`
  runs its calibration from the page's timer (`Step`), in place of upstream's `DoEvents` loop and dialogs;
  `RCStickControl` shows where the vehicle takes a stick to be: pitch has more at the bottom, and a reversed channel is
  the other way round.
- **Battery Monitor.** `ConfigBatteryMonitoring` is a page of `BatteryCard`s, one class for any battery by its
  parameters' prefix. Upstream has the same logic twice (`ConfigBatteryMonitoring`, and `ConfigBatteryMonitoring2`,
  unused here): take its changes to `BatteryCard`, whose `Modules` and `Autopilots` tables are in the order of the
  names in `ConfigBatteryMonitoring.resx`. A monitor's own settings are only on the vehicle while it is the one the
  autopilot started with, so the page reads the parameters again after the reboot it offers.
- **Serial Ports, Flight Modes, Failsafe, Frame Type.** `ConfigSerial.cs` keeps upstream's logic and
  `ConfigSerial.Layout.cs` builds the rows; every change goes through `setParam`, which brings the reboot card. In
  `ConfigFlightModes`, what shows or hides many at once belongs between `HoldLayout` and `ShowPresent`. Frame Type's
  tiles are the frames named in `MotorFrameImages`, drawn by `Controls/FrameDiagram` from the shipped
  `MotorFrames/*.svg`: a frame ArduPilot adds needs its file and name there. `Utilities/DeviceIdText` puts device IDs
  in words for HW ID (tested in `MissionPlannerTests/Utilities/DeviceIdTextTests.cs`).
- **Planner settings.** `ConfigPlanner.Layout.cs` builds the page's cards around the designer's controls. A control
  upstream adds shows only once it has a row there, and is loaded in `LoadSettings` (upstream's `Activate` body, run
  with `startup` set so handlers act only for the user). The map's, video's and HUD color controls in the designer
  aren't shown or loaded.
- **Actions tab.** `Controls/FlightDataActions` has the controls FlightData puts its handlers on (`BUT_ARM`,
  `CMB_action`...) off the page, shown as cells on tight cards: a new action is a property there, a cell in its
  constructor and a handler wired in FlightData's. Arming and the modes (`BUT_ARM` to `BUT_setmode`) have no cells, as
  the main bar has them, nor Alt AMSL and Clear Track, which the 2D map's settings have.
  Its servo and relay rows are upstream's `ServoOptions` and
  `RelayOptions`, made as the tab is first opened; they number themselves in the order made. A servo's lit button is
  what the vehicle reports; a relay's and an aux function's is what was last sent from here.
- **Titan HUD.** `HUD.Style` picks what doPaint draws after the video: `Legacy`, HUD.cs's own symbology and the class
  default (OSD Video, whose values have no link, and the GL probe test keep it), or `Titan`, `HUD.Titan.cs` with
  `TitanHud/`, a port of TitanGroundControl's `src/TitanHud/HudPainter.cc`. Both end with `FinishFrame` (plugins'
  `OnCustomPaint`, the MJPEG stream that Record HUD and the web server read). `FillTitanFrame` puts the HUD's properties
  in a `HudFrame`, so a property shows in Titan only once it is mapped there and `HudPainter` draws it; the EKF,
  vibration and pre-arm click zones and the custom renderers' rects come back in `HudHits`. Its colors are the HUD's
  theme ones (`hudcolor`, `skyColor1`/`2`, `groundColor1`/`2`, which Alt Ground Color sets, and `targetHeadingColor`
  for every target) and, where the theme has none, the legacy HUD's (`HudPainter`'s `Reference`, `Good`, `Trend`,
  `Caution`, `Warning`), all light gray without a link but the nose, with the legacy's dark outline round text and
  lines. The flight path marker is the legacy HUD's: off the nose by the autopilot's angle of attack and sideslip
  (`_AOA`, `_SSA`), not turned with the horizon, shown with `displayAOASSA`. The painter
  draws with SkiaSharp into a premultiplied BGRA picture of its own, which is uploaded as one texture (OpenGL) or drawn
  with GDI+, and its text is from a cache of characters with their outlines, in the legacy HUD's font (`HUDT.Font`)
  or its bold (`Text(..., bold)`, measured with the same flag: the mode, the arming state, EKF and VIB, the User Items'
  values). Its size is the right-click Font Size (`HUD.TitanTextSize`, kept as `HUD_TitanTextSize`, Medium by
  default): at Large the small size is the legacy HUD's text, a 28th of its height (`Layout`). The corners are drawn
  first, and what would cover them gives way: the heading tape is shorter, a tape's caption or the line under it isn't
  drawn, and a message rises over them (`Near`, `Lift`). Their rows count at their widest values (100%, 00.0A), so
  nothing moves as the values change, and the bank scale leaves room for the flight mode and a message over it. The
  User Items are text alone, at whatever size fits them all in their column, down to 7 px. Skia's CPU
  raster fills a gradient about ten times slower than a solid color, and draws a hairline with a shader ten times
  slower than one without, so the sky and ground are bands of solid color and the ground grid's fade is steps of one.
  It uses only SkiaSharp calls in both 2.80, which the shared libraries build against for the mobile apps, and 3.x,
  which the desktop app runs. FlightData keeps the choice as `HUD_Style` (Titan unless it says Legacy). Its right-click
  HUD Items (`FlightData.HudItemSwitches`) are the HUD's `display...` and `batteryon` switches, which both styles follow
  (Titan has no GPS); the hidden ones are kept in `HudItems` by the names upstream's HUD Items plugin kept them by
  (`example9-hudonoff.cs`, not shipped).
- **Joystick.** `JoystickBase.mainloop` reads the joystick at `JoystickBase.RateHz` (25 to 100 Hz, the Send Rate on the
  joystick page) and signals each reading; `MainV2.joysticksend` waits on `WaitForReading` and sends it straight away
  (RC_CHANNELS_OVERRIDE, or MANUAL_CONTROL). `JoystickBase.FineTimer` holds Windows' timer at 1 ms while the joystick or
  its page runs, as at the default 15.6 ms no wait is short enough for more than about 64 Hz. `Joystick/JoystickSetup.Layout.cs`
  is its cards and `SettingsTable`s, whose cells read `MainV2.joystick`'s configuration as they are drawn (`ShowAll` for
  another); `OpenPage`/`ClosePage` run as Setup shows or leaves it, `ButtonFunctions` names the buttons' functions, and one
  with settings opens a `JoyButtonDialog`, a `CardWindow`.
  A configuration belongs to a vehicle type and a joystick (`JoystickBase.LoadConfig`, files `joystickaxis<type>-<joystick>.xml` and `joystickbuttons...`, `ConfigFileName`); upstream's one per type (`joystickaxisArduPlane.xml`, no joystick) is read for a joystick without its own and never written, so a Mission Planner data folder still works. A vehicle reads as the type of the last one (`APMFirmware`) until its heartbeat, so the type is the connected vehicle's (`VehicleConfigType`), else the one last saved for (`joystick_config_type`). `JoystickSetup.Open` keeps one window (without the page's title: `CardPage.ShowsTitle`), and the page edits the same `MainV2.joystick` through Enable and Disable (`start` loads only for another joystick). The naming has tests in `MissionPlannerTests/ArduPilot/JoystickConfigFileTests.cs`. `Joystick/JoystickDevices` lists the joysticks after MainV2's `DeviceChanged` notifications (or `/dev/input` changing on Linux) on a worker thread, never by polling, for the window and the toolbar's `Controls/ToolStripJoystickButton` (after `toolStripVehicleState`, which `Refit`s around it; a round button that draws itself, level with the screen buttons' pictures while it is beside them (`BesideScreens`), a control hosted on the bar, since a ToolStrip spends the first click on one of its own items activating the window while another is active; its menu and the GPS's are both `Controls/ToolbarIconMenu`, so the two icons open, close and look alike), which follows `JoystickBase.EnabledChanged` (raised by `start` and `clearRCOverride`) and enables through `JoystickSetup.ToggleEnabled`.
- **Answers on a shared link.** Several requests and the telemetry read a link at once, and a packet goes to whichever reads
  it, so a request must not wait for its answer in what `readPacketAsync` returns: take it from a subscription, which hears
  every packet (`getWPAsync` and `getWPCountAsync` with `readAnswerAsync`, `getHomePositionAsync`), and check it is the
  answer to that request (the mission, fence and rally points number their items alike: `mission_type`). Tested in
  `MissionPlannerTests/ArduPilot/MissionAnswersTests.cs`. `doCommandAsync` still waits the old way. Nothing that waits for
  the vehicle belongs on the window's thread (`MainV2.ReadRallyAndFence`).
- **Setup and Config navigation.** `ExtLibs/Controls/BackstageView` keeps upstream's `AddPage` / `ActivatePage` / `Pages`, so
  the lists in `InitialSetup` and `SoftwareConfig` merge as they are, but its buttons are the fork's `BackstageViewMenu`,
  which draws the whole list and moves toward where things go on a timer (`Advance`). A page that others are added under is
  a section: it only opens, and its own page is never shown, so one with something on it is added under itself too
  (Advanced's Tools). Open sections are kept as `MenuOpen_<page type>`. `SelectedPage` is what `MainV2` goes by. A page
  picked is opened once the mark is on it (`OpenPicked`), as nothing moves while one opens, and with the page area's
  drawing held (`SuspendUpdate`), which makes its windows several times cheaper; nothing in it can take the focus until
  that is over, so `BeginInvoke` a `Focus()` in `Activate`. What makes a page slow to open is its windows (about 1 ms
  each, a drop-down list 5 ms and more) and its drop-down lists' items: `ThemeManager.ThemeParts` has the lists it
  themes fill fast, and one made later needs `IntegralHeight` off too, before its handle (as `MavlinkComboBox` has it).
  Nothing that waits for the vehicle belongs in `Activate`.
- **Servo Output.** A `SettingsTable` whose cells change a `ServoRow` each (pure, tested in
  `MissionPlannerTests/Controls/ServoRowTests.cs`). What changes is written through `ParamWriteQueue`, and the rows are read
  back from the vehicle's parameters, but for those being written.
- **Setup pages of cards.** `ConfigFirmwareManifest` (its layout in `ConfigFirmwareManifest.Layout.cs`), `ConfigFirmwareDisabled`
  (the same page while connected) and `ConfigSecureAP` (Security) are a `Controls/CardPage`: a title, what the page is for,
  and rows it gives a width and asks the height of (`ICardRow`: `ActionCard`, `PictureTile`, `StatusCard`, `CardWarning`, `CardGrid`),
  built in code and drawing themselves. Upstream's designer files of the first and the last are gone: take its logic, not
  its layout. Its older page (`ConfigFirmware`) isn't in `InitialSetup`'s list.
- **Multiple aircraft.** `Utilities/VehicleParamLoader` downloads the parameters of a link's other autopilots over
  MAVFTP after the connect, one at a time (`VehicleParamQueue`), never the selected one (the connect's or the switch's
  to load, so a cancel or Ctrl holds), off while `Suspend()` is held for commands and when the Planner setting
  (`VehicleParamLoader.Enabled`) is.
- **Tuning pages.** `ConfigArduplane`, `ConfigArducopter` and `ConfigArdurover` (the FLY screen's Tuning tab and the Config
  tuning pages) are built in the designer as group boxes; `TuningLayout.Apply`, after `InitializeComponent`, makes a tight
  `SettingsCard` of each group in a packed `CardGrid`, pairing labels and inputs by where the designer put them (units in a
  label's brackets go in its field), with the actions in a `CellBar` at the foot. Add a parameter in the designer (a label and
  its input on one line in a group) and it is laid out with the rest; inputs outside the groups go in `TuningLayout.Extra`
  cards or under Other. The inputs hold the values off the page, so find one with `tuning.Find`, not `Controls.Find`: every
  input's `ValueUpdated` goes to the page's handler, which puts it in `changes` (a number box's own scale is `ParamScale`),
  and `tuning.Write` sends them in the background. `tuning.ShowPresent` at the end of `Activate` shows what the vehicle has.
  The copter's Basic Tuning sliders come from `acsimplepids.xml`: a parameter ArduPilot renames needs its new name there.
- **Parameters page.** `ConfigRawParams.Layout.cs` is the fork's layout over upstream's logic: the designer's buttons
  are moved into a `ToolBarRow` (`tableLayoutPanel1` stays hidden; the groups are shown and hidden by a menu button of
  its own, which runs upstream's `but_collapse_Click`, as `but_collapse` is pointed by upstream's code and stays off the page), the Options column is drawn from the
  `Utilities/ParamChoices` in each cell's Tag (tested in `ParamChoicesTests`; a bit is shown by what it adds to the
  value, `NumberText`, though the documentation has its place), and the current row's control goes in with
  `ShowOptions` and sets its value through `SetFromOptions`. Its options and bits are the `ParamChoices` too
  (`OptionsBox`, `BitsBox`), as `GetParameterOptionsInt` leaves out an option such as 0.5. The control is for one row
  (`_optionsRow`) and holds it: the table doesn't enter a row while `processToScreen` puts the rows in (`_filling`), so
  the control is taken out first and made for the current row after (`ShowCurrentOptions`), as it is wherever another
  row turns out to be current (`optionsControlUpateBounds`). It loads the documentation of the rows in view first and
  then the rest in batches, which the search needs.
- **Parameter files.** `ConfigRawParams` Load sorts the file against the table with `Utilities/ParamFileLoad` and
  reports the calibration, out-of-range and missing ones once, a `ParamReportSection` table each (the file's value and
  the vehicle's, with the section's choice) in `Controls/ParamReportDialog`, not through the cell's per-value prompts;
  read-only values are left out, as there is nothing to decide. Write Params reports in the same dialog. `ParamFileLoad.IsOwn` names the
  calibration (accelerometer, gyro, level, compass, barometer, airspeed, and sensor IDs), which belongs to the vehicle
  a file was saved from; it is skipped unless the user unticks it, so cloning a vehicle doesn't carry its calibration
  over. ArduPilot takes a new `MAV_SYSID` at once and stops answering the old one, so Write Params sends the system ID
  after everything else, by-name writes included. None of it is tied to one enable. ArduPilot takes a PARAM_SET for any
  parameter it has storage for, listed or not: any `_ENABLE` at 0 (`OSD2_ENABLE`, `Q_ENABLE`, every one) only hides the
  rest of its group from the list. It answers one it has no storage for with PARAM_ERROR (newer firmware) or nothing; that storage is an object
  some settings set up a loop later (`Q_ENABLE`'s motors and controllers, disarmed) and others only at the next boot (a
  backend chosen at startup, such as `BATT2_`'s after `BATT2_MONITOR`). So Write Params writes the table's changes,
  enables first, then sends the missing ones by name (`Utilities/ParamWriteByName`) in passes, enables first, while a
  pass writes something, and lists what is left as needing a reboot. Both have tests in `MissionPlannerTests/Utilities/`.
- **File pages and Onboard OSD.** `Controls/FileBrowser` is the layout `MavFTPUI` and `DroneCANFileUI` share.
  `Controls/Osd` builds the Onboard OSD page on the models, `LayoutControl` and `Visualizer` of
  `ExtLibs/OSDConfigurator`; that project's `OSDUserControl`, `ScreenControl`, item and option controls aren't used
  here, so upstream's changes to them belong in `Controls/Osd`. A screen (`OsdScreenView`) is a split of its preview,
  drawn in characters as large as its side has room for, at the grid its `TXT_RES` gives, over a sky and ground
  (`Visualizer.DrawSky`; of the font only black and white are drawn), under a line of the screen's
  settings (`CellRow`s in a `ToolBarRow`: known ones in few words, any others by their names), and a search over its items,
  whose width is kept as `OSD_TablesWidth` and whose place is typed in their table (`OsdTable.CanBeCurrent`); an item with
  settings besides those (screens 5 and 6) has them in a table under the list.
- **Startup.** `Program.Main` starts multicore JIT (`ProfileOptimization`, the profile in local app data) and builds the
  theme's `XmlSerializer` on another core; GDAL's setup runs on another core from when logging is up until the map
  providers are added. A form that starts maximized is put on screen before its `OnLoad` runs, so `MainV2` cloaks its
  window from creation (DWM's `DWMWA_CLOAK`, `OnHandleCreated`: shown and painting, unseen) and `AfterFirstShow`,
  posted at the end of `OnLoad`, reveals it in place of the splash on the first idle, then loads the plugins on the next
  (as the compiled .cs plugins always were; `MainV2.OnLoad` doesn't call the base, so `Shown` never fires). FlightData's
  saved split ratios are applied before that (`FlightData.ApplyPendingLayout`), again if the window or a plugin lays
  the screen out again before it's used (`ReapplySplitsIfResized`), and saved as the user lets a split bar go
  (`SplitterBar.OnDragEnded`), not at close. The HUD's height follows its side's width, so the middle bar goes no farther
  than leaves the tabs under the HUD 15% of the height (`SplitterBar.SetMost`), and `FlightData.KeepHudTabsRoom` brings it
  in where a change of the window, the HUD's shape or the saved layout would leave them less. Upstream's `example*.cs` plugins aren't shipped: one
  `None Remove` block at the end of `MissionPlanner.csproj` undoes their copy items (left as upstream has them, for
  merges), and `Program.CleanupFiles` deletes an install's copies. The log keeps `%file:%line`; the per-launch Mono
  checks aren't logged. Config, Planner's Reset (`Program.RestartResettingSettings`) closes the window and,
  once `Application.Run` returns, starts the app again with `/resetsettings <pid>`; that run waits for the old process
  to exit (it saves its settings as it closes), then, before anything reads `Settings`, `Settings.ResetCurrentConfig`
  keeps the current profile's file as a `.bak` and leaves it empty, so `HandleTDEditionUpgrade` sets up a first run.
  What goes wrong in `MainV2`'s constructor is shown, then ends the process (`Environment.Exit`): `Application.Exit`
  before `Application.Run` drops the thread's exception handler, and the half-made window would fail into Windows Forms'
  own exception dialog.
- **Updates.** `Update.DoUpdate` hashes the installed files against the release's `checksums.txt` and fetches the
  differing ones out of `TitanPlanner.zip` with `Utilities/UpdateDownload`: it reads the zip's central directory by
  HTTP range, then each changed file's bytes (files near each other in one request) into a `.new` for `Updater.exe`,
  counting every byte for `Controls/DownloadDialog` (the SITL download's window; both are `IDownloadProgress`). The
  zip reading and request planning are pure, tested in `MissionPlannerTests/Utilities/UpdateDownloadTests.cs`.
  Upstream's `CheckMD5` path (`DownloadStream`, a `ProgressReporterDialogue`) is left for update locations that aren't a zip.
  `Updater.exe` is built from `Updater/` with the planner (a project reference; upstream ships a signed binary from
  `Updater/bin/Release`, which isn't in this repo). It runs as the user (`asInvoker`), asks for admin only where a
  move is refused, and starts the planner through Explorer whenever it is running as admin, so the planner comes back
  as the user. Upstream changes to that binary or its reference go to the source instead.
- **MAVLink Inspector.** `Controls/MAVLinkInspectorControl` is the whole inspector (the FLY screen's Inspector tab; the
  `MAVLinkInspector` window from Config, Advanced only hosts it): an owner-drawn tree of systems, components, messages
  and fields, and the last readings of each message (up to the graph's points, at most 2000), so a selected field is
  graphed at once in a `MAVLinkFieldGraph`. A TreeView can't hide nodes, so it keeps every node it has made and the
  search rebuilds the tree from them (`Rebuild`), keeping what was open and the selection. A graph follows its field on the link itself and draws on a timer;
  `MAVLinkGraphWindow` holds a popped-out one, unowned so it outlives the inspector. Field values, units and the numbers
  to graph are `Utilities/MAVLinkFields`, tested in `MissionPlannerTests/Utilities/MAVLinkFieldsTests.cs`. The graph
  redraws its curves from the readings it keeps on each draw (reusing its arrays and points), so Smooth, Best fit and
  Derivative apply to all of them; that math and the statistics are `Utilities/SeriesAnalysis`, tested in
  `MissionPlannerTests/Utilities/SeriesAnalysisTests.cs`. The value axis is held (`SeriesAnalysis.HoldRange`) rather
  than refitted every draw, and the statistics line is drawn double-buffered and only grows at a width, as both
  flickered at the 10 Hz redraw. ZedGraph takes the labels' decimals from the axis's step, so the step is kept no finer
  than 0.001 (`KeepLeastStep`, `SeriesAnalysis.OnLeastSteps`): readings that differ by a rounding error had sixteen.
- **Multi Plot.** `Controls/MultiPlot` (the Multi Plot button in Live Data's tools, one window at a time) is a
  grid of `MAVLinkFieldGraph`s, titled and removable (an x), their tools hidden (`ShowTools`) and set for all of them
  from the window's bar: each follows a MAVLink field as the inspector's does, or a
  Status value (`FollowStatus`: `Utilities/StatusValues` reads `CurrentState`'s number and yes/no properties 20 times
  a second). `Controls/MultiPlotPicker` lists both, the fields of the messages each system and component has sent
  (`MAVState.packetspersecond`). The columns (`Utilities/MultiPlotGrid`, nearest 5:3 per graph; an even count
  only into columns that divide it, and never more than its rows need, so the rows are as even as they can be, an odd
  one's short last row sharing its width) and the remembered list
  (`Utilities/MultiPlotGraph`, one setting) are pure, tested in `MissionPlannerTests/Utilities/MultiPlotTests.cs`.
- **Dashboard.** The FLY screen's Dashboard tab is `Controls/Dashboard`, a control that draws its tiles itself (cards laid
  out by `MultiPlotGrid` near 2:1, one number size fitted to the smallest, each in its tile's color made to read on the card
  (`DashboardTiles.ReadableOn`), a bar, the last minute's trend, the levels with a warning sign; a tile is moved by dragging) over `Controls/DashboardData`: the tiles, and what each shows now, read from
  `CurrentState` ten times a second by `FlightData.UpdateDashboard` while the tab or the undocked window shows.
  `DashboardTileWindow` edits a tile, showing each change on it, Cancel putting it back. What can be shown, and in what unit
  CurrentState gives it, is `Utilities/DashboardValues`, a catalog by hand: some properties come in the planner's units and
  some not (`boardvoltage` in mV, `rangefinder1` in cm), which their labels don't always say, so a property whose label
  doesn't give its units needs a line there. `Utilities/DashboardUnits` has the units (the planner's by its multipliers) and
  `DashboardTiles` the tiles, their levels and a bar's ends in the value's base unit, kept as JSON in `Dashboard_Tiles` and
  read from the older `dashboardItem0..29` until that is written; tested in `MissionPlannerTests/Utilities/DashboardTests.cs`.
  The Warning Manager colors tiles through `DashboardData.Mark`. Upstream's Quick tab code (`setQuickViewRowsCols`,
  `quickView_DoubleClick`, its undock) isn't here: its changes belong in the dashboard. A long `DropList` in sections is
  searched only when asked (`searchSections`, `ChoiceCell.SearchesSections`).
- **Logs tab.** `Controls/Logs/LogsPanel` is the FLY screen's Logs tab, built by `FlightData.BuildLogsTab` before the tab
  strips take the pages (the designer's `tableLayoutPanelLogs` and its group boxes are left unused, and upstream's
  `Log/LogDownloadMavLink` window with them): `DataflashLogs` and `TelemetryLogs` over flat tabs along its bottom
  (`FlightData_LogsPage`). Dataflash Logs lists the vehicle's logs only on Refresh and downloads them on a thread of
  their own, holding `VehicleParamLoader.Suspend()`; Cancel uses `MAVLinkInterface.GetLog`'s overload with a
  `CancellationToken` (upstream's code), which sends LOG_REQUEST_END and deletes the part downloaded. The screen's log
  tools are handed to it as `LogAction`s under their translated names, and a plugin adds its own with
  `FlightData.AddLogTool` (Anonymize Bin Log). Telemetry Logs lists the tlogs under the log
  folder as `LogSort` files them (`Utilities/TelemetryLogIndex`) and lays out the screen's playback controls
  (`BUT_playlog`, `tracklog`, `lbl_logpercent`, the speed box), which `FlightData` goes on driving; Play plays the log
  picked in the list when it isn't the one open (`PlayClicked`). A log playing is read in place of the link, so playback
  is off while a connected vehicle is armed (`TelemetryLogs.PlaybackLocked`: the page, Space, Play and Load Log). Both
  lists are a `LogGrid`, a `DataGridView` that paints itself, as the theme pass styles only the plain type and the main
  window themes a form again as it activates. The index and the download's status line (`Utilities/LogDownloadText`)
  have tests in `MissionPlannerTests/Utilities/`.
- **Log Index.** `Log/LogIndex` reads a folder's logs on pool threads (`Utilities/LogSummary`, straight from the file:
  a `MAVLinkInterface` playing each back waits on the pool from the pool, and stalls with one per processor). The
  totals (`Utilities/FlightTotals`: time in the air, distance, farthest from home) are counted step for step as the
  UAV Log Viewer counts them (Titan-Dynamics/UAVLogViewer, `src/shared/lib/flightStats.js`, from what its extractors
  give it), so both say the same for a log: change one with the other. Tested in
  `MissionPlannerTests/Utilities/FlightTotalsTests.cs`, with the viewer's own cases. Each scan is a `ScanRun`; a
  canceled one is over at once, its readers stopping by themselves. The logs are shown in `Log/LogIndexList`, which
  draws itself (a DataGridView scrolls by whole rows, and decoded each picture as its row came up). It scrolls by the
  pixel: `ScrollWindowEx` moves what is drawn and only the strip come into view is painted, so whatever else changes
  has to be invalidated, and rows are drawn at `_drawnAt`, not `_offset`. `LogIndexPictures` reads the pictures on
  pool threads for the rows on screen and a screen each way. The pictures are `LogMap`'s (`<log>.jpg` beside each log,
  made once, at startup or by a scan): square, and one that is a long strip is taken as made before that and made
  again. Wrapping the folder and the texts are `Utilities/LogIndexText`, tested in
  `MissionPlannerTests/Utilities/LogIndexTextTests.cs`.
- **Progress windows.** `Controls/ProgressWindow` is the look `ParamLoadDialogue`, `MissionTransferDialog`, `DownloadDialog`
  and `Loading` share. The first two are over work with the vehicle, run by `Controls/WorkDialog` as
  `ProgressReporterDialogue` runs it (`IProgressReporterDialogue`: the work's window is that, never cast to the old one). `Loading` is one window for work without its own: `ShowLoading` or `ShowProgress` (a count, and a `cancel`
  for its X) from any thread, then `Close`. Closed by the user it stays away until that `Close`, so always end the
  work with one; canceled work is known by its `cancel`, so pass the same one each time.
- **Storage.** `ExtLibs/Utilities/DataCleanup`, run by `Program.Main` before the network is first used, keeps each kind of
  the app's own logs in the data folder within 100 MB (`network.log`, which app.config has .NET write every web request
  to; `MissionPlanner.log`, of which log4net keeps 30 for every day; `trace.log`) and deletes zips that have been
  unpacked. A new log or download the app leaves there belongs in it. Flight logs, map tiles and elevation data are the
  user's and aren't touched. Tested in `MissionPlannerTests/Utilities/DataCleanupTests.cs`.
- **Usage statistics.** `ExtLibs/Utilities/Tracking.cs`, with upstream's public API, sends the anonymous statistics to
  PostHog in batches from the thread pool: `$screen`, `firmware_upload` (after the flash, with its `result`), `timing`
  and `$exception`, person-less under the `guid` setting's id, dropped on failure, the last ones given a second at exit.
  Nothing is sent while `Tracking.OptOut` (Config, Planner's opt-out, `analyticsoptout`) is set, and upstream's changes to its Google
  Analytics code don't apply here. `Tracking.AddEvent` sends the app's own events, and `AddOnce` and `AddFeature`
  (`feature_used`) send one once a run. Every event says the build: `$app_version` is version.txt's, which releases are
  named by (the assembly's is the csproj's `Version` in every build), `channel` is `Update.Channel` (channel.txt, which
  CI writes, else "local"; an update brings it into a local build's folder too, so `debug_build` is what tells a build
  made here), and `sitl` whether the vehicle picked is a simulator's (`UsageStats.OnSimulator`). `Utilities/UsageStats`
  has the rest of the app's own: `app_started` once the plugins have loaded (a first run, settings brought over, and
  `previous_run_closed` from `Utilities/AppRuns`, a file for each run in the local app data, deleted as it closes; with
  the settings the session starts with), `update_downloaded` and, the next run, `update_installed` (the Updater adds
  `elevated` to the file its `--result=` names when it had to ask for admin), `log_download`, and `params_written` for
  the writes `MAVLinkInterface.ParamWritten` and `ParamWriteFailed` report, counted until 15 s pass without one. A
  plugin's tab is "plugin" in `tab_opened` and a theme the user made is "custom": nothing sent may say who or where the
  user is. Tested in `MissionPlannerTests/Utilities/UsageStatsTests.cs`.
- **Reported exceptions.** `Tracking.AddException(ex, caughtBy, handled)` sends each once a run for each place it is thrown
  from, as `ExtLibs/Utilities/ExceptionReport.cs` describes it (tested in `ExceptionReportTests`): PostHog's
  `$exception_list` with what caused it and their stacks, `exception_at` (the first of the app's own methods), the same as
  text in `exception_stack` (the one to read in an export; a method without a line has its IL offset and token), and
  `$exception_fingerprint`, one issue for each kind of exception in each method, whatever the build and the message's
  language. With it go `caught_by`, `thread`, `uptime_s`, `memory_mb`, `recent_events` and what was connected
  (`UsageStats.State`). `handled` is false only from the handlers of last resort (`Program.handleException`). Messages lose
  their paths, IPs and the user name; a plugin's methods are "plugin" and a script's "script", but for the plugins that come
  with the app (`ownPlugins`: add a new one there). A method called by reflection for the user goes through
  `Extensions.InvokeUnwrapped`, or its exceptions are reported, and shown, as a TargetInvocationException.
- **Flights.** `CurrentState` records each vehicle's flight (`GetFlight`, an `ExtLibs/ArduPilot/FlightRecord`) from
  the heartbeat that arms it (or the first one heard, `ArmedBeforeConnect`) to the one that disarms it, its link's
  vehicles cleared (`MAVList.Clear`, a reconnect) or a disconnect or exit (`FlightTracking.EndFlights`), and raises
  `FlightStarted` and `FlightEnded`. `UpdateCurrentSettings` samples it five times a second for the extremes; the time
  in the air, distance and battery used are what `timeSinceArmInAir`, `distTraveled` and the autopilot's mAh and Wh
  went up by, counts that start again with a new connection added up. The position is kept only for the distance
  from home. `Utilities/FlightTracking` turns the events into `vehicle_armed` and `vehicle_disarmed` (linked by
  `flight_id`; not for a log playing, a vehicle on two links once) and, after one of a minute and 100 m, shows
  `FlightInfo.SummaryText` in `Common.MessageShowAgain`, whose Show me again is Config, Planner's **Show a flight
  summary on disarm** (`SHOWAGAIN_FlightSummary`). `FlightInfo` (what the vehicle is, its board without the serial
  number, a hashed `vehicle_id`, alerts from status texts, the summary's text) and `FlightRecord` are pure, tested
  with the heartbeats on a link in `MissionPlannerTests/ArduPilot/FlightRecordTests.cs`. Nothing sent may say where a
  vehicle or the user is.
- **Commits.** Messages carry no AI attribution trailers. Do not commit or push unless asked.
