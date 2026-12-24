# Propensity score matching or weighting for independent observations
# d contains the same complete analysis rows as the report. Treatment is
# coded 1 for the selected group and 0 for the comparison group.
# spec gives the workbook headings, term types and ordered factor levels.
# To try another design, edit spec, matching or interactionKeys and rerun.
# Keep each term's key with its source column. Remove its interaction too
# when dropping a term. Matching is recomputed every time.
# Set includeEffect to FALSE while you are comparing designs.

# 1. Check the study population and the baseline variables.
stopifnot(is.data.frame(d), is.list(spec), length(spec) > 0L,
          is.character(target), length(target) == 1L, target %in% c("ATT", "ATE", "ATO"),
          is.logical(includeEffect), length(includeEffect) == 1L, !is.na(includeEffect))
keys <- unname(vapply(spec, function(v) {
  k <- v[["key"]]
  if (!is.character(k) || length(k) != 1L || is.na(k) || !grepl("^x[1-9][0-9]*$", k))
    stop("Each model term needs its original column key, for example x1.")
  k
}, ""))
if (anyDuplicated(keys) || !all(keys %in% names(d)))
  stop("Model terms must refer to different, available data columns.")
stopifnot(all(c("treated", keys) %in% names(d)), !anyDuplicated(names(d)),
          is.numeric(d$treated), all(d$treated %in% 0:1))
a <- d$treated == 1
stopifnot(sum(a) >= 2L, sum(!a) >= 2L)
model_data <- d[c("treated", keys)]
term <- character(length(spec))
checks <- list()
main <- vector("list", length(spec))
measure <- function(label, x, indicator = FALSE) {
  list(label = label, value = as.numeric(x), indicator = indicator)
}
for (i in seq_along(spec)) {
  v <- spec[[i]]
  key <- keys[i]
  x <- d[[key]]
  stopifnot(is.character(v$name), length(v$name) == 1L, !is.na(v$name),
            is.character(v$kind), length(v$kind) == 1L,
            v$kind %in% c("linear", "quadratic", "spline", "factor"))
  if (v$kind == "factor") {
    # Keep the first category as the reference. Check all categories for balance.
    stopifnot(is.character(v$levels), length(v$levels) >= 2L, !anyNA(v$levels),
              !anyDuplicated(v$levels))
    f <- factor(x, levels = v$levels)
    stopifnot(!anyNA(f), all(table(f, a) > 0))
    contrasts(f) <- contr.treatment(levels(f))
    model_data[[key]] <- f
    term[i] <- key
    indicators <- lapply(levels(f), function(level) {
      measure(paste(v$name, "=", level), f == level, TRUE)
    })
    main[[i]] <- indicators[-1]
    checks <- c(checks, indicators)
  } else {
    # Scale for stability. Balance is assessed in the original units.
    # Natural splines have two internal knots at the sample tertiles.
    stopifnot(is.numeric(x), all(is.finite(x)), sd(x) > 0)
    model_data[[key]] <- as.numeric(scale(x - x[1L]))
    term[i] <- switch(v$kind, linear = key,
                      quadratic = sprintf("%s + I(%s^2)", key, key),
                      spline = sprintf("splines::ns(%s, df = 3)", key))
    main[[i]] <- list(measure(v$name, x))
    checks <- c(checks, main[[i]])
    if (v$name == "Age (training)") {
      # An additional distribution check from the training example.
      checks <- c(checks, list(measure("Under 25", x < 25, TRUE)))
    }
    if (v$kind == "quadratic") {
      checks <- c(checks, list(measure(paste0(v$name, "\u00b2"), x^2)))
    }
  }
}
if (!is.null(interactionKeys)) {
  # Bind both sides by key even if the user has edited the list order.
  if (!is.character(interactionKeys) || length(interactionKeys) != 2L ||
      anyDuplicated(interactionKeys) || !all(interactionKeys %in% keys))
    stop("The interaction needs two different terms that are still in the model.")
  left <- match(interactionKeys[1], keys)
  right <- match(interactionKeys[2], keys)
  term <- c(term, sprintf("(%s):(%s)", term[left], term[right]))
  for (u in main[[left]]) for (v in main[[right]]) {
    product <- measure(paste(u$label, "\u00d7", v$label), u$value * v$value,
                       u$indicator && v$indicator)
    checks <- c(checks, list(product))
  }
}

