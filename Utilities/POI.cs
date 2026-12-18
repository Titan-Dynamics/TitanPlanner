using GMap.NET.WindowsForms;
using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Maps;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace MissionPlanner.Utilities
{
    public class POI
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Store points of interest
        /// </summary>
        static ObservableCollection<PointLatLngAlt> POIs = new ObservableCollection<PointLatLngAlt>();

        private static EventHandler _POIModified;

        public static event EventHandler POIModified
        {
            add
            {
                _POIModified += value;

                // the first subscription reads the saved file and redraws every page
                if (LoadSaved())
                    return;

                // a page subscribing later (Plan opens after Data) still has to draw the POIs
                try
                {
                    value(null, null);
                }
                catch (Exception ex)
                {
                    log.Error("A page failed to draw the POIs when it subscribed", ex);
                }
            }
            remove { _POIModified -= value; }
        }

        private static string filename = Settings.GetUserDataDirectory() + "poi.txt";
        private static bool loading;
        // the saved file has been read, or there is none; until then it is not written
        private static bool loaded;

        /// <summary>The POI name: the first line of Tag, which also carries the position text.</summary>
        private static string NameOf(PointLatLngAlt pnt)
        {
            var tag = pnt.Tag ?? "";
            var nl = tag.IndexOf('\n');
            return nl >= 0 ? tag.Substring(0, nl) : tag;
        }

        static POI()
        {
            POIs.CollectionChanged += POIs_CollectionChanged;
        }

        private static void POIs_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            try
            {
                // before the saved file has been read, saving would replace it with a list that
                // is missing its POIs
                if (loading || !loaded)
                    return;
                SaveFile(filename);
            }
            catch { }
        }

        /// <summary>
        /// Read the saved file into the list. Several pages subscribe (Data, Plan); loading it once
        /// per subscriber duplicated every POI on each start, and the next save made the duplicates
        /// permanent. A read that fails, for example while another program holds the file, is
        /// retried on the next subscription. Only a file that does not exist counts as nothing to
        /// read; File.Exists cannot tell that apart from a file that cannot be read.
        /// </summary>
        /// <returns>true when the list was read now and the pages have been redrawn</returns>
        private static bool LoadSaved()
        {
            if (loaded)
                return false;

            int duplicates = 0;
            try
            {
                duplicates = LoadFile(filename);
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
            {
                // no saved file yet; the first save creates it
            }
            catch (Exception ex)
            {
                // read again when the next page subscribes; until then the file is not written
                log.Error("Failed to read " + filename + ", will try again on the next subscription", ex);
                return false;
            }

            loaded = true;

            // write the file back without its duplicates, which repairs files that grew before the
            // list was loaded once. A failed write must not stop the redraw below: the caller is
            // told the pages have been drawn, and draws nothing itself.
            if (duplicates > 0)
            {
                try
                {
                    SaveFile(filename);
                }
                catch (Exception ex)
                {
                    log.Error("Failed to rewrite " + filename + " without its duplicate POIs", ex);
                }
            }

            // redraw now
            try
            {
                if (_POIModified != null)
                    _POIModified(null, null);
            }
            catch (Exception ex)
            {
                log.Error("A page failed to draw the POIs after loading " + filename, ex);
            }

            return true;
        }

        // the color last picked for one, which the next starts with
        private const string SettingColor = "poi_color";

        /// <summary>Its own color, or the theme's accent for one without.</summary>
        private static Color ColorOf(PointLatLngAlt pnt)
        {
            return pnt.color.IsEmpty ? MapButton.Accent : pnt.color;
        }

        /// <summary>
        /// The POIs as they are now, each with the color it is drawn in, for what draws them apart from the 2D maps (the 3D
        /// map, which takes it as they change, on the thread that changes them).
        /// </summary>
        public static List<(PointLatLngAlt Point, Color Color)> Snapshot()
        {
            return POIs.Select(a => (a, ColorOf(a))).ToList();
        }

        // empty for none
        private static Color ReadColor(string text)
        {
            return text != null && text.Length == 7 && text[0] == '#' &&
                   int.TryParse(text.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
                ? Color.FromArgb(255, Color.FromArgb(rgb))
                : Color.Empty;
        }

        private static string WriteColor(Color color)
        {
            return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }

        public static void POIAdd(PointLatLngAlt Point, string tag)
        {
            POIAdd(Point, tag, Color.Empty);
        }

        private static void POIAdd(PointLatLngAlt Point, string tag, Color color)
        {
            // local copy
            PointLatLngAlt pnt = Point;

            pnt.color = color;
            SetName(pnt, tag);

            POI.POIs.Add(pnt);

            if (_POIModified != null && !loading)
                _POIModified(null, null);
        }

        /// <summary>Asks for its name and color, and adds it there or where its position is changed to.</summary>
        public static void POIAdd(PointLatLngAlt Point)
        {
            if (Point == null)
                return;

            var pnt = new PointLatLngAlt(Point.Lat, Point.Lng, Point.Alt) {color = ReadColor(Settings.Instance[SettingColor])};
            using (var dialog = new PoiDialog("Insert POI", "", pnt.Lat, pnt.Lng, ColorOf(pnt)))
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                    return;
                pnt.Lat = dialog.Lat;
                pnt.Lng = dialog.Lng;
                POIAdd(pnt, dialog.PoiName, Picked(dialog, pnt));
            }
        }

        // one left in the accent stays in it, whatever the theme is later
        private static Color Picked(PoiDialog dialog, PointLatLngAlt pnt)
        {
            if (dialog.PoiColor.ToArgb() == ColorOf(pnt).ToArgb())
                return pnt.color;
            Settings.Instance[SettingColor] = WriteColor(dialog.PoiColor);
            return dialog.PoiColor;
        }

        // a line of the file has it after the position, between tabs
        private static void SetName(PointLatLngAlt pnt, string name)
        {
            name = string.Join(" ", (name ?? "").Split(new[] {'\t', '\r', '\n'}, StringSplitOptions.RemoveEmptyEntries)).Trim();
            pnt.Tag = (name == "" ? "POI" : name) + "\n" + pnt.Lat.ToString("0.0000000") + "  " + pnt.Lng.ToString("0.0000000");
        }

        public static void POIDelete(GMapMarkerPOI Point)
        {
            if (Point?.Point == null || !POIs.Remove(Point.Point))
                return;

            if (_POIModified != null)
                _POIModified(null, null);
        }

        /// <summary>Asks for its name, position and color, as they are.</summary>
        public static void POIEdit(GMapMarkerPOI Point)
        {
            var pnt = Point?.Point;
            if (pnt == null || !POIs.Contains(pnt))
                return;

            using (var dialog = new PoiDialog("Edit POI", NameOf(pnt), pnt.Lat, pnt.Lng, ColorOf(pnt)))
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                    return;
                pnt.color = Picked(dialog, pnt);
                Change(pnt, dialog.PoiName, dialog.Lat, dialog.Lng);
            }
        }

        /// <summary>It was dragged to where its marker is.</summary>
        public static void POIMove(GMapMarkerPOI Point)
        {
            var pnt = Point?.Point;
            if (pnt != null && POIs.Contains(pnt) && pnt.Point() != Point.Position)
                Change(pnt, NameOf(pnt), Point.Position.Lat, Point.Position.Lng);
        }

        private static void Change(PointLatLngAlt pnt, string name, double lat, double lng)
        {
            pnt.Lat = lat;
            pnt.Lng = lng;
            SetName(pnt, name);

            Changed();
        }

        // saved and drawn again, for what the list doesn't say by itself: one changed, or many read at once
        private static void Changed()
        {
            POIs_CollectionChanged(null, null);
            if (_POIModified != null)
                _POIModified(null, null);
        }

        private const string FileFilter = "POI files (*.txt)|*.txt|All files (*.*)|*.*";

        public static int Count => POIs.Count;

        /// <summary>Asks for a file, and writes them all to it.</summary>
        public static void POISave()
        {
            using (var dialog = new SaveFileDialog {Title = "Export POIs", Filter = FileFilter, FileName = "POIs.txt"})
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                    return;

                try
                {
                    SaveFile(dialog.FileName);
                    Tell(Number(POIs.Count) + " exported to " + Path.GetFileName(dialog.FileName));
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                    CustomMessageBox.Show("The POIs couldn't be exported: " + ex.Message, Strings.ERROR);
                }
            }
        }

        /// <summary>Asks for files, and adds the ones in them that aren't here already.</summary>
        public static void POILoad()
        {
            using (var dialog = new OpenFileDialog {Title = "Import POIs", Filter = FileFilter, Multiselect = true})
            {
                if (dialog.ShowDialog() == DialogResult.OK)
                    Import(dialog.FileNames);
            }
        }

        private static void Import(string[] fileNames)
        {
            int before = POIs.Count, held = 0;
            bool failed = false;
            try
            {
                foreach (var fileName in fileNames)
                    held += LoadFile(fileName);
            }
            catch (Exception ex)
            {
                failed = true;
                log.Error(ex);
                CustomMessageBox.Show("The POIs couldn't be imported: " + ex.Message, Strings.ERROR);
            }

            int added = POIs.Count - before;
            if (added > 0)
                Changed();

            if (added > 0 || held > 0)
                Tell(Number(added) + " imported" + (held > 0 ? ", " + held + " already here" : ""));
            else if (!failed)
                Tell("No POIs found to import");
        }

        /// <summary>Deletes them all, once that is confirmed, as there is no way back.</summary>
        public static void POIClear()
        {
            if (POIs.Count == 0 || CustomMessageBox.Show(
                    (POIs.Count == 1 ? "Delete the POI?" : "Delete all " + POIs.Count + " POIs?") +
                    " This can't be undone.\n\nExport them first to keep them.",
                    "Clear All POIs", MessageBoxButtons.OKCancel) != (int) DialogResult.OK)
                return;

            POIs.Clear();
            if (_POIModified != null)
                _POIModified(null, null);
        }

        private static string Number(int count)
        {
            return count + (count == 1 ? " POI" : " POIs");
        }

        // a note that goes by itself
        private static void Tell(string message)
        {
            var window = MainV2.instance;
            if (window != null)
                new ParamWriteToast(message, window).Show(window);
        }

        private static void SaveFile(string fileName)
        {
            using (Stream file = File.Open(fileName, FileMode.Create))
            {
                foreach (var item in POI.POIs)
                {
                    string line = CoordText(item.Lat) + "\t" + CoordText(item.Lng) + "\t" +
                                  item.Tag.Substring(0, item.Tag.IndexOf('\n')) +
                                  (item.color.IsEmpty ? "" : "\t" + WriteColor(item.color)) + "\r\n";
                    byte[] buffer = Encoding.UTF8.GetBytes(line);
                    file.Write(buffer, 0, buffer.Length);
                }
            }
        }

        /// <summary>
        /// Merge the POIs in <paramref name="fileName"/> into the list. An entry with the same
        /// position and name as one already held is skipped, so loading a file twice, or a file
        /// that already contains duplicates, never piles markers on top of each other.
        /// </summary>
        /// <returns>the number of entries skipped as duplicates</returns>
        private static int LoadFile(string fileName)
        {
            var held = new HashSet<string>(POIs.Select(pnt => Key(pnt.Lat, pnt.Lng, NameOf(pnt))));
            int skipped = 0;
            loading = true;
            try
            {
                // read only, and let other programs (virus scanners, sync clients) keep it open
                using (Stream file = File.Open(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    using (StreamReader sr = new StreamReader(file))
                    {
                        while (!sr.EndOfStream)
                        {
                            string[] items = sr.ReadLine().Split('\t');

                            if (items.Length < 3)
                                continue;

                            double lat, lng;
                            if (!double.TryParse(items[0], NumberStyles.Float, CultureInfo.InvariantCulture, out lat) ||
                                !double.TryParse(items[1], NumberStyles.Float, CultureInfo.InvariantCulture, out lng))
                                continue;

                            if (!held.Add(Key(lat, lng, items[2])))
                            {
                                skipped++;
                                continue;
                            }

                            POIAdd(new PointLatLngAlt(lat, lng), items[2], ReadColor(items.Length > 3 ? items[3] : null));
                        }
                    }
                }
            }
            finally
            {
                loading = false;
            }

            return skipped;
        }

        /// <summary>
        /// Identifies a POI when skipping duplicates: the position exactly as SaveFile writes it,
        /// and the name. Comparing the written text rather than the doubles lets a point placed on
        /// the map match the same point read back from a saved file.
        /// </summary>
        private static string Key(double lat, double lng, string name)
        {
            return CoordText(lat) + "\t" + CoordText(lng) + "\t" + name;
        }

        /// <summary>
        /// A latitude or longitude as the file stores it. SaveFile and Key share this, so the key is
        /// the text the file holds whatever digits the runtime's default double format keeps (15
        /// significant on .NET Framework, the shortest round trip on newer runtimes).
        /// </summary>
        private static string CoordText(double value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        public static void UpdateOverlay(GMap.NET.WindowsForms.GMapOverlay poioverlay)
        {
            if (poioverlay == null)
                return;

            poioverlay.Clear();

            foreach (var pnt in POIs)
            {
                poioverlay.Markers.Add(new GMapMarkerPOI(pnt)
                {
                    Point = pnt,
                    Color = ColorOf(pnt),
                    ToolTipMode = MarkerTooltipMode.OnMouseOver,
                    ToolTipText = pnt.Tag
                });
            }
        }
    }
}