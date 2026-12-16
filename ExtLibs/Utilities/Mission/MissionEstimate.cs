using System;
using System.Collections.Generic;
using System.Linq;
using static MissionPlanner.Utilities.Mission.CommandUtils;

namespace MissionPlanner.Utilities.Mission
{
    /// <summary>
    /// How far the vehicle flies over the ground to fly a mission and how long it takes, from home to its end, as far as the
    /// mission and what is known of the vehicle tell: the mission is gone through as ArduPilot runs it, along the legs and
    /// curves the map draws (<see cref="MissionSegmentizer"/>), round its loiters as often as they ask for, back for each
    /// repeat of a jump, and home or to the landing at the end. Climbs and descents aren't distance, only what they have it
    /// circle for, but they take a copter time, as its waits do. There is no wind, and no slowing down for turns.
    /// </summary>
    public sealed class MissionEstimate
    {
        /// <summary>
        /// What there is to know of the vehicle, in meters and seconds. <see cref="Of"/> has it from its parameters.
        /// </summary>
        public sealed class Vehicle
        {
            public VehicleClass Class;

            /// <summary>For loiters without a radius; negative is counterclockwise.</summary>
            public double LoiterRadius;

            /// <summary>Between waypoints, until the mission changes it.</summary>
            public double Speed;

            /// <summary>Up and down on the way: a plane circles until it is at a height, and a copter's legs wait for it.</summary>
            public double ClimbRate, SinkRate;

            /// <summary>Straight up and down, to take off and to land; the last of the way down is slower.</summary>
            public double HoverClimbRate, HoverSinkRate, LandSpeed, LandSlowBelow;

            /// <summary>How fast a copter goes round a circle: in degrees a second, and what it may pull.</summary>
            public double CircleRate, Acceleration;

            /// <summary>A copter's return: the height it climbs to first (0 for none), and the wait over home.</summary>
            public double RtlAltitude, RtlWait;

            /// <summary>0 for <see cref="Speed"/>.</summary>
            public double RtlSpeed;

            /// <summary>
            /// RTL_AUTOLAND: whether a plane goes on from a return to launch to the mission's landing sequence, after home
            /// (1) or straight to it (2, 4). Null where it isn't known: it won't arm with a landing sequence and this off,
            /// so it is taken to go there after home.
            /// </summary>
            public int? RtlAutoland;

            /// <summary>
            /// From the parameters, by the names they have had (many were in centimeters until 2025), and ArduPilot's
            /// defaults for those that aren't known.
            /// </summary>
            /// <param name="loiterRadius">For loiters without a radius of their own, in meters.</param>
            /// <param name="param">A parameter's value, or null.</param>
            public static Vehicle Of(VehicleClass vehicleClass, double loiterRadius, Func<string, double?> param)
            {
                double? Read(params (string Name, double Scale)[] names)
                {
                    return names.Select(a => param(a.Name) * a.Scale).FirstOrDefault(a => a != null);
                }

                // 0 is none, where there are others to go by
                double Rate(double otherwise, params (string Name, double Scale)[] names)
                {
                    return names.Select(a => param(a.Name) * a.Scale).FirstOrDefault(a => a > 0) ?? otherwise;
                }

                var vehicle = new Vehicle {Class = vehicleClass, LoiterRadius = loiterRadius};
                switch (vehicleClass)
                {
                    case VehicleClass.Plane:
                        vehicle.Speed = Rate(12, ("AIRSPEED_CRUISE", 1), ("TRIM_ARSPD_CM", 0.01));
                        vehicle.ClimbRate = Rate(5, ("TECS_CLMB_MAX", 1));
                        vehicle.SinkRate = Rate(5, ("TECS_SINK_MAX", 1));
                        vehicle.HoverClimbRate = Rate(2.5, ("Q_WP_SPD_UP", 1), ("Q_WP_SPEED_UP", 0.01));
                        vehicle.HoverSinkRate = Rate(1.5, ("Q_WP_SPD_DN", 1), ("Q_WP_SPEED_DN", 0.01));
                        vehicle.LandSpeed = Rate(0.5, ("Q_LAND_FINAL_SPD", 1), ("Q_LAND_SPEED", 0.01));
                        vehicle.LandSlowBelow = Read(("Q_LAND_FINAL_ALT", 1)) ?? 6;
                        vehicle.RtlAutoland = (int?) param("RTL_AUTOLAND");
                        break;
                    case VehicleClass.Rover:
                        vehicle.Speed = Rate(2, ("WP_SPEED", 1), ("CRUISE_SPEED", 1));
                        vehicle.RtlSpeed = Rate(0, ("RTL_SPEED", 1));
                        break;
                    default:
                        vehicle.Speed = Rate(10, ("WP_SPD", 1), ("WPNAV_SPEED", 0.01));
                        vehicle.ClimbRate = vehicle.HoverClimbRate = Rate(2.5, ("WP_SPD_UP", 1), ("WPNAV_SPEED_UP", 0.01));
                        vehicle.SinkRate = vehicle.HoverSinkRate = Rate(1.5, ("WP_SPD_DN", 1), ("WPNAV_SPEED_DN", 0.01));
                        vehicle.LandSpeed = Rate(0.5, ("LAND_SPD_MS", 1), ("LAND_SPEED", 0.01));
                        vehicle.LandSlowBelow = Read(("LAND_ALT_LOW_M", 1), ("LAND_ALT_LOW", 0.01)) ?? 10;
                        vehicle.CircleRate = Rate(20, ("CIRCLE_RATE", 1), ("CIRCLE_RATE", -1));
                        vehicle.Acceleration = Rate(2.5, ("WP_ACC", 1), ("WPNAV_ACCEL", 0.01));
                        vehicle.RtlAltitude = Read(("RTL_ALT_M", 1), ("RTL_ALT", 0.01)) ?? 15;
                        vehicle.RtlSpeed = Rate(0, ("RTL_SPEED_MS", 1), ("RTL_SPEED", 0.01));
                        vehicle.RtlWait = Read(("RTL_LOIT_TIME", 0.001)) ?? 5;
                        break;
                }

                return vehicle;
            }
        }

