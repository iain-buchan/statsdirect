# StatsDirect recipe: Cox proportional hazards regression, as the help shows it in R.
# From the help's R code (survival_analysis/cox_regression.htm); the data and settings above come from the run.
# data: time = times, censor = events, predictors... = predictors, stratum = strata
# settings: confidence = gamma
# hand-edited: a confidence level of 0% or 100% is taken as 95%, as the report takes it

# Cox (proportional hazards) regression: the StatsDirect help example (Armitage and
# Berry 1994, survival in days of lymphoma patients by stage of disease; the test
# workbook's Survival worksheet columns Stage group, Time and Censor) in R
if (!requireNamespace("survival", quietly = TRUE)) install.packages("survival", repos = "https://cloud.r-project.org")
library(survival)

# R's standard model. The report handles tied event times by Breslow's
# approximation, so ties = "breslow" is given (R's default is Efron's method, which
# gives b = 0.961322 here). The report's z and P are the Wald test of each
# coefficient, its deviance chi-square is R's likelihood ratio test, and its hazard
# ratio and selected confidence limits are exp(coef) and Wald limits.
if (!exists("confidence") || is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95
sd_data <- as.data.frame(predictors, optional = TRUE)
# A code above 1 stands for that number of events, each with a record of its own
sd_record <- rep(seq_along(censor), ifelse(is.na(censor), 1, pmax(1, round(censor))))
sd_data <- sd_data[sd_record, , drop = FALSE]
time <- time[sd_record]
censor <- pmin(1, pmax(0, censor[sd_record]))
if (!is.null(stratum)) stratum <- stratum[sd_record]
sd_own <- tail(make.unique(c(names(sd_data), "time", "censor", "sd_stratum")), 3)
sd_data[sd_own] <- list(time, censor, if (is.null(stratum)) rep(1, length(time)) else stratum)
sd_terms <- encodeString(names(predictors), quote = "`")
sd_terms[names(predictors) == "."] <- "I(`.`)"
# Only contrasts within risk sets inform this model. In each stratum all later
# risk sets are subsets of the one at its first event. Remove redundant columns
# there in the order selected, keeping the same complete subjects for the fit.
sd_rows <- complete.cases(sd_data)
sd_sets <- split(which(sd_rows), sd_data[[sd_own[3]]][sd_rows])
sd_x <- matrix(0, nrow(sd_data), length(predictors))
for (rows in sd_sets) {
  events <- rows[censor[rows] == 1]
  if (!length(events)) next
  risk <- rows[time[rows] >= min(time[events])]
  values <- as.matrix(sd_data[risk, names(predictors), drop = FALSE])
  sd_x[risk, ] <- sweep(values, 2, values[1, ], "-")
}
sd_qr <- qr(sd_x, tol = 1e-6)
sd_kept <- sort(sd_qr$pivot[seq_len(sd_qr$rank)])
if (length(sd_kept) < length(predictors)) {
  cat("Dropped predictors with no independent variation in risk sets:",
      paste(names(predictors)[!seq_along(predictors) %in% sd_kept], collapse = ", "), "\n")
  sd_data <- sd_data[sd_rows, , drop = FALSE]
}
model <- reformulate(c(if (length(sd_kept)) sd_terms[sd_kept] else "1",
                       if (!is.null(stratum)) paste0("strata(", encodeString(sd_own[3], quote = "`"), ")")),
                     response = call("Surv", as.name(sd_own[1]), as.name(sd_own[2])))
# A separated term can have a finite-looking coefficient at the final
# iteration. Use the report's original positions, even for repeated titles.
# For older records with no mask, do not print estimates after a fit warning.
sd_cox_warned <- FALSE
fit <- withCallingHandlers(eval(bquote(coxph(.(model), data = sd_data, ties = "breslow"))),
  warning = function(w) sd_cox_warned <<- TRUE)
sd_held <- rep(FALSE, length(predictors))
if (exists("sd_unavailable", inherits = FALSE) && nzchar(sd_unavailable)) {
  sd_held <- strsplit(sd_unavailable, "", fixed = TRUE)[[1L]] != "0"
  if (length(sd_held) != length(predictors) || sd_unavailable == "all")
    sd_held <- rep(TRUE, length(predictors))
} else if (sd_cox_warned) {
  sd_held[] <- TRUE
  cat("Warning: R reported a problem fitting the Cox model. Coefficient estimates and predictions are unavailable.\n")
}
if (length(sd_kept) && !any(sd_held)) print(summary(fit, conf.int = confidence))

# The report's lines to 6 places
six <- function(x) sd_number(x, round(x, 6) + 0)
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
ll <- rep_len(fit$loglik, 2)         # log likelihood without, then with, the covariates
dev <- 2 * (ll[2] - ll[1])
df <- sum(!is.na(coef(fit)))
cat("\nCox (proportional hazards) regression\n")
cat(fit$n, "subjects with", fit$nevent, "events\n")
cat("Deviance (likelihood ratio) chi-square =", six(dev), " df =", df, " ",
    pv(if (df > 0) pchisq(dev, df, lower.tail = FALSE) else NA_real_), "\n")
s <- matrix(NA_real_, length(predictors), 5, dimnames = list(names(predictors),
            c("coef", "exp(coef)", "se(coef)", "z", "Pr(>|z|)")))
if (length(sd_kept)) {
  estimates <- summary(fit)$coefficients
  s[sd_kept, ] <- estimates[, colnames(s), drop = FALSE]
  s[is.na(s[, "coef"]) | sd_held, ] <- NA_real_
}
sd_table(Parameter = rownames(s), Coefficient = paste0("b", seq_len(nrow(s)), " = ", six(s[, "coef"])),
         z = six(s[, "z"]), P = vapply(s[, "Pr(>|z|)"], pv, character(1)))

# Hazard ratios: exp of the coefficient, with Wald limits on the log scale
cat("\nCox regression - hazard ratios\n")
half <- qnorm((1 + confidence) / 2) * s[, "se(coef)"]
columns <- list(Parameter = rownames(s), "Hazard Ratio" = sd_ratio(exp(s[, "coef"]), six),
                CI = sd_interval(exp(s[, "coef"] - half), exp(s[, "coef"] + half), six))
names(columns)[3] <- paste0(100 * confidence, "% CI")
do.call(sd_table, columns)
sd_table(Parameter = rownames(s), Coefficient = six(s[, "coef"]), "Standard Error" = six(s[, "se(coef)"]))

# Model analysis: the log likelihoods and their deviance chi-square
cat("\nCox regression - model analysis\n")
cat("Log likelihood with no covariates =", six(ll[1]), "\n")
cat("Log likelihood with all model covariates =", six(ll[2]), "\n")
cat("Deviance (likelihood ratio) chi-square =", six(dev), " df =", df, " ",
    pv(if (df > 0) pchisq(dev, df, lower.tail = FALSE) else NA_real_), "\n")

# The report's "baseline survival and hazard" option gives, at each event time,
# the survival probability for a subject with every predictor at zero (or at its
# mean when it is continuous and centred) by the product-limit method of
# Kalbfleisch and Prentice, and the cumulative hazard by the Breslow estimator.
# In R these are survfit's stype = 1 and ctype = 1 at that covariate value. R's
# direct estimate agrees with the report's to 6 places here, though the two can
# differ at a time when everyone still at risk dies at the same time.
if (any(sd_held)) {
  cat("Baseline survival and hazard estimates are unavailable for this fit.\n")
} else if (is.null(stratum)) {   # the baseline of a stratified model is a curve for each stratum, which the report does not give
base <- survfit(fit, newdata = as.data.frame(lapply(predictors, function(v) 0), optional = TRUE), stype = 1, ctype = 1)
# With direct survival (stype 1), the curve ends at zero if the entire
# remaining risk set has the event. The iterative solver can leave a small
# positive remainder, which would also give a spurious finite log-log point.
base$surv[base$n.risk > 0 & base$n.event == base$n.risk] <- 0
at_event <- base$n.event > 0
cat("\nFirst baseline rows\n")
shown <- head(which(at_event), 5)
sd_table(Time = as.character(base$time[shown]), "Survival probability" = six(base$surv[shown]),
         "Cumulative hazard" = six(base$cumhaz[shown]))
}
