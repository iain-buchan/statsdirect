# The reference for propensity matching: MatchIt's released package on its own teaching data, for matching.test.cjs.
# Its output is recorded in fixtures/matching-reference.txt (without the "ps" lines), so that the comparison runs where
# MatchIt is not installed.  Results go to standard output; nothing is written to disk.
#   Rscript --vanilla matching-reference.R <lalonde.csv> <R library that holds MatchIt>
args <- commandArgs(trailingOnly = TRUE)
.libPaths(c(normalizePath(args[2]), .Library), include.site = FALSE)
library(MatchIt)
data(lalonde, package = "MatchIt")
options(digits = 17, warn = 1)
emit <- function(key, x) {
    if (is.numeric(x)) x <- sprintf("%.17g", x)
    cat(key, paste(x, collapse = ","), sep = "\t")
    cat("\n")
}
emit("version", c(R.version.string, as.character(packageVersion("MatchIt"))))
# Confirm the public workbook fixture is the same sample in the same row order.
csv <- read.csv(args[1], row.names = 1)
csv$race <- factor(csv$race)
stopifnot(identical(rownames(csv), rownames(lalonde)),
          isTRUE(all.equal(csv, lalonde, check.attributes = FALSE, tolerance = 1e-13)))
matches <- function(m, d) {
    z <- m$match.matrix
    used <- which(!is.na(z[, 1]))
    i <- match(rownames(z)[used], rownames(d))
    j <- match(z[used, 1], rownames(d))
    emit("treated", i - 1)
    emit("control", j - 1)
    emit("inclusion", unname(m$weights))
    if (!is.null(m$caliper)) emit("width", unname(m$caliper))
    list(i = i, j = j)
}
effect <- function(label, y, z) {
    t <- y[z$i]
    c <- y[z$j]
    f <- t.test(t, c, paired = TRUE)
    emit(label, c(mean(t), mean(c), unname(f$estimate), f$stderr, f$conf.int, sum(t != c)))
}
for (kind in c("linear", "quadratic", "spline", "interaction")) {
    formula <- switch(kind,
       linear = treat ~ age + educ + race + married + nodegree + re74 + re75,
       quadratic = treat ~ age + I(age^2) + educ + race + married + nodegree + re74 + re75,
       spline = treat ~ splines::ns(age, 3) + educ + race + married + nodegree + re74 + re75,
       interaction = treat ~ age * educ + race + married + nodegree + re74 + re75)
    for (order in c("largest", "data")) for (k in c(0, .2, .05)) {
        emit("case", c(kind, order, as.character(k)))
        cal <- if (k == 0) NULL else k
        link <- if (k == 0) "logit" else "linear.logit"
        fit <- matchit(formula, data = lalonde, method = "nearest", distance = "glm",
                       link = link, estimand = "ATT", replace = FALSE, ratio = 1,
                       m.order = order, caliper = cal, std.caliper = TRUE)
        p <- if (is.null(cal)) fit$distance else plogis(fit$distance)
        emit("ps", unname(p))
        z <- matches(fit, lalonde)
        effect("continuous", lalonde$re78, z)
        effect("binary", as.integer(lalonde$re78 > 0), z)
        # Complementary rows for 0-valued categories are derived from the
        # corresponding MatchIt 1-valued summaries without refitting.
        summary_fit <- summary(fit, standardize = TRUE, pair.dist = FALSE,
                               addlvariables = ~ age + I(age < 25) + I(age * educ))
        for (key in c("age", "I(age < 25)TRUE", "educ", "raceblack", "racehispan",
                    "racewhite", "married", "nodegree", "re74", "re75",
                    if (kind == "quadratic") "I(age^2)",
                    if (kind == "interaction") "I(age * educ)")) {
            emit(key, c(summary_fit$sum.all[key, 1:3], summary_fit$sum.matched[key, 1:3]))
        }
    }
}

# Interleaved exact ties, with both surplus controls and surplus treated people.
for (kind in c("ties", "shortage")) {
    d <- data.frame(x = c(1,3,1,1,1,2,2,2,3,3,1,3,3,2,2,1,1,3,2,3),
                    treat = c(0,1,0,1,1,0,1,0,1,1,0,0,0,0,1,0,0,0,0,1))
    if (kind == "shortage") d$treat <- 1L - d$treat
    for (order in c("largest", "data")) for (k in c(0,.2)) {
        emit("case", c(kind, order, as.character(k)))
        fit <- suppressWarnings(matchit(treat ~ x, data = d, method="nearest", m.order = order,
                    link = if (k == 0) "logit" else "linear.logit",
                    caliper = if (k == 0) NULL else k, replace = FALSE))
        emit("a", d$treat)
        emit("x", d$x)
        matches(fit, d)
    }
}
# Repeated profiles in random worksheet orders. Refit the logistic model in
# MatchIt and in the application rather than supplying either set of scores.
for (seed in 1:15) {
    set.seed(seed)
    x <- sample(1:12, 70, replace=TRUE)
    d <- data.frame(treat = rbinom(70, 1, plogis(-1.8 + .185 * x)), x=x)
    for (order in c("largest", "data")) for (k in c(0,.2)) {
        emit("case", c(paste0("synthetic",seed), order, as.character(k)))
        fit <- suppressWarnings(matchit(treat ~ x, data = d, method="nearest", m.order = order,
                    link = if (k == 0) "logit" else "linear.logit",
                    caliper = if (k == 0) NULL else k, replace = FALSE))
        emit("a", d$treat)
        emit("x", d$x)
        matches(fit, d)
    }
}
# Critical values including the largest supported sample and two-pair limit.
for (n in c(2,3,4,5,6,11,20,53,121,500,1000,4999,25000))
    emit("critical", c(n, qt(.975,n-1)))
