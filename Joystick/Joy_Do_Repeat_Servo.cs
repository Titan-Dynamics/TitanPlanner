namespace MissionPlanner.Joystick
{
    /// <summary>The servo a button moves back and forth.</summary>
    public class Joy_Do_Repeat_Servo : JoyButtonDialog
    {
        public Joy_Do_Repeat_Servo(int slot) : base(slot, "It goes there and back to its trim.")
        {
            AddServo();
            AddRepeats(() => Button.p3, a => Button.p3 = a, () => Button.p4, a => Button.p4 = a, "There and back");
        }
    }
}
