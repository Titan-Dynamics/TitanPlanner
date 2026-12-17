using log4net;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>The parameters ArduPilot has for some ready-made frames, to load one's: a card on a <see cref="CardPage"/>.</summary>
    public partial class DefaultSettings : UserControl, IActivate, ICardRow
    {
        private static readonly ILog log =
            LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        List<GitHubContent.FileInfo> paramfiles;

        public event EventHandler OnChange;

        private readonly SettingsCard _card;

        public DefaultSettings()
        {
            InitializeComponent();

            // its fields are cells of the card
            _card = new SettingsCard(null, textBox1.Text) {Dock = DockStyle.Fill};
            _card.Add("Frame", Cell.Of(CMB_paramfiles), Cell.Of(BUT_paramfileload));
            Controls.Clear();
            Controls.Add(_card);
        }

        public string Title
        {
            get { return _card.Title; }
            set { _card.Title = value; }
        }

        public int HeightFor(int width)
        {
            return _card.HeightFor(width);
        }

        public void Activate()
        {
            CMB_paramfiles.Enabled = false;
            BUT_paramfileload.Enabled = false;

            UpdateDefaultList();
        }

        void UpdateDefaultList()
        {
            Task.Run(delegate ()
            {
                try
                {
                    if (paramfiles == null)
                    {
                        paramfiles = GitHubContent.GetDirContent("ArduPilot", "ardupilot", "/Tools/Frame_params/", ".param");
                    }

                    if (!this.IsHandleCreated || this.IsDisposed)
                        return;

                    this.BeginInvoke((Action)delegate
                   {
                       CMB_paramfiles.DataSource = paramfiles.ToArray();
                       CMB_paramfiles.DisplayMember = "name";
                       CMB_paramfiles.Enabled = true;
                       BUT_paramfileload.Enabled = true;
                   });
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            });
        }

        private void BUT_paramfileload_Click(object sender, EventArgs e)
        {
            string filepath = Settings.GetUserDataDirectory() + CMB_paramfiles.Text;

            if (CMB_paramfiles.SelectedValue == null)
            {
                CustomMessageBox.Show("Please select an option first");
                return;
            }

            try
            {
                byte[] data = GitHubContent.GetFileContent("ArduPilot", "ardupilot",
                    ((GitHubContent.FileInfo)CMB_paramfiles.SelectedValue).path);

                File.WriteAllBytes(filepath, data);

                var param2 = Utilities.ParamFile.loadParamFile(filepath);

                Form paramCompareForm = new ParamCompare(null, MainV2.comPort.MAV.param, param2);

                ThemeManager.ApplyThemeTo(paramCompareForm);
                if (paramCompareForm.ShowDialog() == DialogResult.OK)
                {
                    CustomMessageBox.Show("The parameters are loaded.", "Loaded");
                }

                if (OnChange != null)
                {
                    OnChange(null, null);
                    return;
                }

                this.Activate();
            }
            catch (Exception ex)
            {
                log.Error(ex);
                CustomMessageBox.Show("The frame's parameters couldn't be loaded: " + ex.Message, Strings.ERROR);
            }
        }

        private void ConfigDefaultSettings_Load(object sender, EventArgs e)
        {
            Activate();
        }
    }
}