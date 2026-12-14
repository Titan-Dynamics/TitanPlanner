using System;
using System.Collections.Generic;

namespace MissionPlanner.ArduPilot
{
    /// <summary>
    /// A vehicle's state at one moment of a flight, in SI units whatever the display's. The position is only for the
    /// distance from where the flight started: <see cref="FlightRecord"/> keeps it and never reports it.
    /// </summary>
    public struct FlightSample
    {
        /// <summary>UTC.</summary>
        public DateTime Time;

        /// <summary>A packet came from the vehicle lately; without one the rest is stale and not read.</summary>
        public bool LinkOk;

        public string Mode;

        /// <summary>Above home, m (a sub's is below 0).</summary>
        public double Altitude;

        /// <summary>m/s.</summary>
        public double GroundSpeed, AirSpeed, ClimbRate;

        public bool HasPosition;
        public double Lat, Lng;

        /// <summary>Degrees.</summary>
        public double Roll, Pitch;

        /// <summary>
        /// CurrentState's counts: the seconds in the air (or under way) since it saw the vehicle arm, and the meters
        /// traveled while armed since the link connected. Both start again at 0 with a new connection.
        /// </summary>
        public double TimeInAir, Distance;

        /// <summary>V, A, percent (0 for unknown).</summary>
        public double Voltage, Current;

        /// <summary>The autopilot's counts since it started: mAh and Wh used (0 or less for unknown).</summary>
        public double UsedMah, UsedWh;

        public int Remaining;

        /// <summary>The battery's cells and the lowest one's V, where the battery monitor reports them.</summary>
        public int Cells;

        public double MinCell;

        public int GpsFix, Satellites;
        public double Hdop;

        /// <summary>The EKF's largest variance, the largest vibration (m/s/s), the accelerometers' clipping count.</summary>
        public double Ekf, Vibration;

        public long Clipping;

        /// <summary>Percent of packets received.</summary>
        public int LinkQuality;

        /// <summary>The vehicle reports itself in a critical state.</summary>
        public bool Failsafe;
    }

    /// <summary>
    /// One flight (or drive, or dive) from arming to disarming, from the vehicle's state sampled through it and the
    /// status texts it sent: its properties at arming, and the summary at its end, for the usage statistics. Neither
    /// has a location; distances and heights are from home. The time in the air, the distance and the battery used
    /// are what CurrentState's and the autopilot's counts went up by; the sampling finds the extremes. CurrentState
    /// keeps the one going on (<see cref="CurrentState.GetFlight"/>) and feeds it from more than one thread.
    /// </summary>
    public class FlightRecord
    {
        readonly object sync = new object();

        // the cost per km over at least this far
        const double MinDistanceForRate = 100;

        // a position this far from the start is a glitch
        const double MaxHomeDistance = 500000;

        readonly VehicleKind vehicle;
        readonly FlightSample first;

        FlightSample last;
        bool lastOk;
        DateTime lastSeen;

        // CurrentState's counts: what they went up by, and their last reading
        double timeInAir, lastTimeInAir;
        double distance, lastDistance;

        bool hasOrigin;
        double originLat, originLng;
        double maxHomeDistance;

        double maxAltitude = double.MinValue, minAltitude = double.MaxValue;
        double maxGroundSpeed, maxAirSpeed, maxClimb, maxDescent, maxTilt;

        double startVoltage, endVoltage, minVoltage = double.MaxValue;
        int startRemaining, endRemaining;
        double startUsedMah = -1, endUsedMah = -1;
        double startUsedWh = -1, endUsedWh = -1;
        double maxCurrent, maxPower;
        int cells;
        double minCell = double.MaxValue;

        bool gpsSeen, hadFix, fixLost;
        int minSatellites = int.MaxValue, worstFix = int.MaxValue;
        double maxHdop;

        double maxEkf, maxVibration;
        long startClipping = -1, endClipping = -1;

        int minLinkQuality = int.MaxValue;
        int linkLostCount;
        double linkLostSeconds;

        readonly List<string> modes = new List<string>();
        string mode;
        int modeChanges;

        bool failsafe, missionComplete;
        readonly List<string> alerts = new List<string>();
        int errorMessages;

        public FlightRecord(VehicleKind vehicle, FlightSample first, bool armedBeforeConnect)
        {
            this.vehicle = vehicle;
            this.first = first;
            ArmedBeforeConnect = armedBeforeConnect;
            Start = first.Time;
            last = first;
            lastOk = false;
            lastSeen = first.Time;
            lastTimeInAir = first.TimeInAir;
            lastDistance = first.Distance;
            AddSample(first);
        }