        /// <summary>How the mission ends.</summary>
        /// <summary>How the mission ends.</summary>
        public enum Ending
        {
            Done,

            /// <summary>In a loiter it doesn't leave by itself, counted as once round.</summary>
            Circling,

            /// <summary>In a jump that repeats forever, counted as once back.</summary>
            Repeating,

            /// <summary>It goes on for longer than is worth working out.</summary>
            Unknown
        }

        /// <summary>The distance over the ground.</summary>
        public double Meters { get; private set; }

        public double Seconds { get; private set; }

        public Ending End { get; private set; }

        // far more than a mission has, with its jumps repeated; and few enough to count as it is edited
        private const int MaxSteps = 100000;

        private readonly PointLatLngAlt _home;
        private readonly IList<Locationwp> _items;
        private readonly Vehicle _vehicle;
        private readonly Dictionary<long, List<PointLatLngAlt>> _legs = new Dictionary<long, List<PointLatLngAlt>>();

        // where the vehicle is, the item that took it there, how high over home and how fast
        private PointLatLngAlt _at;
        private int _last = -1;
        private double _height;
        private double _speed, _climbRate, _sinkRate;

        // the circle it is on, and where on it
        private PointLatLngAlt _center;
        private double _radius, _bearing;

        /// <param name="home">Null, or at 0, 0, where it isn't known: the distance is from the first waypoint then.</param>
        /// <param name="items">The mission without home.</param>
        public static MissionEstimate Of(PointLatLngAlt home, IList<Locationwp> items, Vehicle vehicle)
        {
            var estimate = new MissionEstimate(home, items, vehicle);
            estimate.Fly();
            return estimate;
        }

        private MissionEstimate(PointLatLngAlt home, IList<Locationwp> items, Vehicle vehicle)
        {
            _home = KnownHome(home);
            _items = items;
            _vehicle = vehicle;
            _at = _home;
            _speed = vehicle.Speed;
            _climbRate = vehicle.ClimbRate;
            _sinkRate = vehicle.SinkRate;

            var graph = MissionGraph.Create(home ?? new PointLatLngAlt(), items.ToList());
            foreach (var segment in MissionSegmentizer.BuildSegments(graph, vehicle.Class, vehicle.LoiterRadius))
            {
                if (segment.StartNode == null || segment.EndNode == null || segment.Path == null || segment.Path.Count < 2)
                    continue;
                // the first of a spline's is the one its own order flies
                long key = Key(segment.StartNode.MissionIndex, segment.EndNode.MissionIndex);
                if (!_legs.ContainsKey(key))
                    _legs[key] = segment.Path;
            }
        }

