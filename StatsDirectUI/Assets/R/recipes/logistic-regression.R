# StatsDirect recipe: Logistic regression of grouped counts, as the help shows it in R.
# From the help's R code (regression_and_correlation/logistic.htm); the data and settings above come from the run.
# data: total = total, responders = response, predictors... = predictors, weight = weight
# settings: confidence = gamma, intercept = intercept
# hand-edited: omit incomplete model rows before grouping and all calculations

keep <- complete.cases(responders, total, predictors, weight)
responders <- responders[keep]
predictors <- lapply(predictors, function(x) x[keep])
if (!is.null(total)) total <- total[keep]
if (!is.null(weight)) weight <- weight[keep]

# Individual rows represent one trial; both layouts merge equal covariate
# patterns with the same prior weight, as the native analysis does.
if (is.null(total)) total <- rep(1, length(responders))
# Exact numeric matches keep distinct doubles distinct and retain the first
# occurrence of each predictor/weight pattern (aggregate() formats numeric keys).
sd_group <- do.call(paste, unname(lapply(c(predictors, list(if (is.null(weight)) rep(1, length(responders)) else weight)),
                                       function(v) match(v, unique(v)))))
sd_first <- !duplicated(sd_group)
responders <- as.vector(rowsum(responders, sd_group, reorder = FALSE))
total <- as.vector(rowsum(total, sd_group, reorder = FALSE))
predictors <- lapply(predictors, function(v) v[sd_first])
if (!is.null(weight)) weight <- weight[sd_first]
# Logistic regression: the StatsDirect help example (Altman 1991, hypertension and
# smoking, obesity and snoring in 433 total) in R

# R's standard model for grouped binomial data: responders and non-responders in
# each row. Its residual deviance is the deviance goodness of fit, and the drop
# from the null deviance is the likelihood ratio chi-square for the covariates
# Put model inputs under unique names so a predictor named "weight", "total"
# or "responders" cannot replace a response or a weight in the model frame.
sd_data <- as.data.frame(predictors, optional = TRUE)
sd_own <- tail(make.unique(c(names(sd_data), "responders", "nonresponders", "prior_weight")), 3)
sd_data[sd_own] <- list(responders, total - responders, if (is.null(weight)) rep(1, length(responders)) else weight)
sd_terms <- encodeString(names(predictors), quote = "`")
sd_terms[names(predictors) == "."] <- "I(`.`)" # an actual column, not the formula shorthand
model <- reformulate(sd_terms,
                     response = call("cbind", as.name(sd_own[1]), as.name(sd_own[2])), intercept = intercept)
fit <- eval(bquote(glm(.(model), data = sd_data, family = binomial,
                      weights = .(as.name(sd_own[3])), control = glm.control(maxit = 100))))
