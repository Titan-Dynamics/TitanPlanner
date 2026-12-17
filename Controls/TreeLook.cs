using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Has a tree drawn in the app's look in place of Windows': chevrons and no lines, the row under the pointer a little
    /// lighter, and the current one tinted in the accent with a bar at its start, across the whole width, which is also where
    /// a row can be picked. It stays the tree it was: its nodes' pictures, tick boxes, colors, fonts and tips, typing in their
    /// names, its keys and its events. The theme pass gives it to every tree that doesn't draw its own nodes
    /// (<see cref="Utilities.ThemeManager.ApplyThemeTo(Control)"/>); a page with more to show in its rows asks for it
    /// (<see cref="Apply"/>) and says what.
    /// </summary>
    public sealed class TreeLook
    {
        private const int RowHeight = 22, Indent = 18, TickGap = 3, PictureGap = 3;

        private static readonly ConditionalWeakTable<TreeView, TreeLook> All = new ConditionalWeakTable<TreeView, TreeLook>();

        // what is the same width in every row, for values to line up
        private static readonly Font ValueFont = new Font("Consolas", 9F);

        private readonly TreeView _tree;
        private TreeNode _hover;

        /// <summary>Gives it to a tree, once however often it is asked, and has it.</summary>
        public static TreeLook Apply(TreeView tree)
        {
            return All.GetValue(tree, a => new TreeLook(a));
        }

        /// <summary>What to show a node as, where that isn't its text.</summary>
        public Func<TreeNode, string> TextOf { get; set; }

        /// <summary>Whether a node of a tree with tick boxes has one; all do by default. One without can't be ticked.</summary>
        public Func<TreeNode, bool> HasTick { get; set; }

        /// <summary>Draws a node's picture, in the place of the one in the tree's image list, on a color.</summary>
        public Action<Graphics, TreeNode, Rectangle, Color> DrawPicture { get; set; }

        /// <summary>Draws what goes after a node's name, in what its row has left to the right of it, on the row's color.</summary>
        public Action<Graphics, TreeNode, Rectangle, Color> DrawAfter { get; set; }

        private TreeLook(TreeView tree)
        {
            _tree = tree;
            tree.BorderStyle = BorderStyle.None;
            tree.Font = Look.Text;
            tree.ItemHeight = RowHeight;
            tree.Indent = Indent;
            // a tree with lines can't have its rows picked across their whole width
            tree.ShowLines = false;
            tree.FullRowSelect = true;
            tree.HideSelection = false;
            tree.DrawMode = TreeViewDrawMode.OwnerDrawAll;

            tree.DrawNode += DrawRow;
            tree.BeforeCheck += (s, e) => e.Cancel |= HasTick != null && !HasTick(e.Node);
            tree.MouseMove += (s, e) => SetHover(tree.GetNodeAt(e.Location));
            tree.MouseLeave += (s, e) => SetHover(null);
#if !LIB
            if (NativeLook.IsWindows)
                new Window(this);
#endif
        }

        #region Drawing

        private void DrawRow(object sender, DrawTreeNodeEventArgs e)
        {
            var node = e.Node;
            var name = node.Bounds;
            // out of view, as one is while it is added
            if (name.Height <= 0)
                return;

            var g = e.Graphics;
            int right = _tree.ClientSize.Width;
            bool current = (e.State & TreeNodeStates.Selected) != 0;
            var back = Look.FillRow(g, new Rectangle(0, name.Y, right, name.Height), _tree.BackColor, node == _hover, current);

            // its tick box and its picture are where Windows has them, to the left of its name, which is where it takes
            // clicks on them
            int ticks = _tree.CheckBoxes ? SystemInformation.SmallIconSize.Width : 0;
            int picture = _tree.ImageList != null ? _tree.ImageList.ImageSize.Width : 0;
            int x = name.X - ticks - (picture > 0 ? picture + PictureGap : 0);

            if (node.Nodes.Count > 0 && _tree.ShowPlusMinus && (node.Parent != null || _tree.ShowRootLines))
                Look.DrawArrow(g, Look.Blend(back, Look.Ink, 0.6), x - Indent / 2f - 1, name.Y + name.Height / 2f,
                    node.IsExpanded ? Pointing.Down : Pointing.Right, 4);

            if (ticks > 0 && (HasTick == null || HasTick(node)))
            {
                Look.DrawTick(g, new Rectangle(x, name.Y, ticks, name.Height), node.Checked, back, _tree.Enabled);
                x += ticks + TickGap;
            }

            if (picture > 0)
            {
                var room = new Rectangle(x, name.Y, picture, name.Height);
                if (DrawPicture != null)
                    DrawPicture(g, node, room, back);
                else
                    Look.DrawImage(g, room, _tree.ImageList, PictureOf(node, current));
                x += picture + PictureGap;
            }

            var text = TextOf != null ? TextOf(node) : node.Text;
            var font = node.NodeFont ?? _tree.Font;
            int wide = Look.WidthOf(text, font);
            if (!node.BackColor.IsEmpty)
            {
                using (var fill = new SolidBrush(back = node.BackColor))
                    g.FillRectangle(fill, x - 2, name.Y, wide + 4, name.Height);
            }

            var ink = !_tree.Enabled ? Look.Off(back) : node.ForeColor.IsEmpty ? _tree.ForeColor : node.ForeColor;
            Look.DrawText(g, text, font, ink, Rectangle.FromLTRB(x, name.Y, Math.Max(x, right), name.Bottom), pad: 0);
            DrawAfter?.Invoke(g, node, Rectangle.FromLTRB(x + wide, name.Y, Math.Max(x + wide, right), name.Bottom), back);
        }

        // the node's own, or the tree's for those with none
        private int PictureOf(TreeNode node, bool current)
        {
            var images = _tree.ImageList.Images;
            int IndexOf(string key, int index) => string.IsNullOrEmpty(key) ? index : images.IndexOfKey(key);

            int own = current ? IndexOf(node.SelectedImageKey, node.SelectedImageIndex) : IndexOf(node.ImageKey, node.ImageIndex);
            return own >= 0 ? own
                : current ? IndexOf(_tree.SelectedImageKey, _tree.SelectedImageIndex)
                : IndexOf(_tree.ImageKey, _tree.ImageIndex);
        }

        /// <summary>
        /// A value after a node's name (<see cref="DrawAfter"/>) as the inspectors have them: in the accent, and dim after it
        /// what it is in.
        /// </summary>
        public static void DrawValue(Graphics g, Rectangle room, string value, string units, Color back)
        {
            if (room.Width <= Look.CellPad)
                return;

            Look.DrawText(g, value, ValueFont, Look.AccentOn(back), room, pad: 0);
            int wide = Look.WidthOf(value, ValueFont) + (value.Length > 0 ? Look.CellPad : 0);
            if (!string.IsNullOrEmpty(units) && wide < room.Width)
                DrawNote(g, Rectangle.FromLTRB(room.X + wide, room.Y, room.Right, room.Bottom), units, back);
        }

        /// <summary>Dim text after a node's name.</summary>
        public static void DrawNote(Graphics g, Rectangle room, string text, Color back)
        {
            Look.DrawText(g, text, Look.Text, Look.Blend(back, Look.Ink, 0.55), room, pad: 0);
        }

        #endregion

        #region The row under the pointer

        private void SetHover(TreeNode node)
        {
            if (node == _hover)
                return;

            var before = _hover;
            _hover = node;
            InvalidateRow(before);
            InvalidateRow(node);
        }

        private void InvalidateRow(TreeNode node)
        {
            if (node == null || node.TreeView != _tree)
                return;

            var r = node.Bounds;
            if (r.Height > 0)
                _tree.Invalidate(new Rectangle(0, r.Y, _tree.ClientSize.Width, r.Height));
        }

        #endregion

#if !LIB
        /// <summary>The tree's window, for what Windows does in it that its events don't tell.</summary>
        private sealed class Window : NativeWindow
        {
            private const int TVM_SETEXTENDEDSTYLE = 0x1100 + 44, TVS_EX_DOUBLEBUFFER = 0x0004;

            private readonly TreeLook _look;
            private readonly TreeView _tree;

            public Window(TreeLook look)
            {
                _look = look;
                _tree = look._tree;
                _tree.HandleCreated += (s, e) => Attach();
                if (_tree.IsHandleCreated)
                    Attach();
            }

            private void Attach()
            {
                AssignHandle(_tree.Handle);
                // DoubleBuffered doesn't reach what Windows draws, which would erase the tree and draw its rows on the
                // screen one by one: the tree buffers it itself
                NativeLook.SendMessage(Handle, TVM_SETEXTENDEDSTYLE, (IntPtr) TVS_EX_DOUBLEBUFFER, (IntPtr) TVS_EX_DOUBLEBUFFER);
            }

            // a press where Windows has a node's tick box. The second of a double click turns it over again, as the first did,
            // where Windows would turn over only its own; and a node without one has its name there
            private void PressTick(ref Message m)
            {
                var at = NativeLook.PointOf(m);
                var hit = _tree.HitTest(at);
                if (hit.Location != TreeViewHitTestLocations.StateImage)
                    return;

                if (_look.HasTick == null || _look.HasTick(hit.Node))
                    m.Msg = NativeLook.WM_LBUTTONDOWN;
                else
                    m.LParam = (IntPtr) (at.Y << 16 | (hit.Node.Bounds.X + 1) & 0xffff);
            }

            protected override void WndProc(ref Message m)
            {
                switch (m.Msg)
                {
                    // the buffer has the background with the rows
                    case NativeLook.WM_ERASEBKGND:
                        m.Result = (IntPtr) 1;
                        return;
                    case NativeLook.WM_NCPAINT:
                        base.WndProc(ref m);
                        NativeLook.PaintCorner(Handle, _tree.BackColor);
                        return;
                    case NativeLook.WM_CTLCOLOREDIT:
                        NativeLook.ColorEditor(ref m);
                        return;
                    case NativeLook.WM_LBUTTONDOWN when _tree.CheckBoxes:
                    case NativeLook.WM_LBUTTONDBLCLK when _tree.CheckBoxes:
                        PressTick(ref m);
                        break;
                    // another row comes under the pointer as they move
                    case NativeLook.WM_VSCROLL:
                    case NativeLook.WM_MOUSEWHEEL:
                        base.WndProc(ref m);
                        var at = _tree.PointToClient(Control.MousePosition);
                        _look.SetHover(_tree.ClientRectangle.Contains(at) ? _tree.GetNodeAt(at) : null);
                        return;
                }

                base.WndProc(ref m);
            }
        }
#endif
    }
}
