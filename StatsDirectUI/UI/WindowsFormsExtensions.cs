using System;
using System.Drawing;
using System.Windows.Forms;

namespace StatsDirect.UI
{
    public static class WindowsFormsExtensions
    {
        /// <summary>
        /// Makes a box wide enough for its longest choice, up to its MaximumSize. There is no way of autosizing a combo, so it is done by hand. The box grows but does not shrink.
        /// </summary>
        public static void AutoSizeToList(this ComboBox cbo)
        {
            cbo.WidenListToItems();
            int arrow = SystemInformation.GetVerticalScrollBarWidthForDpi(cbo.DeviceDpi);
            cbo.Size = new Size(cbo.DropDownWidth - ScrollBarWidth(cbo) + arrow, cbo.PreferredHeight);
        }

        /// <summary>Makes the opened list of a box wide enough for its longest choice, whatever the width of the box itself.</summary>
        public static void WidenListToItems(this ComboBox cbo)
        {
            cbo.DropDownWidth = Math.Max(cbo.DropDownWidth, MaximumItemWidth(cbo) + ScrollBarWidth(cbo));
        }

        /// <summary>The width of the longest choice as it is drawn, with the edges of the box around it.</summary>
        public static int MaximumItemWidth(this ComboBox cbo)
        {
            // An ordinary box draws its text with GDI, a ComboBoxEx with GDI+, which takes other room for the same words.
            using Graphics g = cbo is ComboBoxEx ? cbo.CreateGraphics() : null;
            Font font = cbo.Font;
            int maxWidth = 0;
            foreach (object item in cbo.Items)
            {
                string s = cbo.GetItemText(item);
                maxWidth = Math.Max(maxWidth, TextRenderer.MeasureText(s, font).Width);
                if (null != g)
                    maxWidth = Math.Max(maxWidth, (int)Math.Ceiling(g.MeasureString(s, font).Width));
            }
            return maxWidth + cbo.LogicalToDeviceUnits(6);
        }

        /// <summary>Gives the columns of a list equal shares of its width. Windows does not enlarge columns with the rest of a dialog.</summary>
        public static void ShareWidth(this ListView list)
        {
            foreach (ColumnHeader column in list.Columns)
                column.Width = list.ClientSize.Width / list.Columns.Count;
        }

        /// <summary>The room that the opened list needs for a scroll bar.</summary>
        private static int ScrollBarWidth(ComboBox cbo) =>
            cbo.Items.Count > cbo.MaxDropDownItems ? SystemInformation.GetVerticalScrollBarWidthForDpi(cbo.DeviceDpi) : 0;
    }
}