# R also uses epsilon to decide QR rank. Establish rank at its default
# tolerance, then refine the full-rank fit to the level that StatsDirect uses.
# Keep the default tolerance when a tighter epsilon could resurrect an alias.
if (fit$converged && !fit$boundary) {
  refit_start <- coef(fit)
  refit_start[is.na(refit_start)] <- 0
  refit_epsilon <- if (fit$rank == length(refit_start)) 1e-9 else 1e-8
  refined <- update(fit, start = refit_start, control = glm.control(epsilon = refit_epsilon, maxit = 100))
  if (refined$converged && !refined$boundary && refined$rank == fit$rank) fit <- refined
}
# Some older records have no warning or list of unbounded terms. Check
# the information left after removing pure rows at a fitted boundary.
# A coefficient is unidentified there if removing it leaves that rank unchanged.
sd_summary <- summary(fit)
sd_se <- sd_summary$coefficients[, 2]
if (!sd_unstable && (!fit$converged || any(!is.finite(sd_se) | sd_se <= 0))) {
  sd_unstable <- TRUE
  cat("Warning: R could not obtain a stable logistic fit and valid standard errors. Centre or rescale the predictors before using these results.\n")
}
# R can drop a genuinely varying predictor when its spread is tiny
# relative to its origin. Test rank on the same positive-weight rows.
# Do not replace the fit or suppress results for truly redundant columns.
if (!sd_unstable && fit$rank < length(coef(fit))) {
  check_design <- model.matrix(fit)[fit$prior.weights > 0, , drop = FALSE]
  if (nrow(check_design)) {
    for (j in seq_len(ncol(check_design))) {
      v <- check_design[, j]
      if (intercept && j > 1L) v <- v - v[1L]
      size <- max(abs(v))
      check_design[, j] <- if (is.finite(size) && size > 0) v / size else v
    }
    if (any(!is.finite(check_design)) || qr(check_design, tol = 1e-7)$rank > fit$rank) {
      sd_unstable <- TRUE
      cat("Warning: the logistic design has a different numerical rank after centring or rescaling. Fit statistics and estimates are unavailable. Check the predictor units.\n")
    }
  }
}
if (!sd_unstable && !nzchar(sd_unavailable) && fit$rank > 0) {
  active <- fit$prior.weights > 0
  extreme <- (fit$y == 0 & fit$linear.predictors < -22) |
             (fit$y == 1 & fit$linear.predictors > 22)
  # A high residual deviance can stop iteration well before the fitted
  # probabilities approach 0 and 1. Also check the observed support.
  # A separating direction leaves the likelihood of rows on its boundary
  # unchanged, so those rows can still identify other coefficients.
  yes <- active & fit$y > 0
  no <- active & fit$y < 1
  if (any(yes) && any(no) && any(active & !(yes & no))) {
    for (x in predictors) {
      for (v in list(x, -x)) {
        lo <- max(v[no])
        hi <- min(v[yes])
        if (intercept && lo <= hi)
          extreme <- extreme | (yes & v > lo) | (no & v < hi)
        if (!intercept && lo <= 0 && hi >= 0)
          extreme <- extreme | (active & v != 0)
      }
    }
  }
  if (any(active & extreme)) {
    kept <- which(!is.na(coef(fit)))
    design <- model.matrix(fit)[active & !extreme, kept, drop = FALSE]
    remaining_rank <- function(x) if (!nrow(x) || !ncol(x)) 0L else qr(x, tol = 1e-10)$rank
    remaining <- remaining_rank(design)
    if (remaining < length(kept)) {
      lost <- rep(FALSE, length(coef(fit)))
      lost[kept] <- vapply(seq_along(kept), function(j)
        remaining_rank(design[, -j, drop = FALSE]) == remaining, logical(1))
      sd_unavailable <- paste0(as.integer(lost), collapse = "")
      cat("Warning: separation detected in the logistic fit. Coefficients may be infinite for ",
          paste(sd_text(names(coef(fit))[lost]), collapse = ", "), ". Affected estimates and tests are unavailable.\n", sep = "")
    }
  }
}
# Preserve fit for inspection. A finite last iterate does not establish an estimate.
if (!nzchar(sd_unavailable) && !sd_unstable) {
  print(sd_summary)
  print(exp(cbind(OR = coef(fit), confint.default(fit, level = confidence))))
}

# The report's lines to 6 places
six <- sd_number
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
dev <- fit$deviance
lr <- if (intercept) max(0, fit$null.deviance - dev) else NA_real_
cat("\nLogistic regression\n")
if (exists("responders_title", inherits = FALSE) && isTRUE(nzchar(trimws(responders_title), keepNA = TRUE)))
  cat("Response = ", sd_text(responders_title), "\n", sep = "")
# Count incomplete rows before identical covariate patterns were combined.
if (any(!keep)) cat("Observations omitted (missing data) = ", sum(!keep), "\n", sep = "")
if (sd_unstable) dev <- lr <- NA_real_
cat("Deviance goodness of fit chi-square =", six(dev), " df =", fit$df.residual, " ",
    pv(if (fit$df.residual > 0) pchisq(dev, fit$df.residual, lower.tail = FALSE) else NA_real_), "\n")
