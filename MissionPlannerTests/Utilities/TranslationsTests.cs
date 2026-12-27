using System.Globalization;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class TranslationsTests
    {
        [TestCleanup]
        public void BackToEnglish()
        {
            Translations.Use(CultureInfo.GetCultureInfo("en-US"));
        }

        [TestMethod]
        public void TextsAreInTheLanguageWithTheirValues()
        {
            Assert.IsTrue(Translations.Use(CultureInfo.GetCultureInfo("es-MX")));
            Assert.AreEqual("Misión escrita", Translations.Of("Mission written"));
            Assert.AreEqual("Misión escrita:", Translations.Of("Mission written:"));
            Assert.AreEqual("RTL_ALT", Translations.Of("RTL_ALT"));
            Assert.AreEqual("12.3 m", Translations.Of("12.3 m"));
        }

        [TestMethod]
        public void WithoutACatalogTextsStayAsTheyAre()
        {
            Assert.IsFalse(Translations.Use(CultureInfo.GetCultureInfo("ja-JP")));
            Assert.AreEqual("Mission written", Translations.Of("Mission written"));
        }

        [TestMethod]
        public void ACatalogIsRead()
        {
            var texts = Translations.Read(new StringReader("#: A.cs\nmsgid \"One \\\"two\\\"\"\nmsgstr \"\"\n\"Uno\\n\"\n\"dos\"\n\nmsgid \"Not yet\"\nmsgstr \"\"\n"));
            Assert.AreEqual(1, texts.Count);
            Assert.AreEqual("Uno\ndos", texts["One \"two\""]);
        }
    }
}