        private static long Key(int from, int to)
        {
            return ((long) from << 32) | (uint) to;
        }

        private bool IsPlane => _vehicle.Class == VehicleClass.Plane;
        private bool IsCopter => _vehicle.Class == VehicleClass.Copter;

        private void Fly()
        {
            var tags = new Dictionary<int, int>();
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].id == (ushort) MAVLink.MAV_CMD.JUMP_TAG && !tags.ContainsKey((int) _items[i].p1))
                    tags[(int) _items[i].p1] = i;
            }

            // each jump counts its repeats through the whole mission
            var repeats = new Dictionary<int, int>();
            bool down = false, landing = false, lastLeg = false;
            int steps = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                if (++steps > MaxSteps)
                {
                    End = Ending.Unknown;
                    return;
                }

                var item = _items[i];
                if (IsJumpCommand(item.id))
                {
                    int count = GetJumpCount(item);
                    if (count == 0 || !TryGetJumpTarget(item, tags, out int target) || target < 0 || target >= _items.Count)
                        continue;
                    repeats.TryGetValue(i, out int run);
                    if (count > 0 && run >= count)
                        continue;
                    repeats[i] = run + 1;
                    lastLeg |= count < 0;
                    i = target - 1;
                    continue;
                }

                if (item.id == (ushort) MAVLink.MAV_CMD.DO_CHANGE_SPEED)
                {
                    ChangeSpeed(item);
                    continue;
                }

                // a loiter at 0, 0 is round where the plane is
                bool here = IsLoiter(item.id) && !HasLocation(item);
                if (!IsNode(item) && !(here && IsPlane && _at != null))
                {
                    Wait(item);
                    continue;
                }

                // only a takeoff follows being on the ground
                if (down && !IsTakeoff(item.id))
                    return;
                down = false;

                if (item.id == (ushort) MAVLink.MAV_CMD.DO_FLIGHTTERMINATION || item.id == (ushort) MAVLink.MAV_CMD.DO_RALLY_LAND)
                    return;

                if (item.id == (ushort) MAVLink.MAV_CMD.RETURN_TO_LAUNCH)
                {
                    int start = landing || !IsPlane ? -1 : LandingStart();
                    int autoland = start < 0 ? 0 : _vehicle.RtlAutoland ?? 1;
                    bool straight = autoland == 2 || autoland == 4;
                    if (!straight)
                        Return(i);
                    if (lastLeg)
                    {
                        End = Ending.Repeating;
                        return;
                    }

                    if (straight || autoland == 1)
                    {
                        landing = true;
                        _last = -1;
                        i = start;
                        continue;
                    }

                    if (IsCopter)
                    {
                        Seconds += _vehicle.RtlWait;
                        Descend();
                    }

                    _last = i;
                    down = true;
                    continue;
                }

                Visit(i, item, here, lastLeg);
                if (lastLeg)
                {
                    End = Ending.Repeating;
                    return;
                }

                if (item.id == (ushort) MAVLink.MAV_CMD.LOITER_UNLIM)
                {
                    End = Ending.Circling;
                    return;
                }

                down = IsLand(item.id);
            }
        }

        private void ChangeSpeed(Locationwp item)
        {
            // -2 is back to the vehicle's own, and -1 leaves it
            double To(double speed, double own)
            {
                return item.p2 > 0 ? item.p2 : item.p2 == -2 ? own : speed;
            }

            switch ((int) item.p1)
            {
                case 0: // the airspeed
                case 1: // the ground speed
                    _speed = To(_speed, _vehicle.Speed);
                    break;
                case 2 when IsCopter:
                    _climbRate = To(_climbRate, _vehicle.ClimbRate);
                    break;
                case 3 when IsCopter:
                    _sinkRate = To(_sinkRate, _vehicle.SinkRate);
                    break;
            }
        }

        // what has the vehicle stay where it is for a time
        private void Wait(Locationwp item)
        {
            if (!(item.p1 > 0))
                return;

            switch (item.id)
            {
                case (ushort) MAVLink.MAV_CMD.DELAY:
                    Seconds += item.p1;
                    break;
                case (ushort) MAVLink.MAV_CMD.WAYPOINT:
                case (ushort) MAVLink.MAV_CMD.SPLINE_WAYPOINT:
                case (ushort) MAVLink.MAV_CMD.LOITER_TIME:
                    // a plane's waypoint has none, and it circles for the loiter
                    if (!IsPlane)
                        Seconds += item.p1;
                    break;
                case (ushort) MAVLink.MAV_CMD.LOITER_TURNS:
                    // without a radius a copter turns on the spot
                    if (IsCopter)
                        Seconds += item.p1 * 360 / _vehicle.CircleRate;
                    break;
            }
        }

        // straight down from where it is to the ground at home's height
        private void Descend()
        {
            if (_height > 0)
            {
                double slow = Math.Min(_height, Math.Max(0, _vehicle.LandSlowBelow));
                Seconds += (_height - slow) / _vehicle.HoverSinkRate + slow / _vehicle.LandSpeed;
            }

            _height = 0;
        }

        // home, a copter up to its height for it first
        private void Return(int index)
        {
            if (IsCopter && _vehicle.RtlAltitude > _height)
            {
                Seconds += (_vehicle.RtlAltitude - _height) / _vehicle.ClimbRate;
                _height = _vehicle.RtlAltitude;
            }

            // a plane's and a copter's own speed again, not the mission's
            GoTo(index, _home, 0, 0, _vehicle.RtlSpeed > 0 ? _vehicle.RtlSpeed : _vehicle.Speed);
        }

        // the landing sequence nearest to where the plane is, as it picks one, or -1; one without a position of its own is
        // where the next item is
        private int LandingStart()
        {
            int nearest = -1;
            double least = double.MaxValue;
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].id != (ushort) MAVLink.MAV_CMD.DO_LAND_START)
                    continue;
                var place = _items.Skip(i).FirstOrDefault(a => HasLocation(a) && (IsNode(a) || IsBookmark(a.id)));
                if (!HasLocation(place))
                    continue;
                double away = _at == null ? 0 : _at.GetDistance(new PointLatLngAlt(place));
                if (nearest < 0 || away < least)
                {
                    nearest = i;
                    least = away;
                }
            }

            return nearest;
        }

        // to an item, and round it for as long as it says; `arriveOnly` for the leg back to what repeats forever
        private void Visit(int index, Locationwp item, bool here, bool arriveOnly)
        {
            double orbit = 0;
            PointLatLngAlt center = null;
            if (IsLoiter(item.id))
            {
                var at = item;
                if (here)
                {
                    at.lat = _at.Lat;
                    at.lng = _at.Lng;
                }

                if (TryGetOrbit(at, _vehicle.Class, _vehicle.LoiterRadius, out orbit))
                    center = new PointLatLngAlt(at);
            }

            // to a landing at the height it is at
            bool land = IsLand(item.id);
            double height = land ? _height : HeightOf(item), climb = height - _height, leg = 0;
            if (!here && HasLocation(item))
                leg = GoTo(index, new PointLatLngAlt(item), center == null ? 0 : orbit, climb, _speed);
            else if (IsTakeoff(item.id) && climb > 0 && (IsCopter || item.id == (ushort) MAVLink.MAV_CMD.VTOL_TAKEOFF))
                Seconds += climb / _vehicle.HoverClimbRate;
            _last = here ? -1 : index;
            _height = height;

            if (land)
            {
                if (IsCopter || item.id == (ushort) MAVLink.MAV_CMD.VTOL_LAND)
                    Descend();
                _height = 0;
            }

            if (center == null)
            {
                _center = null;
                if (!arriveOnly)
                    Wait(item);
                return;
            }

            // one on the circle it is on already goes on from where it is
            if (_center == null || !IsSameCircle(center, orbit))
            {
                _bearing = _at.GetDistance(center) > 0.01 ? center.GetBearing(_at) : 0;
                _center = center;
                _radius = orbit;
            }

            if (!arriveOnly)
                Circle(item, leg, climb);
        }

        private void Circle(Locationwp item, double leg, double climb)
        {
            double round = 2 * Math.PI * Math.Abs(_radius), meters = 0, speed = _speed;
            switch (item.id)
            {
                case (ushort) MAVLink.MAV_CMD.LOITER_UNLIM:
                    meters = round;
                    break;
                case (ushort) MAVLink.MAV_CMD.LOITER_TURNS:
                    meters = Math.Max(0, item.p1) * round;
                    if (IsCopter)
                        speed = Math.Min(speed, Math.Min(_vehicle.CircleRate * Math.PI / 180 * Math.Abs(_radius),
                            Math.Sqrt(0.5 * _vehicle.Acceleration * Math.Abs(_radius))));
                    break;
                case (ushort) MAVLink.MAV_CMD.LOITER_TIME:
                    meters = Math.Max(0, item.p1) * _speed;
                    break;
                case (ushort) MAVLink.MAV_CMD.LOITER_TO_ALT:
                    // what it can't climb or descend on the way there
                    meters = Math.Max(0, Math.Abs(climb) / (climb > 0 ? _climbRate : _sinkRate) * _speed - leg);
                    break;
            }

            if (double.IsNaN(meters) || double.IsInfinity(meters))
                return;
            Go(meters, 0, speed);
            _bearing += (_radius < 0 ? -1 : 1) * meters / round * 360;
            _at = _center.newpos(_bearing, Math.Abs(_radius));
        }

        private void Go(double meters, double climb, double speed)
        {
            Meters += meters;
            double seconds = meters / speed;
            // a copter takes as long as the slower of the two
            if (IsCopter && climb != 0)
                seconds = Math.Max(seconds, Math.Abs(climb) / (climb > 0 ? _climbRate : _sinkRate));
            Seconds += seconds;
        }

        // Flies from where the vehicle is to a point, or the near side of the circle round it; how far that is.
        private double GoTo(int index, PointLatLngAlt to, double orbit, double climb, double speed)
        {
            double meters = Reach(index, to, orbit);
            Go(meters, climb, speed);
            return meters;
        }

        private double Reach(int index, PointLatLngAlt to, double orbit)
        {
            if (to == null)
                return 0;
            if (_at == null)
            {
                // the mission starts here, for all that is known
                _at = orbit == 0 ? to : to.newpos(0, Math.Abs(orbit));
                return 0;
            }

            if (orbit != 0 && IsSameCircle(to, orbit))
                return 0;

            double meters = 0;
            _legs.TryGetValue(Key(_last, index), out var path);
            if (_center != null && IsPlane)
            {
                // Round to where it is headed there, unless that is inside the circle, or all but: it just leaves then.
                if (_center.GetDistance(to) > Math.Abs(_radius) * 1.05)
                {
                    double off = _center.GetBearing(path != null ? path[0] : to);
                    double round = (_radius < 0 ? _bearing - off : off - _bearing) % 360;
                    if (round < 0)
                        round += 360;
                    // there already
                    if (round < 359.5)
                        meters += round / 360 * 2 * Math.PI * Math.Abs(_radius);
                    _at = path != null ? path[0] : _center.newpos(off, Math.Abs(_radius));
                }
                else
                {
                    path = null;
                }
            }

            // the map's line starts somewhere else for a takeoff that is come back to
            if (path != null && path[0].GetDistance(_at) < Math.Max(2, Math.Abs(_center != null ? _radius : 0) * 0.02))
            {
                for (int i = 1; i < path.Count; i++)
                    meters += path[i - 1].GetDistance(path[i]);
                _at = path[path.Count - 1];
            }
            else
            {
                double straight = _at.GetDistance(to);
                var end = orbit == 0 ? to : to.newpos(straight > 0.01 ? to.GetBearing(_at) : 0, Math.Abs(orbit));
                meters += _at.GetDistance(end);
                _at = end;
            }

            _center = null;
            return meters;
        }

        private bool IsSameCircle(PointLatLngAlt center, double radius)
        {
            return _center != null && Math.Abs(radius - _radius) < 0.5 && _center.GetDistance(center) < Math.Abs(radius) * 0.05;
        }

        // over home; over the ground for the terrain's frames, which is near enough for how long a climb takes
        private double HeightOf(Locationwp item)
        {
            bool absolute = item.frame == (byte) MAVLink.MAV_FRAME.GLOBAL || item.frame == (byte) MAVLink.MAV_FRAME.GLOBAL_INT;
            return absolute ? (_home == null ? _height : item.alt - _home.Alt) : item.alt;
        }
    }
}