# 2. Fit the treatment probabilities. Only fixed x1, x2, ... identifiers and
# built-in term templates enter the formula. Workbook labels remain data.
treatment_formula <- reformulate(term, response = "treated")
fit <- glm(treatment_formula, data = model_data, family = binomial(),
           na.action = na.fail, control = glm.control(epsilon = 1e-12, maxit = 60))
ps <- fitted(fit)
stopifnot(fit$converged, !fit$boundary, all(is.finite(coef(fit))),
          all(ps > 1e-10 & ps < 1 - 1e-10))

# 3. Construct the comparison using baseline information only.
if (!exists("matching", inherits = FALSE)) matching <- NULL
worksheet <- if ("row" %in% names(d)) d$row else seq_along(a)
if (!is.null(matching)) {
  # Match each treated person to the nearest remaining control. Stable
  # sorting keeps worksheet order for tied scores. Break equal distances
  # by proximity in this ordering, then favour the left neighbour.
  stopifnot(target == "ATT", matching$order %in% c("largest", "data"))
  distance <- ps
  width <- Inf
  if (!is.null(matching$caliper)) {
    stopifnot(length(matching$caliper) == 1L, is.numeric(matching$caliper),
              is.finite(matching$caliper), matching$caliper > 0)
    distance <- fit$linear.predictors
    spread <- sd(distance - distance[1L])
    width <- matching$caliper * spread
    if (!is.finite(width) || width <= 0 ||
        spread <= 64 * .Machine$double.eps * max(1, abs(distance)))
      stop("The caliper has no usable width. Check the model and caliper.")
  }
  # Scores that are equal in theory can differ in their last digits. Give each
  # run of them one value, so that rounding decides no pair.
  sorted <- order(distance, method = "radix")
  new_value <- c(TRUE, diff(distance[sorted]) > 64 * .Machine$double.eps * max(1, abs(distance)))
  distance[sorted] <- distance[sorted][which(new_value)[cumsum(new_value)]]
  nearest <- function(a, distance, priority, width) {
    treated <- which(a)
    if (priority == "largest")
      treated <- treated[order(-distance[treated], method = "radix")]
    ordered <- order(distance, method = "radix")
    position <- order(ordered)
    controls <- ordered[!a[ordered]]
    # Each search starts between two controls. When a control is used,
    # the two links skip it on future searches. The ends have infinite gap.
    start <- findInterval(position[treated], position[controls]) + 1L
    pool <- c(NA_integer_, controls, NA_integer_)
    left <- right <- seq_along(pool)
    chosen <- rep(NA_integer_, length(treated))
    for (k in seq_along(treated)) {
      lo <- start[k]
      hi <- lo + 1L
      while (left[lo] != lo) {
        left[lo] <- left[left[lo]]
        lo <- left[lo]
      }
      while (right[hi] != hi) {
        right[hi] <- right[right[hi]]
        hi <- right[hi]
      }
      x <- distance[treated[k]]
      lower <- if (lo > 1L) x - distance[pool[lo]] else Inf
      upper <- if (hi < length(pool)) distance[pool[hi]] - x else Inf
      if (!is.finite(min(lower, upper))) break
      if (min(lower, upper) > width) next
      best <- if (lower < upper) lo else hi
      if (lower == upper &&
          position[treated[k]] - position[pool[lo]] <= position[pool[hi]] - position[treated[k]])
        best <- lo
      chosen[k] <- pool[best]
      left[best] <- best - 1L
      right[best] <- best + 1L
    }
    keep <- which(!is.na(chosen))
    keep <- keep[order(treated[keep])]
    list(treated = treated[keep], control = chosen[keep])
  }
  fittedPairs <- nearest(a, distance, matching$order, width)
  # Always use the new fit. Compare worksheet rows pair by pair, because the
  # rows of d may have been put in another order since the report.
  selected <- fittedPairs
  tr <- selected$treated
  co <- selected$control
  if (exists("reportedMatch", inherits = FALSE) && !is.null(reportedMatch)) {
    reviewed <- reportedMatch$control[match(worksheet[tr], reportedMatch$treated)]
    if (length(tr) != length(reportedMatch$treated) || anyNA(reviewed) || any(worksheet[co] != reviewed))
      message("Matches differ from the reviewed design. Using the new matches. Review balance and retention.")
  }
  if (!length(tr)) stop("No pairs found. Review overlap and the caliper.")
  stopifnot(length(tr) == length(co), all(a[tr]), all(!a[co]),
            !anyDuplicated(c(tr, co)), all(abs(distance[tr] - distance[co]) <= width + 1e-8))
  matched_pairs <- data.frame(pair = seq_along(tr),
      treated_row = worksheet[tr], control_row = worksheet[co],
      treated_score = ps[tr], control_score = ps[co],
      gap = abs(distance[tr] - distance[co]), row.names = NULL)
  # Unit weights for matched people and zero for unmatched people.
  w <- numeric(length(a))
  w[c(tr, co)] <- 1
  cat("Matched pairs", length(tr), "\n")
  if (sum(a) > length(tr))
    message("Some treated people were unmatched. The comparison describes the matched subset.")
  print(head(matched_pairs))
} else {
  # ATT targets the treated group, ATE the full study population and ATO the
  # population with treatment overlap. These weights are untrimmed.
  w <- switch(target,
              ATT = ifelse(a, 1, ps / (1 - ps)),
              ATE = ifelse(a, 1 / ps, 1 / (1 - ps)),
              ATO = ifelse(a, 1 - ps, ps))
}
scores <- data.frame(row = worksheet, treated = d$treated, propensity = ps, weight = w)
if (!is.null(matching)) {
  scores$pair <- NA_integer_
  scores$pair[tr] <- scores$pair[co] <- seq_along(tr)
}

