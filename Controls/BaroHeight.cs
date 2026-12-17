using System;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>Shifts the height the vehicle's barometer gives, by the ground pressure it is worked out from.</summary>
    public sealed class BaroHeight : CardWindow
    {
        // near the ground the pressure falls by this much for each meter up
        private const double PascalsPerMeter = 11.1;

        private double _shift;

        public BaroHeight()
        {
            Text = "Adjust Baro Height";
            var name = MainV2.comPort.MAV.param.ContainsKey("GND_ABS_PRESS") ? "GND_ABS_PRESS" : "BARO1_GND_PRESS";
            double? was = MainV2.comPort.MAV.param[name]?.Value;

            var shift = Cell.Number(() => _shift, a =>
            {
                _shift = a;
                // once it is left alone, as while its arrow is held
                ParamWriteQueue.Write(name, (float) (was.Value + a * PascalsPerMeter),
                    ok => Say(ok ? "Shifted by " + a + " m" : "The vehicle didn't take it", !ok), 400);
            }, -100, 100, 1, 0, "m");
            shift.EnabledWhen = () => was != null;
            shift.ToolTip = name;

            var card = new SettingsCard(null, "Moves the height the barometer gives up or down. In flight the vehicle climbs or sinks by as much, so do it " +
                                              "on the ground.");
            card.Add("Shift", shift);
            Page.Add(card, 0);
            SetUp(420, Cell.Button("Put back", () =>
            {
                _shift = 0;
                if (was != null)
                    ParamWriteQueue.Write(name, was.Value, ok => Say(ok ? "As it was" : "The vehicle didn't take it", !ok));
            }));
            if (was == null)
                Say("Connect to a vehicle with a barometer first", true);
        }
    }
}
