using System.Linq;
using MissionPlanner.Controls;

namespace MissionPlanner.Joystick
{
    /// <summary>The flight mode a button changes to.</summary>
    public class Joy_ChangeMode : JoyButtonDialog
    {
        public Joy_ChangeMode(int slot) : base(slot)
        {
            // the vehicle's, or those of the type the settings are for
            var modes = ArduPilot.Common.getModesList(JoystickSetup.FirmwareOfConfig()).Select(a => new DropItem(a.Value, a.Value)).ToList();
            Card.Add("Mode", new ChoiceCell(() => modes, () => Button.mode, a => Button.mode = (string) a) {AsIs = true});
        }
    }
}
