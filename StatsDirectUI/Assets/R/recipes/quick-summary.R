# StatsDirect recipe: Quick descriptive statistics of a column, as the help shows them in R.
# From the help's R code (basic_descriptive_statistics/quick_summary.htm); the data and settings above come from the run.
# data: bp
# settings: confidence = gamma
# hand-edited: the confidence level and the data come from the run, as the header says

# Quick univariate summary: the StatsDirect help example (resting systolic blood
# pressure of 20 first year resident doctors, from the single sample t test) in R
missing <- sum(is.na(bp))
bp <- bp[!is.na(bp)]
if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95
pct <- paste0(100 * confidence, "%")
n <- length(bp)

stats <- sd_summary(bp)
se <- stats$se
margin <- if (n > 1L) qt((1 + confidence) / 2, n - 1) * se else NA_real_
limits <- stats$mean + c(-1, 1) * margin
# R's usual summary has different quartiles. Show the same accurate mean
# in the preliminary output as in the report below.
overview <- summary(bp)
overview["Mean"] <- stats$mean
# print.summaryDefault can round a small entry to zero beside a large one.
if (anyDuplicated(signif(unique(overview), 7)) ||
    any(overview != 0 & abs(overview) < max(abs(overview)) * 1e-4)) {
  print(noquote(setNames(sprintf("%.17g", overview), names(overview))))
} else print(overview)
q <- quantile(bp, c(0.05, 0.25, 0.5, 0.75, 0.95), type = 2)
six <- function(x) sd_summary_text(x, 6L, c(min(bp), q, max(bp), stats$mean, limits))
cat("Valid data", n, "  Missing", missing, "\n")
cat("Sum", six(sd_summary_total(bp)), "\n")
cat("Mean", six(stats$mean), "\n")
cat("Variance", six(stats$variance), "\n")
cat("Standard deviation", six(stats$sd), "\n")
cat("Variation coefficient", six(if (stats$mean != 0) stats$sd / stats$mean else NA_real_), "\n")
cat("Standard error of mean", six(se), "\n")
cat(pct, "Upper CL of mean", six(limits[2L]), "\n")
cat(pct, "Lower CL of mean", six(limits[1L]), "\n")
cat("Geometric mean", six(stats$geometric), "\n")

# Skewness and kurtosis are sqrt(b1) and b2, from the moments about the mean
# with n as the divisor. The scale cancels in both ratios.
m <- stats$moment
cat("Skewness", six(stats$skewness), "\n")
cat("Kurtosis", six(stats$kurtosis), "\n")

# The quick summary uses centile type 1: the ordered value whose cumulative
# count first exceeds pn, or the average of two values when pn is a whole
# number, which is type 2 in R
cat("Maximum", six(max(bp)), "\n")
cat("95th percentile", six(q[5]), "\n")
cat("Upper quartile", six(q[4]), "\n")
cat("Median", six(q[3]), "\n")
cat("Lower quartile", six(q[2]), "\n")
cat("Interquartile range", six(q[4] - q[2]), "\n")
cat("5th percentile", six(q[1]), "\n")
cat("Minimum", six(min(bp)), "\n")
cat("Range", six(max(bp) - min(bp)), "\n")
