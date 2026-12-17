using log4net;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The parameters of a page about one thing, such as a sensor. While that is off (its type is None, its enable is 0) the
    /// vehicle doesn't list the rest of them: once it is on they are asked for by their names, in the background, and each shows
    /// as it comes. And once one is changed that the vehicle only takes as it starts, the card to reboot it shows.
    /// </summary>
    internal sealed class PageParams
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private sealed class Setting
        {
            public string Name;
            public Cell Cell;
            // whether the vehicle lists it; null for always
            public Func<bool> On;
            // whether others are listed by what it is
            public bool Turns;
            public bool IsRead, Asked;
        }

        private readonly Control _page;
        private readonly Action _show;
        private readonly List<Setting> _settings = new List<Setting>();
        private bool _open;

        /// <param name="page">The page they are on.</param>
        /// <param name="show">Shows what goes with what is on: as the page opens, as that changes and as others come.</param>
        /// <param name="reboot">Why the vehicle has to be rebooted to use what was changed.</param>
        public PageParams(Control page, Action show, string reboot = "The flight controller only takes them as it starts.")
        {
            _page = page;
            _show = show;
            Reboot = RebootCard(reboot);
            page.Disposed += (s, e) => Close();
        }

        /// <summary>A card to reboot the vehicle with, hidden until the page has changed something that needs it.</summary>
        /// <param name="why">Why it does.</param>
        public static ActionCard RebootCard(string why)
        {
            ActionCard card = null;
            card = new ActionCard("Reboot to use the changes", why, 0, ActionCard.Button<MyButton>("Reboot", () =>
            {
                if (MainV2.comPort.MAV.cs.armed)
                {
                    CustomMessageBox.Show("Disarm the vehicle to reboot it.", "Reboot");
                    return;
                }

                try
                {
                    card.Visible = !MainV2.comPort.doReboot(false, true);
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            })) {Tint = () => Look.Accent, Visible = false};
            return card;
        }

        /// <summary>The page's card to reboot the vehicle, for it to put where it goes.</summary>
        public ActionCard Reboot { get; }

        /// <summary>Whether the vehicle is being asked for some.</summary>
        public bool Reading { get; private set; }

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        /// <summary>The whole number of the first of these parameters the vehicle has, or 0.</summary>
        public static int Whole(params string[] names)
        {
            var name = names.FirstOrDefault(Param.ContainsKey);
            return name == null ? 0 : (int) Math.Round(Param[name].Value);
        }

        /// <summary>A cell for each name a setting has had in ArduPilot: the one the vehicle has shows.</summary>
        /// <param name="on">Whether what it is of is on, without which the vehicle doesn't list it; null for one it always does.</param>
        public Cell[] Cells(Func<bool> on, params string[] names)
        {
            return names.Select(a => Add(a, Cell.Param(a), on)).ToArray();
        }

        /// <summary>Takes a cell made for a parameter, which its <see cref="Cell.Read"/> reads.</summary>
        /// <param name="turns">Whether it is what turns others on and off: the type, or an enable.</param>
        public Cell Add(string name, Cell cell, Func<bool> on = null, bool turns = false)
        {
            _settings.Add(new Setting {Name = name, Cell = cell, On = on, Turns = turns});
            if (cell.VisibleWhen == null)
                cell.VisibleWhen = () => Param.ContainsKey(name);
            return cell;
        }

        /// <summary>Plain words for a choice's options, by their values from 0 up, where those its description has aren't.</summary>
        public static Cell[] Worded(Cell[] cells, params string[] words)
        {
            foreach (var choice in cells.OfType<ChoiceCell>())
                choice.TextOf = a => a is KeyValuePair<int, string> option && option.Key >= 0 && option.Key < words.Length ? words[option.Key] : null;
            return cells;
        }

        /// <summary>The units of a number, where its description has none or others.</summary>
        public static Cell[] In(string units, Cell[] cells)
        {
            foreach (var number in cells.OfType<NumberCell>())
                number.Units = units;
            return cells;
        }

        /// <summary>Whether there is a cell for a parameter.</summary>
        public bool Has(string name)
        {
            return _settings.Any(a => a.Name == name);
        }

        /// <summary>For the page's Activate: reads them all, as they can have changed elsewhere.</summary>
        public void Open()
        {
            Close();
            _open = true;
            MAVLinkInterface.ParamWritten += Written;
            foreach (var setting in _settings)
                setting.IsRead = setting.Asked = false;
            Refresh();
        }

        /// <summary>For the page's Deactivate.</summary>
        public void Close()
        {
            if (!_open)
                return;
            _open = false;
            MAVLinkInterface.ParamWritten -= Written;
            ParamWriteQueue.Flush();
        }

        // from the thread that wrote it
        private void Written(string name)
        {
            LogStyle.Post(_page, () =>
            {
                var setting = _settings.FirstOrDefault(a => a.Name == name);
                if (!_open || setting == null)
                    return;
                if (ParameterMetaDataRepository.GetParameterRebootRequired(name, MainV2.comPort.MAV.cs.firmware.ToString()))
                    Reboot.Visible = true;
                if (!setting.Turns)
                    return;
                setting.IsRead = false;
                Refresh();
            });
        }

        /// <summary>Has what is on now come: for something the page has written itself.</summary>
        public void Refresh()
        {
            ShowCome();
            Ask();
        }

        // those the vehicle lists by now
        private void ShowCome()
        {
            foreach (var setting in _settings.Where(a => !a.IsRead && Param.ContainsKey(a.Name)))
            {
                setting.IsRead = true;
                setting.Cell.Read?.Invoke();
            }

            _show();
            foreach (var surface in _settings.Select(a => a.Cell.Surface).Where(a => a != null).Distinct())
                surface.LayOut();
        }

        /// <summary>Asks for what is on and has none of its settings listed, as it was off when the list was read.</summary>
        private async void Ask()
        {
            // it looks again once it has them
            if (Reading)
                return;

            Reading = true;
            try
            {
                while (_open)
                {
                    var groups = _settings.Where(a => a.On != null).GroupBy(a => a.On).ToList();
                    foreach (var setting in groups.Where(a => !a.Key()).SelectMany(a => a))
                        setting.Asked = false;
                    var hidden = groups.Where(a => a.Key() && !a.Any(b => b.Asked || Param.ContainsKey(b.Name))).SelectMany(a => a).ToList();
                    if (hidden.Count == 0)
                        break;

                    foreach (var setting in hidden)
                        setting.Asked = true;
                    ShowCome();

                    var port = MainV2.comPort;
                    var (sysid, compid) = (port.sysidcurrent, (byte) port.compidcurrent);
                    var names = hidden.Select(a => a.Name).ToList();
                    var reading = Task.Run(() => ParamWriteByName.ReadBatch(port, sysid, compid, names, () => !_open));
                    // they show as they come: one this firmware doesn't have can take seconds to give up on
                    while (await Task.WhenAny(reading, Task.Delay(200)) != reading && _open)
                    {
                        if (hidden.Any(a => !a.IsRead && Param.ContainsKey(a.Name)))
                            ShowCome();
                    }

                    await reading;
                    if (_open)
                        ShowCome();
                }
            }
            catch (Exception ex)
            {
                // the link closed
                log.Error(ex);
            }

            Reading = false;
            if (_open)
                ShowCome();
        }
    }
}
