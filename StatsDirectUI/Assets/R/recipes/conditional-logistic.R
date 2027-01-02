# StatsDirect recipe: Conditional logistic regression of matched sets, as the help shows it in R.
# From the help's R code (regression_and_correlation/conditional_logistic.htm); the data and settings above come from the run.
# data: stratum = stratum, case = case-control, predictors... = predictors
# settings: confidence = gamma

if (length(stratum) != length(case) || any(lengths(predictors) != length(case)))
  stop("Matched-set identifiers, case indicators and predictors must have equal lengths.")
lowbwt <- as.data.frame(predictors, optional = TRUE)
sd_own <- tail(make.unique(c(names(lowbwt), "PAIRID", "LBWT")), 2)
lowbwt[sd_own] <- list(stratum, case)
# Conditional logistic regression: the StatsDirect help example (Hosmer and Lemeshow
# 1989, low birth weight in 56 matched pairs) in R. The data are the test workbook's
# Regression worksheet columns PAIRID, LBWT, RACE, LWT, SMOKE, PTD, HT and UI.

# R's conditional logistic regression is in the survival package, which comes with
# R: the strata are the matched pairs. The last place of the widest odds ratio
# limits depends on where the iterations stop, in R as in StatsDirect
if (!requireNamespace("survival", quietly = TRUE)) install.packages("survival", repos = "https://cloud.r-project.org")
library(survival)
sd_terms <- encodeString(names(predictors), quote = "`")
sd_terms[names(predictors) == "."] <- "I(`.`)"
# Apply complete-case selection before removing flat terms. Only variation inside
# matched sets containing both cases and controls can inform the coefficients.
# Subtracting a set-specific constant leaves every conditional odds ratio intact.
sd_rows <- complete.cases(lowbwt)
lowbwt <- lowbwt[sd_rows, , drop = FALSE]
sd_sets <- split(seq_len(nrow(lowbwt)), match(stratum[sd_rows], unique(stratum[sd_rows])))
sd_both <- vapply(sd_sets, function(i) length(unique(lowbwt[[sd_own[2]]][i])) > 1L, logical(1))
if (!any(sd_both)) stop("At least one complete stratum must contain both a case and a control.")
sd_groups <- sd_sets[sd_both]
sd_start <- rep(NA_integer_, nrow(lowbwt))
for (i in sd_groups) sd_start[i] <- i[1L]
for (name in names(predictors)) {
  z <- lowbwt[[name]]
  lowbwt[[name]] <- ifelse(is.na(sd_start), 0, z - z[sd_start])
}
sd_flat <- vapply(lowbwt[names(predictors)], function(v) all(v == 0), logical(1))
# The exact solver squares centred observations and returns a covariance matrix.
# Keep ordinary units for fit. For extreme units, fit on rescaled differences
# and let summary.coxph convert coefficients and SEs back after taking square roots.
sd_unit <- vapply(lowbwt[names(predictors)[!sd_flat]], function(v) {
  size <- max(abs(v))
  if (!is.finite(size)) stop("Rescale the predictor to keep within-set differences finite.")
  if (size < 1e-100 || size > 1e100) max(size, .Machine$double.xmin) else 1
}, numeric(1))
for (name in names(sd_unit)) lowbwt[[name]] <- lowbwt[[name]] / sd_unit[[name]]
# A predictor may vary within sets but be determined by preceding predictors.
sd_kept <- seq_along(sd_unit)
if (length(sd_unit) > 1) {
  sd_qr <- qr(as.matrix(lowbwt[names(sd_unit)]), tol = 1e-6)
  sd_kept <- sort(sd_qr$pivot[seq_len(sd_qr$rank)])
  sd_unit <- sd_unit[sd_kept]
}
model <- reformulate(c(sd_terms[!sd_flat][sd_kept],
                       paste0("strata(", encodeString(sd_own[1], quote = "`"), ")")), as.name(sd_own[2]))
