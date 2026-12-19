using System;
using System.Collections.Generic;
using StatsDirect.Data;
using StatsDirect.Templates;

namespace StatsDirect.UI
{
    /// <summary>
    /// The worksheet cells a variable was read from, as they were when they were read, and the sheet they are on. An operation checks
    /// them before it works out and writes its results, so that a value edited while its prompts are open is never left beside a result
    /// worked out from the old value; and it offers that sheet, by identity, as the first place for its results.
    /// </summary>
    public sealed class SourceCells
    {
        private readonly byte[] stamp;
        private readonly Func<byte[]> now;   // the stamp of the same cells of the same sheet now; null when the sheet or its window has gone
        private readonly Func<Pane> sheet;   // that sheet as the destinations list names it now; null when it has gone

        public SourceCells(string where, byte[] stamp, Func<byte[]> now, Func<Pane> sheet)
        {
            Where = where;
            this.stamp = stamp;
            this.now = now;
            this.sheet = sheet;
        }

        /// <summary>The cells, as Sheet1!A2:A4, for a message.</summary>
        public string Where { get; }

        /// <summary>True when the same sheet still holds the same values in these cells.</summary>
        public bool Unchanged()
        {
            try
            {
                byte[] current = now();
                return null != current && current.AsSpan().SequenceEqual(stamp);
            }
            catch (Exception) { return false; }
        }

        /// <summary>The sheet the cells are on, as a destination; null when it has gone.</summary>
        public Pane Sheet()
        {
            try { return sheet(); }
            catch (Exception) { return null; }
        }

        /// <summary>The cells each variable of the frames in these parameters was read from, in the order of the parameters.</summary>
        public static IEnumerable<SourceCells> In(ParameterBag parameters)
        {
            if (null == parameters)
                yield break;
            foreach (KeyValuePair<string, FilledParameter> pair in parameters.Pairs)
            {
                DataFrame frame = pair.Value is { IsDataFrame: true } ? pair.Value.AsDataFrame : null;
                if (null == frame)
                    continue;
                foreach (IVariable variable in frame.Variables)
                    if (variable?.Origin is WorksheetOrigin { Source: { } source })
                        yield return source;
            }
        }

        /// <summary>The sheet the first of these frames was read from, as a destination; null when there is none.</summary>
        public static Pane FirstSheet(ParameterBag parameters)
        {
            foreach (SourceCells source in In(parameters))
                if (source.Sheet() is { } found)
                    return found;
            return null;
        }
    }
}
