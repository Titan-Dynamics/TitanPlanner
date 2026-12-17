using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using OSDConfigurator.Models;

namespace MissionPlanner.Controls.Osd
{
    /// <summary>
    /// Settings of the OSD, a row each: what it is called, its value and what it does. A value is turned on and off, picked from
    /// a list (<see cref="DropList"/>), or typed, with arrows at its end to step it.
    /// </summary>
    internal sealed class OsdSettingTable : OsdTable
    {
        private const int SettingName = 0, SettingValue = 1, About = 2;
        private const int StepperRoom = 22;
        // narrower than this there is only room for the values
        private const int RoomForAbout = 440;

        // a held arrow goes on stepping
        private readonly Timer _repeat = new Timer();
        private readonly List<(IOSDSetting Setting, OsdParameter Is)> _rows = new List<(IOSDSetting, OsdParameter)>();
        private (int Row, int By) _stepping;
        private Point _pointer;

        public OsdSettingTable(string heading, IEnumerable<IOSDSetting> settings) : base(SettingValue)
        {
            Add(heading, 130, 30);
            Add("Value", 110, 22);
            Add("What it does", 100, 70);
            Columns[SettingName].ReadOnly = Columns[About].ReadOnly = true;
            _repeat.Tick += (s, e) =>
            {
                _repeat.Interval = 50;
                Step(_stepping.Row, _stepping.By);
            };
            Fill(heading, settings);
        }

        /// <summary>Has other settings, under another heading.</summary>
        public void Fill(string heading, IEnumerable<IOSDSetting> settings)
        {
            EndEdit();
            foreach (var (setting, _) in _rows)
                setting.Updated -= Updated;
            _rows.Clear();
            _rows.AddRange(settings.Select(a => (a, OsdParameter.Of(a.Name))));
            foreach (var (setting, _) in _rows)
                setting.Updated += Updated;

            Columns[SettingName].HeaderText = heading;
            RowCount = _rows.Count;
            LeaveRow();
            Invalidate();
        }

        private void Updated(IOSDSetting setting)
        {
            Invalidate();
        }

        // none is the current one until it is gone to: the one picked is an item's
        private void LeaveRow()
        {
            if (!ContainsFocus)
                CurrentCell = null;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            LogStyle.Post(this, LeaveRow);
        }

        protected override void OnLeave(EventArgs e)
        {
            base.OnLeave(e);
            LogStyle.Post(this, LeaveRow);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            if (Columns.Count > About)
                Columns[About].Visible = Width >= RoomForAbout;
            base.OnSizeChanged(e);
        }

        #region Values

        private string TextOf(int row)
        {
            var (setting, info) = _rows[row];
            if (info.Bits.Count > 0)
            {
                var on = info.Bits.Where(a => ((long) setting.Value >> a.Key & 1) == 1).Select(a => a.Value).ToList();
                return on.Count == 0 ? "None" : string.Join(", ", on);
            }

            var chosen = info.Choices.FirstOrDefault(a => a.Key == setting.Value).Value;
            return chosen ?? setting.Value.ToString(CultureInfo.InvariantCulture);
        }

        private void Step(int row, int by)
        {
            if (row < 0 || row >= _rows.Count)
                return;

            var (setting, info) = _rows[row];
            // a voltage in tenths, where how much isn't documented
            double step = info.Step ?? (setting.Value % 1 != 0 ? 0.1 : 1);
            setting.Value = Math.Round(info.Within(setting.Value + by * step), 4);
        }

        private void Open(int row)
        {
            var (setting, info) = _rows[row];
            bool bits = info.Bits.Count > 0;
            var items = (bits ? info.Bits : info.Choices).Select(a => new DropItem(a.Value, a.Key)
                {Ticked = bits ? ((long) setting.Value >> a.Key & 1) == 1 : (bool?) null});
            DropList.Open(this, GetCellDisplayRectangle(SettingValue, row, false), items, bits ? null : (object) (int) setting.Value,
                a => setting.Value = bits ? (long) setting.Value ^ 1L << (int) a.Value : (int) a.Value);
        }

        protected override void OnCellValueNeeded(DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count)
                return;

            var info = _rows[e.RowIndex].Is;
            // the rest is drawn here
            e.Value = e.ColumnIndex == SettingName ? info.Name
                : e.ColumnIndex == SettingValue && info.IsNumber ? TextOf(e.RowIndex) : "";
        }

