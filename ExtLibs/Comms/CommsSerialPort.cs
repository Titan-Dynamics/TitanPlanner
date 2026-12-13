using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using log4net;
using Microsoft.Win32.SafeHandles;

namespace MissionPlanner.Comms
{
    public class SerialPort : ICommsSerial
    {
        private static readonly ILog log = LogManager.GetLogger(typeof(SerialPort));

        public static Func<SerialPort, string, int, ICommsSerial> DefaultType { get; set; } = (self, portname, baudrate) =>
        {
            return new WinSerialPort();
        };

        public ICommsSerial _baseport;

        public SerialPort()
        {
            _baseport = DefaultType.Invoke(this, null, 0);
        }

        public SerialPort(string portname, int baudrate)
        {
            _baseport = DefaultType.Invoke(this, portname, baudrate);
            PortName = portname;
            BaudRate = baudrate;
        }

        public SerialPort(string portname)
        {
            _baseport = DefaultType.Invoke(this, portname, 0);
            PortName = portname;
        }

        public void Dispose()
        {
            _baseport.Dispose();
        }

        public Stream BaseStream => _baseport.BaseStream;

        public int BaudRate
        {
            get
            {
                if (_baseport == null) return 0; return _baseport.BaudRate; }
            set
            {
                if (_baseport == null)
                    _baseport = DefaultType.Invoke(this, PortName, value);
                if(_baseport == null) // we are trying to set baudrate on a port that has no portname/doesnt exist
                    return;
                _baseport.BaudRate = value;
            }
        }

        public int BytesToRead => _baseport.BytesToRead;

        public int BytesToWrite => _baseport.BytesToWrite;

        public int DataBits
        {
            get => _baseport.DataBits;
            set => _baseport.DataBits = value;
        }

        public bool DtrEnable
        {
            get => _baseport.DtrEnable;
            set => _baseport.DtrEnable = value;
        }

        public bool IsOpen
        {
            get
            {
                if (_baseport == null) return false;
                return _baseport.IsOpen;
            }
        }

        public string PortName
        {
            get
            {
                if (_baseport == null) return "";
                return _baseport.PortName;
            }
            set
            {
                if (_baseport != null)
                    _baseport.PortName = value;
                if (_baseport == null)
                    _baseport = DefaultType.Invoke(this, value, 0);
            }
        }

        public int ReadBufferSize
        {
            get => _baseport.ReadBufferSize;
            set => _baseport.ReadBufferSize = value;
        }

        public int ReadTimeout
        {
            get => _baseport.ReadTimeout;
            set => _baseport.ReadTimeout = value;
        }

        public bool RtsEnable
        {
            get => _baseport.RtsEnable;
            set => _baseport.RtsEnable = value;
        }

        public int WriteBufferSize
        {
            get => _baseport.WriteBufferSize;
            set => _baseport.WriteBufferSize = value;
        }

        public int WriteTimeout
        {
            get => _baseport.WriteTimeout;
            set => _baseport.WriteTimeout = value;
        }

        public void Close()
        {
            _baseport.Close();
        }

        public void DiscardInBuffer()
        {
            _baseport.DiscardInBuffer();
        }

        public void Open()
        {
            _baseport.Open();
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            return _baseport.Read(buffer, offset, count);
        }

        public int ReadByte()
        {
            return _baseport.ReadByte();
        }

        public int ReadChar()
        {
            return _baseport.ReadChar();
        }

        public string ReadExisting()
        {
            return _baseport.ReadExisting();
        }

        public string ReadLine()
        {
            return _baseport.ReadLine();
        }

        public void Write(string text)
        {
            _baseport.Write(text);
        }

        public void Write(byte[] buffer, int offset, int count)
        {
            _baseport.Write(buffer, offset, count);
        }

        public void WriteLine(string text)
        {
            _baseport.WriteLine(text);
        }

        public void toggleDTR()
        {
            _baseport.toggleDTR();
        }

        private static readonly object locker = new object();

        // the names found, by port; only names, so a lookup that found none (or ran out of time) is made again
        private static readonly Dictionary<string, string> comportnamecache = new Dictionary<string, string>();

        // when a lookup last found no name for a port, so it isn't asked again at every read of the list
        private static readonly Dictionary<string, DateTime> comportnamemisses = new Dictionary<string, DateTime>();
        private static readonly TimeSpan NameRetryAfter = TimeSpan.FromSeconds(30);

