# StatsDirect recipe: Poisson regression of counts with an exposure, as the help shows it in R.
# From the help's R code (regression_and_correlation/poisson.htm); the data and settings above come from the run.
# data: response = response, exposure = exposure, predictors... = predictors, weight = weight
# settings: confidence = gamma, intercept = intercept, cov = cov, report_operation = statsdirectOperation
# hand-edited: every model and summary uses the same complete rows

keep <- complete.cases(response, predictors, exposure, weight)
if (!is.null(weight) && any(weight < 0, na.rm = TRUE)) stop("Weights must not be negative.")
if (!is.null(exposure)) keep <- keep & exposure > 0
sd_excluded <- sum(!keep)
if (!is.null(weight)) keep <- keep & weight > 0
response <- response[keep]
predictors <- lapply(predictors, function(x) x[keep])
if (!is.null(exposure)) exposure <- exposure[keep]
if (!is.null(weight)) weight <- weight[keep]

# Poisson regression: the StatsDirect help example (Armitage, Berry and Matthews
# 2001, response in veterans and non-veterans by age group, with the subject-exposure
# of exposure) in R

# R's standard model: a Poisson regression of the counts with the log of the
# exposure as an offset; the age group factor gives the same dummy variables as
# the report, with the youngest group as the baseline
pct <- paste0(100 * confidence, "%")
# Unique model inputs prevent a predictor heading from shadowing the outcome,
# prior weights or offset in glm's model-frame evaluation.
sd_data <- as.data.frame(predictors, optional = TRUE)
sd_own <- tail(make.unique(c(names(sd_data), "response", "log_exposure", "prior_weight")), 3)
sd_data[sd_own] <- list(response, if (is.null(exposure)) rep(0, length(response)) else log(exposure),
                        if (is.null(weight)) rep(1, length(response)) else weight)
sd_terms <- encodeString(names(predictors), quote = "`")
sd_terms[names(predictors) == "."] <- "I(`.`)"
model <- reformulate(sd_terms, response = as.name(sd_own[1]), intercept = intercept)
fit <- eval(bquote(glm(.(model), offset = .(as.name(sd_own[2])), data = sd_data, family = poisson,
                      weights = .(as.name(sd_own[3])), control = glm.control(maxit = 100))))
# Establish QR rank at R's default tolerance before refining the full-rank fit
# to the level that StatsDirect uses.
# A tighter epsilon also tightens rank detection and can resurrect an alias.
if (fit$converged && !fit$boundary) {
  refit_start <- coef(fit)
  refit_start[is.na(refit_start)] <- 0
  refit_epsilon <- if (fit$rank == length(refit_start)) 1e-9 else 1e-8
  refined <- update(fit, start = refit_start, control = glm.control(epsilon = refit_epsilon, maxit = 100))
  if (refined$converged && !refined$boundary && refined$rank == fit$rank) fit <- refined
}
# A fitted count passes through both log and exp. Check the counts themselves
# before dividing by the residual scale, which is zero for a perfect fit.
perfect <- fit$converged && all(response > 0 &
  abs(fitted(fit) - response) <= 8 * .Machine$double.eps * response)
if (perfect) {
  fit$deviance <- 0
  if (intercept && length(unique(if (is.null(exposure)) response else response / exposure)) == 1L)
    fit$null.deviance <- 0
}
# Use summary(fit) for R's own coefficient summary. Keep the fitted object and the
# unrounded model statistics available in the workspace for further analysis.
six <- sd_number
pv <- function(p) ifelse(is.na(p), "*", ifelse(p < 0.0001, "<0.0001",
  formatC(p, digits = 4, format = "f", drop0trailing = TRUE)))
