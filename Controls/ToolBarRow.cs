using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A bar of settings on the left and buttons on the right, over the PLAN screen's table: on one line where they fit, the
    /// settings wrapping as it narrows with the buttons at the right of their last line, or under them where they don't fit
    /// there. It takes the height it needs, so dock it to the top. What is hidden takes no room.
    /// </summary>
    public sealed class ToolBarRow : Panel
    {
        private const int Side = 8;
        private const int Edge = 6;
        private const int Between = 24;

        private readonly FlowLayoutPanel _left = Flow(), _right = Flow();
        private bool _arranging;

        public ToolBarRow()
        {
            DoubleBuffered = true;
            Controls.Add(_left);
            Controls.Add(_right);
            // over the settings, whose last line it can share
            _right.BringToFront();
            // something in them shown, hidden or resized
            _left.Layout += (s, e) => Arrange();
            _right.Layout += (s, e) => Arrange();
        }

        private static FlowLayoutPanel Flow()
        {
            return new FlowLayoutPanel {WrapContents = true, Margin = Padding.Empty, Padding = Padding.Empty};
        }

        public void AddSettings(params Control[] controls)
        {
            _left.Controls.AddRange(controls);
        }

        /// <summary>The buttons, sized to their text and level with the settings' middle.</summary>
        public void AddButtons(params MyButton[] buttons)
        {
            foreach (var button in buttons)
            {
                Button(button);
                button.Margin = new Padding(6, button.Margin.Top, 0, button.Margin.Bottom);
            }

            _right.Controls.AddRange(buttons);
        }

        /// <summary>A button among the settings, sized to its text, or as wide as it is given, and level with their middle.</summary>
        public static MyButton Button(MyButton button, int width = 0)
        {
            button.AutoSize = false;
            button.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            button.Font = MapButton.TextFont;
            button.Size = new Size(width > 0 ? width : Math.Max(64, TextRenderer.MeasureText(button.Text, button.Font).Width + 18),
                LogStyle.ButtonHeight);
            button.Margin = new Padding(0, (FieldBox.FieldHeight - LogStyle.ButtonHeight) / 2, 6,
                (FieldBox.FieldHeight - LogStyle.ButtonHeight) / 2);
            return button;
        }

        /// <summary>
        /// Has a check box drawn as the table's ticks are, beside its text; it stays the check box it was.
        /// </summary>
        public static CheckBox Tick(CheckBox box)
        {
            const int glyph = 24;
            box.AutoSize = false;
            box.Font = MapButton.TextFont;
            box.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            box.Margin = new Padding(2, 0, 4, 0);
            box.Size = new Size(glyph + TextRenderer.MeasureText(box.Text, box.Font, Size.Empty, TextFormatFlags.NoPadding).Width + 6,
                FieldBox.FieldHeight);
            box.Cursor = Cursors.Hand;
            // over what it draws itself
            box.Paint += (s, e) =>
            {
                Color back = ThemeManager.BGColor, ink = ThemeManager.TextColor;
                e.Graphics.Clear(back);
                Look.DrawTick(e.Graphics, new Rectangle(0, 0, glyph, box.Height), box.Checked, back, box.Enabled);
                TextRenderer.DrawText(e.Graphics, box.Text, box.Font, new Rectangle(glyph, 0, box.Width - glyph, box.Height),
                    box.Enabled ? ink : LogStyle.Blend(back, ink, 0.45),
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            };
            return box;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Arrange();
        }

        private void Arrange()
        {
            if (_arranging || Width <= Side * 2)
                return;

            _arranging = true;
            try
            {
                int room = Width - Side * 2;
                var wide = new Size(short.MaxValue, 0);
                int left = _left.GetPreferredSize(wide).Width, right = _right.GetPreferredSize(wide).Width;
                int high;
                if (left + Between + right <= room)
                {
                    high = Math.Max(_left.GetPreferredSize(wide).Height, _right.GetPreferredSize(wide).Height);
                    _left.Bounds = new Rectangle(Side, Edge, left, high);
                    _right.Bounds = new Rectangle(Width - Side - right, Edge, right, high);
                }
                else
                {
                    var narrow = new Size(room, 0);
                    int first = _left.GetPreferredSize(narrow).Height, second = _right.GetPreferredSize(narrow).Height;
                    _left.Bounds = new Rectangle(Side, Edge, room, first);
                    var last = LastLine(_left, room);
                    if (last.HasValue && last.Value.Right + Between + right <= room)
                    {
                        // at the right of the settings' last line
                        int one = _right.GetPreferredSize(wide).Height;
                        _right.Bounds = new Rectangle(Width - Side - right, Edge + last.Value.Top, right, one);
                        high = Math.Max(first, last.Value.Top + one);
                    }
                    else
                    {
                        // its first button in line with the settings' first
                        _right.Bounds = new Rectangle(Side - 6, Edge + first, room + 6, second);
                        high = first + second;
                    }
                }

                Height = high + Edge * 2;
            }
            finally
            {
                _arranging = false;
            }
        }

        // where a flow's last line starts down it and ends across it at a width, wrapped as the flow wraps it: worked out, as
        // the flow is arranged after the Layout this is called from, which still has where they were. None while it isn't
        // shown, as then its controls all say they are hidden (it is arranged again as it shows)
        private static (int Top, int Right)? LastLine(FlowLayoutPanel flow, int width)
        {
            if (!flow.Visible)
                return null;
            int x = 0, top = 0, line = 0;
            bool any = false;
            foreach (Control control in flow.Controls)
            {
                if (!control.Visible)
                    continue;
                int wide = control.Width + control.Margin.Horizontal, high = control.Height + control.Margin.Vertical;
                if (any && x + wide > width)
                {
                    top += line;
                    x = line = 0;
                }

                x += wide;
                line = Math.Max(line, high);
                any = true;
            }

            return any ? (top, x) : ((int Top, int Right)?) null;
        }
    }
}
