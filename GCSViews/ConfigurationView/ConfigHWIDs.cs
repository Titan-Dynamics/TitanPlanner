using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Setup's HW ID page: the sensors the vehicle has found, by the IDs it keeps of them, with what each is and where it is
    /// connected, in a table. An ID is copied by pressing it, and all of them from the right-click menu.
    /// </summary>
    public class ConfigHWIDs : MyUserControl, IActivate
    {
        private readonly SettingsTable _table = new SettingsTable
            {RowHeight = Look.RowHeight, EmptyText = "The vehicle has found no sensors."};

        private List<(string Param, string Sensor, uint Id)> _devices = new List<(string, string, uint)>();

        public ConfigHWIDs()
        {
            Name = "ConfigHWIDs";
            Size = new System.Drawing.Size(856, 496);

            _table.AddColumn("Sensor", 160, 30).AddColumn("Device", 150, 25).AddColumn("Bus", 100, 15).AddColumn("Address", 90, 15)
                .AddColumn("ID", 150, 15);
            _table.ContextMenuStrip = new ContextMenuStrip();
            _table.ContextMenuStrip.Items.Add("Copy All", null, (sender, e) => CopyAll());

            // the table is as wide as the page, and scrolls where it is higher, or the page is too narrow for it
            var host = new Panel {Dock = DockStyle.Fill, AutoScroll = true};
            host.Controls.Add(_table);
            host.ClientSizeChanged += (sender, e) => _table.Width = Math.Max(_table.LeastWidth, host.ClientSize.Width);
            Controls.Add(host);
            Disposed += (sender, e) => _table.ContextMenuStrip?.Dispose();
        }

        public void Activate()
        {
            // an ID of 0 is of a sensor that isn't there
            _devices = MainV2.comPort.MAV.param.ToArray().Where(a => a.Value > 0)
                .Select(a => (a.Name, Sensor: DeviceIdText.SensorOf(a.Name), Id: (uint) a.Value)).Where(a => a.Sensor != null)
                .OrderBy(a => a.Sensor.Value.Place).ThenBy(a => a.Name)
                .Select(a => (a.Name, a.Sensor.Value.Name, a.Id)).ToList();

            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            _table.ClearRows();
            foreach (var (param, sensor, id) in _devices)
            {
                _table.AddRow(
                    new ValueCell(() => sensor) {Strong = true, ToolTip = Cell.Description(param, firmware)},
                    DeviceIdText.TypeOf(param, id), DeviceIdText.BusOf(id), DeviceIdText.AddressOf(id),
                    new ValueCell(() => id.ToString()) {Dim = true, Copies = true});
            }

            _table.LayOut();
            _table.Height = _table.FullHeight;
        }

        // as a spreadsheet takes it, with the parameters the IDs are in
        private void CopyAll()
        {
            var rows = _devices.Select(a => string.Join("\t", a.Param, a.Sensor, DeviceIdText.TypeOf(a.Param, a.Id), DeviceIdText.BusOf(a.Id),
                DeviceIdText.AddressOf(a.Id), a.Id)).ToList();
            rows.Insert(0, "Parameter\tSensor\tDevice\tBus\tAddress\tID");
            try
            {
                Clipboard.SetText(string.Join(Environment.NewLine, rows));
            }
            catch (ExternalException)
            {
                // another program has the clipboard
            }
        }
    }
}