p_line <- function(p) if (isTRUE(p < 0.0001)) "P < 0.0001" else paste("P =", pv(p))
dev <- fit$deviance
lr <- if (intercept) max(0, fit$null.deviance - dev) else NA_real_
# Without an intercept the report uses the intercept-only model's degrees of freedom.
df_lr <- max(0, fit$df.null - fit$df.residual - as.integer(!intercept))
p_dev <- if (fit$df.residual > 0) pchisq(dev, fit$df.residual, lower.tail = FALSE) else NA_real_
p_lr <- if (df_lr > 0) pchisq(lr, df_lr, lower.tail = FALSE) else NA_real_
s <- summary(fit)$coefficients
# With no estimable terms R returns an empty logical matrix. Keep the
# missing coefficient rows numeric so the table can mark them unavailable.
if (!nrow(s)) storage.mode(s) <- "double"
position <- match(rownames(s), names(coef(fit)))
every <- if (intercept) c("Intercept", names(predictors)) else names(predictors)
lab <- every[position]
dropped <- "* error: drop this variable *"
slopes <- if (intercept) seq_len(nrow(s))[-1] else seq_len(nrow(s))
ci <- confint.default(fit, level = confidence)[rownames(s), , drop = FALSE]
vc <- vcov(fit)[rownames(s), rownames(s), drop = FALSE]
# Index by original parameter position. A dropped term must never acquire its
# neighbour's coefficient, ratio, interval or test.
index <- match(seq_along(every), position)
rows <- function(j, selected = NA_integer_, tests = FALSE) {
  i <- index[j]
  b <- s[i, 1]
  est <- b
  lo <- ci[i, 1]
  hi <- ci[i, 2]
  if (!is.na(selected)) {
    est <- b + s[selected, 1]
    se_sum <- sqrt(diag(vc)[i] + vc[selected, selected] + 2 * vc[i, selected])
    half <- qnorm((1 + confidence) / 2) * se_sum
    lo <- est - half
    hi <- est + half
  }
  term <- if (tests) paste0("b", j - as.integer(intercept), " = ", six(b)) else six(b)
  columns <- list(Parameter = every[j], Coefficient = ifelse(is.na(i), dropped, term),
                  IRR = sd_ratio(exp(est)))
  columns[[paste(pct, "CI")]] <- sd_interval(exp(lo), exp(hi))
  if (tests) columns <- c(columns, list(z = six(s[i, 3]), P = pv(s[i, 4])))
  do.call(sd_table, columns)
}

# The incidence rate ratio follow-on reports the whole study, then both
# sub-populations only when a current dichotomous predictor was selected.
choices <- which(vapply(predictors, function(v) all(v %in% c(0, 1)), logical(1))) + as.integer(intercept)
choices <- choices[choices %in% position]
if (length(predictors) < 2) choices <- integer()
first <- NA_integer_
if (!is.null(cov)) {
  selected <- unlist(cov)
  if (length(selected) != length(choices) || !is.logical(selected) || anyNA(selected) || sum(selected) != 1L)
    stop("The selected sub-population is no longer available. Choose a covariate from the current list.")
  first <- match(choices[selected], position)
}

# The model analysis: the log likelihood (as R's logLik gives it), the information
# criteria on the deviance scale, the two pseudo R-squares (1 minus the ratio of
# the deviances; 1 minus the ratio of the log likelihoods, McFadden's, with the
# offset alone as the null model), Pearson's chi-square and the over-dispersion
# scale, which is Pearson's chi-square over its degrees of freedom
ll <- as.numeric(logLik(fit))
sd_null <- glm(response ~ 1, offset = if (is.null(exposure)) NULL else log(exposure), family = poisson, weights = weight)
ll0 <- as.numeric(logLik(sd_null))
k <- fit$rank
n <- length(response)
null_deviance <- if (intercept) fit$null.deviance else NA_real_
r2 <- if (intercept && null_deviance > 0) 1 - dev / null_deviance else NA_real_
r2i <- if (intercept && ll0 != 0) 1 - ll / ll0 else NA_real_
pearson <- if (perfect) 0 else sum(residuals(fit, type = "pearson")^2)
scale <- if (fit$df.residual > 0 && pearson > 0) pearson / fit$df.residual else NA_real_

if (sd_excluded)
  cat("Observations omitted (missing data", if (!is.null(exposure)) " or non-positive exposure",
      ") = ", sd_excluded, "\n", sep = "")
if (sum(!keep) > sd_excluded)
  cat("Observations omitted (zero prior weight) = ", sum(!keep) - sd_excluded, "\n", sep = "")
