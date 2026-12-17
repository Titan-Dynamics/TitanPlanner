using System.Linq;
using MissionPlanner.ArduPilot;

namespace MissionPlanner.Utilities
{
    /// <summary>What the vehicle does with each RC channel, by its parameters.</summary>
    public static class RcFunction
    {
        /// <summary>The stick a channel is, the flight mode's switch, or what its option is; empty for nothing.</summary>
        public static string Of(int channel, Firmwares firmware)
        {
            var param = MainV2.comPort.MAV.param;

            // in ArduPilot's usual order where the vehicle doesn't say
            bool IsStick(string stick, int usual) => (int) (param["RCMAP_" + stick]?.Value ?? usual) == channel;
            if (IsStick("ROLL", 1))
                return firmware == Firmwares.ArduRover ? "Steering" : "Roll";
            if (IsStick("PITCH", 2))
                return "Pitch";
            if (IsStick("THROTTLE", 3))
                return "Throttle";
            if (IsStick("YAW", 4))
                return "Yaw";

            var mode = param["FLTMODE_CH"] ?? param["MODE_CH"];
            if (mode != null && (int) mode.Value == channel)
                return "Flight mode";

            var name = new[] {"RC" + channel + "_OPTION", "CH" + channel + "_OPTION", "CH" + channel + "_OPT"}.FirstOrDefault(param.ContainsKey);
            int option = name == null ? 0 : (int) param[name].Value;
            if (option == 0)
                return "";
            var known = ParameterMetaDataRepository.GetParameterOptionsInt(name, firmware.ToString()).FirstOrDefault(a => a.Key == option).Value;
            return string.IsNullOrEmpty(known) ? "Function " + option : known;
        }
    }
}