        // the cache on its own, so GetCachedNiceName never waits behind a lookup or an enumeration holding locker
        private static readonly object comportnamecacheLock = new object();

        private const int SystemPortEnumerationTimeoutMs = 2000;

        // last enumeration still running (a driver can stall it) and the last list it produced
        private static Task<string[]> systemPortEnumeration;
        private static string[] lastSystemPorts = Array.Empty<string>();

        public new static string[] GetPortNames()
        {
            // prevent hammering
            lock (locker)
            {
                var allPorts = new List<string>();

                if (Directory.Exists("/dev/"))
                {
                    // cleanup now
                    GC.Collect();
                    // mono is failing in here on linux "too many open files"
                    try
                    {
                        if (Directory.Exists("/dev/serial/by-id/"))
                            allPorts.AddRange(Directory.GetFiles("/dev/serial/by-id/", "*"));
                    }
                    catch
                    {
                    }

                    try
                    {
                        allPorts.AddRange(Directory.GetFiles("/dev/", "ttyACM*"));
                    }
                    catch
                    {
                    }

                    try
                    {
                        allPorts.AddRange(Directory.GetFiles("/dev/", "ttyUSB*"));
                    }
                    catch
                    {
                    }

                    try
                    {
                        allPorts.AddRange(Directory.GetFiles("/dev/", "rfcomm*"));
                    }
                    catch
                    {
                    }

                    try
                    {
                        allPorts.AddRange(Directory.GetFiles("/dev/", "*usb*"));
                    }
                    catch
                    {
                    }

                    try
                    {
                        allPorts.AddRange(Directory.GetFiles("/dev/", "tty.*"));
                    }
                    catch
                    {
                    }

                    try
                    {
                        allPorts.AddRange(Directory.GetFiles("/dev/", "cu.*"));
                    }
                    catch
                    {
                    }
                }

                string[] ports = null;

                try
                {
                    ports = GetSystemPortNames();
                    // any exceptions will still result in a list
                    ports = ports.Select(p => p?.TrimEnd()).ToArray();
                    ports = ports.Select(FixBlueToothPortNameBug).ToArray();
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }

                if (ports != null)
                    allPorts.AddRange(ports);

                if (GetCustomPorts != null)
                {
                    try
                    {
                        allPorts.AddRange(GetCustomPorts.Invoke());
                    }
                    catch (Exception ex)
                    {
                        log.Error(ex);
                    }
                }

                // a port removed mid-enumeration can leave a null entry, which ComboBox.Items.AddRange rejects
                return allPorts.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToArray();
            }
        }

        /// <summary>
        /// System.IO.Ports.SerialPort.GetPortNames with a timeout. On Windows it reads
        /// HARDWARE\DEVICEMAP\SERIALCOMM, which a misbehaving (e.g. Bluetooth) serial driver can
        /// stall. On a timeout or failure the previous list is returned, and while a stalled
        /// enumeration is still running no new one is started, so callers do not block again.
        /// </summary>
        private static string[] GetSystemPortNames()
        {
            if (systemPortEnumeration != null && !systemPortEnumeration.IsCompleted)
                return lastSystemPorts;

            systemPortEnumeration = Task.Run(() => System.IO.Ports.SerialPort.GetPortNames());

            try
            {
                if (!systemPortEnumeration.Wait(SystemPortEnumerationTimeoutMs))
                {
                    log.Warn($"System.IO.Ports.SerialPort.GetPortNames did not return within {SystemPortEnumerationTimeoutMs} ms, using the previous port list.");
                    return lastSystemPorts;
                }

                lastSystemPorts = systemPortEnumeration.Result ?? Array.Empty<string>();
            }
            catch (AggregateException ex)
            {
                log.Error("Failed to enumerate system serial ports, using the previous port list.", ex.InnerException ?? ex);
            }

            return lastSystemPorts;
        }

        public static Func<List<string>> GetCustomPorts;

        public static string GetNiceName(string port)
        {
            return GetNiceName(port, 1000);
        }

