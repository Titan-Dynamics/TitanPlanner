using System.Drawing;
using System.Windows.Forms;
using MissionPlanner.Utilities;
using ZedGraph;
using Label = System.Windows.Forms.Label;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The one look of a graph: the theme's colors with a faint grid, and colors for its lines that are told apart on them.
    /// <see cref="ThemedGraph"/> is a graph that has it, and <see cref="GraphBar"/> the tools over one.
    /// </summary>
    public static class GraphLook
    {
        /// <summary>The lines' colors, from the first.</summary>
        public static readonly Color[] Lines =
        {
            Color.FromArgb(0x4F, 0xC3, 0xF7), Color.FromArgb(0x81, 0xC7, 0x84), Color.FromArgb(0xF0, 0x62, 0x92),
            Color.FromArgb(0xBA, 0x68, 0xC8), Color.FromArgb(0xFF, 0xD5, 0x4F), Color.FromArgb(0x4D, 0xD0, 0xE1),
            Color.FromArgb(0xE5, 0x73, 0x73), Color.FromArgb(0xA1, 0x88, 0x7F), Color.FromArgb(0x90, 0xA4, 0xAE)
        };

        /// <summary>Gives a graph the theme's colors.</summary>
        public static void Style(GraphPane pane)
        {
            Color back = Look.Page, ink = Look.Ink, grid = Look.Blend(back, ink, 0.16);
            pane.Fill = new Fill(back);
            pane.Title.FontSpec.FontColor = ink;
            pane.Chart.Fill = new Fill(back);
            pane.Chart.Border.Color = grid;
            pane.Legend.Fill = new Fill(back);
            pane.Legend.FontSpec.FontColor = ink;
            foreach (var axis in new Axis[] {pane.XAxis, pane.YAxis})
            {
                axis.Color = grid;
                axis.Scale.FontSpec.FontColor = ink;
                axis.Title.FontSpec.FontColor = ink;
                axis.MajorTic.Color = grid;
                axis.MinorTic.Color = grid;
                axis.MajorGrid.IsVisible = true;
                axis.MajorGrid.Color = grid;
                axis.MajorGrid.DashOn = 1;
                axis.MajorGrid.DashOff = 0;
            }
        }

        /// <summary>Puts its titles in the language in use.</summary>
        public static void Translate(GraphPane pane)
        {
            void Say(ZedGraph.Label title)
            {
                var said = Translations.Of(title.Text);
                if (said != title.Text)
                    title.Text = said;
            }

            Say(pane.Title);
            foreach (var axis in new Axis[] {pane.XAxis, pane.YAxis, pane.Y2Axis})
                Say(axis.Title);
        }

        /// <summary>The app's font for what is written on a graph, at one size however large the graph is.</summary>
        public static void SetFonts(GraphPane pane)
        {
            void Set(FontSpec font, float size, bool bold = false)
            {
                font.Family = Look.Text.Name;
                font.Size = size;
                font.IsBold = bold;
            }

            pane.IsFontsScaled = false;
            Set(pane.Title.FontSpec, 13, true);
            Set(pane.Legend.FontSpec, 12);
            foreach (var axis in new Axis[] {pane.XAxis, pane.YAxis})
            {
                Set(axis.Scale.FontSpec, 12);
                Set(axis.Title.FontSpec, 12);
            }
        }
    }

    /// <summary>
    /// A graph in the app's look, which takes another theme as it is drawn. The theme pass goes by the type, and leaves it alone.
    /// </summary>
    public class ThemedGraph : ZedGraphControl
    {
        private Color _back, _ink;

        public ThemedGraph()
        {
            IsAntiAlias = true;
            Restyle();
        }

        /// <summary>The look for all of its graphs, such as ones just added to it.</summary>
        public void Restyle()
        {
            _back = Look.Page;
            _ink = Look.Ink;
            MasterPane.Fill = new Fill(_back);
            MasterPane.Border.IsVisible = false;
            foreach (var pane in MasterPane.PaneList)
            {
                pane.Border.IsVisible = false;
                pane.Legend.Border.IsVisible = false;
                GraphLook.SetFonts(pane);
                GraphLook.Style(pane);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_back != Look.Page || _ink != Look.Ink)
                Restyle();
            if (Translations.On)
            {
                foreach (var pane in MasterPane.PaneList)
                    GraphLook.Translate(pane);
            }

            base.OnPaint(e);
        }
    }

    /// <summary>The bar of tools over a window's graphs. It goes on over more lines where the window is narrow.</summary>
    public sealed class GraphBar : FlowLayoutPanel
    {
        private const int Between = 16, FieldHeight = 24;

        private readonly ToolTip _tips = new ToolTip();

        public GraphBar()
        {
            Dock = DockStyle.Top;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(8, 8, 8, 4);
        }

        public T AddButton<T>(string text, string toolTip) where T : MyButton, new()
        {
            var button = new T
            {
                Text = text, Font = Look.Text, Size = new Size(Look.ButtonWidth(text) + 8, FieldHeight + 2), Margin = new Padding(0, 0, 8, 4)
            };
            _tips.SetToolTip(button, Translations.Of(toolTip));
            Controls.Add(button);
            return button;
        }

        /// <summary>A field after its name, and its units after it.</summary>
        public void AddField(string name, Control field, string units = null, string toolTip = null)
        {
            AddText(name, 4);
            field.Font = Look.Text;
            field.Margin = new Padding(0, 1, units == null ? Between : 4, 4);
            _tips.SetToolTip(field, Translations.Of(toolTip));
            Controls.Add(field);
            if (units != null)
                AddText(units, Between);
        }

        public CheckBox AddTick(string text, string toolTip)
        {
            var tick = new CheckBox {Text = text, Font = Look.Text, AutoSize = true, Margin = new Padding(0, 4, Between, 4)};
            _tips.SetToolTip(tick, Translations.Of(toolTip));
            Controls.Add(tick);
            return tick;
        }

        /// <summary>Text among them, such as what is shown.</summary>
        public Label AddText(string text, int after = 0)
        {
            var label = new Label {Text = text, Font = Look.Text, AutoSize = true, Margin = new Padding(0, 5, after, 4)};
            Controls.Add(label);
            return label;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
