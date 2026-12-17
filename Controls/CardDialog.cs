using System;
using System.Drawing;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A small window for a few settings: the rows of a <see cref="CardPage"/>, mostly one <see cref="SettingsCard"/>, over its
    /// buttons. It is as high as what is in it, also as rows come and go, and opens over the window it is for. Enter takes
    /// what was set (<see cref="Accept"/>) and Escape leaves it.
    /// </summary>
    public class CardDialog : Form
    {
        // around its rows and its buttons, and the height of those
        private const int Edge = 8, ButtonHeight = 28;

        private readonly CardPage _page = new CardPage {Tight = true};
        private readonly FlowLayoutPanel _foot = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = ButtonHeight + Edge, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new Padding(0, 0, Edge, 0)
        };
        private readonly int _width;

        /// <param name="accept">The button that takes what was set.</param>
        /// <param name="cancel">The one that leaves it, or null for a window whose settings are taken as they are changed.</param>
        public CardDialog(string title, string accept = "OK", string cancel = "Cancel", int width = 420)
        {
            Text = title;
            Font = Look.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(_width = width, 120);

            var take = Button<MyButton>(accept);
            take.Click += (s, e) =>
            {
                // what is typed in a field is taken as the field is left
                take.Focus();
                if (Accept?.Invoke() != false)
                    DialogResult = DialogResult.OK;
            };
            AcceptButton = CancelButton = take;
            if (cancel != null)
            {
                var leave = Button<SecondaryButton>(cancel);
                leave.DialogResult = DialogResult.Cancel;
                leave.TabIndex = 1;
                CancelButton = leave;
                _foot.Controls.Add(leave);
            }

            _foot.Controls.Add(take);
            // the buttons go under the page: added after it
            Controls.Add(_page);
            Controls.Add(_foot);
            _page.Layout += (s, e) => Fit();
        }

        /// <summary>Takes what was set, as its button is pressed. One that returns false leaves the window open.</summary>
        public Func<bool> Accept { get; set; }

        private static T Button<T>(string text) where T : MyButton, new()
        {
            return new T
            {
                Text = text, Font = Look.Text, Size = new Size(Math.Max(86, Look.ButtonWidth(text)), ButtonHeight), Margin = new Padding(Edge, 0, 0, 0)
            };
        }

        /// <summary>Adds a card, or another of a page's rows, under those it has.</summary>
        public void Add<T>(T row) where T : Control, ICardRow
        {
            _page.Add(row, _page.Controls.Count == 0 ? 0 : Edge);
        }

        // where that is more than the screen has, the page scrolls
        private void Fit()
        {
            // asking where it is would make its window, which it isn't ready for while it is being filled
            var screen = IsHandleCreated ? Screen.FromControl(this) : Screen.PrimaryScreen;
            int high = Math.Min(_page.AutoScrollMinSize.Height + _foot.Height, screen.WorkingArea.Height - 80);
            if (ClientSize.Height != high)
                ClientSize = new Size(_width, high);
        }

        protected override void OnLoad(EventArgs e)
        {
            ThemeManager.ApplyThemeTo(this);
            base.OnLoad(e);
        }
    }
}
