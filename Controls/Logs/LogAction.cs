using System;

namespace MissionPlanner.Controls.Logs
{
    /// <summary>
    /// Something a Logs page offers that its owner does (a way to view a log, a log tool): the name and tooltip of its
    /// button or menu item, and what it does.
    /// </summary>
    public sealed class LogAction
    {
        public LogAction(string text, string toolTip, Action run)
        {
            Text = text;
            ToolTip = toolTip;
            Run = run;
        }

        public string Text { get; }
        public string ToolTip { get; }
        public Action Run { get; }

        /// <summary>A button in the theme's button color, as a page's main action, rather than a quieter one.</summary>
        public bool Primary { get; set; }

        /// <summary>A line before it on a menu.</summary>
        public bool SeparatorBefore { get; set; }
    }
}