if (!fit$converged) cat("Warning: the Poisson model did not converge.\n")
if (fit$boundary) cat("Warning: the Poisson fit is on the boundary.\n")
# R's deviance can appear stable while fixed rows dominate it. Check one
# further scoring step on the log scale, without changing the fitted model.
sd_poisson_check <- function(fit) {
  if (!fit$converged || fit$boundary) return("R did not find a stable fit.")
  if (any(fit$linear.predictors < log(.Machine$double.eps)))
    return("R set very small expected counts to its numerical lower limit.")
  if (!fit$rank) return(NULL)
  x <- model.matrix(fit)[, fit$qr$pivot[seq_len(fit$rank)], drop = FALSE]
  score <- crossprod(x, fit$prior.weights * (fit$y - fitted(fit)))
  change <- drop(x %*% (vcov(fit, complete = FALSE) %*% score))
  if (any(!is.finite(change))) return("R could not verify convergence.")
  # As in the report, check whether the remaining rows still identify all terms.
  away <- fit$y == 0 & (fit$linear.predictors < -22 | change < -0.1)
  if (any(away) && (all(away) || qr(x[!away, , drop = FALSE])$rank < fit$rank))
    return("Some coefficients may be infinite because a group has no events.")
  if (any(abs(change) > 0.1)) return("The fitted counts are still changing despite apparent convergence.")
  # A large fixed contribution to deviance can conceal an unresolved slope.
  # Check each fitted term, including the resolution of an almost zero contrast.
  size <- drop(crossprod(abs(x), fit$prior.weights * (fit$y + fitted(fit))))
  # summary.glm uses the preceding iteration's working weights. Compare
  # their information with that at the final fitted counts before using SEs.
  final_weight <- fit$prior.weights * fitted(fit)
  drift <- drop(crossprod(x^2, abs(fit$weights - final_weight)))
  information <- drop(crossprod(x^2, final_weight))
  if (any(!is.finite(drift)) || any(!is.finite(information)) || any(drift > 1e-6 * information))
    return("The standard errors still depend on the preceding iteration.")
  # Whiten the final weighted design with the reported covariance. Its
  # cross-product should be the identity, including for a small subgroup.
  valid <- tryCatch({
    whitened <- (x * sqrt(final_weight)) %*% t(chol(vcov(fit, complete = FALSE)))
    isTRUE(max(abs(crossprod(whitened) - diag(ncol(x)))) <= 1e-6)
  }, error = function(e) FALSE)
  if (!valid) return("The fitted counts do not support the reported covariance.")
  se <- sqrt(diag(vcov(fit, complete = FALSE)))
  resolution <- .Machine$double.eps * size * se * se
  if (any(!is.finite(resolution)) || any(resolution > 1e-4 * (se + abs(coef(fit)[colnames(x)]))) ||
      any(abs(score) > 1e-6 * (1 + size)))
    return("The coefficients are not reliable at this scale.")
  NULL
}
sd_caution <- sd_poisson_check(fit)
if (!is.null(sd_caution))
  cat("Warning:", sd_caution, "Do not rely on these R results. Check the StatsDirect report and its warnings.\n")
if (is.null(sd_caution) && intercept &&
    (is.null(report_operation) || report_operation %in% c("PoissonRegression", "PoissonRegressionModel")) &&
    (!sd_null$converged || sd_null$boundary || any(sd_null$linear.predictors < log(.Machine$double.eps))))
  cat("Warning: R could not reliably fit the intercept-only model. Do not rely on comparisons with it.\n")
