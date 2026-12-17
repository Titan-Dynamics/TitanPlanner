using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Xml;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigSimplePids : MyUserControl, IActivate
    {
        internal static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private List<configitem> piditems = new List<configitem>();

        public ConfigSimplePids()
        {
            InitializeComponent();
            BuildPage();
        }

        public void Activate()
        {
            piditems.Clear();

            LoadXML(Settings.GetRunningDirectory() + "acsimplepids.xml");

            ShowItems();
        }

        private void ConfigSimplePids_Load(object sender, EventArgs e)
        {
        }

        /// <summary>
        ///     The template xml for the screen
        /// </summary>
        /// <param name="FileName"></param>
        public void LoadXML(string FileName)
        {
            using (var reader = XmlReader.Create(FileName))
            {
                reader.Read();
                reader.ReadStartElement("simple");

                while (!reader.EOF)
                {
                    reader.ReadToFollowing("ac");

                    if (reader.Name == "")
                        break;

                    var acinner = reader.ReadSubtree();

                    while (acinner.ReadToFollowing("param"))
                    {
                        var inner = acinner.ReadSubtree();

                        var item = new configitem();

                        while (inner.Read())
                        {
                            inner.MoveToElement();
                            if (inner.IsStartElement())
                            {
                                switch (inner.Name.ToLower())
                                {
                                    case "title":
                                        item.title = inner.ReadString();
                                        break;
                                    case "desc":
                                        item.desc = inner.ReadString();
                                        break;
                                    case "name":
                                        item.paramname = inner.ReadString();
                                        break;
                                    case "value":
                                        item.paramvalue = float.Parse(inner.ReadString(), NumberFormatInfo.InvariantInfo);
                                        break;
                                    case "min":
                                        item.min = float.Parse(inner.ReadString(), NumberFormatInfo.InvariantInfo);
                                        break;
                                    case "max":
                                        item.max = float.Parse(inner.ReadString(), NumberFormatInfo.InvariantInfo);
                                        break;
                                    case "relation":
                                        var relation = reader.ReadSubtree();
                                        var relitem = new relationitem();
                                        while (relation.Read())
                                        {
                                            relation.MoveToElement();
                                            if (relation.Name == "param")
                                            {
                                                relitem.paramaname = inner.ReadString();
                                            }
                                            else if (relation.Name == "multiplier")
                                            {
                                                relitem.multiplier = float.Parse(inner.ReadString(),
                                                    NumberFormatInfo.InvariantInfo);
                                            }
                                        }

                                        item.relations.Add(relitem);
                                        break;
                                }
                            }
                        }
                        // process item to screen
                        ProcessItem(item);
                    }
                }
            }
        }

        private void ProcessItem(configitem item)
        {
            try
            {
                if (!MainV2.comPort.MAV.param.ContainsKey(item.paramname))
                    return;

                item.paramvalue = (float)MainV2.comPort.MAV.param[item.paramname];
                item.least = Math.Min(item.min, item.paramvalue);
                item.most = Math.Max(item.max, item.paramvalue);

                var range = ParameterMetaDataRepository.GetParameterMetaData(item.paramname,
                    ParameterMetaDataConstants.Range, MainV2.comPort.MAV.cs.firmware.ToString());
                var increment = ParameterMetaDataRepository.GetParameterMetaData(item.paramname,
                    ParameterMetaDataConstants.Increment, MainV2.comPort.MAV.cs.firmware.ToString());

                var rangeopt = range.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                if (rangeopt.Length > 1)
                {
                    item.least = float.Parse(rangeopt[0], CultureInfo.InvariantCulture);
                    item.most = float.Parse(rangeopt[1], CultureInfo.InvariantCulture);
                }

                if (decimal.TryParse(increment, NumberStyles.Float, CultureInfo.InvariantCulture, out var step) && step > 0)
                    item.increment = step;

                piditems.Add(item);
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show("Failed to process " + item.paramname + "\n" + ex);
            }
        }

        // writes it, and those that go by it, once it has rested a moment: a slider gives many on its way
        private void Write(configitem item, float value)
        {
            item.paramvalue = value;

            var all = new[] {(name: item.paramname, value)}
                .Concat(item.relations.Select(a => (name: a.paramaname, value: value * a.multiplier)))
                .Where(a => MainV2.comPort.MAV.param.ContainsKey(a.name)).ToList();
            foreach (var (name, to) in all)
            {
                ParamWriteQueue.Write(name, to, ok =>
                {
                    if (IsDisposed)
                        return;

                    if (!ok)
                        ShowRefused(item);
                    else if (name == all.Last().name)
                        ShowWritten(string.Join(", ", all.Select(a => a.name + " " + a.value)));
                }, 400);
            }
        }

        private class configitem
        {
            public readonly List<relationitem> relations = new List<relationitem>();
            public string desc;
            public string paramname;
            public float paramvalue;
            public string title;

            // where it usually is, of what it can be
            public float max;
            public float min;
            public float least;
            public float most;
            public decimal increment = 0.01m;
        }

        private class relationitem
        {
            public float multiplier;
            public string paramaname;
        }
    }
}