sd_warned <- FALSE
fit <- withCallingHandlers(clogit(model, data = lowbwt), warning = function(w) sd_warned <<- TRUE)
if (!all(sd_flat)) {
  sd_summary <- summary(fit, conf.int = confidence, scale = unname(1 / sd_unit))
  if (!nzchar(sd_unavailable) && !sd_unstable) {
    # Older saved reports did not record separation. A predictor cannot
    # have a finite estimate if all discordant pairs favour one direction.
    lost <- rep(FALSE, length(predictors))
    for (j in which(!sd_flat)[sd_kept]) {
      v <- lowbwt[[j]]
      limits <- vapply(sd_groups, function(i) {
        ill <- lowbwt[[sd_own[2]]][i] == 1
        z <- v[i]
        c(min(z[ill]) - max(z[!ill]), max(z[ill]) - min(z[!ill]))
      }, numeric(2))
      lost[j] <- all(limits[1, ] >= 0) || all(limits[2, ] <= 0)
    }
    if (any(lost)) {
      sd_unavailable <- paste0(as.integer(lost), collapse = "")
      cat("Warning: separation detected in the matched sets. Coefficients may be infinite for ",
          paste(sd_text(names(predictors)[lost]), collapse = ", "), ". Affected estimates and tests are unavailable.\n", sep = "")
    }
    # A named separating term need not explain a failure to converge.
    # Other terms can separate jointly even if each changes direction.
    if (sd_warned) {
      sd_unstable <- TRUE
      cat("Warning: R reported a problem fitting the conditional logistic model. Estimates and tests are unavailable.\n")
    }
  }
  if (!nzchar(sd_unavailable) && !sd_unstable) print(sd_summary)
}

# The report's lines to 6 places. The deviance is -2 times the log likelihood, the
# likelihood ratio chi-square compares it with the model of no predictors (whose
# log likelihood is -56 log 2 for 56 pairs), and McFadden's pseudo R-square is 1
# minus the ratio of the two log likelihoods
six <- function(x) {
  if (!is.finite(x)) return("*")
  if (x != 0 && (abs(x) < 1e-6 || abs(x) >= 1e12)) return(formatC(x, digits = 6, format = "e"))
  formatC(x, digits = 6, format = "f", drop0trailing = TRUE)
}
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
ll <- tail(fit$loglik, 1)
ll0 <- fit$loglik[1]
if (sd_unstable) ll <- ll0 <- NA_real_
cat("\nConditional logistic regression\n")
cat("Deviance (-2 log likelihood) =", six(-2 * ll), "\n")
cat("Deviance (likelihood ratio) chi-square =", six(2 * (ll - ll0)), " ",
    pv(if (all(sd_flat)) NA else pchisq(2 * (ll - ll0), sum(!is.na(coef(fit))), lower.tail = FALSE)), "\n")
cat("Pseudo (McFadden) R-square =", six(1 - ll / ll0), "\n")
# Preserve the positions of nonconstant predictors in both output tables.
# A dependent column has no estimate and consumes no degree of freedom.
sd_align <- function(table) {
  terms <- names(predictors)[!sd_flat]
  if (length(terms) == length(sd_kept)) return(table)
  full <- matrix(NA_real_, length(terms), ncol(table), dimnames = list(terms, colnames(table)))
  full[sd_kept, ] <- table
  full
}
s <- if (!all(sd_flat)) sd_align(sd_summary$coefficients)
lab <- rownames(s)
estimated <- if (!all(sd_flat)) which(!is.na(s[, "coef"]))
# The saved mask has one position per original predictor. The aligned tables
# retain aliased predictors, omitting only those constant within sets.
held <- rep(FALSE, length(predictors))
if (nzchar(sd_unavailable) || sd_unstable) {
  held <- strsplit(sd_unavailable, "", fixed = TRUE)[[1L]] != "0"
  if (sd_unstable || length(held) != length(predictors)) held <- rep(TRUE, length(predictors))
  if (!all(sd_flat)) s[held[!sd_flat], ] <- NA_real_
}
if (length(estimated)) {
  sd_table(Label = lab[estimated], "Parameter estimate" = vapply(s[estimated, "coef"], six, character(1)),
           "Standard error" = vapply(s[estimated, "se(coef)"], six, character(1)),
           z = vapply(s[estimated, "z"], six, character(1)), P = vapply(s[estimated, "Pr(>|z|)"], pv, character(1)))
}
for (name in c(names(predictors)[sd_flat], setdiff(lab, lab[estimated]))) cat(sd_text(name), "* error: drop this variable *\n")
ci <- if (!all(sd_flat)) sd_align(sd_summary$conf.int)
if (!all(sd_flat)) ci[held[!sd_flat], ] <- NA_real_
if (length(estimated)) {
  odds_text <- function(x) vapply(x, six, character(1))
  columns <- list(Label = lab[estimated], "Odds ratio" = sd_ratio(ci[estimated, 1], odds_text),
                  CI = sd_interval(ci[estimated, 3], ci[estimated, 4], odds_text))
  names(columns)[3] <- paste0(100 * confidence, "% confidence interval")
  do.call(sd_table, columns)
} else {
  cat("No estimable odds ratios. ", 100 * confidence, "% confidence intervals unavailable.\n", sep = "")
}
