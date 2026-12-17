using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Writes parameters the vehicle doesn't list, by name. ArduPilot takes a PARAM_SET for any parameter it has storage
    /// for, listed or not: any _ENABLE at 0 (OSD2_ENABLE, Q_ENABLE, every one of them) only hides the rest of its group
    /// from the list. One it has no storage for it refuses, with PARAM_ERROR on newer firmware and silence on older: the
    /// parameters of an object it hasn't set up, which some enables set up a loop later (Q_ENABLE's motors and
    /// controllers, disarmed) and others only at the next boot (a backend chosen at startup, such as a battery monitor's
    /// after BATT2_MONITOR). What one pass writes can bring others into being, so the passes repeat while they write
    /// something.
    /// </summary>
    public static class ParamWriteByName
    {
        public const int MaxPasses = 5;
        // a write's answers: the attempts at the unanswered ones, the wait for answers after each round of sends, the
        // gap between sends so a slow link isn't flooded, and the pause before a later pass for enabled objects to set up
        private const int Attempts = 3;
        private const int AnswerWaitMs = 1500;
        private const int SendGapMs = 20;
        private const int PassPauseMs = 500;

        public class BatchResult
        {
            /// <summary>Parameters the vehicle answered with their value.</summary>
            public readonly HashSet<string> Written = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>Parameters the vehicle has but refused to set (read-only).</summary>
            public readonly HashSet<string> Denied = new HashSet<string>(StringComparer.Ordinal);
        }

        public class Outcome
        {
            public readonly List<string> Written = new List<string>();
            public readonly List<string> Denied = new List<string>();

            /// <summary>Parameters the vehicle still doesn't have.</summary>
            public readonly List<string> Missing = new List<string>();

            /// <summary>The values that were to be written, by name.</summary>
            public readonly Dictionary<string, double> Values = new Dictionary<string, double>(StringComparer.Ordinal);

            public bool Canceled;
        }

        /// <summary>
        /// Writes the values in passes, each sending what is left (enables first, as Write Params does), until a pass
        /// writes nothing, nothing is left, or <see cref="MaxPasses"/>.
        /// </summary>
        /// <param name="writeBatch">Writes a pass's values, given the pass number from 1.</param>
        public static Outcome Run(IDictionary<string, double> values,
            Func<IList<KeyValuePair<string, double>>, int, BatchResult> writeBatch, Func<bool> canceled = null)
        {
            var outcome = new Outcome();
            foreach (var item in values)
                outcome.Values[item.Key] = item.Value;
            var left = new Dictionary<string, double>(values, StringComparer.Ordinal);

            for (var pass = 1; pass <= MaxPasses && left.Count > 0; pass++)
            {
                if (canceled != null && canceled())
                {
                    outcome.Canceled = true;
                    break;
                }

                var names = left.Keys.ToList();
                names.SortENABLE();
                var batch = names.Select(a => new KeyValuePair<string, double>(a, left[a])).ToList();

                var result = writeBatch(batch, pass);

                foreach (var name in result.Denied.Where(left.ContainsKey).ToList())
                {
                    outcome.Denied.Add(name);
                    left.Remove(name);
                }

                var written = result.Written.Where(left.ContainsKey).ToList();
                foreach (var name in written)
                {
                    outcome.Written.Add(name);
                    left.Remove(name);
                }

                if (written.Count == 0)
                    break;
            }

            outcome.Missing.AddRange(left.Keys.OrderBy(a => a, StringComparer.Ordinal));
            outcome.Written.Sort(StringComparer.Ordinal);
            outcome.Denied.Sort(StringComparer.Ordinal);
            return outcome;
        }

        /// <summary>
        /// One pass over MAVLink: a PARAM_SET for each value, a few at a time, then the answers, sending again those
        /// without one. Blocks; run it off the UI thread. The connection's reader passes the answers on, and its
        /// PARAM_VALUE handling adds each written parameter to the vehicle's list.
        /// </summary>
        public static BatchResult WriteBatch(MAVLinkInterface port, uint sysid, byte compid,
            IList<KeyValuePair<string, double>> values, int pass, Func<bool> canceled)
        {
            if (pass > 1)
                Thread.Sleep(PassPauseMs);

            return Exchange(port, sysid, compid, values, a => a.Key, a => Send(port, sysid, compid, a.Key, a.Value), canceled);
        }

        /// <summary>
        /// Asks for parameters the vehicle doesn't list, as those behind an enable that has just been turned on: the same way,
        /// and each it answers is added to the vehicle's list. Blocks; run it off the UI thread.
        /// </summary>
        public static BatchResult ReadBatch(MAVLinkInterface port, uint sysid, byte compid, IList<string> names, Func<bool> canceled)
        {
            return Exchange(port, sysid, compid, names, a => a, a => port.generatePacket(MAVLink.MAVLINK_MSG_ID.PARAM_REQUEST_READ,
                new MAVLink.mavlink_param_request_read_t
                {
                    target_system = (byte)sysid,
                    target_component = compid,
                    param_id = Id(a),
                    param_index = -1
                }, sysid, compid), canceled);
        }

        private static BatchResult Exchange<T>(MAVLinkInterface port, uint sysid, byte compid, IList<T> items, Func<T, string> nameOf,
            Action<T> send, Func<bool> canceled)
        {
            var wanted = new HashSet<string>(items.Select(nameOf), StringComparer.Ordinal);
            var answered = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
            var errors = new ConcurrentDictionary<string, MAVLink.MAV_PARAM_ERROR>(StringComparer.Ordinal);

            var valueSub = port.SubscribeToPacketType(MAVLink.MAVLINK_MSG_ID.PARAM_VALUE, message =>
            {
                var name = Name(message.ToStructure<MAVLink.mavlink_param_value_t>().param_id);
                if (wanted.Contains(name))
                    answered[name] = true;
                return true;
            }, sysid, compid);
            var errorSub = port.SubscribeToPacketType(MAVLink.MAVLINK_MSG_ID.PARAM_ERROR, message =>
            {
                var error = message.ToStructure<MAVLink.mavlink_param_error_t>();
                var name = Name(error.param_id);
                if (wanted.Contains(name))
                {
                    errors[name] = (MAVLink.MAV_PARAM_ERROR)error.error;
                    answered[name] = true;
                }

                return true;
            }, sysid, compid);

            try
            {
                var pending = items.ToList();
                for (var attempt = 0; attempt < Attempts && pending.Count > 0; attempt++)
                {
                    foreach (var item in pending)
                    {
                        if (canceled())
                            break;
                        send(item);
                        Thread.Sleep(SendGapMs);
                    }

                    var waitUntil = DateTime.UtcNow.AddMilliseconds(AnswerWaitMs);
                    while (DateTime.UtcNow < waitUntil && !canceled() && pending.Any(a => !answered.ContainsKey(nameOf(a))))
                        Thread.Sleep(50);

                    pending = pending.Where(a => !answered.ContainsKey(nameOf(a))).ToList();
                    if (canceled())
                        break;
                }
            }
            finally
            {
                port.UnSubscribeToPacketType(valueSub);
                port.UnSubscribeToPacketType(errorSub);
            }

            var result = new BatchResult();
            foreach (var name in answered.Keys)
            {
                if (!errors.TryGetValue(name, out var error))
                    result.Written.Add(name);
                else if (error == MAVLink.MAV_PARAM_ERROR.PERMISSION_DENIED)
                    result.Denied.Add(name);
                // any other error (does not exist) leaves it missing
            }

            return result;
        }

        private static byte[] Id(string name)
        {
            var id = new byte[16];
            Encoding.ASCII.GetBytes(name, 0, Math.Min(name.Length, id.Length), id, 0);
            return id;
        }

        private static void Send(MAVLinkInterface port, uint sysid, byte compid, string name, double value)
        {
            // ArduPilot reads every value as a float and stores it in the parameter's own type
            var req = new MAVLink.mavlink_param_set_t
            {
                target_system = (byte)sysid,
                target_component = compid,
                param_id = Id(name),
                param_value = (float)value,
                param_type = (byte)MAVLink.MAV_PARAM_TYPE.REAL32
            };

            port.generatePacket(MAVLink.MAVLINK_MSG_ID.PARAM_SET, req, sysid, compid);
        }

        private static string Name(byte[] id)
        {
            var text = Encoding.ASCII.GetString(id);
            var end = text.IndexOf('\0');
            return end < 0 ? text : text.Substring(0, end);
        }
    }
}
