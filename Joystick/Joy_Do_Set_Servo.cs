namespace MissionPlanner.Joystick
{
    /// <summary>The servo a button moves.</summary>
    public class Joy_Do_Set_Servo : JoyButtonDialog
    {
        public Joy_Do_Set_Servo(int slot) : base(slot)
        {
            AddServo();
        }
    }
}
