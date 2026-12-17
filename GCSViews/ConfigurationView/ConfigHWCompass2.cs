using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using log4net;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Setup's Compass page: the compasses in the order the vehicle uses them, which is set here, and their calibration. For
    /// vehicles with COMPASS_PRIO1_ID; the rest have <see cref="ConfigHWCompass"/>.
    /// </summary>
    public partial class ConfigHWCompass2 : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // how many the vehicle uses
        private const int Used = 3;

        private List<CompassDeviceInfo> list = new List<CompassDeviceInfo>();

        // the order the vehicle started with, as compass IDs. It takes up another one when it is rebooted, and doesn't calibrate
        // until then.
        private int[] _started;

        private bool rebootrequired => _started != null && !_started.SequenceEqual(Order);

        // how many of the order's parameters are on their way to the vehicle, and whether it didn't take one
        private int _writing;
        private bool _failed;

        public class CompassDeviceInfo : DeviceInfo
        {
            // the vehicle keeps what it has of a compass under the place it had when it started; -1 for one it has nothing of
            private readonly int _place;

            public CompassDeviceInfo(int index, string ParamName, uint id) : base(index, ParamName, id)
            {
                _place = Enumerable.Range(0, Used).Where(a => Param(a, "DEV_ID")?.Value == id).DefaultIfEmpty(-1).First();
            }

            // by its older name, where the first compass has no number, or its newer one
            private static MAVLink.MAVLinkParam Param(int place, string what, string axis = "")
            {
                if (place < 0)
                    return null;
                var number = place == 0 ? "" : (place + 1).ToString();
                var older = what == "EXTERN" && place == 0 ? "COMPASS_EXTERNAL" : "COMPASS_" + what + number + axis;
                return MainV2.comPort.MAV.param[new[] {older, "COMPASS" + (place + 1) + "_" + what + axis}];
            }

            /// <summary>The parameters with which compass is in each place, or with something else the vehicle has of it.</summary>
            public static IEnumerable<string> Names(string what = "DEV_ID", string axis = "")
            {
                return Enumerable.Range(0, Used).Select(a => Param(a, what, axis)?.Name).Where(a => a != null);
            }

            public string OrientName => Param(_place, "ORIENT")?.Name;

            /// <summary>The orientation chosen for it, while it is on its way to the vehicle.</summary>
            public int? Turned { get; set; }

            /// <summary>Its orientation, as one of the parameter's options.</summary>
            public int? Orient => Turned ?? (Param(_place, "ORIENT") is MAVLink.MAVLinkParam param ? (int) Math.Round(param.Value) : (int?) null);

            /// <summary>Whether it is outside the autopilot, or null where the vehicle doesn't say.</summary>
            public bool? External => Param(_place, "EXTERN") is MAVLink.MAVLinkParam param ? param.Value > 0 : (bool?) null;

            /// <summary>Whether it has offsets, as a calibrated one has, or null where the vehicle doesn't say.</summary>
            public bool? Calibrated
            {
                get
                {
                    var offsets = new[] {"_X", "_Y", "_Z"}.Select(a => Param(_place, "OFS", a)).ToList();
                    return offsets.Contains(null) ? (bool?) null : offsets.Any(a => a.Value != 0);
                }
            }

            /// <summary>In the order, but not found by the vehicle.</summary>
            public bool Missing { get; set; }

            private bool OnCan => BusType == "UAVCAN";

            /// <summary>What it is: its chip, or which of its DroneCAN node's it is.</summary>
            public string Sensor => !OnCan ? int.TryParse(DevType, out _) ? "Type " + DevType : DevType
                : DevType == "SENSOR_ID#1" ? "DroneCAN compass" : DevType.Replace("SENSOR_ID#", "DroneCAN compass ");

            /// <summary>What it is connected to.</summary>
            public string Connection => (OnCan ? "CAN" : BusType) + " bus " + Bus + (OnCan ? ", node " : ", address ") + Address;
        }

        public ConfigHWCompass2()
        {
            Name = "ConfigHWCompass2";
            BuildPage();
        }

        public void Activate()
        {
            if (_started == null)
                _started = Order;
            // laid out once
            _page.SuspendLayout();
            ReadCompasses();
            foreach (var surface in _surfaces)
                surface.ReadParams();
            _page.ResumeLayout();
            _calibration.Listen();
            _timer.Start();
        }

        public void Deactivate()
        {
            _timer.Stop();
            _calibration.StopListening();

            if ((rebootrequired || _calibration.NeedsReboot) && MainV2.comPort.BaseStream?.IsOpen == true)
                _calibration.AskToReboot();
        }

        /// <summary>The order the vehicle has been given.</summary>
        private static int[] Order => Enumerable.Range(0, Used).Select(a => (int) (MainV2.comPort.MAV.param[OrderName(a)]?.Value ?? 0)).ToArray();

        private static string OrderName(int place)
        {
            return "COMPASS_PRIO" + (place + 1) + "_ID";
        }

        private void ReadCompasses()
        {
            // a copy, as it changes while the vehicle saves what came of a calibration
            var param = MainV2.comPort.MAV.param.ToArray();

            // COMPASS_DEV_ID get a list of all connected devices
            list = param.Where(a => a.Name.StartsWith("COMPASS") && a.Name.Contains("DEV_ID") && a.Value != 0)
                .Select((a, b) => new CompassDeviceInfo(b, a.Name, (uint) a.Value))
                .OrderBy((a) => a.ParamName).ToList();

            // COMPASS_PRIO get a list of all prios
            var prio = param.Where(a => a.Name.StartsWith("COMPASS_PRIO") && a.Value != 0)
                .Select((a, b) => new CompassDeviceInfo(b, a.Name, (uint)a.Value))
                .OrderBy((a) => a.ParamName).ToList();

            // mark missing
            prio.ForEach(a => a.Missing = !list.Any(b => b.DevID == a.DevID));

            //filter list removing prio dups from the list
            list = list.Where(a => !prio.Any(b => b.DevID == a.DevID)).ToList();

            // insert prios at the top
            list.InsertRange(0, prio);

            ShowCompasses();
        }

        private void Move(int place, int by)
        {
            var item = list[place];
            list.Remove(item);
            list.Insert(place + by, item);
            FollowTo(place + by, by);
            UpdateFirst3();
        }

        private void RemoveMissing()
        {
            list.RemoveAll(a => a.Missing);
            ShowCompasses();
            UpdateFirst3();
        }

        private void UpdateFirst3()
        {
            for (int i = 0; i < Used; i++)
            {
                if (!MainV2.comPort.MAV.param.ContainsKey(OrderName(i)))
                    continue;

                _writing++;
                // a place without a compass is cleared
                ParamWriteQueue.Write(OrderName(i), i < list.Count ? list[i].DevID : 0, ok =>
                {
                    _failed |= !ok;
                    if (--_writing > 0 || IsDisposed)
                        return;

                    // as the vehicle has them
                    if (_failed)
                        ReadCompasses();
                    _failed = false;
                    ShowNotices();
                });
            }
        }

        private void Start()
        {
            if (rebootrequired)
                _calibration.AskToReboot();
            else
                _calibration.Start();
        }

        // what a compass has goes by its place in the vehicle's order, so it is written where the compass is now
        private async void Turn(CompassDeviceInfo compass, int to)
        {
            compass.Turned = to;
            try
            {
                await ReadIfMoved();
            }
            catch (Exception ex)
            {
                log.Error(ex);
                compass.Turned = null;
                _table.LayOut();
                CustomMessageBox.Show(Strings.ErrorCommunicating, Strings.ERROR);
                return;
            }

            compass = list.FirstOrDefault(a => a.DevID == compass.DevID);
            if (compass?.OrientName == null)
                return;
            compass.Turned = to;
            ParamWriteQueue.Write(compass.OrientName, to, ok =>
            {
                compass.Turned = null;
                _table.LayOut();
            });
        }

        /// <summary>
        /// Asks the vehicle which compass is in each place, as it can have been rebooted into another order since its parameters
        /// were read, and then for what it has of each.
        /// </summary>
        private async Task ReadIfMoved()
        {
            var port = MainV2.comPort;
            uint sysid = port.sysidcurrent;
            byte compid = (byte) port.compidcurrent;

            async Task<bool> Changed(IEnumerable<string> names)
            {
                bool changed = false;
                foreach (var name in names)
                {
                    var was = port.MAV.param[name].Value;
                    changed |= await port.GetParamAsync(sysid, compid, name).ConfigureAwait(true) != (float) was;
                }

                return changed;
            }

            if (!await Changed(CompassDeviceInfo.Names().ToList()))
                return;
            await Changed(CompassDeviceInfo.Names("ORIENT").Concat(CompassDeviceInfo.Names("EXTERN"))
                .Concat(new[] {"_X", "_Y", "_Z"}.SelectMany(a => CompassDeviceInfo.Names("OFS", a))).ToList());
            if (!IsDisposed)
                ReadCompasses();
        }

        private async void AfterCalibration()
        {
            try
            {
                await ReadIfMoved();
            }
            catch (Exception ex)
            {
                // shown as they were
                log.Error(ex);
            }

            // the vehicle takes one that is missing out of the order as it starts to calibrate
            if (!IsDisposed && _writing == 0)
                ReadCompasses();
        }
    }
}