# Without an intercept the report counts the df from the intercept-only model, as
# it does with one (R's null model is then the zero model, with one df more)
df_lr <- fit$df.null - fit$df.residual - as.integer(!intercept)
cat("Deviance (likelihood ratio) chi-square =", six(lr), " df =", df_lr, " ",
    pv(if (df_lr > 0) pchisq(lr, df_lr, lower.tail = FALSE) else NA_real_), "\n")
s <- sd_summary$coefficients
position <- match(rownames(s), names(coef(fit)))
lab <- (if (intercept) c("(Intercept)", names(predictors)) else names(predictors))[position]
ci <- confint.default(fit, level = confidence)[rownames(s), , drop = FALSE] # only estimable coefficients
if (nzchar(sd_unavailable) || sd_unstable) {
  held <- strsplit(sd_unavailable, "", fixed = TRUE)[[1L]] != "0"
  if (sd_unstable || length(held) != length(coef(fit)) || anyNA(position)) {
    s[,] <- ci[,] <- NA_real_
  } else {
    s[held[position], ] <- NA_real_
    ci[held[position], ] <- NA_real_
  }
}
odds <- if (intercept) which(position != 1L) else seq_len(nrow(s))
if (nrow(s)) {
  # The intercept tests the baseline log odds. It is not a predictor odds ratio.
  ratios <- intervals <- rep("n/a", nrow(s))
  if (length(odds)) {
    ratios[odds] <- sd_ratio(exp(s[odds, 1]))
    intervals[odds] <- sd_interval(exp(ci[odds, 1]), exp(ci[odds, 2]))
  }
  columns <- list(Parameter = lab, "Odds Ratio" = ratios, CI = intervals,
                  "Z Value" = six(s[, 3]), "P (>|Z|)" = vapply(s[, 4], pv, character(1)))
  names(columns)[3] <- paste0(100 * confidence, "% CI")
  do.call(sd_table, columns)
}
if (!length(odds)) cat("No estimable odds ratios. ", 100 * confidence, "% confidence intervals unavailable.\n", sep = "")
every <- if (intercept) c("(Intercept)", names(predictors)) else names(predictors)
for (j in which(is.na(coef(fit)))) cat(sd_text(every[j]), "* error: drop this variable *\n")
slopes <- if (intercept) s[-1, 1] else s[, 1]
if (!nzchar(sd_unavailable) && !sd_unstable) cat("logit =", if (intercept) six(s[1, 1]) else "", paste0(ifelse(slopes >= 0, "+", ""), six(slopes), " ", sd_text(if (intercept) lab[-1] else lab), collapse = " "), "\n")

