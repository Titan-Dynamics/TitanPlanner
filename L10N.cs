using log4net;
using MissionPlanner.Utilities;
using System.Globalization;
using System.Threading;

namespace MissionPlanner
{
    public class L10N
    {
        private static readonly ILog log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static CultureInfo ConfigLang;

        static L10N()
        {
            ConfigLang = GetConfigLang();
            Strings.Culture = ConfigLang;
            //In .NET 4.5,System.Globalization.CultureInfo.DefaultThreadCurrentCulture & DefaultThreadCurrentUICulture is avaiable
        }

        public static CultureInfo GetConfigLang()
        {
            if (Settings.Instance["language"] == null)
                return ConfigLang ?? CultureInfo.CurrentUICulture;
            else
                return CultureInfoEx.GetCultureInfo(Settings.Instance["language"]);
        }

        /// <summary>
        /// Has the app in the language chosen from its catalog, where there is one (<see cref="Translations"/>); false where the
        /// resources' own translations are to be used. With a catalog the resources are the English ones on every thread, as
        /// the catalog goes by the English.
        /// </summary>
        public static bool UseCatalog()
        {
#if LIB
            return false;
#else
            if (!Translations.Use(ConfigLang))
                return false;
            var english = CultureInfo.GetCultureInfo("en-US");
            Strings.Culture = english;
            CultureInfo.DefaultThreadCurrentUICulture = english;
            Thread.CurrentThread.CurrentUICulture = english;
            return true;
#endif
        }
    }
}