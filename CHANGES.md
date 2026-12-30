# Mission Planner - Titan Dynamics Edition - Features

What this fork adds on top of upstream [ArduPilot/MissionPlanner](https://github.com/ArduPilot/MissionPlanner), by area. It describes how the fork behaves today, not the history of how it got there; for that, use the git log. (`ChangeLog.txt` is upstream's own log.)

---

# Branding & Theming

## Titan Dynamics System Theme
A new bundled theme (`titandynamics.mpsystheme`) is set as the default for new installs. Theming also covers controls upstream leaves unthemed — `ListBox`, `PropertyGrid`, `MessagesList`, status tab, menu-bar icons, the Splash form, toast notifications, and the suggestions under search boxes. The main menu's buttons (FLY, PLAN, SETUP, CONFIG, SITL and the rest) are rounded cards, the screen showing in the controls' color and the one under the pointer in the theme's accent at half strength (not Windows' blue), each with its icon and name in the middle.

## One Set of Controls
Every part of the screen is of one kind wherever it is, on every page, window and plugin, in the theme's colors: fields, tick boxes, buttons, sliders, bars, tables like PLAN's, trees like the MAVLink Inspector's, lists, flat tabs, and group boxes as filled cards. Settings are in cards, a row for each, without explanations.

There is one drop-down list, whatever opens it: the mode picker, the lists on the settings pages, PLAN's table and its tool bar, the connect corner, the Logs tab's Tools. A long one is searched by typing, the item in use is marked, and the right-click menus match it.

Messages and questions are one window too, with a title, as wide as their text reads well in, with the main button filled; their text can be selected, and Ctrl+C or a right-click copies it.

Small windows (the link outputs, Follow Me, Moving Base, the status and signing windows, a joystick button's settings) are cards over a bar that says how they are going. Windows made round a map of their own (Survey, Simple Grid, Face Map, Geotag Photos, SIMULATION) have it edge to edge beside a pane of cards, with FLY's imagery, zoom and scale.

## Dark Windows Title Bars and Scroll Bars
Native Windows title bars now follow the application theme rather than always being light, and scroll bars (pages, lists, grids, text boxes, dropdown lists) take Windows' dark style wherever they sit on a dark background, switching with the theme. The main window's title bar meets the menu bar without the light line Windows drew between them at display scaling over 100%.

## New Application Icon, Splash, and Tab Icons
A new app icon (Titan Dynamics branding), redesigned splash screen with rounded corners, and a fresh icon set for the main top-level tabs in both dark and light variants. Connect and Disconnect are bold plugs in the same white and accent as those icons: apart to connect, and joined, in red, to disconnect. Beside them the connection corner is two rows of fields. Not connected: the port box, picked from its list, with the port number beside it for TCP and UDP, over the baud rate for a serial port (typed in, or picked), the address for TCP, or a box that is off for the rest, an empty one saying what goes in it; TCP and UDP connect with what those hold, without asking for them. Connected: the vehicles, picked from their list in the order of their numbers, each its number first (where there are several), then what it is and its link (4 · Fixed wing · TCP5760), over Link Stats in small (what comes down and goes up a second, and the link quality), which opens Link Stats just under it. The Titan Dynamics logo beside them is larger and sharp, made at the bar's size from the originals.

## Spanish, French and German
The whole app in Spanish, French or German, new screens included: menus, settings, messages, tooltips, the HUD's own labels and, with a voice of that language installed in Windows, speech. Parameter names and the vehicle's own messages stay as they are, and flight modes keep their names on the toolbar, the HUD and the **Flight Modes** page. Searches find a setting by its English name or the one shown. Config, Planner lists each language by its own name.

## Plane & Copter Default Icons
Tornado and Proton aircraft are the default rendered icons for plane and copter vehicle classes. Users can also drop in a custom aircraft icon image to override per-vehicle defaults entirely.

---

# HUD Overhaul

## HUD Style
The HUD's right-click **HUD Style** is **Titan**, the default, or **Legacy**, Mission Planner's HUD with the changes below. The choice is remembered. The right-click **HUD Items** shows or hides each part of either style (GPS in Legacy only), also remembered.

**Titan** is a fighter-style HUD after Titan Ground Control's, in the legacy HUD's font and colors: the theme's sky, ground and symbols (Alt Ground Color too), text and lines outlined in dark, a red nose and bank pointer, the autopilot's targets in the theme's target color, green for home and what is well, blue for trends, and orange and red for cautions and warnings. The ground has a grid that slides by as the vehicle flies. Its right-click **Font Size** is **Large** (the legacy HUD's text size), **Medium**, the default, or **Small**, with the mode, the arming state, EKF and VIB in bold.

- **Heading tape** along the top, with the ground track, home, the target heading, the turn trend and the cross-track error under it
- **Speed and altitude tapes** with rolling digits, where each value is heading over the next six seconds, the autopilot's targets, and hatching below home
- **Flight path marker** off the steady nose by the angle of attack and sideslip, as on the legacy HUD, with its AOA/SSA option
- **Corners:** the link as its signal bars and quality, and EKF and VIB in green, orange or red as on the legacy HUD (the GPS is on the main bar; EKF and VIB clickable), the batteries with a gauge (per-cell voltage with Battery Cell Voltage), where the autopilot is going and its ETA in the bottom-left corner until it is about there (within the waypoint radius, or for a plane the loiter radius it circles at), home and wind with arrows, whether it is ready to arm and the safety switch, and the mode
- **User Items** as text alone at the left, each value in bold under its name, as small as it takes for all of them to fit
- **Callouts** over the middle: LINK LOST and FAILSAFE
- **Messages** over the flight mode in their severity's color, as wide as they need up to the HUD's width, shrunk only past that, and raised over the rows in the corners where they would cover them

A smaller HUD shows less, so its text stays readable. Recording the HUD, its web stream, the 3D map's HUD overlay and plugins' drawings all follow the chosen style.

## Layout & Typography
Major reflow of the HUD. Larger, optimized fonts; centering uses cached per-character metrics for stability; left/right scroller arrows scale with font size; mode display has a redrawn trapezoid background; heading scroller shows an `H` indicator for home heading; a degree symbol (`°`) instead of the literal `deg`; `Yaw` is labelled `Heading`.

The HUD's right-click **Aspect Ratio** is 4:3, 16:9 or **Freeform**: freeform, the HUD takes any shape from 2:1 (the widest) to 1:1 (the tallest) as the split under it is moved (remembered), and the video is scaled to cover it, cropped about its center. Double-clicking the HUD opens it in a window of its own that can be any size and shape, the HUD centered in it at its aspect ratio with black bars around it; swapped with the map, it is letterboxed the same way.

## New Telemetry Readouts
- **AOA / SSA / critical AOA gauge** for fixed-wing
- **Low airspeed warning** (red) and **rate-of-change of airspeed** (blue bar)
- **Low ground speed warning**
- **Waypoint and wind arrows** on the HUD under the speed tape: the waypoint / home distance with an arrow pointing at it, and the wind speed with an arrow the way it blows, both relative to the nose. HUD Items (right-click the HUD) can hide either line
- **Dual GPS** support on the top bar
- **EKF / VIBE / GPS1 / GPS2** indicators repositioned to the right-most edge
- **ESC telemetry** in tlog graphs
- **Dual battery** display in the bottom-left

## Plugin-Overridable Icon Slots
Plugins can override the HUD's icon slots for custom telemetry and iconography.

## Pre-Arm & Flight Mode Rendering
Cleaner, more reliable display of pre-arm status and the active flight mode on the HUD.

## Leaner HUD
No Russian-localized HUD variant and no time readout; the CPU message and link stats sit out of the way of the flight instruments.

---

# 3D Map (Map3D)

## Real-Time Vehicle Rendering
The connected vehicle renders in 3D with default STL models per MAV type (plane, quadplane, copter, rover, boat, sub, tricopter, etc.) in correct colors, over terrain drawn out to just past the horizon (30–150 km depending on altitude). The model is uploaded to the GPU once and lit in a shader. Zooming in, the chase camera stops short of the model (its longest side and a margin) instead of going inside it.

With several vehicles connected, every one is drawn with its own model, the ones not selected at half opacity as on the 2D map, each with a locating beacon (rings that grow out to the size of the waypoint markers and fade) and its system ID just above it, so they stand out from far off; selecting another puts the camera straight behind it, with its trail already recorded.

A tailsitter (`Q_TAILSIT_ENABLE` set) is drawn the way it really sits: nose up while it hovers, and steady on its tail on the ground. Through each transition the model turns with the airframe, and when the model's orientation has to be corrected it turns there smoothly rather than snapping.

## Terrain Streaming Engine
Terrain streams Google Earth style:
- **Screen-space level of detail.** A tile quadtree is refined until each imagery texel is about a pixel on screen, up to zoom 24 within 100 m of the ground, 22 up to 500 m and 20 above, so detail follows what the camera actually sees; there is no zoom setting to manage.
- **Near first, center outwards.** Load requests are ranked by distance relative to tile size and by angle from the view center, re-ranked every frame, and dropped when no longer wanted. The finer levels are asked for together, so the ground under the camera doesn't wait for the horizon. Tiles out of view are prefetched coarser so turning never shows holes.
- **No holes or overlaps.** A tile is replaced by its children only once all of them are loaded; skirts hide cracks between levels.
- **A grid until the ground is there.** A floor of 10, 100 and 1000 m lines just under the ground shows where the terrain is still loading or only a smear, and goes as the real ground takes its place.
- **Off the UI thread.** Fourteen workers fetch imagery, sample elevation once per tile and build meshes; the render thread only uploads finished tiles within a per-frame time budget, with BGRA uploads, mipmaps and anisotropic filtering. A bounded GPU cache keeps recently seen terrain.
- **Shared imagery cache.** Imagery goes through the 2D map's tile cache, so tiles seen on the 2D map and imported `.mappack` files load instantly and offline mode works.
- **Elevation that always arrives.** Missing SRTM cells are downloaded instead of leaving gaps; tiles start from their parent's heights and are re-meshed when the data lands.
- **No reloads while flying.** Tiles keep their own UTM origins, so moving the scene origin never discards loaded terrain.
- **Light when hidden, quick to show.** A hidden 3D map stops drawing and loading at once. Within a minute it comes back as it was, the ground there at once; after that its terrain and elevation data are freed so RAM drops back, while the view itself stays ready. Elevation lookups never block the UI, and the vehicle model loads in the background.
- **Idle rendering.** Full frame rate only while something changes (connected vehicle, terrain streaming, markers, ADS-B, input, the 2D map moving, or the stats panel open); otherwise one frame a second.
- **Stats For Nerds** (3D map Settings, off by default): a colour-coded panel with FPS and a frame-time graph, terrain streaming internals (tiles, per-zoom histogram, GPU memory, queue, load rate, failures, elevation status), the camera view and GPU info.

