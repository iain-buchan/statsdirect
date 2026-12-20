# The StatsDirect R session file (.sdrsession), version 1

One file that StatsDirect for Windows and StatsDirect for Mac both write and read. It holds an R window's session so that it can be
opened again later, or on the other platform: the Script, what the Console showed with its charts, R's variables, the worksheet data
the Script reads, and the names of the packages that were attached. Opening a session shows all of this again in a fresh R and **runs
nothing**. The AI Assist conversation and the packages themselves are not in the file.

The Windows reader and writer are `RSessionFile.cs` beside this file. Test files for both readers are in
`tests/InteractiveRWindows/SessionFiles` (`fixtures.json` lists them and says which open and why each of the others is refused).

## Container

A ZIP archive. Entry names are UTF-8, relative, with forward slashes. A reader decides by `format` and `version` in `session.json`
only, never by the application's version, which differs between the platforms.

| Entry | Holds |
|---|---|
| `session.json` | The manifest (below). |
| `script.R` | The Script, UTF-8 without BOM. Writers write LF or CRLF; readers accept both. |
| `console.json` | What the Console showed (below). |
| `charts/0001.svg`, `charts/0002.svg`, ... | The charts, SVG (`image/svg+xml`) or PNG (`image/png`), numbered in the Console's order. |
| `workspace.RData` | R's variables, absent when the manifest's `workspace` is null. |
| `script.worksheet-data.csv` | The worksheet data the Script reads, UTF-8 without BOM, absent when the manifest's `data` is null. |

The manifest names the script, console, workspace and data entries, and a reader takes them by those names. Entries a reader does not
know are ignored.

## session.json

```json
{
  "format": "statsdirect-r-session",
  "version": 1,
  "savedUtc": "2026-12-20T12:00:00Z",
  "app": { "platform": "windows", "version": "5.4.10" },
  "title": "analysis",
  "r": { "version": "4.6.2", "packages": ["splines", "stats", "graphics", "grDevices", "utils", "datasets", "methods", "base"] },
  "script": "script.R",
  "console": "console.json",
  "workspace": "workspace.RData",
  "data": null
}
```

- `app.platform` is `windows` or `mac`; `app.version` is that application's own version.
- `r.packages` is what `.packages()` gave when the session was saved: the attached packages, newest first. A reader keeps the names
  that match `^[A-Za-z][A-Za-z0-9.]{0,99}$` and drops any other.
- `workspace` is null when R was not running, or ran each command on its own (the Rscript fallback on Windows). `data` is null when the
  Script reads no worksheet data file (always, when the Mac wrote the session: its scripts carry their data in their own text).
- Properties a reader does not know are ignored.

## console.json

`{ "entries": [ ... ] }`, at most 500 entries, in the order the Console showed them. Each entry has a `type`:

| `type` | Other properties |
|---|---|
| `input` | `prompt` (for example `"> "`), `text`: a command as it was shown. A question R asked and the answer typed are one input entry whose `prompt` is R's question. |
| `output` | `stream` (`stdout` or `stderr`), `text`. |
| `notice` | `text`: a line StatsDirect itself showed. |
| `chart` | `entry` (the chart's entry name), `mime`, `label`. Each chart appears once, as it last was. |

Any entry may carry `run`, a number shared by a command and what it produced. Entries of a type a reader does not know are left out.

## The worksheet data path

When `data` is not null, `script.R` begins (after any `#!` line) with the line

```
# StatsDirect worksheet data: script.worksheet-data.csv
```

and every string literal in its code that named the data file holds the bare entry name, so that the reader line is

```r
worksheet_data <- utils::read.csv(file("script.worksheet-data.csv", encoding = "native.enc"), ...)
```

On opening, each platform writes the CSV to a place of its own, puts that real path into those literals and leaves the marker line out
of the editor. On saving a session it writes the bare name and the marker line back. No path of the computer that saved a session is
in the file.

## R's variables

Saved by R itself, from an idle R, with

```r
base::save(list = base::ls(base::globalenv(), all.names = TRUE), file = <workspace.RData>, envir = base::globalenv(), version = 3)
```

Each platform keeps helper objects of its own out of the global environment. A session is saved only while R is idle at its prompt, or
not running (then `workspace` is null). While R is busy or waiting for an answer nothing is written, and the Console says

> R is busy or is waiting for an answer. Finish or stop that command first.

## Opening

1. The archive is checked (Refusals, below), then the Script and the Console are shown: commands, output, notices and charts as they
   were, followed by the notice `Saved R session of <date>. Nothing was run again.`
2. In a fresh R, the packages of `r.packages` that are not attached already are attached, oldest first (the list in reverse). A package
   that is not installed is left, and the Console says which were.
3. The variables are loaded with `base::load(<workspace.RData>, envir = base::globalenv())`.

A chart is only ever shown as a picture, so a script or an outside reference inside an SVG never runs or loads.

### Variables from elsewhere

Loading R variables can run code. Each platform keeps, for each user, the SHA-256 of every session file it has written; a file with
one of those hashes opens with its variables. For any other file that has a workspace the user is asked first:

- Title: `Load this session's R variables?`
- Text: `This R session was not saved by StatsDirect on this computer. Saved R variables can contain code that runs when they are loaded. Load them only if you trust where the file came from.`
- Buttons: `Load Variables`, `Open Without Variables` (the default), `Cancel`.

Open Without Variables shows the Script and the Console and attaches the packages; the Console then says
`R's variables were not loaded, as you chose.`

## Refusals

A reader refuses the whole file, writing nothing, when:

- it is not a ZIP archive, has no `session.json`, its `format` is not `statsdirect-r-session`, or its `version` is not a whole number
  of 1 or more (`This file is not a StatsDirect R session.`); a `version` given as text, such as `"1"`, is not a number;
- its `version` is above 1 (`This R session was saved by a newer StatsDirect.`);
- any entry's name is absolute, has a `..` or `.` part, a backslash, a colon or a control character, a part ending in a dot or a
  space, or is longer than 240 characters (a folder's own entry, ending in `/`, is allowed and ignored);
- any entry is encrypted, or is a symbolic link;
- two entries have the same name, compared without regard to case;
- the script, the console record or a chart the console record names is missing; a chart's `mime` is not SVG or PNG;
- an entry is larger than its limit, counted in the bytes actually read, whatever size the archive states.

Limits: `session.json` 1 MiB; `script.R` 8 MiB; `console.json` 24 MiB and 500 entries; a chart 20 MiB; `workspace.RData` 2 GiB; the
data CSV 2 GiB. A reader never extracts an entry under the name the archive gives it: it reads the entries it wants and writes them
under names of its own.

## Saving and closing

- File > Save R Session and File > Save R Session As write the file. Save, in a window whose title shows a session file, saves the
  session; in a window that shows an R file it saves the R file.
- A session file whose variables the window's R does not hold (it was opened without them, they could not be loaded, or R has
  stopped) is not replaced without asking: Save R Session then asks for a name, as Save R Session As does.
- An unsaved session is temporary: it goes when its window closes. Closing a window, or quitting, asks about a session only when it
  holds work of the user's own: the Script was changed (typing in the Console adds to it), AI Assist code ran in the window, or the
  window was opened on code an assistant wrote and the user ran it. A window that only ran a script StatsDirect itself wrote closes
  without a question. Quitting asks once for each such window, and Cancel in any of them stops the quit.
- The question: title `Save this R session?`, text `The Script, the Console's output and charts, and R's variables are kept only if
  you save the session.`, buttons `Save`, `Don't Save`, `Cancel`.
