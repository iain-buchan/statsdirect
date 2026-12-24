using SpreadsheetGear;
using System.Collections.Generic;
using System.Linq;

namespace StatsDirect.UI;

/// <summary>
/// The areas of the grid's selection that are read as data: all of them, except the cell where the cursor stood when ranges were
/// added to it with Ctrl held from the first click, which the grid keeps as the selection's first area (the rule of
/// Range.DataAreas; a user's report of 23 December 2026).  The analyses' requests for data apply that rule themselves.  This is
/// for the readers that take the selection without asking for it: the worksheet's data for R, AI Assist's reads and its method
/// cards, Sort, the place of results written beside the selection, and the headings for the Graphical Model Designer.  Editing commands act
/// on the whole selection, as they do in Excel.
/// </summary>
internal static class SelectedAreas
{
    internal static IList<IRange> Of(IRange selection)
    {
        var areas = new List<IRange>(selection.AreaCount);
        for (int index = 0; index < selection.AreaCount; index++) areas.Add(selection.Areas[index]);
        return Range.WithoutCursorCell(areas, area => area.RowCount == 1 && area.ColumnCount == 1);
    }

    /// <summary>The range from which a reader takes the selection's place and size (its row, column and counts): the selection
    /// itself, or its first area with data when the cursor's cell leads it.</summary>
    internal static IRange Lead(IRange selection)
    {
        var areas = Of(selection);
        return areas.Count == selection.AreaCount ? selection : areas[0];
    }

    /// <summary>The address that is shown and told: the selection's own, or that of its areas with data when the cursor's cell leads it.</summary>
    internal static string Address(IRange selection)
    {
        var areas = Of(selection);
        return areas.Count == selection.AreaCount ? selection.Address : string.Join(",", areas.Select(area => area.Address));
    }
}
