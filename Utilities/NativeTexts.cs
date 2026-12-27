using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// The texts Windows draws, or sizes a control by, in the language in use: labels, tick boxes as wide as their text, the
    /// titles of windows, the items of the main bar and of menus, and tooltips. What the app draws itself is translated as it is drawn (<see cref="TextRenderer"/>), its control keeping the English. The theme pass goes over the
    /// controls (<see cref="ThemeManager.ApplyThemeTo(Control)"/>); a text given to one later is put in the language too.
    /// </summary>
    internal static class NativeTexts
    {
        // what was put in each control's place of its text
        private sealed class Said
        {
            public string Text;
        }

        private static readonly ConditionalWeakTable<object, Said> Followed = new ConditionalWeakTable<object, Said>();
        private static readonly ConcurrentDictionary<Type, List<FieldInfo>> TipFields = new ConcurrentDictionary<Type, List<FieldInfo>>();

        public static void Apply(Control control)
        {
            if (!Translations.On)
                return;
            if (IsNative(control) && !Followed.TryGetValue(control, out _))
            {
                var said = new Said();
                Followed.Add(control, said);
                control.TextChanged += (s, e) => Say(said, control.Text, a => control.Text = a);
                Say(said, control.Text, a => control.Text = a);
            }

            if (control is ToolStrip bar)
                Apply(bar);

            foreach (var field in TipFields.GetOrAdd(control.GetType(), FindTips))
            {
                if (field.GetValue(control) is ToolTip tip)
                    SayTips(tip, control);
            }

            foreach (Control child in control.Controls)
                Apply(child);
        }

        /// <summary>The items of a bar or a menu, which are as wide as their texts need.</summary>
        public static void Apply(ToolStrip bar)
        {
            if (!Translations.On)
                return;
            foreach (ToolStripItem item in bar.Items)
            {
                // but for the controls on it, such as a box that is typed in
                if (item is ToolStripControlHost || Followed.TryGetValue(item, out _))
                    continue;
                var said = new Said();
                Followed.Add(item, said);
                item.TextChanged += (s, e) => SayItem(said, item);
                SayItem(said, item);
            }
        }

        private static void SayItem(Said said, ToolStripItem item)
        {
            Say(said, item.Text, a => item.Text = a);
            if (!item.AutoSize && !string.IsNullOrEmpty(item.Text))
                item.Width = Math.Max(item.Width, System.Windows.Forms.TextRenderer.MeasureText(item.Text, item.Font).Width + 4);
        }

        private static bool IsNative(Control control)
        {
            return control is Form || control.GetType() == typeof(Label) || control.GetType() == typeof(LinkLabel) ||
                   control is CheckBox tick && tick.AutoSize || control is RadioButton choice && choice.AutoSize;
        }

        private static void Say(Said said, string text, Action<string> set)
        {
            // as it was put there
            if (text == said.Text)
                return;
            said.Text = Translations.Of(text);
            if (said.Text != text)
                set(said.Text);
        }

        private static void SayTips(ToolTip tip, Control control)
        {
            foreach (Control child in control.Controls)
            {
                var text = tip.GetToolTip(child);
                if (!string.IsNullOrEmpty(text))
                {
                    var said = Translations.Of(text);
                    if (said != text)
                        tip.SetToolTip(child, said);
                }

                SayTips(tip, child);
            }
        }

        private static List<FieldInfo> FindTips(Type type)
        {
            var fields = new List<FieldInfo>();
            for (; type != null && type.Assembly != typeof(Control).Assembly; type = type.BaseType)
            {
                fields.AddRange(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .Where(a => typeof(ToolTip).IsAssignableFrom(a.FieldType)));
            }

            return fields;
        }
    }
}
