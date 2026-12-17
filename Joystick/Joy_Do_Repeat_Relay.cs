namespace MissionPlanner.Joystick
{
    /// <summary>The relay a button switches over and over.</summary>
    public class Joy_Do_Repeat_Relay : JoyButtonDialog
    {
        public Joy_Do_Repeat_Relay(int slot) : base(slot)
        {
            AddRelay();
            AddRepeats(() => Button.p2, a => Button.p2 = a, () => Button.p3, a => Button.p3 = a, "Half of it on, and half off");
        }
    }
}
