# Rscript --vanilla tests/Nonparametric/GiniScale.R StatsDirectUI/Assets/R/recipes/gini.R
path <- commandArgs(TRUE)[1]
stopifnot(requireNamespace("boot", quietly=TRUE))
run <- function(x) {
  e <- list2env(list(samples=list(imr=x),weights=NULL,confidence=.95,boots=200L,seed=12L),parent=globalenv())
  lines <- capture.output(suppressWarnings(sys.source(path,envir=e)))
  cv <- as.numeric(sub(".*= ","",grep("^Variance coefficient", lines, value=TRUE)))
  stopifnot(length(cv)==1,is.finite(cv))
  c(cv,e$G)
}
pdf(NULL)
for (unit in c(1,1e160,1e-180,1e306)) {
  answer <- try(run(1:5 * unit),silent=TRUE)
  cat("Unit",unit,if(is.numeric(answer)) paste(answer,collapse=" ") else as.character(answer),"\n")
  stopifnot(is.numeric(answer),max(abs(answer-c(sqrt(2.5)/3,4/15)))<5e-7)
}
stopifnot(all(run(rep(4,6))==0))
for(x in list(c(0,0),c(0,1,NA))) stopifnot(grepl("at least two",try(run(x),silent=TRUE),ignore.case=TRUE))
invisible(dev.off())
cat("PASS Gini, 7 cases\n")
