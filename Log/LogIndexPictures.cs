using MissionPlanner.Controls.Logs;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;

namespace MissionPlanner.Log
{
    /// <summary>
    /// The map pictures beside the Log Index's rows (LogMap's, next to each log), read on pool threads and kept as the
    /// square they are shown in, the middle of each, so a row never waits for its. The ones used longest ago go once
    /// there are many.
    /// </summary>
    internal sealed class LogIndexPictures : IDisposable
    {
        public const int Side = 88;

        private const int Most = 600;
        private const int Readers = 3;

        private sealed class Entry
        {
            public string File;
            // null for a log without a map
            public Bitmap Picture;
        }

        private readonly Action<string> _ready;
        // the lock for all of these
        private readonly Dictionary<string, LinkedListNode<Entry>> _read = new Dictionary<string, LinkedListNode<Entry>>();
        private readonly LinkedList<Entry> _byUse = new LinkedList<Entry>();
        private readonly HashSet<string> _reading = new HashSet<string>();
        private List<string> _wanted = new List<string>();
        private HashSet<string> _shown = new HashSet<string>();
        private int _readers;
        private bool _disposed;

        /// <param name="ready">A file on screen has been read; called on the thread that read it.</param>
        public LogIndexPictures(Action<string> ready)
        {
            _ready = ready;
        }

        /// <summary>Whether it is known yet; the picture is null for a log without one.</summary>
        public bool TryGet(string file, out Bitmap picture)
        {
            picture = null;
            if (string.IsNullOrEmpty(file))
                return true;

            lock (_read)
            {
                if (!_read.TryGetValue(file, out var node))
                    return false;
                _byUse.Remove(node);
                _byUse.AddFirst(node);
                picture = node.Value.Picture;
                return true;
            }
        }

        /// <summary>
        /// The ones to have, in order, in place of those asked for before, the first of them on screen. Called on the
        /// window's thread, which alone draws them, so the ones let go here aren't being drawn.
        /// </summary>
        public void Want(List<string> files, int shown)
        {
            lock (_read)
            {
                if (_disposed)
                    return;

                _shown = new HashSet<string>(files.Take(shown));
                _wanted = files.Where(a => !string.IsNullOrEmpty(a) && !_read.ContainsKey(a)).ToList();
                while (_byUse.Count > Most)
                {
                    var oldest = _byUse.Last.Value;
                    _byUse.RemoveLast();
                    _read.Remove(oldest.File);
                    oldest.Picture?.Dispose();
                }

                while (_readers < Math.Min(Readers, _wanted.Count))
                {
                    _readers++;
                    ThreadPool.QueueUserWorkItem(o => ReadWanted());
                }
            }
        }

        private void ReadWanted()
        {
            while (true)
            {
                string file;
                lock (_read)
                {
                    file = _disposed ? null : _wanted.FirstOrDefault(a => !_read.ContainsKey(a) && !_reading.Contains(a));
                    if (file == null)
                    {
                        _readers--;
                        return;
                    }

                    _reading.Add(file);
                }

                var picture = Read(file);
                bool shown;
                lock (_read)
                {
                    shown = _shown.Contains(file);
                    _reading.Remove(file);
                    if (_disposed)
                        picture?.Dispose();
                    else
                        _read[file] = _byUse.AddFirst(new Entry {File = file, Picture = picture});
                }

                if (shown)
                    _ready(file);
            }
        }

        private static Bitmap Read(string file)
        {
            try
            {
                using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, 
                           FileShare.ReadWrite | FileShare.Delete))
                using (var full = Image.FromStream(stream, false, false))
                {
                    // LogMap's words in place of a map ("No gps data"), which a map is never as small as
                    if (full.Width <= 100 && full.Height <= 100)
                        return null;

                    int side = Math.Min(full.Width, full.Height);
                    using (var small = new Bitmap(Side, Side, PixelFormat.Format32bppPArgb))
                    {
                        using (var g = Graphics.FromImage(small))
                        using (var edges = new ImageAttributes())
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            edges.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(full, new Rectangle(0, 0, Side, Side), (full.Width - side) / 2,
                                (full.Height - side) / 2, side, side, GraphicsUnit.Pixel, edges);
                        }

                        // with its corners rounded
                        var picture = new Bitmap(Side, Side, PixelFormat.Format32bppPArgb);
                        using (var g = Graphics.FromImage(picture))
                        using (var brush = new TextureBrush(small))
                        using (var path = LogStyle.Rounded(new RectangleF(0, 0, Side, Side), 4))
                        {
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.PixelOffsetMode = PixelOffsetMode.Half;
                            g.FillPath(brush, path);
                        }

                        return picture;
                    }
                }
            }
            catch (Exception)
            {
                // gone, or not a picture
                return null;
            }
        }

        public void Dispose()
        {
            lock (_read)
            {
                _disposed = true;
                foreach (var entry in _byUse)
                    entry.Picture?.Dispose();
                _byUse.Clear();
                _read.Clear();
                _wanted.Clear();
            }
        }
    }
}