        /// <summary>
        /// The port's device name, looked up (WMI, over a second the first time) unless it is in the cache, waiting up
        /// to <paramref name="timeoutMs"/>. A lookup that takes longer finishes on its own and puts what it finds in the
        /// cache; one that finds nothing is tried again after a while.
        /// </summary>
        public static string GetNiceName(string port, int timeoutMs)
        {
            // make sure we are exclusive
            lock (locker)
            {
                if (port == "AUTO" || port == "UDP" || port == "UDPCl" || port == "TCP" || port == "WS")
                    return "";

                lock (comportnamecacheLock)
                {
                    if (comportnamecache.TryGetValue(port, out var cached))
                        return cached;
                    if (comportnamemisses.TryGetValue(port, out var missed) && DateTime.UtcNow - missed < NameRetryAfter)
                        return "";
                }

                log.Info("start GetNiceName " + port);

                // on timeout the lookup is left to finish on its own (aborting it mid WMI/COM call is unsafe), and
                // what it finds goes in the cache under its own port, for the list's next draw
                var lookup = Task.Run(() =>
                {
                    var name = GetName(port);
                    RememberName(port, name);
                    return name;
                });
                var portnamenice = lookup.Wait(timeoutMs) ? lookup.Result : "";

                log.Info("done GetNiceName " + port + " = " + portnamenice);

                return portnamenice;
            }
        }

        private static void RememberName(string port, string name)
        {
            lock (comportnamecacheLock)
            {
                if (string.IsNullOrEmpty(name))
                {
                    comportnamemisses[port] = DateTime.UtcNow;
                }
                else
                {
                    comportnamecache[port] = name;
                    comportnamemisses.Remove(port);
                }
            }
        }

        /// <summary>
        /// Forgets the names of the ports not in <paramref name="present"/>: a device plugged in later may be given the
        /// same port, and is looked up again.
        /// </summary>
        public static void ForgetNamesExcept(IEnumerable<string> present)
        {
            var keep = new HashSet<string>(present ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            lock (comportnamecacheLock)
            {
                foreach (var port in comportnamecache.Keys.Where(a => !keep.Contains(a)).ToList())
                    comportnamecache.Remove(port);
                foreach (var port in comportnamemisses.Keys.Where(a => !keep.Contains(a)).ToList())
                    comportnamemisses.Remove(port);
            }
        }

        /// <summary>
        /// The name GetNiceName found for <paramref name="port"/>, or "" until it has looked: never waits on a lookup,
        /// for drawing a list of ports on the UI thread.
        /// </summary>
        public static string GetCachedNiceName(string port)
        {
            if (port == null)
                return "";
            lock (comportnamecacheLock)
                return comportnamecache.TryGetValue(port, out var name) ? name : "";
        }

        public delegate string EventArgsDeviceName(string port);

        public static event EventArgsDeviceName GetDeviceName;

        private static string GetName(string port)
        {
            try
            {
                var ans = GetDeviceName?.Invoke(port);
                if (!String.IsNullOrEmpty(ans))
                    return ans;
            }
            catch
            {
            }

            return "";
        }

        // .NET bug: sometimes bluetooth ports are enumerated with bogus characters
        // eg 'COM10' becomes 'COM10c' - one workaround is to remove the non numeric
        // char. Annoyingly, sometimes a numeric char is added, which means this
        // does not work in all cases.
        // See http://connect.microsoft.com/VisualStudio/feedback/details/236183/system-io-ports-serialport-getportnames-error-with-bluetooth
        private static string FixBlueToothPortNameBug(string portName)
        {
            if (portName == null)
                return null;
            if (!portName.StartsWith("COM"))
                return portName;
            var newPortName = "COM"; // Start over with "COM"
            foreach (var portChar in portName.Substring(3).Take(3)
            ) //  Remove "COM", put the rest in a character array
                if (char.IsDigit(portChar))
                    newPortName += portChar.ToString(); // Good character, append to portName
            //  else
            //log.WarnFormat("Bad (Non Numeric) character in port name '{0}' - removing", portName);

            return newPortName;
        }
    }

    /// <summary>
    /// A serial port that opens and closes without resetting an ESP32 (an ELRS transmitter, for one). ESP32 boards
    /// wire DTR and RTS through two transistors to the chip's enable and boot pins, and the native USB ones behave the
    /// same: the chip is held in reset while RTS is asserted and DTR isn't. While both lines are the same it runs, so
    /// opening and closing only ever change them in an order that never leaves RTS on its own: DTR is asserted before
    /// RTS and RTS dropped before DTR. .NET's own open sets DTR off while leaving RTS as the driver had it, and its
    /// close drops DTR alone, either of which resets the chip when RTS was on.
    /// </summary>
    public class WinSerialPort : System.IO.Ports.SerialPort, ICommsSerial
    {
        private static readonly ILog log = LogManager.GetLogger(typeof(WinSerialPort));

