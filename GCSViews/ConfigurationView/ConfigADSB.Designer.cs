namespace MissionPlanner.GCSViews.ConfigurationView
{
   partial class ConfigADSB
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
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(ConfigADSB));
            this.txt_acreg = new System.Windows.Forms.TextBox();
            this.txt_flid = new System.Windows.Forms.TextBox();
            this.label1 = new System.Windows.Forms.Label();
            this.label2 = new System.Windows.Forms.Label();
            this.but_saveacreg = new MissionPlanner.Controls.MyButton();
            this.but_saveflid = new MissionPlanner.Controls.MyButton();
            this.SuspendLayout();
            // 
            // txt_acreg
            // 
            resources.ApplyResources(this.txt_acreg, "txt_acreg");
            this.txt_acreg.Name = "txt_acreg";
            // 
            // txt_flid
            // 
            resources.ApplyResources(this.txt_flid, "txt_flid");
            this.txt_flid.Name = "txt_flid";
            // 
            // label1
            // 
            resources.ApplyResources(this.label1, "label1");
            this.label1.Name = "label1";
            // 
            // label2
            // 
            resources.ApplyResources(this.label2, "label2");
            this.label2.Name = "label2";
            // 
            // but_saveacreg
            // 
            resources.ApplyResources(this.but_saveacreg, "but_saveacreg");
            this.but_saveacreg.Name = "but_saveacreg";
            this.but_saveacreg.UseVisualStyleBackColor = true;
            this.but_saveacreg.Click += new System.EventHandler(this.but_saveacreg_Click);
            // 
            // but_saveflid
            // 
            resources.ApplyResources(this.but_saveflid, "but_saveflid");
            this.but_saveflid.Name = "but_saveflid";
            this.but_saveflid.UseVisualStyleBackColor = true;
            this.but_saveflid.Click += new System.EventHandler(this.but_saveflid_Click);
            // 
            // ConfigADSB
            // 
            resources.ApplyResources(this, "$this");
            this.Name = "ConfigADSB";
            this.ResumeLayout(false);

      }

      #endregion

        private System.Windows.Forms.TextBox txt_acreg;
        private System.Windows.Forms.TextBox txt_flid;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.Label label2;
        private Controls.MyButton but_saveacreg;
        private Controls.MyButton but_saveflid;
    }
}
