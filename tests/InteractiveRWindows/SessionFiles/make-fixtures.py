"""Writes the R session test files beside this script: one that opens and one for each refusal (fixtures.json lists them).
Run with Python 3 and R: python -I make-fixtures.py "C:/Program Files/R/R-4.6.2/bin/Rscript.exe"
Both readers, Windows and Mac, are checked against these files; the format is in StatsDirectUI/R/Interactive/R-SESSION-FILE.md."""
import io, json, os, struct, subprocess, sys, tempfile, zipfile

here = os.path.dirname(os.path.abspath(__file__))
rscript = sys.argv[1]
FIXED = (2026, 12, 20, 12, 0, 0)

with tempfile.TemporaryDirectory() as work:
    rdata = os.path.join(work, "workspace.RData").replace("\\", "/")
    subprocess.run([rscript, "--vanilla", "-e",
        'x <- 42; label <- "caf\\u00e9"; .hidden <- TRUE; save(list = ls(globalenv(), all.names = TRUE), file = "%s", envir = globalenv(), version = 3)' % rdata],
        check=True)
    WORKSPACE = open(rdata, "rb").read()

SCRIPT = ('# StatsDirect worksheet data: script.worksheet-data.csv\n'
          'worksheet_data <- utils::read.csv(file("script.worksheet-data.csv", encoding = "native.enc"), check.names = FALSE)\n'
          'x <- 41 + 1\n'
          'label <- "caf\u00e9"\n'
          'plot(worksheet_data$dose, worksheet_data$response)\n')
DATA = 'dose,response\n1,2.5\n2,3.5\n3,5.25\n'
SVG = ('<?xml version="1.0" encoding="UTF-8"?>\n<svg xmlns="http://www.w3.org/2000/svg" width="120pt" height="80pt" viewBox="0 0 120 80">'
       '<rect width="120" height="80" fill="#ffffff"/><circle cx="30" cy="50" r="4"/><circle cx="60" cy="40" r="4"/><circle cx="90" cy="20" r="4"/></svg>\n')
CONSOLE = {"entries": [
    {"type": "input", "prompt": "> ", "text": "x <- 41 + 1", "run": 1},
    {"type": "input", "prompt": "> ", "text": "cat('SESSION_X=', x, '\\n')", "run": 2},
    {"type": "output", "stream": "stdout", "text": "SESSION_X= 42 \n", "run": 2},
    {"type": "input", "prompt": "> ", "text": "warning('caf\u00e9 warning')", "run": 3},
    {"type": "output", "stream": "stderr", "text": "Warning message:\ncaf\u00e9 warning \n", "run": 3},
    {"type": "notice", "text": "A notice the Console showed."},
    {"type": "input", "prompt": "> ", "text": "plot(worksheet_data$dose, worksheet_data$response)", "run": 4},
    {"type": "chart", "entry": "charts/0001.svg", "mime": "image/svg+xml", "label": "R plot 1", "run": 4},
    {"type": "a-kind-from-the-future", "text": "left out by a version 1 reader"}]}

def manifest(**changes):
    m = {"format": "statsdirect-r-session", "version": 1, "savedUtc": "2026-12-20T12:00:00Z",
         "app": {"platform": "windows", "version": "5.5.0"}, "title": "valid",
         "r": {"version": "4.6.2", "packages": ["splines", "stats", "graphics", "grDevices", "utils", "datasets", "methods", "base", "not a package name"]},
         "script": "script.R", "console": "console.json", "workspace": "workspace.RData", "data": "script.worksheet-data.csv",
         "a-property-from-the-future": True}
    m.update(changes)
    return m

def entries(m=None, console=None, extra=(), leave_out=()):
    items = [("session.json", json.dumps(m or manifest(), indent=2).encode("utf-8")),
             ("script.R", SCRIPT.encode("utf-8")),
             ("console.json", json.dumps(console or CONSOLE, ensure_ascii=False).encode("utf-8")),
             ("charts/0001.svg", SVG.encode("utf-8")),
             ("workspace.RData", WORKSPACE),
             ("script.worksheet-data.csv", DATA.encode("utf-8")),
             ("an-entry-from-the-future.txt", b"ignored by a version 1 reader")]
    return [i for i in items if i[0] not in leave_out] + list(extra)

