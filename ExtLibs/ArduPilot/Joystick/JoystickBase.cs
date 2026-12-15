using log4net;
using MissionPlanner.ArduPilot;
using MissionPlanner.Utilities;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace MissionPlanner.Joystick
{
    public abstract class JoystickBase: IDisposable
    {
        protected static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        protected IMyJoystickState state;
        public bool enabled = false;
        bool[] buttonpressed = new bool[128];
        public string name;
        public bool elevons = false;

        public static PlatformID pid = Environment.OSVersion.Platform;

        public bool manual_control = false;

        string joystickconfigbutton = "joystickbuttons.xml";
        string joystickconfigaxis = "joystickaxis.xml";

        // set to default midpoint
        protected int hat1 = 65535/2;
        protected int hat2 = 65535/2;
        int custom0 = 65535/2;
        int custom1 = 65535/2;


        //no need for finalizer...
        //~Joystick()
        //{
        //    Dispose(false);
        //}

        private Func<MAVLinkInterface> _Interface;

        private Action _LostAction;

        protected SynchronizationContext _context;

        protected MAVLinkInterface Interface
        {
            get { return _Interface(); }
        }

        public Action LostAction
        {
            get { if(_LostAction != null) return _LostAction; return delegate () { }; }
            set { _LostAction = value; }
        }

        public JoystickBase(Func<MAVLinkInterface> currentInterface)
        {
            this._Interface = currentInterface;

            this._context = SynchronizationContext.Current;
            if (_context == null)
            {
                _context = new SynchronizationContext();
            }

            for (int a = 0; a < JoyButtons.Length; a++)
                JoyButtons[a].buttonno = -1;

            if (currentInterface() == null)
                return;

            // the joystick last enabled, for the vehicle connected (else the configuration saved last)
            var device = Settings.Instance["joystick_name"] ?? "";
            LoadConfig(DefaultConfigType(Interface, device), device);

            _LostAction = new Action(delegate
            {
                _context.Send(delegate
                {
                    CustomMessageBox.Show("Lost Joystick", "Lost Joystick");
                }, null);
            });
        }

        // A configuration belongs to a vehicle type and a joystick: "joystickaxis" + type + "-" + joystick + ".xml" and
        // its "joystickbuttons" twin. Files without the joystick are from before, one per type, and are read for a
        // joystick that has none of its own.

        /// <summary>
        /// The vehicle types with a configuration of their own, and "" for every other.
        /// </summary>
        public static readonly string[] ConfigTypes =
        {
            Firmwares.ArduPlane.ToString(), Firmwares.ArduCopter2.ToString(), Firmwares.ArduRover.ToString(), ""
        };

        // the vehicle type last saved for, used while no vehicle is connected
        private const string ConfigTypeSetting = "joystick_config_type";

        /// <summary>
        /// The vehicle type this configuration is for (one of ConfigTypes) and the joystick it is for: what it was
        /// loaded as and what Save writes.
        /// </summary>
        public string ConfigType { get; private set; } = "";

        public string ConfigDevice { get; private set; } = "";

        /// <summary>
        /// A vehicle type's name for people.
        /// </summary>
        public static string ConfigTypeName(string type)
        {
            if (type == Firmwares.ArduPlane.ToString())
                return "Plane";
            if (type == Firmwares.ArduCopter2.ToString())
                return "Copter";
            if (type == Firmwares.ArduRover.ToString())
                return "Rover";
            return "Other vehicles";
        }

        public static string ConfigTypeFor(Firmwares firmware)
        {
            var type = firmware.ToString();
            return ConfigTypes.Contains(type) ? type : "";
        }

        /// <summary>
        /// The connected vehicle's configuration type, or null with none connected (a vehicle's type reads Copter until
        /// one is).
        /// </summary>
        public static string VehicleConfigType(MAVLinkInterface mav)
        {
            // and its heartbeat heard, which gives its type
            if (mav?.BaseStream == null || !mav.BaseStream.IsOpen || mav.MAV.aptype == MAVLink.MAV_TYPE.GENERIC)
                return null;
            return ConfigTypeFor(mav.MAV.cs.firmware);
        }

        /// <summary>
        /// The type to start with on a joystick: the connected vehicle's, else the type last saved for, else the type of
        /// the joystick's configuration saved last.
        /// </summary>
        public static string DefaultConfigType(MAVLinkInterface mav, string device)
        {
            var type = VehicleConfigType(mav) ?? Settings.Instance[ConfigTypeSetting];
            if (type != null && ConfigTypes.Contains(type))
                return type;
            return NewestSaved(device)?.Type ?? "";
        }

        /// <summary>
        /// A joystick's name as it is put in a file name.
        /// </summary>
        public static string ConfigFileDevice(string device)
        {
            if (string.IsNullOrEmpty(device))
                return "";
            var invalid = Path.GetInvalidFileNameChars();
            return new string(device.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        }

        /// <summary>
        /// A configuration's file name, for a vehicle type and a joystick ("" for the files from before, one per type).
        /// </summary>
        public static string ConfigFileName(string kind, string type, string device)
        {
            var name = ConfigFileDevice(device);
            return kind + type + (name == "" ? "" : "-" + name) + ".xml";
        }

        private static string ConfigFile(string kind, string type, string device)
        {
            return Path.Combine(Settings.GetUserDataDirectory(), ConfigFileName(kind, type, device));
        }

        /// <summary>
        /// Whether a vehicle type has a configuration saved for this joystick.
        /// </summary>
        public static bool ConfigSaved(string type, string device)
        {
            return File.Exists(ConfigFile("joystickaxis", type, device)) ||
                   File.Exists(ConfigFile("joystickbuttons", type, device));
        }

        /// <summary>
        /// A configuration file's vehicle type and joystick, from its name (the joystick as ConfigFileDevice puts it);
        /// null if it isn't one.
        /// </summary>
        public static (string Type, string Device)? ParseConfigFileName(string kind, string fileName)
        {
            if (!fileName.StartsWith(kind, StringComparison.OrdinalIgnoreCase) ||
                !fileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                return null;

            var rest = fileName.Substring(kind.Length, fileName.Length - kind.Length - ".xml".Length);
            var dash = rest.IndexOf('-');
            var type = dash < 0 ? rest : rest.Substring(0, dash);
            var device = dash < 0 ? "" : rest.Substring(dash + 1);
            if (!ConfigTypes.Contains(type))
                return null;
            return (type, device);
        }

        /// <summary>
        /// The configuration saved last that a joystick can start from: its own, or one from before (of any type).
        /// </summary>
        private static (string Type, string Device)? NewestSaved(string device)
        {
            try
            {
                var name = ConfigFileDevice(device);
                return Directory.GetFiles(Settings.GetUserDataDirectory(), "joystickaxis*.xml")
                    .Select(file => (File: file, Config: ParseConfigFileName("joystickaxis", Path.GetFileName(file))))
                    .Where(found => found.Config != null && (found.Config.Value.Device == "" ||
                                                             found.Config.Value.Device == name))
                    .OrderByDescending(found => File.GetLastWriteTimeUtc(found.File))
                    .Select(found => found.Config)
                    .FirstOrDefault();
            }
            catch (Exception ex)
            {
                log.Error(ex);
                return null;
            }
        }

        /// <summary>
        /// Loads a vehicle type's configuration for a joystick, which Save then writes. With none saved for that pair it
        /// reads the type's from before, else (keepIfUnsaved) keeps what it holds, so it can be saved as that type's, or
        /// else starts from the joystick's configuration saved last.
        /// </summary>
        public void LoadConfig(string type, string device, bool keepIfUnsaved = false)
        {
            type = ConfigTypes.Contains(type) ? type : "";
            device = device ?? "";

            (string Type, string Device)? source = null;
            if (ConfigSaved(type, device))
                source = (type, device);
            else if (ConfigSaved(type, ""))
                source = (type, "");
            else if (!keepIfUnsaved)
                source = NewestSaved(device);

            ConfigType = type;
            ConfigDevice = device;
            joystickconfigbutton = ConfigFile("joystickbuttons", type, device);
            joystickconfigaxis = ConfigFile("joystickaxis", type, device);

            if (source == null)
            {
                if (!keepIfUnsaved)
                    ResetConfig();
                log.Info("Joystick config for " + ConfigTypeName(type) + " on " + device + ": none saved");
                return;
            }

            var buttons = ConfigFile("joystickbuttons", source.Value.Type, source.Value.Device);
            var axes = ConfigFile("joystickaxis", source.Value.Type, source.Value.Device);
            log.Info("Loading joystick config for " + ConfigTypeName(type) + " on " + device + " from " + buttons + " " +
                     axes);

            ResetConfig();

            if (File.Exists(buttons))
            {
                try
                {
                    System.Xml.Serialization.XmlSerializer reader =
                        new System.Xml.Serialization.XmlSerializer(typeof (JoyButton[]), new Type[] {typeof (JoyButton)});

                    using (StreamReader sr = new StreamReader(buttons))
                    {
                        JoyButtons = (JoyButton[]) reader.Deserialize(sr);
                    }
                }
                catch (Exception ex)
                {
                    log.Error("Joystick button config unreadable: " + buttons, ex);
                }
            }

            if (File.Exists(axes))
            {
                try
                {
                    System.Xml.Serialization.XmlSerializer reader =
                        new System.Xml.Serialization.XmlSerializer(typeof (JoyChannel[]),
                            new Type[] {typeof (JoyChannel)});

                    using (StreamReader sr = new StreamReader(axes))
                    {
                        JoyChannels = (JoyChannel[]) reader.Deserialize(sr);
                    }
                }
                catch (Exception ex)
                {
                    log.Error("Joystick axis config unreadable: " + axes, ex);
                }
            }

            // as many as the page and the loop index, whatever the file held
            if (JoyButtons == null || JoyButtons.Length < 128)
            {
                var have = JoyButtons?.Length ?? 0;
                Array.Resize(ref JoyButtons, 128);
                for (int a = have; a < JoyButtons.Length; a++)
                    JoyButtons[a].buttonno = -1;
            }

            if (JoyChannels == null)
                JoyChannels = new JoyChannel[20];
            Array.Resize(ref JoyChannels, 20);
        }

        // nothing assigned
        private void ResetConfig()
        {
            JoyChannels = new JoyChannel[20];
            JoyButtons = new JoyButton[128];
            for (int a = 0; a < JoyButtons.Length; a++)
                JoyButtons[a].buttonno = -1;
        }

        /// <summary>
        /// Loads this configuration again from its files.
        /// </summary>
        public void loadconfig()
        {
            LoadConfig(ConfigType, ConfigDevice);
        }

        public void saveconfig()
        {
            log.Info("Saving joystick config files " + joystickconfigbutton + " " + joystickconfigaxis);

            WriteConfig(joystickconfigbutton,
                new System.Xml.Serialization.XmlSerializer(typeof (JoyButton[]), new Type[] {typeof (JoyButton)}),
                JoyButtons);
            WriteConfig(joystickconfigaxis,
                new System.Xml.Serialization.XmlSerializer(typeof (JoyChannel[]), new Type[] {typeof (JoyChannel)}),
                JoyChannels);

            // opened with no vehicle connected, the page starts with this type
            Settings.Instance[ConfigTypeSetting] = ConfigType;
        }

        // written beside the file first, so a write cut short leaves the saved configuration as it was
        private static void WriteConfig(string file, System.Xml.Serialization.XmlSerializer writer, object config)
        {
            var temp = file + ".tmp";
            using (StreamWriter sw = new StreamWriter(temp))
            {
                writer.Serialize(sw, config);
            }

            File.Copy(temp, file, true);
            File.Delete(temp);
        }

        protected JoyChannel[] JoyChannels = new JoyChannel[20]; // we are base 1
        JoyButton[] JoyButtons = new JoyButton[128]; // base 0

        public abstract bool AcquireJoystick(string name);

        public static int getPressedButton(string name)
        {
            var joystick = getJoyStickByName(name);

            if (joystick == null)
                return -1;

            joystick.GetCurrentState();

            System.Threading.Thread.Sleep(500);

            var obj = joystick.GetCurrentState();

            var buttonsbefore = obj.GetButtons();

            CustomMessageBox.Show(
                "Please press the joystick button you want assigned to this function after clicking ok");

            DateTime start = DateTime.Now;

            while (start.AddSeconds(10) > DateTime.Now)
            {
                var nextstate = joystick.GetCurrentState();

                var buttons = nextstate.GetButtons();

                for (int a = 0; a < joystick.getNumButtons(); a++)
                {
                    if (buttons[a] != buttonsbefore[a])
                        return a;
                }
            }

            CustomMessageBox.Show("No valid option was detected");

            return -1;
        }

        public void setReverse(int channel, bool reverse)
        {
            JoyChannels[channel].reverse = reverse;
        }

        public void setAxis(int channel, joystickaxis axis)
        {
            JoyChannels[channel].axis = axis;
        }

        public void setExpo(int channel, int expo)
        {
            JoyChannels[channel].expo = expo;
        }

        public void setChannel(int channel, joystickaxis axis, bool reverse, int expo)
        {
            JoyChannel joy = new JoyChannel();
            joy.axis = axis;
            joy.channel = channel;
            joy.expo = expo;
            joy.reverse = reverse;

            JoyChannels[channel] = joy;
        }

        public void setChannel(JoyChannel chan)
        {
            JoyChannels[chan.channel] = chan;
        }

        public JoyChannel getChannel(int channel)
        {
            return JoyChannels[channel];
        }

        public void setButton(int arrayoffset, JoyButton buttonconfig)
        {
            JoyButtons[arrayoffset] = buttonconfig;
        }

        public JoyButton getButton(int arrayoffset)
        {
            return JoyButtons[arrayoffset];
        }

        public void changeButton(int buttonid, int newid)
        {
            JoyButtons[buttonid].buttonno = newid;
        }

        public int getHatSwitchDirection()
        {
            return (state.GetPointOfView())[0];
        }

        public abstract int getNumberPOV();

        protected int BOOL_TO_SIGN(bool input)
        {
            if (input == true)
            {
                return -1;
            }
            else
            {
                return 1;
            }
        }

        /// <summary>
        /// A joystick was enabled (start) or disabled (clearRCOverride, which every stop goes through, a joystick lost
        /// among them), on the thread that did it.
        /// </summary>
        public static event Action<JoystickBase> EnabledChanged;

        private void OnEnabledChanged()
        {
            var handlers = EnabledChanged;
            if (handlers == null)
                return;

            foreach (Action<JoystickBase> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(this);
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            }
        }

        public void clearRCOverride()
        {
            // disable it, before continuing
            this.enabled = false;
            OnEnabledChanged();

            MAVLink.mavlink_rc_channels_override_t rc = new MAVLink.mavlink_rc_channels_override_t();

            rc.target_component = Interface.MAV.compid;
            rc.target_system = (byte)(Interface.MAV.sysid);

            rc.chan1_raw = 0;
            rc.chan2_raw = 0;
            rc.chan3_raw = 0;
            rc.chan4_raw = 0;
            rc.chan5_raw = 0;
            rc.chan6_raw = 0;
            rc.chan7_raw = 0;
            rc.chan8_raw = 0;
            rc.chan9_raw = 0;
            rc.chan10_raw = 0;
            rc.chan11_raw = 0;
            rc.chan12_raw = 0;
            rc.chan13_raw = 0;
            rc.chan14_raw = 0;
            rc.chan15_raw = 0;
            rc.chan16_raw = 0;
            rc.chan17_raw = 0;
            rc.chan18_raw = 0;

            Interface.MAV.cs.rcoverridech1 = 0;
            Interface.MAV.cs.rcoverridech2 = 0;
            Interface.MAV.cs.rcoverridech3 = 0;
            Interface.MAV.cs.rcoverridech4 = 0;
            Interface.MAV.cs.rcoverridech5 = 0;
            Interface.MAV.cs.rcoverridech6 = 0;
            Interface.MAV.cs.rcoverridech7 = 0;
            Interface.MAV.cs.rcoverridech8 = 0;
            Interface.MAV.cs.rcoverridech9 = 0;
            Interface.MAV.cs.rcoverridech10 = 0;
            Interface.MAV.cs.rcoverridech11 = 0;
            Interface.MAV.cs.rcoverridech12 = 0;
            Interface.MAV.cs.rcoverridech13 = 0;
            Interface.MAV.cs.rcoverridech14 = 0;
            Interface.MAV.cs.rcoverridech15 = 0;
            Interface.MAV.cs.rcoverridech16 = 0;
            Interface.MAV.cs.rcoverridech17 = 0;
            Interface.MAV.cs.rcoverridech18 = 0;

            try
            {
                Interface.sendPacket(rc, Interface.MAV.sysid, Interface.MAV.compid);
                System.Threading.Thread.Sleep(20);
                Interface.sendPacket(rc, Interface.MAV.sysid, Interface.MAV.compid);
                System.Threading.Thread.Sleep(20);
                Interface.sendPacket(rc, Interface.MAV.sysid, Interface.MAV.compid);
                System.Threading.Thread.Sleep(20);
                Interface.sendPacket(rc, Interface.MAV.sysid, Interface.MAV.compid);
                System.Threading.Thread.Sleep(20);
                Interface.sendPacket(rc, Interface.MAV.sysid, Interface.MAV.compid);
                System.Threading.Thread.Sleep(20);
                Interface.sendPacket(rc, Interface.MAV.sysid, Interface.MAV.compid);

                Interface.sendPacket(rc, Interface.MAV.sysid, Interface.MAV.compid);
                Interface.sendPacket(rc, Interface.MAV.sysid, Interface.MAV.compid);
                Interface.sendPacket(rc, Interface.MAV.sysid, Interface.MAV.compid);
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        public void DoJoystickButtonFunction()
        {
            foreach (JoyButton but in JoyButtons)
            {
                if (but.buttonno != -1)
                {
                    getButtonState(but, but.buttonno);
                }
            }
        }

        void ProcessButtonEvent(JoyButton but, bool buttondown)
        {
            if (but.buttonno != -1)
            {
                // only do_set_relay and Button_axis0-1 uses the button up option
                if (buttondown == false)
                {
                    if (but.function != buttonfunction.Do_Set_Relay &&
                        but.function != buttonfunction.Button_axis0 &&
                        but.function != buttonfunction.Button_axis1)
                    {
                        return;
                    }
                }

                switch (but.function)
                {
                    case buttonfunction.ChangeMode:
                        string mode = but.mode;
                        if (mode != null)
                        {
                            _context.Send(delegate
                            {
                                try
                                {
                                    Interface.setMode(Interface.sysidcurrent,(byte)Interface.compidcurrent,mode);
                                }
                                catch
                                {
                                    CustomMessageBox.Show("Failed to change Modes");
                                }
                            }, null);
                        }
                        break;
                    case buttonfunction.Mount_Mode:
                        _context.Send( delegate
                        {
                            try
                            {
                                Interface.setParam(Interface.sysidcurrent,(byte)Interface.compidcurrent,"MNT_MODE", but.p1);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to change mount mode");
                            }
                        }, null);

                        break;

                    case buttonfunction.Arm:
                        _context.Send( delegate
                        {
                            try
                            {
                                Interface.doARM(Interface.sysidcurrent,(byte)Interface.compidcurrent,true);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to Arm");
                            }
                        }, null);
                        break;
                    case buttonfunction.TakeOff:
                        _context.Send( delegate
                        {
                            try
                            {
                                Interface.setMode("Guided");
                                if (Interface.MAV.cs.firmware == Firmwares.ArduCopter2)
                                {
                                    Interface.doCommand(Interface.sysidcurrent,(byte)Interface.compidcurrent,MAVLink.MAV_CMD.TAKEOFF, 0, 0, 0, 0, 0, 0, 2);
                                }
                                else
                                {
                                    Interface.doCommand(Interface.sysidcurrent,(byte)Interface.compidcurrent,MAVLink.MAV_CMD.TAKEOFF, 0, 0, 0, 0, 0, 0, 20);
                                }
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to takeoff");
                            }
                        }, null);
                        break;
                    case buttonfunction.Disarm:
                        _context.Send( delegate
                        {
                            try
                            {
                                Interface.doARM(Interface.sysidcurrent,(byte)Interface.compidcurrent,false);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to Disarm");
                            }
                        }, null);
                        break;
                    case buttonfunction.Do_Set_Relay:
                        _context.Send( delegate
                        {
                            try
                            {
                                int number = (int) but.p1;
                                int state = buttondown == true ? 1 : 0;
                                Interface.doCommand(Interface.sysidcurrent,(byte)Interface.compidcurrent,MAVLink.MAV_CMD.DO_SET_RELAY, number, state, 0, 0, 0, 0, 0);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to DO_SET_RELAY");
                            }
                        }, null);
                        break;
                    case buttonfunction.Digicam_Control:
                        Interface.setDigicamControl(true);
                        break;
                    case buttonfunction.Do_Repeat_Relay:
                        _context.Send( delegate
                        {
                            try
                            {
                                int relaynumber = (int) but.p1;
                                int repeat = (int) but.p2;
                                int time = (int) but.p3;
                                Interface.doCommand(Interface.sysidcurrent,(byte)Interface.compidcurrent,MAVLink.MAV_CMD.DO_REPEAT_RELAY, relaynumber, repeat, time, 0,
                                    0, 0, 0);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to DO_REPEAT_RELAY");
                            }
                        }, null);
                        break;
                    case buttonfunction.Do_Set_Servo:
                        _context.Send( delegate
                        {
                            try
                            {
                                int channel = (int) but.p1;
                                int pwm = (int) but.p2;
                                Interface.doCommand(Interface.sysidcurrent,(byte)Interface.compidcurrent,MAVLink.MAV_CMD.DO_SET_SERVO, channel, pwm, 0, 0, 0, 0, 0);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to DO_SET_SERVO");
                            }
                        }, null);
                        break;
                    case buttonfunction.Do_Repeat_Servo:
                        _context.Send( delegate
                        {
                            try
                            {
                                int channelno = (int) but.p1;
                                int pwmvalue = (int) but.p2;
                                int repeattime = (int) but.p3;
                                int delay_ms = (int) but.p4;
                                Interface.doCommand(Interface.sysidcurrent,(byte)Interface.compidcurrent,MAVLink.MAV_CMD.DO_REPEAT_SERVO, channelno, pwmvalue,
                                    repeattime, delay_ms, 0, 0, 0);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to DO_REPEAT_SERVO");
                            }
                        }, null);
                        break;
                    case buttonfunction.Toggle_Pan_Stab:
                        _context.Send( delegate
                        {
                            try
                            {
                                float current = (float) Interface.MAV.param["MNT_STAB_PAN"];
                                float newvalue = (current > 0) ? 0 : 1;
                                Interface.setParam(Interface.sysidcurrent,(byte)Interface.compidcurrent,"MNT_STAB_PAN", newvalue);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to Toggle_Pan_Stab");
                            }
                        }, null);
                        break;
                    case buttonfunction.Gimbal_pnt_track:
                        _context.Send( delegate
                        {
                            try
                            {
                                Interface.doCommandInt(Interface.sysidcurrent,(byte)Interface.compidcurrent, MAVLink.MAV_CMD.DO_SET_ROI, 0, 0, 0, 0,
                                    (int) (Interface.MAV.cs.gimballat * 1e7), (int) (Interface.MAV.cs.gimballng * 1e7),
                                    (float) Interface.MAV.cs.GimbalPoint.Alt);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to Gimbal_pnt_track");
                            }
                        }, null);
                        break;
                    case buttonfunction.Mount_Control_0:
                        _context.Send( delegate
                        {
                            try
                            {
                                Interface.setMountControl(Interface.sysidcurrent,(byte)Interface.compidcurrent,0, 0, 0, false);
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to Mount_Control_0");
                            }
                        }, null);
                        break;
                    case buttonfunction.Button_axis0:
                        _context.Send( delegate
                        {
                            try
                            {
                                int pwmmin = (int) but.p1;
                                int pwmmax = (int) but.p2;

                                if (buttondown)
                                    custom0 = pwmmax;
                                else
                                    custom0 = pwmmin;
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to Button_axis0");
                            }
                        }, null);
                        break;
                    case buttonfunction.Button_axis1:
                        _context.Send( delegate
                        {
                            try
                            {
                                int pwmmin = (int) but.p1;
                                int pwmmax = (int) but.p2;

                                if (buttondown)
                                    custom1 = pwmmax;
                                else
                                    custom1 = pwmmin;
                            }
                            catch
                            {
                                CustomMessageBox.Show("Failed to Button_axis1");
                            }
                        }, null);
                        break;
                }
            }
        }

        const int RESXu = 1024;
        const int RESXul = 1024;
        const int RESXl = 1024;
        const int RESKul = 100;
        /*

        ushort expou(ushort x, ushort k)
        {
          // k*x*x*x + (1-k)*x
          return ((ulong)x*x*x/0x10000*k/(RESXul*RESXul/0x10000) + (RESKul-k)*x+RESKul/2)/RESKul;
        }
        // expo-funktion:
        // ---------------
        // kmplot
        // f(x,k)=exp(ln(x)*k/10) ;P[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20]
        // f(x,k)=x*x*x*k/10 + x*(1-k/10) ;P[0,1,2,3,4,5,6,7,8,9,10]
        // f(x,k)=x*x*k/10 + x*(1-k/10) ;P[0,1,2,3,4,5,6,7,8,9,10]
        // f(x,k)=1+(x-1)*(x-1)*(x-1)*k/10 + (x-1)*(1-k/10) ;P[0,1,2,3,4,5,6,7,8,9,10]

        short expo(short x, short k)
        {
            if (k == 0) return x;
            short y;
            bool neg = x < 0;
            if (neg) x = -x;
            if (k < 0)
            {
                y = RESXu - expou((ushort)(RESXu - x), (ushort)-k);
            }
            else
            {
                y = expou((ushort)x, (ushort)k);
            }
            return neg ? -y : y;
        }

        */



        public abstract void UnAcquireJoyStick();

        /// <summary>
        /// Button press check with debounce
        /// </summary>
        /// <param name="buttonno"></param>
        /// <returns></returns>
        bool getButtonState(JoyButton but, int buttonno)
        {
            var buts = state.GetButtons();

            // button down
            bool ans = buts[buttonno] && !buttonpressed[buttonno]; // press check + debounce
            if (ans)
                ButtonDown(but);

            // button up
            ans = !buts[buttonno] && buttonpressed[buttonno];
            if (ans)
                ButtonUp(but);

            buttonpressed[buttonno] = buts[buttonno]; // set only this button

            return ans;
        }

        void ButtonDown(JoyButton but)
        {
            ProcessButtonEvent(but, true);
        }

        void ButtonUp(JoyButton but)
        {
            ProcessButtonEvent(but, false);
        }

        public abstract int getNumButtons();

        public joystickaxis getJoystickAxis(int channel)
        {
            try
            {
                return JoyChannels[channel].axis;
            }
            catch
            {
                return joystickaxis.None;
            }
        }

        public bool isButtonPressed(int buttonno)
        {
            if (state == null)
                return false;

            var buts = state.GetButtons();

            if (buts == null || JoyButtons[buttonno].buttonno < 0)
                return false;

            return buts[JoyButtons[buttonno].buttonno];
        }

        protected short pickchannel(int chan, joystickaxis axis, bool rev, int expo)
        {
            int min, max, trim = 0;

            if (Interface.MAV.param.Count > 0)
            {
                try
                {
                    if (Interface.MAV.param.ContainsKey("RC" + chan + "_MIN"))
                    {
                        min = (int) (float) (Interface.MAV.param["RC" + chan + "_MIN"]);
                        max = (int) (float) (Interface.MAV.param["RC" + chan + "_MAX"]);
                        trim = (int) (float) (Interface.MAV.param["RC" + chan + "_TRIM"]);
                    }
                    else
                    {
                        min = 1000;
                        max = 2000;
                        trim = 1500;
                    }
                }
                catch
                {
                    min = 1000;
                    max = 2000;
                    trim = 1500;
                }
            }
            else
            {
                min = 1000;
                max = 2000;
                trim = 1500;
            }

            if (manual_control)
            {
                min = -1000;
                max = 1000;
                trim = 0;
            }

            if (chan == 3)
            {
                trim = (min + max)/2;
                //                trim = min; // throttle
            }

            int range = Math.Abs(max - min);

            int working = 0;

            switch (axis)
            {
                case joystickaxis.None:
                    working = ushort.MaxValue/2;
                    break;
                case joystickaxis.Pass:
                    working = (int) (((float) (trim - min)/range)*ushort.MaxValue);
                    break;
                case joystickaxis.ARx:
                    working = state.ARx;
                    break;

                case joystickaxis.ARy:
                    working = state.ARy;
                    break;

                case joystickaxis.ARz:
                    working = state.ARz;
                    break;

                case joystickaxis.AX:
                    working = state.AX;
                    break;

                case joystickaxis.AY:
                    working = state.AY;
                    break;

                case joystickaxis.AZ:
                    working = state.AZ;
                    break;

                case joystickaxis.FRx:
                    working = state.FRx;
                    break;

                case joystickaxis.FRy:
                    working = state.FRy;
                    break;

                case joystickaxis.FRz:
                    working = state.FRz;
                    break;

                case joystickaxis.FX:
                    working = state.FX;
                    break;

                case joystickaxis.FY:
                    working = state.FY;
                    break;

                case joystickaxis.FZ:
                    working = state.FZ;
                    break;

                case joystickaxis.Rx:
                    working = state.Rx;
                    break;

                case joystickaxis.Ry:
                    working = state.Ry;
                    break;

                case joystickaxis.Rz:
                    working = state.Rz;
                    break;

                case joystickaxis.VRx:
                    working = state.VRx;
                    break;

                case joystickaxis.VRy:
                    working = state.VRy;
                    break;

                case joystickaxis.VRz:
                    working = state.VRz;
                    break;

                case joystickaxis.VX:
                    working = state.VX;
                    break;

                case joystickaxis.VY:
                    working = state.VY;
                    break;

                case joystickaxis.VZ:
                    working = state.VZ;
                    break;

                case joystickaxis.X:
                    working = state.X;
                    break;

                case joystickaxis.Y:
                    working = state.Y;
                    break;

                case joystickaxis.Z:
                    working = state.Z;
                    break;

                case joystickaxis.Slider1:
                    int[] slider = state.GetSlider();
                    working = slider[0];
                    break;

                case joystickaxis.Slider2:
                    int[] slider1 = state.GetSlider();
                    working = slider1[1];
                    break;

                case joystickaxis.Hatud1:
                    hat1 = (int) Constrain(hat1, 0, 65535);
                    working = hat1;
                    break;

                case joystickaxis.Hatlr2:
                    hat2 = (int) Constrain(hat2, 0, 65535);
                    working = hat2;
                    break;

                case joystickaxis.Custom1:
                    working = (int)(((float)(custom0 - min) / range) * ushort.MaxValue);
                    working = (int)Constrain(working, 0, 65535);
                    break;

                case joystickaxis.Custom2:
                    working = (int)(((float)(custom1 - min) / range) * ushort.MaxValue);
                    working = (int)Constrain(working, 0, 65535);
                    break;
                case joystickaxis.UINT16_MAX:
                    return (short)-1;
            }
            // between 0 and 65535 - convert to int -500 to 500
            working = (int)map(working, 0, 65535, -500, 500);

            if (rev)
                working *= -1;

            // save for later
            int raw = working;

            working = (int) Expo(working, expo, min, max, trim);

            //add limits to movement
            working = Math.Max(min, working);
            working = Math.Min(max, working);

            return (short) working;
        }

        public static double Expo(double input, double expo, double min, double max, double mid)
        {
            // input range -500 to 500

            double expomult = expo/100.0;

            if (input >= 0)
            {
                // linear scale
                double linearpwm = map(input, 0, 500, mid, max);

                double expomid = (max - mid)/2;

                double factor = 0;

                // over half way though input
                if (input > 250)
                {
                    factor = 250 - (input - 250);
                }
                else
                {
                    factor = input;
                }

                return linearpwm - (factor*expomult);
            }
            else
            {
                double linearpwm = map(input, -500, 0, min, mid);

                double expomid = (mid - min)/2;

                double factor = 0;

                // over half way though input
                if (input < -250)
                {
                    factor = -250 - (input + 250);
                }
                else
                {
                    factor = input;
                }

                return linearpwm - (factor*expomult);
            }
        }

        static double map(double x, double in_min, double in_max, double out_min, double out_max)
        {
            return (x - in_min)*(out_max - out_min)/(in_max - in_min) + out_min;
        }

        double Constrain(double value, double min, double max)
        {
            if (value > max)
                return max;
            if (value < min)
                return min;
            return value;
        }

        public virtual void Dispose()
        {
        }

        public const int MinRateHz = 25;
        public const int MaxRateHz = 100;
        public const int DefaultRateHz = 50;

        private static int rateHz;

        /// <summary>
        /// How many times a second the joystick is read and its channels sent to the vehicle, MinRateHz to MaxRateHz;
        /// a change takes effect at once and is remembered.
        /// </summary>
        public static int RateHz
        {
            get
            {
                if (rateHz == 0)
                    rateHz = Clamp(Settings.Instance.GetInt32("joystick_rate_hz", DefaultRateHz));
                return rateHz;
            }
            set
            {
                rateHz = Clamp(value);
                Settings.Instance["joystick_rate_hz"] = rateHz.ToString();
            }
        }

        private static int Clamp(int hz) => Math.Max(MinRateHz, Math.Min(MaxRateHz, hz));

        /// <summary>
        /// Windows' timer at 1 ms until the result is disposed, so waits and timers can keep to RateHz: at its default
        /// 15.6 ms none is shorter, which holds them to about 64 Hz. Elsewhere, or if it can't, null (nothing to undo).
        /// </summary>
        public static IDisposable FineTimer()
        {
            return pid == PlatformID.Win32NT ? JoystickWindows.BeginFineTimer() : null;
        }

        // released after each reading, for the sender waiting on it (at most one waiting)
        private readonly SemaphoreSlim reading = new SemaphoreSlim(0, 1);

        private void SignalReading()
        {
            try
            {
                if (reading.CurrentCount == 0)
                    reading.Release();
            }
            catch (SemaphoreFullException)
            {
                // already signalled
            }
        }

        /// <summary>
        /// Waits for the joystick's next reading, so its channels go out as soon as they are worked out; false if none
        /// came within the timeout.
        /// </summary>
        public System.Threading.Tasks.Task<bool> WaitForReading(TimeSpan timeout)
        {
            return reading.WaitAsync(timeout);
        }

        private Thread loopThread;

        public virtual bool start(string name)
        {
            // started again after a stop: the last loop ends before another reads the joystick
            var last = loopThread;
            if (last != null && last.IsAlive && last != Thread.CurrentThread)
            {
                enabled = false;
                last.Join(1000);
            }

            // the configuration for this joystick, if it holds another's
            if (ConfigDevice != (name ?? ""))
                LoadConfig(ConfigType, name);

            this.name = name;

            if (AcquireJoystick(name) == false)
            {
                return false;
            }

            enabled = true;
            OnEnabledChanged();

            System.Threading.Thread t11 = new System.Threading.Thread(new System.Threading.ThreadStart(mainloop))
            {
                Name = "Joystick loop",
                Priority = System.Threading.ThreadPriority.AboveNormal,
                IsBackground = true
            };
            loopThread = t11;
            t11.Start();

            return true;
        }

        public abstract bool IsJoystickValid();
        public abstract IMyJoystickState GetCurrentState();

        /// <summary>
        /// Updates the rcoverride values and controls the mode changes
        /// </summary>
        protected virtual void mainloop()
        {
            // read at RateHz on a schedule, so the work each time doesn't slow it down
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var next = TimeSpan.Zero;

            while (enabled && IsJoystickValid())
            {
                try
                {
                    var period = TimeSpan.FromSeconds(1.0 / RateHz);
                    next += period;
                    var wait = next - clock.Elapsed;
                    if (wait > TimeSpan.Zero)
                        System.Threading.Thread.Sleep(wait);
                    else if (wait < -period)
                        next = clock.Elapsed; // held up: start the schedule again from now

                    //joystick stuff
                    state = GetCurrentState();

                    //Console.WriteLine(state);

                    if (getNumberPOV() > 0)
                    {
                        int pov = getHatSwitchDirection();

                        if (pov != -1)
                        {
                            int angle = pov/100;

                            //0 = down = 18000
                            //0 = up = 0

                            // 0
                            if (angle > 270 || angle < 90)
                                hat1 += 500;
                            // 180
                            if (angle > 90 && angle < 270)
                                hat1 -= 500;
                            // 90
                            if (angle > 0 && angle < 180)
                                hat2 += 500;
                            // 270
                            if (angle > 180 && angle < 360)
                                hat2 -= 500;
                        }
                    }

                    if (elevons)
                    {
                        //g.channel_roll.set_pwm(BOOL_TO_SIGN(g.reverse_elevons) * (BOOL_TO_SIGN(g.reverse_ch2_elevon) * int(ch2_temp - elevon2_trim) - BOOL_TO_SIGN(g.reverse_ch1_elevon) * int(ch1_temp - elevon1_trim)) / 2 + 1500);
                        //g.channel_pitch.set_pwm(                                 (BOOL_TO_SIGN(g.reverse_ch2_elevon) * int(ch2_temp - elevon2_trim) + BOOL_TO_SIGN(g.reverse_ch1_elevon) * int(ch1_temp - elevon1_trim)) / 2 + 1500);
                        short roll = pickchannel(1, JoyChannels[1].axis, false, JoyChannels[1].expo);
                        short pitch = pickchannel(2, JoyChannels[2].axis, false, JoyChannels[2].expo);

                        if (getJoystickAxis(1) != joystickaxis.None)
                            Interface.MAV.cs.rcoverridech1 =
                                (short)
                                (BOOL_TO_SIGN(JoyChannels[1].reverse)*((int) (pitch - 1500) - (int) (roll - 1500))/2 +
                                 1500);
                        if (getJoystickAxis(2) != joystickaxis.None)
                            Interface.MAV.cs.rcoverridech2 =
                                (short)
                                (BOOL_TO_SIGN(JoyChannels[2].reverse)*((int) (pitch - 1500) + (int) (roll - 1500))/2 +
                                 1500);
                    }
                    else
                    {
                        if (getJoystickAxis(1) != joystickaxis.None)
                            Interface.MAV.cs.rcoverridech1 = pickchannel(1, JoyChannels[1].axis,
                                JoyChannels[1].reverse, JoyChannels[1].expo);
                        //(ushort)(((int)state.Rz / 65.535) + 1000);
                        if (getJoystickAxis(2) != joystickaxis.None)
                            Interface.MAV.cs.rcoverridech2 = pickchannel(2, JoyChannels[2].axis,
                                JoyChannels[2].reverse, JoyChannels[2].expo);
                        //(ushort)(((int)state.Y / 65.535) + 1000);
                    }
                    if (getJoystickAxis(3) != joystickaxis.None)
                        Interface.MAV.cs.rcoverridech3 = pickchannel(3, JoyChannels[3].axis, JoyChannels[3].reverse,
                            JoyChannels[3].expo); //(ushort)(1000 - ((int)slider[0] / 65.535) + 1000);
                    if (getJoystickAxis(4) != joystickaxis.None)
                        Interface.MAV.cs.rcoverridech4 = pickchannel(4, JoyChannels[4].axis, JoyChannels[4].reverse,
                            JoyChannels[4].expo); //(ushort)(((int)state.X / 65.535) + 1000);

                    if (getJoystickAxis(5) != joystickaxis.None)
                        Interface.MAV.cs.rcoverridech5 = pickchannel(5, JoyChannels[5].axis, JoyChannels[5].reverse,
                            JoyChannels[5].expo);
                    if (getJoystickAxis(6) != joystickaxis.None)
                        Interface.MAV.cs.rcoverridech6 = pickchannel(6, JoyChannels[6].axis, JoyChannels[6].reverse,
                            JoyChannels[6].expo);
                    if (getJoystickAxis(7) != joystickaxis.None)
                        Interface.MAV.cs.rcoverridech7 = pickchannel(7, JoyChannels[7].axis, JoyChannels[7].reverse,
                            JoyChannels[7].expo);
                    if (getJoystickAxis(8) != joystickaxis.None)
                        Interface.MAV.cs.rcoverridech8 = pickchannel(8, JoyChannels[8].axis, JoyChannels[8].reverse,
                            JoyChannels[8].expo);

                    if (getJoystickAxis(9) != joystickaxis.None) Interface.MAV.cs.rcoverridech9 = pickchannel(9, JoyChannels[9].axis, JoyChannels[9].reverse, JoyChannels[9].expo);
                    if (getJoystickAxis(10) != joystickaxis.None) Interface.MAV.cs.rcoverridech10 = pickchannel(10, JoyChannels[10].axis, JoyChannels[10].reverse, JoyChannels[10].expo);
                    if (getJoystickAxis(11) != joystickaxis.None) Interface.MAV.cs.rcoverridech11 = pickchannel(11, JoyChannels[11].axis, JoyChannels[11].reverse, JoyChannels[11].expo);
                    if (getJoystickAxis(12) != joystickaxis.None) Interface.MAV.cs.rcoverridech12 = pickchannel(12, JoyChannels[12].axis, JoyChannels[12].reverse, JoyChannels[12].expo);
                    if (getJoystickAxis(13) != joystickaxis.None) Interface.MAV.cs.rcoverridech13 = pickchannel(13, JoyChannels[13].axis, JoyChannels[13].reverse, JoyChannels[13].expo);
                    if (getJoystickAxis(14) != joystickaxis.None) Interface.MAV.cs.rcoverridech14 = pickchannel(14, JoyChannels[14].axis, JoyChannels[14].reverse, JoyChannels[14].expo);
                    if (getJoystickAxis(15) != joystickaxis.None) Interface.MAV.cs.rcoverridech15 = pickchannel(15, JoyChannels[15].axis, JoyChannels[15].reverse, JoyChannels[15].expo);
                    if (getJoystickAxis(16) != joystickaxis.None) Interface.MAV.cs.rcoverridech16 = pickchannel(16, JoyChannels[16].axis, JoyChannels[16].reverse, JoyChannels[16].expo);
                    if (getJoystickAxis(17) != joystickaxis.None) Interface.MAV.cs.rcoverridech17 = pickchannel(17, JoyChannels[17].axis, JoyChannels[17].reverse, JoyChannels[17].expo);
                    if (getJoystickAxis(18) != joystickaxis.None) Interface.MAV.cs.rcoverridech18 = pickchannel(18, JoyChannels[18].axis, JoyChannels[18].reverse, JoyChannels[18].expo);


                    // the channels are ready to send
                    SignalReading();

                    // disable button actions when not connected.
                    if (Interface.BaseStream.IsOpen)
                        DoJoystickButtonFunction();

                    //Console.WriteLine("{0} {1} {2} {3}", Interface.MAV.cs.rcoverridech1, Interface.MAV.cs.rcoverridech2, Interface.MAV.cs.rcoverridech3, Interface.MAV.cs.rcoverridech4);
                }
                catch (SharpDX.SharpDXException ex)
                {
                    log.Error(ex);
                    clearRCOverride();
                    LostAction();
                    return;
                }
                catch (Exception ex)
                {
                    log.Info("Joystick thread error " + ex.ToString());
                } // so we cant fall out
            }
        }

        public virtual short getValueForChannel(int channel)
        {
            if (!IsJoystickValid())
                return 0;

            state = GetCurrentState();

            short ans = pickchannel(channel, JoyChannels[channel].axis, JoyChannels[channel].reverse,
                JoyChannels[channel].expo);
            return ans;
        }

        public virtual short getRawValueForChannel(int channel)
        {
            if (!IsJoystickValid())
                return 0;

            state = GetCurrentState();

            short ans = pickchannel(channel, JoyChannels[channel].axis, false, 0);
            return ans;
        }

        /// <summary>
        /// The position of every axis in a state, by the axis it is chosen as; the hat is its point-of-view angle
        /// (-1 centred).
        /// </summary>
        public static Dictionary<joystickaxis, int> ReadAxes(IMyJoystickState state)
        {
            var values = new Dictionary<joystickaxis, int>();

            foreach (var property in typeof(IMyJoystickState).GetProperties())
            {
                if (property.PropertyType == typeof(int) &&
                    Enum.TryParse(property.Name, out joystickaxis axis))
                    values[axis] = (int) property.GetValue(state, null);
            }

            var slider = state.GetSlider();
            if (slider != null && slider.Length > 0)
                values[joystickaxis.Slider1] = slider[0];
            if (slider != null && slider.Length > 1)
                values[joystickaxis.Slider2] = slider[1];

            var pov = state.GetPointOfView();
            if (pov != null && pov.Length > 0)
            {
                values[joystickaxis.Hatud1] = pov[0];
                values[joystickaxis.Hatlr2] = pov[0];
            }

            return values;
        }

        /// <summary>
        /// The axes the joystick has, with the names it gives them, in its own order. Where the platform doesn't
        /// say, every axis a joystick can report, named by the axis.
        /// </summary>
        public virtual List<KeyValuePair<joystickaxis, string>> GetAxes()
        {
            return Enum.GetValues(typeof(joystickaxis)).Cast<joystickaxis>()
                .Where(a => a != joystickaxis.None && a != joystickaxis.Pass && a != joystickaxis.Hatlr2 &&
                            a != joystickaxis.Custom1 && a != joystickaxis.Custom2 &&
                            a != joystickaxis.UINT16_MAX)
                .Select(a => new KeyValuePair<joystickaxis, string>(a, a.ToString()))
                .ToList();
        }

        /// <summary>
        /// Asks the user to move an axis, watches every axis the joystick has while the prompt is open, and picks the
        /// one that travelled furthest (its highest reading less its lowest) once they click OK. A hat is picked only
        /// when no axis travelled more than threshold.
        /// </summary>
        public static joystickaxis getMovingAxis(string name, int threshold)
        {
            var js = getJoyStickByName(name);

            if (js == null)
                return joystickaxis.ARx;

            // only the axes the joystick has, so one it doesn't have can't be picked
            var axes = js.GetAxes().Select(a => a.Key).ToList();

            var min = new Dictionary<joystickaxis, int>();
            var max = new Dictionary<joystickaxis, int>();
            var stop = new ManualResetEventSlim();

            // read the joystick while the prompt is open; the prompt holds the UI thread until OK
            var watcher = new Thread(() =>
            {
                do
                {
                    try
                    {
                        var values = ReadAxes(js.GetCurrentState());
                        lock (min)
                        {
                            foreach (var axis in axes)
                            {
                                if (!values.TryGetValue(axis, out var value))
                                    continue;
                                min[axis] = min.TryGetValue(axis, out var low) ? Math.Min(low, value) : value;
                                max[axis] = max.TryGetValue(axis, out var high) ? Math.Max(high, value) : value;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Warn("getMovingAxis", ex);
                        return;
                    }

                } while (!stop.Wait(20));
            }) { IsBackground = true, Name = "Joystick axis detect" };
            watcher.Start();

            CustomMessageBox.Show(
                "Move the joystick axis you want for this channel through its full travel, a few times, then click OK.",
                "Detect axis");

            stop.Set();
            watcher.Join(500);
            js.UnAcquireJoyStick();

            joystickaxis moved;
            lock (min)
                moved = MostMovedAxis(min, max, threshold);

            if (moved == joystickaxis.None)
                CustomMessageBox.Show("No valid option was detected");

            return moved;
        }

        /// <summary>
        /// The axis that travelled furthest (its highest reading less its lowest) if that is more than threshold, else
        /// a hat that moved, else None.
        /// </summary>
        public static joystickaxis MostMovedAxis(IDictionary<joystickaxis, int> min, IDictionary<joystickaxis, int> max,
            int threshold)
        {
            var best = joystickaxis.None;
            var bestTravel = 0;
            var hatMoved = joystickaxis.None;
            foreach (var axis in min.Keys)
            {
                var travel = max[axis] - min[axis];
                log.InfoFormat("axis {0} travelled {1}", axis, travel);

                if (axis == joystickaxis.Hatud1 || axis == joystickaxis.Hatlr2)
                {
                    if (travel != 0)
                        hatMoved = axis;
                }
                else if (travel > bestTravel)
                {
                    best = axis;
                    bestTravel = travel;
                }
            }

            if (bestTravel > threshold)
                return best;

            return hatMoved;
        }

        public static IList<string> getDevices()
        {
            if (pid == PlatformID.Unix)
            {
                return JoystickLinux.getDevices();
            }
            else
            {
                return JoystickWindows.getDevices().Select(a => a.ProductName.TrimUnPrintable()).ToList();
            }
        }

        public static JoystickBase getJoyStickByName(string name)
        {
            if (pid == PlatformID.Unix)
            {
                return JoystickLinux.getJoyStickByName(name);
            }
            else
            {
                return JoystickWindows.getJoyStickByName(name);
            }
        }

        public static JoystickBase Create(Func<MAVLinkInterface> func)
        {
            if (pid == PlatformID.Unix)
            {
                return new JoystickLinux(func);
            }
            else
            {
                return new JoystickWindows(func);
            }
        }

        public void ExportConfig(string fileName)
        {
            // compress all joystick config files from user data directory
            string userDataDir = Settings.GetUserDataDirectory();

            // find all joystick config files (buttons and axis)
            var buttonFiles = Directory.GetFiles(userDataDir, "joystickbutton*.xml", SearchOption.TopDirectoryOnly);
            var axisFiles = Directory.GetFiles(userDataDir, "joystickaxis*.xml", SearchOption.TopDirectoryOnly);

            var allFiles = buttonFiles.Concat(axisFiles).ToList();

            if (allFiles.Count == 0)
            {
                throw new FileNotFoundException("No joystick configuration files found in " + userDataDir);
            }

            if (File.Exists(fileName))
                File.Delete(fileName);

            // create archive with all config files
            using (var archive = ZipFile.Open(fileName, ZipArchiveMode.Create))
            {
                foreach (var file in allFiles)
                {
                    archive.CreateEntryFromFile(file, Path.GetFileName(file));
                }
            }
        }

        public void ImportConfig(string fileName)
        {
            // decompress all joystick config files to user data directory
            string userDataDir = Settings.GetUserDataDirectory();

            if (!File.Exists(fileName))
            {
                throw new FileNotFoundException("Archive file not found: " + fileName);
            }

            // extract all files from archive to user data directory
            using (var archive = ZipFile.OpenRead(fileName))
            {
                foreach (var entry in archive.Entries)
                {
                    // only extract joystick config files
                    if (entry.Name.StartsWith("joystickbutton") || entry.Name.StartsWith("joystickaxis"))
                    {
                        string outputPath = Path.Combine(userDataDir, entry.Name);
                        entry.ExtractToFile(outputPath, true);
                    }
                }

                // An export from Mission Planner (or from before configurations were kept per joystick) has one per
                // vehicle type. The joystick's own configuration would be read before it, so the import replaces that
                // too, unless the archive has the joystick's own.
                if (string.IsNullOrEmpty(ConfigDevice))
                    return;

                var names = new HashSet<string>(archive.Entries.Select(entry => entry.Name),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var entry in archive.Entries)
                {
                    foreach (var kind in new[] { "joystickbuttons", "joystickaxis" })
                    {
                        var config = ParseConfigFileName(kind, entry.Name);
                        if (config == null || config.Value.Device != "")
                            continue;

                        var own = ConfigFileName(kind, config.Value.Type, ConfigDevice);
                        if (!names.Contains(own))
                            entry.ExtractToFile(Path.Combine(userDataDir, own), true);
                    }
                }
            }
        }
    }
}