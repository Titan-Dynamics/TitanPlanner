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
            }));
        }

    }
}
