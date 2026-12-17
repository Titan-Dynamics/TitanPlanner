using MissionPlanner.Controls;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigHWParachute : MyUserControl, IActivate, IDeactivate
    {
        // what an output and a relay are set to for the parachute, in their own functions
        private const int ServoFunction = 27, RelayFunction = 3;

        public ConfigHWParachute()
        {
            BuildPage();
        }

        public void Activate()
        {
            if (MainV2.comPort.BaseStream?.IsOpen != true)
            {
                Enabled = false;
                return;
            }

            Enabled = true;
            _params.Open();
        }

        public void Deactivate()
        {
            _params.Close();
        }

        /// <summary>The functions of the vehicle's outputs (RC9 and so on in old firmware) or relays, by their numbers.</summary>
        private static List<string> Functions(string kind)
        {
            return Param.Keys.Where(a => Regex.IsMatch(a, "^(" + kind + @")\d+_FUNCTION$")).OrderBy(NumberOf).ToList();
        }

        private static int NumberOf(string function)
        {
            return int.Parse(Regex.Match(function, @"\d+").Value);
        }

        /// <summary>Has one of them let the parachute go, and no other.</summary>
        private void Assign(string kind, string name, int function)
        {
            ensureDisabled(kind, function, name);
            ParamWriteQueue.Write(name, function, ok =>
            {
                if (!IsDisposed)
                    _params.Refresh();
            });
        }

        private void ensureDisabled(string kind, int number, string exclude = "")
        {
            foreach (var item in Functions(kind))
            {
                if (item != exclude && PageParams.Whole(item) == number)
                    ParamWriteQueue.Write(item, 0, ok =>
                    {
                        if (!IsDisposed)
                            _params.Refresh();
                    });
            }
        }
    }
}