        /// <summary>Links the flight's events.</summary>
        public string Id { get; } = Guid.NewGuid().ToString();

        public VehicleKind Vehicle => vehicle;

        /// <summary>The vehicle was armed when the link first heard it, so its arming wasn't seen.</summary>
        public bool ArmedBeforeConnect { get; }

        public DateTime Start { get; }

        /// <summary>The last sample with the link up.</summary>
        public DateTime LastSeen
        {
            get
            {
                lock (sync)
                    return lastSeen;
            }
        }

        public void Add(FlightSample sample)
        {
            lock (sync)
                AddSample(sample);
        }

        void AddSample(FlightSample sample)
        {
            var dt = (sample.Time - last.Time).TotalSeconds;
            if (dt < 0)
                dt = 0;

            if (!sample.LinkOk)
            {
                if (lastOk)
                    linkLostCount++;
                linkLostSeconds += dt;
                lastOk = false;
                last = sample;
                return;
            }

            lastOk = true;
            last = sample;
            lastSeen = sample.Time;

            timeInAir += Increase(lastTimeInAir, sample.TimeInAir);
            lastTimeInAir = sample.TimeInAir;
            distance += Increase(lastDistance, sample.Distance);
            lastDistance = sample.Distance;

            if (sample.HasPosition && !(sample.Lat == 0 && sample.Lng == 0))
            {
                if (!hasOrigin)
                {
                    hasOrigin = true;
                    originLat = sample.Lat;
                    originLng = sample.Lng;
                }
                else
                {
                    var away = Distance(originLat, originLng, sample.Lat, sample.Lng);
                    if (away < MaxHomeDistance)
                        maxHomeDistance = Math.Max(maxHomeDistance, away);
                }
            }

            maxAltitude = Math.Max(maxAltitude, sample.Altitude);
            minAltitude = Math.Min(minAltitude, sample.Altitude);
            maxGroundSpeed = Math.Max(maxGroundSpeed, sample.GroundSpeed);
            maxAirSpeed = Math.Max(maxAirSpeed, sample.AirSpeed);
            maxClimb = Math.Max(maxClimb, sample.ClimbRate);
            maxDescent = Math.Max(maxDescent, -sample.ClimbRate);
            maxTilt = Math.Max(maxTilt, Math.Max(Math.Abs(sample.Roll), Math.Abs(sample.Pitch)));

            if (sample.Voltage > 0)
            {
                if (startVoltage <= 0)
                    startVoltage = sample.Voltage;
                endVoltage = sample.Voltage;
                minVoltage = Math.Min(minVoltage, sample.Voltage);
            }

            if (sample.Remaining > 0)
            {
                if (startRemaining <= 0)
                    startRemaining = sample.Remaining;
                endRemaining = sample.Remaining;
            }

            // a new connection reads 0 until the battery's next report
            if (sample.UsedMah > 0)
            {
                if (startUsedMah < 0)
                    startUsedMah = sample.UsedMah;
                endUsedMah = sample.UsedMah;
            }

            if (sample.UsedWh > 0)
            {
                if (startUsedWh < 0)
                    startUsedWh = sample.UsedWh;
                endUsedWh = sample.UsedWh;
            }

            if (sample.Current > 0)
            {
                maxCurrent = Math.Max(maxCurrent, sample.Current);
                if (sample.Voltage > 0)
                    maxPower = Math.Max(maxPower, sample.Voltage * sample.Current);
            }

            if (sample.Cells >= 2 && sample.MinCell > 0)
            {
                cells = sample.Cells;
                minCell = Math.Min(minCell, sample.MinCell);
            }

            if (sample.GpsFix >= 1)
            {
                gpsSeen = true;
                minSatellites = Math.Min(minSatellites, sample.Satellites);
                worstFix = Math.Min(worstFix, sample.GpsFix);
                if (sample.GpsFix >= 3)
                {
                    hadFix = true;
                    if (sample.Hdop > 0 && sample.Hdop < 50)
                        maxHdop = Math.Max(maxHdop, sample.Hdop);
                }
                else if (hadFix)
                {
                    fixLost = true;
                }
            }

            maxEkf = Math.Max(maxEkf, sample.Ekf);
            maxVibration = Math.Max(maxVibration, sample.Vibration);
            if (startClipping < 0)
                startClipping = sample.Clipping;
            endClipping = sample.Clipping;

            if (sample.LinkQuality > 0)
                minLinkQuality = Math.Min(minLinkQuality, sample.LinkQuality);

            if (!string.IsNullOrEmpty(sample.Mode) && sample.Mode != "Unknown")
            {
                if (mode != null && sample.Mode != mode)
                    modeChanges++;
                mode = sample.Mode;
                if (!modes.Contains(mode))
                    modes.Add(mode);
            }

            failsafe |= sample.Failsafe;
        }

