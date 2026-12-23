using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>What a tile of the dashboard shows now.</summary>
    public sealed class TileShown
    {
        /// <summary>How many readings its trend has: a minute's, ten a second.</summary>
        public const int TrendLength = 600;

        private readonly double[] _trend = new double[TrendLength];
        private int _trendStart, _trendCount;

        /// <summary>The value, or null for one there is no more.</summary>
        public DashboardValue Value { get; internal set; }

        public DashboardUnit Unit { get; internal set; }

        public string Label { get; internal set; } = "";

        public string Text { get; internal set; } = DashboardUnits.None;

        public string Symbol { get; internal set; } = "";

        /// <summary>The reading in its value's base unit, or NaN for none (or text).</summary>
        public double Reading { get; internal set; } = double.NaN;

        public TileLevel Level { get; internal set; }

        /// <summary>How far along its bar the reading is, or -1 for no bar.</summary>
        public double BarPart { get; internal set; } = -1;

        /// <summary>The color a warning of the Warning Manager gives it, or null.</summary>
        public Color? Mark { get; internal set; }

        /// <summary>Goes up as what it shows changes, for a view to know which to draw again.</summary>
        public long Version { get; internal set; }

        public int TrendCount => _trendCount;

        /// <summary>How many readings have been added to its trend, the oldest ones gone included.</summary>
        public long TrendAdded { get; private set; }

        /// <summary>A reading of the trend, from the oldest (0).</summary>
        public double TrendAt(int index)
        {
            return _trend[(_trendStart + index) % TrendLength];
        }

        internal void AddToTrend(double value)
        {
            TrendAdded++;
            if (_trendCount < TrendLength)
            {
                _trend[(_trendStart + _trendCount++) % TrendLength] = value;
                return;
            }

            _trend[_trendStart] = value;
            _trendStart = (_trendStart + 1) % TrendLength;
        }

        internal void ClearTrend()
        {
            _trendStart = _trendCount = 0;
        }
    }

    /// <summary>
    /// The dashboard's tiles and what each shows now, which the Dashboard tab and its undocked window both show: read from
    /// the vehicle ten times a second, with a minute of each one's readings for its trend. They are kept in the settings
    /// (<see cref="DashboardTiles"/>) as they change.
    /// </summary>
    public sealed class DashboardData
    {
        private readonly List<DashboardTile> _tiles = new List<DashboardTile>();
        private readonly List<TileShown> _shown = new List<TileShown>();

        // the Warning Manager's colors, by value, which its thread sets
        private readonly Dictionary<string, Color> _marks = new Dictionary<string, Color>();

        private CurrentState _from;

        /// <summary>As tiles are added, removed, moved or changed.</summary>
        public event Action Changed;

        /// <summary>As the tiles are read again.</summary>
        public event Action Updated;

        public IReadOnlyList<DashboardTile> Tiles => _tiles;

        /// <summary>The number of tiles in a row, or 0 for the best fit.</summary>
        public int Columns { get; private set; }

        /// <summary>Whether the readings are a vehicle's now: of a link, or a log playing.</summary>
        public bool Live { get; private set; }

        public TileShown ShownAt(int index)
        {
            return _shown[index];
        }

        #region Keeping them

        /// <summary>The tiles kept, those of the dashboard before, or the ones it starts with.</summary>
        public void Load()
        {
            var tiles = DashboardTiles.Load(a => Settings.Instance[a], PlannerUnits.Current);
            Columns = DashboardTiles.ColumnsOf(Settings.Instance[DashboardTiles.ColumnsSetting], tiles);
            Set(tiles);
        }

        public void Save()
        {
            Settings.Instance[DashboardTiles.Setting] = DashboardTiles.Write(_tiles);
            Settings.Instance[DashboardTiles.ColumnsSetting] = Columns.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The tiles it starts with, in place of these.</summary>
        public void Reset()
        {
            Columns = DashboardTiles.DefaultColumns;
            Set(DashboardTiles.Defaults());
            Save();
        }

        private void Set(IEnumerable<DashboardTile> tiles)
        {
            _tiles.Clear();
            _shown.Clear();
            foreach (var tile in tiles)
            {
                _tiles.Add(tile);
                _shown.Add(new TileShown());
            }

            Refresh();
        }

        #endregion

        #region Changing them

        public void Insert(int index, DashboardTile tile)
        {
            index = Math.Max(0, Math.Min(_tiles.Count, index));
            _tiles.Insert(index, tile);
            _shown.Insert(index, new TileShown());
            Refresh();
        }

        public void Remove(int index)
        {
            if (index < 0 || index >= _tiles.Count)
                return;
            _tiles.RemoveAt(index);
            _shown.RemoveAt(index);
            Refresh();
        }

        /// <summary>A tile in place of another, its trend kept while it is of the same value.</summary>
        public void Replace(int index, DashboardTile tile)
        {
            if (index < 0 || index >= _tiles.Count)
                return;
            if (_tiles[index].Value != tile.Value)
                _shown[index] = new TileShown();
            _tiles[index] = tile;
            Refresh();
        }

        /// <summary>Sets the number of tiles in a row, or 0 for the best fit.</summary>
        public void SetColumns(int columns)
        {
            Columns = columns;
            Save();
            Refresh();
        }

        /// <summary>Sets a tile's unit by its key, or "" for the default unit.</summary>
        public void SetUnit(int index, string unit)
        {
            if (index < 0 || index >= _tiles.Count)
                return;
            var tile = _tiles[index].Copy();
            tile.Unit = unit;
            Replace(index, tile);
            Save();
        }

        /// <summary>
        /// Call after the units in Config, Planner change: resets the affected tiles to the default unit, including any with
        /// their own unit.
        /// </summary>
        public void FollowPlanner(PlannerUnits was)
        {
            if (DashboardTiles.FollowPlanner(_tiles, was, PlannerUnits.Current))
                Save();
        }

        /// <summary>A tile moved to another place, those between moving up one.</summary>
        public void Move(int from, int to)
        {
            if (from < 0 || from >= _tiles.Count || to < 0 || to >= _tiles.Count || from == to)
                return;
            var tile = _tiles[from];
            var shown = _shown[from];
            _tiles.RemoveAt(from);
            _shown.RemoveAt(from);
            _tiles.Insert(to, tile);
            _shown.Insert(to, shown);
            Refresh();
        }

        // shown again from what was read last, then told
        private void Refresh()
        {
            Read(_from, Live, false);
            Changed?.Invoke();
        }

        #endregion

        #region Reading them

        /// <summary>Reads every tile from the vehicle's state.</summary>
        /// <param name="live">Whether it is a vehicle's now, which adds to the trends and is measured against the levels.</param>
        public void Update(CurrentState cs, bool live)
        {
            Read(cs, live, true);
            Updated?.Invoke();
        }

        private void Read(CurrentState cs, bool live, bool sample)
        {
            // another vehicle's readings don't go on from these
            if (cs != _from)
            {
                foreach (var shown in _shown)
                    shown.ClearTrend();
                _from = cs;
            }

            // everything is drawn otherwise as the readings start or stop being a vehicle's
            bool again = live != Live;
            Live = live;
            var planner = PlannerUnits.Current;
            Dictionary<string, Color> marks;
            lock (_marks)
                marks = _marks.Count == 0 ? null : new Dictionary<string, Color>(_marks);

            for (int i = 0; i < _tiles.Count; i++)
                Read(_tiles[i], _shown[i], cs, live, sample, again, planner, marks);
        }

        private static void Read(DashboardTile tile, TileShown shown, CurrentState cs, bool live, bool sample, bool again,
            PlannerUnits planner, Dictionary<string, Color> marks)
        {
            var value = DashboardValues.Of(tile.Value);
            var unit = value?.UnitFor(tile.Unit, planner);
            var label = tile.Label.Length > 0 ? tile.Label : value?.Label ?? tile.Value;
            var read = DashboardValues.Read(cs, value);

            string text, symbol = value?.SymbolIn(unit) ?? "";
            double reading = double.NaN;
            if (read is string words)
            {
                text = words.Length > 0 ? words : DashboardUnits.None;
            }
            else if (read is double number)
            {
                reading = value.ToBase(number, planner);
                text = value.Text(reading, unit, tile.Decimals >= 0 ? tile.Decimals : value.DecimalsIn(unit));
            }
            else
            {
                text = DashboardUnits.None;
            }

            bool measure = value != null && value.IsMeasure && !double.IsNaN(reading);
            bool added = sample && live && tile.Trend && measure;
            if (added)
                shown.AddToTrend(reading);

            var level = live && measure ? tile.LevelOf(reading) : TileLevel.Normal;
            var bar = tile.Bar && value != null && value.IsMeasure ? tile.BarPart(reading) : -1;
            Color? mark = null;
            if (live && marks != null && value != null && marks.TryGetValue(DashboardValues.PropertyOf(value.Name) ?? "", out var color))
                mark = color;

            if (again || added || text != shown.Text || symbol != shown.Symbol || label != shown.Label || level != shown.Level ||
                bar != shown.BarPart || mark != shown.Mark || unit != shown.Unit)
                shown.Version++;

            shown.Value = value;
            shown.Unit = unit;
            shown.Label = label;
            shown.Text = text;
            shown.Symbol = symbol;
            shown.Reading = reading;
            shown.Level = level;
            shown.BarPart = bar;
            shown.Mark = mark;
        }

        /// <summary>
        /// A Warning Manager warning's color on the tiles of a value (CurrentState's name for it), or none ("NoColor" or an
        /// unknown name); from any thread, shown at the next reading.
        /// </summary>
        public void Mark(string name, string color)
        {
            if (string.IsNullOrEmpty(name))
                return;

            var known = string.IsNullOrEmpty(color) || color == "NoColor" ? Color.Empty : Color.FromName(color);
            lock (_marks)
            {
                if (known.IsKnownColor)
                    _marks[name] = known;
                else
                    _marks.Remove(name);
            }
        }

        #endregion
    }
}
