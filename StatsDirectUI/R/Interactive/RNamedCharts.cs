#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StatsDirect.R.Interactive;

/// <summary>
/// Keep the user's working directory and file devices. Record the actual device and copy its
/// file at dev.off in the producing R process. A later diff of a shared folder cannot say
/// which run created a file, and another run may already have overwritten it by then.
/// </summary>
internal static class RNamedCharts
{
    internal static string Hooks(string workingDirectory, string outputDirectory, bool native)
    {
        string working = JsonSerializer.Serialize(workingDirectory.Replace('\\', '/'));
        string output = JsonSerializer.Serialize(outputDirectory.Replace('\\', '/'));
        // The native console already traces dev.off for the display list. Its existing
        // after-close callback also notifies the named device tracker.
        string traceClose = native ? "" :
            "trace('dev.off', exit=quote(invisible(try(base::getOption('.statsdirect.files')$closed(which), silent=TRUE))), where=where, print=FALSE)";
        return $$"""
        local({
          files <- new.env(parent=emptyenv())
          input <- normalizePath({{working}}, winslash='/', mustWork=TRUE)
          output <- {{output}}
          devices <- new.env(parent=emptyenv())
          files$opened <- function(path, previous) {
            if (grDevices::dev.cur() == previous) return(invisible(NULL))
            if (!is.character(path) || length(path) != 1L || is.na(path)) return(invisible(NULL))
            if (!identical(normalizePath(dirname(path), winslash='/', mustWork=TRUE), input)) return(invisible(NULL))
            key <- as.character(as.integer(grDevices::dev.cur()))
            devices[[key]] <- list(path=file.path(input, basename(path)), pages=0L)
          }
          # Count real pages of devices with a %03d-style filename, never files left by
          # a previous run with the same stem. Panels in a multi-panel figure share a page.
          markPage <- function(grid) {
            key <- as.character(as.integer(grDevices::dev.cur()))
            if (!is.null(devices[[key]]) && (grid || isTRUE(graphics::par('page'))))
              devices[[key]]$pages <- devices[[key]]$pages + 1L
          }
          setHook('before.plot.new', function() markPage(FALSE), 'append')
          setHook('before.grid.newpage', function() markPage(TRUE), 'append')
          capture <- function(path) {
            if (!file.exists(path) || dir.exists(path)) return(invisible(NULL))
            copy <- tempfile('closed-', tmpdir=output)
            if (file.copy(path, copy)) {
              con <- file(file.path(output, 'closed.tsv'), open='ab')
              on.exit(close(con))
              writeLines(enc2utf8(paste(basename(copy), basename(path), sep='\t')), con, useBytes=TRUE)
            }
          }
          files$closed <- function(which) {
            if (length(which) != 1L || is.na(which) || which %in% grDevices::dev.list()) return(invisible(NULL))
            key <- as.character(as.integer(which))
            saved <- devices[[key]]
            if (is.null(saved)) return(invisible(NULL))
            rm(list=key, envir=devices)
            name <- basename(saved$path)
            if (grepl('^[^%]*%0?[0-9]{0,2}d[^%]*$', name))
              for (page in seq_len(saved$pages)) capture(file.path(input, sprintf(name, page)))
            else capture(saved$path)
          }
          options(.statsdirect.files=files)
          suppressMessages(for (where in list(asNamespace('grDevices'), as.environment('package:grDevices'))) {
            for (device in c('svg','png','jpeg','bmp','tiff','pdf')) {
              opening <- quote(.statsdirectPrevious <- grDevices::dev.cur())
              opened <- if (device=='pdf') quote(invisible(try(base::getOption('.statsdirect.files')$opened(file, .statsdirectPrevious), silent=TRUE))) else
                quote(invisible(try(base::getOption('.statsdirect.files')$opened(filename, .statsdirectPrevious), silent=TRUE)))
              trace(device, tracer=opening, exit=opened, where=where, print=FALSE)
            }
            {{traceClose}}
          })
        }, envir=new.env(parent=baseenv()))
        """;
    }

    internal static long Position(string folder)
    {
        var file = new FileInfo(Path.Combine(folder, "closed.tsv"));
        return file.Exists ? file.Length : 0;
    }

    internal static IEnumerable<(string Name, string Copy)> Read(string folder, long start)
    {
        string index = Path.Combine(folder, "closed.tsv");
        if (!File.Exists(index)) yield break;
        using var stream = File.OpenRead(index);
        stream.Position = start;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is string line)
        {
            string[] pair = line.Split('\t');
            if (pair.Length != 2 || !Regex.IsMatch(pair[0], @"\Aclosed-[0-9a-fA-F]+\z") ||
                pair[1].Length == 0 || Path.GetFileName(pair[1]) != pair[1]) continue;
            string copy = Path.Combine(folder, pair[0]);
            if (File.Exists(copy)) yield return (pair[1], copy);
        }
    }
}
