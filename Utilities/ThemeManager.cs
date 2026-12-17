using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.BackstageView;
using MissionPlanner.Controls.PreFlight;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Xml.Serialization;
using System.Xml;

namespace MissionPlanner.Utilities
{

    //ThemeColor class is describe an item in a theme. 
    // strColorItemName is the variable name of the 
    public class ThemeColor
    {
        public String strColorItemName { get; set; }
        
        [XmlIgnore]
        public Color clrColor { get; set; }

        // XmlSerializer on .NET does not apply XmlColor's implicit conversions, so the
        // <clrColor> element is read and written through an XmlColor property instead
        [XmlElement("clrColor")]
        [System.ComponentModel.Browsable(false)]
        public XmlColor clrColorXml
        {
            get { return new XmlColor(clrColor); }
            set { clrColor = value == null ? Color.Black : value.ToColor(); }
        }

        public String strVariableName { get; set; }
    }

    public class ThemeColorList : List<ThemeColor>
    {
        public void Add(String _strColor, Color _clrColor, String _strVariable)
        {
            var data = new ThemeColor
            {
                strColorItemName = _strColor,
                clrColor = _clrColor,
                strVariableName = _strVariable
            };
            this.Add(data);
        }
    }

    public class ThemeColorTable
    {

        public enum IconSet
        {
            BurnKermitIconSet,
            HighContrastIconSet,
        }

        public String strThemeName { get; set; }
        public ThemeColorList colors { get; set; }
        public IconSet iconSet { get; set; }
        public bool terminalTheming { get; set; }

        public ThemeColorTable()
        {
            colors = new ThemeColorList();
        }
        public void InitColors()
        {
            iconSet = IconSet.BurnKermitIconSet;
            terminalTheming = true;
            strThemeName = "titandynamics.mpsystheme";

            colors.Add("Background", Color.FromArgb(0x26, 0x27, 0x28), "BGColor");						// This changes the colour of the main menu background
            colors.Add("Control Background", Color.FromArgb(0x43, 0x44, 0x45), "ControlBGColor");		// This changes the colour of the sub menu backgrounds
            colors.Add("Text", Color.White, "TextColor");										// This changes the colour of text
            colors.Add("TextBox Background", Color.FromArgb(0x43, 0x44, 0x45), "BGColorTextBox");		// This changes the colour of the background of textboxes
            colors.Add("Button Text", Color.FromArgb(64, 87, 4), "ButtonTextColor");				// This changes the colour of button text
            colors.Add("Button Background top", Color.FromArgb(148, 193, 31), "ButBG");								// This changes the colour of button backgrounds (Top)
            colors.Add("Button Background bottom", Color.FromArgb(205, 226, 150), "ButBGBot");						// This changes the colour of button backgrounds (Bot)
            colors.Add("ProgressBar Top", Color.FromArgb(102, 139, 26), "ProgressBarColorTop");	// These three variables change the colours of progress bars
            colors.Add("ProgressBar Bottom", Color.FromArgb(124, 164, 40), "ProgressBarColorBot");
            colors.Add("ProgressBar Outline", Color.FromArgb(150, 174, 112), "ProgressBarOutlineColor");
            colors.Add("BannerColor1", Color.FromArgb(0x40, 0x57, 0x04), "BannerColor1");			// These two variables change the colours of banners such as "planner" umder configuration
            colors.Add("BannerColor2", Color.FromArgb(0x94, 0xC1, 0x1F), "BannerColor2");
            colors.Add("Disabled Button", Color.FromArgb(150, 43, 58, 3), "ColorNotEnabled");		// This changes the background color of buttons when not enabled
            colors.Add("Button Mouseover", Color.FromArgb(73, 43, 58, 3), "ColorMouseOver");			// This changes the background color of buttons when the mouse is hovering over a button
            colors.Add("Button Mousedown", Color.FromArgb(73, 43, 58, 3), "ColorMouseDown");			// This changes the background color of buttons when the mouse is clicked down on a button
            colors.Add("CurrentPPM Background", Color.Green, "CurrentPPMBackground");					// This changes the background colour of the current PPM setting in the flight modes tab
            colors.Add("Graph Chart Fill", Color.FromArgb(0x1F, 0x1F, 0x20), "ZedGraphChartFill"); 	// These three variables change the fill colours of Zed Graphs
            colors.Add("Graph Pane Fill", Color.FromArgb(0x37, 0x37, 0x38), "ZedGraphPaneFill");
            colors.Add("Graph Legend Fill", Color.FromArgb(0x85, 0x84, 0x83), "ZedGraphLegendFill");
            colors.Add("Rich Text Box text", Color.WhiteSmoke, "RTBForeColor");							// This changes the colour of text in rich text boxes
            colors.Add("BackStageView Button Area", Color.FromArgb(0x14, 0x15, 0x16), "BSVButtonAreaBGColor");					// This changes the colour of a backstageview button area
            colors.Add("BSV Unselected Text", Color.WhiteSmoke, "UnselectedTextColour");			// This changes the colour of unselected text in a BSV button
            colors.Add("Horizontal ProgressBar", Color.FromArgb(148, 193, 31), "HorizontalPBValueColor"); // This changes the colour of the horizontal progressbar
            colors.Add("HUD text and drawings", Color.LightGray, "HudText");                       
            colors.Add("HUD Ground top", Color.FromArgb(0x9b, 0xb8, 0x24), "HudGroundTop");
            colors.Add("HUD Ground bottom", Color.FromArgb(0x41, 0x4f, 0x07), "HudGroundBot");
            colors.Add("HUD Sky top", Color.Blue, "HudSkyTop");
            colors.Add("HUD Sky bottom", Color.LightBlue, "HudSkyBot");

        }

        public void SetTheme()
        {

            foreach (ThemeColor _color in colors)
            {
                Type objType = typeof(ThemeManager);
                FieldInfo info = objType.GetField(_color.strVariableName);

                if (info != null && info.FieldType.Name.Equals("Color") )
                {
                    info.SetValue(objType, _color.clrColor);
                    Console.WriteLine(_color.strColorItemName + " to " + _color.clrColor);
                }
                else
                {
                    Console.WriteLine("No such field as :" + _color.strVariableName);
                }
            }

            if (MainV2.instance != null)
            {
                switch (iconSet)
                {
                    case IconSet.BurnKermitIconSet:
                        MainV2.instance.switchicons(new MainV2.burntkermitmenuicons(), true);
                        break;
                    case IconSet.HighContrastIconSet:
                        MainV2.instance.switchicons(new MainV2.highcontrastmenuicons(), true);
                        break;
                    default:
                        MainV2.instance.switchicons(new MainV2.burntkermitmenuicons(), true);     //Fall back to BurntKermit
                        break;
                }
            }

            MainV2.TerminalTheming = terminalTheming;
            Settings.Instance["terminaltheming"] = terminalTheming.ToString();
            //HUD Color setting
            if (GCSViews.FlightData.myhud != null)
            {
                GCSViews.FlightData.myhud.groundColor1 = ThemeManager.HudGroundTop;
                GCSViews.FlightData.myhud.groundColor2 = ThemeManager.HudGroundBot;
                GCSViews.FlightData.myhud.skyColor1 = ThemeManager.HudSkyTop;
                GCSViews.FlightData.myhud.skyColor2 = ThemeManager.HudSkyBot;
                GCSViews.FlightData.myhud.hudcolor = ThemeManager.HudText;
                GCSViews.FlightData.myhud.targetHeadingColor = ThemeManager.ButBG;
            }
        }
    }


    /// <summary>
    /// An attribute which prevents the automatic theming of components
    /// </summary>
    public class PreventThemingAttribute : Attribute { };


