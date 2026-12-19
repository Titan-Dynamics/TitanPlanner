using System.Drawing;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class MultiPlotTests
    {
        [TestMethod]
        public void OneGraphIsOneColumn()
        {
            Assert.AreEqual(1, MultiPlotGrid.Columns(1, new Size(500, 300)));
        }

        [TestMethod]
        public void NoGraphsHaveNoColumns()
        {
            Assert.AreEqual(0, MultiPlotGrid.Columns(0, new Size(500, 300)));
        }

        [TestMethod]
        public void NoSpaceIsOneColumn()
        {
            Assert.AreEqual(1, MultiPlotGrid.Columns(3, Size.Empty));
        }

        [TestMethod]
        public void FourGraphsAtFiveByThreeAreTwoByTwo()
        {
            // two columns of two make each 500 x 300, the target exactly
            Assert.AreEqual(2, MultiPlotGrid.Columns(4, new Size(1000, 600)));
        }

        [TestMethod]
        public void AWideAreaPutsGraphsSideBySide()
        {
            Assert.AreEqual(3, MultiPlotGrid.Columns(3, new Size(1500, 300)));
        }

        [TestMethod]
        public void ATallAreaStacksGraphs()
        {
            Assert.AreEqual(1, MultiPlotGrid.Columns(3, new Size(500, 900)));
        }

        [TestMethod]
        public void SixGraphsInATallerAreaAreTwoColumnsOfThree()
        {
            Assert.AreEqual(2, MultiPlotGrid.Columns(6, new Size(1000, 900)));
        }

        [TestMethod]
        public void AnEvenCountIsSplitEvenly()
        {
            // four columns (4 + 2) would make each 500 x 300, the target; three columns of two rows fill every row
            Assert.AreEqual(3, MultiPlotGrid.Columns(6, new Size(2000, 600)));
            Assert.AreEqual(0, 6 % MultiPlotGrid.Columns(6, new Size(1700, 900)));
            Assert.AreEqual(0, 8 % MultiPlotGrid.Columns(8, new Size(1600, 700)));
        }

        [TestMethod]
        public void AnOddCountCanHaveAShortLastRow()
        {
            // three columns (3 + 2) make each 500 x 300
            Assert.AreEqual(3, MultiPlotGrid.Columns(5, new Size(1500, 600)));
        }

        [TestMethod]
        public void TheGapsCountAgainstTheSpace()
        {
            // 1000 x 600 with 100 between: two columns make 450 x 250 (1.8), three 267 x 250, one 1000 x 75
            Assert.AreEqual(2, MultiPlotGrid.Columns(4, new Size(1000, 600), 100));
        }

        [TestMethod]
        public void TheRowsAreAsEvenAsTheyCanBe()
        {
            // the dashboard's 15 tiles in a wide strip: 7 columns are nearest 2:1, but leave one tile across the last row
            var area = new Size(1940, 440);
            Assert.AreEqual(5, MultiPlotGrid.Columns(15, area, 10, 2.0));
            for (int count = 1; count <= 40; count++)
            {
                int columns = MultiPlotGrid.Columns(count, area, 10, 2.0);
                int rows = (count + columns - 1) / columns;
                Assert.AreEqual(columns, (count + rows - 1) / rows, count + " in " + columns + " columns");
            }
        }

        [TestMethod]
        public void CellsAreRowsWithGapsBetween()
        {
            var cells = MultiPlotGrid.Cells(4, new Rectangle(0, 0, 1000, 600), 2, 10);

            CollectionAssert.AreEqual(new[]
            {
                Rectangle.FromLTRB(0, 0, 495, 295), Rectangle.FromLTRB(505, 0, 1000, 295),
                Rectangle.FromLTRB(0, 305, 495, 600), Rectangle.FromLTRB(505, 305, 1000, 600)
            }, cells);
        }

        [TestMethod]
        public void TheLastRowSharesItsWidth()
        {
            var cells = MultiPlotGrid.Cells(3, new Rectangle(0, 0, 900, 600), 2);

            Assert.AreEqual(new Rectangle(0, 0, 450, 300), cells[0]);
            Assert.AreEqual(new Rectangle(450, 0, 450, 300), cells[1]);
            Assert.AreEqual(new Rectangle(0, 300, 900, 300), cells[2]);
        }

        [TestMethod]
        public void CellsTileTheAreaToThePixel()
        {
            var area = new Rectangle(10, 20, 1003, 701);
            var cells = MultiPlotGrid.Cells(7, area, 3, 7);

            // rows of 3, 3 and 1: each row from the left edge to the right, the last at the bottom
            foreach (var row in new[] {new[] {0, 1, 2}, new[] {3, 4, 5}, new[] {6}})
            {
                Assert.AreEqual(area.Left, cells[row.First()].Left);
                Assert.AreEqual(area.Right, cells[row.Last()].Right);
                for (int i = 1; i < row.Length; i++)
                    Assert.AreEqual(7, cells[row[i]].Left - cells[row[i - 1]].Right);
            }

            Assert.AreEqual(area.Top, cells[0].Top);
            Assert.AreEqual(7, cells[3].Top - cells[0].Bottom);
            Assert.AreEqual(area.Bottom, cells[6].Bottom);
        }

        [TestMethod]
        public void AStatusGraphIsRemembered()
        {
            var graph = MultiPlotGraph.Parse("status:alt");

            Assert.IsTrue(graph.IsStatus);
            Assert.AreEqual("alt", graph.Status);
            Assert.IsFalse(graph.Derivative);
            Assert.AreEqual("status:alt", graph.ToString());
        }

        [TestMethod]
        public void AFieldGraphIsRememberedWithItsDerivative()
        {
            var graph = MultiPlotGraph.Parse("mavlink:1:1:30:roll;d");

            Assert.IsFalse(graph.IsStatus);
            Assert.AreEqual(1u, graph.Sysid);
            Assert.AreEqual((byte) 1, graph.Compid);
            Assert.AreEqual(30u, graph.Msgid);
            Assert.AreEqual("roll", graph.Field);
            Assert.IsTrue(graph.Derivative);
            Assert.AreEqual("mavlink:1:1:30:roll;d", graph.ToString());
            Assert.AreEqual("mavlink:1:1:30:roll", graph.Id);
        }

        [TestMethod]
        public void WhatIsNotAGraphIsLeftOut()
        {
            Assert.IsNull(MultiPlotGraph.Parse("status:"));
            Assert.IsNull(MultiPlotGraph.Parse("mavlink:1:x:30:roll"));
            Assert.IsNull(MultiPlotGraph.Parse("mavlink:1:300:30:roll"));
            Assert.IsNull(MultiPlotGraph.Parse("mavlink:1:1:30"));
            Assert.IsNull(MultiPlotGraph.Parse("something else"));
            Assert.IsNull(MultiPlotGraph.Parse(null));
        }

        [TestMethod]
        public void TheListKeepsItsOrderAndDropsWhatCantBeRead()
        {
            var graphs = MultiPlotGraph.ParseAll("status:alt|nonsense|mavlink:1:1:30:roll;d||status:roll");

            CollectionAssert.AreEqual(new[] {"status:alt", "mavlink:1:1:30:roll;d", "status:roll"},
                graphs.Select(a => a.ToString()).ToArray());
            Assert.AreEqual("status:alt|mavlink:1:1:30:roll;d|status:roll", MultiPlotGraph.FormatAll(graphs));
        }

        [TestMethod]
        public void UnitsAreTheBracketsAtTheEnd()
        {
            Assert.AreEqual("m", StatusValues.UnitsOf("Altitude (m)"));
            Assert.AreEqual("°", StatusValues.UnitsOf("Roll (°)"));
            Assert.AreEqual("", StatusValues.UnitsOf("Mode"));
            Assert.AreEqual("", StatusValues.UnitsOf(null));
        }

        [TestMethod]
        public void NumbersAndYesNoCanBeGraphedButTextCant()
        {
            var graphable = StatusValues.Graphable();

            CollectionAssert.Contains(graphable, "alt");
            CollectionAssert.Contains(graphable, "roll");
            CollectionAssert.Contains(graphable, "armed");
            CollectionAssert.DoesNotContain(graphable, "mode");
            Assert.IsFalse(StatusValues.IsGraphable("mode"));
            Assert.IsFalse(StatusValues.IsGraphable("no such value"));
        }

        [TestMethod]
        public void NothingIsReadWithoutAVehicle()
        {
            Assert.IsNull(StatusValues.Read(null, "alt"));
        }
    }
}
