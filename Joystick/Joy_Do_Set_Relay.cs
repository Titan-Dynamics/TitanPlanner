namespace MissionPlanner.Joystick
{
    /// <summary>The relay a button holds on.</summary>
    public class Joy_Do_Set_Relay : JoyButtonDialog
    {
        public Joy_Do_Set_Relay(int slot) : base(slot, "It is on while the button is held, and off once it is let go.")
        {
            AddRelay();
        }
    }
}
