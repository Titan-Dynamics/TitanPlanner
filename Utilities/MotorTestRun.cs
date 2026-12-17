using System;
using System.Collections.Generic;
using System.Linq;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Which motors a test is spinning. The autopilot runs a test by itself (MAV_CMD_DO_MOTOR_TEST) and doesn't say how it
    /// goes, so this goes by what it was told, and when. One motor spins for the test's time; started while others do, it
    /// takes them with it, as they go on until its time is up. A test in order spins one motor after another, each for the
    /// time, with half of that between them.
    /// </summary>
    public sealed class MotorTestRun
    {
        private readonly List<int> _together = new List<int>();
        private DateTime _start;
        private double _seconds;
        private int _inOrder;

        /// <summary>A motor was started.</summary>
        public void Start(int motor, double seconds, DateTime now)
        {
            var others = Spinning(now).Where(a => a != motor).ToList();
            _together.Clear();
            _together.AddRange(others);
            _together.Add(motor);
            _start = now;
            _seconds = seconds;
            _inOrder = 0;
        }

        /// <summary>A test of all motors, from the first on, was started.</summary>
        public void StartInOrder(int motors, double seconds, DateTime now)
        {
            _together.Clear();
            _start = now;
            _seconds = seconds;
            _inOrder = motors;
        }

        /// <summary>All were stopped.</summary>
        public void Stop()
        {
            _together.Clear();
            _inOrder = 0;
        }

        /// <summary>Whether a test goes on, if only between two of its motors.</summary>
        public bool IsRunning(DateTime now)
        {
            double gone = (now - _start).TotalSeconds;
            return _inOrder > 0 ? gone < (_inOrder * 1.5 - 0.5) * _seconds : _together.Count > 0 && gone < _seconds;
        }

        /// <summary>Whether the test that goes on is one in order.</summary>
        public bool IsInOrder(DateTime now)
        {
            return _inOrder > 0 && IsRunning(now);
        }

        /// <summary>The motors that spin now, by their place in the order, from 1.</summary>
        public IReadOnlyList<int> Spinning(DateTime now)
        {
            if (!IsRunning(now))
                return new int[0];
            if (_inOrder == 0)
                return _together.ToArray();

            double turn = (now - _start).TotalSeconds / (1.5 * _seconds);
            return turn - Math.Floor(turn) < 1 / 1.5 ? new[] {(int) Math.Floor(turn) + 1} : new int[0];
        }
    }
}