## The Plan in 3D
- **POIs** stand on the ground in their colors, and **rally points** at their altitudes, as on the 2D map, facing the camera; under the pointer a POI shows its name and a rally point its altitude. A rally point is a purple disc with a white **R** on both maps
- **Fence exclusions**, polygons and circles, are red walls that fade out as they rise, from under the lowest ground along each to twice the vehicle's height over it or 200 m, whichever is more, hidden behind hills

## Camera & Visual Effects
- **FPV mode** with smooth camera movement and pitch-matched heading lines; Alt-F swaps between FPV and the chase view
- **HUD Overlay** setting: the DATA tab's HUD, with its items and plugin drawings, over the 3D view without its sky and ground
- **Clouds**: three drifting layers (cumulus, patchy mid-level cloud and high streaks) at least a kilometre above the vehicle, with cloudy and clear stretches, shaded from below, hidden behind high terrain and fading into the horizon; a **Cloud Density** setting from 0 (none) to 100, default 50, sets how much of the sky they cover
- **Orbital camera** mode
- **Distance haze** that fades terrain into the sky's horizon colour before the edge of the loaded terrain, at every altitude
- **Sky gradient** that follows the true horizon through pitch and roll
- **Heading indicators** and dynamic render distance
- **Trailing flight path** with Kalman-smoothed lines on all axes, curving into the vehicle along its velocity; render gated on stable telemetry
- **Smooth Movement** setting (on by default): the vehicle's position, altitude and attitude, its trail and ADS-B traffic are carried along between telemetry updates and filtered; off, everything is drawn from the raw telemetry. Disarmed, or when the position jumps more than 100 m, the vehicle and the view go straight to it instead of gliding across the map
- A telemetry log playing shows in the 3D map as in the 2D map: the vehicle, its trail and mission at the logged positions, unsmoothed, as the log pauses, speeds up and winds
- **High-altitude rendering** improvements

## ADS-B in 3D
ADS-B traffic is rendered with proper depth testing and pass ordering so it correctly occludes against terrain and the vehicle.

## Persistence & UX
- Camera distance, height, and angle saved on close
- Settings dialog overhaul with persistence and out-of-range guards, opened from a translucent gear icon in the top-left corner
- Configurable **Marker Size**, for the waypoints and the other vehicles' beacons
- Waypoint markers fade out as the vehicle comes within 61 m of them, gone at 15 m, rather than vanishing at once
- A yellow dot marks the centre of each numbered waypoint marker
- Reset button defaults aligned with settings defaults
- 2D ↔ 3D map waypoint and position synchronization
- The view stays on the 2D map's position until the vehicle reports where it is now (a GPS fix or a position estimate), not on a position left from an earlier connection or a GPS without a fix
- Waypoints sit at the height their altitude frame gives (above home, above the terrain under them, or above sea level), legs into terrain-frame waypoints follow the ground, and the vehicle flies at its height above home over the ground at home, so it meets them over any terrain
- 3D Map cleanly stops on disconnect and tears down before app close

## GPU Acceleration
GPU acceleration is enabled application-wide, with a registry-level Windows GPU-preference hint to prefer the discrete GPU on hybrid systems.

---

# Tab & Layout Restructuring

## New Themed Tab Strip
Replaced the dated FlightData tab bar with a modern themed strip and refreshed icons, the same flat tabs as under the DATA map: the open tab filled and underlined in the accent, wrapping onto more rows where they don't fit in one. A tab's page fills the area under the strip, with only its own padding. Every tab can be under the HUD or under the map: drag a tab to another place or to the other side, right-click it to **Remove** it, and add a removed tab back with the **+** at the right end of the tabs. Where each tab is, and its order, are remembered. At first, after an upgrade too, the HUD has Dashboard (open), Actions, Video, Tuning, Status, Inspector, PreFlight, Scripts and Logs, and the map 3D Map (open), Messages, Params and Live Data; **Reset Tabs**, on a right-click beside the tabs, puts both sides back to that; under it, that menu says tabs drag between the left and right strips.

