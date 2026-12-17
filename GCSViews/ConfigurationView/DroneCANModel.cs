﻿using System;
using System.Collections.Concurrent;
using DroneCAN;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public class DroneCANModel
    {
        public byte ID { get; set; }
        public string Name { get; set; } = "?";
        public string Mode { get; set; }
        public string Health { get; set; }
        public TimeSpan Uptime { get; set; }
        public string HardwareVersion { get; set; }
        public string SoftwareVersion { get; set; }
        public ulong SoftwareCRC { get; set; }
        public DroneCAN.DroneCAN.uavcan_protocol_GetNodeInfo_res RawMsg { get; set; }
        public string HardwareUID { get; set; }
        public ushort VSC { get; set; }

        /// <summary>When it last said how it is, which it does once a second.</summary>
        public DateTime LastHeard { get; set; } = DateTime.Now;

        /// <summary>The newer firmware there is for it, or null.</summary>
        public string NewFirmware { get; set; }

        /// <summary>The counters of each of its CAN interfaces, and those of its transfers, where it sends them.</summary>
        public ConcurrentDictionary<byte, DroneCAN.DroneCAN.dronecan_protocol_CanStats> CanStats { get; } =
            new ConcurrentDictionary<byte, DroneCAN.DroneCAN.dronecan_protocol_CanStats>();

        public DroneCAN.DroneCAN.dronecan_protocol_Stats Stats { get; set; }
    }
}