        /// <summary>A status text the vehicle sent during the flight.</summary>
        public void AddMessage(byte severity, string text)
        {
            lock (sync)
                AddText(severity, text);
        }

        void AddText(byte severity, string text)
        {
            if (severity <= (byte) MAVLink.MAV_SEVERITY.ERROR)
                errorMessages++;

            var alert = FlightInfo.Alert(text);
            if (alert != null && !alerts.Contains(alert))
                alerts.Add(alert);

            missionComplete |= FlightInfo.IsMissionComplete(text);
        }

        /// <summary>
        /// What a count went up by since its last reading; one that fell has started again from 0, with a new
        /// connection, and went up by all of it.
        /// </summary>
        static double Increase(double previous, double current)
        {
            return current >= previous ? current - previous : Math.Max(0, current);
        }

        /// <summary>
        /// The vehicle's state as it armed: its mode, battery, GPS, EKF, vibration and link.
        /// </summary>
        public Dictionary<string, object> ArmedProperties()
        {
            lock (sync)
                return BuildArmedProperties();
        }

        Dictionary<string, object> BuildArmedProperties()
        {
            var properties = new Dictionary<string, object>();

            if (!string.IsNullOrEmpty(first.Mode))
                properties["flight_mode"] = first.Mode;

            if (first.Voltage > 0)
                Put(properties, "battery_voltage_v", first.Voltage, 2);
            if (first.Remaining > 0)
                properties["battery_remaining_pct"] = first.Remaining;
            if (first.Cells >= 2 && first.MinCell > 0)
            {
                properties["battery_cells"] = first.Cells;
                Put(properties, "battery_min_cell_v", first.MinCell, 3);
            }

            var fix = FlightInfo.GpsFixName(first.GpsFix);
            if (fix != null)
                properties["gps_fix"] = fix;
            if (first.GpsFix >= 1)
                properties["gps_satellites"] = first.Satellites;
            if (first.GpsFix >= 3 && first.Hdop > 0 && first.Hdop < 50)
                Put(properties, "gps_hdop", first.Hdop, 2);

            Put(properties, "ekf_variance", first.Ekf, 3);
            Put(properties, "vibration_ms2", first.Vibration, 1);
            if (first.LinkQuality > 0)
                properties["link_quality_pct"] = first.LinkQuality;

            return properties;
        }

        /// <summary>
        /// How the flight went, at its end: why it ended (disarmed, the link lost or closed, the app closed), its
        /// times, distances, heights and speeds, the battery's use, GPS, EKF, vibration and link at their worst, the
        /// modes flown and the alerts.
        /// </summary>
        public Dictionary<string, object> Summary(string endReason)
        {
            lock (sync)
                return BuildSummary(endReason);
        }

