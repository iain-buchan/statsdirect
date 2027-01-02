# StatsDirect recipe: Wilcoxon signed ranks test with its exact probabilities and limits, as the help shows it in R.
# From the help's R code (nonparametric_methods/wilcoxon_signed_ranks.htm); the data and settings above come from the run.
# data: first, second
# settings: confidence = gamma
# hand-edited: the selected confidence level and complete pairs or differences come from the run; ties that rounding hides

# Wilcoxon signed ranks test: the StatsDirect help example (Conover 1999) in R
if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95
pct <- paste0(100 * confidence, "%")
if (is.null(second)) {
  x <- first[!is.na(first)]                 # one column already contains differences
  y <- numeric(length(x))
} else {
  keep <- complete.cases(first, second)
  x <- first[keep]
  y <- second[keep]
}
d <- x - y
# Preserve the readings. Apply the worksheet's decisions only to the
# complete differences for this calculation, in their original order.
zero <- attr(first, "sd.zero", exact = TRUE)
if (length(zero)) {
  if (anyNA(zero) || anyDuplicated(zero) || any(zero < 1 | zero > length(d)) ||
      (any(x != 0) && any(y != 0)) || any(abs(d[zero]) > max(abs(d)) * 1e-9))
    stop("The differences have changed. Run signed ranks again in StatsDirect.")
  d[zero] <- 0
  cat("Formula remainders treated as zero =", length(zero), "\n")
}
binary_step <- function(scale) {
  exponent <- floor(log2(scale))
  exponent <- exponent - (2^exponent > scale)
  2^pmax(-1074, exponent - 52)
}
# Only genuine pairs can cancel. Keep the original differences for the
# signs and Walsh limits. Whole readings are exact.
scale <- pmax(abs(x), abs(y))
four_steps <- 4 * binary_step(scale)
bound <- ifelse(x == trunc(x) & y == trunc(y), 0, 2.5e-15 * scale)
supplied <- x == 0 | y == 0
# New records distinguish measured pairs from calculated remainders.
# Keep the earlier cancellation rule when replaying older reports.
if (isTRUE(attr(first, "sd.measured", exact = TRUE))) {
  close <- d != 0 & abs(d) <= pmin(bound, 2 * four_steps)
  if (any(close) || any(d != 0 & abs(d) <= max(abs(d)) * 1e-9))
    cat("Very small differences retained. Check the precision of measured and pasted values. Use ROUND if needed.\n")
  supplied <- supplied | close
}
retain <- d != 0 & (supplied | abs(d) > pmin(bound, 2 * four_steps))
reach <- pmin(bound, four_steps)
if (isTRUE(attr(first, "sd.measured", exact = TRUE))) {
  magnitude <- abs(d[close])
  reach[close] <- ifelse(magnitude == trunc(magnitude), 0, pmin(2.5e-15*magnitude, 4*binary_step(magnitude)))
}
n <- length(d)
nz <- d[retain]
if (!length(nz)) stop("All differences are zero; at least one non-zero difference is required.")

size <- abs(nz)
reach <- reach[retain]
# A supplied difference can be the result of worksheet subtraction. Use
# its last set bit to recover a short decimal solely for ranking.
ix <- which(supplied[retain] & size != trunc(size) & size <= 2^32)
if (length(ix)) {
  m <- size[ix]
  figure <- binary_step(m)
  bits <- m / figure
  for (j in 1:52) {
    even <- bits %% 2 == 0
    if (!any(even)) break
    bits[even] <- bits[even] / 2
    figure[even] <- 2 * figure[even]
  }
  for (power in 10^(0:9)) {
    units <- m * power
    nearest <- round(units) / power
    off <- abs(m - nearest)
    recover <- units <= 2^32 & nearest != 0 & off <= pmin(1e-10, 1e-10*m) & off < 2*figure
    m[recover] <- nearest[recover]
  }
  size[ix] <- m
  reach[ix] <- ifelse(m == trunc(m), 0, pmin(2.5e-15*m, 4*binary_step(m)))
}

