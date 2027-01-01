# Align preformatted report columns by their display width, including wide characters.
# Escape line breaks and tabs in worksheet names so one observation stays on one line.
sd_text <- function(x) {
  x <- as.character(x)
  x[is.na(x)] <- "*"
  control <- grepl("[[:cntrl:]]", x)
  x[control] <- encodeString(x[control], quote = "")
  x
}
sd_table <- function(...) {
  columns <- list(...)
  titles <- names(columns)
  stopifnot(length(columns) > 0L, !is.null(titles), all(nzchar(titles)),
            length(unique(lengths(columns))) == 1L)
  cells <- lapply(seq_along(columns), function(j) {
    values <- sd_text(c(titles[j], as.character(columns[[j]])))
    widths <- nchar(values, type = "width")
    pad <- strrep(" ", max(widths) - widths)
    if (j == 1L) paste0(values, pad) else paste0(pad, values)
  })
  cat(do.call(paste, c(cells, list(sep = "  "))), sep = "\n")
}
