# Regression in other units

Checks that the program's regressions give the same answers in any unit and from any origin: a large number added to a variable, or a very large or
small unit, must not change a slope, an F or a P value. The expected figures are worked out by hand from small designs, as the comments say.

- Conditional logistic regression: matched pairs whose odds ratio is 2, with 10,000,000,000,000 added to the predictor, with other numbers added in
  each stratum, and in units of 1e-170 and 1e170; data without a stratum that has both a case and a control are refused.
- Linearity with replicates: sums of squares of 49, 3 and 6 with 10,000,000,000 added to x or y; two columns with the same x are one level.
- Best subset regression, simple and multiple regression: a residual that is very small beside y is kept.
- Probit and logit analysis with controls that responded: four sets with doses as whole numbers, tenths and hundredths, whose fits were refused in at
  least one unit; the expected coefficients come from a search for the greatest likelihood written apart from the program.
- ROC curves: the area with 50,000 observations in each group; one observation in a group has no confidence limits.

`InfiniteCoefficients.cs` checks the warning that a coefficient may be infinite in logistic, conditional logistic, Poisson and Cox regression, on
2,200 small sets of data with two or three predictors, each drawn from its own number as the seed, and on some rare sets that were hard to get right.
Which coefficients have no finite estimate is worked out apart from the program, in whole numbers:
the likelihood rises for ever along a direction that puts all outcomes, or all events, in the right order (Albert and Anderson, 1984), and the
observations that such a direction tells apart are then fitted exactly (Geyer, 2009). The warning must name those coefficients and no others, and the
other coefficients must be the ones of a fit to the observations that remain. It also holds R's figures for two sets with an observation so far out
that its fitted value is 0 or 1 to rounding error, and fits 30,000 observations that are all different.

Run it with `dotnet run --project tests/RegressionUnits -c Release` after the program is built. `regression.R` asks the same of the R code of Continue
in R; the R script suite runs it (tests/RScript, STATSDIRECT_RSCRIPT_ONLY=recipe-units), or run it by itself:

    Rscript --vanilla tests/RegressionUnits/regression.R StatsDirectUI/Assets/R/recipes
