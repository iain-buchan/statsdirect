# Propensity Scores and Regression checks

The guided analysis under Analysis > Regression and Correlation > Propensity Scores and Regression: propensity score
weighting and 1:1 matching for two groups, with the review of balance and overlap before the outcome is compared. The
calculation is the page's own engine (`StatsDirectUI/Propensity/engine.js`); R is used here only to check it, and by
Continue in R.

The teaching data are the public LaLonde sample that the MatchIt package distributes (614 people, 185 of them trained):
`fixtures/lalonde.csv`, the same rows in the same order as columns CI to CR of the Regression worksheet of the Example
workbook. All other data in these tests are made up.

## Engine

```powershell
node tests/Propensity/weighting.test.cjs
node tests/Propensity/matching.test.cjs
node tests/Propensity/recipe.test.cjs
```

| Test | What it compares |
|---|---|
| `weighting.test.cjs` | The engine's scores, weights, balance, effective sample sizes, estimates and sandwich standard errors with independent R code (`r/weighting-oracle.R`), for the three target populations, each form of term, an interaction and a binary outcome. |
| `matching.test.cjs` | The engine's matched pairs, balance and paired results with MatchIt's, as recorded in `fixtures/matching-reference.txt` (MatchIt 4.8.2, R 4.6.2; made by `r/matching-reference.R`). |
| `recipe.test.cjs` | The script behind Continue in R (`StatsDirectUI/Propensity/analysis.R`) with the engine, for weighting and for matching. 540 designs of few categories (`r/recipe-ties.R`) give scores that are equal but for rounding: the engine and the script must make the same pairs. |

They need node and R (`STATSDIRECT_RSCRIPT`, else the newest R under Program Files); no browser, no licence and no R
package. With `STATSDIRECT_MATCHIT_LIB` naming an R library that holds MatchIt, the matching tests also run MatchIt
afresh and compare it with the recorded reference.

## Page

```powershell
node tests/Propensity/guide.page.cjs
node tests/Propensity/matching.page.cjs
```

The guide's page in headless Microsoft Edge, with a stand-in for the program: the six steps, what each choice clears,
the wording of refusals, and that the outcome comparison stays hidden until balance and overlap have been reviewed.
They need playwright-core (`STATSDIRECT_PLAYWRIGHT_PATH` names its folder).

## Native checks

One mode per run, given as the program's only argument:

```powershell
dotnet run --project tests/Propensity -c Release -- guide
```

| Mode | What it covers |
|---|---|
| `example` | The teaching data in the bundled Example workbook, read with a reader that is not the program's own: every value of CI1 to CR615 against `fixtures/lalonde.csv`, and the earlier data's extent. No window. |
| `help` | The chapter in the packaged Help: its topic number, its figure, and that the assistants' Help search finds it and reads the menu location. No window. |
| `writer` | The script behind Continue in R for weighting, written from a report's record and run in R: awkward values stay data, rows outside the analysis stay out, a changed column is refused. Needs R. No window. |
| `pairs` | The same for matched pairs, with MatchIt's pairs: the script matches afresh in R and arrives at them, and records that cannot be right are refused. Needs R. No window. |
| `guide` (the default) | The worked example of the Help chapter in the real main window: variables by list, by the selection bar and from the worksheet selection, coding, design, weighting, matching without and with a caliper, the design report, the results in an ordinary report, Help with its references, a second workbook, a changed worksheet and a hidden column. It also prints the guide and a report to PDF as the print dialog does, and checks that no internal address is on the paper. |
| `guide-r` | The same walk, including opening an unexecuted R draft beside the guide and using Continue in R on the three results. Needs R. |
| `tab` | The guide's tab among the other documents: a new, empty workbook, Reload worksheet, the File menu, F1, a selection made with Ctrl held, closing order, one tab for each worksheet, what the worksheet reader refuses, and closing the workbook. |

The window modes keep the main window off the screen, send no keystrokes and do not use the pointer. Everything a run
writes goes to a scratch folder beside the test profile. The fixtures are read and never written.

### Optional independent check of edited drafts

For a comparison with MatchIt, set `STATSDIRECT_MATCHIT_LIB` to its R library directory and
`STATSDIRECT_PROPENSITY_SCRIPTS` to a new, empty, absolute directory for this run of `guide-r`.
The latter saves only the public Example drafts. Run the following against that directory immediately after the test.
It executes the three scripts, so use only the files produced by this test.

```powershell
Rscript --vanilla tests/Propensity/r/edited-drafts.R $env:STATSDIRECT_PROPENSITY_SCRIPTS $env:STATSDIRECT_MATCHIT_LIB
```

The check compares fitted probabilities after removing and reordering terms, including an interaction.
It compares every worksheet pair, the estimate and the standard error with fresh matching after edits
to an age, the term list, matching options or row order. The ordinary recipe test also covers large
offsets and calipers when the fitted scores differ only by rounding.
