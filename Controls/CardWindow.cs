using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A small window of cards (<see cref="Page"/>), with a bar along its foot that says how it is going and has its buttons.
    /// It is as high as its cards, as their rows come and go. One whose last row is a log or a table that reaches down
    /// (<see cref="CardPage.FillsDown"/>) can be sized. Its page is filled, then it is put together by <see cref="SetUp"/>.
    /// </summary>
    public class CardWindow : Form
    {
        private CellBar _foot;
        private int _width, _high;
        private bool _fitting;

        /// <summary>Its cards, one under another.</summary>
        protected CardPage Page { get; } = new CardPage {Tight = true};

        /// <summary>Has the cards, and the bar under them, in place of what the designer put on it.</summary>
        /// <param name="width">How wide it is, inside its border.</param>
        /// <param name="buttons">What is in the bar, the main one last; none for no bar.</param>
        protected void SetUp(int width, params Cell[] buttons)
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = false;
            Padding = Padding.Empty;
            Font = Look.Text;
            Controls.Clear();
            Controls.Add(Page);
            if (buttons.Length > 0)
                Controls.Add(_foot = new CellBar(Page, buttons) {Height = 46});

            FormBorderStyle = Page.FillsDown ? FormBorderStyle.Sizable : FormBorderStyle.FixedSingle;
            MaximizeBox = Page.FillsDown;
            MinimumSize = MaximumSize = Size.Empty;
            StartPosition = FormStartPosition.CenterScreen;
            _width = width;
            _high = HeightFor(width);
            ClientSize = new Size(width, _high);
            // smaller, its cards are scrolled through
            if (Page.FillsDown)
                MinimumSize = new Size(Width * 3 / 4, Math.Min(Height, 300));
            ResumeLayout(true);
            Page.Layout += (s, e) => Fit();
        }

        private int HeightFor(int width)
        {
            var screen = IsHandleCreated ? Screen.FromControl(this) : Screen.FromPoint(Cursor.Position);
            return Math.Min(screen.WorkingArea.Height - (Height - ClientSize.Height), Page.HeightFor(width) + (_foot?.Height ?? 0));
        }

        // its cards are another height now, or a size it was left at is put back that was another layout's. One that can be sized
        // only grows, as rows are added to it
        private void Fit()
        {
            if (_fitting || !IsHandleCreated || WindowState != FormWindowState.Normal)
                return;

            _fitting = true;
            int width = Page.FillsDown ? ClientSize.Width : _width, high = HeightFor(width);
            var size = !Page.FillsDown ? new Size(width, high) : high > _high && high > ClientSize.Height ? new Size(width, high) : ClientSize;
            _high = high;
            if (ClientSize != size)
                ClientSize = size;
            _fitting = false;
        }

        /// <summary>Says in the bar at the foot how it is going, or what went wrong.</summary>
        protected void Say(string text, bool wrong = false)
        {
            _foot.Text = text;
            _foot.Wrong = wrong;
        }

        /// <summary>Has what changes by itself looked at again while it is open: this, and its cards' live cells.</summary>
        protected void KeepShowing(Action show, int everyMs = 500)
        {
            void Show()
            {
                show?.Invoke();
                foreach (var surface in Surfaces(this))
                    surface.RefreshLive();
            }

            var timer = new Timer {Interval = everyMs};
            timer.Tick += (s, e) => Show();
            Load += (s, e) =>
            {
                Show();
                timer.Start();
            };
            Disposed += (s, e) => timer.Dispose();
        }

        private static IEnumerable<CellSurface> Surfaces(Control parent)
        {
            return parent.Controls.Cast<Control>().SelectMany(a => a is CellSurface surface ? new[] {surface} : Surfaces(a));
        }

        protected override void OnLoad(EventArgs e)
        {
            ThemeManager.ApplyThemeTo(this);
            base.OnLoad(e);
            Fit();
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape && Modal)
            {
                DialogResult = DialogResult.Cancel;
                return true;
            }

            // what is being typed is taken before the main button goes by it
            if (keyData == Keys.Enter && AcceptButton != null)
                (ActiveControl?.Parent as CellSurface)?.Focus();
            return base.ProcessDialogKey(keyData);
        }
    }
}
