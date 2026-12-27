using System;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner
{
    /// <summary>
    /// Windows Forms' text drawing, with each text in the language in use (<see cref="Translations"/>). The app's code is in
    /// MissionPlanner namespaces, so TextRenderer there is this one: what draws or measures a text has it translated, and
    /// everything else, such as code that compares one, goes on with the English. Its methods are Windows Forms' own, so
    /// plugins compile against either.
    /// </summary>
    public static class TextRenderer
    {
        [ThreadStatic] private static int _asIs;

        /// <summary>
        /// Until it is disposed, texts are drawn and measured as they are: what the user typed, or the vehicle's flight modes.
        /// </summary>
        /// <param name="on">False for the texts to go on being translated, where only some are left as they are.</param>
        public static IDisposable AsIs(bool on = true)
        {
            return new AsIsScope(on);
        }

        private sealed class AsIsScope : IDisposable
        {
            private bool _on;

            public AsIsScope(bool on)
            {
                _on = on;
                if (on)
                    _asIs++;
            }

            public void Dispose()
            {
                if (_on)
                    _asIs--;
                _on = false;
            }
        }

        private static string Say(string text)
        {
            return _asIs > 0 ? text : Translations.Of(text);
        }

        public static void DrawText(IDeviceContext dc, string text, Font font, Rectangle bounds, Color color)
        {
            System.Windows.Forms.TextRenderer.DrawText(dc, Say(text), font, bounds, color);
        }

        public static void DrawText(IDeviceContext dc, string text, Font font, Rectangle bounds, Color color, Color back)
        {
            System.Windows.Forms.TextRenderer.DrawText(dc, Say(text), font, bounds, color, back);
        }

        public static void DrawText(IDeviceContext dc, string text, Font font, Rectangle bounds, Color color, TextFormatFlags flags)
        {
            System.Windows.Forms.TextRenderer.DrawText(dc, Say(text), font, bounds, color, flags);
        }

        public static void DrawText(IDeviceContext dc, string text, Font font, Rectangle bounds, Color color, Color back, TextFormatFlags flags)
        {
            System.Windows.Forms.TextRenderer.DrawText(dc, Say(text), font, bounds, color, back, flags);
        }

        public static void DrawText(IDeviceContext dc, string text, Font font, Point at, Color color)
        {
            System.Windows.Forms.TextRenderer.DrawText(dc, Say(text), font, at, color);
        }

        public static void DrawText(IDeviceContext dc, string text, Font font, Point at, Color color, Color back)
        {
            System.Windows.Forms.TextRenderer.DrawText(dc, Say(text), font, at, color, back);
        }

        public static void DrawText(IDeviceContext dc, string text, Font font, Point at, Color color, TextFormatFlags flags)
        {
            System.Windows.Forms.TextRenderer.DrawText(dc, Say(text), font, at, color, flags);
        }

        public static void DrawText(IDeviceContext dc, string text, Font font, Point at, Color color, Color back, TextFormatFlags flags)
        {
            System.Windows.Forms.TextRenderer.DrawText(dc, Say(text), font, at, color, back, flags);
        }

        public static Size MeasureText(string text, Font font)
        {
            return System.Windows.Forms.TextRenderer.MeasureText(Say(text), font);
        }

        public static Size MeasureText(string text, Font font, Size room)
        {
            return System.Windows.Forms.TextRenderer.MeasureText(Say(text), font, room);
        }

        public static Size MeasureText(string text, Font font, Size room, TextFormatFlags flags)
        {
            return System.Windows.Forms.TextRenderer.MeasureText(Say(text), font, room, flags);
        }

        public static Size MeasureText(IDeviceContext dc, string text, Font font)
        {
            return System.Windows.Forms.TextRenderer.MeasureText(dc, Say(text), font);
        }

        public static Size MeasureText(IDeviceContext dc, string text, Font font, Size room)
        {
            return System.Windows.Forms.TextRenderer.MeasureText(dc, Say(text), font, room);
        }

        public static Size MeasureText(IDeviceContext dc, string text, Font font, Size room, TextFormatFlags flags)
        {
            return System.Windows.Forms.TextRenderer.MeasureText(dc, Say(text), font, room, flags);
        }
    }
}