# Inspect overlap, matched counts or effective sample sizes (ESS).
# ESS reflects concentration of weights. It can be much smaller than n.
summarise_group <- function(g) {
  v <- w[g]
  limits <- range(ps[!g])
  outside <- sum(ps[g] < limits[1] | ps[g] > limits[2])
  if (!is.null(matching))
    return(c(n = sum(g), matched = sum(v), unmatched = sum(v == 0),
             min_score = min(ps[g]), max_score = max(ps[g]), outside_other_range = outside))
  c(n = sum(g), ESS = sum(v)^2 / sum(v^2), median = median(v),
    p95 = unname(quantile(v, .95)), p99 = unname(quantile(v, .99)),
    maximum = max(v), min_score = min(ps[g]), max_score = max(ps[g]),
    outside_other_range = outside)
}
diagnostics <- rbind(treated = summarise_group(a), control = summarise_group(!a))
print(treatment_formula)
print(round(diagnostics, 4))
if (any(ps < .01 | ps > .99)) message("Check the rows with extreme probabilities.")

# 4. Compare means and proportions before and after matching or weighting.
# SMD is the treated minus control difference on a fixed unweighted scale.
# Use the original treated variance for ATT and the average of both original
# variances for ATE and ATO. Indicator variances use p(1-p).
compare <- function(item) {
  origin <- if (item$indicator) 0 else item$value[1L]
  z <- item$value - origin
  variance <- function(x) if (item$indicator) mean(x) * (1 - mean(x)) else var(x)
  denom <- if (target == "ATT") sqrt(variance(z[a])) else
    sqrt((variance(z[a]) + variance(z[!a])) / 2)
  if (denom == 0) denom <- NA_real_
  t0 <- mean(z[a])
  c0 <- mean(z[!a])
  t1 <- weighted.mean(z[a], w[a])
  c1 <- weighted.mean(z[!a], w[!a])
  data.frame(label = item$label, t0=origin+t0, c0=origin+c0, t1=origin+t1, c1=origin+c1,
             smd0 = (t0 - c0)/denom, smd1 = (t1 - c1)/denom, stringsAsFactors = FALSE)
}
balance <- do.call(rbind, lapply(checks, compare))
print(balance, row.names = FALSE, digits = 4)
if (anyNA(balance$smd1) || any(abs(balance$smd1) > .10)) {
  message("Review residual imbalance. The 0.10 guide is a prompt for judgement.")
}

