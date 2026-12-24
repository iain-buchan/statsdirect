# Rscript --vanilla tests/Crosstabs/ScoreStability.R StatsDirectUI/Assets/R/recipes/crosstabs-cmh.R
# The extra column occurs only in the stratum with a single category.
# It cannot change the information in the two by two table in stratum 1.
path <- commandArgs(TRUE)[1]
run <- function(x, y=c(1,2)) {
  e <- list2env(list(counts=array(c(9,1,1,9,0,0,0,0,0,0,3,4), c(2,3,2)),
                     rows_title="R",columns_title="C", row_scores=y, column_scores=x),parent=globalenv())
  invisible(capture.output(sys.source(path, envir=e)))
  e$tests
}
failed <- 0L
ref <- mantelhaen.test(array(c(9,1,1,9,0,0,3,4),c(2,2,2)),correct=FALSE)
want <- c(unname(ref$statistic), 1, ref$p.value)
for (x in list(1:3, c(1,2,1e5), c(1,2,1e9), c(1,2,1e308), c(-1e308,1e308,1e308), c(1e-120,2e-120,3e-120), 1e10+1:3)) {
   z <- try(run(x), silent=TRUE)
   ok <- !inherits(z,"try-error") && isTRUE(max(abs(sweep(z,2,want))) < 1e-8)
   cat(if(ok)"PASS" else "FAIL",paste(x,collapse=","), if (!ok) paste(z,collapse=","),"\n")
   if (!ok) failed <- failed+1L
}
z <- run(c(1,1,2))
stopifnot(all(is.na(z[1:2,])), max(abs(z[3,]-want)) < 1e-8)
z <- run(c(1,2,3),c(1,1))
stopifnot(all(is.na(z[1,])), max(abs(sweep(z[2:3,],2,want))) < 1e-8)
stopifnot(failed==0L)
cat("PASS 9 CMH settings\n")