# The model analysis. The report's log likelihood is the sum over the total of
# log p or log(1 - p) (without the binomial coefficients that R's logLik adds), the
# information criteria are on the deviance scale (deviance + 2k, deviance + k log n
# for the n rows of data), and the two pseudo R-squares are 1 minus the ratio of
# the deviances and 1 minus the ratio of the log likelihoods (McFadden's). Rows
# with a prior weight of zero add nothing to the likelihood, and are not in n
if (!sd_unstable) {
cat("\nLogistic regression - model analysis\n")
k <- fit$rank
n <- if (is.null(weight)) length(total) else sum(weight > 0)
p <- fitted(fit)
w <- if (is.null(weight)) 1 else weight   # the prior weights, as the report weights the rows
ll <- sum(w * (responders * log(p) + (total - responders) * log(1 - p)))
p0 <- sum(w * responders) / sum(w * total)
xlog <- function(x, p) ifelse(x == 0, 0, x * log(p))   # 0 when nobody, or everybody, responds
ll0 <- sum(w * (xlog(responders, p0) + xlog(total - responders, 1 - p0)))
cat("Log likelihood with all covariates =", formatC(ll, digits = 4, format = "f"), "\n")
cat("Deviance with all covariates =", six(dev), " df =", fit$df.residual,
    " rank =", fit$rank, "\n")
cat("Akaike information criterion =", six(dev + 2 * k), "\n")
cat("Schwarz information criterion =", six(dev + k * log(n)), "\n")
null_deviance <- if (intercept) fit$null.deviance else NA_real_
r2 <- if (intercept && null_deviance > 0) 1 - dev / null_deviance else NA_real_
r2i <- if (intercept && ll0 != 0) 1 - ll / ll0 else NA_real_
cat("Deviance with no covariates =", six(null_deviance), "\n")
cat("Pseudo (deviance based) R-square =", six(r2), "\n")
cat("Pseudo (McFadden, likelihood ratio index) R-square =", six(r2i), "\n")
pearson <- sum(residuals(fit, type = "pearson")^2)
cat("Pearson chi-square goodness of fit =", six(pearson), " df =", fit$df.residual, " ",
    pv(if (fit$df.residual > 0) pchisq(pearson, fit$df.residual, lower.tail = FALSE) else NA_real_), "\n")
# Hosmer-Lemeshow uses whole covariate patterns. Combine the same predictors
# across different prior weights before assigning frequency groups. Zero weights
# contribute nothing; occupied groups determine the df, with at most ten groups.
wv <- if (is.null(weight)) rep(1, length(total)) else weight
frequency <- total * wv
sd_hl_group <- do.call(paste, unname(lapply(predictors, function(v) match(v, unique(v)))))
sd_hl_first <- !duplicated(sd_hl_group)
sd_hl <- data.frame(total = as.vector(rowsum(frequency, sd_hl_group, reorder = FALSE)),
                    observed = as.vector(rowsum(responders * wv, sd_hl_group, reorder = FALSE)),
                    expected = as.vector(rowsum(p * frequency, sd_hl_group, reorder = FALSE)))
sd_hl_predictors <- lapply(predictors, function(v) v[sd_hl_first])
positive <- sd_hl$total > 0
sd_hl <- sd_hl[positive, , drop = FALSE]
sd_hl_predictors <- lapply(sd_hl_predictors, function(v) v[positive])
sd_hl$p <- sd_hl$expected / sd_hl$total
sd_hl <- sd_hl[do.call(order, unname(c(list(sd_hl$p), sd_hl_predictors))), , drop = FALSE]
# Cuts are decided within 1e-9 of the total, so that decimal weights whose exact
# sum lands on a cut do not move with rounding or with the order of the rows. The
# tolerance stays under 0.1 however large the total, so whole frequencies (a tenth
# of whose total ends in .0 to .9) are never moved to another group
ntot <- sum(sd_hl$total)
ndiv <- ntot / 10
eps <- min(1e-9 * ntot, 0.05)
ncut <- floor(ndiv + eps)
ncum <- 0
g <- 1L
group <- integer(nrow(sd_hl))
for (i in seq_len(nrow(sd_hl))) {
  if (ncum > 0 && ncum >= ncut - eps && g < 10L) {
    g <- g + 1L
    ncut <- floor(max(ncum + ndiv, g * ndiv) + eps)
  }
  group[i] <- g
  ncum <- ncum + sd_hl$total[i]
}
sd_hl_totals <- rowsum(sd_hl[c("total", "observed", "expected")], group, reorder = FALSE)
tot <- sd_hl_totals[, "total"]
obs <- sd_hl_totals[, "observed"]
mpi <- sd_hl_totals[, "expected"]
hl <- if (fit$df.residual > 0) sum((obs - mpi)^2 / (mpi * (1 - mpi / tot))) else NA_real_
hldf <- if (fit$df.residual > 0) nrow(sd_hl_totals) - 2L else 0L
cat("Hosmer-Lemeshow test =", six(hl), " df =", hldf, " ",
    pv(if (hldf > 0 && fit$df.residual > 0) pchisq(hl, hldf, lower.tail = FALSE) else NA_real_), "\n")
}
if (nrow(s)) {
  sd_table(Parameter = lab, Coefficient = six(s[, 1]), "Standard Error" = six(s[, 2]),
           "Z Value" = six(s[, 3]), "P (>|Z|)" = vapply(s[, 4], pv, character(1)))
}