        public WinSerialPort()
        {
        }

        public new bool DtrEnable
        {
            get => base.DtrEnable;
            set
            {
                log.Info(base.PortName + " DtrEnable " + value);
                if (base.DtrEnable == value) return;
                base.DtrEnable = value;
            }
        }

        public new bool RtsEnable
        {
            get => base.RtsEnable;
            set
            {
                log.Info(PortName + " RtsEnable " + value);
                if (base.RtsEnable == value) return;
                base.RtsEnable = value;
            }
        }

        /*
        protected override void Dispose(bool disposing)
        {
            try
            {
                try
                {
                    Type mytype = typeof(System.IO.Ports.SerialPort);
                    FieldInfo field = mytype.GetField("internalSerialStream", BindingFlags.Instance | BindingFlags.NonPublic);

                    if (field != null)
                    {
                        Stream stream = (Stream)field.GetValue(this);

                        if (stream != null)
                        {
                            try
                            {
                                stream.Dispose();
                            }
                            catch (Exception ex) { Console.WriteLine("1 " + ex.ToString()); }
                            stream = null;
                        }
                    }
                }
                catch (Exception ex) { Console.WriteLine("2 " + ex.ToString()); }

                base.Dispose(disposing);
            }
            catch (Exception ex) { Console.WriteLine("3 " + ex.ToString()); }
        }
        */

        public new void Open()
        {
            // 500ms write timeout - win32 api default
            base.WriteTimeout = 500;


            if (base.IsOpen)
                return;

            try
            {
                // this causes element not found with bluetooth devices.
                if (base.BaudRate >= 115200)
                {
                    //Console.WriteLine("Doing SerialPortFixer");
                    //SerialPortFixer.Execute(PortName);
                    //Console.WriteLine("Done SerialPortFixer");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
            }

            if (PortName.StartsWith("/"))
                if (!File.Exists(PortName))
                    throw new Exception("No such device");


            // the lines asked for are set once the port is open, in the order that can't reset an ESP32; a handshake
            // that drives RTS leaves the lines to the driver
            bool ownLines = base.Handshake == System.IO.Ports.Handshake.None ||
                            base.Handshake == System.IO.Ports.Handshake.XOnXOff;
            bool dtr = base.DtrEnable, rts = base.RtsEnable;
            if (ownLines)
            {
                base.DtrEnable = false;
                base.RtsEnable = false;
                SerialLines.Release(PortName);
            }

            try
            {
                base.Open();

                if (ownLines)
                {
                    if (dtr)
                        base.DtrEnable = true;
                    if (rts)
                        base.RtsEnable = true;
                }
            }
            catch
            {
                try
                {
                    Close();
                }
                catch
                {
                }

                throw;
            }
        }

        public new void Close()
        {
            log.Info("Closing port " + PortName);
            base.Close();
        }

        protected override void Dispose(bool disposing)
        {
            // closing drops DTR alone, which resets an ESP32 if RTS is still on: RTS goes first
            if (disposing)
            {
                try
                {
                    if (base.IsOpen && (base.Handshake == System.IO.Ports.Handshake.None ||
                                        base.Handshake == System.IO.Ports.Handshake.XOnXOff))
                    {
                        base.RtsEnable = false;
                        base.DtrEnable = false;
                    }
                }
                catch (Exception ex)
                {
                    log.Debug(ex);
                }
            }

            base.Dispose(disposing);
        }

        public void toggleDTR()
        {
            var open = base.IsOpen;
            Console.WriteLine("toggleDTR " + IsOpen);
            try
            {
                if (!open)
                    Open();
            }
            catch
            {
            }

            base.DtrEnable = false;
            base.RtsEnable = false;

            Thread.Sleep(50);

            base.DtrEnable = true;
            base.RtsEnable = true;

            Thread.Sleep(50);

            try
            {
                if (!open)
                    Close();
            }
            catch
            {
            }

            Console.WriteLine("toggleDTR done " + IsOpen);
        }
    }

