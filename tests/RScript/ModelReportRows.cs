internal static partial class Program
{
    // Map the independent Help model onto the selected report. Keep the full
    // model, native and covariance comparisons separate from these printed rows.
    private const string ModelReportRowsR = """
        generated_rows <- function(lines) {
          if (model_recipe %in% c('logistic-regression.R','conditional-logistic.R','cox-regression.R')) {
            # CI level now appears in the heading. Verify it, then compare the
            # same bounds and estimates in the order used by the Help example.
            header <- grep('^(Label|Parameter) +.*[Rr]atio +[0-9.]+% ', lines)
            stopifnot(length(header)==1L, grepl(paste0(model_level*100,'%'),lines[header],fixed=TRUE))
            if (model_recipe=='cox-regression.R')
              lines[header+1L] <- sub('([0-9.]+) +([0-9.]+) to ',paste0('\\1 ',model_level*100,'% CI = \\2 to '),lines[header+1L])
            lines <- lines[-header]
          }
          model_rendered_numbers(lines)
        }
        reference_rows <- function(lines,fit) {
          if (model_recipe=='logistic-regression.R') {
            # The last table now also shows Wald tests for the intercept and slopes.
            s <- summary(fit)$coefficients
            at <- grep('^Coefficients and standard errors:',lines)+seq_len(nrow(s))
            stopifnot(length(at)==nrow(s))
            lines[at] <- paste(lines[at],sprintf('%.6f',s[,3]),sprintf('%.4f',pmax(s[,4],1e-4)))
            # The predictor odds table explicitly lists the baseline test with no ratio.
            first <- grep(' odds ratio =',lines,fixed=TRUE)[1]
            stopifnot(is.finite(first))
            lines <- append(lines,sprintf('%.6f %.4f',s[1,3],max(s[1,4],1e-4)),after=first-1L)
          }
          if (model_recipe!='poisson-regression.R') return(model_rendered_numbers(lines))

          # Independent veterans model uses a factor and offset, as in the Help.
          # Reconstruct the rows for each follow-on rather than treating every
          # follow-on as a reprint of all results and an arbitrary first subgroup.
          f <- function(x) ifelse(x!=0 & abs(x)<5e-7,as.numeric(sprintf('%.7g',x)),round(x,6))
          p <- function(x) round(pmax(x,1e-4),4)
          s <- summary(fit)$coefficients
          b <- coef(fit)
          conf <- exp(confint.default(fit,level=model_level))
          df <- fit$df.residual
          d <- fit$deviance
          null <- fit$null.deviance
          k <- length(b)
          n <- nobs(fit)
          age <- levels(model.frame(fit)$agegroup)[-1]
          labels <- c('Intercept','Veterans',age)
          num <- model_rendered_numbers
          each <- function(i,fun) unlist(lapply(i,fun),use.names=FALSE)
          ratio <- function(i) c(f(b[i]),f(exp(b[i])),f(conf[i,]))
          test <- function(x,df) c(f(x),df,p(pchisq(x,df,lower.tail=FALSE)))
          if (model_operation=='PoissonRegression') {
            coefs <- each(seq_len(k),function(i) c(num(labels[i]),i-1,ratio(i),f(s[i,3]),p(s[i,4])))
            eq <- each(seq_len(k),function(i) c(f(b[i]),num(labels[i])))
            return(c(test(d,df),test(null-d,k-1),model_level*100,coefs,eq))
          }
          if (model_operation=='PoissonRegressionIRR')
            return(c(model_level*100,each(2:k,function(i)c(num(labels[i]),ratio(i)))))
          y <- model.response(model.frame(fit))
          t <- exp(model.offset(model.frame(fit)))
          mu <- fitted(fit)
          h <- hatvalues(fit)
          delta <- y-mu
          dev <- residuals(fit,type='deviance')
          chisq <- residuals(fit,type='pearson')^2
          disp <- sum(chisq)/df
          if (model_operation=='PoissonRegressionModel') {
            ll <- as.numeric(logLik(fit))
            ll0 <- as.numeric(logLik(glm(y~1,offset=log(t),family=poisson)))
            scaled <- s[,2]*sqrt(disp)
            z <- b/scaled
            return(c(f(ll),f(d),df,k,f(d+2*k),f(d+k*log(n)),f(null),test(null-d,k-1),
              f(1-d/null),f(1-ll/ll0),test(sum(chisq),df),test(d,df),f(disp),
              2,test((null-d)/disp,k-1),test(df,df),test(d/disp,df),
              each(seq_len(k),function(i)c(num(labels[i]),f(s[i,1:2]))),
              each(seq_len(k),function(i)c(num(labels[i]),f(scaled[i]),f(z[i]),p(2*pnorm(-abs(z[i])))))))
          }
          block <- function(...) as.vector(t(cbind(seq_len(n),f(cbind(...)))))
          if (model_operation=='PoissonRegressionResiduals') return(block(mu,dev))
          ft <- sqrt(y)+sqrt(y+1)-sqrt(4*mu+1)
          std <- rstandard(fit,type='pearson')
          if (model_operation=='PoissonRegressionFitToWorksheet')
            return(block(mu,mu/t,delta,ft,dev,chisq,h,std))
          stopifnot(model_operation=='PoissonRegressionFitToReport')
          V <- vcov(fit)
          pairs <- each(seq_len(k),function(i)each(i:k,function(j)c(num(labels[i]),num(labels[j]),f(V[i,j]))))
          c(num(age),block(model.matrix(fit)[,-1]),block(y,mu,y/t,mu/t),
            block(delta,ft,dev),block(chisq,h,std),pairs)
        }
        """;
}
