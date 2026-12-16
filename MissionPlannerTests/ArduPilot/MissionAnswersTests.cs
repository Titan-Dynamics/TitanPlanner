using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.ArduPilot.Tests
{
    /// <summary>
    /// Requests for the mission, the fence and the rally points sharing a link, as they do while connecting: each takes its
    /// own answer, whatever comes before it and whoever reads it.
    /// </summary>
    [TestClass]
    public class MissionAnswersTests
    {
        static byte[] Packet(MAVLink.MAVLINK_MSG_ID id, object message)
        {
            return new MAVLink.MavlinkParse().GenerateMAVLinkPacket20(id, message, false, 1, 1);
        }

        static byte[] Heartbeat()
        {
            return Packet(MAVLink.MAVLINK_MSG_ID.HEARTBEAT, new MAVLink.mavlink_heartbeat_t
            {
                type = (byte) MAVLink.MAV_TYPE.FIXED_WING,
                autopilot = (byte) MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA,
                mavlink_version = 3
            });
        }

        static byte[] Item(ushort seq, MAVLink.MAV_CMD command, double lat, MAVLink.MAV_MISSION_TYPE type)
        {
            return Packet(MAVLink.MAVLINK_MSG_ID.MISSION_ITEM_INT, new MAVLink.mavlink_mission_item_int_t
            {
                seq = seq, command = (ushort) command, x = (int) Math.Round(lat * 1e7), y = -1180000000, z = 100,
                target_system = (byte) MAVLinkInterface.gcssysid,
                target_component = (byte) MAVLink.MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER,
                mission_type = (byte) type
            });
        }

        static byte[] Count(ushort count, MAVLink.MAV_MISSION_TYPE type)
        {
            return Packet(MAVLink.MAVLINK_MSG_ID.MISSION_COUNT, new MAVLink.mavlink_mission_count_t
            {
                count = count,
                target_system = (byte) MAVLinkInterface.gcssysid,
                target_component = (byte) MAVLink.MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER,
                mission_type = (byte) type
            });
        }

        static void OnLink(Action<MAVLinkInterface, FlightRecordTests.FeedSerial> run)
        {
            using (var port = new MAVLinkInterface())
            {
                var serial = new FlightRecordTests.FeedSerial();
                port.BaseStream = serial;
                port.printbps = false;
                serial.Feed(Heartbeat());
                port.readPacket();
                run(port, serial);
            }
        }

        [TestMethod]
        public void HomeIsNotARallyPointOfItsNumber()
        {
            OnLink((port, serial) =>
            {
                serial.Feed(Item(0, MAVLink.MAV_CMD.RALLY_POINT, 34.1775301, MAVLink.MAV_MISSION_TYPE.RALLY));
                serial.Feed(Item(0, MAVLink.MAV_CMD.WAYPOINT, 34.2, MAVLink.MAV_MISSION_TYPE.MISSION));

                var home = port.getWP(1, 1, 0);

                Assert.AreEqual((ushort) MAVLink.MAV_CMD.WAYPOINT, home.id);
                Assert.AreEqual(34.2, home.lat, 1e-6);
            });
        }

        [TestMethod]
        public void ACountIsItsOwnLists()
        {
            OnLink((port, serial) =>
            {
                serial.Feed(Count(12, MAVLink.MAV_MISSION_TYPE.MISSION));
                serial.Feed(Count(3, MAVLink.MAV_MISSION_TYPE.FENCE));
                serial.Feed(Count(4, MAVLink.MAV_MISSION_TYPE.RALLY));

                Assert.AreEqual(4, port.getWPCount(1, 1, MAVLink.MAV_MISSION_TYPE.RALLY));
            });
        }

        [TestMethod]
        public void EndingASubscriptionLeavesAnothersToTheSameMessage()
        {
            OnLink((port, serial) =>
            {
                var heard = new List<string>();

                int Listen(string name) => port.SubscribeToPacketType(MAVLink.MAVLINK_MSG_ID.HEARTBEAT, m =>
                {
                    heard.Add(name);
                    return true;
                }, 1, 1);

                int first = Listen("first"), second = Listen("second");
                Assert.AreNotEqual(first, second);

                port.UnSubscribeToPacketType(second);
                serial.Feed(Heartbeat());
                port.readPacket();
                CollectionAssert.AreEqual(new[] {"first"}, heard);

                port.UnSubscribeToPacketType(first);
                serial.Feed(Heartbeat());
                port.readPacket();
                Assert.AreEqual(1, heard.Count);
            });
        }
    }
}
