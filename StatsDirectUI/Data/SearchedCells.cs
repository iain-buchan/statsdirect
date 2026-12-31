using System.Collections.Generic;

namespace StatsDirect.Data
{
    /// <summary>
    /// The columns that a search of worksheet cells gives, with the cells that matched. A worksheet that puts them in place of what was searched
    /// changes those cells alone, wherever the selection lies in its columns; one that does not know this class writes the columns as they are here.
    /// </summary>
    public sealed class SearchedCells : DataFrame
    {
        /// <summary>For each column, which of the values that were read matched.</summary>
        public List<bool[]> Matched { get; } = new();

        /// <summary>Whether the cells that matched are taken out of the selection, so that those below them move up, and not replaced.</summary>
        public bool Deletes { get; init; }
    }
}
