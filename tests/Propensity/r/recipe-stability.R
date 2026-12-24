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

# A reviewed match is compared pair by pair, whatever the order of the rows of d.
rematch <- function(d, reviewed) {
  e <- list2env(list(d=d, spec=list(list(key="x1", name="X", kind="linear", levels=NULL)),
                     matching=list(order="largest", caliper=NULL), target="ATT", interactionKeys=NULL,
                     binary=FALSE, reportedMatch=reviewed, includeEffect=FALSE), parent=globalenv())
  said <- character()
  invisible(capture.output(withCallingHandlers(sys.source(recipe, envir=e), message=function(m) {
    said <<- c(said, conditionMessage(m))
    invokeRestart("muffleMessage")
  })))
  list(differ=any(grepl("Matches differ from the reviewed design", said, fixed=TRUE)),
       treated=e$matched_pairs$treated_row, control=e$matched_pairs$control_row)
}
pairs <- function(m) sort(paste(m$treated, m$control))
k <- 1:40
d <- data.frame(row=k+1, treated=as.integer(k%%3==0), x1=(k*17)%%41 + k/100)
stopifnot(!anyDuplicated(d$x1))
first <- rematch(d, NULL)
stopifnot(!first$differ, length(first$treated)==13L, !rematch(d, first)$differ)
turned <- rematch(d[rev(seq_len(nrow(d))), ], first)
stopifnot(!identical(turned$treated, first$treated), identical(pairs(turned), pairs(first)), !turned$differ)
swapped <- first
swapped$control[1:2] <- first$control[2:1]
stopifnot(rematch(d, swapped)$differ)
stopifnot(rematch(d, list(treated=first$treated[-1L], control=first$control[-1L]))$differ)
edited <- d
edited$x1[first$treated[1L]-1L] <- 60
changed <- rematch(edited, first)
stopifnot(!identical(pairs(changed), pairs(first)), changed$differ)
cat("Reviewed pairs recognised in any row order, 3 real changes reported.\n")
