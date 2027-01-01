# StatsDirect recipe: Wilcoxon signed ranks test with its exact probabilities and limits, as the help shows it in R.
# From the help's R code (nonparametric_methods/wilcoxon_signed_ranks.htm); the data and settings above come from the run.
# data: first, second
# settings: confidence = gamma
# hand-edited: the selected confidence level and complete pairs or differences come from the run; ties that rounding hides

# Wilcoxon signed ranks test: the StatsDirect help example (Conover 1999) in R
if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95
pct <- paste0(100 * confidence, "%")
if (is.null(second)) {
  d <- first[!is.na(first)]                 # one column already contains differences
  retain <- d != 0
  reach <- ifelse(d == trunc(d), 0, 1e-10 * abs(d))
} else {
  keep <- complete.cases(first, second)
  x <- first[keep]
  y <- second[keep]
  d <- x - y
  # The larger reading sets the binary step. At most eight steps can cancel
  # a difference and four per observation can account for a tie. Whole
  # readings are exact. Keep the original differences for the Walsh limits.
  scale <- pmax(abs(x), abs(y))
  exponent <- floor(log2(scale))
  exponent <- exponent - (2^exponent > scale)
  four_steps <- 4 * 2^pmax(-1074, exponent - 52)
  bound <- ifelse(x == trunc(x) & y == trunc(y), 0, 2.5e-15 * scale)
  retain <- abs(d) > pmin(bound, 2 * four_steps)
  reach <- pmin(bound, four_steps)
}
n <- length(d)
nz <- d[retain]
if (!length(nz)) stop("All differences are zero; at least one non-zero difference is required.")

# Settle only differences within reach of the first in each group. This
# keeps 0.4 - 0.3 and 0.3 - 0.2 tied without rounding every rank to a fixed
# number of digits. Use the smallest reach for each repeated magnitude.
size <- abs(nz)
reach <- reach[retain]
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
