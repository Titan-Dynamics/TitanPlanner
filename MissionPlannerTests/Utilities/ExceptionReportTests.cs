using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class ExceptionReportTests
    {
        static Exception Thrown(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                return ex;
            }

            throw new AssertFailedException("nothing was thrown");
        }

        static Exception Wrapped()
        {
            return Thrown(() =>
            {
                try
                {
                    throw new InvalidOperationException("the cause");
                }
                catch (Exception ex)
                {
                    throw new ArgumentException("what was caught", ex);
                }
            });
        }

        [TestMethod]
        public void MethodsHaveTheNamesTheSourceHas()
        {
            Assert.AreEqual(("App.Page", "Load"), ExceptionReport.SourceName("App.Page", "Load"));
            Assert.AreEqual(("App.Page.Row", "Load"), ExceptionReport.SourceName("App.Page+Row", "Load"));
            Assert.AreEqual(("App.Page", "Load lambda"),
                ExceptionReport.SourceName("App.Page+<>c__DisplayClass60_1", "<Load>b__1"));
            Assert.AreEqual(("App.Page", "Load.Read"), ExceptionReport.SourceName("App.Page", "<Load>g__Read|12_0"));
            Assert.AreEqual(("App.Page", "Load"), ExceptionReport.SourceName("App.Page+<Load>d__7", "MoveNext"));
            Assert.AreEqual(("App.Page", "Load"),
                ExceptionReport.SourceName("App.Page+<>c__DisplayClass5_0+<<Load>b__0>d", "MoveNext"));
            Assert.AreEqual(("System.Collections.Generic.List`1.Enumerator", "MoveNext"),
                ExceptionReport.SourceName("System.Collections.Generic.List`1+Enumerator[[System.Int32, mscorlib]]", "MoveNext"));
        }

        [TestMethod]
        public void WhatCausedItFollowsWhatWasCaught()
        {
            var properties = ExceptionReport.Properties(Wrapped(), false);
            var list = ((List<object>) properties["$exception_list"]).Cast<Dictionary<string, object>>().ToList();

            CollectionAssert.AreEqual(new[] {"System.ArgumentException", "System.InvalidOperationException"},
                list.Select(a => (string) a["type"]).ToArray());

            var caught = (Dictionary<string, object>) list[0]["mechanism"];
            var cause = (Dictionary<string, object>) list[1]["mechanism"];
            Assert.AreEqual(false, caught["handled"]);
            Assert.AreEqual(0, cause["parent_id"]);

            // told apart by what caused it
            StringAssert.StartsWith((string) properties["$exception_fingerprint"], "System.InvalidOperationException|");
            StringAssert.Contains((string) properties["exception_stack"], "caused by System.InvalidOperationException: the cause");
        }

        [TestMethod]
        public void TheSamePlaceIsTheSameWhateverTheNumbers()
        {
            Action<int> fail = a => throw new InvalidOperationException("value " + a);
            var keys = new[] {1, 25}.Select(a => ExceptionReport.Key(Thrown(() => fail(a)))).ToList();
            Assert.AreEqual(keys[0], keys[1]);

            Assert.AreNotEqual(keys[0], ExceptionReport.Key(Thrown(() => throw new InvalidOperationException("value 1"))));
        }
    }
}
