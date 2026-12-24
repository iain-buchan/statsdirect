# The recipe behind Continue in R (StatsDirectUI/Propensity/analysis.R), matched designs, for recipe.test.cjs: its pairs,
# inclusion, balance and paired contrasts for 24 designs of the teaching data against MatchIt's results as recorded in
# fixtures/matching-reference.txt.  The recipe is given the design only, never the pairs, so it has to find them itself.
# With a fourth argument naming an R library that holds MatchIt, MatchIt is run as well: its pairs must equal the record,
# and 120 samples with tied scores and exact caliper boundaries are compared with it directly.
#   Rscript --vanilla recipe-matching.R <lalonde.csv> <analysis.R> <matching-reference.txt> [R library that holds MatchIt]
args <- commandArgs(trailingOnly = TRUE)
lalonde <- read.csv(args[1], row.names = 1, stringsAsFactors = FALSE)
lalonde$race <- factor(lalonde$race)
stopifnot(nrow(lalonde) == 614L, sum(lalonde$treat) == 185L, !anyNA(lalonde))
lesson <- args[2]
live <- length(args) >= 4
if (live) {
  .libPaths(c(normalizePath(args[4]), .Library), include.site = FALSE)
  library(MatchIt)
}
options(warn = 2)

# MatchIt's recorded pairs (numbered from zero in the record) and inclusion indicators, by design.
recorded <- list()
key <- NULL
for (line in readLines(args[3])) {
  part <- strsplit(line, "\t", fixed = TRUE)[[1]]
  if (part[1] == "case") {
    key <- part[2]
    recorded[[key]] <- list()
  } else if (!is.null(key) && part[1] %in% c("treated", "control", "inclusion"))
    recorded[[key]][[part[1]]] <- as.integer(strsplit(part[2], ",", fixed = TRUE)[[1]])
}

pdf(NULL)
run <- function(e) {
  invisible(suppressMessages(capture.output(sys.source(lesson, envir = e))))
  e
}
fixture <- function(kind, priority, caliper, stage) {
  e <- new.env(parent = globalenv())
  e$d <- with(lalonde, data.frame(row = c(3:42, 44:617), treated = treat, x1 = age, x2 = educ,
                                  x3 = as.character(race), x4 = as.character(married),
                                  x5 = as.character(nodegree), x6 = re74, x7 = re75))
  e$spec <- Map(function(key, name, type, values) list(key = key, name = name, kind = type,
      levels = if (type == "factor") sort(unique(values), method = "radix") else NULL),
      paste0("x", 1:7), c("Age (training)", "Education", "Race", "Married", "No diploma", "1974", "1975"),
      c(if (kind == "interaction") "linear" else kind, "linear", rep("factor", 3), "linear", "linear"),
      e$d[3:9])
  e$target <- "ATT"
  e$binary <- stage == "binary"
  e$includeEffect <- stage != "design"
  if (e$includeEffect) e$d$outcome <- if (e$binary) as.numeric(lalonde$re78 > 0) else lalonde$re78
  e$interactionKeys <- if (kind == "interaction") c("x1", "x2") else NULL
  e$matching <- list(order = priority, caliper = caliper)
  run(e)
}
ns <- 0L
pairs <- 0L
for (kind in c("linear", "quadratic", "spline", "interaction")) {
  formula <- switch(kind, linear = treat ~ age + educ + race + married + nodegree + re74 + re75,
       quadratic = treat ~ age + I(age^2) + educ + race + married + nodegree + re74 + re75,
       spline = treat ~ splines::ns(age, 3) + educ + race + married + nodegree + re74 + re75,
       interaction = treat ~ age * educ + race + married + nodegree + re74 + re75)
  for (priority in c("largest", "data")) for (width in list(NULL, 0.2, 0.05)) {
    record <- recorded[[paste(kind, priority, if (is.null(width)) "0" else as.character(width), sep = ",")]]
    stopifnot(!is.null(record), length(record$treated) == length(record$control), length(record$inclusion) == 614L)
    i <- record$treated + 1L
    j <- record$control + 1L
    if (live) {
      ref <- matchit(formula, data = lalonde, method = "nearest", distance = "glm",
          link = if (is.null(width)) "logit" else "linear.logit", m.order = priority, estimand = "ATT",
          replace = FALSE, ratio = 1, caliper = width, std.caliper = TRUE)
      z <- ref$match.matrix
      included <- which(!is.na(z[, 1]))
      stopifnot(identical(i, match(rownames(z)[included], rownames(lalonde))),
                identical(j, match(z[included, 1], rownames(lalonde))),
                all(ref$weights == record$inclusion))
    }
    pairs <- pairs + length(i)
    for (stage in c("design", "continuous", "binary")) {
      e <- fixture(kind, priority, width, stage)
      stopifnot(identical(i, e$tr), identical(j, e$co),
          identical(e$matched_pairs$treated_row, e$d$row[i]),
          identical(e$matched_pairs$control_row, e$d$row[j]),
          all(record$inclusion == e$w), all(e$scores$pair[i] == e$scores$pair[j]),
          all(is.na(e$scores$pair[e$w == 0])), !anyDuplicated(c(i, j)))
      if (stage != "design") {
        y <- e$d$outcome
        oracle <- t.test(y[i], y[j], paired = TRUE)
        expected <- c(mean(y[i]), mean(y[j]), oracle$estimate, oracle$stderr, oracle$conf.int)
        stopifnot(max(abs(e$effect - expected)) < 1e-8)
      } else stopifnot(!exists("effect", e, inherits = FALSE), !"outcome" %in% names(e$d))
      for (b in seq_along(e$checks)) {
        v <- e$checks[[b]]$value
        p <- mean(v[e$a])
        scale <- if (e$checks[[b]]$indicator) sqrt(p * (1 - p)) else sd(v[e$a])
        expected <- c(p, mean(v[!e$a]), mean(v[i]), mean(v[j]),
              (p - mean(v[!e$a])) / scale, (mean(v[i]) - mean(v[j])) / scale)
        stopifnot(max(abs(unlist(e$balance[b, -1]) - expected)) < 1e-8)
      }
      ns <- ns + 1L
      if (kind == "linear" && stage == "design") e$plot_design()
    }
  }
}
invisible(dev.off())
tied <- 0L
if (live) {
  # Tied scores, no reuse and caliper boundaries, with the distances given to both.
  nearest <- e$nearest
  for (priority in c("data", "largest")) {
    for (trial in 1:30) {
      set.seed(trial)
      a <- as.logical(sample(rep(c(0L, 1L), c(44, 26))))
      distance <- sample(1:12, 70, replace = TRUE) / 16
      d <- data.frame(treat = as.integer(a), x = distance)
      for (width in c(.0625, Inf)) {
        ref <- matchit(treat ~ x, data = d, method = "nearest", m.order = priority, distance = distance,
                       caliper = if (is.finite(width)) width else NULL, std.caliper = FALSE)
        z <- ref$match.matrix
        ix <- !is.na(z[, 1])
        m <- nearest(a, distance, priority, width)
        stopifnot(identical(m$treated, as.integer(rownames(z)[ix])), identical(m$control, as.integer(z[ix, 1])))
        tied <- tied + 1L
      }
    }
  }
}
cat(ns, "R replays passed,", pairs, "pairs across 24 LaLonde designs equal MatchIt's;",
    if (live) paste(tied, "tied-score samples equal MatchIt", as.character(packageVersion("MatchIt")), "run afresh")
    else "MatchIt as recorded", "\n")
