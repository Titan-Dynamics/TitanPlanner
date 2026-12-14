using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class FileSetDownloadTests
    {
        private static readonly DateTime Written = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

        [TestMethod]
        public void ACopyAsLongAndNewerThanTheServersIsKept()
        {
            Assert.IsTrue(FileSetDownload.IsCurrent(true, 1000, Written, 1000, Written.AddDays(-1)));
            // no date from the server: the length decides
            Assert.IsTrue(FileSetDownload.IsCurrent(true, 1000, Written, 1000, null));
        }

        [TestMethod]
        public void ACopyThatDiffersIsFetchedAgain()
        {
            // none on disk
            Assert.IsFalse(FileSetDownload.IsCurrent(false, 0, DateTime.MinValue, 1000, Written.AddDays(-1)));
            // the server's changed since
            Assert.IsFalse(FileSetDownload.IsCurrent(true, 1000, Written, 1000, Written.AddHours(1)));
            // another length, or none given
            Assert.IsFalse(FileSetDownload.IsCurrent(true, 999, Written, 1000, Written.AddDays(-1)));
            Assert.IsFalse(FileSetDownload.IsCurrent(true, 1000, Written, null, Written.AddDays(-1)));
        }

        [TestMethod]
        public void PercentOfTheBytes()
        {
            Assert.AreEqual(0, FileSetDownload.PercentOf(0, 2000));
            Assert.AreEqual(50, FileSetDownload.PercentOf(1000, 2000));
            Assert.AreEqual(100, FileSetDownload.PercentOf(2500, 2000));
            // nothing to fetch is all of it
            Assert.AreEqual(100, FileSetDownload.PercentOf(0, 0));
        }

        [TestMethod]
        public void SizesInKilobytesThenMegabytes()
        {
            Assert.AreEqual("0 KB", FileSetDownload.FormatSize(0));
            Assert.AreEqual("2 KB", FileSetDownload.FormatSize(2048));
            Assert.AreEqual("1024 KB", FileSetDownload.FormatSize(1024 * 1024 - 1));
            Assert.AreEqual("1.0 MB", FileSetDownload.FormatSize(1024 * 1024));
            Assert.AreEqual("8.5 MB", FileSetDownload.FormatSize((long)(8.5 * 1024 * 1024)));
        }

        [TestMethod]
        public void ProgressWritesTheTotalsUnitOnce()
        {
            Assert.AreEqual("4.5/30.4 MB",
                FileSetDownload.FormatProgress((long)(4.5 * 1024 * 1024), (long)(30.4 * 1024 * 1024)));
            Assert.AreEqual("200/512 KB", FileSetDownload.FormatProgress(200 * 1024, 512 * 1024));
            // what's done in the total's unit, even under a megabyte
            Assert.AreEqual("0.3/2.0 MB", FileSetDownload.FormatProgress(300 * 1024, 2 * 1024 * 1024));
            // no total yet: only what's done
            Assert.AreEqual("8.5 MB", FileSetDownload.FormatProgress((long)(8.5 * 1024 * 1024), 0));
        }
    }
}
