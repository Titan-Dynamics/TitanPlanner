using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class MotorFrameTests
    {
        static string Repo()
        {
            for (var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "MotorFrames")) &&
                    File.Exists(Path.Combine(dir.FullName, "MissionPlanner.csproj")))
                    return dir.FullName;
            }

            Assert.Inconclusive("repository not found");
            return null;
        }

        static MotorFrame Shipped(int frameClass, int frameType)
        {
            string fileName;
            Assert.IsTrue(MotorFrameImages.TryGetFileName(frameClass, frameType, out fileName));
            return MotorFrame.Parse(File.ReadAllText(Path.Combine(Repo(), "MotorFrames", fileName)));
        }

        static string Places(MotorFrame frame)
        {
            return string.Join("; ", frame.Motors.Select(m => m.Letter + m.Number + " " + m.Place));
        }

        [TestMethod]
        public void EveryDiagramIsRead()
        {
            foreach (var frame in MotorFrameImages.Frames)
            {
                var read = Shipped(frame.frameClass, frame.frameType);
                Assert.IsNotNull(read, frame.ToString());
                Assert.IsTrue(read.Arms.Count >= 2, frame.ToString());
                // each motor is told apart by its place alone
                Assert.AreEqual(read.Motors.Count, read.Motors.Select(m => m.Place).Distinct().Count(), frame + ": " + Places(read));
            }
        }

        // the list the page has the motors from, and the diagram it shows beside them
        [TestMethod]
        public void DiagramsAgreeWithTheMotorList()
        {
            foreach (var layout in JObject.Parse(File.ReadAllText(Path.Combine(Repo(), "APMotorLayout.json")))["layouts"])
            {
                var name = layout["Class"] + " " + layout["Type"];
                var frame = Shipped((int)layout["Class"], (int)layout["Type"]);
                Assert.AreEqual(layout["motors"].Count(), frame.Motors.Count, name);
                foreach (var motor in layout["motors"])
                {
                    var read = frame.Find(((char)('A' + (int)motor["TestOrder"] - 1)).ToString());
                    Assert.AreEqual(motor["Number"].ToString(), read.Number, name);
                    var rotation = (string)motor["Rotation"];
                    Assert.AreEqual(rotation == "CW" ? Turning.Clockwise : rotation == "CCW" ? Turning.Counterclockwise : Turning.Either,
                        read.Turns, name + " motor " + read.Number);
                }
            }
        }

        [TestMethod]
        public void PlacesAreInWords()
        {
            Assert.AreEqual("A1 Front right; B4 Rear right; C2 Rear left; D3 Front left", Places(Shipped(1, 1)));
            Assert.AreEqual("A3 Front; B1 Right; C4 Rear; D2 Left", Places(Shipped(1, 0)));
            // two in each quarter
            StringAssert.StartsWith(Places(Shipped(3, 1)), "A1 Front right; B3 Right front; C8 Right rear; D4 Rear right");
            // over one another
            StringAssert.StartsWith(Places(Shipped(4, 1)), "A1 Front right, top; B6 Front right, bottom");
        }

        [TestMethod]
        public void ATricopterHasItsTailServo()
        {
            // a type that isn't a tricopter's own (X, as a new one has) is flown as the plain one
            var frame = Shipped(7, 1);
            Assert.AreEqual("A1 Front right; B4 Rear; C7 Tail servo; D2 Front left", Places(frame));
            Assert.IsTrue(frame.Find("C").Servo);
            Assert.IsFalse(frame.Stacked);
        }

        [TestMethod]
        public void SomethingElseIsNoFrame()
        {
            Assert.IsNull(MotorFrame.Parse(null));
            Assert.IsNull(MotorFrame.Parse("<html>not found"));
            Assert.IsNull(MotorFrame.Parse("<svg xmlns=\"http://www.w3.org/2000/svg\"><g id=\"layer-motors\" /></svg>"));
            // motors without their numbers
            Assert.IsNull(MotorFrame.Parse("<svg><g id=\"layer-motors\"><use x=\"1\" y=\"2\" href=\"#CW\" /></g></svg>"));
        }

        static readonly DateTime Start = new DateTime(2026, 1, 1);

        static string Spinning(MotorTestRun run, double after)
        {
            return string.Join(",", run.Spinning(Start.AddSeconds(after)).OrderBy(m => m));
        }

        [TestMethod]
        public void AMotorSpinsForItsTime()
        {
            var run = new MotorTestRun();
            Assert.IsFalse(run.IsRunning(Start));
            run.Start(3, 2, Start);
            Assert.AreEqual("3", Spinning(run, 1.9));
            Assert.AreEqual("", Spinning(run, 2));
            Assert.IsFalse(run.IsRunning(Start.AddSeconds(2)));
        }

        // the autopilot leaves the motors of a test on as another is started, until that one's time is up
        [TestMethod]
        public void OneStartedWhileOthersSpinTakesThemWithIt()
        {
            var run = new MotorTestRun();
            run.Start(1, 2, Start);
            run.Start(2, 2, Start.AddSeconds(1));
            Assert.AreEqual("1,2", Spinning(run, 2.9));
            Assert.AreEqual("", Spinning(run, 3));
            run.Start(4, 2, Start.AddSeconds(5));
            Assert.AreEqual("4", Spinning(run, 6));
            run.Stop();
            Assert.IsFalse(run.IsRunning(Start.AddSeconds(6)));
        }

        [TestMethod]
        public void InOrderEachSpinsInTurnWithAPauseBetween()
        {
            var run = new MotorTestRun();
            run.StartInOrder(4, 2, Start);
            Assert.AreEqual("1", Spinning(run, 1));
            Assert.AreEqual("", Spinning(run, 2.5));
            Assert.IsTrue(run.IsInOrder(Start.AddSeconds(2.5)));
            Assert.AreEqual("2", Spinning(run, 3.5));
            Assert.AreEqual("4", Spinning(run, 10.9));
            Assert.IsFalse(run.IsRunning(Start.AddSeconds(11)));
            // one started in the meantime goes on with the one that spins
            run.Start(3, 2, Start.AddSeconds(3.5));
            Assert.AreEqual("2,3", Spinning(run, 5));
            Assert.IsFalse(run.IsInOrder(Start.AddSeconds(5)));
        }
    }
}
