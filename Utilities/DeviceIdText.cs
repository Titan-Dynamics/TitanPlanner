using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// A device ID in words. Its parameter's name says which sensor it is of (INS_ACC2_ID is the second accelerometer's), and
    /// its value what the sensor is and where it is connected, which <see cref="Device"/> takes apart.
    /// </summary>
    public static class DeviceIdText
    {
        // in the order they are listed; a name without a number is the first
        private static readonly (Regex Param, string Name)[] Sensors =
        {
            (new Regex(@"^INS(\d*)_ACC(\d*)_ID$"), "Accelerometer"),
            (new Regex(@"^INS(\d*)_GYR(\d*)_ID$"), "Gyro"),
            (new Regex(@"^COMPASS(\d*)_DEV_ID(\d*)$"), "Compass"),
            (new Regex(@"^COMPASS_PRIO(\d)_ID$"), "Compass priority"),
            (new Regex(@"^BARO(\d*)_DEVID$"), "Barometer"),
            (new Regex(@"^ARSPD(\d*)_DEVID$"), "Airspeed sensor"),
            (new Regex(@"^MNT(\d*)_DEVID$"), "Gimbal"),
            (new Regex(@"^MAV(\d*)_DEVID$"), "MAVLink channel")
        };

        // one there is no name for, such as PX4's; the simulator's are what it makes up, and not found by the vehicle
        private static readonly Regex Other = new Regex(@"^(?!SIM_).*_DEV_?ID\d*$|^CAL_(ACC|GYRO|MAG|BARO)\d_ID$");

        /// <summary>
        /// The sensor a parameter has the ID of, and a number to list them by; null for a parameter that has no device's ID.
        /// </summary>
        public static (string Name, int Place)? SensorOf(string param)
        {
            for (int i = 0; i < Sensors.Length; i++)
            {
                var match = Sensors[i].Param.Match(param);
                if (!match.Success)
                    continue;
                var number = match.Groups.Cast<Group>().Skip(1).Select(a => a.Value).FirstOrDefault(a => a.Length > 0);
                // most vehicles have one airspeed sensor
                var name = Sensors[i].Name + (number == null && Sensors[i].Name == "Airspeed sensor" ? "" : " " + (number ?? "1"));
                return (name, i * 100 + int.Parse(number ?? "1"));
            }

            return Other.IsMatch(param) ? (param, Sensors.Length * 100) : ((string, int)?) null;
        }

        /// <summary>What it is: the name of the part, or of what its readings come from.</summary>
        public static string TypeOf(string param, uint id)
        {
            var device = new Device.DeviceStructure(param, id);
            switch (device.bus_type)
            {
                case Device.BusType.BUS_TYPE_UAVCAN:
                    return "DroneCAN sensor" + (device.devtype > 0 ? " " + device.devtype : "");
                case Device.BusType.BUS_TYPE_MSP:
                    return "MSP sensor";
                case Device.BusType.BUS_TYPE_SERIAL when param.StartsWith("MAV"):
                    return "Serial port";
            }

            var part = param.Contains("COMPASS") || param.Contains("MAG") ? (Enum) device.devtypecompass
                : param.Contains("BARO") ? device.devtypebaro
                : param.Contains("ARSPD") ? device.devtypeairspd
                : param.Contains("ACC") || param.Contains("GYR") ? (Enum) device.devtypeimu : null;
            if (part == null || !Enum.IsDefined(part.GetType(), part))
                return device.devtype == 0 ? "Unknown" : "Type " + device.devtype;

            var name = Regex.Replace(part.ToString(), "^DEVTYPE_((INS|ACC|GYR|BARO|AIRSPEED)_)?", "");
            switch (name)
            {
                case "SITL":
                    return "Simulated";
                case "ANALOG":
                    return "Analog";
                case "SCRIPTING":
                    return "Lua script";
                case "SERIAL":
                    return "External AHRS";
                default:
                    return Regex.Replace(name, "_(OLD|2)$", "");
            }
        }

        /// <summary>The bus it is on and which of those; empty where its ID doesn't say, as an analog sensor's.</summary>
        public static string BusOf(uint id)
        {
            var device = new Device.DeviceStructure("", id);
            switch (device.bus_type)
            {
                case Device.BusType.BUS_TYPE_I2C:
                    return "I2C " + device.bus;
                case Device.BusType.BUS_TYPE_SPI:
                    return "SPI " + device.bus;
                // as the ports and parameters have them, from 1
                case Device.BusType.BUS_TYPE_UAVCAN:
                    return "CAN " + (device.bus + 1);
                case Device.BusType.BUS_TYPE_SITL:
                    return "Simulator " + device.bus;
                case Device.BusType.BUS_TYPE_MSP:
                    return "MSP";
                // a MAVLink channel's port is in its address, an external AHRS's here
                case Device.BusType.BUS_TYPE_SERIAL:
                    return device.bus == 0 ? "Serial" : "Serial " + device.bus;
                default:
                    return "";
            }
        }

        /// <summary>Where it is on its bus: an I2C address, the number of a chip on SPI, or a DroneCAN node.</summary>
        public static string AddressOf(uint id)
        {
            var device = new Device.DeviceStructure("", id);
            switch (device.bus_type)
            {
                case Device.BusType.BUS_TYPE_UNKNOWN:
                    return "";
                case Device.BusType.BUS_TYPE_I2C:
                    return "0x" + device.address.ToString("X2");
                case Device.BusType.BUS_TYPE_UAVCAN:
                    return "Node " + device.address;
                default:
                    return device.address.ToString();
            }
        }
    }
}
