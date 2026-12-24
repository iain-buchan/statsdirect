# Rscript --vanilla tests/DataSelection/CovarianceScale.R StatsDirectUI/Assets/R/recipes/grouped-covariance.R
path <- commandArgs(TRUE)[1]
run <- function(dx,dy) {
  d <- data.frame(x=c(1,2,4,6,1,3,4,6),y=c(2,3,7,12,1,4,5,9),g=rep(c("a","b"),each=4))
  gcd <- lapply(split(d,d$g),function(v) setNames(c(list(v$x+dx),as.list(v$y+dy)), c(v$g[1],letters[2:5])))
  fit <- lm(y~g+x,d)
  e <- list2env(list(gcd=gcd, confidence=.95, mx0=mean(d$x)+dx),parent=globalenv())
  invisible(capture.output(sys.source(path,envir=e)))
  stopifnot(abs(e$bs-coef(fit)["x"])<1e-10,
            abs(e$ss_res-deviance(lm(y~g*x,d)))<1e-10,
            abs(e$ss_common-(deviance(lm(y~g,d))-deviance(fit)))<1e-10,
            max(abs(e$at_mean$fit-dy-predict(fit,data.frame(g=c("a","b"),x=mean(d$x)))))<.001)
  cat("PASS",dx,dy,"\n")
}
pdf(NULL)
for (v in list(c(0,0),c(1e10,0),c(0,1e10),c(1e12,-1e12))) run(v[1],v[2])
invisible(dev.off())
