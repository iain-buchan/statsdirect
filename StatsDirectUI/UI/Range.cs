using System.Collections.Generic;

namespace StatsDirect.UI
{
    /// <summary>
    /// A representation of (potentially multiple) selection areas
    /// </summary>
    public sealed class Range
    {
        private readonly IList<Area> areas;

        public Range(IEnumerable<Area> Areas)
        {
            areas = new List<Area>(Areas);
        }

        public IList<Area> Areas => areas;

        /// <summary>
        /// The areas that are read as data.  A selection of several areas that begins with a single cell and also holds a range
        /// of more than one cell was made by adding to the cell where the cursor stood: Ctrl was held from the first click, and
        /// the grid keeps the cursor's cell as the first area.  That cell is the cursor, not a column of one row, and is left
        /// out; so a request for data, which clears the selection to the cursor's cell, can be answered with Ctrl held
        /// throughout.  A single cell added later was clicked with Ctrl held, and stays, as do selections of single cells only.
        /// Cells merged into one are a single cell here: a title across the columns, where the cursor often stands.
        /// </summary>
        public IList<Area> DataAreas => WithoutCursorCell(areas, area => area.IsCell);

        /// <summary>The rule of DataAreas for areas of any kind, so that every reader of a selection applies the same one (SelectedAreas).</summary>
        internal static IList<T> WithoutCursorCell<T>(IList<T> areas, System.Func<T, bool> isSingleCell)
        {
            if (areas.Count < 2 || !isSingleCell(areas[0]))
                return areas;
            for (int i = 1; i < areas.Count; i++)
                if (!isSingleCell(areas[i]))
                {
                    List<T> ranges = new(areas);
                    ranges.RemoveAt(0);
                    return ranges;
                }
            return areas;
        }
    }
}
