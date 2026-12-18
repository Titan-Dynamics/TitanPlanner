using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls.PreFlight
{
    /// <summary>
    /// The FLY screen's PreFlight tab: the checks to go through before a flight, a row each with what it reads and a tick, over
    /// how many are done. One with a condition ticks itself as the vehicle meets it; the others are ticked by hand. Each is in
    /// its own colors (the checklist editor's), made readable on the theme. The designer's panel and its group boxes are left
    /// unused, and its Edit button is a cell.
    /// </summary>
    public partial class CheckListControl : UserControl
    {
        public List<CheckListItem> CheckListItems = new List<CheckListItem>();

        public string configfile = Settings.GetUserDataDirectory() + "checklist.xml";

        public string configfiledefault = Settings.GetRunningDirectory() + "checklistDefault.xml";

        private readonly CardPage _page = new CardPage {Tight = true, MostWidth = int.MaxValue};
        private readonly SettingsTable _table = new SettingsTable {RowHeight = Look.RowHeight, EmptyText = "No checks"};
        private readonly CellRow _head;

        // those ticked by hand, until Clear Ticks
        private readonly HashSet<CheckListItem> _ticked = new HashSet<CheckListItem>();

        // the checks the table has rows for, and whether it is to have them again
        private List<CheckListItem> _shown = new List<CheckListItem>();
        private bool _redraw = true;

        public CheckListControl()
        {
            InitializeComponent();

            try
            {
                CheckListItem.defaultsrc = MainV2.comPort.MAV.cs;

                LoadConfig();
            }
            catch
            {
                Console.WriteLine("Failed to read CheckList config file " + configfile);
            }

            panel1.Visible = false;
            var edit = Cell.Of(BUT_edit, 0, "Add, change and remove the checks");
            edit.VisibleWhen = () => MainV2.DisplayConfiguration.displayPreFlightTabEdit;
            var clear = Cell.Button("Clear Ticks", () =>
            {
                _ticked.Clear();
                Invalidate(true);
            });
            clear.ToolTip = "Untick the checks ticked by hand, for the next flight";
            clear.EnabledWhen = () => _ticked.Count > 0;
            // how many are done at the left, and the buttons at the right
            _head = new CellRow(new ValueCell(Summary) {Live = true, Left = true}, clear, edit);

            _table.AddColumn("Check", 200, 60).AddColumn("Reads", 120, 40)
                .AddColumn("", 44, 0, TextFormatFlags.HorizontalCenter, kept: true);

            _page.Add(_head, 0);
            _page.Add(_table, 8);
            Controls.Add(_page);
            _page.BringToFront();

            timer1.Start();
        }

        /// <summary>Has the checks drawn again, also where there are as many as before.</summary>
        internal void Redraw()
        {
            lock (CheckListItems)
                _redraw = true;
        }

        /// <summary>A row for each check, made again where the checks have changed.</summary>
        public void Draw()
        {
            lock (CheckListItems)
            {
                if (!_redraw && CheckListItems.SequenceEqual(_shown))
                    return;
                _redraw = false;
                _shown = CheckListItems.ToList();
            }

            _ticked.IntersectWith(_shown);
            _table.ClearRows();
            foreach (var item in _shown)
            {
                var check = item;
                // one with a condition is ticked by it, and not by hand
                var tick = Cell.Tick(() => Done(check), on =>
                {
                    if (check.ConditionType != CheckListItem.Conditional.NONE)
                        return;
                    if (on)
                        _ticked.Add(check);
                    else
                        _ticked.Remove(check);
                    Invalidate(true);
                });
                _table.AddRow(new ValueCell(() => check.Description) {Ink = () => InkOf(check)},
                    new ValueCell(() => Reads(check)) {Ink = () => InkOf(check)}, tick);
            }

            _table.LayOut();
            CardPage.LayOutAround(_table);
        }

        // ticked by its condition, or by hand where it has none
        private bool Done(CheckListItem check)
        {
            if (check.ConditionType == CheckListItem.Conditional.NONE)
                return _ticked.Contains(check);
            try
            {
                return check.checkCond(check);
            }
            catch
            {
                // what it reads isn't there now
                return false;
            }
        }

        private static string Reads(CheckListItem check)
        {
            try
            {
                return check.DisplayText();
            }
            catch
            {
                return "";
            }
        }

        // in the check's own colors, done or not, as its editor has them, readable on the theme as small text is
        private Color InkOf(CheckListItem check)
        {
            var color = Done(check) ? check._TrueColor : check._FalseColor;
            return color.IsEmpty || color.A == 0 ? Look.Ink : DashboardTiles.ReadableOn(color, Look.Page, 4.5);
        }

        private string Summary()
        {
            var shown = _shown;
            if (shown.Count == 0)
                return "";
            int done = shown.Count(Done);
            return done == shown.Count ? "All " + shown.Count + " done" : done + " of " + shown.Count + " done";
        }

        public void LoadConfig()
        {
            string loadfile = configfile;

            if (!File.Exists(configfile))
            {
                if (!File.Exists(configfiledefault))
                {
                    return;
                }
                else
                {
                    loadfile = configfiledefault;
                }
            }

            System.Xml.Serialization.XmlSerializer reader =
                new System.Xml.Serialization.XmlSerializer(typeof(List<CheckListItem>),
                    new Type[] { typeof(CheckListItem) });

            using (StreamReader sr = new StreamReader(loadfile))
            {
                CheckListItems = (List<CheckListItem>)reader.Deserialize(sr);
            }

            Redraw();
        }

        public void SaveConfig()
        {
            // save config
            System.Xml.Serialization.XmlSerializer writer =
                new System.Xml.Serialization.XmlSerializer(typeof(List<CheckListItem>),
                    new Type[] { typeof(CheckListItem), typeof(Color) });

            using (StreamWriter sw = new StreamWriter(configfile))
            {
                lock (CheckListItems)
                {
                    writer.Serialize(sw, CheckListItems);
                }
            }
        }

        private void BUT_edit_Click(object sender, EventArgs e)
        {
            CheckListEditor form = new CheckListEditor(this);
            form.Show();
            Redraw();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            // the vehicle shown now, which another can have become
            CheckListItem.defaultsrc = MainV2.comPort.MAV.cs;
            Draw();
            _head.Invalidate();
            _table.Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            timer1.Enabled = Visible;
        }

        private void CheckListControl_Load(object sender, EventArgs e)
        {
        }
    }
}
