# Windows WebView2 report integration checks

24 October 2026 review fixes: **479 full WebReports checks and 126 focused notebook checks pass** against the Debug build, the clipboard sections included. The new checks cover a result's help topic through the notebook and back, the exporter's own notes dropped on import (so 1,000 sections reopen), a preformatted block's blank line written as a character reference, media elements and URL attributes sanitised, a non-date run stamp kept to its comment line in the R script, worksheet text over Excel's cell limit, too-deep nesting, a general notebook of another kernel and two inputs under one held key refused clearly, and named refusal reasons. `validate-notebook.py` also requires that no report cell carries a blank line.

24 October 2026 notebook opening: **449 full WebReports checks and 100 focused notebook checks pass**, including export coverage, with STATSDIRECT_SKIP_CLIPBOARD=1. The Release build passes with zero errors and the existing NU1701 warnings. `NotebookImport.cs` and `NotebookImportData.cs` cover current cells and R edits taking precedence over archived metadata, added notes and saved outputs, typed embedded data and Continue in R without the original workbook, sanitized Markdown/HTML and isolated SVG attachments, HTML save/reopen, and refusals for unsupported kernels, malformed records, missing attachments and incomplete datasets. `--notebook-only` now runs both export and import checks.

24 October 2026 notebook export: **406 checks pass** in the full report suite with `STATSDIRECT_SKIP_CLIPBOARD=1`; the separate focused run passes **57 checks**. The Release application builds with zero errors and the existing NU1701 warnings. Standard nbformat validation, nbconvert HTML rendering and independent execution of the exported R replay pass. No installer was rebuilt.

Jupyter notebook export coverage: `Notebook.cs` and `NotebookData.cs` cover report order and edits, lists and literal text, tables and attached SVG/PNG charts (including a chart inside a table), nbformat 4.5 cells, original run records and engine versions, complete typed datasets, workbook identity and verification, repeated inputs, missing recipes, and refusals for incomplete or changed data. The exported R cell is also run independently in installed R; export itself leaves every code cell unexecuted.

Run the focused checks after building the application:

```powershell
dotnet run --project tests/WebReports -c Release -p:StatsDirectBin=C:\path\to\app -- C:\path\to\test-artifacts --notebook-only
python tests/WebReports/validate-notebook.py C:\path\to\test-artifacts\review.ipynb --html C:\path\to\test-artifacts\review-rendered.html
```

The optional Python check requires `nbformat`, `nbconvert` and `beautifulsoup4`. It validates the notebook schema, R kernel and unexecuted code, then uses nbconvert and BeautifulSoup to check that original report tables and self-contained images survive HTML rendering. It derives expectations from report cells rather than particular fixture labels or cell counts, and never executes notebook code. The native fixture also writes `notebook-replay.R`, its output and a PDF for inspection.

17 October 2026 image-decoding readiness: **347 checks pass** with
`STATSDIRECT_SKIP_CLIPBOARD=1`. Save Chart PNG contains real engine drawing
pixels at a positive displayed size. Twelve distinct, uncached SVGs retain
their expected pixels through both Save PNG and native/Office clipboard
preparation. Both shared raster paths await decoding before drawing; export
retains its existing timeout. The eight JavaScript tests also pass. The Mac
hosted-CI blank-PNG failure has not been reproduced locally on Windows.

16 October 2026 shared SVG import/paste correction: **298 checks pass** with
`STATSDIRECT_SKIP_CLIPBOARD=1` (five native clipboard checks skipped).
`SvgImportIsolation.cs` reproduces the prior duplicate-definition failure, then
checks actual rendered glyph colours and clipping geometry for repeated charts,
including local SVG identifiers containing `=`. Import, typed multi-chart paste,
undo/redo and HTML reopening retain separate chart definitions; external drawing
resources remain excluded. The six-chart DOCX contains six separate SVG drawings
and PNG fallback references, and PDF export leaves the editable report unchanged.
The three shared source files match Mac commit `d1494f2ac214f04bd8252f17c6c232be60612ae8`.
The Windows release build and all **105 WindowsShell checks** also pass.
Run only these SVG checks by adding `--svg-import-only` after the output directory.