# Apply the report's unavailable coefficients by position, including any intercept.
# Only the display copies change. The fitted object retains the original estimates.
held <- rep(FALSE, length(every))
if (nzchar(sd_unavailable)) {
  held <- strsplit(sd_unavailable, "", fixed = TRUE)[[1L]] != "0"
  if (sd_unavailable == "all" || length(held) != length(every)) held <- rep(TRUE, length(every))
  hidden <- held[position]
  s[hidden, ] <- NA_real_
  ci[hidden, ] <- NA_real_
  vc[hidden, ] <- NA_real_
  vc[, hidden] <- NA_real_
}
if (sd_unstable) p_lr <- p_dev <- NA_real_
if (anyNA(index)) cat("Aliased coefficients are unavailable. Check the marked predictors.\n")
if (identical(report_operation, "PoissonRegressionIRR")) {
  cat("Poisson regression - incidence rate ratios (relative risks)\n\n")
  terms_irr <- setdiff(seq_along(every), if (intercept) 1L)
  cat("Inference population: whole study (baseline relative risk)\n")
  rows(terms_irr)
  if (length(choices) && is.na(first)) cat("No subgroup selection was recorded. Showing whole-study estimates only.\n")
  if (!is.na(first)) {
    others <- setdiff(terms_irr, position[first])
    cat("\nInference population:", sd_text(lab[first]), "= 1\n")
    cat("The coefficient is for the listed predictor. The IRR and CI include the selected coefficient and its covariance.\n")
    rows(others, first)
    cat("\nInference population:", sd_text(lab[first]), "= 0\n")
    rows(others)
  }
} else if (identical(report_operation, "PoissonRegressionModel")) {
  cat("Poisson regression - model analysis\n\n")
  cat("Log likelihood with all covariates =", six(ll), "\n")
  cat("Deviance with all covariates =", six(dev), " df =", fit$df.residual, " rank =", fit$rank, "\n")
  cat("Akaike information criterion =", six(dev + 2 * k), "\n")
  cat("Schwarz information criterion =", six(dev + k * log(n)), "\n\n")
  cat("Deviance with no covariates =", six(null_deviance), "\n")
  cat("Deviance (likelihood ratio) chi-square =", six(lr), " df =", df_lr, " ", p_line(p_lr), "\n")
  cat("Pseudo (deviance based) R-square =", six(r2), "\n")
  cat("Pseudo (McFadden, likelihood ratio index) R-square =", six(r2i), "\n\n")
  cat("Pearson goodness of fit =", six(pearson), " df =", fit$df.residual, " ",
      p_line(if (!sd_unstable && fit$df.residual > 0) pchisq(pearson, fit$df.residual, lower.tail = FALSE) else NA_real_), "\n")
  cat("Deviance goodness of fit =", six(dev), " df =", fit$df.residual, " ", p_line(p_dev), "\n\n")
  cat("Over-dispersion scale parameter =", six(scale), "\n")
  cat("Scaled G2 =", six(lr / scale), " df =", df_lr, " ",
      p_line(if (!sd_unstable && df_lr > 0) pchisq(lr / scale, df_lr, lower.tail = FALSE) else NA_real_), "\n")
  cat("Scaled Pearson goodness of fit =", six(pearson / scale), " df =", fit$df.residual,
      " ", p_line(if (sd_unstable) NA_real_ else pchisq(pearson / scale, fit$df.residual, lower.tail = FALSE)), "\n")
  cat("Scaled Deviance goodness of fit =", six(dev / scale), " df =", fit$df.residual,
      " ", p_line(if (sd_unstable) NA_real_ else pchisq(dev / scale, fit$df.residual, lower.tail = FALSE)), "\n\n")
  sd_table(Parameter = every, Coefficient = ifelse(is.na(index), dropped, six(s[index, 1])),
           "Standard Error" = six(s[index, 2]))
  scaled_se <- s[index, 2] * sqrt(scale)
  scaled_z <- s[index, 1] / scaled_se
  cat("\n")
  sd_table(Parameter = every, "Scaled Standard Error" = six(scaled_se),
           "Scaled Wald z" = six(scaled_z), P = pv(2 * pnorm(-abs(scaled_z))))
} else if (report_operation %in% c("PoissonRegressionFitToReport", "PoissonRegressionFitToWorksheet")) {
  # Keep original observation numbers, even if the fit excluded incomplete rows.
  mu <- fitted(fit)
  h <- hatvalues(fit)
  time_at_risk <- if (is.null(exposure)) NA_real_ else exposure
  root_weight <- if (is.null(weight)) 1 else sqrt(weight)
  valid <- mu > 0
  score <- response - mu
  freeman <- std_pearson <- pearson_chi <- rep(NA_real_, n)
  freeman[valid] <- (root_weight * (sqrt(response) + sqrt(response + 1) - sqrt(4 * mu + 1)))[valid]
  pearson_chi[valid] <- score[valid]^2 / mu[valid]
  can_scale <- valid & (1 - h >= 1e-12)
  std_pearson[can_scale] <- (score * root_weight)[can_scale] /
    sqrt(mu[can_scale] * (1 - h[can_scale]))
  sd_fit <- data.frame(index = which(keep), expectedEvents = mu, expectedIncidence = mu / time_at_risk,
    residualEvents = score, freemanTukeyResidual = freeman, devianceResidual = residuals(fit, type = "deviance"),
    pearsonResidual = pearson_chi, leverage = h, stdPearsonResidual = std_pearson)
  if (identical(report_operation, "PoissonRegressionFitToReport")) {
    cat("Poisson regression - fits and residuals\n\n")
    do.call(sd_table, c(list(Index = sd_fit$index), lapply(predictors, six)))
    cat("\n")
    sd_table(Index = sd_fit$index, "Observed Events" = six(response), "Expected Events" = six(mu),
             "Observed Incidence" = six(response / time_at_risk), "Expected Incidence" = six(sd_fit$expectedIncidence))
    cat("\n")
    sd_table(Index = sd_fit$index, "Residual (score)" = six(score), "Freeman-Tukey Residual" = six(freeman),
             "Deviance Residual" = six(sd_fit$devianceResidual))
    cat("\n")
    sd_table(Index = sd_fit$index, "Pearson Chi-square" = six(pearson_chi), Leverage = six(h),
             "Std Pearson Residual" = six(std_pearson))
    pairs_sd <- which(lower.tri(vc, diag = TRUE), arr.ind = TRUE)
    cat("\n")
    if (nrow(pairs_sd)) {
      sd_table(Parameters = paste(lab[pairs_sd[, 2]], "vs.", lab[pairs_sd[, 1]]),
               Covariance = six(vc[pairs_sd]))
    } else cat("No coefficients were estimable. The covariance matrix is unavailable.\n")
  }
} else if (identical(report_operation, "PoissonRegressionResiduals")) {
  dev_res <- residuals(fit, type = "deviance")
  cat("Poisson regression - residual plots\n\n")
  sd_table(Index = which(keep), "Fitted Y" = six(fitted(fit)), "Deviance Residual" = six(dev_res))
  plot(fitted(fit), abs(dev_res), xlab = "Fitted Y", ylab = "Abs(Deviance residual)",
       main = "Absolute Residuals vs. Fitted Y [Poisson regression]")
  for (j in seq_along(predictors)) if (any(!predictors[[j]] %in% c(-1, 0, 1))) {
    plot(predictors[[j]], dev_res, xlab = sd_text(names(predictors)[j]), ylab = "Deviance residual",
         main = "Residuals vs. predictor [Poisson regression]")
  }
} else {
  cat("Poisson regression\n\n")
  sd_table(Deviance = c("Goodness of fit", "Likelihood ratio"), "Chi-square" = six(c(dev, lr)),
           df = c(fit$df.residual, df_lr), P = pv(c(p_dev, p_lr)))
  cat("\n")
  rows(seq_along(every), tests = TRUE)
  if (any(held)) {
    cat("\nThe fitted equation is unavailable. See the model warnings.\n")
  } else {
    signed <- paste0(ifelse(s[slopes, 1] >= 0, "+", ""), six(s[slopes, 1]), " ", sd_text(lab[slopes]))
    outcome <- if (nzchar(response_title)) sd_text(response_title) else "response"
    offset_term <- if (is.null(exposure)) "" else
      paste0(" + log(", if (nzchar(exposure_title)) sd_text(exposure_title) else "exposure", ") [offset]")
    cat("\nlog(", outcome, ") = ", if (intercept) six(s[1, 1]) else if (!length(slopes)) "0" else "",
        if (length(slopes)) paste0(" ", paste(signed, collapse = " ")) else "", offset_term, "\n", sep = "")
  }
}
