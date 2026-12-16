using GMap.NET;
using GMap.NET.MapProviders;
using MissionPlanner.Comms;
using MissionPlanner.Utilities;
using SkiaSharp;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MissionPlanner.Log
{
    public class LogMap
    {
        public static void MapLogs(string[] logs)
        {
            Parallel.ForEach(logs, logfile => { ProcessFile(logfile); });
        }

        public static void ProcessFile(string logfile)
        {
            ProcessFile(logfile, CancellationToken.None);
        }

        public static void ProcessFile(string logfile, CancellationToken stop)
        {
            if (File.Exists(logfile + ".jpg") && !IsStrip(logfile + ".jpg"))
                return;

            double minx = 99999;
            double maxx = -99999;
            double miny = 99999;
            double maxy = -99999;

            bool sitl = false;

            Dictionary<ulong, List<PointLatLngAlt>> loc_list = new Dictionary<ulong, List<PointLatLngAlt>>();

            try
            {
                if (logfile.ToLower().EndsWith(".tlog"))
                {
                    Comms.CommsFile cf = new CommsFile();
                    cf.Open(logfile);

                    using (CommsStream cs = new CommsStream(cf, cf.BytesToRead))
                    {
                        MAVLink.MavlinkParse parse = new MAVLink.MavlinkParse(true);

                        while (cs.Position < cs.Length)
                        {
                            if (stop.IsCancellationRequested)
                                return;

                            try
                            {
                                MAVLink.MAVLinkMessage packet = parse.ReadPacket(cs);

                                if (packet == null || packet.Length < 5)
                                    continue;

                                if (packet.msgid == (byte)MAVLink.MAVLINK_MSG_ID.SIM_STATE ||
                                    packet.msgid == (byte)MAVLink.MAVLINK_MSG_ID.SIMSTATE)
                                {
                                    sitl = true;
                                }

                                if (packet.msgid == (byte)MAVLink.MAVLINK_MSG_ID.GLOBAL_POSITION_INT)
                                {
                                    var loc = packet.ToStructure<MAVLink.mavlink_global_position_int_t>();

                                    double lat = loc.lat / 1e7, lon = loc.lon / 1e7;

                                    // without a fix, the autopilot has itself within meters of 0, 0
                                    if (loc.lat == 0 || loc.lon == 0 || (Math.Abs(lat) < 0.01 && Math.Abs(lon) < 0.01))
                                        continue;

                                    var id = (ulong)packet.sysid * 256 + packet.compid;

                                    if (!loc_list.ContainsKey(id))
                                        loc_list[id] = new List<PointLatLngAlt>();

                                    loc_list[id].Add(new PointLatLngAlt(lat, lon));

                                    minx = Math.Min(minx, lon);
                                    maxx = Math.Max(maxx, lon);
                                    miny = Math.Min(miny, lat);
                                    maxy = Math.Max(maxy, lat);
                                }
                            }
                            catch { }
                        }
                    }
                    cf.Close();
                }
                else if (logfile.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) || logfile.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                {
                    using (
                        DFLogBuffer colbuf =
                            new DFLogBuffer(logfile)
                        )
                    {
                        loc_list[0] = new List<PointLatLngAlt>();

                        foreach (var item in colbuf.GetEnumeratorType("GPS"))
                        {
                            if (stop.IsCancellationRequested)
                                return;

                            if (item.msgtype.StartsWith("GPS"))
                            {
                                if (!colbuf.dflog.logformat.ContainsKey("GPS"))
                                    continue;

                                var status =
                                    double.Parse(item.items[colbuf.dflog.FindMessageOffset(item.msgtype, "Status")], CultureInfo.InvariantCulture);
                                var lat = double.Parse(item.items[colbuf.dflog.FindMessageOffset(item.msgtype, "Lat")], CultureInfo.InvariantCulture);
                                var lon = double.Parse(item.items[colbuf.dflog.FindMessageOffset(item.msgtype, "Lng")], CultureInfo.InvariantCulture);

                                if (lat == 0 || lon == 0 || status < 3)
                                    continue;

                                loc_list[0].Add(new PointLatLngAlt(lat, lon));

                                minx = Math.Min(minx, lon);
                                maxx = Math.Max(maxx, lon);
                                miny = Math.Min(miny, lat);
                                maxy = Math.Max(maxy, lat);
                            }

                        }
                    }
                }

                if (loc_list.Values.Any(a => a.Count > 10))
                {
                    // add a bit of buffer
                    var area = Square(RectLatLng.FromLTRB(minx - 0.001, maxy + 0.001, maxx + 0.001, miny - 0.001));
                    int tiles;
                    using (var map = GetMap(area, stop, out tiles))
                    using (var grap = Graphics.FromImage(map))
                    {
                        // no connection: the strip it was to take the place of is kept for now
                        if (stop.IsCancellationRequested || (tiles == 0 && File.Exists(logfile + ".jpg")))
                            return;

                        if (sitl)
                        {
                            AddTextToMap(grap, "SITL");
                        }

                        Color[] colours =
                        {
                            Color.Red, Color.Orange, Color.Yellow, Color.Green, Color.Blue, Color.Indigo,
                            Color.Violet, Color.Pink
                        };

                        int a = 0;
                        foreach (var locs in loc_list.Values)
                        {
                            PointF lastpoint = new PointF();
                            // wide enough to still be seen at the size the Log Index shows the map
                            var pen = new Pen(colours[a % (colours.Length - 1)], Math.Max(1.5f, map.Width / 130f));

                            foreach (var loc in locs)
                            {
                                PointF newpoint = GetPixel(area, loc, map.Size);

                                if (!lastpoint.IsEmpty)
                                    grap.DrawLine(pen, lastpoint, newpoint);

                                lastpoint = newpoint;
                            }

                            a++;
                        }

                        // written over, a longer one would leave its end behind
                        File.Delete(logfile + ".jpg");
                        map.Save(logfile + ".jpg", SKEncodedImageFormat.Jpeg);

                        File.SetLastWriteTime(logfile + ".jpg", new FileInfo(logfile).LastWriteTime);
                    }
                }
                else
                {
                    DoTextMap(logfile + ".jpg", "No gps data");

                    File.SetLastWriteTime(logfile + ".jpg", new FileInfo(logfile).LastWriteTime);
                }
            }
            catch (Exception ex)
            {
                if (ex.ToString().Contains("Mavlink 0.9"))
                    DoTextMap(logfile + ".jpg", "Old log\nMavlink 0.9");
            }
        }

        // the maps are square now: one that is long and thin was made before, most often stretched to 0, 0 by the
        // positions from before the fix, and is made again
        static bool IsStrip(string jpgname)
        {
            try
            {
                using (var codec = SKCodec.Create(jpgname))
                    return codec != null && Math.Max(codec.Info.Width, codec.Info.Height) >
                        1.5 * Math.Min(codec.Info.Width, codec.Info.Height);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // grows the shorter side, for the Log Index to show the whole flight in a square
        static RectLatLng Square(RectLatLng area)
        {
            double wide = area.Right - area.Left, top = North(area.Top), bottom = North(area.Bottom);
            double lng = Math.Max(0, top - bottom - wide) / 2, lat = Math.Max(0, wide - (top - bottom)) / 2;
            return RectLatLng.FromLTRB(area.Left - lng, Latitude(top + lat), area.Right + lng, Latitude(bottom - lat));
        }

        // how far up the map a latitude is, in degrees of longitude (the map is Mercator's), and back
        static double North(double lat)
        {
            return Math.Log(Math.Tan(Math.PI / 4 + lat * Math.PI / 360)) * 180 / Math.PI;
        }

        static double Latitude(double north)
        {
            return Math.Atan(Math.Exp(north * Math.PI / 180)) * 360 / Math.PI - 90;
        }

        static void DoTextMap(string jpgname, string text)
        {
            var map = new Bitmap(100, 100);

            var grap = Graphics.FromImage(map);

            AddTextToMap(grap, text);

            File.Delete(jpgname);
            map.Save(jpgname, SKEncodedImageFormat.Jpeg);

            map.Dispose();

            map = null;
        }

        static void AddTextToMap(Graphics grap, string text)
        {
            grap.DrawString(text, SystemFonts.DefaultFont, Brushes.Red, 0, 0, StringFormat.GenericDefault);
        }

        static PointF GetPixel(RectLatLng area, PointLatLngAlt loc, Size size)
        {
            double lon = loc.Lng;
            double lat = loc.Lat;

            double lonscale = (lon - area.Left)*(size.Width - Margin*2)/(area.Right - area.Left) + Margin;

            double top = North(area.Top);

            double latscale = (top - North(lat))*(size.Height - Margin*2)/(top - North(area.Bottom)) + Margin;

            return new PointF((float) lonscale, (float) latscale);
        }

        // pixels of map around the area
        const int Margin = 10;

        static Bitmap GetMap(RectLatLng area, CancellationToken stop, out int tiles)
        {
            tiles = 0;
            GMapProvider type = GMap.NET.MapProviders.GoogleSatelliteMapProvider.Instance;
            PureProjection prj = type.Projection;

            int zoom = 16;

            GPoint topLeftPx = prj.FromLatLngToPixel(area.LocationTopLeft, zoom);
            GPoint rightButtomPx = prj.FromLatLngToPixel(area.Bottom, area.Right, zoom);
            GPoint pxDelta = new GPoint(rightButtomPx.X - topLeftPx.X, rightButtomPx.Y - topLeftPx.Y);

            // zoom based on pixel density
            while (pxDelta.X > 2000)
            {
                zoom--;

                // current area
                topLeftPx = prj.FromLatLngToPixel(area.LocationTopLeft, zoom);
                rightButtomPx = prj.FromLatLngToPixel(area.Bottom, area.Right, zoom);
                pxDelta = new GPoint(rightButtomPx.X - topLeftPx.X, rightButtomPx.Y - topLeftPx.Y);
            }

            // get type list at new zoom level
            List<GPoint> tileArea = prj.GetAreaTileList(area, zoom, 0);

            Bitmap bmpDestination = new Bitmap((int) pxDelta.X + Margin*2, (int) pxDelta.Y + Margin*2);

            {
                using (Graphics gfx = Graphics.FromImage(bmpDestination))
                {
                    gfx.CompositingMode = CompositingMode.SourceOver;

                    // get tiles & combine into one
                    foreach (var p in tileArea)
                    {
                        if (stop.IsCancellationRequested)
                            break;

                        Console.WriteLine("Downloading[" + p + "]: " + tileArea.IndexOf(p) + " of " + tileArea.Count);

                        foreach (var tp in type.Overlays)
                        {
                            Exception ex;
                            using (var tile = GMaps.Instance.GetImageFrom(tp, p, zoom, out ex))
                            {
                                if (tile != null)
                                {
                                    using (tile)
                                    {
                                        long x = p.X*prj.TileSize.Width - topLeftPx.X + Margin;
                                        long y = p.Y*prj.TileSize.Width - topLeftPx.Y + Margin;
                                        {
                                            try
                                            {
                                                tile.Data.Position = 0;
                                                gfx.DrawImage(Image.FromStream(tile.Data), x, y, prj.TileSize.Width,
                                                    prj.TileSize.Height);
                                                tiles++;
                                            } catch (Exception) {  }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                return bmpDestination;
            }
        }
    }
}