    /// <summary>
    /// Puts a Windows COM port's DTR and RTS down before .NET opens it. .NET's open sets DTR off and leaves RTS as the
    /// driver last had it, so with RTS on (another program's session, or the driver's own state) the open itself would
    /// reset an ESP32; with both already down it changes nothing. RTS is only dropped while DTR is on.
    /// </summary>
    public static class SerialLines
    {
        private static readonly ILog log = LogManager.GetLogger(typeof(SerialLines));

        // DCB.Flags: fDtrControl is bits 4-5, fRtsControl bits 12-13
        private const int DtrShift = 4, RtsShift = 12;
        private const uint ControlDisable = 0, ControlEnable = 1;

        public static void Release(string portName)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || portName == null ||
                !portName.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
                return;

            try
            {
                using (var handle = CreateFile(@"\\.\" + portName, unchecked((int)0xC0000000), 0, IntPtr.Zero, 3, 0,
                           IntPtr.Zero))
                {
                    // in use, or not a port: nothing to do, and the open reports it
                    if (handle.IsInvalid)
                        return;

                    var dcb = new SerialPortFixer.Dcb { DCBlength = (uint)Marshal.SizeOf(typeof(SerialPortFixer.Dcb)) };
                    if (!GetCommState(handle, ref dcb))
                        return;

                    uint dtr = (dcb.Flags >> DtrShift) & 3, rts = (dcb.Flags >> RtsShift) & 3;
                    if (dtr == ControlDisable && rts == ControlDisable)
                        return;

                    log.Info($"{portName} releasing DTR ({dtr}) and RTS ({rts}) before open");
                    if (rts != ControlDisable)
                    {
                        // DTR up first, so dropping RTS never leaves it on its own
                        SetControl(ref dcb, DtrShift, ControlEnable);
                        SetCommState(handle, ref dcb);
                        SetControl(ref dcb, RtsShift, ControlDisable);
                        SetCommState(handle, ref dcb);
                    }

                    SetControl(ref dcb, DtrShift, ControlDisable);
                    SetCommState(handle, ref dcb);
                }
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }
        }

        private static void SetControl(ref SerialPortFixer.Dcb dcb, int shift, uint value)
        {
            dcb.Flags = (dcb.Flags & ~(3u << shift)) | (value << shift);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string lpFileName, int dwDesiredAccess, int dwShareMode,
            IntPtr securityAttrs, int dwCreationDisposition, int dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetCommState(SafeFileHandle hFile, ref SerialPortFixer.Dcb lpDcb);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetCommState(SafeFileHandle hFile, ref SerialPortFixer.Dcb lpDcb);
    }

    public sealed class SerialPortFixer : IDisposable
    {
        private static readonly ILog log = LogManager.GetLogger(typeof(SerialPortFixer));

        #region IDisposable Members

        public void Dispose()
        {
            if (m_Handle != null)
            {
                m_Handle.Dispose();
                m_Handle = null;
            }

            GC.SuppressFinalize(this);
        }

        #endregion IDisposable Members

        public static void Execute(string portName)
        {
            using (new SerialPortFixer(portName))
            {
            }
        }

        #region Implementation

        private const int DcbFlagAbortOnError = 14;
        private const int CommStateRetries = 10;
        private SafeFileHandle m_Handle;