# Use the smallest reach for a repeated magnitude. Compare each further
# difference with the first in its group.
ordered <- order(size, reach)
distinct <- ordered[!duplicated(size[ordered])]
group <- distinct
first_in_group <- 1L
for (j in seq_along(distinct)) {
  i <- distinct[j]
  ref <- distinct[first_in_group]
  if (size[i] - size[ref] > reach[i] + reach[ref]) first_in_group <- j
  group[j] <- distinct[first_in_group]
}
size <- size[group[match(size, size[distinct])]]

# The standard R test after setting zero differences aside, as StatsDirect does.
# R 4.6 or later supports exact tied ranks. The report's explicit calculation
# below also works in older R versions, which otherwise approximate tied data.
print(wilcox.test(sign(nz) * size, exact = length(nz) <= 200, correct = FALSE, digits.rank = Inf))

# Number of non-zero differences and the sum of ranks for positive differences
r <- rank(size)                           # tied values share a mid-rank
Tplus <- sum(r[nz > 0])
cat("Number of non-zero differences ranked =", length(nz), "\n")
cat("Sum of ranks for positive differences =", format(Tplus, digits = 15, scientific = FALSE), "\n")

if (length(nz) <= 200) {
  # Exact sign assignments, allowing ties: double the mid-ranks to make integers.
  p <- 1
  for (v in 2 * r) p <- (c(p, numeric(v)) + c(numeric(v), p)) / 2
  w <- 2 * Tplus + 1
  lower <- sum(p[1:w])
  upper <- sum(p[w:length(p)])
  cat("Exact probability", if (anyDuplicated(size)) " (adjusted for ties)", ":\n", sep = "")
} else {
  # The report uses this normal approximation above 200 non-zero differences,
  # with no continuity correction and with the variance of the actual ranks.
  z <- sum(sign(nz) * r) / sqrt(sum(r^2))
  lower <- pnorm(z)
  upper <- pnorm(z, lower.tail = FALSE)
  cat("Normalised statistic", if (anyDuplicated(size)) " (adjusted for ties)",
      " = ", z, "\n", sep = "")
}
cat("Lower side P =", round(lower, 4), "  Upper side P =", round(upper, 4),
    "  Two sided P =", round(min(1, 2 * min(lower, upper)), 4), "\n")

# The confidence interval uses all pairs, including zero differences. Its limits
# are the Kth smallest and largest Walsh averages (each difference is also paired
# with itself). StatsDirect uses exact K below 200 pairs and normal K from 200.
# R's qsignrank can overflow for large n, so it is not used in that branch.
alpha <- (1 - confidence) / 2
K <- if (n < 4) 0 else if (n < 200) qsignrank(alpha, n) else
  floor(n * (n + 1) / 4 + qnorm(alpha) * sqrt(n * (n + 1) * (2 * n + 1) / 24)) + 1
a <- outer(d, d, "+") / 2
a <- sort(a[upper.tri(a, diag = TRUE)])
if (length(nz) >= 4 && K > 0) {
  # Exact attained coverage is available through 1,000 pairs. Beyond that the
  # report labels the selected coverage approximate; psignrank also overflows.
  coverage <- if (n <= 1000) 1 - 2 * psignrank(K - 1, n) else confidence
  cat(sprintf("%s%.1f%% confidence interval for difference between population medians:\n",
              if (n > 1000) "Approximate " else "", 100 * coverage))
  cat(sprintf("K = %.0f%s   Median difference = %g (%g to %g)\n",
              K, if (n >= 200) " (approx)" else "", median(a), a[K], rev(a)[K]))
} else {
  reason <- if (length(nz) < 4) "fewer than four non-zero differences" else "too few pairs at this confidence level"
  cat(sprintf("Median difference = %g (interval unavailable: %s)\n", median(a), reason))
}
