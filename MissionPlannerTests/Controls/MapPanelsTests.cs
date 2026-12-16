using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Controls.Tests
{
    /// <summary>The panels drawn on the 2D maps: which of them gets the mouse, the zoom, and a home typed in.</summary>
    [TestClass]
    public class MapPanelsTests
    {
        private sealed class Panel : IMapPanel
        {
            public Rectangle Area;
            public readonly List<string> Heard = new List<string>();

            public bool HitTest(Point location) => Area.Contains(location);
            public void OnMouseMove(MouseEventArgs e) => Heard.Add("move");
            public void OnMouseDown(MouseEventArgs e) => Heard.Add("down");
            public void OnMouseUp(MouseEventArgs e) => Heard.Add("up");
            public void OnMouseWheel(MouseEventArgs e) => Heard.Add("wheel");
            public void OnMouseLeave() => Heard.Add("leave");
        }

        private static MouseEventArgs At(int x, int y, int delta = 0)
        {
            return new MouseEventArgs(MouseButtons.Left, 1, x, y, delta);
        }

        [TestMethod]
        public void TheTopmostPanelHasTheMouse()
        {
            var top = new Panel {Area = new Rectangle(0, 0, 50, 50)};
            var under = new Panel {Area = new Rectangle(0, 0, 100, 100)};
            using (var map = new myGMAP())
            {
                var panels = new MapPanels(map, top, null, under);
                Assert.IsTrue(panels.HitTest(new Point(80, 80)));
                Assert.IsFalse(panels.HitTest(new Point(150, 80)));

                panels.OnMouseMove(At(20, 20));
                panels.OnMouseWheel(At(20, 20, 120));
                panels.OnMouseMove(At(80, 80));
                panels.OnMouseLeave();
            }

            CollectionAssert.AreEqual(new[] {"move", "wheel", "leave"}, top.Heard);
            CollectionAssert.AreEqual(new[] {"move", "leave"}, under.Heard);
        }

        [TestMethod]
        public void APressStaysWithItsPanel()
        {
            var a = new Panel {Area = new Rectangle(0, 0, 50, 50)};
            var b = new Panel {Area = new Rectangle(50, 0, 50, 50)};
            using (var map = new myGMAP())
            {
                var panels = new MapPanels(map, a, b);
                panels.OnMouseDown(At(20, 20));
                panels.OnMouseMove(At(80, 20));
                panels.OnMouseUp(At(80, 20));
                panels.OnMouseMove(At(80, 20));
            }

            CollectionAssert.AreEqual(new[] {"down", "move", "up", "leave"}, a.Heard);
            CollectionAssert.AreEqual(new[] {"move"}, b.Heard);
        }

        [TestMethod]
        public void TheZoomStepsAndSlides()
        {
            using (var map = new myGMAP {MinZoom = 4, MaxZoom = 24})
            {
                double level = 0;
                var zoom = new MapZoom(map) {Bounds = new Rectangle(0, 0, MapZoom.Width, 400), ZoomTo = a => level = a};
                map.Zoom = 10;

                zoom.OnMouseDown(At(18, 10));
                zoom.OnMouseUp(At(18, 10));
                Assert.AreEqual(11, level, 0.001);

                zoom.OnMouseDown(At(18, 390));
                zoom.OnMouseUp(At(18, 390));
                Assert.AreEqual(9, level, 0.001);

                // dragged past either end, and off the side
                zoom.OnMouseDown(At(18, 200));
                Assert.AreEqual(14, level, 2);
                zoom.OnMouseMove(At(-300, -50));
                Assert.AreEqual(24, level, 0.001);
                zoom.OnMouseMove(At(-300, 900));
                Assert.AreEqual(4, level, 0.001);
                zoom.OnMouseUp(At(-300, 900));
            }
        }

        [TestMethod]
        public void AHomeIsReadInEitherCulture()
        {
            var before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                double value;
                Assert.IsTrue(HomeEditor.TryParse("-117,5", 180, out value));
                Assert.AreEqual(-117.5, value);
                Assert.IsTrue(HomeEditor.TryParse("34.5", 90, out value));
                Assert.AreEqual(34.5, value);
                Assert.IsFalse(HomeEditor.TryParse("90.1", 90, out value));
                Assert.IsFalse(HomeEditor.TryParse("", 90, out value));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }
    }
}
