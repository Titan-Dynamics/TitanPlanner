using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.Joystick
{
    /// <summary>What a joystick's button can do: the functions by name, and how each is set, in words.</summary>
    internal static class ButtonFunctions
    {
        private static readonly (string Group, (buttonfunction Function, string Name, string About)[] Functions)[] Groups =
        {
            ("Flight", new[]
            {
                Is(buttonfunction.ChangeMode, "Change the flight mode"),
                Is(buttonfunction.Arm, "Arm"),
                Is(buttonfunction.Disarm, "Disarm"),
                Is(buttonfunction.TakeOff, "Take off", "In Guided mode: a copter to 2 m, the others to 20 m")
            }),
            ("Relays and servos", new[]
            {
                Is(buttonfunction.Do_Set_Relay, "Relay on while held", "Turns it on as the button is pressed, and off as it is let go"),
                Is(buttonfunction.Do_Repeat_Relay, "Switch a relay over and over"),
                Is(buttonfunction.Do_Set_Servo, "Move a servo"),
                Is(buttonfunction.Do_Repeat_Servo, "Move a servo back and forth")
            }),
            ("Camera and gimbal", new[]
            {
                Is(buttonfunction.Digicam_Control, "Take a picture"),
                Is(buttonfunction.Mount_Mode, "Gimbal mode"),
                Is(buttonfunction.Mount_Control_0, "Center the gimbal"),
                Is(buttonfunction.Gimbal_pnt_track, "Track what the gimbal looks at"),
                Is(buttonfunction.Toggle_Pan_Stab, "Pan stabilization on or off")
            }),
            ("Channels", new[]
            {
                Is(buttonfunction.Button_axis0, "Set Custom 1", "For a channel whose axis is Custom 1: one value while the button is held, another while it isn't"),
                Is(buttonfunction.Button_axis1, "Set Custom 2", "For a channel whose axis is Custom 2: one value while the button is held, another while it isn't")
            })
        };

        private static (buttonfunction Function, string Name, string About) Is(buttonfunction function, string name, string about = null)
        {
            return (function, name, about);
        }

        /// <summary>All of them in their groups, to choose from.</summary>
        public static readonly DropItem[] Items = Groups.SelectMany(a =>
                new[] {new DropItem(a.Group) {Heading = true}}.Concat(a.Functions.Select(b => new DropItem(b.Name, b.Function) {ToolTip = b.About})))
            // one that has no name here yet, by the one it has in the settings' file
            .Concat(Enum.GetValues(typeof(buttonfunction)).Cast<buttonfunction>().Except(Groups.SelectMany(a => a.Functions).Select(a => a.Function))
                .Select(a => new DropItem(a.ToString().Replace('_', ' '), a)))
            .ToArray();

        /// <summary>A function's name, for people.</summary>
        public static string NameOf(buttonfunction function)
        {
            return Items.First(a => Equals(a.Value, function)).Text;
        }

        /// <summary>Whether there is more to set than the function.</summary>
        public static bool HasSettings(buttonfunction function)
        {
            switch (function)
            {
                case buttonfunction.ChangeMode:
                case buttonfunction.Mount_Mode:
                case buttonfunction.Do_Set_Relay:
                case buttonfunction.Do_Repeat_Relay:
                case buttonfunction.Do_Set_Servo:
                case buttonfunction.Do_Repeat_Servo:
                case buttonfunction.Button_axis0:
                case buttonfunction.Button_axis1:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>What a button's function is set to, or that it isn't yet; empty for one with nothing to set.</summary>
        public static string Describe(JoyButton button)
        {
            const string none = "Not set yet";
            string Number(float a) => a.ToString("0.##", CultureInfo.CurrentCulture);
            string Times(float times, float seconds) => ", " + (times == 1 ? "once" : Number(times) + " times") + ", " + Number(seconds) + " s each";

            switch (button.function)
            {
                case buttonfunction.ChangeMode:
                    return string.IsNullOrEmpty(button.mode) ? none : button.mode;
                case buttonfunction.Mount_Mode:
                    return MountModes().FirstOrDefault(a => a.Key == (int) button.p1).Value ?? Number(button.p1);
                case buttonfunction.Do_Set_Relay:
                    return RelayName(button.p1);
                case buttonfunction.Do_Repeat_Relay:
                    return button.p2 == 0 ? none : RelayName(button.p1) + Times(button.p2, button.p3);
                case buttonfunction.Do_Set_Servo:
                    return button.p1 == 0 ? none : "Servo " + Number(button.p1) + " to " + Number(button.p2);
                case buttonfunction.Do_Repeat_Servo:
                    return button.p1 == 0 ? none : "Servo " + Number(button.p1) + " to " + Number(button.p2) + Times(button.p3, button.p4);
                case buttonfunction.Button_axis0:
                case buttonfunction.Button_axis1:
                    return button.p1 == 0 && button.p2 == 0 ? none : Number(button.p1) + ", and " + Number(button.p2) + " while held";
                default:
                    return "";
            }
        }

        // they count from 0 in a command, and from 1 everywhere else
        private static string RelayName(float number)
        {
            return "Relay " + ((int) number + 1);
        }

        /// <summary>The modes a gimbal has, by number, as the vehicle's parameters name them.</summary>
        public static List<KeyValuePair<int, string>> MountModes()
        {
            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            return new[] {"MNT1_DEFLT_MODE", "MNT_DEFLT_MODE", "MNT_MODE"}
                .Select(a => ParameterMetaDataRepository.GetParameterOptionsInt(a, firmware)).FirstOrDefault(a => a.Count > 0) ??
                   new List<KeyValuePair<int, string>>();
        }
    }
}
