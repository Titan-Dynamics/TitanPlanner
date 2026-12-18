using System;
using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class SeriesAnalysisTests
    {
        private const double Tolerance = 1e-9;

        private static double[] Average(double[] y, int window)
        {
            var result = new double[y.Length];
            SeriesAnalysis.MovingAverage(y, y.Length, window, result);
            return result;
        }

        [TestMethod]
        public void AMovingAverageIsCenteredAndNarrowsAtTheEnds()
        {
            var result = Average(new double[] {1, 2, 3, 4, 5}, 3);

            CollectionAssert.AreEqual(new[] {1.5, 2, 3, 4, 4.5}, result);
        }

        [TestMethod]
        public void AWindowOfOneLeavesTheReadings()
        {
            var y = new double[] {3, -1, 7};

            CollectionAssert.AreEqual(y, Average(y, 1));
        }

        [TestMethod]
        public void AMovingAverageSkipsGapsAndKeepsThem()
        {
            var result = Average(new[] {1, double.NaN, 3}, 3);

            Assert.AreEqual(1, result[0], Tolerance);
            Assert.IsTrue(double.IsNaN(result[1]));
            Assert.AreEqual(3, result[2], Tolerance);
        }

        [TestMethod]
        public void AMovingAverageOnlyUsesTheCount()
        {
            var y = new double[] {2, 4, 1000};
            var result = new double[3];
            SeriesAnalysis.MovingAverage(y, 2, 5, result);

            Assert.AreEqual(3, result[0], Tolerance);
            Assert.AreEqual(3, result[1], Tolerance);
            Assert.AreEqual(0, result[2]);
        }

        [TestMethod]
        public void TheDerivativeIsTheChangePerSecond()
        {
            var t = new double[] {0, 0.5, 1.5};
            var y = new double[] {10, 11, 9};
            var result = new double[3];
            SeriesAnalysis.Derivative(t, y, 3, result);

            Assert.IsTrue(double.IsNaN(result[0]));
            Assert.AreEqual(2, result[1], Tolerance);
            Assert.AreEqual(-2, result[2], Tolerance);
        }

        [TestMethod]
        public void TheDerivativeSkipsReadingsAtTheSameTime()
        {
            var t = new double[] {0, 0, 1};
            var y = new double[] {0, 5, 3};
            var result = new double[3];
            SeriesAnalysis.Derivative(t, y, 3, result);

            Assert.IsTrue(double.IsNaN(result[1]));
            // from the first reading, the one kept at that time
            Assert.AreEqual(3, result[2], Tolerance);
        }

        [TestMethod]
        public void TheDerivativeStepsOverGaps()
        {
            var t = new double[] {0, 1, 2};
            var y = new[] {0, double.NaN, 4};
            var result = new double[3];
            SeriesAnalysis.Derivative(t, y, 3, result);

            Assert.IsTrue(double.IsNaN(result[1]));
            Assert.AreEqual(2, result[2], Tolerance);
        }

        [TestMethod]
        public void TheBestFitOfALineIsThatLine()
        {
            var t = new double[] {0, 1, 2, 3};
            var y = new double[] {1, 3, 5, 7};

            Assert.IsTrue(SeriesAnalysis.LinearFit(t, y, 4, out var slope, out var intercept));
            Assert.AreEqual(2, slope, Tolerance);
            Assert.AreEqual(1, intercept, Tolerance);
        }

        [TestMethod]
        public void TheBestFitGoesThroughTheMiddleOfNoise()
        {
            var t = new double[] {0, 1, 2, 3};
            var y = new double[] {1, -1, 1, -1};

            Assert.IsTrue(SeriesAnalysis.LinearFit(t, y, 4, out var slope, out var intercept));
            Assert.AreEqual(-0.4, slope, Tolerance);
            Assert.AreEqual(0.6, intercept, Tolerance);
        }

        [TestMethod]
        public void TheBestFitHoldsForLargeTimes()
        {
            var t = new double[] {1e9, 1e9 + 1, 1e9 + 2};
            var y = new double[] {5, 5.5, 6};

            Assert.IsTrue(SeriesAnalysis.LinearFit(t, y, 3, out var slope, out _));
            Assert.AreEqual(0.5, slope, 1e-6);
        }

        [TestMethod]
        public void NoBestFitWithoutTwoTimes()
        {
            Assert.IsFalse(SeriesAnalysis.LinearFit(new double[] {1}, new double[] {2}, 1, out _, out _));
            Assert.IsFalse(SeriesAnalysis.LinearFit(new double[] {1, 1}, new double[] {2, 3}, 2, out _, out _));
            Assert.IsFalse(SeriesAnalysis.LinearFit(new double[] {1, 2}, new[] {2, double.NaN}, 2, out _, out _));
        }

        [TestMethod]
        public void ASummaryHasTheLastLowestHighestMeanAndDeviation()
        {
            var summary = SeriesAnalysis.Summarize(new[] {2, 4, double.NaN, 4, 4, 5, 5, 7, 9}, 9);

            Assert.AreEqual(8, summary.Count);
            Assert.AreEqual(9, summary.Last);
            Assert.AreEqual(2, summary.Min);
            Assert.AreEqual(9, summary.Max);
            Assert.AreEqual(5, summary.Mean, Tolerance);
            Assert.AreEqual(Math.Sqrt(32.0 / 7), summary.StdDev, Tolerance);
        }

        [TestMethod]
        public void TheAxisIsHeldWhileTheReadingsStayInIt()
        {
            Assert.AreEqual((10.0, 20.0), SeriesAnalysis.HoldRange(10, 20, 11, 19));
            Assert.AreEqual((10.0, 20.0), SeriesAnalysis.HoldRange(10, 20, 10, 15));
        }

        [TestMethod]
        public void TheAxisWidensForReadingsBeyondIt()
        {
            Assert.AreEqual((10.0, 22.0), SeriesAnalysis.HoldRange(10, 20, 12, 22));
        }

        [TestMethod]
        public void TheAxisTakesTheReadingsWhenTheyMoveFarAway()
        {
            // held and new together would be over twice the new range
            Assert.AreEqual((100.0, 110.0), SeriesAnalysis.HoldRange(10, 20, 100, 110));
        }

        [TestMethod]
        public void TheAxisNarrowsWhenTheReadingsUseUnderHalfOfIt()
        {
            Assert.AreEqual((14.0, 16.0), SeriesAnalysis.HoldRange(10, 20, 14, 16));
        }

        [TestMethod]
        public void NothingHeldTakesTheReadings()
        {
            Assert.AreEqual((1.0, 2.0), SeriesAnalysis.HoldRange(0, 0, 1, 2));
            Assert.AreEqual((1.0, 2.0), SeriesAnalysis.HoldRange(double.NaN, 5, 1, 2));
        }

        [TestMethod]
        public void ReadingsThatDifferByARoundingErrorAreBetweenTwoSteps()
        {
            var range = SeriesAnalysis.OnLeastSteps(12.6, 12.600000000000001);

            Assert.AreEqual(12.599, range.Min, Tolerance);
            Assert.AreEqual(12.601, range.Max, Tolerance);
        }

        [TestMethod]
        public void AnAxisGoesOutToTheStepsEitherSide()
        {
            var range = SeriesAnalysis.OnLeastSteps(0.0024, 0.0031);

            Assert.AreEqual(0.002, range.Min, Tolerance);
            Assert.AreEqual(0.004, range.Max, Tolerance);
        }

        [TestMethod]
        public void AnAxisOnTheStepsStaysOnThem()
        {
            // 12.6 is a hair under 12600 thousandths
            var range = SeriesAnalysis.OnLeastSteps(12.599, 12.6);

            Assert.AreEqual(12.599, range.Min, Tolerance);
            Assert.AreEqual(12.6, range.Max, Tolerance);
        }

        [TestMethod]
        public void NumbersHaveNoMoreThanThreeDecimals()
        {
            var culture = CultureInfo.InvariantCulture;

            Assert.AreEqual("0.003", SeriesAnalysis.Number(0.0028031, culture));
            Assert.AreEqual("12.6", SeriesAnalysis.Number(12.600000000000001, culture));
            Assert.AreEqual("123456.789", SeriesAnalysis.Number(123456.78949, culture));
            Assert.AreEqual("-1.5", SeriesAnalysis.Number(-1.5, culture));
            Assert.AreEqual("0", SeriesAnalysis.Number(-0.0001, culture));
            Assert.AreEqual("NaN", SeriesAnalysis.Number(double.NaN, culture));
        }

        [TestMethod]
        public void ASummaryOfNothingHasNoValues()
        {
            var summary = SeriesAnalysis.Summarize(new[] {double.NaN}, 1);

            Assert.AreEqual(0, summary.Count);
            Assert.IsTrue(double.IsNaN(summary.Mean));
            Assert.AreEqual(0, summary.StdDev);
        }
    }
}
