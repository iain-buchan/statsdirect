# Retain each addition's rounding error until all the observations have
# contributed. The ordinary running sum loses the 1 in 1e16 + 1 - 1e16.
# Scale by a power of two when the sum could overflow before division.
sd_summary_total <- function(x, divisor = 1) {
  if (!length(x)) return(0)
  if (any(!is.finite(x))) stop("Summary values must be finite.")
  factor <- if (max(abs(x)) > .Machine$double.xmax / length(x)) 2^ceiling(log2(length(x))) else 1
  parts <- numeric()
  for (a in x / factor) {
    keep <- 0L
    for (b in parts) {
      if (abs(a) < abs(b)) {
        swap <- a
        a <- b
        b <- swap
      }
      high <- a + b
      low <- b - (high - a)
      if (low != 0) {
        keep <- keep + 1L
        parts[keep] <- low
      }
      a <- high
    }
    parts <- c(parts[seq_len(keep)], a)
  }
  (sum(parts) / divisor) * factor
}

# Retain the low part of a weighted product too. Otherwise a unit can
# disappear before summation, as in 1e16 - 3 * 3333333333333333.
sd_summary_weighted <- function(x, w, total) {
  if (all(x == x[1L])) return(x[1L])
  # Split each factor at the 26th significant bit.
  # Halve very large readings so that rounding the upper part is safe.
  scale <- if (max(abs(x)) > 2^1022) 2 else 1
  x <- x / scale
  upper <- function(y) {
    step <- 2^pmax(-1074, floor(log2(abs(y))) - 25)
    round(y / step) * step
  }
  a <- upper(x)
  b <- upper(w)
  product <- x * w
  error <- ((a * b - product) + (x - a) * b + a * (w - b)) + (x - a) * (w - b)
  sd_summary_total(c(product, error), total) * scale
}

# Use the original weights for the mean. The weights for the variance sum
# to n, with divisor n - 1 as in the report. Missing rows have been removed.
sd_summary <- function(x, weight = NULL) {
  n <- length(x)
  if (!n) stop("The summary needs at least one measurement.")
  if (any(!is.finite(x))) stop("Summary values must be finite.")
  if (is.null(weight)) weight <- rep(1, n)
  if (length(weight) != n || any(!is.finite(weight) | weight <= 0))
    stop("The retained weights must be positive and finite.")
  unit <- function(size) if (size == 0) 1 else 2^min(1023, max(-1022, floor(log2(size))))
  if (all(weight == weight[1L])) {
    w <- rep(1, n)
    centre <- if (all(x == x[1L])) x[1L] else sd_summary_total(x, n)
  } else {
    # Common scaling leaves the weights' ratios unchanged.
    relative <- weight / unit(max(weight)) / 2
    if (any(relative == 0)) stop("The weights span too wide a range to summarise reliably.")
    total <- sd_summary_total(relative)
    w <- relative * (n / total)
    centre <- sd_summary_weighted(x, relative, total)
  }

  # Subtract on a safe scale, then centre the remaining distances again.
  # This retains the spread even when the mean is between adjacent doubles.
  scale <- unit(max(abs(x)))
  d <- x / scale - centre / scale
  d <- d - sd_summary_total(w * d, n)
  moment <- function(k) sum(w * d^k) / n
  variance <- deviation <- se <- skew <- kurt <- NA_real_
  if (n > 1L) {
    v <- sum(w * d^2) / (n - 1L)
    deviation <- sqrt(v) * scale
    se <- (sqrt(v) / sqrt(n)) * scale
    variance <- v * scale * scale
    if (variance == 0 && deviation != 0) variance <- NA_real_
    if (n > 3L && v > 0) {
      skew <- moment(3) / moment(2)^1.5
      kurt <- moment(4) / moment(2)^2
    }
  }
  geometric <- NA_real_
  if (all(x > 0)) {
    # A constant stays exactly constant. For close readings evaluate the
    # small proportional change rather than rounding the log of the level.
    geometric <- if (min(x) >= max(x) / 2) {
      shift <- sum(w * log1p((x - x[1L]) / x[1L])) / n
      x[1L] + x[1L] * expm1(shift)
    } else exp(sum(w * log(x)) / n)
  }
  list(mean = centre, variance = variance, sd = deviation, se = se, geometric = geometric,
       skewness = skew, kurtosis = kurt, moment = moment, weights = w)
}

# Keep the usual report precision unless it would erase a measurement or
# merge distinct limits. Asterisks denote unavailable figures.
sd_summary_text <- function(x, digits = 6L, neighbours = x) {
  ordinary <- function(y) formatC(round(y, digits) + 0, digits = digits, format = "f", drop0trailing = TRUE)
  text <- ordinary(x)
  choices <- unique(neighbours[is.finite(neighbours)])
  labels <- ordinary(choices)
  narrow <- labels[duplicated(labels)]
  precise <- is.finite(x) & ((x != 0 & text %in% c("0", "-0")) | text %in% narrow | abs(x) >= 1e14)
  text[precise] <- sprintf("%.17g", x[precise])
  text[!is.finite(x)] <- "*"
  text
}
