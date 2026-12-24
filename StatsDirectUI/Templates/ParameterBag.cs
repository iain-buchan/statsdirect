using System;
using System.Collections.Generic;
using System.Xml.Serialization;
using System.IO;
using System.Linq;
using StatsDirect.Data;
using StatsDirect.Numerics;
using System.Collections;

namespace StatsDirect.Templates
{
    /// <summary>
    /// A container for parameters.
    /// </summary>
    [Serializable]
    [XmlRoot("parameter-bag")]
    public sealed class ParameterBag
        : IDictionary<string, FilledParameter>
    {
        private readonly IDictionary<string, FilledParameter> filledParameters;

        public ParameterBag()
        {
            filledParameters = new Dictionary<string, FilledParameter>();
        }

        public ParameterBag(string Name, FilledParameter Parameter)
            : this()
        {
            Add(Name, Parameter);
        }

        #region IDictionary<string,FilledParameter> Members

        public void Add(string key, FilledParameter value)
        {
            filledParameters.Add(key, value);
        }

        public ParameterBag AddOutput(string key, object value)
        {
            filledParameters.Add(key, FilledParameterFactory.Output(value));
            return this;
        }
        public ParameterBag AddOutput(IDictionary<string, object> outputs)
        {
            foreach (KeyValuePair<string, object> pair in outputs)
                filledParameters.Add(pair.Key, FilledParameterFactory.Output(pair.Value));
            return this;
        }


        public void AddInput(string key, object value)
        {
            // If there's a default value that we're overwriting with a proper input value, get rid of the default.
            if (TryGetValue(key, out FilledParameter candidate))
                if (candidate.Direction == FilledParameterDirection.Default)
                    Remove(key);
            filledParameters.Add(key, FilledParameterFactory.Input(value));
        }

        public bool ContainsKey(string key)
        {
            return filledParameters.ContainsKey(key);
        }

        [XmlIgnore]
        public ICollection<string> Keys => filledParameters.Keys;

        public bool Remove(string key)
        {
            return filledParameters.Remove(key);
        }

        public bool TryGetValue(string key, out FilledParameter value)
        {
            return filledParameters.TryGetValue(key, out value);
        }

        /// <summary>
        /// How many rows the named selections have down to the last one in which any of them holds a value, or all their rows if none does.
        /// Whole columns selected on a sheet whose other columns are longer bring in the blank rows below the data. No observation is in
        /// those rows, so an analysis neither counts them as observations with missing data nor saves anything beside them.
        /// </summary>
        public int RowsWithData(params string[] names) => RowsWithData(names
            .Select(name => TryGetValue(name, out FilledParameter parameter) && parameter != null && parameter.IsDataFrame ? parameter.AsDataFrame : null)
            .Where(frame => frame != null).SelectMany(frame => frame.Variables).ToArray());

        /// <summary>The same for some of the selected columns.</summary>
        public static int RowsWithData(params IVariable[] variables)
        {
            int rows = 0, all = 0;
            foreach (IVariable variable in variables)
            {
                int row = variable.Length;
                all = Math.Max(all, row);
                while (row > rows && IsBlank(variable, row - 1))
                    row--;
                rows = Math.Max(rows, row);
            }
            return rows > 0 ? rows : all;

            static bool IsBlank(IVariable variable, int row) => variable is GenericVariable<double> numbers
                ? numbers.Data[row] == Constant.MISSING : string.IsNullOrEmpty(variable.DataAsObject(row)?.ToString());
        }

        [XmlIgnore]
        public ICollection<FilledParameter> Values => filledParameters.Values;

        [XmlIgnore]
        public FilledParameter this[string key]
        {
            get
            {
                if (!filledParameters.ContainsKey(key))
                    throw new ArgumentException("Cannot find parameter '" + key + "'");
                return filledParameters[key];
            }
            set => filledParameters[key] = value;
        }

        #endregion

        #region ICollection<KeyValuePair<string,FilledParameter>> Members

        public void Add(KeyValuePair<string, FilledParameter> item)
        {
            filledParameters.Add(item);
        }

        public void Clear()
        {
            filledParameters.Clear();
        }

        public bool Contains(KeyValuePair<string, FilledParameter> item)
        {
            return filledParameters.Contains(item);
        }

        public void CopyTo(KeyValuePair<string, FilledParameter>[] array, int arrayIndex)
        {
            filledParameters.CopyTo(array, arrayIndex);
        }

        [XmlIgnore]
        public int Count => filledParameters.Count;

        [XmlIgnore]
        public bool IsReadOnly => filledParameters.IsReadOnly;

        public bool Remove(KeyValuePair<string, FilledParameter> item)
        {
            return filledParameters.Remove(item);
        }

        #endregion

        /// <summary>
        /// Enumeration interface removed and pairs set up for access due to XML serialization issues
        /// </summary>
        [XmlIgnore]
        public ICollection<KeyValuePair<string, FilledParameter>> Pairs => filledParameters;

        #region IEnumerable<KeyValuePair<string,FilledParameter>> Members
        IEnumerator<KeyValuePair<string, FilledParameter>> IEnumerable<KeyValuePair<string, FilledParameter>>.GetEnumerator()
        {
            return filledParameters.GetEnumerator();
        }

        #endregion

        #region IEnumerable Members
        IEnumerator IEnumerable.GetEnumerator()
        {
            return filledParameters.GetEnumerator();
        }
        #endregion

        /// <summary>
        /// Returns a new ParameterBag containing the existing parameters.  This is a shallow copy, so while parameters may be added or removed users should be cautious about changing parameter values.
        /// </summary>
        public ParameterBag Copy()
        {
            ParameterBag copy = new();
            foreach (KeyValuePair<string, FilledParameter> filledParameterPair in filledParameters)
                copy.Add(filledParameterPair);
            return copy;
        }

        /// <summary>
        /// Returns a new ParameterBag containing only the input parameters.
        /// </summary>
        /// <returns>a new ParameterBag containing only the input parameters</returns>
        public ParameterBag CopyWithoutOutputParameters()
        {
            ParameterBag copy = new();
            foreach (KeyValuePair<string, FilledParameter> filledParameterPair in filledParameters)
                if (filledParameterPair.Value.IsInputParameter)
                    copy.Add(filledParameterPair);
            return copy;
        }

        [XmlArray("parameters")]
        [XmlArrayItem("parameter", typeof(ParameterForXml))]
        public ParameterForXml[] ParametersForXml
        {
            get
            {
                ParameterForXml[] ps = new ParameterForXml[filledParameters.Count];
                int index = 0;
                foreach (KeyValuePair<string, FilledParameter> pair in filledParameters)
                {
                    ParameterForXml p = new() { Name = pair.Key, Value = pair.Value};
                    ps[index++] = p;
                }
                return ps;
            }
            set
            {
                filledParameters.Clear();
                if (null != value)
                {
                    foreach (ParameterForXml p in value)
                    {
                        filledParameters.Add(new KeyValuePair<string,FilledParameter>(p.Name, p.Value));
                    }
                }
            }
        }

        [XmlRoot("parameter")]
        public sealed class ParameterForXml
        {
            [XmlElement("name")]
            public string Name { get; set; }

            [XmlIgnore]
            public FilledParameter Value
            {
                get => FilledParameterFactory.Make(Direction, Data);
                set
                {
                    Direction = value.Direction;
                    Data = value.AsObject;
                }
            }

            [XmlElement("direction")]
            public FilledParameterDirection Direction { get; set; }

            [XmlElement("boolean", typeof(bool))]
            [XmlElement("datetime", typeof(DateTime))]
            [XmlElement("double", typeof(double))]
            [XmlElement("frame", typeof(DataFrame))]
            [XmlElement("int", typeof(int))]
            [XmlElement("string", typeof(string))]
            [XmlElement("string-list", typeof(List<string>))]
            public object Data { get; set; }
        }
    }
}
