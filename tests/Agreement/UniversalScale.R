# Rscript --vanilla tests/Agreement/UniversalScale.R StatsDirectUI/Assets/R/recipes/universal-agreement.R
path <- commandArgs(TRUE)[1]
run <- function(scale, ref) {
  e <- list2env(list(measurement=c(-1,0,1,-.75,.25,.5)*scale, dimension=NULL,
                     object=rep(1:3,2), observer=rep(c("Zulu","Alpha"),each=3),
                     reference=if (ref) c(TRUE,FALSE) else NULL),parent=globalenv())
  text <- capture.output(sys.source(path, envir=e))
  list(value=if (ref) e$standard else e$overall, text=text)
}
for (ref in c(FALSE,TRUE)) {
  base <- run(1,ref)$value
  for (scale in c(1e-180,1e-70,1e65,1e308)) {
    output <- run(scale,ref)
    z <- output$value
    stopifnot(max(abs(z[4:6]-base[4:6]))<1e-9,
              max(abs(z[1:2]/scale-base[1:2]))<1e-9)
    if (scale < 1e-160 || scale > 1e160) stopifnot(is.na(z[3]))
    else stopifnot(abs(z[3]/scale^2-base[3])<1e-9)
    stopifnot(!any(grepl("Inf|NaN",output$text)))
    cat("PASS reference", ref, "unit", scale, "\n")
  }
}
