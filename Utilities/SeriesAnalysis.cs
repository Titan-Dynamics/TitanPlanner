using System;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// The analysis a field's graph offers on its readings: a moving average, the rate of change, a line of best fit
    /// and a summary. Each works on the first <c>count</c> elements of its arrays (the graph reuses them) and skips
    /// what isn't a real number (NaN, infinity), which the graph draws as a gap.
    /// </summary>
    public static class SeriesAnalysis
    {
        /// <summary>A series summarized: how many real readings, the last of them, the lowest, highest and mean, and
        /// the standard deviation.</summary>
        public struct Summary
        {
            public int Count;
            public double Last;
            public double Min;
            public double Max;
            public double Mean;
            public double StdDev;
        }

        public static bool IsReal(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        /// <summary>
        /// Each reading averaged with the <paramref name="window"/> around it (half before, half after; fewer at the
        /// ends), so it has no lag. A window of 1 or less leaves the readings as they are.
        /// </summary>
        public static void MovingAverage(double[] y, int count, int window, double[] result)
        {
            int half = Math.Max(0, window / 2);
            double sum = 0;
            int real = 0;
            int from = 0, to = 0; // the readings summed, [from, to)

            for (int i = 0; i < count; i++)
            {
                for (int end = Math.Min(count, i + half + 1); to < end; to++)
                {
                    if (IsReal(y[to]))
                    {
                        sum += y[to];
                        real++;
                    }
                }

                for (int start = Math.Max(0, i - half); from < start; from++)
                {
                    if (IsReal(y[from]))
                    {
                        sum -= y[from];
                        real--;
                    }
                }

                result[i] = IsReal(y[i]) && real > 0 ? sum / real : double.NaN;
            }
        }

        /// <summary>
        /// The rate of change per second at each reading, from the reading before it (<paramref name="t"/> in
        /// seconds). Readings at the same time as the one before them, and the first, have none.
        /// </summary>
        public static void Derivative(double[] t, double[] y, int count, double[] result)
        {
            int previous = -1;
            for (int i = 0; i < count; i++)
            {
                result[i] = double.NaN;
                if (!IsReal(y[i]) || !IsReal(t[i]))
                    continue;

                if (previous >= 0 && t[i] > t[previous])
                    result[i] = (y[i] - y[previous]) / (t[i] - t[previous]);

                if (previous < 0 || t[i] > t[previous])
                    previous = i;
            }
        }

        /// <summary>
        /// The least squares line through the readings, y = <paramref name="slope"/> t + <paramref name="intercept"/>;
        /// false with fewer than two real readings at different times.
        /// </summary>
        public static bool LinearFit(double[] t, double[] y, int count, out double slope, out double intercept)
        {
            slope = intercept = 0;

            double sumT = 0, sumY = 0;
            int real = 0;
            for (int i = 0; i < count; i++)
            {
                if (!IsReal(t[i]) || !IsReal(y[i]))
                    continue;
                sumT += t[i];
                sumY += y[i];
                real++;
            }

            if (real < 2)
                return false;

            // about the means, which keeps the sums small
            double meanT = sumT / real, meanY = sumY / real;
            double tt = 0, ty = 0;
            for (int i = 0; i < count; i++)
            {
                if (!IsReal(t[i]) || !IsReal(y[i]))
                    continue;
                var dt = t[i] - meanT;
                tt += dt * dt;
                ty += dt * (y[i] - meanY);
            }

            if (tt <= 0)
                return false;

            slope = ty / tt;
            intercept = meanY - slope * meanT;
            return true;
        }

        /// <summary>
        /// The range a graph's value axis keeps, given the one it has held (<paramref name="heldMin"/> to
        /// <paramref name="heldMax"/>) and the one fitted to the readings now (<paramref name="min"/> to
        /// <paramref name="max"/>): the held one while the readings' fits in it and uses at least half of it, so its ends
        /// don't move with every reading; the two together when the readings go beyond it (but not more than twice the
        /// readings' range); else the readings' own. Nothing held (an empty range) takes the readings'.
        /// </summary>
        public static (double Min, double Max) HoldRange(double heldMin, double heldMax, double min, double max)
        {
            if (!(heldMax > heldMin) || !IsReal(heldMin) || !IsReal(heldMax))
                return (min, max);

            var span = max - min;
            if (min < heldMin || max > heldMax)
            {
                var low = Math.Min(min, heldMin);
                var high = Math.Max(max, heldMax);
                return high - low > 2 * span ? (min, max) : (low, high);
            }

            return span < 0.5 * (heldMax - heldMin) ? (min, max) : (heldMin, heldMax);
        }

        /// <summary>The most decimals a graph shows a value with, in its statistics and on its value axis.</summary>
        public const int Decimals = 3;

        private const double StepsPerUnit = 1000;

        /// <summary>The value axis's finest step, whose labels have <see cref="Decimals"/> decimals.</summary>
        public const double LeastStep = 1 / StepsPerUnit;

        /// <summary>
        /// A value axis from <paramref name="min"/> to <paramref name="max"/> taken out to the multiples of
        /// <see cref="LeastStep"/> either side, and a step either side of one that both come to: readings that differ by a
        /// rounding error only (a battery's 12.6 and 12.600000000000001) are in the middle of two steps.
        /// </summary>
        public static (double Min, double Max) OnLeastSteps(double min, double max)
        {
            // in steps, a hair off a whole one counting as on it (12.6 is 12599.999999999998 thousandths)
            double low = Math.Floor(min * StepsPerUnit + 1e-6), high = Math.Ceiling(max * StepsPerUnit - 1e-6);
            if (high <= low)
            {
                high = low + 1;
                low -= 1;
            }

            return (low / StepsPerUnit, high / StepsPerUnit);
        }

        /// <summary>
        /// A value as a graph shows it: to no more than <see cref="Decimals"/> decimals, without trailing zeros, and one
        /// that rounds to zero as 0, not -0.
        /// </summary>
        public static string Number(double value, IFormatProvider format)
        {
            if (IsReal(value))
            {
                value = Math.Round(value, Decimals, MidpointRounding.AwayFromZero);
                if (value == 0)
                    value = 0;
            }

            return value.ToString("0.###", format);
        }

        /// <summary>The real readings summarized; the standard deviation is the sample one (n - 1).</summary>
        public static Summary Summarize(double[] y, int count)
        {
            var summary = new Summary {Min = double.NaN, Max = double.NaN, Mean = double.NaN, Last = double.NaN};

            // Welford's running mean and variance
            double mean = 0, squares = 0;
            for (int i = 0; i < count; i++)
            {
                var value = y[i];
                if (!IsReal(value))
                    continue;

                summary.Count++;
                if (summary.Count == 1)
                {
                    summary.Min = summary.Max = value;
                }
                else
                {
                    summary.Min = Math.Min(summary.Min, value);
                    summary.Max = Math.Max(summary.Max, value);
                }

                var delta = value - mean;
                mean += delta / summary.Count;
                squares += delta * (value - mean);
                summary.Last = value;
            }

            if (summary.Count > 0)
                summary.Mean = mean;
            summary.StdDev = summary.Count > 1 ? Math.Sqrt(squares / (summary.Count - 1)) : 0;
            return summary;
        }
    }
}