def write(name, items, link=None, encrypt=None):
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w", zipfile.ZIP_DEFLATED) as z:
        for entry, data in items:
            info = zipfile.ZipInfo("placeholder", FIXED)
            info.filename = entry            # as given: zipfile would turn a backslash into a slash on Windows
            info.compress_type = zipfile.ZIP_STORED if entry == encrypt else zipfile.ZIP_DEFLATED
            info.create_system = 3
            info.external_attr = ((0o120777 if entry == link else 0o100644) << 16)
            import warnings
            with warnings.catch_warnings():
                warnings.simplefilter("ignore")  # two entries of one name are wanted in one file
                z.writestr(info, data)
    raw = bytearray(buffer.getvalue())
    if encrypt:  # the "encrypted" bit of the entry's general purpose flags, in its local header and in the central directory
        needle = encrypt.encode("utf-8")
        at = 0
        while True:
            at = raw.find(b"PK\x03\x04", at)
            if at < 0: break
            n = struct.unpack_from("<H", raw, at + 26)[0]
            if raw[at + 30:at + 30 + n] == needle: raw[at + 6] |= 1
            at += 4
        at = 0
        while True:
            at = raw.find(b"PK\x01\x02", at)
            if at < 0: break
            n = struct.unpack_from("<H", raw, at + 28)[0]
            if raw[at + 46:at + 46 + n] == needle: raw[at + 8] |= 1
            at += 4
    open(os.path.join(here, name), "wb").write(raw)

long_console = {"entries": [{"type": "output", "stream": "stdout", "text": "line %d\n" % i} for i in range(501)]}
bad_chart = {"entries": [{"type": "chart", "entry": "charts/0001.svg", "mime": "text/html", "label": "not a picture"}]}
FILES = [
    ("valid.sdrsession", "opens", entries(), {}),
    ("valid-no-variables-no-data.sdrsession", "opens", entries(manifest(workspace=None, data=None, title="no variables"), leave_out=("workspace.RData", "script.worksheet-data.csv")), {}),
    ("refused-newer-version.sdrsession", "newer-version", entries(manifest(version=2)), {}),
    ("refused-not-a-session.sdrsession", "not-a-session", entries(manifest(format="another-format")), {}),
    ("refused-version-not-a-number.sdrsession", "not-a-session", entries(manifest(version="1")), {}),
    ("refused-no-manifest.sdrsession", "not-a-session", entries(leave_out=("session.json",)), {}),
    ("refused-absolute-path.sdrsession", "unsafe-name", entries(extra=[("/tmp/absolute.txt", b"x")]), {}),
    ("refused-parent-folder.sdrsession", "unsafe-name", entries(extra=[("charts/../../outside.txt", b"x")]), {}),
    ("refused-backslash.sdrsession", "unsafe-name", entries(extra=[("charts\\0002.svg", b"x")]), {}),
    ("refused-drive-letter.sdrsession", "unsafe-name", entries(extra=[("C:/outside.txt", b"x")]), {}),
    ("refused-encrypted-entry.sdrsession", "encrypted", entries(), {"encrypt": "workspace.RData"}),
    ("refused-link.sdrsession", "link", entries(), {"link": "charts/0001.svg"}),
    ("refused-same-name.sdrsession", "same-name", entries(extra=[("script.R", b"q()\n")]), {}),
    ("refused-same-name-other-case.sdrsession", "same-name", entries(extra=[("SCRIPT.R", b"q()\n")]), {}),
    ("refused-script-missing.sdrsession", "entry-missing", entries(leave_out=("script.R",)), {}),
    ("refused-chart-missing.sdrsession", "entry-missing", entries(leave_out=("charts/0001.svg",)), {}),
    ("refused-console-too-long.sdrsession", "too-large", entries(console=long_console), {}),
    ("refused-chart-kind.sdrsession", "chart-kind", entries(console=bad_chart), {}),
]
for name, result, items, how in FILES: write(name, items, **how)
json.dump({"about": "R session test files for the Windows and Mac readers; made by make-fixtures.py. valid.sdrsession holds x = 42, label = \"caf\u00e9\" and .hidden = TRUE, "
           "a Script that reads script.worksheet-data.csv by its bare name (3 rows), 8 Console entries a version 1 reader keeps (4 commands, 2 outputs, 1 notice, 1 chart) and one it leaves out.",
           "files": [{"file": name, "result": "opens" if result == "opens" else "refused", **({} if result == "opens" else {"reason": result})} for name, result, _, _ in FILES]},
          open(os.path.join(here, "fixtures.json"), "w", encoding="utf-8", newline="\n"), indent=2, ensure_ascii=False)
print("wrote", len(FILES), "files")