    /// <summary>
    /// Helper class for the stylng 'theming' of forms and controls, and provides MessageBox
    /// replacements which are also styled
    /// </summary>
    public class ThemeManager
    {
        private static readonly ILog log =
            LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // Initialize to the default theme (BurntKermit)
        public static Color BGColor = Color.FromArgb(0x26, 0x27, 0x28);
        public static Color ControlBGColor = Color.FromArgb(0x43, 0x44, 0x45);
        public static Color TextColor = Color.White;
        public static Color BGColorTextBox;
        public static Color ButBG;
        public static Color ButBGBot;
        public static Color ButBorder;
        public static Color ProgressBarColorTop;
        public static Color ProgressBarColorBot;
        public static Color ProgressBarOutlineColor;
        public static Color ColorNotEnabled;
        public static Color ColorMouseOver;
        public static Color ColorMouseDown;
        public static Color BannerColor1;
        public static Color BannerColor2;
        public static Color ButtonTextColor;
        public static Color ButtonTextColorNotEnabled;
        public static Color CurrentPPMBackground;
        public static Color ZedGraphChartFill;
        public static Color ZedGraphPaneFill;
        public static Color ZedGraphLegendFill;
        public static Color RTBForeColor;
        public static Color BSVButtonAreaBGColor;
        public static Color UnselectedTextColour;
        public static Color HorizontalPBValueColor;
        public static Color HudText = Color.LightGray;
        public static Color HudGroundTop = Color.FromArgb(0x9b, 0xb8, 0x24);
        public static Color HudGroundBot = Color.FromArgb(0x41, 0x4f, 0x07);
        public static Color HudSkyTop = Color.Blue;
        public static Color HudSkyBot = Color.LightBlue;

        public static ThemeColorTable thmColor;

        public static List<String> ThemeNames;

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        private static Image _formIconSource;
        private static Icon _formIcon;

        /// <summary>
        /// The window icon made from <see cref="Program.IconFile"/>, created once and shared by every form.
        /// Bitmap.GetHicon makes a GDI icon handle that Icon.FromHandle does not own, so making one each time a form
        /// was themed leaked handles; the EKF window, themed ten times a second, ran the process out of GDI handles
        /// after a few minutes ("A generic error occurred in GDI+", issue #31).
        /// </summary>
        public static Icon FormIcon
        {
            get
            {
                var source = Program.IconFile as Bitmap;
                if (source == null)
                    return null;

                if (!ReferenceEquals(source, _formIconSource))
                {
                    IntPtr handle = source.GetHicon();
                    try
                    {
                        // The clone owns a copy of the icon, so the handle can be freed straight away.
                        using (var borrowed = Icon.FromHandle(handle))
                            _formIcon = (Icon)borrowed.Clone();
                    }
                    finally
                    {
                        DestroyIcon(handle);
                    }

                    _formIconSource = source;
                }

                return _formIcon;
            }
        }

        #region Windows Dark Mode Title Bar Support

        // Windows API for dark mode title bar (Windows 10 build 17763+ / Windows 11)
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        /// <summary>
        /// Determines if the current theme is a dark theme based on background color luminance
        /// </summary>
        public static bool IsDarkTheme
        {
            get
            {
                // Calculate perceived luminance using the formula for relative luminance
                // A value below 128 is considered dark
                double luminance = 0.299 * BGColor.R + 0.587 * BGColor.G + 0.114 * BGColor.B;
                return luminance < 128;
            }
        }

        /// <summary>
        /// Applies Windows dark mode to a form's title bar if using a dark theme.
        /// Only works on Windows 10 build 17763+ and Windows 11.
        /// If the handle is not yet created, it will be applied when the handle is created.
        /// </summary>
        /// <param name="form">The form to apply dark mode to</param>
        public static void ApplyDarkModeToTitleBar(Form form)
        {
            if (form == null || form.IsDisposed)
                return;

            // Only apply on Windows platform
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return;

            // If handle isn't created yet, hook into HandleCreated event
            if (!form.IsHandleCreated)
            {
                form.HandleCreated += Form_HandleCreated;
                return;
            }

            ApplyDarkModeToTitleBarInternal(form);
        }

        /// <summary>
        /// Event handler for forms whose handle wasn't created when ApplyDarkModeToTitleBar was called
        /// </summary>
        private static void Form_HandleCreated(object sender, EventArgs e)
        {
            if (sender is Form form)
            {
                form.HandleCreated -= Form_HandleCreated;
                ApplyDarkModeToTitleBarInternal(form);
            }
        }

        /// <summary>
        /// Internal method that actually applies the dark mode attribute to the window
        /// </summary>
        private static void ApplyDarkModeToTitleBarInternal(Form form)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated)
                return;

            try
            {
                int useDarkMode = IsDarkTheme ? 1 : 0;

                // Try the newer attribute first (Windows 10 20H1+), then fall back to older one
                int result = DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDarkMode, sizeof(int));

