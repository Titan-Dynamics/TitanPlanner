using System;
using MissionPlanner.Controls;

namespace MissionPlanner.Joystick
{
    /// <summary>What a joystick's button needs set for its function, in a small window. The button has it from OK on.</summary>
    public abstract class JoyButtonDialog : CardDialog
    {
        // the pulses a servo or a channel can have, as the pages' bars show them
        private const int LeastPulse = 800, MostPulse = 2200;

        /// <summary>The button as it is set here.</summary>
        protected JoyButton Button;

        protected readonly SettingsCard Card;

        /// <param name="slot">The button's place in the joystick's configuration.</param>
        /// <param name="about">What it does, where its function's name doesn't say it all.</param>
        protected JoyButtonDialog(int slot, string about = null)
            : base(ButtonFunctions.NameOf(MainV2.joystick.getButton(slot).function))
        {
            Button = MainV2.joystick.getButton(slot);
            Card = new SettingsCard(null, about);
            Add(Card);
            Accept = () =>
            {
                MainV2.joystick.setButton(slot, Button);
                return true;
            };
        }

        /// <summary>A relay: they count from 0 in a command, and from 1 everywhere else.</summary>
        protected void AddRelay()
        {
            Card.Add("Relay", Cell.Number(() => Button.p1 + 1, a => Button.p1 = (float) a - 1, 1, 16));
        }

        /// <summary>A servo, and where it goes.</summary>
        protected void AddServo()
        {
            Button.p1 = Or(Button.p1, 1);
            Button.p2 = Or(Button.p2, 1500);
            Card.Add("Servo", Cell.Number(() => Button.p1, a => Button.p1 = (float) a, 1, 32)).WithHint("An output the autopilot doesn't use itself");
            Card.Add("Goes to", Pulse(() => Button.p2, a => Button.p2 = a));
        }

        /// <summary>How often something is repeated, and how long each time takes.</summary>
        protected void AddRepeats(Func<float> times, Action<float> setTimes, Func<float> seconds, Action<float> setSeconds, string hint)
        {
            setTimes(Or(times(), 1));
            setSeconds(Or(seconds(), 1));
            Card.Add("How many times", Cell.Number(() => times(), a => setTimes((float) a), 1, 100));
            Card.Add("Each takes", Cell.Number(() => seconds(), a => setSeconds((float) a), 1, 100, units: "s")).WithHint(hint);
        }

        protected static Cell Pulse(Func<float> get, Action<float> set)
        {
            return Cell.Number(() => get(), a => set((float) a), LeastPulse, MostPulse, 10, units: "PWM");
        }

        /// <summary>What it is set to, or what to start from where it isn't yet.</summary>
        protected static float Or(float value, float first)
        {
            return value == 0 ? first : value;
        }
    }
}