## New / Re-purposed Tabs
- **Params tab** in FlightData, under the DATA map at first
- **Tuning tab** in FlightData (vehicle-aware: plane/copter/rover). It and the Config tuning pages have roll, pitch and yaw side by side on compact cards with their units, two across in a narrow pane, the RC options and transmitter tuning on cards of their own, and only the parameters the vehicle has. Changed values are marked and counted until the red **Write Params** sends them, with **Refresh** and the pitch and roll lock in a bar over the cards in the tab and under them on a Config page; turning on the harmonic notch brings its settings. The plane page's Navigation Angles card also sets the pitch trim (`PTCH_TRIM_DEG`). Copter Basic Tuning has sliders for stick feel, roll and pitch sensitivity, hover throttle and climb, with the usual range marked
- **Video tab** in place of the HUD's right-click Video menu: one source at a time (capture device, RTSP stream, MJPEG stream or GStreamer pipeline) with one Start/Stop button and a status indicator across the top (stopped, connecting, playing and its size, no video), remembered between launches, an RTSP URL that plays as entered with a HereLink preset, and cards as the Actions tab's for the HUD overlay (Alt-H flips it) and OSD color, and for recording the HUD (with an Open Folder button). Start and Record HUD are green, and red to stop. Capture devices and their formats are read in the background, each device opened once, so the tab opens without a pause
- **Inspector tab** (MAVLink Inspector exposed without `Ctrl+F`; the same inspector opens in its own window from Config, Advanced): every message by system, component and message, with each message's id, rate and bandwidth, and its fields' latest values in the accent color with their units (and descriptions on hover). A search box, as on the Status tab, with GCS traffic beside it, shows the messages whose names contain the text with all their fields, and the fields whose names do, opened under their messages. Selecting a field graphs it at once from the readings already received, beside or under the list as space allows, a line per element of an array field; selecting anything else, clicking past the list or Escape shows no graph. Over the graph: **Smooth** (Off, Light, Medium or Heavy: a moving average drawn over the readings, which stay faint behind it), **Best fit** (the straight line through the readings, with its slope per second), **Derivative** (the rate of change per second in place of the value) and **Points**, the last 250 readings or as many as you set; Smooth, Best fit and Points are remembered. Under it, the last, lowest, highest and mean readings and their standard deviation, a row per line; the graph's numbers (its scale, these and the reading under the mouse) have three decimals at most; its right-click menu saves the readings as CSV. **Pop out** puts the graph in a window of its own, titled with the field, message, system and component, which stays up when the inspector is hidden or closed, so several can be open at once
- **Logs tab** unifying former Dataflash and Telemetry tabs, as two pages on tabs along its bottom. **Dataflash Logs** lists the vehicle's logs on **Refresh** once it's disarmed (number, date and size; a click on a row ticks it, the header's box all of them) and downloads them with a bar and one line of status (which log, how far, how fast, the time left) and **Cancel**, a log downloaded again replacing its copy; **Erase All Logs** asks first. **View Log** asks for a log (.bin or .tlog), starting in the folder the last one came from, and opens it in the UAV Log Viewer website in a window of its own (as the AM32 configurator page, 85% of the screen in its shape), reading it from this computer without uploading it, beside **Open Log Folder** and **Tools**: the Log Index, Review Log [Legacy] (the log browser), the conversions (KML and GPX, First Person KML, .bin to .log, MATLAB), Auto Analysis, Geo Reference Images and Anonymize Bin Log, which copies a log with its positions moved
- **Telemetry Logs** (the Logs tab's other page) lists the tlogs in the log folder by vehicle type, as the folder sorts them (newest first, with each one's system, length and size); a double-click plays one, **Play** the one picked, and **Load Log** one from anywhere. The speed box shows the speed the + and - keys set. Playback is off while a connected vehicle is armed
- **Log Index** (the Logs tab's **Tools**, or `Ctrl+F`): the logs of a folder and those under it, each with its flight on a satellite map, its date and times as Windows writes them, the vehicle type, time in the air, distance and farthest from home (counted as the UAV Log Viewer counts them), size and folder. The columns fill the window and a click on a heading sorts by it. **View Log** on a row opens that log (as a double-click does), and the logs selected are added up and can be deleted together. Scrolling stays smooth with thousands of logs
- **Status tab** in FlightData, before the Inspector tab: every value the vehicle has, numbers, yes/no and text, in their groups, live, with a search, listed as in the windows that pick values (the HUD's User Items, Live Data's values), where the numbers have a box each
- **Multi Plot** (the button at the right of the Live Data tab's tools): a window that plots as much data as you add, Status values and MAVLink fields (**Add Data** searches both, Ctrl or Shift picks several), each in the Inspector's graph under its name, with an × that removes it. **Smooth**, **Best fit**, **Derivative** and **Points** are on the bar beside Add Data and Remove All, and apply to every plot. They are laid out in a grid with as many columns as keep each plot nearest 5:3 at the window's size, in rows as even as they can be (an even number of them so every row is full). The data shown, the derivative, and the window's size and place are remembered
- **Help tab** hidden by default; the Gauges and Transponder tabs start removed (the **+** adds them)

## Splits, Sizing & Defaults
Split percentages on every divider in the main GUI persist across launches, with faster swap and resize behavior. New installs default to maximized window and ~50% HUD width. HUD vertically centers when swapped with the map.
The dividers on the DATA screen and in the parameter list are slim themed bars with a grip, lighter under the mouse and in the accent color while dragged, and the panels resize live as one is dragged. The bar under the HUD stays put at 4:3 and 16:9, where the HUD's shape sets it, and moves in Freeform. The HUD's side can't be made so wide, nor the HUD so tall, that the tabs under it have less than 15% of the screen's height. The maps and the HUD meet the screen's edges and the bars between them, with no outline, and a tab strip's first tab starts at its edge.

---

# Parameters

## Async Loading
Parameter documentation and ranges (~6000 entries) load asynchronously, eliminating the multi-second freeze on the Full Parameter List screen.

## Download Window
The window over a parameter download shows the vehicle's firmware, board and frame, how far it has got, how many parameters are in of how many, whether the list is coming as a MAVFTP file or streamed, the link quality and the time taken. A failed download stays on screen with what went wrong. The connect's window matches it, in the theme. Both stay above the main window, so neither can be lost behind it while the main window waits on it.

## The Table
One bar is over the groups and the table, the groups shown and hidden by the menu button at its left, and each row says what its value stands for (the option it is, or the bits set in a bitmask) over all it can be. The current row's options open in the app's drop-down list, each with its value (0.5 as well as 2), a bitmask's bits are ticked in that list, each shown by what it adds to the value (1, 2, 4 and on), and a number is stepped or typed beside its range. Changed values are marked in green, ones the vehicle didn't take in red, and favorites are stars. The search looks in every parameter's description and options, and a refresh keeps the parameter you were on.

## Search & Autocomplete
Themed search bar with suggest-only autocomplete; search resets when navigating away. No warning dialog or obsolete presets on the param page.

## Loading a Param File
**Load** shows the file's calibration, out-of-range and missing parameters in one dialog, a table each with the file's value and the vehicle's, scrolling rather than running off the screen, each with its choice: skip the calibration (accelerometer, gyro, level, compass, barometer and airspeed, and sensor IDs) and keep the vehicle's, load the out-of-range values anyway, write the missing ones by name. Calibration is skipped unless unticked, as to restore a backup of the same vehicle, and the dialog always comes up when the file would change any of it. Read-only values are left as they are. Write Params sends a changed system ID last, so the vehicle taking its new ID doesn't cut off the rest. On ArduPilot it can also write the parameters the vehicle doesn't list: **Write Params** sends them by name after the rest, in passes, so the parameters behind any `_ENABLE` the file turns on (`OSD2_ENABLE`, `Q_ENABLE` and every other) go in with the same write, as do others that come into being once one is set. Write Params ends with one dialog, in the same tables, for what it couldn't write, what it wrote by name, which parameters still need a reboot (with a Reboot button), and the parameter refresh.

## Other
- No confirmation dialogs after param writes (reboot-required and save-failed are still shown)
- Toast notification on successful param write, which leaves the focus where it was
- Tree collapsed by default in tab embeddings to save space, with a drawn arrow on its show/hide button
- Param lists that are showing, including the one docked under the DATA map, reload once the full list has arrived after connecting
- **Reset** (to defaults) sits apart at the toolbar's right edge as a plain button

---

# Setup & Configuration Pages

## Motor Setup
**Motor Setup** (upstream's "Motor Test") lists each motor of a multirotor or quadplane in a table: where it is on the frame, which way it turns, its output (the list shows what each output is already set to) and a **Spin** button. A drawing of the frame beside it lights the motors that spin and turns them the right way. **Spin All** and **One by One** test them all at the throttle and time set at the top, and **Identify** spins one and asks which motor turned, in the table or on the drawing, then sets the outputs to match. A big **Stop** (or Esc) is always in reach at the foot of the page, beside what is spinning or why the autopilot refused a test. A motor that turns the wrong way is turned around with its **Reverse** tick, with no wires to swap, where its ESC is on DShot (BLHeli_32, BLHeli_S 16.7, Bluejay or AM32); it takes a reboot. **Read the Guide** opens ArduPilot's motor order diagrams in a window of its own, as the log viewer opens.

A fixed-wing plane has the same for its motors, which are the outputs set to Throttle, Throttle Left or Throttle Right; with two, Identify asks whether the left or the right one turned. ArduPlane has no motor test for a plane's motors, so a spin sets the output to no function, drives it, and sets it back.

## Servo Output Tab
The outputs are a table in the look of the PLAN screen's, which opens at once and keeps its columns' widths on a wide screen. Trim is a slider to click or drag, over the range from min to max, and Equidistant centers that range on trim and keeps both ends as far from it, with the distance in a box of its own. Min, trim and max accept 500–2500 µs and step by 10, typed, with the arrows beside them or with the keys (Tab goes through the settings). Edits are written in the background as you make them, so the page never waits on the vehicle. Each non-motor output has Min, Trim, Max and Sweep buttons: Min, Trim and Max hold the output there for 3 seconds (following the box as you edit it), and Sweep moves it once through max and min and back to trim; the same button stops it. The output's function is set to none for the test and set back after (or the next time the page opens, if the link drops mid-test).

## Calibration
- **Accel Calibration** shows the six positions in a grid, the one the vehicle asks for lit and the rest faint, and says how it ended; Level and the simple calibration run while the page stays usable
- **Compass** lists the vehicle's compasses in the order it uses them, each with whether it is used, calibrated, external or missing, its orientation, and buttons to move it up or down, and **Remove Missing** under them. One card calibrates them: onboard, with a bar for each compass, why a try failed and the result, by heading for a large vehicle, or in flight. Reboot is offered when the vehicle needs it: after a new order, and after a calibration, as it doesn't arm until then. The page for older firmware has the same calibration
- **Radio Calibration** goes step by step on a card that says what to do next and which channels haven't gone from end to end yet, beside the two sticks, whose dots go the way the sticks do; every channel is in a table with what it does, its live bar with the marks of its range, its values and Reverse. It can be canceled, and doesn't start or save while the vehicle is armed
- **ESC Calibration** says how to calibrate and what each motor setting is, for quadplanes too

## Other Setup Pages
- **Battery Monitor**, under Mandatory Hardware, has a card for each battery, two to a row with batteries 1 and 2 beside each other: its voltage, current and what remains in large type, its monitor with only the settings that one uses, its capacity, and calibration from a measured voltage or current (a DroneCAN monitor's current too, where the firmware can scale it, [#27](https://github.com/Titan-Dynamics/TitanPlanner/issues/27)). Batteries 3 to 9 are turned on there too, a new monitor offers the reboot it needs and then shows its settings, and a Low battery alert tick under the cards has this computer say when it is below a voltage or percentage
- **Serial Ports** is a table of the ports, each with its speed, protocol, RTS/CTS and options set in its row and the flight controller's own name for it beside its number, filled in as the vehicle sends it. Ports not in use are faint. Under it are what a protocol changed with it, how many MAVLink ports there can be, and, once something was changed, the reboot it needs
- **Flight Modes** shows the mode switch's six positions in a table, with the one the switch is in lit up and the switch's channel and live value over them. Beside it are the RC options: each channel's function, with its value and whether that is low, middle or high, in a list that can have any parameter
- **Failsafe** says what the vehicle does in plain sentences, in a card each for the battery (low, then critical), the radio and the ground station: when it acts, after how long, and what it does then, with every action the firmware has. The radio and servo values are in a table with the channels and outputs named and the throttle's failsafe marked
- **Frame Type** has a tile for each class of multirotor and for each type the class can have, drawn from above with the motors' numbers and which way they turn, with Betaflight's, DJI's and the clockwise order among them. It is there for quadplanes too, and says when no frame is set or the type doesn't fit the class
- **Initial Tune Parameters** asks for the props and the battery in cards, with units and what each option sets
- **HW ID** lists the vehicle's sensors by name, with the part, bus and address of each; a press on an ID copies it
- **ADSB** has the receiver, the aircraft around, avoidance and the aircraft's own identity in cards; turning ADS-B or avoidance on brings up its settings at once, and a uAvionix transponder's flight ID and registration can be set
- **Heli Setup** has cards in the order a helicopter is set up: the swashplate and collective, a button for each manual servo position, the servos with where they are now, the rotor's speed with its throttle curve and governor, and the tail. Only what the type and mode in use need shows
- **Airspeed**, **Range Finder**, **Optical Flow** and **Parachute** show only the settings the chosen sensor type uses, with live readings; they fetch the sensor's settings once it is turned on and offer a reboot when a change needs one. Parachute picks its output or relay from a list that says what each is set to now, and picking a TeraRanger One sets its range to the 0.2 to 14 m it measures
- **Camera Gimbal** has a card for the gimbal, each axis, the shutter and the neutral and retracted angles, for current ArduPilot's gimbal and camera settings as well as the older ones; an axis shows the angle at each end beside the servo's pulse there, and the lists of outputs and channels say what each is used for
- **Compass/Motor Calibration** has Start and Finish with what to do with the throttle beside the live current, interference and the vehicle's messages, with the graph in the theme's colors; **GeoFence** turns each kind of fence on with a tick beside its limit, in the app's distance units; **CAN GPS Order** picks the node for each GPS from a list and says which node answers now
- **Sik Radio** is one table with a column for each radio, its settings in the order they are used and in plain units, with those that have to match and don't marked; Load, Copy to Remote and Save are at the top
- **RTK/GPS Inject** has cards for where the corrections come from and the base station beside the map, each constellation's satellites as signal bars with when it was last heard, and saved base positions in a table; Survey Again surveys from then on
- **DroneCAN** lists the bus's nodes in a table in ID order, with mode and health in color and how long a silent node has been quiet, beside the one picked: its parameters (laid out as the Parameters page, with Compare and a report of what the node didn't take), update, files, restart, versions and bus statistics. Its **Inspector** is laid out as the MAVLink Inspector, a field's graph beside the tree. **CubeID Update** is three steps in one card
- **Bluetooth** and **ESP8266 Setup** save without holding up the window and say on the page how it went; **OSD** raises only the telemetry streams slower than an OSD needs, on every telemetry port; **PX4Flow**'s focus mode shows the sensor's picture on the page
- **Antenna Tracker** has the controller, pan and tilt on cards, with where the vehicle is from the antenna, and its tuning a card for each servo and its gains, with a test that says what pulse it sends
- Setup's **Advanced** tools are cards by what they are for, each with what it does
- Each change on these pages is written as it is made, and the page stays usable meanwhile

A **Web Tools** section under Optional Hardware gathers the hardware websites: **AM32** (the AM32 configurator), **TitanLRS** (the TitanLRS web flasher), **Backpack** (the radio backpack's web page at 10.0.0.1, or, while it doesn't answer, that the page needs MAVLink telemetry through an ExpressLRS or TitanLRS radio, with a Retry) and **EdgeTX Buddy** (EdgeTX Buddy's radio flasher).

## Planner Settings
Config, Planner is cards: the settings profile with **Save** and **Reset** at the top, then units, appearance, connection and telemetry rates. The speech options show under **Enable speech** while it is on, the rate preset in use (**Fast**, **Medium** or **Slow**) is lit, and the keyboard shortcuts are a table at the end with each key drawn as one. Choosing another profile puts its theme, units, ground station ID and USB auto-connect in use straight away. **Autohide top bar** and buttons for the **2D Map settings** and **3D Map settings** are with the theme and language, and there is no Layout to choose: every page and tab is there.

## Standard and Advanced Params
The parameters in groups with plain names, each with what it does, its range and its units, and a search through all of it. They open at once, each change is written as you make it, and Undo puts back what it was.

## Onboard OSD
The settings are a table with plain names and what each does, and each screen is shown at its own resolution, over a sky and ground, under a line of its settings (Use this screen, the channel range, the resolution, and the font for MSP DisplayPort and the ESC for the ESC items where those apply), beside a search and a list of its items with what each shows, each turned on with a tick and placed by dragging it, with the arrow keys once the preview is clicked, or by its column and row ("23, 8") in the list. The bar between a screen and its tables moves, the screen as large as its side has room for, and stays where it was left on every screen. Screens 5 and 6 name the parameters they change in flight. Each change is written as it is made, with **Write changes live** on; off, they wait for **Write**.

## MAVFtp
The open folder is a path, and its files a table that sorts by name, type, size or date, with buttons for Download, Upload, New Folder, Rename, Delete and Mount as Drive, keys for the same (F2, Del, F5, Enter, Backspace), and a line on what is happening and how far it is.

## Setup and Config Navigation
The pages are in a new list at the left of both screens, in the app's look: sections (Mandatory Hardware, Optional Hardware, Web Tools, Advanced) open and fold with a click, and stay as they were left. A mark slides to the page opened, the list scrolls smoothly where it is long, and the arrow keys and Enter go through it. Each Setup page has a few words on what it is for under its title. What was on Advanced itself is **Tools** in it. Pages open at once, each shown as it is laid out.

## Install Firmware
A tile for each firmware with the version there is, one for every copter frame, and **Stable**, **Beta** or **Dev** picked over them, with a warning on the page while it is Dev. Under them are a board as it is plugged in and how the installation is going, then the other ways, each with what it does: every firmware there is, a file, and the bootloader's restart and update. While a vehicle is connected the page has the bootloader's update only. The older page (Install Firmware Legacy) is hidden. Setup opens on Install Firmware while not connected, unless another page was open before.

## Security
Under Advanced, for secure boot, where a flight controller runs only firmware signed with your key: what it is for and who needs it, then three steps, the key, the bootloader and the firmware. A file that can't be signed says why.

## Joystick Configuration
The Joystick page (Setup, Optional Hardware, and the window `Ctrl+J` opens from anywhere) has the joystick and its settings on one page: on one line the joystick, Enable, the settings for a vehicle type with Import, Export and Save, and at its right Elevons, Manual and the send rate; under it side by side its raw values, each channel's axis by the joystick's own names, with its live output, expo and reverse, and each button's function, with what it is set to as a button that opens its settings; rows light up as buttons are pressed, and more than 16 buttons can be used. A function's settings open in a small window with OK and Cancel, in plain units (relays from 1, repeat times in seconds), with the flight modes of the vehicle type being set up. Each Detect button says "Move it" or "Press it" while it listens, with no prompts: a channel takes the axis that moved most in 3 seconds, a button row the next button pressed. The send rate (25 to 100 Hz, 50 by default) sets how often the joystick is read and sent to the vehicle, each reading going out as soon as it is taken, and how often the window shows it. A round joystick button on the main toolbar, beside the GPS, shows while a joystick is plugged in: its controller gray, or in the accent color while it is enabled; clicked or right-clicked, it offers **Enable** (or **Disable**) and **Settings**, which opens the window. The map has no Disable Joystick button: the toolbar's icon disables it. Only one window opens at a time, as big as all of it and no narrower, its tables widening with it; opening it again brings it to the front. A joystick plugged in or unplugged while it is open shows at once, and the one being edited is opened again when it is plugged back in. Each joystick has a configuration for each vehicle type (Plane, Copter, Rover and other vehicles), chosen beside **Settings for**: the connected vehicle's type while one is connected, and any type, saved or new, while none is. The window shows the configuration the joystick uses, which Enable and Disable keep, and asks to save changes before it closes or moves to another configuration. Mission Planner's joystick configurations, one per vehicle type, are read for any joystick without its own and are left unchanged, and Import applies them to the joystick chosen.

## Configuration Profile Management
Save and load named configuration profiles for the Mission Planner application itself, at the top of Config > Planner: the profile in use, **Save**, which asks for the new profile's name (and before replacing one), and a red **Reset**, which asks first, then closes TitanPlanner and starts it again with the settings in use (the current profile's) back to their defaults, as at a first launch; the old ones are kept beside them as a `.bak` file.

---

# Auto-Connect & Devices

## USB Auto-Connect
A dedicated USB auto-connect path with VID coverage for all common flight controllers (including Cube). Toast notification fires when a device auto-connects. Auto-connect is disabled while flashing firmware to avoid races.

## Port List
The connect corner's port list follows serial ports as they are plugged in and out, and is read again each time it opens and closes. The ports and their names are read in the background, so the list never holds up the window: an open list takes the ports that come and loses those that go without moving the pick, and names fill in as they are found. Each port shows its device's name, including USB serial devices Windows' serial port list leaves out (most flight controllers), and a device later given the same port is named afresh.

## ELRS
ELRS airport support added. Connecting to and disconnecting from an ESP32 device over USB serial (an ELRS transmitter, for one) never resets it: a link opens with DTR and RTS both asserted, changed in an order that can't reset the chip, and they are dropped RTS first on close.

---

# Multiple Aircraft

Several aircraft on one link, told apart by their MAVLink system id, flown from one ground station.

## Switching Aircraft
The other aircraft on a link get their parameters in the background after the connect, so switching to one (the system id selector, or a click on its map icon) is immediate, and the one switched to goes first. An aircraft without MAVFTP gets the download dialog the first time it is selected. The Planner settings can turn the background downloads off for a slow link shared by several aircraft.

---

# Mode Selector & Vehicle State Toolbar

## Top-Bar Mode Selector
A compact mode selector lives in the top menu bar. Users pin the modes they want as toolbar buttons (persisted in `ModeSelectorPinned`); only the pins the connected vehicle has show, so a plane's FBWA stays off a copter's toolbar and comes back with the plane. The dropdown shows the vehicle's configured `FLTMODE1`–`FLTMODE6` (`MODE1`–`MODE6` on Rover) in a "Configured modes" section on top (they also lead the toolbar, ahead of the user's own pins, with a vertical line between the two), then the full "Flight modes" list with favorite stars, sized to the list up to 640 px and scrolling where the window is shorter; it refreshes on connect and whenever a flight-mode parameter is written rather than polling. The selector auto-sizes based on available space and hides when not connected.

## Vehicle State Toolbar
Arm/disarm indicator, a chip edged in red while disarmed and filled red while armed; the mode is the app's drop-down field edged in the accent, and pinned modes are chips beside it. The GPS status: clicked or right-clicked, a menu under it with each GPS's satellites and fix, HDOP, VDOP and course, updating live, opened and closed as the joystick icon's menu is.

---

# ADS-B

- Built-in **ADS-B HTTP endpoint**
- Aircraft type & category fetched from the API
- Sprites updated to **tar1090** style
- Distance ranges adjusted to 1, 5, 10 km
- Enhanced tooltip with altitude delta and smart distance formatting
- Speech callouts of proximate aircraft
- Emitter category support; squawk fixes
- Live traffic from **[adsb.fi](https://adsb.fi)** by default, about once a second (personal, non-commercial use); adsb.lol or any other ADSBExchange-style API can be used instead
- **Smooth traffic motion:** aircraft glide along their track between feed updates on the 2D and 3D maps instead of jumping

---

# Dashboard

## Tiles
- The Dashboard tab is a grid of tiles that fills the tab, in rows as even as they can be, each as near twice as wide as high as their number allows: its label, its value large in its color and unit, and, where set, a bar (from zero where its ends are either side of it) and the last minute's trend behind the number
- Any value the Status tab has can be a tile, picked from a list in groups that can be searched: numbers, yes/no values, the flight mode, the GPS fix, and the vehicle's own named values. Battery `Wh` used, and the instantaneous `mAh/km` and `Wh/km` (the present current and power over the ground speed), are among them
- Units for each tile: distance, altitude, speed and climb rate default to the units set in Config, Planner (a long way, such as the distance traveled, in km or mi), time shows as a clock, in seconds or in minutes, and temperature, pressure and charge have units of their own
- Each tile's decimals, a label of its own, and its color, from a color picker whose custom colors are the dashboard's own; a color too pale or too dark for the theme is shown just lighter or darker enough to read, and a tile added takes a color no other tile has
- **Caution** and **Warning** levels, below or above a value: the tile turns amber or red, with a warning sign. The Warning Manager's colors show on the tiles of their values
- Values are dimmed while no vehicle's data comes, but not while a telemetry log plays

## Editing
- Drag a tile to move it, the others making room as it goes
- A double-click on a tile, or its right-click menu, edits it in a window that shows each change on the tile as it is made (**Cancel** puts it back); the menu also removes it or adds a tile after it, and a double-click on empty space adds one at the end
- **Undock** opens the dashboard in a window of its own that stays on top and keeps its place
- **Reset** puts back the tiles it starts with, each in its color: altitude, ground speed and airspeed with their trends, climb rate with a bar from -10 to 10 m/s, heading, time in the air, distance to home, to the next waypoint and traveled, RSSI with a bar and Caution under 30 % and Warning under 15 %, and the battery's voltage (with its trend), current, power, mAh used and Wh/km

## Long Range Hooligans Dashboard
A window (`Ctrl+L`, or LRH Dashboard in the Tools window) with the LRH logo in white or black to suit the theme:
- The last 60 s of battery voltage, current, power, Wh/km, mAh/km, MAVLink packets per second down and up (with the bytes per second and link quality), and the radio's local and remote RSSI, each with its latest reading and the minute's low, mean and high
- The range left (the charge left, from `BATT_CAPACITY` or the battery's remaining %, over the last minute's efficiency), the distance to home, the margin, the time left, and the range against the distance to home over the minute
- A banner that turns amber when the range left is under 1.3× the distance to home, and flashes red when it is under the distance to home
- Live, Bingo and PPS tabs; **Load PPS** reads a Performance Prediction Software export (the airspeed sweep and the airframe summary) and remembers it; while one is loaded the button is **Clear PPS**, which forgets it
- **Bingo**: for each waypoint of the vehicle's mission (else the PLAN screen's), its distance from home, the battery predicted on arrival and the bingo level (the battery to RTL straight home from there plus a margin you set), from the PPS power at the cruise airspeed, the climbs, `DO_CHANGE_SPEED`, loiters and the live wind; the first waypoint below bingo is the point of no return, and in flight it starts from the vehicle's position and the energy used
- Bingo shows the estimated pack voltage under cruise load beside each battery % (on arrival and at bingo), from the chemistry (Li-ion, LiPo or LiHV), the cells in series (from the live voltage, or set) and in parallel, and the internal resistance per cell, or the pack's resistance estimated live from the voltage's answer to throttle steps
- A margin of 0% is Mo mode
- **PPS**: in steady, level, straight flight, the power, current, throttle, Wh/km, pitch and prop RPM against the PPS prediction at the airspeed flown, and the PPS power curve with the session's steady readings over it
- The spectrogram moves to `Ctrl+Shift+L`

---

# Mission Planning

## Upstream Mission Features Included
The WPOverlay2 rendering pipeline with its MissionStyleEditor, `MissionSegmentizer` arcs, `GMapRoute` arrow modes, `GMapMarkerWP` marker types with centered text, the plane return-path command, and correct `DO_LAND_START` Z units.

## Fork Additions
- **Survey (Grid)** has its settings on cards in three tabs beside the map (photos, flight and mission; the lines; the camera), showing only what goes with the pattern, trigger and vehicle chosen, with the flight time, distance, photos, area and resolution under the map and Add to Mission always in reach; **None** as the camera sets the lines' distance yourself. **Simple Grid** and **Face Map** have the same look
- **Geotag Photos** shows the flight and its photos on a map, the settings for the chosen way of matching on cards, and the next step to press filled in; **Mission Style** has its rules in lists beside their settings
- The PLAN map fills the width of the screen, with its controls floating on it in the DATA map's style: Load File, Save File, Find Location and Offline Maps in the top-left corner, Undo and Redo beside them, round polygon, zoom and autoland buttons under them, the DATA map's zoom down the right edge, and beside it Read and Write, with how they go (Standard, Fast or MAVFTP), at the top and the home location, map type, grid, KML and custom map tiles at the bottom, which fold away. Mission, Fence or Rally is chosen at the start of the bar over the waypoint table
- The PLAN map's bottom-left corner has an estimate of the mission's distance and time: how far the vehicle flies over the ground from home to the end, with every loiter (its turns, its time at the cruise speed, or the climb it is for), repeated jumps, the return home and a plane's landing after it, and how long that takes at the vehicle's and the mission's speeds, with a copter's climbs, waits and landing. Climbs aren't counted as distance, and a mission that never ends says so
- Over the home location's card, while the pointer is on the map, is how far and which way the pointer is from the last waypoint and from home, its position and the ground altitude there; a click on the position switches between GEO, UTM and MGRS
- Zooming to the mission, the vehicle or home on the PLAN map, and to a mission or polygon as it loads, uses the part of the map that is clear of the terrain profile and the controls
- Right-click menus are in the theme's colors throughout: both maps', the HUD's, the dashboard's, the messages', the graphs' (Live Data, Multi Plot and the MAVLink Inspector) and the gimbal video's
- The DATA map's right-click menu is shorter, its items named in sentence case (**Go here**, **Set altitude**, **Go to coords**) and grouped by what they are for, with the camera and the gimbal's video under **Camera/gimbal**, setting home and the EKF origin under **Home**, and **Jump to tag** and the Stats and External Guided plugins' items under **Misc** at the bottom
- The PLAN map's right-click menu has everything to add in one place, **Insert**: a waypoint here or at the vehicle, a spline waypoint, loiter, jump, takeoff, land, RTL and, under **Advanced**, upstream's Auto WP tools, or in Fence and Rally a fence circle or rally point. **Load File** opens a menu of what to load: a mission, one to append, KML or SHP
- Points of interest (POIs) on both 2D maps, as discs in the color picked for each: the right-click menu's **POI** has **Insert here**, which asks for a name and color and takes a position typed or pasted in, **Import** and **Export** to a file, and **Clear all**. A right click on one has **Edit** (its name, position and color) and **Delete**, and on the DATA map **Go here**. What is renamed or moved is kept, as are letters with accents
- A click on a 2D map that closes an open menu only does that: it adds no waypoint, and commands no go-to on the DATA map
- The home location on the PLAN map opens to type it in, take the vehicle's position or pick it on the map
- The waypoint table has the Log Index's look and fills the width of the screen, with zeros faded, the current row in the accent and each row's up, down and delete at its end; the bar over it has each setting in a field of its own and wraps on a narrow screen; the bar between it and the map moves live, down to a tenth of the screen either way, and the size it is left at is remembered, under the map or at its right (**Switch Docking**)
- A mission's rows have a right-click menu with **Add Above** and **Add Below**: the waypoint goes halfway to the next one on the map (from home before the first, and on along the last leg past the end), at the default altitude
- Reading and writing a mission, a fence or rally points shows in the parameter download's window: the vehicle, the items of how many, the method, the link and the time; its X or Escape cancels it
- The PLAN screen keeps the mission, the fence and the rally points as you go between them, each with its own undo and redo, written to the vehicle or not; only reading or loading one replaces it. The fence being planned shows on the mission's map, and it and the rally points in the terrain profile
- A click on the PLAN map in Fence mode adds a circle of the **WP Radius**. Exclusion fences are filled in a clear red on both maps. A fence's corners are dots in the theme's accent on PLAN, as a polygon's are, and on the DATA map the fence is its outlines alone. Clearing the list leaves the polygons that were made fences on the map
- The PLAN map has any number of polygons, in the theme's accent. A click on one's outline, or on a fence's row, selects it: its corners can be dragged, and its box has its area and perimeter, **Offset** (larger or smaller by a distance), **Delete**, **Survey (Grid)** on the Mission tab, and on the Fence tab **Fence Inclusion** and **Fence Exclusion**, which a fence goes between and back to a plain polygon with. `Ctrl+Z` undoes all of it
- A fence's return point is set from the right-click menu's **Insert** on the Fence tab: a red marker and a row of the fence, dragged, deleted and undone as the rest. The old Geo-Fence and Rally Points menus, which placed ones that weren't part of it, are only there for a vehicle from before ArduPilot 4.0
- The polygon menu draws one, loads them from a file, a shape file (each of its shapes) or the current waypoints, and saves them all in one `.poly` file
- Going between the Mission, Fence and Rally tabs leaves the map where it is
- The bar over the waypoint table has only the settings for what is being planned and flown: all of them for a mission, though the loiter radius only for a plane or before a vehicle connects, the **WP Radius** new circles have for a fence, and the default altitude, frame and Verify Height for rally points
- Drawing a polygon on the PLAN map follows the mouse: the side being drawn with its length, the one that would close it and the area between them; a right click, a double click, Escape or a click on the first corner finishes it, and clicks on the map add waypoints again
- **Terrain profile** along the foot of the PLAN map: the mission's altitude in the theme's accent over the ground under its route, with its peak and least clearance, places it goes below the terrain in red, and a readout and, along a mission, map marker for the point under the pointer; it folds to a slim bar, and takes the place of upstream's Map Tool → Elevation Graph dialog
- The terrain profile shows the rally points in purple, at the route's nearest point or, without a mission, along a line through them, and follows spline and arc legs along the map's curve
- While connected, the terrain profile shows the vehicle's fence: the ceiling and floor (red when it will hold to them, grey when off or not in `FENCE_TYPE`) and where the route crosses the fence circle, which the PLAN map draws too; points outside the fence are ringed in red and named in its header (after upstream PR [#3813](https://github.com/ArduPilot/MissionPlanner/pull/3813))
- The terrain profile zooms with a dragged box or the mouse wheel and pans with Ctrl+drag, keeping the zoom while the plan is edited; it resizes from its top edge
- **Fixed wing autoland sequence** (right-click → Insert → Advanced → Fixed Wing Autoland): drops a whole landing circuit with LAND at the click, lined up with the takeoff: `DO_LAND_START`, a loiter to the hold altitude and a timed loiter past the far end of a green 25 m × 175 m landing box, a right-hand downwind leg starting where the loiter touches it, a flat base leg, and a final approach that crosses the box's near end and lands in its middle
- The autoland sequence is sized from the hold altitude, the pre-approach angle (base leg to the landing zone) and the final approach angle (inside the box), with a third of the descent flown on downwind; the map's handles move it, resize the box and move the downwind leg, and one on a stem past the box's far end turns it, with the landing heading beside it
- The autoland panel, under its button, asks only for the landing heading and the obstacle height (the base leg flies 10 m above it, which sets the hold altitude), new sequences taking the factory defaults for the rest (4.5° pre-approach, 3° final, 60 s loiter); ticking Advanced mode, which is remembered, shows every input: heading, hold altitude, both angles, loiter time, downwind offset and box size
- An autoland button under the PLAN map's polygon and zoom buttons adds one at the map center; it is lit while a sequence is being edited
- A click on one of an autoland sequence's waypoints, on the map or in the list, opens it for editing; one on any other waypoint is done with it, as **Done** is
- On the PLAN map an autoland sequence shows the obstacle height at the middle of its base leg and the altitudes at three evenly spaced points down its pre-approach; a pre-approach steeper than 6° turns those amber and a final approach steeper than 3° turns the landing box amber, and the panel warns about both
- Convert to waypoints (Advanced mode) leaves an autoland sequence's rows as they are but as plain, individually editable waypoints; this PC remembers it, so it stays plain when the mission is loaded again
- An autoland sequence is recognized again from its rows after loading a file, reading from the vehicle or undoing, so it stays editable; one edited by hand becomes plain waypoints
- **Clear all** in PLAN tab, which can be undone; clear-path from FlightData
- Undo and redo (Ctrl-Z, and Ctrl-Y or Ctrl-Shift-Z) on the PLAN tab for every change to the plan: waypoints, what is typed in the table, home moved by hand, polygons, and a plan that was read, loaded or cleared
- 2D ↔ 3D map waypoint sync
- Improved mission table UI
- "Load waypoints on connect" loads them without forcing a switch to the PLAN tab
- No "New Mission Overlay" announcement when the PLAN tab opens; Edit Style and Use Legacy Overlay live in the map menu

---

# Map (2D) UX

- **Double-click to go there**: a double-click on the DATA map flies the vehicle there in Guided, on or off in the 2D map's settings
- **Click on a waypoint to go there** (on by default): a click on a mission waypoint on the DATA map makes it the current waypoint and switches to Auto, after a confirmation that can be turned off
- The Tools window (`Ctrl+F`) has its tools as cards by what they are for (Vehicle, Firmware & Hardware, Logs, Maps & Terrain, Outputs & Links, Swarm, Video, Planner, Developer), under a search, beside a table of the vehicle's sensors (enabled, present, healthy); `Ctrl+F` brings an open window forward instead of opening another
- **Propagation** settings (`Ctrl+W`, or the 2D map's settings) in sections: the terrain colors (off, the height above the ground or the ground's height, the cell size, an altitude band, the color scale), RF coverage (antenna height, range, clearance, azimuth step) and the range-left rings (around home or the vehicle, with a margin ring)
- **Find Location** added to the PLAN tab
- **Offline Maps** button on the PLAN tab (see [Offline Maps](#offline-maps) below)
- The map types are maps whose servers answer, none from China or Russia, by name with None first; Custom, WMS, WMTS, MapBox and GDAL load any other
- Custom SITL locations; Apollo XI Field default, where the DATA and PLAN maps start on a first launch
- SITL's download shows its progress: the file coming and its size, files and megabytes done, the speed and the time left, with Cancel; files already up to date aren't fetched again, and copies on disk are used offline
- The SIMULATION screen is a pane of cards at the left of its map, where a click puts home: a green **Start** (a red **Stop** while it runs), the vehicle to start as tiles two by two (one picked, kept for next time), and cards for home, the options (Default parameters, Logging, on unless turned off, and the wind: speed, direction and turbulence) and the swarm (its count, 1 for none, how far apart, and one link or separate links; above 1, Start is **Start Swarm** and starts that many of the vehicle picked). While a simulator runs, what it prints takes the map's place, a swarm's a tab per vehicle, the pane is off but for Stop (**Stop Swarm** for a swarm), and Stop, or disconnecting every vehicle it started, ends it and its links; simulators stop with the app
- Larger fonts on Sats/HDOP labels with new VDOP readout
- On the DATA map, drawn as translucent pills and discs, and nothing else on it: the 3D map's settings gear in the top-left corner with the **Follow** button under it; beside it along the top, while there is a mission, its progress (its waypoints on a track filled as far as the vehicle has come); the zoom down the whole right edge (+ and − in its rounded ends, the level, and a slider between, where the mouse wheel zooms too); the wind compass at its bottom left (a disc with the speed and a marker on the rim where it blows to, turned with the map); the vehicle's position and height above home in the bottom-left corner, in GEO, UTM or MGRS, remembered (a click on it switches, and its right-click menu has **Copy Location** and **Copy All**, the whole line); the scale bar over it; and the imagery's attribution in small light text at the bottom, beside the wind compass and clear of the position
- **Follow** is lit while the map follows the vehicle: dragging the map to look around stops it, and a click on it brings the map back to the vehicle
- The gear opens the **2D Map Settings**: the legend of the vehicle's lines (Current Heading, Direction to WP, Target Heading, Ground Track, Turn Radius) with a box to hide each and their length; the vehicle's icon and tooltip, and how other vehicles are drawn; the map's rotation, distance to home on the cursor, track length with **Clear Track**, map type (the PLAN map's too: picked in either, both show it at once), map access and cache folder; the overlays (airports, no-fly zones, ADS-B, TFRs); Double-click to go there, Click on a waypoint to go there, the wind compass, the mission progress, the vehicle's position and its coordinates, and **Altitude above sea level** (every height shown, the HUD's too, from home's height once the vehicle has one; upstream's Alt AMSL); and Propagation, each part in its own box. As in the 3D map's, the changes apply when it closes (**Save** or its ×), and **Reset** puts back the defaults. Config > Planner opens it, and the 3D map's, with **2D Map Settings** and **3D Map Settings**
- Under the DATA map are tabs as under the HUD, **3D Map**, **Messages**, **Params** and **Live Data** at first: the open one shows in the pane between the tabs and the map, and a click on it closes it. Live Data and the 3D map can be under the HUD too
- **Live Data** is the MAVLink Inspector's and the Multi Plot's graph, a line per value chosen (**Choose Values…** at the start of its tools, **Multi Plot** at their right end), each line's minimum, maximum and mean in the legend, with Smooth, Best fit, Derivative, Points and Save Data As CSV
- Smooth dragging on the DATA map, and a follow that glides after the vehicle instead of jumping every few seconds
- The DATA map draws the vehicle's mission as soon as it changes (read, written, or another vehicle chosen)
- Animated zoom on the maps: the mouse wheel, zoom slider, zoom box and zoom buttons ease to the new level, about the centre of the view
- With several vehicles connected, the ones not selected are drawn at half opacity without their lines; the 2D map's settings (Other Vehicles) can show them solid or hide them
- Auto-pan on parameter button swap

---

# Offline Maps

Built for air-gapped use. Opened from the **Offline Maps** button next to Find Location on the PLAN tab.

## The Window
- Lists every map area that has been downloaded into the tile cache: name, map source, zoom range, tiles on disk against tiles expected (with coverage %), and size on disk. Counting runs in the background.
- Selecting an area shows a **preview composited from its own cached tiles** at the highest zoom that fits a 4×4 tile grid, cropped to the area. Tiles missing from disk appear hatched, so coverage gaps are visible at a glance. Below the preview: size in km, tile counts, a coverage bar, size on disk, date added and where the area came from.
- Modeless, so the map stays usable: pan, or hold ALT and drag to select an exact area, then click **Download…**.
- All actions on one row: Download…, Show on Map, Rename, Export…, Import…, Delete (optionally deleting the tiles too), Refresh, Open Folder.

## Downloads
- **Download…** fetches the current map view, or the ALT-selected area if there is one, through the existing zoom-range prompt and tile prefetcher, then records the area.
- Right-click → **Prefetch** downloads are recorded as areas as well, so the existing workflow shows up in the list.
- Areas are kept in `gmapcache\offlinemaps.json` next to the tiles.

## `.mappack` Files
- A `.mappack` is a zip holding `manifest.json` (the area entries) plus `tiles/{provider}/{zoom}/{y}/{x}.jpg`, the same layout the tile cache uses on disk. Importing copies tiles into the cache and keeps any already present. The file can also be unpacked by hand into `gmapcache\TileDBv3\en\` if the app is unavailable.
- Tiles are stored uncompressed (JPEGs don't shrink), so export is fast; overlapping areas share tiles within one pack.
- Packs without a manifest import too; their areas are derived from the tile extents.
- Entry paths are validated on import, so a crafted pack cannot write outside the cache folder. Tiles for a map source that isn't installed are copied with a warning.

---

# Reliability, Performance & Threading

- The main window opens sooner and appears whole, in place of the splash once it is built and painted rather than building in view: the startup's code is compiled ahead on other cores from the last launch's profile (multicore JIT), plugins load once the window is up, GDAL and the theme reader are set up in the background, the FLY screen's saved splits are in place before the window appears, and upstream's example plugins (compiled at every launch) aren't shipped
- `SuspendLayout`/`ResumeLayout` and async loading on heavy tabs (Tuning, Params, Dashboard) to eliminate UI stalls
- Faster, smoother docking/undocking of flight modes panel
- The DATA map only keeps the no-fly zones near the view, so zooming, panning and rotating stay fast with the worldwide zone files loaded; the map can rotate to follow the vehicle with them shown, which upstream doesn't allow
- Increased debouncing on 2D→3D map sync
- Robust video start/stop handling: stopped GStreamer and MJPEG video stays stopped, even when stopped while still connecting, and an unreachable MJPEG stream is retried once a second
- Resilient QuickView state under churn

---

# Reliability Fixes Over Upstream

Behavior that differs from upstream because the fork fixed it:

- An error while the app starts is shown and the app closes, where upstream opens a half-made window that fails again in Windows' own error box
- The top bar's **Autohide** (its right-click menu, or Config, Planner) slides the bar down over the screen as the pointer reaches the window's top edge and back up once the pointer is off it, staying down while a list or menu opened from it is open; upstream's stayed down after the pointer left it over most of its parts
- The parameters' loading bar under the top bar goes once they have loaded, or once the download stops moving, where upstream's could stay at nearly full for good
- A screen's button on the top bar (or its key, F2 to F4) does nothing while that screen shows, where upstream took the screen down and built it again
- The HUD shows at once on coming back to the FLY screen without a vehicle, where a paint it skipped for coming too soon after the last left it blank until a value changed
- **VTOL Tuning** (upstream's QP Extended Tuning) is listed under Config only for a plane that can hover (`Q_ENABLE`), where upstream lists it for every plane
- Tuning: a rover's Write Params writes its changes, which went to the vehicle as they were typed (RC9 and RC10 on a copter's too); the pitch and roll lock works from Copter 3.4 on and on quadplanes; Refresh reads planes and rovers; a plane's roll and pitch I max isn't shown a hundredth of what it is; and Copter Basic Tuning has its settings on current firmware
- A number field keeps its parameter's step each time its page opens, and goes back to the vehicle's value when the vehicle doesn't take one
- Camera Gimbal doesn't set an output to the camera trigger just by being opened (`CAM_TRIGG_TYPE` 2 or 3), and antenna tracker tuning sets the servo outputs' limits, not the radio channels'
- A downward range finder's distance keeps its centimeters; OSD doesn't lower telemetry streams that are faster than it needs
- Sik Radio keeps a value that isn't in its lists and saves settings with "/" in their names; RTK/GPS Inject's Survey Again forgets the saved position, saved positions load where a comma is the decimal point, and NTRIP doesn't overwrite the serial port's speed
- FFT and the spectrogram have the right frequencies and levels for short logs and newer logs with several IMUs, and a joystick's repeated servo waits in seconds, as ArduPilot takes it
- DroneCAN: a silent node shows as silent, the right-click menu acts on the node clicked, a failed connect doesn't leave Disconnect showing, letters typed for a parameter aren't taken as 0, and SLCAN starts from a TCP or UDP link too
- The Tools window's **Translation Editor** opens
- On Linux, websites (Web Tools, the log viewer, the Motor Setup guide) open in the browser, and on macOS the progress bars draw
- NMEA output's date is in UTC and its rates are read the same in any language; Moving Base opens a serial port again after a TCP server was used
- Survey: a held heading follows the lines and servo triggers are remembered; Simple Grid loads its settings; Geotag Photos adds the altitude base to heights above home
- The 3D map doesn't hit the intermittent `Destination array was not long enough` crash
- Connecting or loading params doesn't crash when the progress dialog closes before it finishes
- HUD text always draws the right characters; upstream's OpenGL HUD can show "FAILSAFE" as "FAI AFE" or an altitude as "SS"
- SITL starts with home at the ground height of the chosen point, so terrain readings match ([#28](https://github.com/Titan-Dynamics/TitanPlanner/issues/28))
- The Messages tab keeps updating on long flights, keeps your place when scrolled up, and has a right-click **Clear Messages** ([#23](https://github.com/Titan-Dynamics/TitanPlanner/issues/23))
- Battery 2's pins, readings and calibration work, and its amps per volt is written where current firmware has it
- Opening a Setup page writes nothing to the vehicle
- Motor Setup puts motors 9 to 12 on their own output functions (82 to 85) and finds motors on outputs 17 to 32
- The Actions tab's speed starts at the vehicle's cruise speed, and a command the vehicle refuses says so
- ADSB shows every setting of the receiver and of avoidance, and its flight ID and registration are sent
- Telemetry shows the latest reading: battery 1 and 2 voltages (as batteries 3 to 9), vertical speed, the HUD's target altitude and airspeed, and the SiK radio SNR, on the Dashboard, the HUD, the gauges and the Battery Monitor page; upstream blends each reading with the ones before
- The app's own logs are kept to 100 MB of each kind, where they grew without end, and the zips of downloaded elevation data and GStreamer go once they are unpacked
- Connecting reads the rally points and the fence in the background, so a slow link doesn't freeze the window
- Home, the mission, the fence and the rally points can be read at the same time without one taking another's answer: connecting to an armed vehicle doesn't put home at its first rally point
- Mission transfers with ArduPilot always use the `_INT` messages (`MISSION_REQUEST_INT`, `MISSION_ITEM_INT`), so connecting to an armed vehicle doesn't draw its "got MISSION_REQUEST; use MISSION_REQUEST_INT!" warning
- Distance traveled is counted as the aircraft's OSD counts it: the ground speed over time while armed, every 100 ms, ignoring speeds under 0.18 m/s
- The EKF status window keeps working on long sessions instead of failing with a GDI+ error ([#31](https://github.com/Titan-Dynamics/TitanPlanner/issues/31))
- Map markers made while the map is drawing don't fail with GDI+'s `Object is currently in use elsewhere`
- A WebSocket connection to an address that isn't one fails as any connection does, and one that drops while its host is down doesn't end the app
- A plugin built for an older Mission Planner that fails on a key press is logged and dropped, where upstream shows an error on every key
- The app starts without the log thumbnail handler's DLL, and where Windows won't let it make its simulator folder (Controlled Folder Access)
- Copter tuning shows no error for a value clicked while the firmware's version isn't known (a log playing back), and versions with a letter (4.5.7a) are read
- The Parameters page's Non-default filter takes parameters without a default, and the table doesn't go blank when the row it was on is hidden by the search
- Unplugging one vehicle's USB link closes that link only, not the vehicle chosen
- The DATA map's camera footprint, and the gimbal video's point under the mouse and click to aim, wait until the camera reports where it looks (`CAMERA_FOV_STATUS`), where upstream puts them at latitude 0, longitude 0; a click on the video's center lines turns the gimbal too
- SSH (terminal, SCP/SFTP log download, Solo tools) uses SSH.NET 2026, with current key exchanges and ciphers and the `ScpClient` security fixes (upstream PR [#3729](https://github.com/ArduPilot/MissionPlanner/pull/3729))
- **TFRs** in the 2D Map Settings shows the US temporary flight restrictions on the DATA map, from the FAA: red while in effect (daily hours too), orange while scheduled. They refresh every 15 minutes, stay for a day without internet, and the settings say how old they are (upstream PR [#3957](https://github.com/ArduPilot/MissionPlanner/pull/3957), with the FAA in place of its feed)
- The Log Index lists each log once however often its folder is scanned, a damaged log as one that can't be read, and distances in meters whatever the planner's unit (upstream PR [#3945](https://github.com/ArduPilot/MissionPlanner/pull/3945), with fixes)
- The mission on the maps is drawn as ArduPilot flies it: every plane loiter's circle (at `WP_LOITER_RAD` where it has no radius of its own), a copter's circles, the return home, takeoffs from where the vehicle last landed, jumps that lead to other jumps, and tight splines and arcs on their real curve (upstream PR [#3668](https://github.com/ArduPilot/MissionPlanner/pull/3668), with fixes)
- The DATA map's mission progress counts each leg from the waypoint before it, in the mission's order
- The PLAN tab's distances and gradients, and the 3D map's mission line, leave out ROIs, which aren't flown to
- The mission style editor asks before dropping unsaved changes and keeps a style saved in any folder
- The map pictures beside logs are square around the flight, with the track where it was flown, and leave out the positions from before the GPS fix, which stretched some across an ocean (those are made again)
- On Plane, the guided target's altitude on the map follows a **Set Alt** from the Actions tab
- ADS-B from adsb.lol works (it requires a User-Agent) and stays within its rate limit
- Elevation (SRTM) lookups are thread-safe and never block the UI behind a slow load
- The Full Parameter List opens without crashing, and Flight Modes populates its `RCx_OPTION` lists on load
- Starting a camera that another program holds open fails gracefully instead of crashing
- Dashboard items repaint after context-menu edits, the panel never outgrows its tab, and the default layout has no duplicate "distance to home"
- The 3D map's nav-bearing line points at the actual waypoint, and the PLAN and DATA maps stay in sync
- Survey (Grid) camera footprints follow the PLAN altitude mode: in Terrain they keep their size over rising ground, in Absolute they are taken from the altitude above sea level, and none is drawn where the camera would be at or under the ground; upstream always takes the altitude as relative to home
- Aborting a script when none is running is a no-op rather than a crash
- With Bluetooth on, the scan for Bluetooth telemetry radios doesn't crash the app as it finishes
- Servo Output's function dropdown shows the real value for REAL32-stored integer params such as `SERVOn_FUNCTION`; upstream truncates and can show the option below (Gripper for LandingGear)
- Firmware flashing and the installer/release zip work on current .NET builds
- Builds cleanly in Visual Studio 2022 and with `dotnet build` / `dotnet test`

---

# Auto-Update Pipeline

## CI Workflow
GitHub Actions builds Release and Debug, packages an MSI (`TitanPlanner-Installer.msi`) and zip, computes `checksums.txt` and `version.txt`, and publishes:
- A **`development-build`** prerelease on every push to `development`
- A **`TitanPlanner-<version>`** stable release on every push to `master`
- Each build says which it is in `channel.txt`, so the window's title marks a development build **(dev build)** without asking GitHub
- Each release's notes list every commit since the last `TitanPlanner-*` release (for the development build, everything it has that the newest release doesn't, so they read as the next release's would), with the fork's commits first and the commits brought in from upstream in a collapsed section. The same notes are published as the release's `ChangeLog.txt`. `.github/scripts/release-notes.sh <development|master>` previews them locally
- Upstream's Linux and macOS workflows build here too, but their `linux-latest` / `osxlatest` prereleases are only published from the ArduPilot repository, so this fork's Releases page stays limited to the two channels above

## In-App Updater
Reads `version.txt` from the channel URL (stable or Dev) and compares as `System.Version`. When a newer build exists it streams only the files that differ straight out of the release zip (`TitanPlanner.zip`) with HTTP range requests, files lying next to each other in the zip in one request, checks each file's MD5 against `checksums.txt`, then hands off to `Updater.exe` for the in-place swap, which waits for the planner to exit first. The swap runs as the signed-in user with no admin prompt (the installer opens the install folder to everyone), and asks for admin only where the folder refuses it; the planner it restarts runs as the user. Both channels use the same path. The download is shown as the SITL one is: the file coming, a bar that moves with every byte, and the files, megabytes, speed and time left, with Escape or the X to cancel. A development build checks the development channel on every launch, so a new dev build is offered as soon as it's published; a release offers a newer release once a day. Turning on Dev updates checks for a development build right away. The Updates box in Planner settings shows the running build, its date and how many releases behind the latest it is, and whether a newer development build is out. A new version is offered in a notice in the middle of the main window rather than a dialog, so a launch's parameter download and the rest carry on under it: it names the version, says what updating does, lists the five latest changes from the release's notes with a link to the rest, and has Update now and Not now. The splash screen and title bar show the single build-stamped version (e.g. `1.3.9615.29424`) that the updater compares against.

---

# Installation & Data Folders

## Its Own Product
The MSI installs **TitanPlanner** as a product of its own: `Program Files\TitanPlanner`, a TitanPlanner Start-menu folder and uninstall entry, and its own Windows upgrade code. Log file associations use `TitanPlanner.*` ProgIds, and the window title reads "TitanPlanner".

Older TitanPlanner installers used the identity of stock ArduPilot Mission Planner. The TitanPlanner MSI removes such an install only when it is TitanPlanner, recognised by `TitanDynamics.mpsystheme` in `Program Files (x86)\Mission Planner`, so upgrading from an older TitanPlanner needs no manual uninstall while a stock Mission Planner install is left alone. An older TitanPlanner installed to a custom folder is not detected and stays installed alongside. Nothing removes TitanPlanner except its own uninstaller: stock Mission Planner's installer and the NextVision edition install alongside it.

## Its Own Data Folders
Settings, logs, map tiles, offline maps, elevation data and caches live in `ProgramData\TitanPlanner` and `Documents\TitanPlanner` instead of the `Mission Planner` folders shared with stock Mission Planner. On first launch TitanPlanner copies everything over from the `Mission Planner` folders: settings and configuration profiles before startup continues, and the rest (which can be gigabytes of map tiles) on a low-priority background thread that resumes on the next launch if interrupted. Nothing is moved or deleted, files already in the new folders are never overwritten, and if the disk lacks space for the copy it says so and retries on a later launch.

---

# Misc UX

- NMEA, Cursor on Target and microdrones outputs, MAVLink Mirror, Follow Me, Moving Base, Support Proxy, Connect Another Vehicle and Video Stream open as small windows that say how they are going, on the port and speed picked last; Follow Me has its height in the window
- The FLY screen's **PreFlight** tab is a table of the checks, each with what it reads in its own colors and a tick, ticked by its condition or by hand, under how many are done, **Clear Ticks** and **Edit**
- The Warning Manager and the preflight checklist editor are a table each, with readings by name, conditions in words and checks that can be reordered, saved as the window closes; MAVLink Signing adds keys in the window with the passphrase's strength shown and asks before deleting one
- EKF Status shows its variances as bars with their limits, its estimates as status lights (red where one a vehicle needs is missing) and a red line while it is not initialized, in constant position mode or has a GPS glitch; Vibration shows bars with their limits and readings in large type; Link Stats keeps Mission Planner's Download and Upload layout in the app's cards, the readings in bold and Download's in the theme's accent, as its line is, over the graph, all of it updated five times a second; Mission Command List, Compare Parameters and Plugins use the app's tables
- FFT, Spectrogram and FFT Setup: a bar of tools over graphs in the theme's colors, logs read in the background and drawn again at once as a setting changes, a graph per gyro and accelerometer or per axis, and FFT Setup as cards that can turn off the logging that crowds out batches
- **Reboot Vehicle** button in the Actions tab; global **`Ctrl+R`** shortcut to reboot autopilot
- "Don't show again" option on the param-missing dialog, info dialogs, the failsafe-mode-change warning, and the ground-station-log dialog
- Param write toast notifications
- The mouse wheel scrolls the page past a dropdown or a parameter's spin box instead of changing it; an open dropdown's list still scrolls
- **Actions** tab as cards: the mission, speed and altitude, and the rest (arming and the modes are on the main bar), over tables of the servos, relays and aux functions in place of upstream's Servo/Relay and Aux Function tabs, in as many columns as fit. Where each servo, relay and aux function is is lit; relays, the gimbal, the loiter radius and Abort Landing show for vehicles that have them; a right-click renames a servo, a relay or its Low, Mid and High; the altitude and loiter radius step by 10, and the loiter radius is the vehicle's, read again each time the tab shows (80 m without one); the speed starts at the cruise speed, a plane's within its airspeed limits, and a speed the vehicle doesn't take says why (only in Auto and Guided, and within those limits)
- Revamped Telemetry Log tab
- Logs tab combining Dataflash + Telemetry views
- The loading window (scanning and opening logs, graphing) looks like the parameter and update downloads', with how far it has got and the time left where that is known. Its X or Escape closes it for good, and stops a Log Index scan with the logs read so far listed
- **Copy** button on the error dialog: puts the error and the build version on the clipboard for pasting into a report
- Custom upgrade-path logic so existing original Mission Planner users transition cleanly to the Titan Dynamics edition (theme, default tab visibility, settings migration)
- No console window behind the main exe
- The top menu highlights the screen being shown, including after SITL starts and on connect
- Anonymous usage statistics (screens opened, firmware uploads and whether they worked, load and flashing times, errors with where in the app they happened and the kind of vehicle and link connected) go to Titan Dynamics through PostHog, in place of upstream's Google Analytics; **Opt out of anonymous statistics** in the Planner settings stops them. Each says which build sent it (release, development or a local build) and whether a simulator was connected
- The statistics also include how the app starts (a new install, settings brought over from Mission Planner, whether the last run closed or crashed) with the HUD style, theme, units, language and tab layout it starts with; updates, from download to install; log downloads and parameter writes, with how they ended; the tabs opened and features used (motor test and reversal, surveys, autoland, the map's fly-to and go-to-waypoint, the guide and log viewer windows), once a run each
- The statistics include each vehicle's flights, drives and dives, from arming to disarming: the kind of vehicle, firmware, board and frame, the battery, GPS and link as it armed, and the time in the air or under way, distance, height, speeds, battery used, modes flown and any failsafes. They contain no location
- A summary after each flight, drive or dive of over a minute and 100 m: the time armed and in the air, distance, farthest from home, height, speeds, battery used and voltage, efficiency, modes flown and alerts, in the display's units. **Show a flight summary on disarm** in the Planner settings (on by default) turns it off, as does its own Show me again

---

# Upstream Base

The fork tracks `upstream/master` and currently includes upstream as of 2026-12-14. Where the two conflict, the fork keeps its own UI (HUD layout, Actions tab, Motor Setup, Battery Monitor, Radio Calibration, themed tabs) and takes upstream's fixes. Upstream capabilities in this build that users may notice:

- 32-bit MAVLink system IDs everywhere (GCS id, vehicle lists, map markers)
- Plugins can add actions to the Actions tab dropdown and draw on the HUD (`OnCustomPaint`)
- MAVFtp: recursive folder delete, file modification dates, and a Dokan driver check before mounting
- A hardened built-in HTTP server: connection limits, no path traversal, guided-mode endpoint limited to localhost; `[link;...]` markup only opens http(s) targets
- NTRIP GGA sent from the live vehicle position
- Packaged Linux builds (`Linux/build.sh`, `run.sh`) and a touch-friendly main menu on Linux
- The WPOverlay2 mission pipeline, `MissionSegmentizer` arcs, and `ThemeManager` theming of ListBox/PropertyGrid
- Correct behaviour on Turkish-locale systems for `.BIN` log detection, KMZ export and mode changes by name; MSI requires .NET Framework 4.7.2
- Link quality counts reordered MAVLink packets (UDP over LTE, Starlink, VPNs) as received, so the HUD shows the real loss
- The RF Map outline (Ctrl+W) shows the real line-of-sight range at the aircraft's current height
- Mission, fence and rally uploads don't send the vehicle an extra MISSION_ACK
- Ctrl-click and Ctrl-drag on the PLAN map, which select waypoints, don't give an error on the Fence and Rally tabs
- Writing a fence or rally points leaves the vehicle's waypoint and loiter radius alone; only writing a mission sets them
- A WinForms firmware picker with filters for platform, vehicle type, release and version
- MAVLink mirrors (MAVLink Output) can be added and stopped safely while connected, and a TCP listener accepts a new client without crashing
- Saved POIs load once, without duplicates, and are never overwritten by a failed read
- tlog playback selects the vehicle rather than the recording GCS; the PLAN home box shows altitude in display units
- COM port lists survive misbehaving Bluetooth drivers; signed driver for Pixhawk 6C
- SkiaSharp 3 on the desktop and faster drawing on Linux/Mono; Altitude Angel is removed
- PLAN: a tick column and, with any ticked, **Verify WP Height** to set the ticked waypoints' altitudes from the terrain, and a **Fence Circle Around Home** map menu item
- Long status messages sent in chunks show as one message
- MAVLink cameras: custom camera settings from the gimbal video window, and their photos marked on the map
- EKF status and position accuracy from `ESTIMATOR_STATUS` (PX4)
- CoT output keeps sending after its window closes and marks its tracks stale on exit
- Battery capacity and calibration boxes take '.' or ',' as the decimal separator; Copter 4.7 tuning names and IMAX scaling
- Signing keys survive network changes; OpenDroneID never sends the operator ID's private key; vehicle text can't add links to message boxes
- Pinch to zoom the map on touch screens; GDAL 3.12, IronPython 3.4.2, and plugins compiled with Roslyn only
