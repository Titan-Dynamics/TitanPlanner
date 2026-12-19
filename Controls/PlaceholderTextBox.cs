using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A TextBox wrapper that supports placeholder text and vertical centering.
    /// Uses a Panel container with a borderless TextBox inside.
    /// </summary>
    public class PlaceholderTextBox : Panel
    {
        private TextBox _textBox;
        private string _placeholderText = "";
        private Color _placeholderColor = Color.Gray;
        private bool _hover;
        private bool _showingPlaceholder = true;

        [Category("Appearance")]
        [Description("The placeholder text to display when the textbox is empty.")]
        public string PlaceholderText
        {
            get { return _placeholderText; }
            set
            {
                _placeholderText = value;
                Invalidate();
            }
        }

        [Category("Appearance")]
        [Description("The color of the placeholder text.")]
        public Color PlaceholderColor
        {
            get { return _placeholderColor; }
            set
            {
                _placeholderColor = value;
                Invalidate();
            }
        }

        [Browsable(true)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public override string Text
        {
            get { return _textBox?.Text ?? ""; }
            set
            {
                if (_textBox != null)
                    _textBox.Text = value;
            }
        }

        public override Font Font
        {
            get { return base.Font; }
            set
            {
                base.Font = value;
                if (_textBox != null)
                {
                    _textBox.Font = value;
                    CenterTextBox();
                }
            }
        }

        public new event EventHandler TextChanged;

        public PlaceholderTextBox()
        {
            // Set up the panel
            this.Height = 28;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);

            // Create inner textbox
            _textBox = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Multiline = false,
                Visible = false  // Start hidden, show when focused or has text
            };

            _textBox.TextChanged += (s, e) =>
            {
                UpdatePlaceholderVisibility();
                TextChanged?.Invoke(this, e);
                if (!_picking)
                    Suggest();
            };

            _textBox.GotFocus += (s, e) =>
            {
                _textBox.Visible = true;
                _showingPlaceholder = false;
                Invalidate();
            };

            _textBox.LostFocus += (s, e) =>
            {
                CloseSuggestions();
                UpdatePlaceholderVisibility();
                Invalidate();
            };

            _textBox.KeyDown += (s, e) =>
            {
                // the suggestions' keys: moving in them, picking, closing them
                if (_suggesting != null && _suggesting.SuggestKey(e.KeyData))
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }

                if (e.KeyCode == Keys.Enter)
                {
                    CloseSuggestions();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };

            this.Controls.Add(_textBox);

            // the theme gives the text box its color, and the field is in it too
            _textBox.BackColorChanged += (s, e) => Invalidate();
            foreach (var part in new Control[] {this, _textBox})
            {
                part.MouseEnter += (s, e) => SetHover();
                part.MouseLeave += (s, e) => SetHover();
            }

            // Apply theme
            ApplyTheme();
        }

        private void UpdatePlaceholderVisibility()
        {
            bool hasText = !string.IsNullOrEmpty(_textBox.Text);
            bool hasFocus = _textBox.Focused;

            _showingPlaceholder = !hasText && !hasFocus;
            _textBox.Visible = hasText || hasFocus;
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            CenterTextBox();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            CenterTextBox();
        }

        private void CenterTextBox()
        {
            if (_textBox == null)
                return;

            int textHeight = _textBox.PreferredHeight;
            int y = (this.ClientSize.Height - textHeight) / 2;
            _textBox.SetBounds(Look.CellPad, y, this.ClientSize.Width - Look.CellPad * 2, textHeight);
        }

        private void SetHover()
        {
            _hover = ClientRectangle.Contains(PointToClient(MousePosition));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            var g = e.Graphics;
            g.Clear(Look.Behind(this));
            Look.DrawField(g, ClientRectangle, _textBox.BackColor, _hover, _textBox.Focused, Enabled);

            // Draw placeholder if showing
            if (_showingPlaceholder && !string.IsNullOrEmpty(_placeholderText))
            {
                TextFormatFlags flags = TextFormatFlags.VerticalCenter |
                                        TextFormatFlags.Left |
                                        TextFormatFlags.EndEllipsis |
                                        TextFormatFlags.NoPadding;

                Rectangle rect = new Rectangle(Look.CellPad, 0, Width - Look.CellPad * 2, Height);
                TextRenderer.DrawText(g, _placeholderText, Font, rect, _placeholderColor, flags);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            _textBox.Visible = true;
            _textBox.Focus();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            _textBox.Visible = true;
            _textBox.Focus();
        }

        // at most this many suggestions are listed, the rest coming as more is typed
        private const int MostSuggestions = 200;

        private List<string> _suggestions;
        private DropList _suggesting;
        private bool _picking;

        /// <summary>
        /// Suggests these as what is typed starts them, in the app's list (<see cref="DropList.Suggest"/>): Windows' own
        /// autocomplete is drawn in its colors, whatever the theme.
        /// </summary>
        public void SetAutoCompleteSource(IEnumerable<string> items)
        {
            // in order, as Windows' were
            _suggestions = items.Where(a => !string.IsNullOrEmpty(a)).Distinct().OrderBy(a => a, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (_suggesting != null)
                Suggest();
        }

        /// <summary>
        /// Disables autocomplete
        /// </summary>
        public void DisableAutoComplete()
        {
            _suggestions = null;
            CloseSuggestions();
        }

        // those that start with what is typed, while it is typed; none where one of them is all there is to it
        private void Suggest()
        {
            var typed = _textBox.Text;
            var found = _suggestions == null || typed.Length == 0 || !_textBox.Focused
                ? new List<string>()
                : _suggestions.Where(a => a.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).Take(MostSuggestions).ToList();
            if (found.Count == 0 || found.Count == 1 && string.Equals(found[0], typed, StringComparison.OrdinalIgnoreCase))
            {
                CloseSuggestions();
                return;
            }

            var items = found.Select(a => new DropItem(a, a));
            if (_suggesting != null)
            {
                _suggesting.SetItems(items, null);
                return;
            }

            var list = DropList.Suggest(this, ClientRectangle, items, PickSuggestion);
            list.Closed += () =>
            {
                if (_suggesting == list)
                    _suggesting = null;
            };
            _suggesting = list;
        }

        private void PickSuggestion(DropItem item)
        {
            _picking = true;
            try
            {
                _textBox.Text = item.Text;
                _textBox.SelectionStart = _textBox.TextLength;
            }
            finally
            {
                _picking = false;
            }
        }

        private void CloseSuggestions()
        {
            var list = _suggesting;
            _suggesting = null;
            list?.Dismiss();
        }

        /// <summary>
        /// Applies theme colors
        /// </summary>
        public void ApplyTheme()
        {
            _textBox.BackColor = ThemeManager.BGColorTextBox;
            _textBox.ForeColor = ThemeManager.TextColor;
            _placeholderColor = Look.Blend(_textBox.BackColor, ThemeManager.TextColor, 0.5);
            Invalidate();
        }

        public new void Focus()
        {
            _textBox.Visible = true;
            _textBox.Focus();
        }

        public new bool Focused => _textBox?.Focused ?? false;

        public int SelectionStart
        {
            get => _textBox?.SelectionStart ?? 0;
            set { if (_textBox != null) _textBox.SelectionStart = value; }
        }

        public int SelectionLength
        {
            get => _textBox?.SelectionLength ?? 0;
            set { if (_textBox != null) _textBox.SelectionLength = value; }
        }
    }
}