# Run plot_design() to compare empirical distributions without smoothing.
plot_design <- function() {
  old <- par(mfrow = c(1, 2), mar = c(4, 4, 3, 1))
  on.exit(par(old))
  cols <- c("#116B7A", "#AC4B16")
  for (weighted in c(FALSE, TRUE)) {
    wt <- if (weighted) w else rep(1, length(w))
    method <- if (is.null(matching)) "weighting" else "matching"
    plot(0, type = "n", xlim = c(0, 1), ylim = c(0, 1),
         xlab = "Propensity score", ylab = "Cumulative proportion",
         main = paste(if (weighted) "After" else "Before", method))
    for (i in 1:2) {
      j <- which(a == (i == 1))
      j <- j[order(ps[j])]
      lines(c(0, ps[j], 1), c(0, cumsum(wt[j])/sum(wt[j]), 1),
            type = "s", col = cols[i], lty = i, lwd = 2)
    }
    legend("bottomright", c("Treated", "Control"), col = cols, lty = 1:2, lwd = 2, bty = "n")
  }
}
if (interactive()) plot_design()

# 5. Compare outcomes only if the reviewed report included an effect.
# A causal interpretation also requires adequate overlap, consistency and
# control of confounding. Measured balance alone cannot establish this.
if (includeEffect) {
  stopifnot("outcome" %in% names(d), is.numeric(d$outcome), all(is.finite(d$outcome)),
            is.logical(binary), length(binary) == 1L, !is.na(binary))
  y <- d$outcome
  if (binary) stopifnot(all(y %in% 0:1))
}
if (includeEffect && !is.null(matching)) {
  # Inference is conditional on the selected pairs. The paired t interval
  # excludes uncertainty from fitting the scores and selecting the design.
  delta <- y[tr] - y[co]
  if (length(delta) < 2L || !is.finite(sd(delta)) || sd(delta) <= 0)
    stop("The paired interval requires at least two distinct pair differences.")
  difference <- mean(delta)
  se <- sd(delta) / sqrt(length(delta))
  ci <- difference + qt(c(.025, .975), df = length(delta) - 1L) * se
  effect <- c(treated = mean(y[tr]), control = mean(y[co]), difference = difference,
              SE = se, lower95 = ci[1], upper95 = ci[2])
  print(if (binary) "Paired risk difference (proportion scale)" else "Paired mean difference")
  print(effect)
}
if (includeEffect && is.null(matching)) {
  # With an intercept, centring leaves the treatment contrast unchanged.
  # Work on that scale for the regression and its influence contributions.
  origin <- y[1L]
  centered <- y - origin
  stopifnot(var(centered[a]) > 0, var(centered[!a]) > 0)
  regression <- lm(outcome ~ treated, data = data.frame(outcome=centered, treated=d$treated), weights = w)
  difference <- unname(coef(regression)[2])
  mu1 <- weighted.mean(centered[a], w[a])
  mu0 <- weighted.mean(centered[!a], w[!a])

  # Joint sandwich (HC0). Start with the fixed-weight contribution from
  # each observation, then include estimation of the treatment model.
  # slope is the derivative of log(weight) with respect to logit(ps).
  direct <- ifelse(a, w * (centered - mu1) / sum(w[a]), -w * (centered - mu0) / sum(w[!a]))
  slope <- switch(target, ATT = ifelse(a, 0, 1), ATE = ifelse(a, ps - 1, ps),
                  ATO = ifelse(a, -ps, 1 - ps))
  X <- model.matrix(fit)
  information <- crossprod(X, X * (ps * (1 - ps)))
  gradient <- crossprod(X, direct * slope)
  influence <- direct + (d$treated - ps) * drop(X %*% solve(information, gradient))
  se <- sqrt(sum(influence^2))
  stopifnot(is.finite(se), se > 0)
  ci <- difference + qnorm(c(.025, .975)) * se
  effect <- c(treated = origin + mu1, control = origin + mu0, difference = difference,
              SE = se, lower95 = ci[1], upper95 = ci[2])
  print(if (binary) "Risk difference (proportion scale)" else "Mean difference")
  print(effect)
}
