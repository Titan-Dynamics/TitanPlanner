using System;

namespace MissionPlanner.Controls
{
    /// <summary>What a servo output can be tested at.</summary>
    public enum ServoTest
    {
        Min,
        Trim,
        Max,
        Sweep
    }

    /// <summary>A servo output: how it is set up, and its pulse now. Pulses are in microseconds.</summary>
    public sealed class ServoRow
    {
        public const int Least = 500, Most = 2500;

        public int Servo;

        // which of its parameters the vehicle has
        public bool HasReversed, HasFunction, HasMin, HasTrim, HasMax;

        public bool Reversed;
        public int Function;
        public int Min = 1100, Trim = 1500, Max = 1900;

        /// <summary>How far min and max are from trim, while they are kept as far from it as each other, or null.</summary>
        public int? Offset;

        public int Position;

        // whether it can be tested, the test running on it, and whether its function is held meanwhile
        public bool CanTest, FunctionHeld;
        public ServoTest? Testing;

        /// <summary>The farthest from trim that both min and max can be.</summary>
        public int MostOffset => Math.Max(0, Math.Min(Trim - Least, Most - Trim));

        /// <summary>Keeps min and max even if they are as far from trim as each other.</summary>
        public void FindOffset()
        {
            int offset = Trim - Min;
            Offset = offset >= 0 && offset <= MostOffset && Max - Trim == offset ? offset : (int?) null;
        }

        /// <summary>Puts min and max this far from trim, or as far as both can be.</summary>
        public void Spread(int offset)
        {
            Offset = Math.Max(0, Math.Min(MostOffset, offset));
            Min = Trim - Offset.Value;
            Max = Trim + Offset.Value;
        }

        /// <summary>Centers the range it has on trim.</summary>
        public void Center()
        {
            Spread(Math.Abs(Max - Min) / 2);
        }
    }
}
