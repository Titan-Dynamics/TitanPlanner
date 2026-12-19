using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using log4net;
using MissionPlanner.ArduPilot;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// The vehicles' flights (or drives, or dives) as CurrentState records them (<see cref="FlightRecord"/>). In the
    /// usage statistics: vehicle_armed as one arms, with what the vehicle is and its state, and vehicle_disarmed as its
    /// flight ends, with the same and how it went. And for the user, a summary after a flight of a minute and 100 m,
    /// unless turned off (<see cref="ShowSummary"/>). A log playing is left out, and a vehicle heard on two links counts
    /// once. Nothing sent says where a vehicle is: distances and heights are from home.
    /// </summary>
    public static class FlightTracking
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>The summary's Show me again (Common.MessageShowAgain), which the Planner settings show too.</summary>
        public const string SummaryTag = "FlightSummary";
        public const string SummarySetting = "SHOWAGAIN_" + SummaryTag;

        // the summary shown after a flight at least this long (armed) and this far
        static readonly TimeSpan SummaryMinTime = TimeSpan.FromMinutes(1);
        const double SummaryMinDistance = 100;

        // a vehicle heard on two links starts and ends its flight on each: within this, it's the same flight
        static readonly TimeSpan SameFlight = TimeSpan.FromSeconds(10);

        static readonly object sync = new object();
        static bool running;
        static readonly Dictionary<ulong, (CurrentState cs, DateTime time)> started =
            new Dictionary<ulong, (CurrentState cs, DateTime time)>();
        static readonly Dictionary<ulong, (CurrentState cs, DateTime time)> ended =
            new Dictionary<ulong, (CurrentState cs, DateTime time)>();

        public static bool ShowSummary
        {
            get => Settings.Instance.GetBoolean(SummarySetting, true);
            set => Settings.Instance[SummarySetting] = value.ToString();
        }

        public static void Start()
        {
            lock (sync)
            {
                if (running)
                    return;

                running = true;
                CurrentState.FlightStarted += OnFlightStarted;
                CurrentState.FlightEnded += OnFlightEnded;
            }
        }

        /// <summary>
        /// At exit, before the links close: the flights going on end, as app_closed.
        /// </summary>
        public static void Stop()
        {
            foreach (var port in Ports())
                EndFlights(port, "app_closed");

            lock (sync)
            {
                running = false;
                CurrentState.FlightStarted -= OnFlightStarted;
                CurrentState.FlightEnded -= OnFlightEnded;
            }
        }

        /// <summary>
        /// The flights going on of a link's vehicles end, as it is closed.
        /// </summary>
        public static void EndFlights(MAVLinkInterface port, string reason)
        {
            try
            {
                foreach (var mav in port.MAVlist)
                    mav.cs.EndFlight(reason);
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }
        }

        static void OnFlightStarted(CurrentState cs, FlightRecord flight)
        {
            try
            {
                // armed when first heard: its arming wasn't seen
                if (flight.ArmedBeforeConnect || !IsLive(cs) || !First(started, cs))
                    return;

                var properties = Describe(cs, flight.Vehicle);
                foreach (var property in flight.ArmedProperties())
                    properties[property.Key] = property.Value;
                properties["flight_id"] = flight.Id;

                Tracking.AddEvent("vehicle_armed", properties);
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }
        }

        static void OnFlightEnded(CurrentState cs, FlightRecord flight, string reason)
        {
            try
            {
                if (!IsLive(cs) || !First(ended, cs))
                    return;

                var summary = flight.Summary(reason);

                var properties = Describe(cs, flight.Vehicle);
                foreach (var property in summary)
                    properties[property.Key] = property.Value;
                properties["flight_id"] = flight.Id;

                Tracking.AddEvent("vehicle_disarmed", properties);

                if (reason == "disarmed" && running && ShowSummary && WorthShowing(summary))
                    ShowSummaryDialog(cs, flight, summary);
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }
        }

        static bool WorthShowing(Dictionary<string, object> summary)
        {
            object armed, distance;
            return summary.TryGetValue("armed_time_s", out armed) &&
                   Convert.ToDouble(armed) >= SummaryMinTime.TotalSeconds &&
                   summary.TryGetValue("distance_m", out distance) &&
                   Convert.ToDouble(distance) >= SummaryMinDistance;
        }

        /// <summary>
        /// The summary in the display's units, in a dialog with Show me again, on the window's thread.
        /// </summary>
        static void ShowSummaryDialog(CurrentState cs, FlightRecord flight, Dictionary<string, object> summary)
        {
            var units = new FlightInfo.DisplayUnits
            {
                Distance = CurrentState.multiplierdist,
                Altitude = CurrentState.multiplieralt,
                Speed = CurrentState.multiplierspeed,
                DistanceName = CurrentState.DistanceUnit,
                AltitudeName = CurrentState.AltUnit,
                SpeedName = CurrentState.SpeedUnit
            };
            var text = FlightInfo.SummaryText(summary, flight.Vehicle, units);

            var title = FlightInfo.SummaryTitle(flight.Vehicle);
            if (Vehicles().Count > 1 && cs.parent != null)
                title += " (Vehicle " + cs.parent.sysid + ")";

            var main = MainV2.instance;
            if (main == null || main.IsDisposed)
                return;

            main.BeginInvoke((Action) (() =>
            {
                try
                {
                    MissionPlanner.Common.MessageShowAgain(title, text, false, SummaryTag);
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            }));
        }

        /// <summary>
        /// A vehicle on a link, not a log playing.
        /// </summary>
        static bool IsLive(CurrentState cs)
        {
            var port = cs.parent?.parent;
            return port != null && !port.logreadmode && port.logplaybackfile == null;
        }

        /// <summary>
        /// Whether a vehicle's flight starting or ending is its own, not its copy from another link.
        /// </summary>
        static bool First(Dictionary<ulong, (CurrentState cs, DateTime time)> seen, CurrentState cs)
        {
            var key = Key(cs.parent);
            var now = DateTime.UtcNow;

            lock (sync)
            {
                (CurrentState cs, DateTime time) last;
                if (seen.TryGetValue(key, out last) && !ReferenceEquals(last.cs, cs) && now - last.time < SameFlight)
                    return false;

                seen[key] = (cs, now);
                return true;
            }
        }

        static ulong Key(MAVState mav)
        {
            return ((ulong) mav.sysid << 8) | mav.compid;
        }

        static IEnumerable<MAVLinkInterface> Ports()
        {
            try
            {
                return MainV2.Comports.ToArray().Concat(new[] {MainV2.comPort}).Where(port => port != null)
                    .Distinct().ToArray();
            }
            catch (Exception ex)
            {
                log.Debug(ex);
                return new MAVLinkInterface[0];
            }
        }

        /// <summary>
        /// The vehicles on the open links, each once.
        /// </summary>
        static HashSet<ulong> Vehicles()
        {
            var keys = new HashSet<ulong>();
            foreach (var port in Ports())
            {
                try
                {
                    if (port.BaseStream == null || !port.BaseStream.IsOpen)
                        continue;

                    foreach (var mav in port.MAVlist)
                        if (FlightInfo.Classify(mav.aptype) != VehicleKind.None)
                            keys.Add(Key(mav));
                }
                catch (Exception ex)
                {
                    log.Debug(ex);
                }
            }

            return keys;
        }

        /// <summary>
        /// What the vehicle is, how it is connected, and what it carries.
        /// </summary>
        static Dictionary<string, object> Describe(CurrentState cs, VehicleKind vehicle)
        {
            var mav = cs.parent;
            var port = mav.parent;

            var properties = new Dictionary<string, object>
            {
                {"vehicle_class", vehicle.ToString()},
                {"vehicle_type", FlightInfo.Words(mav.aptype)},
                {"autopilot", FlightInfo.AutopilotName(mav.apname)},
                {"firmware", FlightInfo.FirmwareName(mav.apname, vehicle)},
                {"sitl", IsSimulator(mav)},
                {"vehicles_connected", Math.Max(1, Vehicles().Count)}
            };

            Put(properties, "firmware_version", FlightInfo.FirmwareVersion(cs.version, mav.VersionString));
            Put(properties, "firmware_release", FlightInfo.FirmwareRelease(cs.version));
            Put(properties, "board", FlightInfo.BoardName(mav.SerialString));
            Put(properties, "frame", FlightInfo.FrameName(mav.FrameString));
            Put(properties, "vehicle_id", FlightInfo.VehicleId(cs.uid, cs.uid2));
            Put(properties, "link_type", FlightInfo.LinkTypeName(port.BaseStream?.GetType().Name));

            try
            {
                var selected = ReferenceEquals(MainV2.comPort, port) && ReferenceEquals(port.MAV, mav);
                properties["joystick"] = selected && MainV2.joystick != null && MainV2.joystick.enabled;
            }
            catch
            {
            }

            var capacity = Param(mav, "BATT_CAPACITY");
            if (capacity > 0)
                properties["battery_capacity_mah"] = (long) Math.Round(capacity.Value);

            var fence = Param(mav, "FENCE_ENABLE");
            if (fence.HasValue)
                properties["fence_enabled"] = fence.Value > 0;

            try
            {
                // the mission's items after home
                var items = mav.wps.Count - (mav.wps.ContainsKey(0) ? 1 : 0);
                if (items > 0)
                    properties["mission_items"] = items;
                if (mav.rallypoints.Count > 0)
                    properties["rally_points"] = mav.rallypoints.Count;
            }
            catch
            {
            }

            var sensors = cs.sensors_present;
            if (sensors != null && sensors.seen)
            {
                properties["has_gps"] = sensors.gps;
                properties["has_compass"] = sensors.compass;
                properties["has_airspeed"] = sensors.differential_pressure;
                properties["has_rangefinder"] = sensors.LASER_POSITION;
                properties["has_optical_flow"] = sensors.optical_flow;
                properties["has_visual_odometry"] = sensors.VISION_POSITION;
                properties["has_proximity"] = sensors.proximity;
            }

            return properties;
        }

        /// <summary>Whether a vehicle is a simulator's (SITL), by the parameters only a simulator has.</summary>
        public static bool IsSimulator(MAVState mav)
        {
            return mav != null && (Param(mav, "SIM_RATE_HZ").HasValue || Param(mav, "SIM_SPEEDUP").HasValue);
        }

        static double? Param(MAVState mav, string name)
        {
            try
            {
                if (mav.param.ContainsKey(name))
                    return mav.param[name].Value;
            }
            catch
            {
            }

            return null;
        }

        static void Put(Dictionary<string, object> properties, string name, string value)
        {
            if (!string.IsNullOrEmpty(value))
                properties[name] = value;
        }
    }
}
