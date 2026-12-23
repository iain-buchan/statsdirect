# Graphical models checks

The causal diagram editor (Graphics > Graphical models), its diagrams saved in workbooks, the diagram files exchanged
with StatsDirect for Mac, and workbooks saved by Excel.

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
| `editor` (the default) | The editor page in the real main window, with a workbook. |
| `tab` | The editor as a tab of the main window, with the full width of the workspace: one tab, Help in the page's own toolbar, Save, Save As, Close and Print in the File menu, Undo and Redo, the question when the tab or StatsDirect closes with unsaved diagram changes, and a workbook's diagram opening in a tab behind its workbook. `STATSDIRECT_GM_PICTURES` names a folder for pictures of the window. |
| `report` | Add to report: the item in a real report, a second item beside it, the refusals, and the report saved as Word, HTML and PDF. With `STATSDIRECT_GM_KEEP_REPORT` set to a folder, the three saved files are kept there. |
| `interop` | Diagram files exchanged with the Mac, in both directions. |
| `book-generate`, `book-mac`, `book-return`, `book-suite`, `book-changed` | Workbooks with diagrams: made here, made on the Mac, returned, edited and saved again. |
| `book-switch` | Several diagrams in one workbook, and switching between them. |
| `book-export` | A save to another format is refused; one worksheet saved as an RDS file leaves the diagrams alone. |
| `book-unsaved` | Save in workbook for a workbook with no file yet: what the editor shows behind the Save As dialog, the dialog cancelled and then answered. |
| `book-excel`, `book-excelmac` | Workbooks saved by Excel for Windows and by Excel for Mac. |
| `book-file` | A local check where a desktop Excel is installed: the workbook named by `STATSDIRECT_GM_BOOK`, one that this build wrote and Excel then saved, opens with its diagram, is saved again and reopens. `STATSDIRECT_GM_EXPECT_A2` names the value that Excel put in Study!A2. With `STATSDIRECT_GM_KEEP` set to a file name, `book-generate` keeps a copy of the workbook it wrote, for Excel to open. |

## Editor page in a browser

```powershell
$env:STATSDIRECT_PLAYWRIGHT_PATH = '<folder of the playwright-core package>'
node tests/GraphicalModels/editor.page.cjs
node tests/GraphicalModels/switch.page.cjs
node tests/GraphicalModels/report.page.cjs
```

The three page tests put the four editor files together as the application does and drive the page in the installed
Microsoft Edge, with a mock host in place of StatsDirect. They cover what the native modes do not reach: dragging,
time order, groups, the guide, narrow windows, long and non-ASCII headings, late answers from the host, switching
between diagrams while edits are unsaved, what the page sends for a report item, what the main window's File menu asks
of the page, the layout at the widths a tab can have, and what the page shows in print. Without `STATSDIRECT_PLAYWRIGHT_PATH` they say SKIP and pass, as
`Learning/authored-build.test.mjs` does. `STATSDIRECT_GM_SHOTS` names a folder for screenshots of the editor page test and of the page in print.

The window modes run the real main window off screen, with the scratch profile of `tests/TestUserDataIsolation.cs`.
Every fixture is synthetic. The Excel fixtures were saved by desktop Excel; the author name in them was replaced.
