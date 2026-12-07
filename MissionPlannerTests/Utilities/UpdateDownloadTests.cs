using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class UpdateDownloadTests
    {
        [TestMethod]
        public void TheChecksumsGiveEachFileFromTheInstallFolder()
        {
            var list = UpdateDownload.ParseChecksums(
                "0123abcd  net461/MissionPlanner.exe\r\nffee00  net461/plugins/a.dll\r\n");

            Assert.AreEqual(2, list.Count);
            Assert.AreEqual("MissionPlanner.exe", list[0].File);
            Assert.AreEqual("0123abcd", list[0].Hash);
            Assert.AreEqual("plugins/a.dll", list[1].File);
            Assert.AreEqual("ffee00", list[1].Hash);
        }

        [TestMethod]
        public void TheDirectoryGivesEachFileAndWhereItIs()
        {
            // written to a stream that can seek, and to one that can't (sizes after the data, in data descriptors)
            foreach (var seekable in new[] {true, false})
            {
                var zip = Zip(Files(), seekable);
                var entries = ReadDirectory(zip);

                using (var archive = new ZipArchive(new MemoryStream(zip)))
                {
                    CollectionAssert.AreEquivalent(archive.Entries.Select(a => a.FullName).ToList(),
                        entries.Select(a => a.Name).ToList());
                    foreach (var entry in entries)
                    {
                        var other = archive.GetEntry(entry.Name);
                        Assert.AreEqual(other.CompressedLength, entry.CompressedSize, entry.Name);
                        Assert.AreEqual(other.Length, entry.Size, entry.Name);
                    }
                }

                // in zip order, each ending where the next starts
                Assert.AreEqual(0, entries[0].Offset);
                for (int i = 0; i + 1 < entries.Count; i++)
                    Assert.AreEqual(entries[i + 1].Offset, entries[i].End);
            }
        }

        [TestMethod]
        public void TheChangedFilesComeOutOfTheirParts()
        {
            foreach (var seekable in new[] {true, false})
            {
                var files = Files();
                var zip = Zip(files, seekable);
                var entries = ReadDirectory(zip);
                // all but one in the middle, so there is a gap
                var wanted = entries.Where(a => a.Name != "plugins/a.dll").ToList();

                foreach (var gap in new[] {0L, UpdateDownload.MergeGap})
                {
                    var runs = UpdateDownload.PlanRuns(wanted, gap, UpdateDownload.MaxRun);
                    // the gap is crossed only when it may be
                    Assert.AreEqual(gap == 0 ? 2 : 1, runs.Count);

                    var got = new Dictionary<string, MemoryStream>();
                    long read = 0;
                    foreach (var run in runs)
                    {
                        // only the run's bytes, as a ranged response has them
                        var part = new MemoryStream(zip, (int) run.Start, (int) run.Length);
                        UpdateDownload.ExtractRun(part, run, entry => got[entry.Name] = new MemoryStream(),
                            read: n => read += n);
                        Assert.AreEqual(part.Length, part.Position, "the run is read to its end");
                    }

                    CollectionAssert.AreEquivalent(wanted.Select(a => a.Name).ToList(), got.Keys.ToList());
                    foreach (var entry in wanted)
                        CollectionAssert.AreEqual(files[entry.Name], got[entry.Name].ToArray(), entry.Name);
                    Assert.AreEqual(wanted.Sum(a => a.CompressedSize), read);
                }
            }
        }

        [TestMethod]
        public void NearFilesShareARequest()
        {
            var a = Entry(0, 100);
            var b = Entry(100, 250);
            var c = Entry(1250, 1300);
            var d = Entry(5000, 6000);

            var runs = UpdateDownload.PlanRuns(new[] {d, a, c, b}, 1000, 10000);
            Assert.AreEqual(2, runs.Count);
            CollectionAssert.AreEqual(new[] {a, b, c}, runs[0].Entries);
            Assert.AreEqual(0, runs[0].Start);
            Assert.AreEqual(1300, runs[0].End);
            CollectionAssert.AreEqual(new[] {d}, runs[1].Entries);
            Assert.AreEqual(1000, runs[1].Length);

            // nor longer than the longest request
            Assert.AreEqual(3, UpdateDownload.PlanRuns(new[] {a, b, c}, 1000, 200).Count);
        }

        [TestMethod]
        public void AZip64DirectoryIsFoundThroughItsRecord()
        {
            // a zip64 end record, its locator, and an end record pointing there
            var tail = new byte[56 + 20 + 22];
            Put(tail, 0, 0x06064b50, 4);
            Put(tail, 40, 1234, 8);
            Put(tail, 48, 5000000000, 8);
            Put(tail, 56, 0x07064b50, 4);
            Put(tail, 56 + 8, 7000000000, 8);
            Put(tail, 76, 0x06054b50, 4);
            Put(tail, 76 + 10, 0xFFFF, 2);
            Put(tail, 76 + 12, 0xFFFFFFFF, 4);
            Put(tail, 76 + 16, 0xFFFFFFFF, 4);

            long offset, size, zip64End;
            Assert.IsTrue(UpdateDownload.FindEndOfDirectory(tail, out offset, out size, out zip64End));
            Assert.AreEqual(7000000000, zip64End);
            Assert.IsTrue(UpdateDownload.ReadZip64End(tail, out offset, out size));
            Assert.AreEqual(5000000000, offset);
            Assert.AreEqual(1234, size);
        }

        // files as a build has them: some that pack well, some that don't, an empty one, some in folders
        private static Dictionary<string, byte[]> Files()
        {
            var noise = new byte[300 * 1024];
            new Random(1).NextBytes(noise);
            return new Dictionary<string, byte[]>
            {
                {"MissionPlanner.exe", Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("MissionPlanner ", 20000)))},
                {"plugins/a.dll", noise},
                {"version.txt", Encoding.ASCII.GetBytes("1.3.9.0\n")},
                {"empty.txt", new byte[0]},
                {"Drivers/b.dll", Encoding.ASCII.GetBytes(new string('b', 5000))}
            };
        }

        private static byte[] Zip(Dictionary<string, byte[]> files, bool seekable)
        {
            var memory = new MemoryStream();
            using (var zip = new ZipArchive(seekable ? (Stream) memory : new ForwardOnly(memory), ZipArchiveMode.Create,
                       true))
            {
                foreach (var file in files)
                {
                    var level = file.Key == "version.txt" ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                    using (var stream = zip.CreateEntry(file.Key, level).Open())
                        stream.Write(file.Value, 0, file.Value.Length);
                }
            }

            return memory.ToArray();
        }

        private static List<UpdateDownload.ZipEntryInfo> ReadDirectory(byte[] zip)
        {
            var tail = zip.Skip(Math.Max(0, zip.Length - 1000)).ToArray();
            long offset, size, zip64End;
            Assert.IsTrue(UpdateDownload.FindEndOfDirectory(tail, out offset, out size, out zip64End));
            Assert.AreEqual(-1, zip64End);
            return UpdateDownload.ReadCentralDirectory(zip.Skip((int) offset).Take((int) size).ToArray(), offset);
        }

        private static UpdateDownload.ZipEntryInfo Entry(long offset, long end)
        {
            return new UpdateDownload.ZipEntryInfo {Name = offset.ToString(), Offset = offset, End = end};
        }

        private static void Put(byte[] buffer, int at, long value, int bytes)
        {
            for (int i = 0; i < bytes; i++)
                buffer[at + i] = (byte) (value >> (8 * i));
        }

        /// <summary>Writes through to another stream without seeking, as a zip written to a network would be.</summary>
        private class ForwardOnly : Stream
        {
            private readonly Stream _inner;

            public ForwardOnly(Stream inner)
            {
                _inner = inner;
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                _inner.Write(buffer, offset, count);
            }

            public override void Flush()
            {
                _inner.Flush();
            }

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }
}
