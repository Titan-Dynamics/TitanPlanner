using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigFrameClassType : MyUserControl, IActivate
    {
        private motor_frame_class work_frame_class;
        private motor_frame_type work_frame_type;

        // a quadplane's are the same, under names of its own
        private readonly string _classParam = MainV2.comPort.MAV.param.ContainsKey("Q_FRAME_CLASS") ? "Q_FRAME_CLASS" : "FRAME_CLASS";
        private readonly string _typeParam = MainV2.comPort.MAV.param.ContainsKey("Q_FRAME_CLASS") ? "Q_FRAME_TYPE" : "FRAME_TYPE";

        // writes on their way to the vehicle
        private int _writing;

        public ConfigFrameClassType()
        {
            Name = "ConfigFrameClassType";
            BuildPage();
            // before it shows, so its tiles are laid out once
            if (HasFrame)
                ReadFrame();
        }

        private bool HasFrame => MainV2.comPort.MAV.param.ContainsKey(_classParam) && MainV2.comPort.MAV.param.ContainsKey(_typeParam);

        public void Activate()
        {
            Enabled = HasFrame;
            if (!Enabled)
                return;

            // it can have changed elsewhere
            ReadFrame();
            this.LogInfoFormat("Existing Class: {0} Type: {1}", work_frame_class, work_frame_type);
        }

        // what the vehicle has
        private void ReadFrame()
        {
            work_frame_class = (motor_frame_class) (int) Math.Round(MainV2.comPort.MAV.param[_classParam].Value);
            work_frame_type = (motor_frame_type) (int) Math.Round(MainV2.comPort.MAV.param[_typeParam].Value);
            ShowFrame();
        }

        // the type stays as it is, and the page says so where the class has none like it
        private void DoClass(motor_frame_class frame_class)
        {
            work_frame_class = frame_class;
            ShowFrame();
            SetFrameParam(work_frame_class, work_frame_type);
        }

        private void DoType(motor_frame_type frame_type)
        {
            work_frame_type = frame_type;
            ShowFrame();
            SetFrameParam(work_frame_class, work_frame_type);
        }

        private void SetFrameParam(motor_frame_class frame_class, motor_frame_type frame_type)
        {
            // one that fails is reported, and the page shows what the vehicle has after the last
            void Done(bool ok)
            {
                if (--_writing == 0 && !IsDisposed)
                    ReadFrame();
            }

            _writing += 2;
            ParamWriteQueue.Write(_classParam, (int) frame_class, Done);
            ParamWriteQueue.Write(_typeParam, (int) frame_type, Done);
        }
    }
}
