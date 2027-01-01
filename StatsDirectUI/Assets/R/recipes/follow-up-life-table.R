# StatsDirect recipe: Follow-up life table, as the help shows it in R.
# From the help's R code (survival_analysis/follow_up_life_table.htm); the data and settings above come from the run.
# data: year = times, died = deaths, withdrawn = withdrawals
# settings: alive_at_start = natst, confidence = gamma

# Follow-up (actuarial) life table: the StatsDirect help example (Armitage and Berry
# 1994, the survival of 374 patients after surgery for a malignancy; the test workbook's
# Survival worksheet columns Year, Died and Withdrawn) in R

# Base R and the survival package have no actuarial life table (survfit() gives the
# Kaplan-Meier estimate, which treats each death time individually), so the Berkson and
# Gage table is computed from its formulae: the number at risk in an interval is reduced
# by half the withdrawals of that interval, and the probability of surviving beyond an
# interval is the product of the interval survival probabilities up to it. The last
# interval is open ended, so its probability of death is not estimated and the table
# stops at the survival to its start (StatsDirect prints * for these cells)
pct <- paste0(100 * confidence, "%")
six <- function(x) formatC(x, digits = 6, format = "f", drop0trailing = TRUE)
star <- function(x) ifelse(is.na(x), "*", six(x))
# The report omits an entire row if any of the three entries is missing.
# Pool counts at equal whole starting times, including the open interval.
keep <- complete.cases(year, died, withdrawn)
if (!any(keep)) stop("There are no complete rows for the follow-up life table.")
if (any(died[keep] < 0 | withdrawn[keep] < 0)) stop("Deaths and withdrawals must be non-negative.")
leaving <- 0
for (i in which(keep)) leaving <- leaving + (died[i] + withdrawn[i])
if (alive_at_start < leaving) stop("The number alive at the start is less than the deaths and withdrawals.")
starts <- floor(year[keep])
time <- sort(unique(starts))
counts <- rowsum(cbind(died[keep], withdrawn[keep]), match(starts, time))
deaths <- counts[, 1]
withdrawals <- counts[, 2]
k <- length(time)
closed <- seq_len(k - 1)
interval <- paste(time, "up")
if (k > 1) interval[closed] <- paste(time[closed], "to", time[-1])

# Leave the final interval open. An interval with nobody left at risk
# contributes no further deaths and does not change the survival estimate.
at_risk <- numeric(k)
at_risk[1] <- alive_at_start
for (i in closed) at_risk[i + 1] <- at_risk[i] - deaths[i] - withdrawals[i]
adj_at_risk <- at_risk[closed] - withdrawals[closed] / 2
q <- numeric(k - 1)
risk <- which(adj_at_risk > 0)
q[risk] <- deaths[risk] / adj_at_risk[risk]
p <- 1 - q
lx <- cumprod(p)
cat("Follow-up life table\n")
print(data.frame(Interval = interval, Deaths = deaths, Withdrawn = withdrawals,
                 "At risk" = at_risk, "Adj. at risk" = star(c(adj_at_risk, NA)),
                 "P(death)" = star(c(q, NA)), check.names = FALSE), row.names = FALSE)

# Greenwood's variance and log-log limits are for survival to the start
# of each interval. The report uses * when the variance is zero.
increment <- numeric(k - 1)
use <- which(p * adj_at_risk != 0)
increment[use] <- q[use] / (adj_at_risk[use] * p[use])
var_lx <- lx^2 * cumsum(increment)
known <- which(var_lx > 0)
sd_lx <- lower <- upper <- rep(NA_real_, k - 1)
ci <- rep("* to *", k)
if (length(known)) {
  sd_lx[known] <- 100 * sqrt(var_lx[known])
  s <- sqrt(var_lx[known]) / (-lx[known] * log(lx[known]))
  z <- qnorm((1 + confidence) / 2)
  lower[known] <- 100 * lx[known]^exp(z * s)
  upper[known] <- 100 * lx[known]^exp(-z * s)
  ci[known + 1] <- paste(six(lower[known]), "to", six(upper[known]))
}
survivors <- data.frame(Interval = interval, "P(survival)" = star(c(p, NA)),
                 "Survivors (lx%)" = six(100 * c(1, lx)),
                 "SD of lx%" = star(c(NA, sd_lx)),
                 ci = ci, check.names = FALSE)
names(survivors)[5] <- paste(pct, "CI for lx%")
print(survivors, row.names = FALSE)
omitted <- sum(!keep)
if (omitted == 1) cat("1 row with a blank cell was left out\n")
if (omitted > 1) cat(omitted, "rows with a blank cell were left out\n")
