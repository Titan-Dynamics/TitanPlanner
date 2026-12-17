using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    public class MavlinkComboBox : ComboBox
    {
        public new event EventHandler SelectedIndexChanged;

        [System.ComponentModel.Browsable(true)]
        public string ParamName { get; set; }


        Control _control;
        Type _source;
        List<KeyValuePair<int, string>> _source2;
        string paramname2 = "";

        // how many writes are on their way
        private int _writing;

        public Control SubControl
        {
            get { return _control; }
            set { _control = value; }
        }

        [System.ComponentModel.Browsable(true)]
        public event EventHandler ValueUpdated;

        /// <summary>
        /// Write through ParamWriteQueue instead of blocking the UI thread until the vehicle confirms.
        /// </summary>
        [System.ComponentModel.Browsable(true)]
        public bool WriteInBackground { get; set; }

        /// <summary>
        /// With WriteInBackground, hold the write until no delayed write has been made for this many ms.
        /// </summary>
        [System.ComponentModel.Browsable(true)]
        public int BackgroundWriteDelay { get; set; }

        public MavlinkComboBox()
        {
            this.Enabled = false;
            this.DropDownStyle = ComboBoxStyle.DropDownList;
            // fills several times as fast (ThemeManager.SpeedUpDropDowns), for those made as a page shows
            this.IntegralHeight = false;
            this.MaxDropDownItems = 30;
        }

        public void setup(string[] paramnames, MAVLink.MAVLinkParamList paramlist)
        {
            base.SelectedIndexChanged -= MavlinkComboBox_SelectedIndexChanged;

            var paramname = paramnames.FirstOrDefault(a => paramlist.ContainsKey(a));

            if (paramname != null)
            {
                var source = ParameterMetaDataRepository.GetParameterOptionsInt(paramname, MainV2.comPort.MAV.cs.firmware.ToString());

                _source2 = source;

                this.BeginUpdate();
                this.DisplayMember = "Value";
                this.ValueMember = "Key";
                this.DataSource = source;
                this.EndUpdate();

                this.ParamName = paramname;
                this.Name = paramname;

                this.Enabled = true;
                this.Visible = true;

                enableControl(true);

                var item = paramlist[paramname];

                // Round rather than truncate: REAL32 param round-trips can yield e.g. 28.9999996 for 29,
                // and (int) would floor that to 28, selecting the wrong option (e.g. Gripper instead of LandingGear).
                this.SelectedValue = (int)Math.Round(paramlist[paramname].Value);
            }
            else
            {

            }

            base.SelectedIndexChanged += new EventHandler(MavlinkComboBox_SelectedIndexChanged);
        }

        public void setup(List<KeyValuePair<int, string>> source, string paramname, MAVLink.MAVLinkParamList paramlist)
        {
            base.SelectedIndexChanged -= MavlinkComboBox_SelectedIndexChanged;

            _source2 = source;

            this.BeginUpdate();
            this.DisplayMember = "Value";
            this.ValueMember = "Key";
            this.DataSource = source;
            this.EndUpdate();

            this.ParamName = paramname;
            this.Name = paramname;

            if (paramlist.ContainsKey(paramname))
            {
                this.Enabled = true;
                this.Visible = true;

                enableControl(true);

                var item = paramlist[paramname];

                // Round rather than truncate: REAL32 param round-trips can yield e.g. 28.9999996 for 29,
                // and (int) would floor that to 28, selecting the wrong option (e.g. Gripper instead of LandingGear).
                this.SelectedValue = (int)Math.Round(paramlist[paramname].Value);
            }

            base.SelectedIndexChanged += new EventHandler(MavlinkComboBox_SelectedIndexChanged);
        }


        public void setup(Type source, string paramname, MAVLink.MAVLinkParamList paramlist)
        //, string paramname2 = "", Control enabledisable = null)
        {
            base.SelectedIndexChanged -= MavlinkComboBox_SelectedIndexChanged;

            _source = source;

            this.BeginUpdate();
            this.DataSource = Enum.GetNames(source);
            this.EndUpdate();

            this.ParamName = paramname;
            this.Name = paramname;

            if (paramlist.ContainsKey(paramname))
            {
                this.Enabled = true;
                this.Visible = true;

                enableControl(true);

                this.Text = Enum.GetName(source, (Int32)Math.Round(paramlist[paramname].Value));
            }

            base.SelectedIndexChanged += new EventHandler(MavlinkComboBox_SelectedIndexChanged);
        }

        void enableControl(bool enable)
        {
            if (_control != null)
                _control.Enabled = enable;
        }

        // back to what the vehicle has, as it didn't take another
        private void ShowParam()
        {
            var param = MainV2.comPort.MAV.param[ParamName];
            if (param == null)
                return;
            base.SelectedIndexChanged -= MavlinkComboBox_SelectedIndexChanged;
            if (_source != null)
                this.Text = Enum.GetName(_source, (Int32)Math.Round(param.Value));
            else
                this.SelectedValue = (int)Math.Round(param.Value);
            base.SelectedIndexChanged += MavlinkComboBox_SelectedIndexChanged;
        }

        void MavlinkComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (this.SelectedIndexChanged != null)
                this.SelectedIndexChanged(sender, e);

            if (WriteInBackground && ValueUpdated == null && (_source != null || _source2 != null))
            {
                float value;
                try
                {
                    value = _source != null
                        ? (float)(Int32)Enum.Parse(_source, this.Text)
                        : (float)(int)this.SelectedValue;
                }
                catch
                {
                    CustomMessageBox.Show(String.Format(Strings.ErrorSetValueFailed, ParamName), Strings.ERROR);
                    return;
                }

                _writing++;
                ParamWriteQueue.Write(ParamName, value, ok =>
                {
                    _writing--;
                    if (!ok && _writing == 0 && !IsDisposed)
                        ShowParam();
                }, BackgroundWriteDelay);
                if (paramname2 != "")
                    ParamWriteQueue.Write(paramname2, value > 0 ? 1 : 0, null, BackgroundWriteDelay);
                return;
            }

            if (_source != null)
            {
                try
                {
                    if (ValueUpdated != null)
                    {
                        ValueUpdated(this,
                            new MAVLinkParamChanged(ParamName, (float)(Int32)Enum.Parse(_source, this.Text)));
                        return;
                    }

                    if (!MainV2.comPort.setParam(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, ParamName, (float)(Int32)Enum.Parse(_source, this.Text)))
                    {
                        CustomMessageBox.Show(String.Format(Strings.ErrorSetValueFailed, ParamName), Strings.ERROR);
                    }

                    if (paramname2 != "")
                    {
                        if (
                            !MainV2.comPort.setParam(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, paramname2,
                                (float)(Int32)Enum.Parse(_source, this.Text) > 0 ? 1 : 0))
                        {
                            CustomMessageBox.Show(String.Format(Strings.ErrorSetValueFailed, paramname2), Strings.ERROR);
                        }
                    }
                }
                catch
                {
                    CustomMessageBox.Show(String.Format(Strings.ErrorSetValueFailed, ParamName), Strings.ERROR);
                }
            }
            else if (_source2 != null)
            {
                try
                {
                    if (ValueUpdated != null)
                    {
                        ValueUpdated(this,
                            new MAVLinkParamChanged(ParamName, (float)(int)((MavlinkComboBox)sender).SelectedValue));
                        return;
                    }

                    if (!MainV2.comPort.setParam(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, ParamName, (float)(int)((MavlinkComboBox)sender).SelectedValue))
                    {
                        CustomMessageBox.Show("Set " + ParamName + " Failed!", Strings.ERROR);
                    }

                    if (paramname2 != "")
                    {
                        if (
                            !MainV2.comPort.setParam(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, paramname2,
                                (float)(int)((MavlinkComboBox)sender).SelectedValue > 0 ? 1 : 0))
                        {
                            CustomMessageBox.Show("Set " + paramname2 + " Failed!", Strings.ERROR);
                        }
                    }
                }
                catch
                {
                    CustomMessageBox.Show("Set " + ParamName + " Failed!", Strings.ERROR);
                }
            }
        }
    }
}