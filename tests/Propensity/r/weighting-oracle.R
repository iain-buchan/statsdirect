# An independent calculation of the fitted probabilities, weights, balance and outcome inference of propensity weighting,
# for weighting.test.cjs.  Base R only: glm, lm and a joint sandwich variance by numerical differentiation of the stacked
# estimating equations.  Results go to standard output, one labelled line of numbers each; nothing is written to disk.
#   Rscript --vanilla weighting-oracle.R <lalonde.csv>
args <- commandArgs(trailingOnly = TRUE)
d <- read.csv(args[1])
stopifnot(nrow(d) == 614L, sum(d$treat) == 185L, !anyNA(d))
d$race <- factor(d$race, levels = c("black", "hispan", "white"))
a <- d$treat
treat <- a == 1
formulas <- c(linear = "age", quadratic = "age + I(age^2)", spline = "splines::ns(age, df=3)",
              product = "age*educ", group = "age*race", both = "age + race*married",
              mixed = "splines::ns(age,df=3)*married")
ind <- data.frame("Age (training)" = d$age, "Under 25" = d$age < 25, Education = d$educ,
                  "Race = black" = d$race == "black", "Race = hispan" = d$race == "hispan",
                  "Race = white" = d$race == "white",
                  "Married = 0" = !d$married, "Married = 1" = d$married,
                  "No diploma = 0" = !d$nodegree, "No diploma = 1" = d$nodegree,
                  "Earnings 1974" = d$re74, "Earnings 1975" = d$re75,
                  check.names = FALSE)

emit <- function(label, x) {
    stopifnot(all(is.finite(x)))
    label <- gsub("\u00d7", "*", gsub("\u00b2", "^2", label, fixed = TRUE), fixed = TRUE)
    cat(paste(c(label, sprintf("%.16g", x)), collapse = "\t"), "\n", sep = "")
}
weights.for <- function(e, target)
    switch(target, ATE = 1 / ifelse(treat, e, 1-e),
           ATT = ifelse(treat, 1, e / (1-e)),
           ATO = ifelse(treat, 1-e, e))
contrast <- function(m, target, w, y) {
    # Fit weighted regression. Numerically differentiate the stacked estimating
    # equations for the logistic model and intercept + slope outcome model.
    fit <- lm(y ~ a, weights = w)
    eta <- predict(m, type = "link")
    X <- qr.Q(qr(model.matrix(m))) * sqrt(length(a))
    p <- ncol(X)
    Z <- model.matrix(fit)
    r <- residuals(fit)
    eq <- function(delta) {
        e <- plogis(eta + drop(X %*% delta[seq_len(p)]))
        v <- weights.for(e, target)
        cbind((a - e) * X, (v * (r - drop(Z %*% delta[p + 1:2]))) * Z)
    }
    delta <- diag(p + 2)
    h <- 1e-5
    jac <- vapply(seq_len(p + 2), function(i) {
        # Difference outcome columns analytically only for numerical stability
        # of subtracting large raw residuals. Scores use finite differences.
        if (i > p) return(c(rep(0, p), -drop(crossprod(Z, w * Z[, i-p]))))
        colSums(eq(h * delta[i,]) - eq(-h * delta[i,])) / (2*h)
    }, numeric(p + 2))
    scores <- eq(numeric(p + 2))
    stopifnot(max(abs(colMeans(scores))) < 1e-6)
    B <- solve(jac)
    variance <- B %*% crossprod(scores) %*% t(B)
    se <- sqrt(variance[p + 2, p + 2])
    est <- coef(fit)[2]
    c(sum(coef(fit)), coef(fit)[1], est, se, est + qnorm(c(.025, .975)) * se)
}
for (model in names(formulas)) {
    f <- as.formula(paste("treat ~", formulas[[model]], "+ educ + race + married + nodegree + re74 + re75"))
    m <- glm(f, data = d, family = binomial(), control = glm.control(epsilon = 1e-13))
    stopifnot(m$converged, !m$boundary, !anyNA(coef(m)))
    e <- fitted(m)
    b <- ind
    # Additional model-specific untransformed balance measures.
    if (model == "quadratic") b[["Age (training)\u00b2"]] <- d$age^2
    if (model == "product") b[["Age (training) \u00d7 Education"]] <- d$age * d$educ
    if (model == "mixed") b[["Age (training) \u00d7 Married = 1"]] <- d$age * d$married
    for (level in c("hispan", "white")) {
        if (model == "group") b[[paste0("Age (training) \u00d7 Race = ", level)]] <- d$age * (d$race == level)
        if (model == "both") b[[paste0("Race = ", level, " \u00d7 Married = 1")]] <- d$married * (d$race == level)
    }
    for (target in c("ATT", "ATE", "ATO")) {
        w <- weights.for(e, target)
        cat("case", model, target, sep = "\t")
        cat("\n")
        emit("p", length(coef(m)))
        emit("ps", e)
        emit("w", w)
        emit("ess", vapply(split(w, a), function(x) sum(x)^2 / sum(x^2), numeric(1)))
        emit("continuous", contrast(m, target, w, d$re78))
        emit("binary", contrast(m, target, w, as.numeric(d$re78 > 0)))
        for (label in names(b)) {
            x <- as.numeric(b[[label]])
            v <- function(z) if (all(x %in% 0:1)) mean(z) * (1 - mean(z)) else var(z)
            scale <- sqrt(if (target == "ATT") v(x[treat]) else (v(x[treat]) + v(x[!treat])) / 2)
            before <- c(mean(x[treat]), mean(x[!treat]))
            after <- c(weighted.mean(x[treat], w[treat]), weighted.mean(x[!treat], w[!treat]))
            emit(label, c(before, after, -diff(before) / scale, -diff(after) / scale))
        }
    }
}
