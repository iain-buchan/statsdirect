# Runs the recipe behind Continue in R (StatsDirectUI/Propensity/analysis.R) with only what a saved report hands to it,
# for recipe.test.cjs: 81 weighting designs of the teaching data, and 11 inputs that the recipe must refuse.
#   Rscript --vanilla recipe-replay.R <lalonde.csv> <analysis.R>
args <- commandArgs(trailingOnly = TRUE)
cases <- read.csv(args[1], stringsAsFactors = FALSE)
stopifnot(nrow(cases) == 614, sum(cases$treat) == 185)
recipe <- args[2]
options(warn = 2)
emit <- function(label, x) {
  cat(paste(c(label, sprintf("%.17g", x)), collapse = "\t"), "\n", sep = "")
}
hex <- function(s) paste(format(charToRaw(enc2utf8(s))), collapse = "")
run <- function(env) {
  invisible(suppressMessages(capture.output(sys.source(recipe, envir = env))))
  env
}
fixture <- function(mode, population, stage) {
  env <- new.env(parent = globalenv())
  types <- c("linear", "linear", "factor", "factor", "factor", "linear", "linear")
  header <- c("Age (training)", "Education", "Race (training)", "Married",
              "No diploma", "Earnings 1974", "Earnings 1975")
  d <- data.frame(row = 2:615, treated = cases$treat, x1 = cases$age, x2 = cases$educ,
                  x3 = cases$race, x4 = as.character(cases$married),
                  x5 = as.character(cases$nodegree), x6 = cases$re74, x7 = cases$re75,
                  stringsAsFactors = FALSE)
  if (mode %in% c("quadratic", "squareInteraction")) types[1] <- "quadratic"
  if (mode %in% c("spline", "splineInteraction")) types[1] <- "spline"
  if (mode == "hostile") {
    header[3] <- "Race\"); stop('not data') #\n + \u00abname\u00bb"
    d$x3 <- c("NA", "Q\"); stop('injected') #\n", "Z\\`~`+\t#")[
      match(d$x3, c("black", "hispan", "white"))]
  }
  env$spec <- lapply(seq_along(header), function(i) {
    levels <- if (types[i] == "factor") sort(unique(d[[paste0("x", i)]]), method = "radix") else NULL
    list(key = paste0("x", i), name = header[i], kind = types[i], levels = levels)
  })
  env$target <- population
  env$includeEffect <- stage != "design"
  env$binary <- stage == "binary"
  env$interactionKeys <- switch(mode, product = c("x1", "x2"), squareInteraction = c("x1", "x4"),
                                  group = c("x1", "x3"), both = c("x3", "x4"),
                                  splineInteraction = c("x1", "x4"), hostile = c("x3", "x4"), NULL)
  if (stage != "design") d$outcome <- if (stage == "binary") as.numeric(cases$re78 > 0) else cases$re78
  env$d <- d
  env
}
pdf(NULL)
for (mode in c("linear", "quadratic", "spline", "product", "group", "both",
               "squareInteraction", "splineInteraction", "hostile")) {
  for (population in c("ATT", "ATE", "ATO")) for (stage in c("design", "continuous", "binary")) {
    e <- run(fixture(mode, population, stage))
    stopifnot(identical(e$scores$row, 2:615), identical(e$scores$treated, cases$treat))
    stopifnot("effect" %in% ls(e) == e$includeEffect, "regression" %in% ls(e) == e$includeEffect)
    if (!e$includeEffect) stopifnot(!"outcome" %in% names(e$d), !"y" %in% ls(e))
    stopifnot(!grepl("stop", paste(deparse(e$treatment_formula), collapse = "")))
    if (population == "ATT" && stage == "design") e$plot_design()
    cat("case", mode, population, stage, sep = "\t")
    cat("\n")
    emit("ps", e$ps)
    emit("weights", e$w)
    emit("diagnostics", as.numeric(t(e$diagnostics)))
    for (i in seq_len(nrow(e$balance))) emit(hex(e$balance$label[i]), unlist(e$balance[i,-1]))
    if (e$includeEffect) emit("effect", e$effect)
  }
}
invisible(dev.off())

reject <- function(change) {
  e <- fixture("linear", "ATT", "continuous")
  change(e)
  stopifnot(inherits(try(run(e), silent = TRUE), "try-error"))
}
reject(function(e) e$spec[[1]]$kind <- "linear + stop()")
reject(function(e) e$interactionKeys <- c("x1", "x1"))
reject(function(e) e$interactionKeys <- c("1", "stop()"))
reject(function(e) e$interactionKeys <- c(1, 2.5))
reject(function(e) e$spec[[3]]$levels <- c("blue", "red"))
reject(function(e) e$includeEffect <- NA)
reject(function(e) e$d$outcome <- NULL)
reject(function(e) e$binary <- TRUE)
reject(function(e) e$target <- "ACT")
reject(function(e) e$d$x1[1] <- Inf)
reject(function(e) e$d$treated[1] <- 2)
cat("rejections\t11\n")