        protected override void OnCellValuePushed(DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count)
                return;

            var typed = (e.Value as string ?? "").Replace(',', '.');
            if (double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                _rows[e.RowIndex].Setting.Value = _rows[e.RowIndex].Is.Within(value);
        }

        protected override void OnCellBeginEdit(DataGridViewCellCancelEventArgs e)
        {
            base.OnCellBeginEdit(e);
            e.Cancel |= !_rows[e.RowIndex].Is.IsNumber;
        }

        protected override void OnCellToolTipTextNeeded(DataGridViewCellToolTipTextNeededEventArgs e)
        {
            base.OnCellToolTipTextNeeded(e);
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count)
                return;
            var (setting, info) = _rows[e.RowIndex];
            e.ToolTipText = e.ColumnIndex == About ? Wrapped(info.About) : e.ColumnIndex == SettingName ? setting.Name : "";
        }

        #endregion

        #region Mouse and keys

        // the part of a value's cell its arrows are in
        private static Rectangle SteppersOf(Rectangle cell)
        {
            return new Rectangle(cell.Right - StepperRoom, cell.Y, StepperRoom - 4, cell.Height - 1);
        }

        protected override void OnCellMouseMove(DataGridViewCellMouseEventArgs e)
        {
            base.OnCellMouseMove(e);
            _pointer = e.ColumnIndex == SettingValue ? e.Location : new Point(-1, -1);
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count || e.ColumnIndex != SettingValue)
                return;

            bool number = _rows[e.RowIndex].Is.IsNumber;
            Cursor = !number ? Cursors.Hand : e.X < Columns[SettingValue].Width - StepperRoom ? Cursors.IBeam : Cursors.Hand;
            if (number)
                InvalidateCell(e.ColumnIndex, e.RowIndex);
        }

        protected override void Press(int row, int column, Point at)
        {
            if (column != SettingValue)
                return;

            var (setting, info) = _rows[row];
            if (info.IsTick)
                setting.Value = setting.Value > 0 ? 0 : 1;
            else if (!info.IsNumber)
                LogStyle.Post(this, () => Open(row));
            else if (at.X < Columns[SettingValue].Width - StepperRoom)
                LogStyle.Post(this, () => BeginEdit(true));
            else
            {
                _stepping = (row, at.Y < RowTemplate.Height / 2 ? 1 : -1);
                Step(row, _stepping.By);
                _repeat.Interval = 400;
                _repeat.Start();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _repeat.Stop();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
                _repeat.Stop();
        }

        protected override bool Key(int row, Keys key)
        {
            var (setting, info) = _rows[row];
            if (info.IsNumber)
            {
                if (key != Keys.Enter)
                    return false;
                BeginEdit(true);
                return true;
            }

            if (key != Keys.Space && key != Keys.Enter && key != Keys.F4 && key != (Keys.Alt | Keys.Down))
                return false;
            if (info.IsTick)
                setting.Value = setting.Value > 0 ? 0 : 1;
            else
                Open(row);
            return true;
        }

        #endregion

        protected override void PaintOver(Graphics g, Rectangle cell, int row, int column)
        {
            if (column == SettingName || row >= _rows.Count)
                return;

            var (setting, info) = _rows[row];
            var back = BackOf(row);
            if (column == About)
            {
                Look.DrawText(g, info.About, Look.Text, Look.Dim(back), cell);
                return;
            }

            bool lit = row == HoverRow || row == CurrentRowIndex;
            if (info.IsTick)
            {
                DrawTick(g, cell, setting.Value > 0, back);
            }
            else if (!info.IsNumber)
            {
                Look.DrawText(g, TextOf(row), Look.Text, Look.Ink, new Rectangle(cell.X, cell.Y, cell.Width - Look.ArrowRoom + 4, cell.Height));
                Look.DrawListArrow(g, cell, back, lit);
            }
            else if (row == HoverRow && _pointer.X >= 0)
            {
                bool over = _pointer.X >= cell.Width - StepperRoom, up = _pointer.Y < cell.Height / 2;
                Look.DrawSteppers(g, SteppersOf(cell), back, over && up, over && !up);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _repeat.Dispose();
                foreach (var (setting, _) in _rows)
                    setting.Updated -= Updated;
            }

            base.Dispose(disposing);
        }
    }
}
