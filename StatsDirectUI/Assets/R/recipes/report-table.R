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

# Use the report's normal precision, except when it would conceal a nonzero
# quantity or turn a ratio into exactly one. Never round the fitted object.
sd_number <- function(x, display = x) {
  text <- formatC(display, digits = 6, format = "f", drop0trailing = TRUE)
  small <- is.finite(x) & x != 0 & text %in% c("0", "-0")
  text[small] <- sprintf("%.7g", x[small])
  text[is.na(x)] <- "*"
  text
}
sd_ratio <- function(x, format_value = sd_number) {
  text <- format_value(x)
  near <- is.finite(x) & x != 1 & text == "1"
  text[near] <- sprintf("%.17g", x[near])
  text
}
sd_interval <- function(lo, hi, format_value = sd_number) {
  a <- sd_ratio(lo, format_value)
  b <- sd_ratio(hi, format_value)
  narrow <- is.finite(lo) & is.finite(hi) & lo != hi & a == b
  a[narrow] <- sprintf("%.17g", lo[narrow])
  b[narrow] <- sprintf("%.17g", hi[narrow])
  ifelse(is.na(lo) | is.na(hi), "*", paste(a, "to", b))
}