16 October 2026 RTF startup regression: **275 checks pass** with
`STATSDIRECT_SKIP_CLIPBOARD=1` (five native clipboard checks skipped).
`LegacyReports.cs` runs first in a fresh process, before any spreadsheet importer
can register legacy code pages. The unchanged importer reproduced Barry's exact
`RtfPipe.TextEncoding` initializer error: Windows-1252 was unavailable. With the
fix, Windows-1252 accented text, Unicode, Windows-1251 Cyrillic, table contents,
WMF/EMF/binary charts, raster pictures and damaged-chart placeholders all pass.
The compiled-application File > Open and HTML roundtrip are checked separately by
WindowsShell. No installer was rebuilt.

14 October 2026 Report AI/offline-maths parity: **260 checks pass** with
`STATSDIRECT_SKIP_CLIPBOARD=1`. The five native clipboard assertions are explicitly
skipped; exact browser selection is still checked. The shared renderer retains
streaming/selection and crash recovery, rejects unfinished code actions, and
validates completed code actions against native message/block identifiers.
The report toolbar verifies Help → AI → R order and actual native AI dispatch.
The Learning harness additionally exercises RTF import and Report AI snapshots.
No installer or release version was built or changed.

13 October 2026 selection/copy follow-up: **258 checks pass**. Script AI already
preserves exact selected text at paragraph boundaries in Windows WebView2.
Additional cases exercise Chromium's actual Copy command and Windows clipboard
text after streaming and completion, including backwards, paragraph-end and
mixed-format selections. No Script AI production change was needed for this
follow-up. The helper temporarily preserves/restores the previous clipboard.

13 October 2026 AI-to-R follow-up: **252 checks pass**, including the originating
message and R-block identifiers on Open in R, so native export can restore the
correct data context for an older reply. Stale clicks from another conversation
are rejected. All streaming/crash-recovery checks pass.

13 October 2026 release fixes: **250 checks pass**. New conversation regressions
cover selection within a streamed paragraph, backwards selections, selections
across inline formatting, paused following while selected and resumed following
after deselection. A real Chromium renderer crash is induced only in the test
profile; closing/reopening replaces the WebView, restores the latest history and
partial reply, reapplies security settings and restores code actions exactly once.

12 October 2026 catch-up: **217 native checks, 23 installed Office checks and eight shared JavaScript tests pass**. `Alignment.cs` covers default-left SVG/raster charts, single-picture alignment/state, text and mixed selections, resize anchors, cancellation, undo/redo, responsive HTML reopening, explicit incoming stylesheet alignment (including report wrappers), private SVG/public PNG clipboard round trips, and Word drawing paragraphs. `Charts.cs` also checks standalone SVG output without report margins. Installed Word verifies both exported DOCX files and the right-aligned clipboard fallback. `verify-alignment.py` renders `chart-alignment.pdf`, checks all four coloured picture positions and writes a PNG for visual review. Print excludes focused editing outlines. The Release build passes with existing NU1701. Shared source provenance and Windows importer/default adaptations are recorded in `ReportEditor/chart-alignment-port.md`.

Run `python tests/WebReports/verify-alignment.py C:\path\to\test-artifacts` with pypdfium2, Pillow and numpy after the native suite. The native, Office and PDF checks use synthetic fixtures; no installer or clean-machine acceptance was performed.

12 October 2026: **173 checks pass** with the single document toolbar. `Toolbar.cs` verifies common command order, selection and undo through More, one-row layout at narrow widths, keyboard opening/dismissal, native Save/Find dispatch and contextual Help/R. Existing report formatting, chart, clipboard, HTML/DOCX/PDF export and reopen checks pass with the host toolbar assets. `single-toolbar-wide.png` and `single-toolbar-narrow.png` provide visual evidence. The shared editor pin and bundles are unchanged; this run did not repeat physical Office paste or installer acceptance tests.

Current validation, 10 October 2026: **110 native checks and 18 installed Office checks pass** with WebView2 as the only report editor. The checks assert no DevExpress assembly references and no retired RichEdit/RTF renderer types; `Retirement.cs` covers encoded multiline warnings, conversion of R chart files to embedded PNG and read-only chart previews. The older RTF comparison checks below describe the migration history; they have been replaced with checks of the established HTML template roles.

`Interoperability.cs` covers stylesheet-dependent cell formatting, four distinct borders, merged cells, Excel numeric/text hints, physical chart size, resizing and export without modifying report content or revision. The invariant comparison excludes editor selection controls. Reopening editable HTML retains the same resolved styles. The fixture writes `office-clipboard.cfhtml` and `office-export.html/.docx/.pdf`.