        private SerialPortFixer(string portName)
        {
            const int dwFlagsAndAttributes = 0x40000000;
            const int dwAccess = unchecked((int) 0xC0000000);
            if (portName == null || !portName.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Invalid Serial Port", "portName");
            var hFile = NativeMethods.CreateFile(@"\\.\" + portName, dwAccess, 0, IntPtr.Zero, 3, dwFlagsAndAttributes,
                IntPtr.Zero);
            if (hFile.IsInvalid) WinIoError();
            try
            {
                var fileType = NativeMethods.GetFileType(hFile);
                if (fileType != 2 && fileType != 0) throw new ArgumentException("Invalid Serial Port", "portName");
                m_Handle = hFile;
                InitializeDcb();
            }
            catch
            {
                hFile.Dispose();
                m_Handle = null;
                throw;
            }
        }

        private static class NativeMethods
        {
            [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            internal static extern int FormatMessage(int dwFlags, HandleRef lpSource, int dwMessageId, int dwLanguageId,
                StringBuilder lpBuffer, int nSize, IntPtr arguments);

            [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            internal static extern bool GetCommState(SafeFileHandle hFile, ref Dcb lpDcb);

            [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            internal static extern bool SetCommState(SafeFileHandle hFile, ref Dcb lpDcb);

            [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            internal static extern bool ClearCommError(SafeFileHandle hFile, ref int lpErrors, ref Comstat lpStat);

            [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            internal static extern SafeFileHandle CreateFile(string lpFileName, int dwDesiredAccess, int dwShareMode,
                IntPtr securityAttrs, int dwCreationDisposition,
                int dwFlagsAndAttributes, IntPtr hTemplateFile);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern int GetFileType(SafeFileHandle hFile);
        }

        private void InitializeDcb()
        {
            var dcb = new Dcb();
            GetCommStateNative(ref dcb);
            log.Info("before dcb flags: " + dcb.Flags);
            dcb.Flags &= ~(1u << DcbFlagAbortOnError);
            log.Info("after dcb flags: " + dcb.Flags);
            SetCommStateNative(ref dcb);
        }

        private static string GetMessage(int errorCode)
        {
            var lpBuffer = new StringBuilder(0x200);
            if (
                NativeMethods.FormatMessage(0x3200, new HandleRef(null, IntPtr.Zero), errorCode, 0, lpBuffer,
                    lpBuffer.Capacity,
                    IntPtr.Zero) != 0)
                return lpBuffer.ToString();
            return "Unknown Error";
        }

        private static int MakeHrFromErrorCode(int errorCode)
        {
            return (int) (0x80070000 | (uint) errorCode);
        }

        private static void WinIoError()
        {
            var errorCode = Marshal.GetLastWin32Error();
            throw new IOException(GetMessage(errorCode), MakeHrFromErrorCode(errorCode));
        }

        private void GetCommStateNative(ref Dcb lpDcb)
        {
            var commErrors = 0;
            var comStat = new Comstat();

            for (var i = 0; i < CommStateRetries; i++)
            {
                if (!NativeMethods.ClearCommError(m_Handle, ref commErrors, ref comStat)) WinIoError();
                if (NativeMethods.GetCommState(m_Handle, ref lpDcb)) break;
                if (i == CommStateRetries - 1) WinIoError();
            }
        }

        private void SetCommStateNative(ref Dcb lpDcb)
        {
            var commErrors = 0;
            var comStat = new Comstat();
            for (var i = 0; i < CommStateRetries; i++)
            {
                if (!NativeMethods.ClearCommError(m_Handle, ref commErrors, ref comStat)) WinIoError();
                if (NativeMethods.SetCommState(m_Handle, ref lpDcb)) break;
                if (i == CommStateRetries - 1) WinIoError();
            }
        }

        #region Nested type: COMSTAT

        [StructLayout(LayoutKind.Sequential)]
        private struct Comstat
        {
            public readonly uint Flags;
            public readonly uint cbInQue;
            public readonly uint cbOutQue;
        }

        #endregion Nested type: COMSTAT

        #region Nested type: DCB

        /*
         * https://msdn.microsoft.com/en-us/library/windows/desktop/aa363214(v=vs.85).aspx
  DWORD fBinary  :1;
  DWORD fParity  :1;
  DWORD fOutxCtsFlow  :1;
  DWORD fOutxDsrFlow  :1;
  DWORD fDtrControl  :2;
  DWORD fDsrSensitivity  :1;
  DWORD fTXContinueOnXoff  :1;
  DWORD fOutX  :1;
  DWORD fInX  :1;
  DWORD fErrorChar  :1;
  DWORD fNull  :1;
  DWORD fRtsControl  :2;
  DWORD fAbortOnError  :1;
  DWORD fDummy2  :17;
         */

        [StructLayout(LayoutKind.Sequential)]
        public struct Dcb
        {
            public uint DCBlength;
            public readonly uint BaudRate;
            public uint Flags;
            public readonly ushort wReserved;
            public readonly ushort XonLim;
            public readonly ushort XoffLim;
            public readonly byte ByteSize;
            public readonly byte Parity;
            public readonly byte StopBits;
            public readonly byte XonChar;
            public readonly byte XoffChar;
            public readonly byte ErrorChar;
            public readonly byte EofChar;
            public readonly byte EvtChar;
            public readonly ushort wReserved1;
        }

        #endregion Nested type: DCB

        #endregion Implementation
    }
}