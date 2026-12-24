# Scores that are equal in theory (recipe.test.cjs writes the designs with the page's pairs): the recipe behind Continue in R
# must make the same pairs, although the last digits of its fitted scores differ from the page's.
#   Rscript --vanilla recipe-ties.R <analysis.R> <designs.txt>
args <- commandArgs(TRUE)
fields <- strsplit(readLines(args[2]), "\t", fixed = TRUE)
split <- function(x) strsplit(x, ",", fixed = TRUE)[[1]]
differ <- character()
counted <- c(designs = 0L, pairs = 0L, refused = 0L)
for (f in fields) {   # name, order, caliper, treated, the covariates (kind=values), then the page's pairs of rows or "refused"
  covariates <- strsplit(split(gsub(",", ";", f[5], fixed = TRUE)), "|", fixed = TRUE)[[1]]
  covariates <- strsplit(covariates, "=", fixed = TRUE)
  d <- data.frame(treated = as.integer(split(f[4])))
  spec <- list()
  for (k in seq_along(covariates)) {
    values <- strsplit(covariates[[k]][2], ";", fixed = TRUE)[[1]]
    factor <- covariates[[k]][1] == "factor"
    d[[paste0("x", k)]] <- if (factor) values else as.numeric(values)
    spec[[k]] <- list(key = paste0("x", k), name = paste("X", k), kind = covariates[[k]][1],
                      levels = if (factor) sort(unique(values), method = "radix") else NULL)
  }
  e <- list2env(list(d = d, spec = spec, target = "ATT", interactionKeys = NULL, binary = FALSE, reportedMatch = NULL,
                     matching = list(order = f[2], caliper = if (f[3] == "none") NULL else as.numeric(f[3])),
                     includeEffect = FALSE), parent = globalenv())
  made <- tryCatch({
    invisible(capture.output(suppressMessages(sys.source(args[1], envir = e))))
    paste(paste(e$tr, e$co, sep = "-"), collapse = ",")
  }, error = function(x) if (grepl("no usable width", conditionMessage(x), fixed = TRUE)) "refused" else conditionMessage(x))
  counted <- counted + c(1L, if (made == "refused") c(0L, 1L) else c(length(split(made)), 0L))
  if (made != f[6]) differ <- c(differ, f[1])
}
if (length(differ)) cat("other pairs than the page:", length(differ), "designs:", paste(unique(differ), collapse = ", "), "\n")
cat(counted[["designs"]], "designs with scores equal in theory,", counted[["pairs"]], "pairs,", counted[["refused"]], "calipers refused,", length(differ), "differ\n")
