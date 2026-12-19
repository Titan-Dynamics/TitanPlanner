using System;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Turning a motor the other way from the autopilot, as ArduPilot does it. An output's bit in SERVO_BLH_RVMASK has the
    /// autopilot send that output's ESC DShot's reverse command (21) every second while it is disarmed, from when it starts,
    /// so a change takes a reboot. That takes the output on DShot (a vehicle's motors by their PWM type, any output by
    /// SERVO_BLH_MASK with SERVO_BLH_OTYPE) and the autopilot's DShot commands on (SERVO_DSHOT_ESC). The ESC doesn't save
    /// it: one that has been told to keeps turning the other way until it is powered off.
    /// </summary>
    public static class MotorReversal
    {
        public const string Mask = "SERVO_BLH_RVMASK", Commands = "SERVO_DSHOT_ESC";

        /// <summary>SERVO_DSHOT_ESC's BLHeli32/Kiss/AM32: the commands, in the DShot timing that None has.</summary>
        public const int CommandsOn = 1;

        /// <summary>Whether the vehicle's firmware can reverse its ESCs.</summary>
        public static bool Can(Func<string, double?> param)
        {
            return param(Mask) != null;
        }

        /// <summary>Whether an output, from 1, is set to be reversed.</summary>
        public static bool IsReversed(Func<string, double?> param, int servo)
        {
            return Has(param(Mask), servo);
        }

        /// <summary>A mask with an output's bit set or cleared, as the vehicle takes it.</summary>
        public static double With(double mask, int servo, bool reversed)
        {
            uint bits = Bits(mask), bit = 1u << (servo - 1);
            return unchecked((int) (reversed ? bits | bit : bits & ~bit));
        }

        /// <summary>Whether the autopilot sends ESCs DShot commands.</summary>
        public static bool CommandsAreOn(Func<string, double?> param)
        {
            return (param(Commands) ?? 0) != 0;
        }

        /// <summary>Whether an output, from 1, sends DShot.</summary>
        /// <param name="motor">Whether it is one of the vehicle's motors, which go by their PWM type.</param>
        /// <param name="rover">Whether the vehicle is a rover, whose motors' PWM types are numbered apart.</param>
        public static bool OnDShot(Func<string, double?> param, int servo, bool motor, bool rover)
        {
            // the motors of a copter, a quadplane's in hover, or a rover's
            if (motor && servo > 0 && IsDShot(param("MOT_PWM_TYPE") ?? param("Q_M_PWM_TYPE"), rover ? 5 : 4))
                return true;
            return Has(param("SERVO_BLH_MASK"), servo) && IsDShot(param("SERVO_BLH_OTYPE"), 4);
        }

        // DShot150, 300, 600 and 1200, from the first
        private static bool IsDShot(double? type, int first)
        {
            return type >= first && type <= first + 3;
        }

        private static bool Has(double? mask, int servo)
        {
            return mask != null && servo >= 1 && servo <= 32 && (Bits(mask.Value) & (1u << (servo - 1))) != 0;
        }

        // the vehicle's int32, which bit 32 makes negative
        private static uint Bits(double mask)
        {
            return unchecked((uint) (long) Math.Round(mask));
        }
    }
}
