using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using MissionPlanner.Plugin;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    public partial class PluginUI : CardWindow
    {
        public PluginUI()
        {
            InitializeComponent();
            BuildWindow();
            PopulateGridView();
        }

        private void BuildWindow()
        {
            dgvPlugins.Columns.Insert(pluginEnabled.Index, new DataGridViewTextBoxColumn
                {Name = "pluginState", HeaderText = "State", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells});
            pluginName.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            pluginName.MinimumWidth = 120;
            dgvPlugins.RowHeadersVisible = false;
            dgvPlugins.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            var look = TableLook.Of(dgvPlugins);
            look.EmptyText = () => "There are no plugins";
            look.Column(pluginDll).Dim = true;

            Page.Add(new CardText("Plugins are read from the plugins folder as the planner starts.", 9.5F, dim: true), 0);
            if (Plugin.PluginLoader.bRestartRequired)
                Page.Add(new CardWarning {Mild = true, Text = "Restart the planner for the plugins that were turned on or off."}, 8);
            Page.Add(new ControlRow(dgvPlugins, 340), 10);
            Page.FillsDown = true;
            var save = (ButtonCell) Cell.Of(bSave, 110);
            save.Tone = ButtonTone.Main;
            SetUp(760, Cell.Of(but_errors), save);
            int errors = PluginLoader.ErrorInfo.Count;
            but_errors.Visible = errors > 0;
            Say(errors == 0 ? "" : errors == 1 ? "One plugin couldn't be read" : errors + " plugins couldn't be read");
        }

        private void PopulateGridView()
        {
            string path = Settings.GetRunningDirectory() + "plugins" +
                          Path.DirectorySeparatorChar;

            dgvPlugins.Rows.Clear();
            //First iterate through loaded plugins.
            foreach (Plugin.Plugin p in Plugin.PluginLoader.Plugins)
            {
                int rowindex = dgvPlugins.Rows.Add();
                var row = dgvPlugins.Rows[rowindex];
                row.Cells["pluginName"].Value = p.Name;
                row.Cells["pluginAuthor"].Value = p.Author;
                row.Cells["pluginVersion"].Value = p.Version;
                row.Cells["pluginDll"].Value = p.FileName.ToLower();
                bool bEnabled = !Plugin.PluginLoader.DisabledPluginNames.Contains(p.FileName, StringComparer.OrdinalIgnoreCase);
                row.Cells["pluginEnabled"].Value = bEnabled;
                row.Cells["pluginState"].Value = bEnabled ? "Running" : "Runs until the restart";
            }

            //Go through names from config.xml, but do not display the ones that are loaded (Those are already displayed from previous iterate)
            foreach (String s in Plugin.PluginLoader.DisabledPluginNames)
            {
                //Iterate through loaded plugins, so do not add disabled but loaded plugins
                bool isLoaded = false;

                foreach (Plugin.Plugin p in Plugin.PluginLoader.Plugins)
                    if (p.FileName.ToLower().Contains(s)) isLoaded = true;

                if (File.Exists(path + s) && !isLoaded)
                {
                    int rowindex = dgvPlugins.Rows.Add();
                    var row = dgvPlugins.Rows[rowindex];
                    // what it is called isn't known until it is loaded
                    row.Cells["pluginName"].Value = Path.GetFileNameWithoutExtension(s);
                    row.Cells["pluginState"].Value = "Off";
                    row.Cells["pluginDll"].Value = s;
                    row.Cells["pluginEnabled"].Value = false;
                }
            }
        }

        //Update the <DisabledPlugins> settings in config.xml
        private void UpdateDisabledPlugins()
        {
            Plugin.PluginLoader.DisabledPluginNames.Clear();
            foreach (DataGridViewRow r in dgvPlugins.Rows)
                if (!(Boolean)(r.Cells["pluginEnabled"].Value))
                    Plugin.PluginLoader.DisabledPluginNames.Add(r.Cells["pluginDll"].Value.ToString().ToLower());

            if (Plugin.PluginLoader.DisabledPluginNames.Count > 0)
                Settings.Instance.SetList("DisabledPlugins", Plugin.PluginLoader.DisabledPluginNames);
            else
                Settings.Instance.Remove("DisabledPlugins");
        }

        private void bSave_Click(object sender, EventArgs e)
        {
            var before = Plugin.PluginLoader.DisabledPluginNames.ToList();
            UpdateDisabledPlugins();
            if (before.Union(Plugin.PluginLoader.DisabledPluginNames, StringComparer.OrdinalIgnoreCase).Count() != before.Count ||
                before.Count != Plugin.PluginLoader.DisabledPluginNames.Count)
                Plugin.PluginLoader.bRestartRequired = true;
            this.Close();
        }

        private void but_errors_Click(object sender, EventArgs e)
        {
            var msg = PluginLoader.ErrorInfo.Aggregate("", (s, pair) => s + pair.Value + "\n");
            if (msg == "")
                CustomMessageBox.Show("No Errors", "Errors");
            else
                CustomMessageBox.Show(msg, "Errors");
        }
    }
}