With desktop Word and Excel installed, run the actual clipboard/import checks:

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -STA -File tests/WebReports/OfficeInterop.ps1 -Artifacts C:\path\to\test-artifacts
```

This uses new hidden Office instances and temporary documents and restores the previous clipboard immediately after each paste. Add `-SavePasteArtifacts` to write `excel-paste.xlsx` and `word-paste.docx`; Word's automated Save As blocked during one repeat, so this optional artifact step is separate from the assertions. The checks cover editable tables, numeric values, text identifiers, formula-like labels, merged cells, fonts, borders, and four-by-two-inch charts. They also open the exported DOCX in Word. At 240 DPI, they exposed Office shrinking CSS-pixel font sizes and the Mac image-size adjustment shrinking charts on Windows; the clipboard adapter now preserves their point sizes. This does not cover other Office versions or PowerPoint.

The Release application, MSI and offline setup bundle build successfully (existing NU1701 and intentional ICE61 warnings). MSI inspection found no DevExpress payload or blank RTF template, and confirmed the WebView2 prerequisite and upgrade-removal entries. Extracting the bundle confirmed its signed Microsoft WebView2 standalone installer, .NET runtime and MSI; the WebView2 package is per-machine and permanent, with `/silent /install`. No installation or upgrade was run on this development PC; a clean-machine/upgrade acceptance test remains necessary before release.

Manual checks of the rebuilt app confirmed File > New Report opens the HTML editor, its File menu contains Save, Save As, Open HTML and Word/PDF exports, and exiting with a data workbook and an empty report closes normally. The separate ReportRendering suite (5), Descriptive suite (137) and ChiSquare suite (462) pass. The application's definition check reports 277 operations with zero failures; its two nonempty embedded operation tests pass.

Build StatsDirect, then run from the repository root (supply `StatsDirectBin` for an isolated build):

```powershell
dotnet run --project tests/WebReports -c Release -p:StatsDirectBin=C:\path\to\app -- C:\path\to\test-artifacts
node --test ReportEditor/upstream/Report/clipboard.test.mjs ReportEditor/upstream/Report/fonts.test.mjs ReportEditor/upstream/Report/legacy-layout.test.mjs ReportEditor/upstream/Report/metafile.test.mjs
```

Requires Windows, .NET 10 Desktop and the WebView2 Runtime. The harness uses an off-screen native form and an isolated browser profile inside the artifact directory. It leaves the user's reports untouched. Native copy checks temporarily use the clipboard and restore its contents unless another application changes it meanwhile. Browser input tests dispatch native Chromium mouse events through its test protocol; they do not move the desktop mouse.

Coverage includes the editor startup, text formatting, append without losing edits, undo/redo, merged-table and SVG clipboard payloads, CF_HTML Unicode byte offsets, cut/paste transactions and SVG identifier remapping, Windows Ctrl-drag copying, cross-section drag moves and atomic undo, editable HTML round trips and context metadata, Word XML/merged tables/vector charts with raster fallbacks, native PDF export, sanitization, restricted host access, Ctrl+S and reload protection. The paired-t help example is calculated by the production builtin and rendered with the production HTML/SVG renderer before being displayed in WebView2.

`edited-report.html`, `edited-report.docx`, `edited-report.pdf`, `editor.png` and `engine-example.png` are written for inspection. The tests check export structure and browser rendering; they do not constitute a visual comparison in Word/PowerPoint, a physical print test or a complete manual acceptance of MDI closing and dialogs.

Verified on Windows on 10 October 2026: 82 native WebView2 checks passed; the six upstream JavaScript tests passed previously. Presentation checks cover a wide viewport's left margin, Arial 10pt text and headings, physical chart width, all seven RTF result colours, user overrides, Office clipboard styling, fresh DOCX export before import, export without mutation, and HTML reopening. `standard-style.html`, `standard-style.docx` and `standard-style.png` provide evidence. The latest rerun used cached dependencies after NuGet's vulnerability feed was unavailable (NU1900).

The same 82 checks pass with editing enabled by default. Startup verifies that formatting controls are available without an Edit report toggle, new analysis output is editable immediately, and a saved report reopens editable with no modification recorded merely from opening it. The shared editor's internal reading-mode guard is still checked, although Windows no longer exposes a reading/editing toggle.

The ribbon icon update also passed the 82 checks. Visual review covered the report's SVG toolbar and native command symbols rendered at 100%, 150%, 200% and 300%, plus disabled symbols. The native toolbar was checked in the full app at this machine's display scale; this is not a multi-monitor transition test.

The template-style update passed 95 native checks on 10 October 2026, plus the separate ReportRendering checks. `TemplateStyles.cs` checks every non-chart text run in newly generated paired-t output (including the PEFR label) and renders a shared Creole style fixture through the HTML and reference RTF renderers. It checks heading/body/table/monospace sizes, regular underlined table headers, left alignment, absence of cell and table borders/shading, Excel numeric/text hints, DOCX run styles, and HTML save/reopen. Deliberate user cell font/size/colour/shading changes survive Office copying, Word export and reopening. The HTML, DOCX, clipboard and screenshot artifacts have the `template-styles`/`template-clipboard` prefixes. The browser screenshot was visually reviewed; Office payload/XML checks are not a manual paste-and-layout test in Word or Excel. Release build retained only NU1701; the cached test restore still reports NU1900 for its unavailable vulnerability feed.

The prototype Release build previously passed, with only the existing PresentationFramework NU1701 compatibility warning. The existing ReportRendering, Parametric (142 checks), Agreement (3,458 checks) and Definitions (277 definitions) suites also passed against the prototype build. Testing found and corrected a DOCX wrapper issue which flattened tables; export now uses the shared component's supported document structure. Browser screenshots were inspected.

The Arial update also checks both RTF renderers, production SVG font families, saved font descriptors with point units, and legacy unitless descriptors. The harness now seeds only its own in-memory chart preferences to avoid first-run writes to the user's settings; the settings file hash was unchanged by the verified run.

The toolbar cleanup passed the earlier 50 checks. The recent-operations selector and duplicate native toolbar row are removed. The later File-menu update removes the contextual Report dropdown entirely. Manual checks on 10 October 2026 confirmed File > Save As creates a separate editable HTML report, File > Save updates that file without a dialog, and switching to RichEdit and back restores each document's commands without duplicates. The Release build passed with the existing NU1701 warning. Menu actions are posted until after dropdown dismissal: this corrected a WinForms collection-modified exception encountered when invoking Save As directly from the merged menu's Click event. The browser harness does not exercise MDI menu integration.

The typing cases use real key events, with letters typed slowly and fast. Each set runs with all the others and can run alone: `TypingAfterDeletion.cs` (`--typing-only`), where whole results were and in an empty report; `TypingBoundaries.cs` (`--typing-boundaries`), accents, AltGr, compositions, paste, drag and Shift+Return, at the edges of charts and elsewhere, clicks anywhere on the page, keys with a chart selected, and a report without any text; `Metadata.cs` (`--typing-metadata`), the title, record and chart of each section after such edits, through Undo, Redo and saved HTML and notebooks; `ClickHistory.cs` (`--click-history`), keys straight after a click on a chart, a new result while a chart is selected, and keys with the focus on a chart or on its resize control; `ClickExports.cs` (`--click-exports`), clicks and typing beside charts in copied, saved and printed reports, and that the typing cursor is not printed; `ClickRare.cs` (`--click-rare`), Return and text without a key at a chart inside a line of text, the Down arrow at a chart that ends the report, and text without a key in a report of charts alone. `ClickMouse.cs` (`--click-mouse`) runs alone, in a larger window: selecting, dragging, links, cells, the scroll bar and the wheel at three zooms.

`Deletion.cs` adds 32 checks for ordinary text deletion, mouse-selected SVG and keyboard-focused raster deletion, adjacent-caret chart deletion, result-heading and Shift-click group selection, Ctrl+A, partial selections spanning results, merged-table structure, empty results, reading mode and toolbar-input guards. Native Chromium Delete/Backspace and Ctrl+Z/Ctrl+Y events verify a single chronological history for text edits and structural deletion. Checks also cover result metadata/order restoration, preservation of later engine output, clearing redo after a new edit, and save/reopen after deletion. Separate removal buttons and the removal-only undo control are verified absent; `deleted-result.html` records the round trip.
