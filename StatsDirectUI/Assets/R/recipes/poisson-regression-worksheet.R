# StatsDirect recipe: Poisson regression fits and residuals to worksheet.
# settings: take_mu = expectedEvents, take_rate = expectedIncidence, take_score = residualEvents, take_ft = freemanTukeyResidual, take_dev = devianceResidual, take_pearson = pearsonResidual, take_hat = leverage, take_std = stdPearsonResidual

# Older records have no selection flags. Keep every diagnostic available in sd_fit.
requested <- list(take_mu, take_rate, take_score, take_ft, take_dev, take_pearson, take_hat, take_std)
show <- if (all(vapply(requested, is.null, logical(1)))) rep(TRUE, length(requested)) else
  vapply(requested, isTRUE, logical(1))
labels <- c("Expected Events", "Expected Incidence", "Residual (score)", "Freeman-Tukey Residual",
            "Deviance Residual", "Pearson Chi-square", "Leverage", "Std Pearson Residual")
selected_fit <- sd_fit[c(TRUE, show)]
cat("Poisson regression - fits and residuals to worksheet\n\n")
if (all(vapply(requested, is.null, logical(1)))) cat("No column choices were recorded. Showing all diagnostics.\n")
if (!any(show)) {
  cat("No diagnostics selected.\n")
} else {
  do.call(sd_table, c(list(Index = selected_fit$index), setNames(lapply(selected_fit[-1], six), labels[show])))
}
