# Rscript --vanilla tests/RegressionUnits/regression.R StatsDirectUI/Assets/R/recipes
recipes <- commandArgs(TRUE)[1L]
library(survival)
source(file.path(recipes, "report-table.R"))
failed <- checks <- 0L
check <- function(label, expr) {
    checks <<- checks+1L
    err <- tryCatch({force(expr); ""}, error=conditionMessage)
    if (nzchar(err)) failed <<- failed+1L
    cat(if (nzchar(err)) "FAIL" else "PASS", label, err, "\n")
}
run <- function(name, ...) {
    e <- list2env(list(...), parent=globalenv())
    if (name == "conditional-logistic.R") {
        # Direct recipe runs need the ordinary fit fields set by RScriptWriter.
        e$sd_unavailable <- ""
        e$sd_unstable <- FALSE
    }
    e$report <- capture.output(suppressWarnings(sys.source(file.path(recipes, name), envir=e)))
    e
}
for (dx in c(0,1e10,1e13)) for (dy in c(0,1e10,1e13)) {
    check(paste("linearity", dx,dy), {
        e <- run("grouped-linearity.R", dose=dx+0:2, bd=list(dy+c(0,2), dy+c(2,4), dy+c(7,9)))
        stopifnot(abs(e$ssreg-49)<1e-8, abs(e$ssdev-3)<1e-8, abs(e$sswithin-6)<1e-8, e$dfdev==1)
    })
}
check("constant outcomes", {
    e <- run("grouped-linearity.R", dose=1:3, bd=rep(list(c(3,3)),3))
    stopifnot(any(grepl("Within x residual 0 3 0",e$report)),
              any(grepl("Due to regression 0 1 0 * P = *", e$report, fixed=TRUE)))
})
id <- rep(1:6, each=2)
case <- rep(1:0,6)
x <- c(rep(1:0,4),rep(0:1,2))
for (delta in list(0,1e13,id*1e13)) {
    check(paste("conditional", delta[1], tail(delta,1)), {
        e <- run("conditional-logistic.R", stratum=id, case=case, predictors=list(first=x+delta), confidence=.95)
        stopifnot(abs(coef(e$fit)[1]-log(2))<1e-7, abs(vcov(e$fit)[1,1]-.75)<1e-7)
    })
}
check("constant within stratum", {
    e <- run("conditional-logistic.R", stratum=id, case=case, predictors=list(first=id), confidence=.95)
    stopifnot(any(grepl("first * error: drop this variable *", e$report, fixed=TRUE)),
              any(grepl("P = *",e$report, fixed=TRUE)))
})
check("repeated x values represent just two levels", {
    e <- run("grouped-linearity.R", dose=c(0,1,1), bd=list(c(0,2),c(2,4),c(7,9)))
    stopifnot(abs(e$sswithin-31)<1e-8, e$dfdev==0, e$dfwithin==4)
})
for (k in c(1e-170,1e170)) {
    check(paste("predictor units", k), {
        e <- run("grouped-linearity.R", dose=k*(0:2), bd=list(c(0,2),c(2,4),c(7,9)))
        stopifnot(abs(e$ssreg-49)<1e-8, abs(e$sswithin-6)<1e-8)
    })
}
check("matched sets without both groups", {
    why <- tryCatch({run("conditional-logistic.R",stratum=id,case=id%%2,predictors=list(x=x),confidence=.95);""},
                    error=conditionMessage)
    stopifnot(grepl("case and a control",why,fixed=TRUE))
})
check("a blank in a dropped column still excludes its row", {
    unit <- id
    unit[1L] <- NA
    e <- run("conditional-logistic.R", stratum=id, case=case, predictors=list(first=unit,second=x), confidence=.95)
    stopifnot(e$fit$n==11, abs(coef(e$fit)[1]-log(3/2))<1e-7)
})
# Four pairs favour a positive difference, two a negative one. The model on the
# original worksheet scale has coefficient log(2)/k and SE sqrt(.75)/k. Test the
# printed numbers too, as a fixed-decimal report can turn a small estimate into 0.
for (k in c(1,1e-10,1e10,1e-170,1e170)) {
    check(paste("conditional worksheet units", k), {
        e <- run("conditional-logistic.R", stratum=id, case=case, predictors=list(first=x*k), confidence=.95)
        printed <- grep("^first +[-+0-9.eE]+ +[-+0-9.eE]+ +[-+0-9.eE]+ +P ", e$report, value=TRUE)
        stopifnot(length(printed)==1L)
        nums <- as.numeric(strsplit(printed, "[[:space:]]+")[[1]][2:3])
        stopifnot(abs(e$s[1,"coef"]*k - log(2)) < 1e-7, abs(e$s[1,"se(coef)"]*k - sqrt(.75)) < 1e-7,
                  abs(e$s[1,"z"]-log(2)/sqrt(.75)) < 1e-7,
                  max(abs(nums*k - c(log(2),sqrt(.75)))) < 1e-6)
    })
    check(paste("conditional duplicate and flat", k), {
        e <- run("conditional-logistic.R", stratum=id, case=case,
                 predictors=list(flat=id,first=x*k,copy=x),confidence=.90)
        stopifnot(abs(e$s[1,"coef"]*k-log(2)) < 1e-7, is.na(e$s[2,"coef"]),
                  any(grepl("copy * error: drop this variable *",e$report,fixed=TRUE)),
                  any(grepl("flat * error: drop this variable *",e$report,fixed=TRUE)))
    })
}
check("independent columns of different scales", {
    e <- run("conditional-logistic.R", stratum=c(id,id+6), case=rep(case,2),
             predictors=list(one=c(x*1e-170,x*0),two=c(x*0,x*1e170)), confidence=.95)
    units <- c(1e-170,1e170)
    stopifnot(max(abs(e$s[,"coef"]*units-log(2)))<1e-7,
              max(abs(e$s[,"se(coef)"]*units-sqrt(.75)))<1e-7)
})
cat(checks-failed, "checks passed,", failed, "failed\n")
if (failed > 0L) quit(status=1L)
