using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>What has to be picked in a <see cref="FileBrowser"/>'s list for something to be done.</summary>
    internal enum Needs
    {
        /// <summary>Nothing: it is for the folder open.</summary>
        Nothing,

        Anything,
        One,
        OneFile,
        Files
    }

    /// <summary>
    /// The layout of a page of files that aren't on this computer, the vehicle's (<see cref="MavFTPUI"/>) or a DroneCAN node's
    /// (<see cref="DroneCANFileUI"/>): a bar with the folder open, as the folders that lead to it, and what can be done; the
    /// folders as a tree beside what is in the one open; and a line on what is happening, with how far it has got. The page
    /// keeps its tree, list, menu and label of what it is doing, gets what is in a folder as it is asked to, and does the rest.
    /// </summary>
    internal sealed class FileBrowser
    {
        private const string Idle = "Ready";

        private readonly TreeView _tree;
        private readonly ListView _list;
        private readonly ToolStripItem _doing;
        private readonly string _top;
        private readonly Action<TreeNode> _get;

        private readonly ListLook _look;
        private readonly ToolBarRow _bar = new ToolBarRow {Dock = DockStyle.Top};
        private readonly FolderPath _path;
        private readonly StatusLine _status = new StatusLine {Dock = DockStyle.Fill, Font = Look.Text};
        private readonly ProgressPill _pill = new ProgressPill {Dock = DockStyle.Right, Width = 180};
        private readonly ToolTip _tips = new ToolTip {AutomaticDelay = 400};
        // a folder gone to with the keys opens once they have stopped at it
        private readonly Timer _settle = new Timer {Interval = 350};
        private readonly List<(ToolStripMenuItem Item, Needs Needs, MyButton Button)> _actions =
            new List<(ToolStripMenuItem, Needs, MyButton)>();
        private readonly Dictionary<Keys, ToolStripMenuItem> _keys = new Dictionary<Keys, ToolStripMenuItem>();

        // the folder open, the one being listed, how many of its files have come, and what went wrong with it
        private TreeNode _open, _listing;
        private int _come;
        private string _failure, _note;
        private double _part = -1;
        private bool _toShow;

        /// <param name="doing">The page's label of what it is doing, which says Ready while that is nothing.</param>
        /// <param name="top">What to call the top folder, which has no name.</param>
        /// <param name="get">Gets what is in a folder of the tree, between <see cref="StartListing"/> and <see cref="EndListing"/>.</param>
        public FileBrowser(UserControl page, SplitContainer split, TreeView tree, ListView list, ToolStripItem doing, string top,
            Action<TreeNode> get)
        {
            _tree = tree;
            _list = list;
            _doing = doing;
            _top = top;
            _get = get;

            var trees = TreeLook.Apply(tree);
            trees.TextOf = NameOf;
            trees.DrawPicture = (g, node, r, back) => Look.DrawFolder(g, r, back);
            _look = ListLook.Apply(list);
            _look.DrawPicture = (g, item, r, back) =>
            {
                if (IsFolder(item))
                    Look.DrawFolder(g, r, back);
                else
                    Look.DrawFile(g, r, back);
            };
            _look.EmptyText = EmptyText;
            _look.Wide = list.Columns[0];
            SortBy(0);

            _path = new FolderPath(NameOf, Open);
            _bar.AddSettings(_path);
            var foot = new Panel {Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(Look.CellPad, 0, Look.CellPad, 0)};
            foot.Controls.Add(_status);
            foot.Controls.Add(_pill);
            page.Controls.Add(foot);
            page.Controls.Add(_bar);
            // what is at the front has what the others leave
            split.BringToFront();
            split.FixedPanel = FixedPanel.Panel1;
            split.Panel1MinSize = 120;
            split.Panel2MinSize = 240;
            SplitterBar.Apply(split);

            var refresh = new ToolStripMenuItem("Refresh");
            refresh.Click += (s, e) => Open(tree.SelectedNode);
            list.ContextMenuStrip.Items.Add(new ToolStripSeparator());
            list.ContextMenuStrip.Items.Add(refresh);
            Add(refresh, Needs.Nothing, new SecondaryButton(), "See what is in the folder now", Keys.F5);

            tree.AfterSelect += (s, e) =>
            {
                _settle.Stop();
                if (e.Action == TreeViewAction.ByMouse)
                    Open(e.Node);
                else if (e.Action == TreeViewAction.ByKeyboard)
                    _settle.Start();
            };
            // the one open, to see what is in it now, and any with the right button, which doesn't pick it
            tree.NodeMouseClick += (s, e) =>
            {
                if (tree.HitTest(e.Location).Location != TreeViewHitTestLocations.PlusMinus)
                    Open(e.Node);
            };
            _settle.Tick += (s, e) =>
            {
                _settle.Stop();
                if (tree.SelectedNode != _open)
                    Open(tree.SelectedNode);
            };
            // kept from Windows too, which would look for a row by that name
            tree.KeyDown += (s, e) => e.SuppressKeyPress = Key(e.KeyData);
            list.KeyDown += (s, e) => e.SuppressKeyPress = Key(e.KeyData);

            list.ColumnClick += (s, e) => SortBy(e.Column);
            list.MouseDoubleClick += (s, e) => OpenPicked();
            list.SelectedIndexChanged += (s, e) => ShowPicked();
            list.DragEnter += (s, e) =>
                e.Effect = !IsBusy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            doing.TextChanged += (s, e) => ShowState();
            page.Disposed += (s, e) =>
            {
                _settle.Dispose();
                _tips.Dispose();
            };
        }

        #region What can be done

        /// <summary>
        /// Something on the list's menu: what has to be picked for it, and the button for it in the bar, what it does and its key,
        /// where it has them.
        /// </summary>
        public void Add(ToolStripMenuItem item, Needs needs, MyButton button = null, string tip = null, Keys key = Keys.None)
        {
            item.ToolTipText = tip;
            if (key != Keys.None)
            {
                // not its ShortcutKeys, which would have those typed in a name too
                item.ShortcutKeyDisplayString = key == Keys.Delete ? "Del" : key.ToString();
                _keys[key] = item;
            }

            if (button != null)
            {
                button.Text = item.Text.Replace("&", "");
                button.Click += (s, e) => item.PerformClick();
                Add(button, tip);
            }

            _actions.Add((item, needs, button));
        }

        /// <summary>A button of the page's own at the end of the bar.</summary>
        public void Add(MyButton button, string tip)
        {
            _bar.AddButtons(button);
            _tips.SetToolTip(button, Translations.Of(tip));
        }

        /// <summary>Whether a folder is being listed, or the page is doing something: nothing else is to be started.</summary>
        public bool IsBusy => _listing != null || _doing.Text != Idle;

        private bool Can(Needs needs)
        {
            if (IsBusy || _tree.SelectedNode == null)
                return false;

            var picked = _list.SelectedItems.Cast<ListViewItem>().ToList();
            switch (needs)
            {
                case Needs.Anything:
                    return picked.Count > 0;
                case Needs.One:
                    return picked.Count == 1;
                case Needs.OneFile:
                    return picked.Count == 1 && !IsFolder(picked[0]);
                case Needs.Files:
                    return picked.Any(a => !IsFolder(a));
                default:
                    return true;
            }
        }

        private bool Key(Keys key)
        {
            // what is picked is the list's
            if (_keys.TryGetValue(key, out var item) && (_list.Focused || key == Keys.F5))
            {
                item.PerformClick();
                return true;
            }

            switch (key)
            {
                case Keys.Back:
                    Open(_tree.SelectedNode?.Parent);
                    return true;
                case Keys.Enter when _list.Focused:
                    OpenPicked();
                    return true;
                case Keys.Control | Keys.A when _list.Focused:
                    foreach (ListViewItem row in _list.Items)
                        row.Selected = true;
                    return true;
                default:
                    return false;
            }
        }

        #endregion

        #region Folders

        private string NameOf(TreeNode folder)
        {
            return folder.Text.Length == 0 ? _top : folder.Text;
        }

        /// <summary>Goes to a folder of the tree.</summary>
        public void Open(TreeNode folder)
        {
            if (folder == null || folder == _listing)
                return;
            _tree.SelectedNode = folder;
            _get(folder);
        }

        private void OpenPicked()
        {
            if (IsBusy || _tree.SelectedNode == null || _list.SelectedItems.Count == 0 || !IsFolder(_list.SelectedItems[0]))
                return;

            _tree.SelectedNode.Expand();
            Open(_tree.SelectedNode.Nodes.Cast<TreeNode>().FirstOrDefault(a => a.Text == _list.SelectedItems[0].Text));
        }

        /// <summary>Whether a folder is still the one being listed: another can have been picked meanwhile.</summary>
        public bool IsListing(TreeNode folder)
        {
            return _listing == folder;
        }

        /// <summary>A folder is being listed: the list is empty until it has been.</summary>
        public void StartListing(TreeNode folder)
        {
            _open = _listing = folder;
            _come = 0;
            _failure = _note = null;
            _tree.SelectedNode = folder;
            _path.SetFolder(folder);
            _list.Items.Clear();
            ShowState();
        }

        /// <summary>It has been listed: its folders go under it in the tree, and all of it in the list.</summary>
        /// <param name="folders">The folders in it, by name, and what the tree is to have for each.</param>
        /// <param name="failure">What went wrong, or null.</param>
        public void EndListing(IEnumerable<(string Name, object Tag)> folders, IEnumerable<FileRow> rows, string failure)
        {
            var folder = _listing;
            _listing = null;
            _failure = failure;
            if (failure == null)
                SetFolders(folder, folders);
            _list.BeginUpdate();
            _list.Items.AddRange(rows.ToArray());
            _list.EndUpdate();
            ShowState();
        }

        // those that were there stay as they are, open or not
        private void SetFolders(TreeNode folder, IEnumerable<(string Name, object Tag)> folders)
        {
            var now = folders.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            _tree.BeginUpdate();
            foreach (var gone in folder.Nodes.Cast<TreeNode>().Where(a => now.All(b => b.Name != a.Text)).ToList())
                gone.Remove();
            for (int i = 0; i < now.Count; i++)
            {
                if (i >= folder.Nodes.Count || folder.Nodes[i].Text != now[i].Name)
                    folder.Nodes.Insert(i, new TreeNode(now[i].Name));
                folder.Nodes[i].Tag = now[i].Tag;
            }

            _tree.EndUpdate();
        }

        #endregion

        #region Rows

        public static bool IsFolder(ListViewItem row)
        {
            return ((FileRow) row).IsFolder;
        }

        private void SortBy(int column)
        {
            var heading = _list.Columns[column];
            bool down = _look.Order?.Column == heading && !_look.Order.Value.Down;
            _look.Order = (heading, down);
            _list.ListViewItemSorter = Comparer<ListViewItem>.Create((a, b) => Compare(a, b, column, down));
        }

        // folders first either way, and by name where what the column has is the same
        private static int Compare(ListViewItem a, ListViewItem b, int column, bool down)
        {
            if (IsFolder(a) != IsFolder(b))
                return IsFolder(a) ? -1 : 1;

            int order = column == 0 ? 0 : Comparer<object>.Default.Compare(a.SubItems[column].Tag, b.SubItems[column].Tag);
            if (order == 0)
                order = string.Compare(a.Text, b.Text, StringComparison.CurrentCultureIgnoreCase);
            return down ? -order : order;
        }

        private string EmptyText()
        {
            return _listing != null || _tree.Nodes.Count == 0 ? ""
                : _failure != null ? "This folder couldn't be listed.\n\nPress Refresh to try again."
                : "This folder is empty.\n\nDrop files here, or press Upload, to put some in it.";
        }

        #endregion

        #region What is happening

        /// <summary>What the work says as it goes on, and how far it is in percent, or -1 where it doesn't know.</summary>
        public void ShowProgress(string text, int percent)
        {
            if (_listing != null)
            {
                // the count is at the end of what it says, and is all there is to tell
                int.TryParse(text.Substring(text.LastIndexOf(' ') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _come);
                ShowState();
                return;
            }

            // one that comes after the work has ended says nothing new
            if (!IsBusy)
                return;
            _part = percent < 0 ? -1 : percent / 100.0;
            _doing.Text = text.Replace('\n', ' ');
            ShowState();
        }

        // told of each one as many are picked at once: once they have been
        private void ShowPicked()
        {
            if (_toShow)
                return;
            _toShow = true;
            LogStyle.Post(_list, () =>
            {
                _toShow = false;
                _note = null;
                ShowState();
            });
        }

        /// <summary>Something done, until something else is.</summary>
        public void Say(string text)
        {
            _note = text;
            ShowState();
        }

        private void ShowState()
        {
            if (!IsBusy)
                _part = -1;
            if (_listing != null)
                _status.Set("Getting the list of files" + (_come > 0 ? " (" + _come + " so far)" : "..."), StatusTone.Info);
            else if (IsBusy)
                _status.Set(_doing.Text, StatusTone.Info);
            else if (_failure != null)
                _status.Set(_failure, StatusTone.Error);
            else if (_note != null)
                _status.Set(_note, StatusTone.Done);
            else
                _status.Set(Summary(), StatusTone.Info);
            _pill.Value = _listing != null ? -1 : IsBusy ? _part : (double?) null;

            foreach (var (item, needs, button) in _actions)
            {
                item.Enabled = Can(needs);
                if (button != null)
                    button.Enabled = item.Enabled;
            }
        }

        // how much is picked, or is in the folder
        private string Summary()
        {
            var picked = _list.SelectedItems.Cast<ListViewItem>().ToList();
            var rows = picked.Count > 0 ? picked : _list.Items.Cast<ListViewItem>().ToList();
            if (rows.Count == 0)
                return "";

            int folders = rows.Count(IsFolder), files = rows.Count - folders;
            long bytes = rows.Sum(a => (long) (a.SubItems[2].Tag as ulong? ?? 0));
            var parts = new List<string>();
            if (folders > 0)
                parts.Add(LogDownloadText.Count(folders, "folder"));
            if (files > 0)
                parts.Add(LogDownloadText.Count(files, "file"));
            return string.Join(", ", parts) + (picked.Count > 0 ? " picked" : "") + (bytes > 0 ? ", " + OfflineMapPack.FormatSize(bytes) : "");
        }

        #endregion
    }

    /// <summary>A row of a <see cref="FileBrowser"/>'s list: a name, what it is, its size and when it was changed, as far as they are known.</summary>
    internal sealed class FileRow : ListViewItem
    {
        /// <param name="bytes">The size of a file, or null.</param>
        public FileRow(string name, bool isFolder, ulong? bytes, DateTime? changedUtc, object tag) : base(name, isFolder ? 0 : 1)
        {
            IsFolder = isFolder;
            Tag = tag;

            int dot = name.LastIndexOf('.');
            string kind = isFolder ? "Folder" : dot >= 0 && dot < name.Length - 1 ? name.Substring(dot + 1).ToUpperInvariant() + " file" : "File";
            Add(kind, kind);
            Add(bytes == null ? "" : OfflineMapPack.FormatSize((long) bytes.Value), bytes);
            Add(changedUtc?.ToLocalTime().ToString("yyyy-MM-dd  HH:mm", CultureInfo.InvariantCulture) ?? "", changedUtc);
        }

        public bool IsFolder { get; }

        // with what it is put in order by
        private void Add(string text, object value)
        {
            SubItems.Add(new ListViewSubItem(this, text) {Tag = value});
        }
    }

    /// <summary>The folder open, after those that lead to it. A press on one opens it.</summary>
    internal sealed class FolderPath : Control
    {
        private const int Pad = 6, Gap = 12;

        private readonly Func<TreeNode, string> _name;
        private readonly Action<TreeNode> _open;
        private readonly List<(TreeNode Folder, Rectangle At)> _parts = new List<(TreeNode, Rectangle)>();
        private int _hover = -1;

        public FolderPath(Func<TreeNode, string> name, Action<TreeNode> open)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            _name = name;
            _open = open;
            Margin = Padding.Empty;
            Size = new Size(0, FieldBox.FieldHeight);
        }

        private static Font FontOf(bool last)
        {
            return last ? Look.Strong : Look.Text;
        }

        public void SetFolder(TreeNode folder)
        {
            var folders = new List<TreeNode>();
            for (var up = folder; up != null; up = up.Parent)
                folders.Insert(0, up);

            _parts.Clear();
            _hover = -1;
            int x = 0;
            foreach (var part in folders)
            {
                int wide = Look.WidthOf(_name(part), FontOf(part == folder)) + Pad * 2;
                _parts.Add((part, new Rectangle(x, 0, wide, Height)));
                x += wide + Gap;
            }

            Width = Math.Max(0, x - Gap);
            Invalidate();
        }

        private void SetHover(int part)
        {
            if (part == _hover)
                return;
            _hover = part;
            Cursor = part >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        // the folder open is where it is already
        private int PartAt(Point point)
        {
            int part = _parts.FindIndex(a => a.At.Contains(point));
            return part < _parts.Count - 1 ? part : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SetHover(PartAt(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(-1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int part = PartAt(e.Location);
            if (e.Button == MouseButtons.Left && part >= 0)
                _open(_parts[part].Folder);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = Parent?.BackColor ?? Look.Page;
            g.Clear(back);
            for (int i = 0; i < _parts.Count; i++)
            {
                bool last = i == _parts.Count - 1;
                var r = _parts[i].At;
                Look.DrawText(g, _name(_parts[i].Folder), FontOf(last),
                    last ? Look.Ink : i == _hover ? Look.AccentOn(back) : Look.Dim(back), r, pad: Pad);
                if (!last)
                    Look.DrawArrow(g, Look.Blend(back, Look.Ink, 0.5), r.Right + Gap / 2f, r.Height / 2f + 1, Pointing.Right, 3);
            }
        }
    }
}
