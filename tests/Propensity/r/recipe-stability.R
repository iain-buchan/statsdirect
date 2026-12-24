# Rscript --vanilla recipe-stability.R <analysis.R>
# Same linear and categorical designs as the Mac parity cases.
recipe <- commandArgs(TRUE)[1]
run <- function(d, kind = "linear", match = FALSE, width = .2, target = "ATT") {
  e <- list2env(list(d=d, spec=list(list(key="x1", name="X", kind=kind,
                          levels=if (kind=="factor") as.character(seq_len(max(d$x1))) else NULL)),
                     matching=if (match) list(order="largest", caliper=width) else NULL,
                     target=target, interactionKeys=NULL, binary=FALSE,
                     reportedMatch=NULL, includeEffect="outcome" %in% names(d)), parent=globalenv())
  invisible(capture.output(suppressMessages(sys.source(recipe, envir=e))))
  e
}
cases <- 0L
for (n in 16:18) for (kind in c("linear", "factor")) {
  d <- data.frame(treated=rep(1:0, c(n, 2*n)), x1=rep(seq_len(n), 3))
  for (block in c(TRUE, FALSE)) for (reverse in c(TRUE, FALSE)) {
    idx <- if (block) seq_len(nrow(d)) else order(d$x1)
    sample <- d[if (reverse) rev(idx) else idx, ]
    error <- tryCatch({run(sample, kind, TRUE); ""}, error=conditionMessage)
    stopifnot(grepl("no usable width", error, fixed=TRUE))
    tied <- run(sample, kind, TRUE, NULL)
    stopifnot(length(tied$tr)==n, !anyDuplicated(tied$co))
    # Give the highest level one more control and the lowest one fewer.
    sample$x1[which(!sample$treated & sample$x1 == 1)[1L]] <- n
    real <- run(sample, kind, TRUE)
    stopifnot(real$width > 1e-6, length(real$tr) > 0L)
    cases <- cases + 1L
  }
}
stopifnot(cases == 24L)
cat("24 flat calipers refused, 24 no-caliper ties and 24 positive spreads retained.\n")

i <- 0:12
d <- data.frame(treated=as.integer(i%%3==1 | i%%7==2), x1=i%%3, outcome=sin(i))
for (target in c("ATT","ATE","ATO")) {
  small <- run(d, target=target)
  large <- run(transform(d, x1=x1+9e14), target=target)
  stopifnot(max(abs(small$ps-large$ps)) < 1e-10,
            abs(small$balance$smd0-large$balance$smd0) < 1e-10,
            abs(small$balance$smd1-large$balance$smd1) < 1e-10,
            max(abs(small$effect-large$effect)) < 1e-10)
  if (target=="ATT") {
    stopifnot(abs(large$balance$smd1 + .10240012) < 1e-7, abs(large$balance$smd1) > .10)
    cat(sprintf("Shifted ATT adjusted SMD %.9f still triggers review.\n", large$balance$smd1))
  }
}
a <- rep(1:0, each=2000L)
d <- data.frame(treated=a, x1=rep(1:1000,4), outcome=2*(seq_along(a)%%2)+a)
for (target in c("ATT","ATE","ATO")) {
  small <- run(d, target=target)
  large <- run(transform(d, outcome=outcome+5e14), target=target)
  stopifnot(abs(small$difference-1) < 1e-10, abs(large$difference-1) < 1e-10,
            max(abs(large$effect[3:6]-small$effect[3:6])) < 1e-10,
            all(large$effect[1:2]-5e14 == c(2,1)))
}
cat("6 shift comparisons passed across ATT, ATE and ATO.\n")
