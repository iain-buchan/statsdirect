# Graphical Model Designer checks

The causal diagram editor (Graphics > Graphical Model Designer), its diagram files, which are exchanged with StatsDirect for Mac,
and the diagrams that StatsDirect 5.4.14 to 5.4.16 saved inside workbooks: they are read, shown and kept, and never written
from the editor.

## Graph engine

```powershell
node tests/GraphicalModels/graph.test.cjs --exhaustive
```

Runs `StatsDirectUI/GraphicalModels/graph.js` against the design cases (`fixtures/design-cases.json`), an independent
check of every diagram of five variables, and answers recorded from DAGitty (`fixtures/dagitty-oracle.json`). It needs
no browser and no licence.

## Native checks

One mode per run, given as the program's only argument:

```powershell
dotnet run --project tests/GraphicalModels -c Release -- editor
```

| Mode | What it covers |
|---|---|
| `validation` | The rules for a diagram and for a workbook's library of diagrams. No window. |
| `package` | The workbook part that holds the diagrams, as StatsDirect and Excel write it. No window. |
| `embedding` | Diagrams and their hidden names in a workbook, through an inserted column. No window. |
| `report-rules` | What a report takes from the editor: the picture, element by element, and the item's words. No window. |
| `editor` (the default) | The editor page in the real main window, with a workbook; and the headings of the columns selected in the worksheet, listed when the Graphics command is chosen and at Refresh. |
| `tab` | The editor as a tab of the main window, with the full width of the workspace: one tab, Help in the page's own toolbar, Save, Save As, Close and Print in the File menu, Undo and Redo, the question when the tab or StatsDirect closes with unsaved diagram changes, and a workbook's diagram opening in a tab behind its workbook. |
| `files` | A diagram as a file of its own: Save diagram asking for a name the first time and then saving to the same file, Save As, Ctrl+S and Ctrl+Shift+S, Export SVG, Open diagram, File > Open of a diagram file with its refusals, and that the page is told file names only. |
| `report` | Add to report: the item in a real report, a second item beside it, the refusals, and the report saved as Word, HTML and PDF. With `STATSDIRECT_GM_KEEP_REPORT` set to a folder, the three saved files are kept there. |
| `links` | The columns that a diagram is linked to: found again by themselves when a diagram is opened from a report or a file, when columns move, a worksheet or workbook is renamed, or another workbook is in front; and what is said when a column is gone or the workbook is not open. |
| `interop` | Diagram files exchanged with the Mac, in both directions. |
| `book-mac`, `book-return`, `book-suite` | Workbooks that hold diagrams, made on the Mac and on Windows: the diagrams open with their links, follow renamed sheets and moved columns, and are kept as they were when the workbook is saved. A changed diagram is saved as a file. |
| `book-switch` | Several diagrams in one workbook, and looking at each in turn. |
| `book-export` | A save to another format is refused; one worksheet saved as an RDS file leaves the diagrams alone. |
| `book-excel`, `book-excelmac` | Workbooks saved by Excel for Windows and by Excel for Mac, and saved again by StatsDirect. |

## Editor page in a browser

```powershell
$env:STATSDIRECT_PLAYWRIGHT_PATH = '<folder of the playwright-core package>'
node tests/GraphicalModels/editor.page.cjs
node tests/GraphicalModels/report.page.cjs
```

The two page tests put the four editor files together as the application does and drive the page in the installed
Microsoft Edge, with a mock host in place of StatsDirect. They cover what the native modes do not reach: dragging,
time order, groups, the guide, narrow windows, long and non-ASCII headings, late answers from the host, a listing of
selected columns, the diagrams of a workbook with links that follow moved columns, what the page sends for a report item, what the main window's File menu asks
of the page, the layout at the widths a tab can have, and what the page shows in print. Without `STATSDIRECT_PLAYWRIGHT_PATH` they say SKIP and pass, as
`Learning/authored-build.test.mjs` does. `STATSDIRECT_GM_SHOTS` names a folder for screenshots of the editor page test and of the page in print.

The window modes run the real main window off screen, with the scratch profile of `tests/TestUserDataIsolation.cs`.
Every fixture is synthetic. The Excel fixtures were saved by desktop Excel; the author name in them was replaced.
