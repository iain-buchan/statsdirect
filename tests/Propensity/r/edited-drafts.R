# Run guide-r with STATSDIRECT_PROPENSITY_SCRIPTS set to an empty absolute folder
# for the public Example. Rscript --vanilla edited-drafts.R <that folder> <MatchIt library>
# Run only the test harness's own scripts. This is an executable test, not an importer.
args <- commandArgs(TRUE)
stopifnot(length(args)==2L)
.libPaths(c(normalizePath(args[2]), .Library), include.site=FALSE)
library(MatchIt)
data("lalonde", package="MatchIt")
cat(R.version.string, " MatchIt", as.character(packageVersion("MatchIt")), "\n")
run <- function(id, edits=character()) {
  lines <- readLines(file.path(args[1], paste0("script-",id,".R")), warn=FALSE, encoding="UTF-8")
  at <- grep("^# 1. Check the study population", lines)
  stopifnot(length(at)==1L)
  e <- new.env(parent=globalenv())
  messages <- character()
  invisible(capture.output(withCallingHandlers(
    eval(parse(text=append(lines, edits, after=at-1L)), envir=e),
    message=function(m) {messages <<- c(messages, conditionMessage(m)); invokeRestart("muffleMessage")})))
  e$changed <- any(grepl("Using the new matches", messages, fixed=TRUE))
  e
}
terms <- c("age","educ","race","married","nodegree","re74","re75")
weight <- function(script, vars) {
  fit <- glm(reformulate(vars,"treat"), data=lalonde, family=binomial(),
             control=glm.control(epsilon=1e-12,maxit=60))
  p <- fitted(fit)
  a <- lalonde$treat == 1
  target <- mean(lalonde$re78[a])-weighted.mean(lalonde$re78[!a], (p/(1-p))[!a])
  stopifnot(max(abs(p-script$ps)) < 1e-9, abs(target-script$difference) < 1e-6)
  cat(sprintf("ATT %.8f, max score difference %.3g\n", target, max(abs(p-script$ps))))
}
full <- run(0)
stopifnot(abs(full$difference-1214.07122329)<1e-6, full$d$x1[1]==37)
weight(full, terms)
drop <- run(0, "spec <- spec[-6L]")
weight(drop, terms[-6L])
stopifnot(tail(drop$balance$label,1)=="Earnings 1975",
          abs(tail(drop$balance$t0,1)-mean(lalonde$re75[lalonde$treat==1])) < 1e-8)
weight(run(0, "spec <- rev(spec)"), terms)
weight(run(0, c("interactionKeys <- c('x1','x2')","spec <- rev(spec)")), c(terms,"age:educ"))
for (edit in c("spec[[2]]$key <- 'x1'", "spec[[2]]$key <- 'outcome'", "spec[[2]]$key <- NULL",
               "spec[[2]]$key <- 'x99'", "interactionKeys <- c('x1','x1')",
               "interactionKeys <- c('x1','x2'); spec <- spec[-1L]")) {
  why <- tryCatch({run(0, edit); ""}, error=conditionMessage)
  stopifnot(grepl("original column key|available data columns|interaction needs", why))
}
cat("6 invalid key or interaction edits refused.\n")
pairs <- function(e, study=lalonde, vars=terms, order="largest", width=NULL, changed=TRUE) {
  z <- matchit(reformulate(vars, "treat"), data=study, method="nearest", distance="glm",
               link=if (is.null(width)) "logit" else "linear.logit", m.order=order,
               caliper=width, std.caliper=TRUE, estimand="ATT", replace=FALSE, ratio=1)
  matched <- z$match.matrix[!is.na(z$match.matrix[,1]), , drop=FALSE]
  t <- match(rownames(matched), rownames(study))
  u <- match(matched[,1], rownames(study))
  ref <- study$re78[t] - study$re78[u]
  stopifnot(identical(e$tr, t), identical(e$co, u), all(e$w==z$weights), e$changed==changed,
            all(e$matched_pairs$treated_row == match(rownames(study)[t], rownames(lalonde))+1L),
            all(e$matched_pairs$control_row == match(rownames(study)[u], rownames(lalonde))+1L),
            abs(e$difference-mean(ref)) < 1e-7, abs(e$se-sd(ref)/sqrt(length(t))) < 1e-7)
  cat(sprintf("%d exact MatchIt pairs, difference %.8f, SE %.8f, change flagged %s\n",
              length(t), e$difference, e$se, e$changed))
}
original <- run(185)
pairs(original, changed=FALSE)
pairs(run(117), width=.2, changed=FALSE)
study <- lalonde
study$age[1] <- 27
edited <- run(185, "d$x1[1] <- 27")
pairs(edited, study)
stopifnot(sum(original$co!=edited$co)==93L)
cat("Changing 37 to 27 changed 93 control assignments.\n")
pairs(run(185, "spec <- spec[-6L]"), vars=terms[-6L])
pairs(run(185, "matching <- list(order='data', caliper=.2)"), order="data", width=.2)
pairs(run(185, "d <- d[rev(seq_len(nrow(d))), ]"), lalonde[rev(seq_len(nrow(lalonde))), ])
pairs(run(117, "matching$caliper <- NULL"))
cat("PASS edited drafts\n")
