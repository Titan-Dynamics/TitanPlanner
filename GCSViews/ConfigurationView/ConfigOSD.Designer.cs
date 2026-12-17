namespace MissionPlanner.GCSViews.ConfigurationView
{
    partial class ConfigOSD
    {
        /// <summary> 
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary> 
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Component Designer generated code

        /// <summary> 
        /// Required method for Designer support - do not modify 
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.osdUserControl = new MissionPlanner.Controls.Osd.OsdScreens();
            this.btnOsd56ItemsSetup = new MissionPlanner.Controls.SecondaryButton();
            this.btnRefreshParameters = new MissionPlanner.Controls.SecondaryButton();
            this.btnDiscardChanges = new MissionPlanner.Controls.SecondaryButton();
            this.cbAutoWriteOnLeave = new System.Windows.Forms.CheckBox();
            this.btnWrite = new MissionPlanner.Controls.MyButton();
            this.SuspendLayout();
            // 
            // osdUserControl
            // 
            this.osdUserControl.CaptionProvider = null;
            this.osdUserControl.Dock = System.Windows.Forms.DockStyle.Fill;
            this.osdUserControl.Location = new System.Drawing.Point(0, 0);
            this.osdUserControl.Name = "osdUserControl";
            this.osdUserControl.Size = new System.Drawing.Size(1147, 823);
            this.osdUserControl.TabIndex = 0;
            // 
            // btnOsd56ItemsSetup
            // 
            this.btnOsd56ItemsSetup.Name = "btnOsd56ItemsSetup";
            this.btnOsd56ItemsSetup.TabIndex = 4;
            this.btnOsd56ItemsSetup.Text = "Screen 5 and 6 Parameters";
            this.btnOsd56ItemsSetup.UseVisualStyleBackColor = true;
            // 
            // btnRefreshParameters
            // 
            this.btnRefreshParameters.Name = "btnRefreshParameters";
            this.btnRefreshParameters.TabIndex = 3;
            this.btnRefreshParameters.Text = "Refresh";
            this.btnRefreshParameters.UseVisualStyleBackColor = true;
            // 
            // btnDiscardChanges
            // 
            this.btnDiscardChanges.Name = "btnDiscardChanges";
            this.btnDiscardChanges.TabIndex = 2;
            this.btnDiscardChanges.Text = "Discard Changes";
            this.btnDiscardChanges.UseVisualStyleBackColor = true;
            // 
            // cbAutoWriteOnLeave
            // 
            this.cbAutoWriteOnLeave.AutoSize = true;
            this.cbAutoWriteOnLeave.Checked = true;
            this.cbAutoWriteOnLeave.CheckState = System.Windows.Forms.CheckState.Checked;
            this.cbAutoWriteOnLeave.Name = "cbAutoWriteOnLeave";
            this.cbAutoWriteOnLeave.TabIndex = 1;
            this.cbAutoWriteOnLeave.Text = "Write changes when leaving the page";
            this.cbAutoWriteOnLeave.UseVisualStyleBackColor = true;
            // 
            // btnWrite
            // 
            this.btnWrite.Name = "btnWrite";
            this.btnWrite.TabIndex = 0;
            this.btnWrite.Text = "Write";
            this.btnWrite.UseVisualStyleBackColor = true;
            // 
            // ConfigOSD
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.Controls.Add(this.osdUserControl);
            this.Name = "ConfigOSD";
            this.Size = new System.Drawing.Size(1147, 823);
            this.ResumeLayout(false);

        }

        #endregion

        private MissionPlanner.Controls.Osd.OsdScreens osdUserControl;
        private MissionPlanner.Controls.MyButton btnWrite;
        private System.Windows.Forms.CheckBox cbAutoWriteOnLeave;
        private MissionPlanner.Controls.SecondaryButton btnDiscardChanges;
        private MissionPlanner.Controls.SecondaryButton btnRefreshParameters;
        private MissionPlanner.Controls.SecondaryButton btnOsd56ItemsSetup;
    }
}
