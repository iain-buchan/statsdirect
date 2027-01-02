# StatsDirect recipe: Kruskal-Wallis test with its adjustment for ties, as the help shows it in R.
# From the help's R code (nonparametric_methods/kruskal_wallis.htm); the data and settings above come from the run.
# data: yield... = data
# titles: yield
# settings: confidence = confidence, sided = sided

# Kruskal-Wallis test: the StatsDirect help example (Conover 1999, p. 291) in R
yield <- lapply(yield, function(v) v[!is.na(v)])    # missing values are left out
# A group is a selected column. Display names can repeat and alphabetical
# factor levels would put the mean ranks in a different order from the sizes.
ni <- lengths(yield)
k <- length(ni)
if (k < 2L || any(ni == 0L)) stop("Select at least two groups with observations in every group.")
y <- unlist(yield, use.names = FALSE)
g <- factor(rep.int(seq_along(yield), ni))
N <- as.double(length(y))
if (all(y == y[1])) stop("The Kruskal-Wallis test requires observations that are not all the same.")
labels <- names(yield)
if (is.null(labels)) labels <- rep("", k)
blank <- is.na(labels) | !nzchar(trimws(labels))
labels[blank] <- paste("Group", which(blank))
repeated <- duplicated(labels) | duplicated(labels, fromLast = TRUE)
if (any(repeated)) labels[repeated] <- paste0(labels[repeated], " [", which(repeated), "]")
labels <- make.unique(labels, sep = " ")
if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95
alpha <- min(confidence, 1 - confidence)
one_sided <- identical(as.character(sided), "1")

# Count ties on the midranks. R's table() can give different observations
# the same text label, even for consecutive whole numbers above 10^15.
# Ranking the midranks again retains exactly the same order and ties.
r <- rank(y)
standard <- kruskal.test(r, g)
print(standard)
pv <- function(p) if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else paste("P =", round(p, 4))

# Mean ranks, and T before and after the adjustment for ties
meanrank <- setNames(as.numeric(tapply(r, g, mean)), labels)
T0 <- 12 / (N * (N + 1)) * sum(ni * meanrank^2) - 3 * (N + 1)
ties <- table(r)
Tadj <- T0 / (1 - sum(ties^3 - ties) / (N^3 - N))
sd_table(Group = labels, "Mean rank" = round(meanrank, 2))
cat(sprintf("Groups = %d   df = %d   Total observations = %.0f\n", k, k - 1, N))
cat(sprintf("T = %.6f   %s\n", T0, pv(pchisq(T0, k - 1, lower.tail = FALSE))))
if (any(ties > 1L))
  cat(sprintf("Adjusted for ties: T = %.6f   %s\n", Tadj, pv(pchisq(Tadj, k - 1, lower.tail = FALSE))))

# All pairwise comparisons (Dwass-Steel-Critchlow-Fligner): for each pair a
# Mann-Whitney statistic from the ranks within the pair, with its variance
# adjusted for ties, referred to the studentized range for k groups
pairs <- combn(k, 2)
comparison_labels <- probabilities <- character(ncol(pairs))
if (!one_sided) {
  cat("Dwass-Steel-Critchlow-Fligner pairwise comparisons\n")
  cat("Critical q (range) =", round(qtukey(1 - alpha, k, Inf), 5), "\n")
  q_values <- character(ncol(pairs))
  for (j in seq_len(ncol(pairs))) {
    a <- yield[[pairs[1, j]]]
    b <- yield[[pairs[2, j]]]
    # Products of sample sizes can exceed the integer range.
    na <- as.double(length(a))
    nb <- as.double(length(b))
    rp <- rank(c(a, b))
    tp <- table(rp)
    v <- na * nb / 12 * (na + nb + 1 - sum(tp^3 - tp) / ((na + nb) * (na + nb - 1)))
    q <- sqrt(2) * (sum(rp[1:na]) - na * (na + nb + 1) / 2) / sqrt(v)
    comparison_labels[j] <- paste(labels[pairs[1, j]], "vs", labels[pairs[2, j]])
    q_values[j] <- if (is.na(q)) "*" else sprintf("%.6f", abs(q))
    probabilities[j] <- pv(ptukey(abs(q), k, Inf, lower.tail = FALSE))
  }
  sd_table(Comparison = comparison_labels, "|q|" = q_values, P = probabilities)
}

# All pairwise comparisons (Conover-Iman): differences between mean ranks
# against t with N - k degrees of freedom, using the adjusted T
s2 <- (sum(r^2) - N * (N + 1)^2 / 4) / (N - 1)
tails <- if (one_sided) 1 else 2
critical_t <- if (N > k) qt(alpha / tails, N - k, lower.tail = FALSE) else NA_real_
cat("Conover-Iman pairwise comparisons\n")
cat("Critical t (", N - k, " df) = ", if (is.finite(critical_t)) round(critical_t, 6) else "*", "\n", sep = "")
differences <- critical_differences <- character(ncol(pairs))
for (j in seq_len(ncol(pairs))) {
  i1 <- pairs[1, j]
  i2 <- pairs[2, j]
  difference <- meanrank[i1] - meanrank[i2]
  d <- abs(difference)
  se <- if (N > k && Tadj <= N - 1) sqrt(s2 * (N - 1 - Tadj) / (N - k)) * sqrt(1 / ni[i1] + 1 / ni[i2]) else NA_real_
  comparison <- if (!one_sided) "vs" else if (difference > 0) ">" else "<"
  comparison_labels[j] <- paste(labels[i1], comparison, labels[i2])
  differences[j] <- sprintf("%.6f", d)
  critical_differences[j] <- if (is.na(se)) "*" else sprintf("%.6f", critical_t * se)
  probabilities[j] <- if (is.na(se)) "P = *" else pv(tails * pt(d / se, N - k, lower.tail = FALSE))
}
sd_table(Comparison = comparison_labels, "Absolute difference" = differences,
         "Critical difference" = critical_differences, P = probabilities)