        Dictionary<string, object> BuildSummary(string endReason)
        {
            var properties = new Dictionary<string, object>
            {
                {"end_reason", endReason},
                {"armed_before_connect", ArmedBeforeConnect}
            };

            var aircraft = FlightInfo.IsAircraft(vehicle);

            var armedSeconds = (lastSeen - Start).TotalSeconds;
            Put(properties, "armed_time_s", armedSeconds, 0);
            Put(properties, aircraft ? "time_in_air_s" : "time_moving_s", timeInAir, 0);

            // each time in its units too ("2 min 20 sec"), to read; the seconds are for sums and averages
            properties["armed_time"] = FlightInfo.Duration(armedSeconds);
            properties[aircraft ? "time_in_air" : "time_moving"] = FlightInfo.Duration(timeInAir);
            Put(properties, "distance_m", distance, 0);
            if (hasOrigin)
                Put(properties, "max_distance_from_home_m", maxHomeDistance, 0);

            if (vehicle == VehicleKind.Sub)
                Put(properties, "max_depth_m", Math.Max(0, -minAltitude), 1);
            else if (aircraft && maxAltitude > double.MinValue)
                Put(properties, "max_altitude_m", maxAltitude, 1);

            Put(properties, "max_ground_speed_mps", maxGroundSpeed, 1);
            if (timeInAir > 0)
                Put(properties, "avg_ground_speed_mps", distance / timeInAir, 1);
            if (maxAirSpeed > 0)
                Put(properties, "max_airspeed_mps", maxAirSpeed, 1);
            if (aircraft || vehicle == VehicleKind.Sub)
            {
                Put(properties, "max_climb_rate_mps", maxClimb, 1);
                Put(properties, "max_descent_rate_mps", maxDescent, 1);
            }

            if (aircraft)
                Put(properties, "max_tilt_deg", maxTilt, 0);

            if (startVoltage > 0)
            {
                Put(properties, "battery_start_v", startVoltage, 2);
                Put(properties, "battery_end_v", endVoltage, 2);
                Put(properties, "battery_min_v", minVoltage, 2);
            }

            if (startRemaining > 0)
            {
                properties["battery_start_pct"] = startRemaining;
                properties["battery_end_pct"] = endRemaining;
                properties["battery_used_pct"] = Math.Max(0, startRemaining - endRemaining);
            }

            var usedMah = startUsedMah >= 0 ? endUsedMah - startUsedMah : 0;
            if (usedMah > 0)
                Put(properties, "battery_used_mah", usedMah, 0);

            if (cells >= 2)
            {
                properties["battery_cells"] = cells;
                Put(properties, "battery_min_cell_v", minCell, 3);
            }

            // mAh over the time armed: 1 mAh is 3.6 A s
            if (usedMah > 0 && armedSeconds > 0)
                Put(properties, "avg_current_a", usedMah * 3.6 / armedSeconds, 1);
            if (maxCurrent > 0)
                Put(properties, "max_current_a", maxCurrent, 1);
            if (maxPower > 0)
                Put(properties, "max_power_w", maxPower, 0);

            var energyWh = startUsedWh >= 0 ? endUsedWh - startUsedWh : 0;
            if (energyWh > 0)
                Put(properties, "energy_used_wh", energyWh, 1);

            if (distance >= MinDistanceForRate)
            {
                var km = distance / 1000;
                if (energyWh > 0)
                    Put(properties, "wh_per_km", energyWh / km, 1);
                if (usedMah > 0)
                    Put(properties, "mah_per_km", usedMah / km, 0);
            }

            if (gpsSeen)
            {
                properties["gps_min_satellites"] = minSatellites;
                properties["gps_worst_fix"] = FlightInfo.GpsFixName(worstFix) ?? worstFix.ToString();
                properties["gps_fix_lost"] = fixLost;
                if (maxHdop > 0)
                    Put(properties, "gps_max_hdop", maxHdop, 2);
            }

            Put(properties, "max_ekf_variance", maxEkf, 3);
            Put(properties, "max_vibration_ms2", maxVibration, 1);
            if (startClipping >= 0)
                properties["vibration_clipping"] = Math.Max(0, endClipping - startClipping);

            if (minLinkQuality <= 100)
                properties["min_link_quality_pct"] = minLinkQuality;
            properties["link_lost_count"] = linkLostCount;
            Put(properties, "link_lost_s", linkLostSeconds, 0);
            properties["link_lost_time"] = FlightInfo.Duration(linkLostSeconds);

            properties["flight_modes"] = new List<string>(modes);
            properties["mode_changes"] = modeChanges;
            if (mode != null)
                properties["end_mode"] = mode;

            properties["failsafe"] = failsafe;
            properties["alerts"] = new List<string>(alerts);
            properties["error_messages"] = errorMessages;
            properties["mission_complete"] = missionComplete;

            return properties;
        }

        /// <summary>A number rounded, left out if it isn't one.</summary>
        static void Put(Dictionary<string, object> properties, string name, double value, int digits)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return;

            properties[name] = digits == 0 ? (object) (long) Math.Round(value) : Math.Round(value, digits);
        }

        /// <summary>Meters between two points, the earth taken as flat between them.</summary>
        static double Distance(double lat1, double lng1, double lat2, double lng2)
        {
            const double metersPerDegree = 111319.5;
            var north = (lat2 - lat1) * metersPerDegree;
            var east = (lng2 - lng1) * metersPerDegree * Math.Cos(lat1 * Math.PI / 180);
            return Math.Sqrt(north * north + east * east);
        }
    }
}
