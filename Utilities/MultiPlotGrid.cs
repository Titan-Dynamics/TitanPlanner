using System;
using System.Drawing;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// How the Multi Plot lays out its graphs (and the dashboard its tiles): as many columns as make each graph nearest a
    /// target shape (5:3 by default) in the space there is, in rows as even as they can be, filled left to right, the last
    /// row's graphs sharing its width.
    /// </summary>
    public static class MultiPlotGrid
    {
        /// <summary>The shape each graph is laid out nearest: 5 wide by 3 high.</summary>
        public const double TargetAspect = 5.0 / 3.0;

        /// <summary>
        /// The columns that make <paramref name="count"/> graphs nearest <paramref name="aspect"/> (width over
        /// height) in <paramref name="area"/>, with <paramref name="gap"/> between them; ties go to fewer empty places,
        /// then to fewer columns. An even count is split evenly, into columns that divide it, so every row is full
        /// (an odd one can't be without being one row or one column, so its last row may be short). Never more columns
        /// than its rows need, so the rows are as even as they can be: 15 go in rows of 5, not of 7, 7 and 1, whose last
        /// would be one graph across. 0 for no graphs, 1 when there is no space to measure.
        /// </summary>
        public static int Columns(int count, Size area, int gap = 0, double aspect = TargetAspect)
        {
            if (count <= 0)
                return 0;

            int best = 1;
            double bestScore = double.MaxValue;
            int bestEmpty = int.MaxValue;
            for (int columns = 1; columns <= count; columns++)
            {
                int rows = (count + columns - 1) / columns;
                if (count % 2 == 0 && count % columns != 0 || (count + rows - 1) / rows != columns)
                    continue;

                double width = (area.Width - gap * (columns - 1)) / (double) columns;
                double height = (area.Height - gap * (rows - 1)) / (double) rows;
                if (width <= 0 || height <= 0)
                    continue;

                // how far from the shape, the same either way: twice too wide as bad as twice too tall
                double score = Math.Abs(Math.Log(width / height / aspect));
                int empty = rows * columns - count;
                if (score < bestScore - 1e-9 || Math.Abs(score - bestScore) <= 1e-9 && empty < bestEmpty)
                {
                    best = columns;
                    bestScore = score;
                    bestEmpty = empty;
                }
            }

            return best;
        }

        /// <summary>
        /// Where each of <paramref name="count"/> graphs goes in <paramref name="area"/>: rows of
        /// <paramref name="columns"/>, the last row's graphs sharing its width, <paramref name="gap"/> between them.
        /// The cells tile the area exactly, to the pixel.
        /// </summary>
        public static Rectangle[] Cells(int count, Rectangle area, int columns, int gap = 0)
        {
            if (count <= 0 || columns <= 0)
                return new Rectangle[0];

            columns = Math.Min(columns, count);
            int rows = (count + columns - 1) / columns;
            var cells = new Rectangle[count];
            for (int i = 0; i < count; i++)
            {
                int row = i / columns;
                int inRow = row == rows - 1 ? count - columns * (rows - 1) : columns;
                int column = i - row * columns;

                int left = Edge(area.Left, area.Width, gap, inRow, column);
                int right = Edge(area.Left, area.Width, gap, inRow, column + 1) - gap;
                int top = Edge(area.Top, area.Height, gap, rows, row);
                int bottom = Edge(area.Top, area.Height, gap, rows, row + 1) - gap;
                cells[i] = Rectangle.FromLTRB(left, top, Math.Max(left, right), Math.Max(top, bottom));
            }

            return cells;
        }

        // Where the n-th of `parts` places along a length begins, the gaps shared out: as if each place had a gap
        // after it, the last one's past the end, so a place ends a gap before the next begins.
        private static int Edge(int start, int length, int gap, int parts, int n)
        {
            if (n >= parts)
                return start + length + gap;
            return start + (int) Math.Round(n * (length + gap) / (double) parts);
        }
    }
}