                if (result != 0)
                {
                    // Fall back to the older attribute for Windows 10 versions before 20H1
                    DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDarkMode, sizeof(int));
                }
            }
            catch (Exception ex)
            {
                log.Debug("Failed to apply dark mode to title bar: " + ex.Message);
            }
        }

        #endregion

        #region Scroll bars

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        [DllImport("user32.dll")]
        private static extern bool GetComboBoxInfo(IntPtr hWnd, ref COMBOBOXINFO pcbi);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct COMBOBOXINFO
        {
            public int cbSize;
            public RECT rcItem;
            public RECT rcButton;
            public int stateButton;
            public IntPtr hwndCombo;
            public IntPtr hwndItem;
            public IntPtr hwndList;
        }

        // the windows given the dark style, to give back the standard one when the theme turns light
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> darkScrollBars =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();

        /// <summary>
        /// Gives the scroll bars of a control, and of everything in it, Windows' dark style where they sit on a dark
        /// background (the control's own, which is the theme's unless it sets one) and the standard style elsewhere.
        /// Native scroll bars can't take other colours; the dark style is Windows 10 1809 and later's, and older Windows
        /// keeps the standard one. Applied again each time a control's window is created, and on each theme change.
        /// </summary>
        public static void ApplyScrollBarTheme(Control control)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || Program.MONO)
                return;

            ThemeScrollBars(control);
        }

        private static void ThemeScrollBars(Control control)
        {
            if (control is ScrollableControl || control is TextBoxBase || control is ListBox || control is ListView ||
                control is TreeView || control is ScrollBar || control is ComboBox)
            {
                // once per control, however often the theme is applied
                control.HandleCreated -= ScrollBarControl_HandleCreated;
                control.HandleCreated += ScrollBarControl_HandleCreated;
                if (control.IsHandleCreated)
                    SetScrollBarStyle(control);
            }

            // a grid's scroll bars are controls in it
            foreach (Control child in control.Controls)
                ThemeScrollBars(child);
        }

        private static void ScrollBarControl_HandleCreated(object sender, EventArgs e)
        {
            SetScrollBarStyle((Control) sender);
        }

        private static bool IsDark(Color back)
        {
            // a see-through control shows what is behind it: the theme's background
            if (back.A < 255)
                back = BGColor;
            return 0.299 * back.R + 0.587 * back.G + 0.114 * back.B < 128;
        }

        private static void SetScrollBarStyle(Control control)
        {
            try
            {
                bool dark = IsDark(control.BackColor);
                bool wasDark = darkScrollBars.TryGetValue(control, out _);
                if (!dark && !wasDark)
                    return; // leave the standard style, or a control's own (a list's "explorer"), alone

                // back from dark: lists and trees to Explorer's style, the rest to the standard one
                string style = dark ? "DarkMode_Explorer" : control is ListView || control is TreeView ? "explorer" : null;

                // a dropdown's are on its list, a window of its own
                var handle = control.Handle;
                if (control is ComboBox)
                {
                    var info = new COMBOBOXINFO {cbSize = Marshal.SizeOf(typeof(COMBOBOXINFO))};
                    if (!GetComboBoxInfo(handle, ref info) || info.hwndList == IntPtr.Zero)
                        return;
                    handle = info.hwndList;
                }

                SetWindowTheme(handle, style, null);

                if (dark && !wasDark)
                    darkScrollBars.Add(control, new object());
                else if (!dark)
                    darkScrollBars.Remove(control);
            }
            catch (Exception ex)
            {
                log.Debug("Failed to theme scroll bars: " + ex.Message);
            }
        }

        #endregion


        public static void GetThemesList()
        {

            String runningDir = Settings.GetRunningDirectory();
            String userDir = Settings.GetUserDataDirectory();

            if (ThemeNames == null)
            {
                ThemeNames = new List<String>();
            }
            else
            {
                ThemeNames.Clear();
            }

            try
            {
                //Get default themes from program directory (system themes are read only)
                var themeFiles = Directory.EnumerateFiles(runningDir, "*.mpsystheme");
                foreach (string currentFile in themeFiles)
                {
                    ThemeNames.Add(Path.GetFileName(currentFile));
                }
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }

            try
            {
                //Get theme files from user directory (user themes can be overwritten)
                var themeFiles = Directory.EnumerateFiles(userDir, "*.mpusertheme");
                foreach (string currentFile in themeFiles)
                {
                    ThemeNames.Add(Path.GetFileName(currentFile));
                }
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }


        public static void LoadTheme(string strThemeName)
        {

            string themeFileToLoad = "";

            Console.WriteLine(strThemeName + " theme is loading");

            ThemeManager.GetThemesList();
            
            //check theme extension to determine location (mpsystheme is in the program directory, mpusertheme is in the userdata directory)
            if (Path.GetExtension(strThemeName).Equals(".mpsystheme", StringComparison.OrdinalIgnoreCase))
            {
                themeFileToLoad = Settings.GetRunningDirectory() + strThemeName;
            }
            else
            {
                themeFileToLoad = Settings.GetUserDataDirectory() + strThemeName;
            }

            try
            {
                ThemeManager.thmColor = ThemeManager.ReadFromXmlFile<ThemeColorTable>(themeFileToLoad);
                if (ThemeManager.thmColor != null)
                    ThemeManager.thmColor.strThemeName = strThemeName;

            }
            catch
            {
                ThemeManager.thmColor = new ThemeColorTable(); //Init colortable
                ThemeManager.thmColor.InitColors();
            }

            if (ThemeManager.thmColor == null)
            {
                ThemeManager.thmColor = new ThemeColorTable(); //Init colortable
                ThemeManager.thmColor.InitColors();
            }

            //Copy color values to the ThemeManager color variables
            ThemeManager.thmColor.SetTheme();
            Settings.Instance["theme"] = ThemeManager.thmColor.strThemeName;
        }




        public static void StartThemeEditor()
        {
            new ThemeEditor().ShowDialog();
        }

        /// <summary>
        /// Recolors non-transparent, non-white pixels in an image to the theme's accent color (BannerColor2).
        /// Used for theming menu icons.
        /// </summary>
        /// <param name="original">The original image to recolor</param>
        /// <returns>A new image with accent pixels recolored to BannerColor2</returns>
        public static Image RecolorMenuIcon(Image original, int targetSize = 32)
        {
            if (original == null)
                return null;

            // Determine if theme is light based on background color brightness
            int bgBrightness = (BGColor.R + BGColor.G + BGColor.B) / 3;
            bool isLightTheme = bgBrightness > 128;

            // First, scale the image with high-quality anti-aliasing
            Bitmap scaled = new Bitmap(targetSize, targetSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(scaled))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
                g.DrawImage(original, 0, 0, targetSize, targetSize);
            }

            // Now recolor the scaled image
            Bitmap result = new Bitmap(targetSize, targetSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

            for (int y = 0; y < scaled.Height; y++)
            {
                for (int x = 0; x < scaled.Width; x++)
                {
                    Color pixel = scaled.GetPixel(x, y);

                    // Skip transparent pixels
                    if (pixel.A == 0)
                    {
                        result.SetPixel(x, y, pixel);
                        continue;
                    }

                    // Handle white/near-white pixels (R, G, B all > 240)
                    if (pixel.R > 240 && pixel.G > 240 && pixel.B > 240)
                    {
                        // On light themes, make white pixels black for visibility
                        if (isLightTheme)
                            result.SetPixel(x, y, Color.FromArgb(pixel.A, 0, 0, 0));
                        else
                            result.SetPixel(x, y, pixel);
                        continue;
                    }

                    // Recolor to BannerColor2, preserving alpha
                    result.SetPixel(x, y, Color.FromArgb(pixel.A, BannerColor2.R, BannerColor2.G, BannerColor2.B));
                }
            }

            scaled.Dispose();
            return result;
        }

        public static void ApplyThemeTo(object control)
        {
            if (control is Control)
                ApplyThemeTo(control as Control);
        }

        /// <summary>
        /// Styles a button that should not draw the eye, such as a destructive one, as a chip of the page's background with
        /// the page's text color. ApplyThemeTo leaves it alone (IgnoreTheme).
        /// </summary>
        public static void ApplyPlainButtonTheme(MyButton but)
        {
            but.IgnoreTheme = true;
            but.BGGradTop = Look.Blend(BGColor, TextColor, 0.09);
            but.BGGradBot = but.BGGradTop;
            but.TextColor = TextColor;
            but.TextColorNotEnabled = ButtonTextColorNotEnabled;
            but.Outline = ButBorder;
            but.ColorMouseDown = ColorMouseDown;
            but.ColorMouseOver = ColorMouseOver;
            but.ColorNotEnabled = ColorNotEnabled;
        }

        /// <summary>
        /// Will recursively apply the current theme to 'control' unless the control has the
        /// PreventTheming attribute
        /// </summary>
        /// <param name="control"></param>
        public static void ApplyThemeTo(Control control)
        {
            if (control is ContainerControl)
                ((ContainerControl)control).AutoScaleMode = AutoScaleMode.None;

            if (control.GetType().IsDefined(typeof(PreventThemingAttribute)))
                return;

            ApplyTheme(control, 0);
            ApplyScrollBarTheme(control);
            ThemeMenus(control);
            ThemeParts(control);

            // Apply Windows dark mode and icon to title bar if this is a form
            if (control is Form form)
            {
                ApplyDarkModeToTitleBar(form);
                if (Program.IconFile != null)
                    form.Icon = FormIcon;
            }
        }


        // every right-click menu in it, or itself where it is one, has the one look
        private static void ThemeMenus(Control control)
        {
            if (control is ContextMenuStrip menu)
                ThemedMenuRenderer.Apply(menu);
            if (control.ContextMenuStrip != null)
                ThemedMenuRenderer.Apply(control.ContextMenuStrip);

            foreach (Control child in control.Controls)
                ThemeMenus(child);
        }

        // Windows' own controls are drawn in the app's look, each by the class that has its kind's. The classes are given a
        // control once, however often the theme is applied
        private static void ThemeParts(Control control)
        {
            switch (control)
            {
                case ComboBox box:
                    // Windows works out its own list's height again for each item it is given, which took a page of long ones
                    // seconds to show. Off, they fill several times as fast. Before it is made, as turning it off makes it again
                    if (!box.IsHandleCreated)
                    {
                        box.IntegralHeight = false;
                        box.MaxDropDownItems = 30;
                    }

                    ComboLook.Apply(box);
                    break;
                // one that draws its own nodes or items is left to that
                case TreeView tree when tree.DrawMode == TreeViewDrawMode.Normal:
                    if (NativeLook.IsWindows)
                        TreeLook.Apply(tree);
                    break;
                case ListView list when list.GetType() == typeof(ListView) && list.View == View.Details && !list.OwnerDraw:
                    if (NativeLook.IsWindows)
                        ListLook.Apply(list);
                    break;
                case TabControl tabs:
                    TabLook.Apply(tabs);
                    break;
                default:
                    ControlLook.Apply(control);
                    break;
            }

            foreach (Control child in control.Controls)
                ThemeParts(child);
        }

        public static Color getQvNumberColor()
        {
            //The mix color is set to the inverse of background color, so white background will get dark colors
            Color mix = Color.FromArgb(ThemeManager.BGColor.ToArgb() ^ 0xffffff);

            Random random = new Random();

            int red = random.Next(256);
            int green = random.Next(256);
            int blue = random.Next(256);

            // mix the color
            if (mix != null)
            {
                red = (red + mix.R) / 2;
                green = (green + mix.G) / 2;
                blue = (blue + mix.B) / 2;
            }

            var col = Color.FromArgb(red, green, blue);
            return col;
        }

        public static void doxamlgen()
        {
            var asm = Assembly.GetExecutingAssembly();

            var temp = asm.GetTypes().Select(a =>
            {
                if (a.IsSubclassOf(typeof(Control)))
                {
                    try
                    {
                        return (Control)Activator.CreateInstance(a);
                    }
                    catch { }
                }

                return null;
            }).ToList();

            asm = typeof(ImageLabel).Assembly;

            var temp2 = asm.GetTypes().Select(a =>
            {
                if (a.IsSubclassOf(typeof(Control)))
                {
                    try
                    {
                        return (Control)Activator.CreateInstance(a);
                    }
                    catch { }
                }

                return null;
            }).ToList();

            temp.AddRange(temp2);

            foreach (var ctl in temp)
            {
                if (ctl == null)
                    continue;

                xaml(ctl);

                html(ctl);
            }
        }

        public static void html(Control control)
        {
            Type ty = control.GetType();

            StreamWriter st = new StreamWriter(File.Open(ty.FullName + ".html", FileMode.Create));

            dohtmlctls(control, st);

            st.Close();
        }

        private static void dohtmlctls(Control control, StreamWriter st, int x = 0, int y = 0)
        {
            foreach (Control ctl in control.Controls)
            {
                var font = "font-family:" + ctl.Font.FontFamily + ";";
                var fontsize = "font-size:" + ctl.Font.SizeInPoints + "pt;";
                var fontcol = "color:" + System.Drawing.ColorTranslator.ToHtml(ctl.ForeColor) + ";";
                var bgcol = "background-color:" + System.Drawing.ColorTranslator.ToHtml(ctl.BackColor) + ";";

                if (ctl.Parent != null)
                {
                    if (ctl.Parent.Font == ctl.Font)
                        font = "";
                    if (ctl.Parent.ForeColor == ctl.ForeColor)
                        font = "";
                    if (ctl.Parent.BackColor == ctl.BackColor)
                        font = "";
                }

                if (ctl.AutoSize == false)
                {
                    st.WriteLine(@"<div class='" + ctl.GetType() + " " + ctl.Name + @"' " +
                                 "style='" + font + fontsize + fontcol + bgcol +
                                 "overflow:hidden;position: absolute; top: " + (y + ctl.Location.Y) + "; left: " +
                                 (x + ctl.Location.X) + ";width:" + ctl.Width + ";height:" + ctl.Height + ";' >");
                }
                else
                {
                    st.WriteLine(@"<div class='" + ctl.GetType() + " " + ctl.Name + @"' " +
                                 "style='" + font + fontsize + fontcol + bgcol +
                                 "overflow:hidden;position: absolute; top: " + (y + ctl.Location.Y) + "; left: " +
                                 (x + ctl.Location.X) + ";' >");
                }

                if (ctl.GetType() == typeof(ComboBox) || ctl.GetType() == typeof(MavlinkComboBox))
                {
                    st.WriteLine(@"<select name='{0}'>", ctl.Name);
                    (ctl as ComboBox).Items.ForEach(a => st.WriteLine(@"<option value='{0}'>{1}</option>", a, a));
                    st.WriteLine(@"</select>");
                }
                else if (ctl.GetType() == typeof(TextBox))
                {
                    st.WriteLine(@"<input name='{0}' value='{1}'>", ctl.Name, ctl.Text);
                    st.WriteLine(@"</input>");
                }
                else if (ctl.GetType() == typeof(TrackBar))
                {
                    var tb = ctl as TrackBar;
                    st.WriteLine(@"<input name='{0}' type='range' style=' width:100%; height:100%;' value='{1}' orient='{2}'>", ctl.Name, ctl.Text, tb.Orientation == Orientation.Vertical ? "vertical" : "horizontal");
                    st.WriteLine(@"</input>");
                }
                else if (ctl.GetType() == typeof(NumericUpDown))
                {
                    st.WriteLine(@"<input name='{0}' type='number'>", ctl.Name);
                    st.Write(ctl.Text);
                    st.WriteLine(@"</input>");
                }
                else if (ctl.GetType() == typeof(DomainUpDown))
                {
                    st.WriteLine(@"<input name='{0}' type='number'>", ctl.Name);
                    st.Write(ctl.Text);
                    st.WriteLine(@"</input>");
                }
                else if (ctl.GetType() == typeof(RadioButton))
                {
                    st.WriteLine(@"<input name='{0}' type='radio'>", ctl.Name);
                    st.Write(ctl.Text);
                    st.WriteLine(@"</input>");
                }
                else if (ctl.GetType() == typeof(CheckBox))
                {
                    st.WriteLine(@"<input name='{0}' type='checkbox'>", ctl.Name);
                    st.Write(ctl.Text);
                    st.WriteLine(@"</input>");
                }
                else if (ctl.GetType() == typeof(MyButton) || ctl.GetType() == typeof(Button))
                {
                    st.WriteLine(@"<input name='{0}' type='button' value='{1}'>", ctl.Name, ctl.Text);

                    st.WriteLine(@"</input>");
                }
                else if (ctl.GetType() == typeof(MyLabel) || ctl.GetType() == typeof(Label))
                {
                    st.Write(ctl.Text);
                }
                else if (ctl.GetType() == typeof(FlowLayoutPanel))
                {
                    var flow = ctl as FlowLayoutPanel;

                    st.Write(ctl.Text);
                }
                else if (ctl.GetType() == typeof(VerticalProgressBar2))
                {
                    st.WriteLine(@"<progress name='{0}' type='button' value='{1}' style=' width:100%; height:100%;    margin-top: 100px;    margin-left: -50px;    transform: rotate(90deg);'>", ctl.Name, ctl.Text);

                    st.WriteLine(@"</progress>");
                }
                else
                {
                    st.Write(ctl.Text);
                }

                if (ctl.Controls.Count > 0)
                {
                    dohtmlctls(ctl, st, 0, 0);
                }

                st.WriteLine(@"</div>");
            }
        }

        static object locker = new object();

        public static void xaml(Control control)
        {
            try
            {
                lock (locker)
                {
                    Type ty = control.GetType();

                    StreamWriter st = new StreamWriter(File.Open(ty.FullName + ".xaml", FileMode.Create));

                    string header = @"<UserControl x:Class=""" + ty.FullName + @""" d:DesignHeight=""" + control.Height +
                                    @""" d:DesignWidth=""" + control.Width + @"""
xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
xmlns:mc=""http://schemas.openxmlformats.org/markup-compatibility/2006""
xmlns:d=""http://schemas.microsoft.com/expression/blend/2008""
xmlns:xctk=""http://schemas.xceed.com/wpf/xaml/toolkit""
xmlns:BackstageView=""using:MissionPlanner.Controls.BackstageView""
xmlns:Controls=""using:MissionPlanner.Controls""
xmlns:GCSViews=""using:MissionPlanner.GCSViews""
xmlns:Wizard=""using:MissionPlanner.Wizard""
xmlns:ConfigurationView=""using:MissionPlanner.GCSViews.ConfigurationView""
xmlns:Custom=""using:Custom""
xmlns:controls=""using:Microsoft.Toolkit.Uwp.UI.Controls""
xmlns:PreFlight=""using:MissionPlanner.Controls.PreFlight""
mc:Ignorable=""d""
> <Grid>";

                    st.Write(header);

                    doxamlctls(control, st);

                    string footer = "</Grid></UserControl>";

                    st.Write(footer);

                    st.Close();

                    var ctl = control;

                    File.WriteAllText(ctl.GetType().FullName + ".xaml.cs", @"namespace " + ctl.GetType().Namespace + " { public partial class " + ctl.GetType().Name + "{public " + ctl.GetType().Name + "(){this.InitializeComponent();}}}");

                }
            }
            catch
            {
            }
        }

        private static void doxamlctls(Control control, StreamWriter st)
        {
            foreach (Control ctl in control.Controls)
            {
                if (ctl is QuickView || ctl is ServoOptions || ctl is ModifyandSet
                    || ctl is Coords /*|| ctl is AGaugeApp.AGauge*/|| ctl is MissionPlanner.Controls.HUD
                    || ctl is ImageLabel || ctl is RelayOptions || ctl is CheckListControl
                    || ctl is MavlinkCheckBox)
                {
                    //   st.WriteLine(@"<WindowsFormsHost HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X + "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @""" Height=""" + ctl.Height + @""">");

                    string[] names = ctl.GetType().FullName.Split(new char[] { '.' });

                    string name = names[names.Length - 2] + ":" + names[names.Length - 1];

                    st.WriteLine(@"<" + name + @" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" +
                                 ctl.Location.X + "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width +
                                 @""" Height=""" + ctl.Height + @"""></" + name + ">");


                    //st.WriteLine(@"</WindowsFormsHost>");
                }
                else if (ctl is Label || ctl is MyLabel)
                {
                    var label = String.Format(
                        "<{0} Name=\"{1}\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Top\" " +
                        "FontFamily=\"Microsoft Sans Serif\" FontSize=\"{7}\" Margin=\"{3},{4},0,0\" Width=\"{6}\" Height=\"{5}\">{2}</{0}>",
                        "TextBlock", ctl.Name, ctl.Text, ctl.Location.X, ctl.Location.Y,
                        ctl.Size.Height, ctl.Size.Width, ctl.Font.Size);

                    st.WriteLine(label);
                }
                else if (ctl is ComboBox)
                {
                    var label = String.Format(
                        "<{0} Name=\"{1}\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Top\" " +
                        "FontFamily=\"Microsoft Sans Serif\" FontSize=\"{7}\" Margin=\"{3},{4},0,0\" Width=\"{6}\" Height=\"{5}\"></{0}>",
                        "ComboBox", ctl.Name, ctl.Text, ctl.Location.X, ctl.Location.Y,
                        ctl.Size.Height, ctl.Size.Width, ctl.Font.Size);

                    st.WriteLine(label);
                }
                else if (ctl is TextBox)
                {
                    var label = String.Format(
                        "<{0} Name=\"{1}\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Top\" " +
                        "FontFamily=\"Microsoft Sans Serif\" Text=\"{2}\" FontSize=\"{7}\" Margin=\"{3},{4},0,0\" Width=\"{6}\" Height=\"{5}\"></{0}>",
                        "TextBox", ctl.Name, ctl.Text, ctl.Location.X, ctl.Location.Y,
                        ctl.Size.Height, ctl.Size.Width, ctl.Font.Size);

                    st.WriteLine(label);
                }
                else if (ctl is NumericUpDown)
                {
                    st.WriteLine(@"<Custom:DecimalUpDown Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @"""></Custom:DecimalUpDown>");
                }
                else if (ctl is RichTextBox)
                {
                    st.WriteLine(@"<TextBlock Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @""" Height=""" + ctl.Height +
                                 @""">" + ctl.Text + "</TextBlock>");
                }
                else if (ctl is MyButton)
                {
                    var label = String.Format(
                        "<{0} Name=\"{1}\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Top\" " +
                        "FontFamily=\"Microsoft Sans Serif\" FontSize=\"{7}\" Margin=\"{3},{4},0,0\" Width=\"{6}\" Height=\"{5}\">{2}</{0}>",
                        "Button", ctl.Name, ctl.Text, ctl.Location.X, ctl.Location.Y,
                        ctl.Size.Height, ctl.Size.Width, ctl.Font.Size);

                    st.WriteLine(label);
                }
                else if (ctl is Button)
                {
                    var label = String.Format(
                        "<{0} Name=\"{1}\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Top\" " +
                        "FontFamily=\"Microsoft Sans Serif\" FontSize=\"{7}\" Margin=\"{3},{4},0,0\" Width=\"{6}\" Height=\"{5}\">{2}</{0}>",
                        "Button", ctl.Name, ctl.Text, ctl.Location.X, ctl.Location.Y,
                        ctl.Size.Height, ctl.Size.Width, ctl.Font.Size);

                    st.WriteLine(label);
                }
                else if (ctl is CheckBox)
                {
                    var label = String.Format(
                        "<{0} Name=\"{1}\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Top\" " +
                        "FontFamily=\"Microsoft Sans Serif\" FontSize=\"{7}\" Margin=\"{3},{4},0,0\" Width=\"{6}\" Height=\"{5}\">{2}</{0}>",
                        "CheckBox", ctl.Name, ctl.Text, ctl.Location.X, ctl.Location.Y,
                        ctl.Size.Height, ctl.Size.Width, ctl.Font.Size);

                    st.WriteLine(label);
                }
                else if (ctl is RadioButton)
                {
                    var label = String.Format(
                        "<{0} Name=\"{1}\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Top\" " +
                        "FontFamily=\"Microsoft Sans Serif\" FontSize=\"{7}\" Margin=\"{3},{4},0,0\" Width=\"{6}\" Height=\"{5}\">{2}</{0}>",
                        "RadioButton", ctl.Name, ctl.Text, ctl.Location.X, ctl.Location.Y,
                        ctl.Size.Height, ctl.Size.Width, ctl.Font.Size);

                    st.WriteLine(label);
                }
                else if (ctl is PictureBox)
                {
                    st.WriteLine(@"<Image Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @""" Height=""" + ctl.Height +
                                 @""">" + ctl.Text + "</Image>");
                }
                else if (ctl is TrackBar)
                {
                    if (((TrackBar)ctl).Orientation == Orientation.Horizontal)
                        st.WriteLine(@"<Slider Name=""" + ctl.Name +
                                     @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" +
                                     ctl.Location.X + "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width +
                                     @""" Height=""" + ctl.Height + @""">" + ctl.Text + "</Slider>");
                    else
                        st.WriteLine(@"<Slider Name=""" + ctl.Name +
                                     @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" +
                                     ctl.Location.X + "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width +
                                     @""" Height=""" + ctl.Height + @""" Orientation=""Vertical"">" + ctl.Text +
                                     "</Slider>");
                }
                else if (ctl is VerticalProgressBar || ctl is VerticalProgressBar2)
                {
                    st.WriteLine(@"<ProgressBar Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" +
                                 ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Height + @""" Height=""" + ctl.Width +
                                 @""" >" + @"    <ProgressBar.RenderTransform>
                <CompositeTransform Rotation=""90"" TranslateX=""" + ctl.Width + @"""/>
            </ProgressBar.RenderTransform>" + ctl.Text + " </ProgressBar>");
                }
                else if (ctl is ProgressBar || ctl is HorizontalProgressBar2 || ctl is HorizontalProgressBar)
                {
                    st.WriteLine(@"<ProgressBar Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @""" Height=""" + ctl.Height +
                                 @""">" + ctl.Text + "</ProgressBar>");
                }
                else if (ctl is DataGridView)
                {
                    st.WriteLine(@"<controls:DataGrid Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @""">" + ctl.Text +
                                 "</controls:DataGrid>");
                }
                else if (ctl is GroupBox)
                {
                    st.WriteLine(@"<Grid Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @""" Height=""" + ctl.Height +
                                 @""">");

                    if (ctl.Controls.Count > 0)
                        doxamlctls(ctl, st);

                    st.WriteLine(@"</Grid>");
                }
                else if (ctl is TabControl)
                {/*
                    st.WriteLine(@"<TabView Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @""" Height=""" + ctl.Height +
                                 @""">");
                                 
                    if (ctl.Controls.Count > 0)
                        doxamlctls(ctl, st);

                    st.WriteLine(@"</TabView>");*/
                }
                else if (ctl is TabPage)
                {
                    /*
                    st.WriteLine(@"<TabViewItem Name=""" + ctl.Name + @""" Header=""" + ctl.Text +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" ><Grid Width=""" +
                                 ctl.Width + @""" Height=""" + ctl.Height + @""">");

                    if (ctl.Controls.Count > 0)
                        doxamlctls(ctl, st);

                    st.WriteLine(@"</Grid></TabViewItem>");
                    */
                }
                else if (ctl is SplitContainer)
                {
                    st.WriteLine(@"<Grid Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @""" Height=""" + ctl.Height +
                                 @""">");

                    if (ctl.Controls.Count > 0)
                        doxamlctls(ctl, st);

                    st.WriteLine(@"</Grid>");
                }
                else if (ctl is SplitterPanel)
                {
                    st.WriteLine(@"<Grid HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" +
                                 ctl.Location.X + "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width +
                                 @""" Height=""" + ctl.Height + @""">");

                    if (ctl.Controls.Count > 0)
                        doxamlctls(ctl, st);

                    st.WriteLine(@"</Grid>");
                }
                else if (ctl is Panel || ctl is BSE.Windows.Forms.Panel)
                {
                    st.WriteLine(@"<Grid Name=""" + ctl.Name +
                                 @""" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Margin=""" + ctl.Location.X +
                                 "," + ctl.Location.Y + @",0,0"" Width=""" + ctl.Width + @""" Height=""" + ctl.Height +
                                 @""">");

                    if (ctl.Controls.Count > 0)
                        doxamlctls(ctl, st);

                    st.WriteLine(@"</Grid>");
                }
                else
                {
                    //<WindowsFormsHost HorizontalAlignment="Left" Height="185.075" Margin="35.821,477.612,0,0" VerticalAlignment="Top" Width="608.179"/>

                    Console.WriteLine("XAML fail " + ctl.GetType().FullName);
                    if (ctl.Controls.Count > 0)
                    {
                        doxamlctls(ctl, st);
                    }
                }
            }
        }
        private static void ApplyCustomTheme(Control temp, int level)
        {
            if (level == 0)
            {
                temp.BackColor = BGColor;
                temp.ForeColor = TextColor;
            }

            foreach (Control ctl in temp.Controls)
            {
                if (ctl.GetType() == typeof(Panel))
                {
                    if (ctl.Tag?.ToString() != "IgnoreTheme")
                    {
                        ctl.BackColor = BGColor;
                        ctl.ForeColor = TextColor;
                    }
                }
                else if (ctl.GetType() == typeof(GroupBox))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl is TreeView)
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    TreeView txtr = (TreeView)ctl;
                    txtr.LineColor = TextColor;
                }
                else if (ctl.GetType() == typeof(ListView))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(SplitContainer))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    SplitContainer txtr = (SplitContainer)ctl;
                    ApplyCustomTheme(txtr.Panel1, level);
                    ApplyCustomTheme(txtr.Panel2, level);
                }
                else if (ctl.GetType() == typeof(MyLabel))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(Button))
                {
                    ctl.ForeColor = TextColor;
                    ctl.BackColor = ButBG;
                }
                else if (ctl.GetType() == typeof(MyButton))
                {
                    Controls.MyButton but = (MyButton)ctl;
                    if (!but.IgnoreTheme)
                    {
                        but.BGGradTop = ButBG;
                        try
                        {
                            but.BGGradBot = Color.FromArgb(ButBG.ToArgb() - 0x333333);
                        }
                        catch
                        {
                        }
                        but.TextColor = TextColor;
                        but.Outline = ButBorder;
                    }
                }
                else if (ctl.GetType() == typeof(TextBox))
                {
                    ctl.BackColor = ControlBGColor;
                    ctl.ForeColor = TextColor;
                    TextBox txt = (TextBox)ctl;
                    if (!ControlLook.Works)
                        txt.BorderStyle = BorderStyle.None;
                }
                else if (ctl.GetType() == typeof(DomainUpDown))
                {
                    ctl.BackColor = ControlBGColor;
                    ctl.ForeColor = TextColor;
                    DomainUpDown txt = (DomainUpDown)ctl;
                    if (!ControlLook.Works)
                        txt.BorderStyle = BorderStyle.None;
                }
                else if (ctl.GetType() == typeof(GroupBox) || ctl.GetType() == typeof(UserControl))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(ZedGraph.ZedGraphControl))
                {
                    var zg1 = (ZedGraph.ZedGraphControl)ctl;
                    zg1.GraphPane.Chart.Fill = new ZedGraph.Fill(ControlBGColor);
                    zg1.GraphPane.Fill = new ZedGraph.Fill(BGColor);

                    foreach (ZedGraph.LineItem li in zg1.GraphPane.CurveList)
                        li.Line.Width = 2;

                    zg1.GraphPane.Title.FontSpec.FontColor = TextColor;

                    zg1.GraphPane.XAxis.MajorTic.Color = TextColor;
                    zg1.GraphPane.XAxis.MinorTic.Color = TextColor;
                    zg1.GraphPane.YAxis.MajorTic.Color = TextColor;
                    zg1.GraphPane.YAxis.MinorTic.Color = TextColor;
                    zg1.GraphPane.Y2Axis.MajorTic.Color = TextColor;
                    zg1.GraphPane.Y2Axis.MinorTic.Color = TextColor;

                    zg1.GraphPane.XAxis.MajorGrid.Color = TextColor;
                    zg1.GraphPane.YAxis.MajorGrid.Color = TextColor;
                    zg1.GraphPane.Y2Axis.MajorGrid.Color = TextColor;

                    zg1.GraphPane.YAxis.Scale.FontSpec.FontColor = TextColor;
                    zg1.GraphPane.YAxis.Title.FontSpec.FontColor = TextColor;
                    zg1.GraphPane.Y2Axis.Title.FontSpec.FontColor = TextColor;
                    zg1.GraphPane.Y2Axis.Scale.FontSpec.FontColor = TextColor;

                    zg1.GraphPane.XAxis.Scale.FontSpec.FontColor = TextColor;
                    zg1.GraphPane.XAxis.Title.FontSpec.FontColor = TextColor;

                    zg1.GraphPane.Legend.Fill = new ZedGraph.Fill(ControlBGColor);
                    zg1.GraphPane.Legend.FontSpec.FontColor = TextColor;
                }
                else if (ctl.GetType() == typeof(BSE.Windows.Forms.Panel) || ctl.GetType() == typeof(SplitterPanel))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor; // Color.FromArgb(0xe6, 0xe8, 0xea);
                }
                else if (ctl.GetType() == typeof(RadialGradientBG))
                {
                    var rbg = ctl as RadialGradientBG;
                    rbg.CenterColor = ControlBGColor;
                    rbg.OutsideColor = ButBG;
                }
                else if (ctl.GetType() == typeof(GradientBG))
                {
                    var rbg = ctl as GradientBG;
                    rbg.CenterColor = ControlBGColor;
                    rbg.OutsideColor = ButBG;
                }
                else if (ctl.GetType() == typeof(Form))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    if (Program.IconFile != null)
                        ((Form)ctl).Icon = FormIcon;
                }
                else if (ctl.GetType() == typeof(RichTextBox))
                {

                    if ((ctl.Name == "TXT_terminal") && !MainV2.TerminalTheming)
                    {
                        RichTextBox txtr = (RichTextBox)ctl;
                        txtr.BorderStyle = BorderStyle.None;
                        txtr.ForeColor = Color.White;
                        txtr.BackColor = Color.Black;
                    }
                    else
                    {

                        ctl.BackColor = ControlBGColor;
                        ctl.ForeColor = TextColor;
                        RichTextBox txtr = (RichTextBox)ctl;
                        txtr.BorderStyle = BorderStyle.None;
                    }
                }
                else if (ctl.GetType() == typeof(CheckedListBox) || ctl.GetType() == typeof(ListBox))
                {
                    ctl.BackColor = ControlBGColor;
                    ctl.ForeColor = TextColor;
                    var txtr = ctl as ListBox;
                    txtr.BorderStyle = BorderStyle.None;
                }
                else if (ctl.GetType() == typeof(TabPage))
                {
                    ctl.BackColor = BGColor; //ControlBGColor
                    ctl.ForeColor = TextColor;
                    TabPage txtr = (TabPage)ctl;
                    txtr.BorderStyle = BorderStyle.None;
                }
                else if (ctl.GetType() == typeof(TabControl))
                {
                    ctl.BackColor = BGColor; //ControlBGColor
                    ctl.ForeColor = TextColor;
                    TabControl txtr = (TabControl)ctl;
                }
                else if (ctl.GetType() == typeof(DataGridView) || ctl.GetType() == typeof(MyDataGridView))
                {
                    ctl.ForeColor = TextColor;
                    DataGridView dgv = (DataGridView)ctl;
                    dgv.EnableHeadersVisualStyles = false;
                    dgv.BorderStyle = BorderStyle.None;
                    dgv.BackgroundColor = BGColor;
                    DataGridViewCellStyle rs = new DataGridViewCellStyle();
                    rs.BackColor = ControlBGColor;
                    rs.ForeColor = TextColor;
                    dgv.RowsDefaultCellStyle = rs;

                    DataGridViewCellStyle hs = new DataGridViewCellStyle(dgv.ColumnHeadersDefaultCellStyle);
                    hs.BackColor = BGColor;
                    hs.ForeColor = TextColor;

                    dgv.ColumnHeadersDefaultCellStyle = hs;
                    dgv.RowHeadersDefaultCellStyle = hs;

                    dgv.AlternatingRowsDefaultCellStyle.BackColor = BGColor;
                }
                else if (ctl.GetType() == typeof(CheckBox) || ctl.GetType() == typeof(MavlinkCheckBox))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    CheckBox CHK = (CheckBox)ctl;
                    // CHK.FlatStyle = FlatStyle.Flat;
                }
                else if (ctl.GetType() == typeof(ComboBox) || ctl.GetType() == typeof(MavlinkComboBox))
                {
                    ctl.BackColor = BGColorTextBox;
                    ctl.ForeColor = TextColor;
                    ComboBox CMB = (ComboBox)ctl;
                    CMB.FlatStyle = FlatStyle.Flat;
                }
                else if (ctl.GetType() == typeof(NumericUpDown) || ctl.GetType() == typeof(MavlinkNumericUpDown))
                {
                    ctl.BackColor = ControlBGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(TrackBar))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(LinkLabel))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    LinkLabel LNK = (LinkLabel)ctl;
                    LNK.ActiveLinkColor = TextColor;
                    LNK.LinkColor = Look.AccentOn(BGColor);
                    LNK.VisitedLinkColor = Look.AccentOn(BGColor);
                }
                else if (ctl.GetType() == typeof(BackstageView))
                {
                    var bsv = ctl as BackstageView;

                    bsv.BackColor = BGColor;
                    bsv.ButtonsAreaBgColor = ControlBGColor;
                    bsv.HighlightColor2 = Color.FromArgb(0x94, 0xc1, 0x1f);
                    bsv.HighlightColor1 = Color.FromArgb(0x40, 0x57, 0x04);
                    bsv.SelectedTextColor = Color.White;
                    bsv.UnSelectedTextColor = Color.Gray;
                    bsv.ButtonsAreaPencilColor = Color.DarkGray;
                }
                else if (ctl.GetType() == typeof(HorizontalProgressBar2) ||
                         ctl.GetType() == typeof(VerticalProgressBar2))
                {
                    ((HorizontalProgressBar2)ctl).BackgroundColor = ControlBGColor;
                    ((HorizontalProgressBar2)ctl).ValueColor = Color.FromArgb(148, 193, 31);
                }
                else if (ctl.GetType() == typeof(MyProgressBar))
                {
                    ((MyProgressBar)ctl).BGGradBot = ControlBGColor;
                    ((MyProgressBar)ctl).BGGradTop = BGColor;
                }
                else if (ctl.GetType() == typeof(PropertyGrid))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    var pg = ctl as PropertyGrid;
                    pg.LineColor = BGColor;
                    pg.ViewBackColor = ControlBGColor;
                    pg.ViewForeColor = TextColor;
                    pg.HelpBackColor = BGColor;
                    pg.HelpForeColor = TextColor;
                    try
                    {
                        ThemeCategories(pg);
                    }
                    catch (MissingMethodException)
                    {
                        // Mono's has no such colors
                    }
                }

                if (ctl.Controls.Count > 0)
                    ApplyCustomTheme(ctl, 1);
            }
        }

        // On its own: where one of these isn't there (Mono, as on Linux and macOS), the method that has it can't run at
        // all, which would leave every control without its theme.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ThemeCategories(PropertyGrid grid)
        {
#if !LIB
            grid.CategorySplitterColor = BGColor;
            grid.CategoryForeColor = TextColor;
#endif
        }

        private static void ApplyTheme(Control temp, int level)
        {
            if (level == 0)
            {
                temp.BackColor = BGColor;
                temp.ForeColor = TextColor;
            }

            foreach (Control ctl in temp.Controls)
            {
                if (ctl.GetType() == typeof(Label))
                {
                    if (!(ctl.Tag is string && (string)ctl.Tag == "custom"))
                    {
                        ctl.ForeColor = TextColor;
                    }
                }
                else if (ctl.GetType() == typeof(QuickView))
                {
                    //set default QuickView item color to mix with background
                    Color mix = Color.FromArgb(ThemeManager.BGColor.ToArgb() ^ 0xffffff);

                    Controls.QuickView but = (QuickView)ctl;
                    // Don't change the color if there is a defined color already in settings
                    if (Settings.Instance[but.Name+"_color"] != null && Settings.Instance[but.Name+"_color"] != "default")
                    {
                        continue;
                    }
                    if (but.Name == "quickView6")
                    {
                        but.numberColor = Color.FromArgb((0 + mix.R) / 2, (255 + mix.G) / 2, (252 + mix.B) / 2);
                    }
                    else if (but.Name == "quickView5")
                    {
                        but.numberColor = Color.FromArgb((254 + mix.R) / 2, (254 + mix.G) / 2, (86 + mix.B) / 2);
                    }
                    else if (but.Name == "quickView4")
                    {
                        but.numberColor = Color.FromArgb((0 + mix.R) / 2, (255 + mix.G) / 2, (83 + mix.B) / 2);
                    }
                    else if (but.Name == "quickView3")
                    {
                        but.numberColor = Color.FromArgb((255 + mix.R) / 2, (96 + mix.G) / 2, (91 + mix.B) / 2);
                    }
                    else if (but.Name == "quickView2")
                    {
                        but.numberColor = Color.FromArgb((254 + mix.R) / 2, (132 + mix.G) / 2, (46 + mix.B) / 2);
                    }
                    else if (but.Name == "quickView1")
                    {
                        but.numberColor = Color.FromArgb((209 + mix.R) / 2, (151 + mix.G) / 2, (248 + mix.B) / 2);
                    }
                    but.numberColorBackup = but.numberColor;
                    //return;  //return removed to process all quickView controls
                }
                else if (ctl is TreeView)
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    TreeView txtr = (TreeView)ctl;
                    txtr.LineColor = TextColor;
                }
                else if (ctl.GetType() == typeof(ListView))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(SplitContainer))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    SplitContainer txtr = (SplitContainer)ctl;
                    ApplyCustomTheme(txtr.Panel1, level);
                    ApplyCustomTheme(txtr.Panel2, level);
                }
                else if (ctl.GetType() == typeof(Panel))
                {
                    if (ctl.Tag?.ToString() != "IgnoreTheme")
                    {
                        ctl.BackColor = BGColor;
                        ctl.ForeColor = TextColor;
                    }
                }
                else if (ctl.GetType() == typeof(GroupBox))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(MyLabel))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(Button))
                {
                    ctl.ForeColor = ButtonTextColor;
                    ctl.BackColor = ButBG;
                }
                else if (ctl is MyButton but)
                {
                    if (!but.IgnoreTheme)
                    {
                        but.BGGradTop = ButBG;
                        but.BGGradBot = ButBGBot;
                        but.TextColor = ButtonTextColor;
                        but.TextColorNotEnabled = ButtonTextColorNotEnabled;
                        but.Outline = ButBorder;
                        but.ColorMouseDown = ColorMouseDown;
                        but.ColorMouseOver = ColorMouseOver;
                        but.ColorNotEnabled = ColorNotEnabled;
                    }
                }
                else if (ctl.GetType() == typeof(TextBox))
                {
                    ctl.BackColor = BGColorTextBox;             //sets the BG colour of text boxes to specified colour
                    ctl.ForeColor = TextColor;
                    TextBox txt = (TextBox)ctl;
                    // drawn as a field's edge (ControlLook), in the size the box was laid out in
                    if (!ControlLook.Works)
                        txt.BorderStyle = BorderStyle.None;
                }
                else if (ctl.GetType() == typeof(DomainUpDown))
                {
                    ctl.BackColor = ControlBGColor;
                    ctl.ForeColor = TextColor;
                    DomainUpDown txt = (DomainUpDown)ctl;
                    if (!ControlLook.Works)
                        txt.BorderStyle = BorderStyle.None;
                }
                else if (ctl.GetType() == typeof(GroupBox) || ctl.GetType() == typeof(UserControl))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(ZedGraph.ZedGraphControl))
                {
                    var zg1 = (ZedGraph.ZedGraphControl)ctl;

                    foreach (var GraphPane in zg1.MasterPane.PaneList)
                    {
                        GraphPane.Chart.Fill = new ZedGraph.Fill(ZedGraphChartFill);
                        GraphPane.Fill = new ZedGraph.Fill(ZedGraphPaneFill);

                        foreach (ZedGraph.LineItem li in GraphPane.CurveList)
                            li.Line.Width = 2;

                        GraphPane.Title.FontSpec.FontColor = TextColor;

                        GraphPane.XAxis.MajorTic.Color = TextColor;
                        GraphPane.XAxis.MinorTic.Color = TextColor;
                        GraphPane.YAxis.MajorTic.Color = TextColor;
                        GraphPane.YAxis.MinorTic.Color = TextColor;
                        GraphPane.Y2Axis.MajorTic.Color = TextColor;
                        GraphPane.Y2Axis.MinorTic.Color = TextColor;

                        GraphPane.XAxis.MajorGrid.Color = TextColor;
                        GraphPane.YAxis.MajorGrid.Color = TextColor;
                        GraphPane.Y2Axis.MajorGrid.Color = TextColor;

                        GraphPane.YAxis.Scale.FontSpec.FontColor = TextColor;
                        GraphPane.YAxis.Title.FontSpec.FontColor = TextColor;
                        GraphPane.Y2Axis.Title.FontSpec.FontColor = TextColor;
                        GraphPane.Y2Axis.Scale.FontSpec.FontColor = TextColor;

                        GraphPane.XAxis.Scale.FontSpec.FontColor = TextColor;
                        GraphPane.XAxis.Title.FontSpec.FontColor = TextColor;

                        GraphPane.Legend.Fill = new ZedGraph.Fill(ZedGraphLegendFill);
                        GraphPane.Legend.FontSpec.FontColor = TextColor;
                    }
                }
                else if (ctl.GetType() == typeof(BSE.Windows.Forms.Panel) || ctl.GetType() == typeof(SplitterPanel))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(RadialGradientBG)) //not included in original burntkermit theme
                {
                    //    var rbg = ctl as RadialGradientBG;
                    //    rbg.CenterColor = ControlBGColor;
                    //    rbg.OutsideColor = ButBG;
                }
                else if (ctl.GetType() == typeof(GradientBG))
                {
                    //    var rbg = ctl as GradientBG;
                    //    rbg.CenterColor = ControlBGColor;
                    //    rbg.OutsideColor = ButBG;
                }
                else if (ctl.GetType() == typeof(Form))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    if (Program.IconFile != null)
                        ((Form)ctl).Icon = FormIcon;
                }
                else if (ctl.GetType() == typeof(RichTextBox))
                {
                    if ((ctl.Name == "TXT_terminal") && !MainV2.TerminalTheming)
                    {
                        RichTextBox txtr = (RichTextBox)ctl;
                        txtr.BorderStyle = BorderStyle.None;
                        txtr.ForeColor = Color.White;
                        txtr.BackColor = Color.Black;
                    }
                    else
                    {
                        RichTextBox txtr = (RichTextBox)ctl;
                        txtr.BorderStyle = BorderStyle.None;
                        txtr.ForeColor = RTBForeColor;
                        txtr.BackColor = ControlBGColor;
                    }
                }
                else if (ctl.GetType() == typeof(CheckedListBox) || ctl.GetType() == typeof(ListBox))
                {
                    ctl.BackColor = ControlBGColor;
                    ctl.ForeColor = TextColor;
                    var txtr = ctl as ListBox;
                    txtr.BorderStyle = BorderStyle.None;
                }
                else if (ctl.GetType() == typeof(TabPage))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    TabPage txtr = (TabPage)ctl;
                    txtr.BorderStyle = BorderStyle.None;
                }
                else if (ctl.GetType() == typeof(TabControl))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                    TabControl txtr = (TabControl)ctl;
                }
                else if (ctl.GetType() == typeof(DataGridView) || ctl.GetType() == typeof(MyDataGridView))
                {
                    ctl.ForeColor = TextColor;
                    DataGridView dgv = (DataGridView)ctl;
                    dgv.EnableHeadersVisualStyles = false;
                    dgv.BorderStyle = BorderStyle.None;
                    dgv.BackgroundColor = BGColor;
                    DataGridViewCellStyle rs = new DataGridViewCellStyle();
                    rs.BackColor = ControlBGColor;
                    rs.ForeColor = TextColor;
                    dgv.RowsDefaultCellStyle = rs;

                    dgv.AlternatingRowsDefaultCellStyle.BackColor = BGColor;

                    DataGridViewCellStyle hs = new DataGridViewCellStyle(dgv.ColumnHeadersDefaultCellStyle);
                    hs.BackColor = BGColor;
                    hs.ForeColor = TextColor;

                    dgv.ColumnHeadersDefaultCellStyle = hs;
                    dgv.RowHeadersDefaultCellStyle = hs;
                }
                else if (ctl.GetType() == typeof(CheckBox) || ctl.GetType() == typeof(MavlinkCheckBox))
                {
                    if (!(ctl.Tag is string && (string)ctl.Tag == "custom"))
                    {
                        ctl.BackColor = BGColor;
                    }
                    ctl.ForeColor = TextColor;
                    CheckBox CHK = (CheckBox)ctl;
                    // CHK.FlatStyle = FlatStyle.Flat;
                }
                else if (ctl.GetType() == typeof(ComboBox) || ctl.GetType() == typeof(MavlinkComboBox))
                {
                    ctl.BackColor = BGColorTextBox;
                    ctl.ForeColor = TextColor;
                    ComboBox CMB = (ComboBox)ctl;
                    CMB.FlatStyle = FlatStyle.Flat;
                }
                else if (ctl.GetType() == typeof(NumericUpDown) || ctl.GetType() == typeof(MavlinkNumericUpDown))
                {
                    ctl.BackColor = BGColorTextBox;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(TrackBar))
                {
                    ctl.BackColor = BGColor;
                    ctl.ForeColor = TextColor;
                }
                else if (ctl.GetType() == typeof(LinkLabel))
                {
                    ctl.BackColor = System.Drawing.Color.Transparent;
                    ctl.ForeColor = TextColor;
                    LinkLabel LNK = (LinkLabel)ctl;
                    LNK.ActiveLinkColor = TextColor;
                    LNK.LinkColor = Look.AccentOn(BGColor);
                    LNK.VisitedLinkColor = Look.AccentOn(BGColor);
                }
                else if (ctl.GetType() == typeof(BackstageView))
                {
                    var bsv = ctl as BackstageView;

                    bsv.BackColor = BGColor;
                    bsv.ButtonsAreaBgColor = BSVButtonAreaBGColor;
                    bsv.HighlightColor2 = BannerColor2;
                    bsv.HighlightColor1 = BannerColor1;
                    bsv.SelectedTextColor = TextColor;
                    bsv.UnSelectedTextColor = UnselectedTextColour;
                    bsv.ButtonsAreaPencilColor = Color.DarkGray;
                }
                else if (ctl.GetType() == typeof(HorizontalProgressBar2) ||
                         ctl.GetType() == typeof(VerticalProgressBar2))
                {
                    ((HorizontalProgressBar2)ctl).BackgroundColor = ControlBGColor;
                    ((HorizontalProgressBar2)ctl).ValueColor = HorizontalPBValueColor;
                }
                else if (ctl.GetType() == typeof(MyProgressBar))
                {
                    ((MyProgressBar)ctl).BGGradTop = ProgressBarColorTop;
                    ((MyProgressBar)ctl).BGGradBot = ProgressBarColorBot;
                    ((MyProgressBar)ctl).Outline = ProgressBarOutlineColor;        //sets the colour of the progress bar box
                }
                if ((ctl.Controls.Count > 0) && (ctl.GetType() != typeof(QuickView)))      //Do not iterate into quickView type leave labels as they are
                    ApplyTheme(ctl, 1);

            }
        }

        public static void Init()
        {

            thmColor = new ThemeColorTable();


        }

        /// <summary>
        /// Writes the given object instance to an XML file.
        /// <para>Only Public properties and variables will be written to the file. These can be any type though, even other classes.</para>
        /// <para>If there are public properties/variables that you do not want written to the file, decorate them with the [XmlIgnore] attribute.</para>
        /// <para>Object type must have a parameterless constructor.</para>
        /// </summary>
        /// <typeparam name="T">The type of object being written to the file.</typeparam>
        /// <param name="filePath">The file path to write the object instance to.</param>
        /// <param name="objectToWrite">The object instance to write to the file.</param>
        /// <param name="append">If false the file will be overwritten if it already exists. If true the contents will be appended to the file.</param>
        public static void WriteToXmlFile<T>(string filePath, T objectToWrite, bool append = false) where T : new()
        {
            TextWriter writer = null;
            try
            {
                var serializer = new XmlSerializer(typeof(T));
                writer = new StreamWriter(filePath, append);
                serializer.Serialize(writer, objectToWrite);
            }
            finally
            {
                if (writer != null)
                    writer.Close();
            }
        }

        /// <summary>
        /// Reads an object instance from an XML file.
        /// <para>Object type must have a parameterless constructor.</para>
        /// </summary>
        /// <typeparam name="T">The type of object to read from the file.</typeparam>
        /// <param name="filePath">The file path to read the object instance from.</param>
        /// <returns>Returns a new instance of the object read from the XML file.</returns>
        public static T ReadFromXmlFile<T>(string filePath) where T : new()
        {
            TextReader reader = null;

            try
            {
                var serializer = new XmlSerializer(typeof(T));
                reader = new StreamReader(filePath);
                return (T)serializer.Deserialize(reader);
            }
            catch (Exception exception)
            {
                log.Error(exception);
                return default(T);
            }
            finally
            {
                if (reader != null)
                    reader.Close();
            }
        }

    }
}