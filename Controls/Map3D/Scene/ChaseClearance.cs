using System;

namespace MissionPlanner.Controls.Scene3D
{
    /// <summary>
    /// How near the chase camera may come to the vehicle, along the ground: as far as the model's bounds reach from the point
    /// it looks at (their longest side, from there) and a margin, which also keeps the model clear of the near plane. One
    /// distance for the model, however it is turned or the camera goes round it.
    /// </summary>
    public static class ChaseClearance
    {
        /// <summary>The margin: this share of the reach, and no less than <see cref="MinMargin"/> m.</summary>
        public const double MarginShare = 0.15, MinMargin = 0.2;

        /// <summary>The least distance for bounds from least to greatest corner, in meters as drawn, about the model's origin.</summary>
        public static double Least(double[] lo, double[] hi)
        {
            double reach = 0;
            for (int i = 0; i < 3; i++)
                reach = Math.Max(reach, Math.Max(Math.Abs(lo[i]), Math.Abs(hi[i])));
            return reach + Math.Max(MinMargin, MarginShare * reach);
        }
    }
}
