using System.Linq;
using MissionPlanner.Controls;

namespace MissionPlanner.Joystick
{
    /// <summary>The mode a button puts the gimbal in.</summary>
    public class Joy_Mount_Mode : JoyButtonDialog
    {
        public Joy_Mount_Mode(int slot) : base(slot)
        {
            var modes = ButtonFunctions.MountModes().Select(a => new DropItem(a.Value, a.Key)).ToList();
            SettingsRow row = null;
            row = Card.Add("Mode", Cell.Choice(() => modes, () => (int) Button.p1, a =>
            {
                Button.p1 = (int) a;
                row.Hint = About((int) a);
            })).WithHint(About((int) Button.p1));
        }

        private static string About(int mode)
        {
            switch ((MAVLink.MAV_MOUNT_MODE) mode)
            {
                case MAVLink.MAV_MOUNT_MODE.RETRACT:
                    return "Folded away";
                case MAVLink.MAV_MOUNT_MODE.NEUTRAL:
                    return "Straight ahead";
                case MAVLink.MAV_MOUNT_MODE.MAVLINK_TARGETING:
                    return "Pointed from the ground station";
                case MAVLink.MAV_MOUNT_MODE.RC_TARGETING:
                    return "Pointed with the transmitter";
                case MAVLink.MAV_MOUNT_MODE.GPS_POINT:
                    return "Kept on a point on the ground";
                case MAVLink.MAV_MOUNT_MODE.SYSID_TARGET:
                    return "Kept on another vehicle";
                case MAVLink.MAV_MOUNT_MODE.HOME_LOCATION:
                    return "Kept on home";
                default:
                    return null;
            }
        }
    }
}
