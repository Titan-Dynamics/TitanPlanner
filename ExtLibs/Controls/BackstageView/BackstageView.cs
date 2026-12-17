using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using log4net;
using MissionPlanner.Controls.BackstageView;

namespace MissionPlanner.Controls.BackstageView
{
    /// <summary>
    /// A Control to somewhat emulate the 'backstage view' as in MS Office 2010
    /// </summary>
    /// <remarks>
    /// 'Tabs' are added as a control in a <see cref="BackstageViewPage"/>
    /// </remarks>
    public partial class BackstageView : MyUserControl, IContainerControl
    {
        private static readonly ILog log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private readonly BackstageViewCollection _items = new BackstageViewCollection();
        private BackstageViewPage _activePage;

        public BackstageViewPage SelectedPage { get { return _activePage; } }

        public delegate void TrackingEventHandler(string page, string title);
        public static event TrackingEventHandler Tracking;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public BackstageViewCollection Pages { get { return _items; } }

        /// <summary>
        /// Show advanced items or not
        /// </summary>
        public static bool Advanced { get; set; }

        public int WidthMenu
        {
            get
            {
                return pnlMenu.Width;
            }
            set
            {
                int delta = value - pnlMenu.Width;
                pnlMenu.Width = value;
                pnlPages.Location = new Point(pnlPages.Location.X + delta, pnlPages.Location.Y);
                pnlPages.Width -= delta;
            }
        }

        private BackstageViewPage popoutPage = null;

        public BackstageView()
        {
            InitializeComponent();

            this.pnlMenu.Height = this.Height;
            this.pnlPages.Height = this.Height;

            pnlMenu.Picked += ActivatePage;
            pnlMenu.DoubleClicked += PopOut;
        }

        // the colors the theme gives it: the list's own, its text and the mark on the page shown. The rest of the old
        // list's are taken and left, for the theme and the designers that set them

        [Category("Appearance")]
        public Color ButtonsAreaBgColor
        {
            get { return pnlMenu.BackColor; }
            set { pnlMenu.BackColor = value; }
        }

        [Category("Appearance")]
        public Color SelectedTextColor
        {
            get { return pnlMenu.TextColor; }
            set { pnlMenu.TextColor = value; }
        }

        [Category("Appearance")]
        public Color HighlightColor2
        {
            get { return pnlMenu.Accent; }
            set { pnlMenu.Accent = value; }
        }

        [Category("Appearance")]
        public Color HighlightColor1 { get; set; }

        [Category("Appearance")]
        public Color UnSelectedTextColor { get; set; }

        [Category("Appearance")]
        public Color ButtonsAreaPencilColor { get; set; }

        /// <summary>
        /// Add a page (tab) to this backstage view. Will be added at the end/bottom. One that others are added under is a
        /// section: it opens and folds them away, and isn't shown itself
        /// </summary>
        public BackstageViewPage AddPage(Type userControl, string headerText, BackstageViewPage Parent, bool advanced)
        {
            var page = new BackstageViewPage(userControl, headerText, Parent, advanced);

            _items.Add(page);
            pnlMenu.Fill(_items.Cast<BackstageViewPage>());

            return page;
        }

        private bool IsSection(BackstageViewPage page)
        {
            return _items.Cast<BackstageViewPage>().Any(a => a.Parent == page && a.Show);
        }

        /*
         * Experimental - double clicking a button will spawn it out into a new form
         * Care must be given to lifecycle here - two pages can now be interacted with 
         * 'simultaneously'
         */
        private void PopOut(BackstageViewPage associatedPage)
        {
            var popoutForm = new Form();
            popoutForm.FormClosing += popoutForm_FormClosing;

            int maxright = 0, maxdown = 0;

            foreach (Control ctl in associatedPage.Page.Controls)
            {
                maxright = Math.Max(ctl.Right, maxright);
                maxdown = Math.Max(ctl.Bottom, maxdown);
            }

            // set the height to 0, so we can derive the header height in the next step
            popoutForm.Height = 0;

            popoutForm.Size = new Size(maxright + 20, maxdown + 20 + popoutForm.Height);
            popoutForm.Controls.Add(associatedPage.Page);
            popoutForm.Tag = associatedPage;

            popoutForm.Text = associatedPage.LinkText;

            popoutPage = associatedPage;

            popoutForm.BackColor = this.BackColor;
            popoutForm.ForeColor = this.ForeColor;

            popoutForm.Show(this);
        }

        private void popoutForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            // get the page back
            var temp = ((Form)sender).Tag as BackstageViewPage;

            // add back to where it belongs
            this.pnlPages.Controls.Add(temp.Page);
            temp.Page.Visible = temp == _activePage;

            // clear the controls, so we dont dispose the good control when it closes
            ((Form)sender).Controls.Clear();
            popoutPage = null;
        }

        public void ActivatePage(BackstageViewPage associatedPage)
        {
            if (associatedPage == null)
                return;

            if (IsSection(associatedPage))
            {
                pnlMenu.Open(associatedPage);
                return;
            }

            pnlMenu.Select(associatedPage);

            Tracking?.Invoke(associatedPage.Page.GetType().ToString(), associatedPage.LinkText);

            var start = DateTime.Now;

            this.SuspendLayout();
            associatedPage.Page.SuspendLayout();

            // Deactivate old page
            if (_activePage != null && _activePage.Page is IDeactivate)
            {
                try
                {
                    ((IDeactivate) (_activePage.Page)).Deactivate();
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            }

            associatedPage.Page.ResumeLayout(false);
            this.ResumeLayout(false);

            // built out of sight and shown whole, with the old page seen until then: Windows takes several times as long to
            // make each control in sight, and they would come one by one
            SuspendUpdate.Suspend(pnlPages);
            try
            {
                ShowPage(associatedPage);
            }
            finally
            {
                SuspendUpdate.Resume(pnlPages);
            }

            var end = DateTime.Now;

            log.DebugFormat("{0} {1} {2}", associatedPage.Page.GetType().ToString(), associatedPage.LinkText,
                (end - start).TotalMilliseconds);

            _activePage = associatedPage;
        }

        private void ShowPage(BackstageViewPage associatedPage)
        {
            if (!pnlPages.Controls.Contains(associatedPage.Page))
                this.pnlPages.Controls.Add(associatedPage.Page);

            associatedPage.Page.BringToFront();
            associatedPage.Page.Visible = true;

            // new way of notifying activation. Goal is to get rid of BackStageViewContentPanel
            // so plain old user controls can be added
            if (associatedPage.Page is IActivate)
            {
                try
                {
                    ((IActivate) (associatedPage.Page)).Activate();
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            }

            if (_activePage != null && _activePage != associatedPage && _activePage != popoutPage)
                _activePage.Page.Visible = false;
        }

        public new void Close()
        {
            foreach (var page in _items)
            {
                if (popoutPage != null && popoutPage == page)
                    continue;

                if (!((BackstageViewPage)page).isPageCreated)
                    continue;

                if (((BackstageViewPage)page).Page is IDeactivate)
                {
                    try
                    {
                        ((IDeactivate) ((BackstageViewPage) (page)).Page).Deactivate();
                    }
                    catch (Exception ex)
                    {
                        log.Error(ex);
                    }

                    try
                    {
                        ((BackstageViewPage)page).Page.Dispose();
                    }
                    catch (Exception ex)
                    {
                        log.Error(ex);
                    }
                }
                else
                {
                    try
                    {
                        ((BackstageViewPage)page).Page.Dispose();
                    }
                    catch (Exception ex)
                    {
                        log.Error(ex);
                    }
                }
            }
        }
    }
}