namespace MissionPlanner.Joystick
{
    /// <summary>The two values a button gives the channels whose axis is Custom 1 or 2.</summary>
    public class Joy_Button_axis : JoyButtonDialog
    {
        public Joy_Button_axis(int slot) : base(slot, "For every channel whose axis is " +
                                                      (MainV2.joystick.getButton(slot).function == buttonfunction.Button_axis0 ? "Custom 1." : "Custom 2."))
        {
            Button.p1 = Or(Button.p1, 1000);
            Button.p2 = Or(Button.p2, 2000);
            Card.Add("While held", Pulse(() => Button.p2, a => Button.p2 = a));
            Card.Add("While not", Pulse(() => Button.p1, a => Button.p1 = a));
        }
    }
}
