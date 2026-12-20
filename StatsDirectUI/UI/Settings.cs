using StatsDirect.Charting;
using StatsDirect.Configuration;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI.Properties
{
    internal sealed class Settings
    {
        /// <summary>
        /// The number of recently used files the File menu lists.
        /// </summary>
        internal const int MAX_RECENT_FILES = 7;
        private const long MAX_SETTINGS_FILE_LENGTH = 1 << 20; // hundreds of times the size of any preferences StatsDirect saves
        private const int RECENT_FILE_CHECK_MILLISECONDS = 1000;
        private const int TITLE_BAR_HEIGHT = 20; // as the main window's own check of its title bar assumes

        public static Settings Default { get; private set; } = new();
        public int MainTop { get; set; }
        public int MainLeft { get; set; }
        public int MainWidth { get; set; }
        public int MainHeight { get; set; }
        public FormWindowState MainWindowState { get; set; }

        [JsonIgnore]
        public string MenuFileName { get; set; } = "menu.xml";
        public bool MetaPlotCI { get; set; } = true;
        public int MetaPlotMethod { get; set; } = 1;
        public int PDecimalPlaces { get; set; } = 4;
        public double MetaCC { get; set; } = -9;
        public bool MetaExact { get; set; } = true;
        public bool DelayContinuityCorrection { get; set; } = false;
        public bool CanDefaultConfidenceInterval { get; set; } = true;
        public double DefaultConfidenceInterval { get; set; } = 0.95;
        public IReadOnlyList<string> RecentFileList { get; set; }
        public bool SelectGroupsByIdentifier { get; set; } = false;

        [JsonIgnore]
        public string DataDirectory => "Data";

        [JsonIgnore]
        public string DefaultRecentlyUsedFile => "test.xlsx";
        public bool ShouldKeepData { get; set; } = false;
        public int DisplayDecimalPlaces { get; set; } = 6;
        public bool ShouldUseColour { get; set; } = true;
        public string DefaultWorkbookFont { get; set; } = "Calibri;0;11";

        /// <summary>The "Import as" choice made the last time worksheet data was copied to R: "both", "data frame" or "list".</summary>
        public string WorksheetRImportFormat { get; set; } = "both";

        /// <summary>The names the "Import as" choice is saved under: those of the shared worksheet R examples.</summary>
        internal static bool IsWorksheetRImportFormat(string name) => name is "both" or "data frame" or "list";

        [JsonIgnore]
        public string TemplateDirectory => "Template";

        [JsonIgnore]
        public string OperationsDirectory => "Operations";

        [JsonIgnore]
        public string UserOperationsDirectory => "UserOperations";
        public int CalculatorTop { get; set; } = 0;
        public int CalculatorLeft { get; set; } = 0;
        public int CalculatorWidth { get; set; } = 0;
        public int CalculatorHeight { get; set; } = 0;
        public bool CalculatorMaximized { get; set; } = false;
        public string Markers { get; set; } = string.Empty;
        public string TitleFont { get; set; } = string.Empty;
        public string LabelFont { get; set; } = string.Empty;
        public bool BoxAxes { get; set; } = false;
        public bool BlackAndWhite { get; set; } = false;
        public bool RequestScaleLimits { get; set; } = false;
        public bool UseScientificNotationForSmallPValues { get; set; } = false;

        [JsonIgnore]
        public bool WasLoaded { get; set;} = false;

        // The checks of whether the recent files are still there, from the load until SettleRecentFiles applies them
        private Dictionary<string, Task<bool>> recentFileChecks;
        private long recentFileChecksBegan;

        private static readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        private static readonly JsonDocumentOptions readOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
        private JsonObject baseline;
        private bool unreadable;

        /// <summary>The preferences file could not be read at startup, so it is left as it was.</summary>
        internal sealed class UnavailableException() : IOException("The saved preferences could not be read at startup. They have been left unchanged.");

        private JsonObject Snapshot() => JsonSerializer.SerializeToNode(this, options).AsObject();

        // A damaged file gives the defaults. Its first save renames it, never replaces it, then writes afresh.
        private static Settings Damaged(Settings settings)
        {
            settings.unreadable = false;
            settings.baseline = settings.Snapshot();
            return settings;
        }

        // Renamed, never replaced: a copy set aside earlier in the same second keeps its name, and this one takes the next free one.
        private static void SetAside(string path)
        {
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            string stem = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".damaged-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", invariant));
            for (int n = 1; ; n++)
            {
                string aside = stem + (n == 1 ? "" : "-" + n.ToString(invariant)) + Path.GetExtension(path);
                try
                {
                    File.Move(path, aside);
                    return;
                }
                catch (IOException) when (n < 100 && File.Exists(aside)) { }
            }
        }

        // JSON that parses can still hold a name or a string that is not valid Unicode, which fails only when it is read: damage too.
        private static bool Decodes(JsonElement element)
        {
            try
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.Object:
                        foreach (var property in element.EnumerateObject())
                        {
                            _ = property.Name;
                            if (!Decodes(property.Value)) return false;
                        }
                        return true;
                    case JsonValueKind.Array:
                        foreach (var item in element.EnumerateArray())
                            if (!Decodes(item)) return false;
                        return true;
                    case JsonValueKind.String:
                        _ = element.GetString();
                        return true;
                    default:
                        return true;
                }
            }
            catch (InvalidOperationException) { return false; }
        }

        public void Save()
        {
            if (unreadable)
                throw new UnavailableException();
            string path = SDConfiguration.SettingsPath;
            JsonObject local = Snapshot();
            using var gate = UserRecord.Lock(path);
            JsonObject merged = (JsonObject)local.DeepClone();
            // A second window may have saved since this one opened. Only our own
            // changes win over the latest values. Keep our own baseline after a
            // save too, so a later change here cannot undo the earlier merge.
            if (baseline != null)
            {
                JsonObject latest = null;
                bool damaged = false;
                try
                {
                    using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    if (input.Length > MAX_SETTINGS_FILE_LENGTH) damaged = true;
                    else
                    {
                        try
                        {
                            bool usable;
                            using (var check = JsonDocument.Parse(input, readOptions))
                                usable = check.RootElement.ValueKind == JsonValueKind.Object && Decodes(check.RootElement);
                            input.Position = 0;
                            if (usable)
                            {
                                latest = JsonNode.Parse(input, documentOptions: readOptions) as JsonObject;
                                _ = latest?.Count; // builds the properties, which can fail on a repeated name
                            }
                        }
                        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException) { latest = null; }
                        damaged = latest == null;
                    }
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    // This is the first save in the profile.
                }
                if (damaged) SetAside(path);
                else if (latest != null)
                {
                    merged = latest;
                    foreach (var pair in local)
                    {
                        if (merged.ContainsKey(pair.Key) && JsonNode.DeepEquals(pair.Value, baseline[pair.Key])) continue;
                        if (pair.Key == "recentFileList" && !JsonNode.DeepEquals(merged[pair.Key], baseline[pair.Key]))
                            merged[pair.Key] = MergeRecentFiles(baseline, local, merged);
                        else
                            merged[pair.Key] = pair.Value?.DeepClone();
                    }
                }
            }
            DocumentWrite.Save(path, temporary =>
            {
                // The staged file may already exist, holding the preferences file's own access rules (R5)
                using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                    JsonSerializer.Serialize(output, merged);
                using var input = File.OpenRead(temporary);
                if (input.Length > MAX_SETTINGS_FILE_LENGTH) throw new IOException("The preferences file is too large.");
                using var checkedJson = JsonDocument.Parse(input);
                if (checkedJson.RootElement.ValueKind != JsonValueKind.Object) throw new IOException("Could not verify the preferences.");
            });
            baseline = local;
        }

        /// <summary>
        /// Replaces Default with the preferences the last session saved. The program calls this once, as it starts and before anything
        /// reads a preference; nothing else reads the file, so the diagnostic modes and the tests see only the defaults. The program puts
        /// up its loader after this, so the checks of whether the recent files are still there are left to answer meanwhile: a disk slow
        /// to answer, such as a server that cannot be reached, then holds up nothing before the loader is on the screen. The start-up
        /// applies them with SettleRecentFiles before the main window lists the files.
        /// </summary>
        internal static void LoadSaved()
        {
            try
            {
                Default = Load(SDConfiguration.SettingsPath, Screen.AllScreens.Select(screen => screen.WorkingArea).ToList(), settleRecentFiles: false);
            }
            catch (Exception)
            {
                Default = new Settings { unreadable = true };
            }
        }

        /// <summary>
        /// The preferences saved in a file, read without writing anything. Each keeps its default unless the file holds a value of its
        /// type that StatsDirect can use, so a missing, unreadable or damaged file gives the defaults, a file from an older version gives
        /// what it holds, and a value that cannot be used costs only itself. The main window's bounds are kept only if the window can be
        /// seen and moved on the working areas of the screens there are now, and recent files only if they are still there, unless
        /// settleRecentFiles is false, when SettleRecentFiles takes off those that are not.
        /// </summary>
        internal static Settings Load(string path, IReadOnlyList<Rectangle> workingAreas, bool settleRecentFiles = true)
        {
            Settings settings = new() { unreadable = true };
            JsonDocument document;
            try
            {
                using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > MAX_SETTINGS_FILE_LENGTH)
                    return Damaged(settings);
                document = JsonDocument.Parse(stream, readOptions);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                settings.unreadable = false;
                settings.baseline = settings.Snapshot();
                return settings;
            }
            catch (JsonException)
            {
                return Damaged(settings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException)
            {
                return settings;
            }
            using (document)
            {
                if (JsonValueKind.Object != document.RootElement.ValueKind || !Decodes(document.RootElement))
                    return Damaged(settings);
                try { settings.Read(document.RootElement, workingAreas); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return Damaged(new Settings()); // fresh defaults, never a part-read mixture
                }
                settings.WasLoaded = true;
                settings.unreadable = false;
                settings.baseline = settings.Snapshot();
            }
            if (settleRecentFiles)
                settings.SettleRecentFiles();
            return settings;
        }

        private void Read(JsonElement saved, IReadOnlyList<Rectangle> workingAreas)
        {
            // The main window where it was, if it can still be reached there; otherwise it opens where a first start opens it
            Rectangle main = new(ReadInteger(saved, nameof(MainLeft), MainLeft), ReadInteger(saved, nameof(MainTop), MainTop),
                ReadInteger(saved, nameof(MainWidth), MainWidth), ReadInteger(saved, nameof(MainHeight), MainHeight));
            if (IsUsableWindowRectangle(main, workingAreas))
            {
                MainTop = main.Top;
                MainLeft = main.Left;
                MainWidth = main.Width;
                MainHeight = main.Height;
            }
            int windowState = ReadInteger(saved, nameof(MainWindowState), (int)MainWindowState);
            if (Enum.IsDefined(typeof(FormWindowState), windowState))
                MainWindowState = (FormWindowState)windowState;

            // The analysis and meta-analysis options, within the choices their dialogs offer
            MetaPlotCI = ReadBoolean(saved, nameof(MetaPlotCI), MetaPlotCI);
            MetaPlotMethod = ReadInteger(saved, nameof(MetaPlotMethod), MetaPlotMethod, 1, 7); // the seven vertical axes of the bias plot
            PDecimalPlaces = ReadInteger(saved, nameof(PDecimalPlaces), PDecimalPlaces, 3, 7);
            MetaCC = ReadNumber(saved, nameof(MetaCC), MetaCC, cc => -9.0 == cc || cc > 0.0 && cc < 1.0); // the treatment arm correction, or a constant
            MetaExact = ReadBoolean(saved, nameof(MetaExact), MetaExact);
            DelayContinuityCorrection = ReadBoolean(saved, nameof(DelayContinuityCorrection), DelayContinuityCorrection);
            CanDefaultConfidenceInterval = ReadBoolean(saved, nameof(CanDefaultConfidenceInterval), CanDefaultConfidenceInterval);
            DefaultConfidenceInterval = ReadNumber(saved, nameof(DefaultConfidenceInterval), DefaultConfidenceInterval, level => level > 0.0 && level < 1.0);
            if (RecentFiles(saved) is IReadOnlyList<string> recentFiles)
            {
                // Whether each is still there is asked of its disk now, all together; SettleRecentFiles applies the answers
                RecentFileList = recentFiles;
                recentFileChecks = recentFiles.ToDictionary(path => path, path => Task.Run(() => IsThereOrItsVolumeIsNot(path)), StringComparer.Ordinal);
                recentFileChecksBegan = Environment.TickCount64;
            }
            SelectGroupsByIdentifier = ReadBoolean(saved, nameof(SelectGroupsByIdentifier), SelectGroupsByIdentifier);
            ShouldKeepData = ReadBoolean(saved, nameof(ShouldKeepData), ShouldKeepData);
            DisplayDecimalPlaces = ReadInteger(saved, nameof(DisplayDecimalPlaces), DisplayDecimalPlaces, 2, 12);
            ShouldUseColour = ReadBoolean(saved, nameof(ShouldUseColour), ShouldUseColour);
            UseScientificNotationForSmallPValues = ReadBoolean(saved, nameof(UseScientificNotationForSmallPValues), UseScientificNotationForSmallPValues);

            // The worksheet font and the chart options, in the forms their readers take
            DefaultWorkbookFont = ReadText(saved, nameof(DefaultWorkbookFont), DefaultWorkbookFont, IsUsableWorkbookFont);
            WorksheetRImportFormat = ReadText(saved, nameof(WorksheetRImportFormat), WorksheetRImportFormat, IsWorksheetRImportFormat);
            Markers = ReadText(saved, nameof(Markers), Markers, markers => ChartPreferences.TryParseMarkerTypes(markers, out _));
            TitleFont = ReadText(saved, nameof(TitleFont), TitleFont, font => FontDescriptor.TryParse(font, out _));
            LabelFont = ReadText(saved, nameof(LabelFont), LabelFont, font => FontDescriptor.TryParse(font, out _));
            BoxAxes = ReadBoolean(saved, nameof(BoxAxes), BoxAxes);
            BlackAndWhite = ReadBoolean(saved, nameof(BlackAndWhite), BlackAndWhite);
            RequestScaleLimits = ReadBoolean(saved, nameof(RequestScaleLimits), RequestScaleLimits);

            // Kept as they were saved, although nothing reads them now
            CalculatorTop = ReadInteger(saved, nameof(CalculatorTop), CalculatorTop);
            CalculatorLeft = ReadInteger(saved, nameof(CalculatorLeft), CalculatorLeft);
            CalculatorWidth = ReadInteger(saved, nameof(CalculatorWidth), CalculatorWidth);
            CalculatorHeight = ReadInteger(saved, nameof(CalculatorHeight), CalculatorHeight);
            CalculatorMaximized = ReadBoolean(saved, nameof(CalculatorMaximized), CalculatorMaximized);
        }

        /// <summary>
        /// Notes the main window as StatsDirect closes, so that it opens next time where it was, on the same screen, and maximised if it
        /// was: its bounds when it is normal, and otherwise the bounds it returns to (RestoreBounds), which Windows Forms keeps for a
        /// minimised window as for a maximised one. A window closed while minimised, as from its taskbar button, opens as it was shown
        /// before it was minimised, maximised or normal.
        /// </summary>
        internal void NoteMainWindow(FormWindowState state, Rectangle bounds, Rectangle restoreBounds, FormWindowState stateBeforeMinimising)
        {
            Rectangle normalBounds = FormWindowState.Normal == state ? bounds : restoreBounds;
            MainTop = normalBounds.Top;
            MainLeft = normalBounds.Left;
            MainWidth = normalBounds.Width;
            MainHeight = normalBounds.Height;
            MainWindowState = FormWindowState.Minimized != state ? state
                : FormWindowState.Maximized == stateBeforeMinimising ? FormWindowState.Maximized : FormWindowState.Normal;
        }

        /// <summary>
        /// True if a window with these bounds can be seen and moved on screens with these working areas: it has a size, at least half of it
        /// is on them, and enough of its title bar is on one to drag it by, as the main window's own check asks. A monitor since
        /// disconnected, or a smaller remote desktop, can leave a saved window out of reach.
        /// </summary>
        internal static bool IsUsableWindowRectangle(Rectangle window, IReadOnlyList<Rectangle> workingAreas)
        {
            if (window.Width <= 0 || window.Height <= 0 || (long)window.X + window.Width > int.MaxValue || (long)window.Y + window.Height > int.MaxValue)
                return false;
            long area = (long)window.Width * window.Height;
            long visible = 0;
            bool titleBarIsVisible = false;
            Rectangle titleBar = new(window.X, window.Y, window.Width, Math.Min(TITLE_BAR_HEIGHT, window.Height));
            foreach (Rectangle workingArea in workingAreas)
            {
                Rectangle onScreen = Rectangle.Intersect(window, workingArea);
                visible += (long)onScreen.Width * onScreen.Height;
                Rectangle visibleTitleBar = Rectangle.Intersect(titleBar, workingArea);
                titleBarIsVisible |= visibleTitleBar.Height > 10 && visibleTitleBar.Width > 40;
            }
            return titleBarIsVisible && 2 * Math.Min(visible, area) >= area;
        }

        // Recent files run from oldest to newest. Keep the latest window's order,
        // subtract local removals and append only local additions or moves. A
        // stale list must never put back an entry the other window removed.
        private static JsonNode MergeRecentFiles(JsonObject original, JsonObject local, JsonObject latest)
        {
            static List<string> Paths(JsonObject source) => new(RecentFiles(JsonSerializer.SerializeToElement(source)) ?? []);
            var before = Paths(original);
            var changes = Paths(local);
            var result = Paths(latest);
            result.RemoveAll(path => before.Contains(path) && !changes.Contains(path));
            int last = -1;
            foreach (string path in changes)
            {
                int index = before.IndexOf(path);
                if (index > last) { last = index; continue; } // unchanged prefix
                last = before.Count; // the rest were opened here more recently
                if (index >= 0 && !result.Contains(path)) continue;
                result.Remove(path);
                result.Add(path);
            }
            while (result.Count > MAX_RECENT_FILES)
                result.RemoveAt(result[0] == SDConfiguration.MyTestFilePath ? 1 : 0);
            return JsonSerializer.SerializeToNode(result);
        }

        /// <summary>
        /// The saved recent files: the latest mention of each fully qualified path, the most recent last as NoteRecentFile keeps them, and
        /// no more than the File menu lists. Whether they are still there is for SettleRecentFiles.
        /// </summary>
        private static IReadOnlyList<string> RecentFiles(JsonElement saved)
        {
            if (Value(saved, nameof(RecentFileList)) is not { ValueKind: JsonValueKind.Array } list)
                return null;
            JsonElement[] entries = list.EnumerateArray().ToArray();
            List<string> recentFiles = new();
            HashSet<string> seen = new(StringComparer.Ordinal); // the comparison NoteRecentFile uses
            for (int i = entries.Length - 1; i >= 0 && recentFiles.Count < MAX_RECENT_FILES; i--)
                if (JsonValueKind.String == entries[i].ValueKind && entries[i].GetString() is string path
                    && !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && seen.Add(path))
                    recentFiles.Add(path);
            recentFiles.Reverse();
            return recentFiles;
        }

        /// <summary>
        /// Takes off the recent files those the load found are no longer there, waiting for the answers no longer than a second from the
        /// load. A file whose disk has not answered by then, such as one on a server that cannot be reached, is kept, so the start is not
        /// held up; opening it then, if it has gone, takes it off the list. A file whose volume is not there is kept as well. Load applies
        /// the answers itself unless it is told not to, as the start-up's own load is; the start-up applies them just before the main
        /// window lists the files.
        /// </summary>
        internal void SettleRecentFiles()
        {
            Dictionary<string, Task<bool>> checks = recentFileChecks;
            if (null == checks)
                return;
            recentFileChecks = null;
            long remaining = RECENT_FILE_CHECK_MILLISECONDS - (Environment.TickCount64 - recentFileChecksBegan);
            try
            {
                Task.WaitAll(checks.Values.ToArray(), (int)Math.Clamp(remaining, 0, RECENT_FILE_CHECK_MILLISECONDS));
            }
            catch (AggregateException)
            {
                // A check that failed tells nothing, and its file is kept
            }
            RecentFileList = RecentFileList?.Where(path => !(checks.TryGetValue(path, out Task<bool> exists) && exists.IsCompletedSuccessfully && !exists.Result)).ToList();
        }

        /// <summary>
        /// False only for a file that its own volume says has gone. File.Exists is false at once for a drive letter that has no volume,
        /// such as a USB stick not plugged in or a drive that a login script maps later: that says nothing of the file, and the next
        /// save would forget it.
        /// </summary>
        private static bool IsThereOrItsVolumeIsNot(string path) => File.Exists(path) || !Directory.Exists(Path.GetPathRoot(path));

        /// <summary>
        /// True if the volume of a fully qualified path says it is there within the time the start-up's checks are given; a path that is
        /// not fully qualified has no volume to miss. A file that could not be opened leaves the recent files only when this is true: a
        /// volume that is not there, or has not answered, says nothing of the file.
        /// </summary>
        internal static bool VolumeIsThere(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                return true;
            Task<bool> there = Task.Run(() => Directory.Exists(Path.GetPathRoot(path)));
            return there.Wait(RECENT_FILE_CHECK_MILLISECONDS) && there.Result;
        }

        /// <summary>
        /// True if a worksheet can take the font: family;style;size as frmSpreadsheetGear reads it (Utilities.FontFromSaveString), with a
        /// style of the four FontStyle flags and a size from 1 to 409 points, the sizes Excel allows in the workbooks StatsDirect saves.
        /// </summary>
        private static bool IsUsableWorkbookFont(string font)
        {
            string[] parts = font.Split(';');
            return 3 == parts.Length && !string.IsNullOrWhiteSpace(parts[0])
                && int.TryParse(parts[1], out int style) && style >= 0 && style <= 15
                && FontDescriptor.TryParseSize(parts[2], out float size) && size >= 1f && size <= 409f;
        }

        // A saved value by the name Save gives the property, if the file has it
        private static JsonElement? Value(JsonElement saved, string propertyName)
            => saved.TryGetProperty(JsonNamingPolicy.CamelCase.ConvertName(propertyName), out JsonElement value) ? value : null;

        private static bool ReadBoolean(JsonElement saved, string propertyName, bool defaultValue)
            => Value(saved, propertyName) is { ValueKind: JsonValueKind.True or JsonValueKind.False } value ? value.GetBoolean() : defaultValue;

        private static int ReadInteger(JsonElement saved, string propertyName, int defaultValue, int minimum = int.MinValue, int maximum = int.MaxValue)
            => Value(saved, propertyName) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int number)
                && number >= minimum && number <= maximum ? number : defaultValue;

        private static double ReadNumber(JsonElement saved, string propertyName, double defaultValue, Func<double, bool> isUsable)
            => Value(saved, propertyName) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out double number)
                && double.IsFinite(number) && isUsable(number) ? number : defaultValue;

        private static string ReadText(JsonElement saved, string propertyName, string defaultValue, Func<string, bool> isUsable)
            => Value(saved, propertyName) is { ValueKind: JsonValueKind.String } value && value.GetString() is string text
                && isUsable(text) ? text : defaultValue;
    }
}
