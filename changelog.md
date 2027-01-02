# Changelog

Changelog best practices reference: https://keepachangelog.com/en/1.0.0/

##[v5.4.38] 2027-01-01

### Changed
- Enlarged the Analyse menu to show more methods on the worksheet screen and indicate when scrolling reveals more.
- Improved Continue in R for Poisson regression with aligned tables for deviance, coefficients, incidence rate ratios, confidence intervals and tests.
- Added the selected Poisson fitted values and residuals to the worksheet follow-on in R.
- Improved the layout of regression, analysis of variance, principal component and multiple comparison tables in R.
- Added an explanation when Continue in R can reproduce only the parent analysis of a follow-on.
- Changed the copyright dates in Help, About and the Windows installer to 1987–2027.

### Fixed
- Analyses can use worksheet columns when a formula leaves a tiny rounding remainder close to zero. The signed ranks test checks calculated differences separately, retains genuine small readings and asks you to check a pair whose sign could be lost to rounding.
- Withheld unreliable estimates in logistic, conditional logistic and Cox regression, and carried the warnings into follow-on reports and Continue in R.
- Corrected Wilcoxon signed ranks and confidence limits for small paired differences on a large common baseline. Continue in R now uses the same tie rules as the report.
- Kept the original regression model available after Best sub-set selection. Continue in R now uses the selected predictors for the sub-set analysis and its residuals.
- Corrected polynomial regression for predictors such as calendar years. Large values close together could produce a false perfect fit or cause R to drop a term.
- Preserved worksheet order within tied predictor values for polynomial regression residuals and the Durbin–Watson statistic.
- Carried Poisson separation warnings into follow-on reports and Continue in R. Withheld affected estimates, rate ratios and tests and prevented worksheet export for these fits.
- Corrected Poisson regression for widely differing exposures. Unreliable fits are flagged, and results from a failed fit cannot be saved as worksheet observations.
- Corrected the ordering of group ranks in the Kruskal–Wallis test and its pairwise comparisons in R. Earlier scripts could give incorrect P values when group labels were out of order and group sizes differed.
- Fixed Continue in R for follow-up life tables saved under either spelling of the analysis name.
- Improved the display of small fitted effects, confidence limits close to one and very small predicted responses in R.

##[v5.4.37] 2027-01-01

### Fixed
- The worksheet flags very small formula results that may be left over from subtraction before they can change the sign count in a signed-rank test. The cells and original measurements are unchanged.
- Ranks, Spearman correlation and the Mann–Whitney test keep distinct calculated timestamps apart when trailing binary zeroes previously caused false ties.
- One-way analysis of variance, its follow-up comparisons, Welch’s test and crossover trials retain small differences between large readings. The Begg test for differences uses the spread of the effects when they share a large baseline.
- Simple, multiple and polynomial regression retain small intercepts and residuals in more cases. Predictions for a tightly clustered predictor retain the spacing between readings. Principal components in different units keep their independent variance. Spearman’s test uses the rank differences directly when there are no ties.
- Regression charts keep closely spaced dates and measurements distinct on axes with large values.
- Probit and logit plots with a narrow response range show the fitted curve and its confidence limits at both ends.
- Continue in R keeps small sums and mean squares visible in analysis of variance tables even beside very large effects.
- Continue in R handles missing observations in time series and reports the intervals available for each Gini coefficient. Unpaired t tests, one-way analysis of variance, crossover trials and regression scripts handle large offsets, and polynomial regression reports reduced models in the fitted coordinates when needed.

##[v5.4.36] 2027-01-01

### Changed
- StatsDirect is built with the newest releases of docx (9.23.0) and KaTeX (0.19.6).

### Fixed
- The Begg-Mazumdar test for bias in meta-analyses treats studies at exactly the pooled effect as tied. Its P value was wrong for them before.
- Effect size meta-analysis leaves out studies with fewer than two subjects in a group, and names them. In all meta-analyses the tests for bias need at least four studies that can be used.
- Multiple regression with one predictor gives the multiple correlation coefficient (R) without a minus sign, with a confidence interval on the same scale. The interval is left out for a model without an intercept.
- The model analysis of logistic regression says when the outcome does not vary, and leaves out the pseudo R-squares.
- Results that are exactly zero are shown as 0 and no longer as a very small number such as 1.2E-16. This concerns tests of equal means, scores or odds ratios, log-rank tests, crossover trials, Spearman's rank correlation, kappa, Cuzick's test, Cronbach's alpha, skewness, principal components, the Gini coefficient and several regressions.
- The plot of simple linear regression with its confidence interval no longer makes StatsDirect hang when every X is the same.
- Fitted lines and curves in the plots of regression and probit analysis reach the first and the last data point. Some ended a step short, or were cut off at the edge of the plot.
- Drop-down boxes are as wide as their longest choice, also where Windows enlarges the text. The names in the Further analysis box were cut off there.
- The message of the relative risk meta-analysis about wrong numbers now says that the number responding must not be more than the sample size.
- Continue in R gives the results of the report for tied studies in the Begg-Mazumdar test, for one subject in both groups of a time series summary, for redundant predictors in Cox and conditional logistic regression, for perfect fits, for readings that do not vary and for direct standardization with a rate above 1.
- Continue in R gives the results of every selected variable for weighted descriptive statistics and the Gini coefficient. It gave those of the first variable only.
- Continue in R prints descriptive statistics as a table with a column for each variable, as in the report.
- Continue in R no longer stops with an error message of R when part of an analysis cannot be calculated. The script says what is left out and gives the rest.

##[v5.4.35] 2026-12-31

### Added
- Funnel plots under Graphics and after logistic regression: units with few cases can be left off the plot. They stay in the table and in all the calculations, and the report names any of them that lie outside the 95% limits.

### Changed
- Help describes the methods in use for the chi-square, binomial, Poisson and non-central t distributions.

### Fixed
- Wilcoxon signed ranks and squared ranks tests: differences that are equal but for rounding in the computer's arithmetic, such as 0.4 - 0.3 and 0.3 - 0.2, are now ranked as ties. P can change noticeably for readings with decimals, so results close to 0.05 are worth running again. Those for whole numbers stay the same.
- Kruskal-Wallis and chi-square goodness of fit tests: the simulated exact P now counts every sample that ties with the observed one. In small samples it was too small.
- Numbers worked out in the worksheet, such as 5.3 - 4.1, are analysed as 1.2 and not as 1.2000000000000002. The same goes for changes in averages. Equal changes are now ties in rank tests, and equal times are ties in survival analyses, so P can change. Comparisons in expressions that you enter allow for such rounding too.
- Categorise: the groups of age start at their limits, as their names say. An age of exactly 15 went into the group under 15. The choice of seven groups of age had two empty groups too many.
- Categorise: with intervals of your own, or with deciles of some numbers of observations, rounding could move an observation on a limit into the wrong group.
- Extract Subset of Data: a row is left out if the rule depends on an identifier that is blank. A rule such as X1<50 also took rows where X1 is blank. When the values of several columns are replaced, all other values are kept; they were left blank.
- Search and Replace (Advanced): only the cells that match are changed. When a part of a column was selected, the rest of that column was lost. Headings could move, formulas became values, and a number that you entered as the replacement was stored as text.
- Search and Replace (Advanced): the option to delete rows could delete the wrong row when a selected column starts with a blank cell. Cells above a formula are no longer deleted, because the formula would be lost.
- Split Combined Groups, Detabulate, Preference Allocation, Bar or Column (Value) charts, Extract Subset of Data, Sort and the r by c chi-square test: a blank first cell keeps its row. The column moved up by one row, so that values could land in the wrong group or in the wrong row of the table.
- Rank, Categorise, Normal Scores, Standardization and the transformations, such as logarithms: when the first cell of a column is blank, the results stand beside their own rows. They stood one row too high.
- Growth charts: z scores of children born early now use the row of the growth table for their corrected age. For babies born before about 34 weeks and measured in their first months, some scores were far from the right ones.
- Growth charts with the WHO standards: z scores near the ages at which two parts of a standard meet (the first two weeks, 2 years and 4 years) are right. They were 0 or missing, also for children born at term.
- Growth charts: weight for height, weight for length and sitting height for age give results. They gave only missing values. The British 1990 standard for head circumference is offered, ages at the very end of a standard are accepted, and the BMI category is right at the exact half years.
- Growth charts, effect size, meta-analysis of incidence rates, pyramid plots and text scatter plots: the columns that you select are checked to be from the same rows.
- Text to Numbers: a code can be any number, such as 0.5. If the top row is not a heading, it is coded with the rest.
- Box and whisker plots with quartiles: a value that lies exactly on a fence is no longer drawn as beyond it when only rounding in the computer's arithmetic sets the two apart.
- Results no longer depend on where the decimal point is in groups without variation, with equal means or variances, and in perfect fits. Rounding in the computer's arithmetic could leave a very large F or t there, or a P of 0, where there is no result. This applies to t tests, analysis of variance, equality of variance, regression, agreement, Cronbach's alpha, principal components, Cuzick's trend test and time series summaries.
- Newman-Keuls: two means that are equal but for rounding no longer count as different ones, which could give a comparison the wrong P value.
- Levene's test is no longer reported when every group has two observations. It cannot be calculated from them.
- Gini coefficient and diversity: the bootstrap limits of readings with decimals are now those of the same readings in whole numbers.
- Standardize: a blank cell no longer turns every value of its column into 0. Cumulative: the totals go on after a blank cell.
- Log-rank and generalised Wilcoxon tests with strata: a blank cell in the column of strata no longer moves the names of the strata.
- Tabulate, Detabulate, conditional logistic regression and agreement with a reference standard: blank cells are left out. They could add an empty category or stop the command.
- Regression: fitted values, residuals and confidence limits that are saved to the worksheet stand in the rows of their own records. After a row with a missing value they stood too high, and after polynomial regression they were in the order of X. Reports of residuals name the observations by their rows in the data.
- Ranks: the tie correction shown is the one that you choose. It was that of the next formula in the list. The fifth formula of the Help is offered.
- Combine Groups works with the columns that Split Combined Groups makes. It stopped with an internal error.
- Logit, probit and angular transformations: a number that is not a proportion, such as -0.2, is missing. It was taken without its sign.
- Sort in the order of another column: rows with equal values in that column keep their order.
- Convert Units: the factors have up to nine figures. They were rounded to three to six, so that results were up to 0.1% off.
- Crosstabs, Tabulate and the strata of survival tests: a blank last cell in a further column counts as missing, as a blank cell above it does. The selection was refused.
- Continue in R for the paired t test and the variance ratio test: the script takes equal differences and equal variances as the report does.
- Continue in R for the standardized mortality ratio leaves out a stratum without a rate or a person-time, and for the number needed to treat it takes the larger number of each pair as the total, as the reports do.
- Continue in R for 2 by 2 tables and proportions also runs when a count typed in is not a whole number, and for a time series summary with one subject in a group.
- Principal components of correlations: a variable that has the same value in every row is named. The report was empty.
- Principal components and Cronbach's alpha: the items named as reversed are the ones that run against most of the others. It could be the others, or all of them.
- Kappa from a typed table: the confidence level of kappa and the one of the simulated exact P are kept apart.
- Probit and logit analysis with controls that responded no longer stops with "Convergent solution not reached" when the data have a solution.
- Logistic regression: bootstrap intervals are also given when an odds ratio of a sample is too large for the computer's numbers.
- Multiple regression without an intercept: a constant column that is made up from the other predictors is dropped, as other such predictors are.
- Polynomial regression: the intervals of curves of a high degree are more accurate, and X can be found from a Y that the curve only just reaches.
- Jackknife residuals and DFFITS are not given for an observation without which the fit is perfect.
- ROC curves: of cut-offs that do equally well the first is always taken.
- Continue in R and the notebook export no longer show a message for an empty column beside data that have moved.
- Expand Frequencies names an observation with more responders than its total, instead of stopping without a reason.

##[v5.4.34] 2026-12-29

### Fixed
- Reports: letters typed after a click beside a chart in a line of text, a list or a quotation stay where the click was.
- Reports: letters are no longer lost when they are typed with a chart selected that shares its line with other charts, after a double click beside a chart or in the margin, or over a selection that ends on a chart.
- Reports: two clicks after the last line of a result, then typing, no longer pull the next result's heading into that line.
- Reports: what is typed after deleting selected text stays in its place, also when only a chart is left in the line, or nothing, and keeps the spaces around it.
- Reports: deleting an empty line or a word beside a chart no longer removes the chart as well.
- Reports: Backspace before the first chart of a report without text no longer removes all of its charts.
- Reports: text can be selected by dragging from the margin.

##[v5.4.33] 2026-12-28

### Changed
- StatsDirect is built with the newest release of emf-converter (5.1.3), which reads the pictures of older reports. It limits the memory that a damaged picture can use.

### Fixed
- Reports: a chart no longer stays selected after it has been resized or clicked. A click beside it, or anywhere else in the report, lets go of it and puts the cursor there.

##[v5.4.32] 2026-12-27

### Changed
- The names of the limits at the right of a funnel plot stand clear of the numbers under the horizontal axis.
- StatsDirect is built with the newest releases of KaTeX (0.19.4) and emf-converter (5.1.1).

##[v5.4.31] 2026-12-27

### Changed
- Funnel plots of observed/expected and of rates no longer press the units together at the bottom when some units are very small. The upper limits then leave the plot at the top, and every unit stays on it. The R code from Continue in R does the same.
- The title of the vertical axis stands clear of the numbers of the axis in every chart.

##[v5.4.30] 2026-12-26

### Added
- AI Assist and Learning: an unsuitable AI answer can be reported to StatsDirect. Right-click the answer, or open More in AI Assist, and choose Report an AI answer…. It opens an email in your own email program with nothing from the conversation in it.

### Changed
- Links to the StatsDirect and R websites use secure addresses.

### Fixed
- The funnel plot after logistic regression shows every unit. A unit whose risk-adjusted proportion is above 1 was in the table but not on the plot.
- The names of the 95% and 99.8% limits no longer lie on one another on a funnel plot.
- The right-click menu of a report closes with Escape or a click in the report while an analysis waits for your choices.
- On a computer with few processors, StatsDirect no longer pauses between steps while an AI provider or R is running.
- Installing or updating StatsDirect no longer shows a black command window for a moment, and a silent installation shows no window.

##[v5.4.29] 2026-12-26

### Added
- Logistic, conditional logistic and Poisson regression: the report names any coefficient that may be infinite, for example because nobody in a group had the outcome. Cox regression already did.
- Logistic and Poisson regression: the report says how many observations have a fitted probability of 0 or 1, or a fitted count of 0.

### Changed
- Logistic, conditional logistic, Poisson and Cox regression no longer ask for the precision of the estimates. It is always 0.000000001, at least as strict as in R.
- StatsDirect is built with the newest releases of KaTeX (0.19.2) and emf-converter (5.0.21).

### Fixed
- Logistic regression keeps observations whose fitted probability reaches 0 or 1. It left them out, which gave the deviance and the likelihood ratio test the wrong degrees of freedom. Please repeat an analysis whose report says that observations were dropped due to complete determination of the outcome.
- Poisson regression: an observation with an extreme value of a predictor could end the fit too early, with wrong estimates and a deviance of 0. Please repeat an analysis whose report gives a deviance of 0.
- Logistic and Poisson regression can take 100,000 rows, in less than a second. They ran out of memory.
- Logistic, conditional logistic, Poisson and Cox regression give a result, with a warning, for data that they refused with messages such as SVD failed, Fault in calculation or Calculation failed to converge. This happened mostly when the predictors put the outcomes or the events in perfect order.
- Cox regression: when several coefficients may be infinite, the warning names every one. It could miss one, or drop its predictor.

##[v5.4.28] 2026-12-26

### Added
- Poisson regression: a funnel plot that compares the rates of hospitals, wards or other units, such as infections per 1,000 bed-days, after allowing for the predictors in the model. It plots observed/expected events or risk-adjusted rates with exact 95% and 99.8% Poisson limits, and can allow for over-dispersion. The Example workbook (Regression worksheet) and Help have a worked example.
- Funnel plot after logistic regression, risk-adjusted proportion: the report names any unit that limits following the risk of its cases would place differently.

### Changed
- Funnel plot after logistic regression, observed/expected: the limits are exact binomial limits, because each case either has the event or does not. They were Poisson limits, which are wider, and much wider where events are common. Please draw this plot again if a unit was only just inside a limit.
- Poisson regression asks first whether the counts have an exposure (person-time), such as bed-days. A question that it did not use is gone.

### Fixed
- StatsDirect stopped with "An Application Control policy has blocked this file" on a computer where Windows runs only signed program files (Smart App Control, or an organisation's policy). Every program file of StatsDirect is now signed.
- Run no longer chooses the first option of a question that you have not answered. A Poisson regression could go on without its exposure in this way.
- The window no longer flashes when a result is written into a report.
- The worksheet stays still while an analysis asks for one selection of data after another. It moved and flashed with each selection.

##[v5.4.27] 2026-12-26

### Changed
- Funnel Plot after Logistic Regression: the two plots to choose from name their limits, binomial for the risk-adjusted proportion and Poisson for observed/expected.
- StatsDirect is built with the newest releases of docx (9.21.0) and emf-converter (5.0.20).
- Help on worksheets: to insert rows, select rows (it said columns); a new row or column takes the look of the one before it.

### Fixed
- The tabs and the document stay in place when you change between a worksheet and a report. On displays with large text, such as 250%, they moved up or down by a few pixels.
- Workbooks from StatsDirect for Mac up to version 1.3.1: a formula that names a table column with an apostrophe or a colon in its heading, such as It's double or Time (hh:mm), keeps calculating. It became its last value.

##[v5.4.26] 2026-12-26

### Fixed
- When StatsDirect starts, its window appears finished, with the menus and the first worksheet in place. Lines and boxes flashed in the top left corner of the window while the worksheet was being made.

##[v5.4.25] 2026-12-26

### Added
- Graphics, Funnel (Compare Units): a funnel plot of the unadjusted proportions of events of hospitals, surgeons or other units, for example when no logistic regression model can be fitted. It takes the numbers of events and cases of each unit, or one row for each case, and draws exact 95% and 99.8% limits about the overall proportion or a target that you enter, with an optional allowance for over-dispersion. The Example workbook has data to try it with (Graphics sheet: Hospital, Deaths, Operations).

### Fixed
- Funnel plot after logistic regression: a unit is marked as outside a limit only if its number of events is beyond that limit. A unit just outside a line was marked too, for example a surgeon whose only case had the event, which easily happens by chance. The limits have not changed. Please draw the plot again if a unit was marked as only just outside a limit.

##[v5.4.24] 2026-12-25

### Changed
- Date and Time Intervals: years and months are complete ones, as weeks, days and the smaller units already were. From 31 December to 1 January is 0 years and 0 months; it was 1, because the turns of the calendar were counted. Please repeat intervals that you worked out in years or months.

### Fixed
- Worksheet: a date typed, or pasted as text, without its year is read in the order that Windows uses for dates, as in Excel. With UK settings 5/6 is 5 June, where it was 6 May, and 13/5 is 13 May, where it stayed text. An entry that is no such day, for example 5/13, is the month and the year, May 2013. Please check dates that you entered without a year.

##[v5.4.23] 2026-12-25

### Changed
- AI Assist and Learning with Google Gemini: if no answer has begun after 15 seconds, StatsDirect says that Google may be busy and keeps waiting, for up to 100 seconds. It gave up after 60 seconds, sometimes just before Google's own program tried again. Stop ends the wait and keeps your question.

### Fixed
- Date and Time Intervals: a reference typed as a time alone, such as 10:00, is compared with the times in the worksheet. It was taken as that time today, which put the intervals more than a century out. If the cells hold only times and the reference has a date, StatsDirect says so.
- Date and Time Intervals: an entry that is neither a date nor a time is marked for you to correct. It was taken as the first day of the year 1, without a message.
- Date and Time Intervals: a year typed with two figures from 30 to 49 is in the 1900s in the reference and in dates kept as text, as it is in other worksheet cells and in the Help. It was in the 2000s.
- Date and Time Intervals: dates in a workbook that counts its days from 1904, as older versions of Excel for Mac did, are no longer four years early.
- Date and Time Intervals: dates in January and February 1900 are no longer a day early, and a number that is too large or too small to be a date is missing (*). It stopped the command.
- The boxes and lists in which you type or choose values grow with the display scaling of Windows. At 250%, a date showed only its last characters, and the list in Convert Units less than half of its text.

##[v5.4.22] 2026-12-25

### Added
- AI Options has a choice of Reasoning effort for Google Gemini, as for ChatGPT and Claude. Google's own level stays the default. AI Assist shows "Gemini is thinking…" until the answer begins.

### Changed
- While an analysis asks you to select cells, the worksheet comes to the front and the tabs stay in view. You no longer have to minimize a report to see the data, as in the funnel plot after a logistic regression. The cells can also be selected in another worksheet, which you reach by its tab.
- Hidden columns are left out of every analysis, as hidden rows are, and do not count as selected. Columns of categories or labels were read although they were hidden. Commands that sort, export, copy or change a block of cells still take the hidden columns in it.
- AI Assist and Learning: ChatGPT no longer reads rows, columns and worksheets that are hidden or filtered out, so its answers rest on the same rows as StatsDirect's analyses. What was left out is named in Data used and in the R code. Claude, Copilot and Gemini already received no hidden cells.
- Data for R: rows and columns that are hidden or filtered out are no longer copied into an R window, so that R checks an analysis with the same data. Each choice of data says how many are left out.
- AI Assist with Google Gemini: when Gemini does not begin to answer, the message says that Google may be busy and what you can do.
- AI Assist: if you ask for the sum of a column of dates, the summary made on your computer says to ask for a mean or median instead.

### Fixed
- Data, Sort, Manipulate Worksheet no longer moves values into and out of a row that you have hidden. The hidden value came back into view, and into later analyses, and another took its place. StatsDirect now names the hidden row and asks you to show it first. Rows that a filter leaves out stay where they are, as before.
- The Sort panel names a hidden column beside the selected cells, because its values stay behind when the rows are sorted.
- Selections that belong to the same rows, such as an outcome and its predictors, are accepted when one of them goes further down over empty cells, whichever you select first. You can select whole columns. The entry on this for 5.4.20 was true only for the second selection, and only without its heading.
- Excel workbooks: a formula that names an Excel table, such as =SUM(Scores[Score]), is read as an ordinary formula on the same cells. It opened as #REF!, and saving over the file wrote #REF! into it. A table becomes ordinary cells when you save the workbook in StatsDirect.
- Excel workbooks without information on formats, as some other programs write them, can be opened. They were refused as corrupt.
- Undo after a sort puts comments and links back with their rows. They stayed where the sort had put them.
- AI Assist: a click on Send just after a message came up below it could do nothing, because the message's tooltip lay over the button.
- AI Assist: two columns of matched measurements that you select in one drag across a hidden column are taken as the pair. The count said two, and then Check and Plot refused them.
- Replicate Two Way: if the columns that you select for one of the repeats hold no data, you are asked for that repeat again. The analysis went on without it.
- Delete Sheet says at once when the worksheet is the only visible one and cannot be deleted. It asked for confirmation first.

##[v5.4.21] 2026-12-24

### Fixed
- The row of tabs can be used with the keyboard and with a screen reader again: the arrow keys choose a window, and Enter or Space goes into it. In 5.4.20 the keyboard went back to the document at once.
- The Tab key goes from the Find bar of a report to the report's first button again. In 5.4.20 it went to the text.
- Closing AI Assist leaves the window that you are using in front. The window where the conversation began came forward.
- An interactive R window takes what you type after a click on its own tab.
- Propensity Scores and Regression and the Learning window take what you type after you come back to them or close a tool beside them.
- The calculator, Find or another window that you open just after a click on a tab keeps the keyboard, and so does a tool that you use while the Graphical Model Designer loads.
- Reports: Return after a chart inside a line of text keeps the line's format, such as centred text or a heading.
- Reports: what you type with a chart selected inside formatted text goes between the chart and the next word, also from the emoji panel and with dictation.
- Reports: the Down arrow goes below the charts that end a report, also when there are several.
- Reports: letters typed on a chart's size button do nothing. They went into the text.
- Reports: after you type a chart's width in the toolbar and press Return, Undo and the other keys act on the chart. They went to the box.
- Reports: a key pressed as soon as a new chart arrives acts on that chart. Delete could remove the chart that was selected before.
- Closing a report just after a result arrives no longer shows an error message.

##[v5.4.20] 2026-12-24

### Changed
- A number that a report takes from a worksheet is shown with 15 digits at the most, as in a cell. The sum of 0.1 and 0.2 was shown as 0.30000000000000004.
- Graphical Model Designer: the details of a variable say when another column in the row has the same heading as its linked column.

### Fixed
- Replace selection, for columns selected apart with Ctrl: results that would replace part of a merged cell or of an array formula are refused before anything changes. The first columns had been cleared by then, without an Undo. When there are more results than selected columns, the others go after the selection. They could replace a column that was not selected. If results cannot be written for another reason, for example into a locked column, the worksheet stays as it was.
- Reports: what you type after deleting a result goes where the result was. After a result that ends with a chart it went above the chart, and it was lost beside a chart alone and in a report left empty. The same holds for text that you paste, and for accents and other characters typed with AltGr or an input method. Typing in an empty report starts a section of text. Return over a selected result puts an empty line in its place.
- Reports: a chart that arrives after you have typed in its result stays there when you undo the typing. Undo removed it. If you delete a result before its chart arrives, Undo brings back both.
- Reports: a click anywhere on the page, also below the results or in a margin, puts the caret at the nearest place for typing. What you typed after such a click was lost. Ctrl+End and the Down arrow also go below a chart that ends the report.
- Reports: Copy, Cut and Delete from the keyboard act on a selected chart in a report that has charts but no text. They did nothing. Letters typed with a chart selected go below it, and Return keeps a chart that is selected inside a line of text. When the Tab key has gone to a chart, the keys act on that chart.
- Reports: the typing cursor could be printed with a report, also as PDF. It is left out.
- When you come back to a report from another tab, or close the calculator, Help or AI Assist, typing goes on where the caret was. It was lost until you clicked in the report. A worksheet also takes the keyboard again when you close one of these.
- Linearity with replicates, grouped covariance, conditional logistic regression, best subset regression and the test for trend after the log-rank test are right for numbers that are very large beside their differences, such as 100,000,001 and 100,000,002, also in Continue in R. Rounding could change or reverse the conclusion: repeat such an analysis. Data of ordinary size were not affected.
- Linearity with replicates: columns with the same x count as one level of x. When the replicates do not vary, the report says why linearity cannot be tested.
- Conditional logistic regression: data without a stratum that has both a case and a control are refused.
- Crosstabs: a row or column with a score far from the others, such as 100,000 beside 1 and 2, no longer removes the tests that use the scores.
- ROC curve: the area is right when there are more than about 46,000 observations in each group. It was a wrong number, and could be negative. Such a curve takes seconds; it took more than a minute. Confidence limits that cannot be worked out are shown as *: those of the area when a group has one observation, and those of a predictive value when no observation is on that side of the cut-off.
- Sample size for t tests: very small differences, which need many millions of subjects, get the smallest number that is enough. It could be a few thousand too high, or one too low.
- Universal agreement: the results are the same in any unit of measurement. Very small units gave P = 1. Continue in R no longer needs more memory than a computer has when there are ten objects.
- Gini coefficient: the coefficient of variation is right in very large and very small units. Data with fewer than two positive observations are refused.
- Two selections that must have the same number of rows are accepted when one of them has more blank rows at its end than the other.
- The variance ratio test, weighted kappa, probit interpolation with natural mortality, and the confidence levels in the reports of the odds ratio and of the time series summary have the decimal places that you set. They could print all digits, as in 0.19999999999999996.
- The reports of fitted values after logistic regression (individual records) and Poisson regression show * where a record has no figure, and the decimal places that you set. They printed -1.7976931348623157E+308 for a missing figure and all of the digits of the others.
- Multiple linear, logistic and Poisson regression: a record that the model fits exactly whatever its value is, such as the only one in its category, has * for its studentised residual, Cook's distance and other figures that come from the fit without it. Rounding could show 0 or another number there. A figure that is missing is no longer marked as beyond its critical value.

##[v5.4.19] 2026-12-24

### Added
- A diagram in a report can be changed: double-click it, or right-click it and choose Edit diagram, and it opens in the Graphical Model Designer. The report keeps the picture that it has, and Add to report adds the changed diagram as a new item. The report carries the diagram for this, also when it is saved and opened again. Copies in Word, PDF and other programs hold the picture alone. This works with diagrams that are added to a report from this version on.
- Propensity Scores and Regression has an optional Edit R script… button beside Run. It opens the analysis in a separate tab and waits for you to run it.
- AI Assist with Google Gemini: when nothing is shared, questions about IPW or IPTW, calipers, covariate balance and DAGs also link to their Help pages.
- Continue in R after the log-rank test gives the test for trend and every pair of groups, as the report does.

### Changed
- Graphics, Graphical models is now called Graphical Model Designer in the menu, on its tab and in the Help.
- Example workbook: the training data of the Regression worksheet follow the other data without an empty column between them. To use Continue in R on a report made from these data in 5.4.18, run the analysis again.
- The Help chapter and the lesson on propensity scores name the variables, not worksheet columns.
- Graphical Model Designer: a diagram that you open from a file or a report finds its worksheet columns by itself, also when they have moved or the worksheet has another name. A column that is not found is named in words. Until now each column letter had a question mark until you had read the headings and confirmed the links.
- An analysis asks for the selection again when too few of its columns hold data. A blank column was left out without a word.
- Labels that reach the last number, with or without their heading, fit numbers that were selected past their last row, for example the study names of a meta-analysis.
- Kaplan-Meier refuses a time below zero.
- Woolf chi-square: with one table, the report says why it has no combined figures.

### Fixed
- An R script from the propensity guide gives the right result after you edit it. In 5.4.18, removing a term from the model could give another term the wrong data, and a matched script whose data were changed kept the earlier pairs. Unedited scripts and the results in reports were not affected. Open a new script from the report or the guide in place of any that you saved from 5.4.18.
- The propensity guide refuses a caliper when the scores have no measurable spread.
- The propensity guide asks you to choose columns again if a repeated heading makes a worksheet change ambiguous. Withdrawing approval for excluded rows now requires a fresh review.
- Small differences in balance and in weighted outcomes are preserved when measurements have a large common offset.
- The propensity guide keeps keyboard focus as you select the population and review overlap. Wide tables can be scrolled on narrow screens, by keyboard as well.
- If the worksheet changes, the propensity guide asks you to reload before printing the current step.
- Printed reports, Help, lessons, diagrams and propensity steps have page numbers at the foot in place of an internal address.
- The propensity guide and its R script make the same pairs when scores are tied. Rounding could decide the pairs in the script.
- Grouped Covariance: x and y in separate columns are paired by worksheet row, and a row in which either is blank is left out. Blanks could pair x with the y of another row: repeat such an analysis. Cancel at a selection now ends the analysis.
- Conditional logistic regression: a predictor that does not vary within the strata, or that can be worked out from the others, is left out of the model and marked in the report. It made the results of the other predictors wrong.
- Best subset regression: Mallows' Cp was 2 too high, which did not change the subset chosen. Without an intercept, F used one degree of freedom too few, which could change it.
- Simple linear regression: the standard error of the slope is shown as * when all the values of x or of y are the same. It was a meaningless number, beside a statement about the correlation that could not be tested.
- Linearity with replicates: with two levels of x the report says that linearity cannot be tested, where it said that linearity was supported. Data with one level of x, or without replicates, are refused.
- Universal agreement: data with one observer or one object are refused; the analysis did not end. P is 1 when the measure of agreement cannot vary; it was shown as P < 0.0001.
- ROC curve: the change in probability is worked out before rounding and shown to two decimal places, and as * when it cannot be given. It was made from whole percentages.
- Results for columns selected apart with Ctrl: "after the selection" is now after the last of them and "before the selection" before the first. Replace selection puts each result in the place of one selected column, and the columns between them stay as they are.
- Sort says that it needs one block when separate areas are selected, and sorts nothing. It sorted the first area only, without a word.
- A cursor left in a merged title no longer counts as part of the data selected with Ctrl.
- Whole columns selected on a sheet with a longer column: the results that User-defined Function, LOESS, Cox and logistic regression put in the worksheet end with the data. They were filled with * down to the last used row.
- Blank rows below the data are no longer counted as missing observations in the reports of multiple, polynomial, logistic, Poisson and Cox regression, two way and crossover analyses of variance and Gini coefficients.
- Time Series Summary and Contract accept whole columns when another column of the sheet is longer.
- Logistic regression: in the table of individual fits, a record without a response or prior weight has no fit. It could have the fit of another record with the same predictors, or the table stopped with an error.
- Logistic regression: the funnel plot is no longer refused for prior weights when none were given.
- Convert Units: the conversion of atmospheres to pounds per square inch has its right name; it was called Pounds/sq ft. Conversions of cubic centimetres to US gallons, millilitres to British fluid ounces, millimetres to inches and feet per minute to metres per second are more exact. They were up to 1.6% too low.
- Crosstabs in strata: the generalised Cochran-Mantel-Haenszel tests are given for a table with an empty row or column, such as one that is made symmetrical, and with small scores such as 0.001. They could be shown as *.
- Help opens the page of the analysis from the second of its further analyses as well as from the first.
- An R script that is opened is shown from its first line. The view went to the last line.
- Chart axis titles are in regular type in the first session after installation, as in later sessions.
- AI Assist with Google Gemini: a question such as "check my data" no longer links to the Help page Check Scale.
- Continue in R after Crosstabs covers every column variable, and the strata of a third classifier with their pooled analysis. It covered the first column variable only.
- Continue in R gives the figures of the report in these cases, where a script gave others: Crosstabs with categories other than 1, 2, 3 and so on; Crosstabs and the r by c chi-square with scores that you enter; grouped covariance and grouped linearity with other than three groups or doses (P values); survival analyses with more than one death in a row; the 2 by 2 chi-square with the count above its expectation (one-sided Fisher P); prospective risk with an exposure entered (limits of the attributable risk); number needed to treat with the expected risk as a percentage; standardized rates with the binomial model; the exact limits of the Mantel-Haenszel odds ratio with large studies; sample sizes for the unpaired t test and for survival without accrual; text histograms; polynomials of degree 8 and 9; best subset regression. Continue in R from the report again if you used such a script.
- Continue in R no longer stops, or shows NA, with blanks, counts of zero, constant data, equal predictors, few rows, large tables or part-units of person-time. It follows the rules of the report.

##[v5.4.18] 2026-12-23

### Added
- Propensity Scores and Regression, in the Analysis menu under Regression and Correlation: a guided comparison of two groups of an observational study by propensity score weighting or 1:1 matching, with checks of balance and overlap before the outcome is compared. The calculation runs on your computer, without R or AI.
- Continue in R on a propensity score result in a report writes the analysis as an R script that you can edit and run.
- The Example workbook has the job training data of the new Help chapter, in columns CJ to CS of its Regression worksheet.
- Help chapter and Learning lesson for Propensity Scores and Regression, with a worked example.

### Fixed
- A window opened straight after a tab was chosen or closed stays in front. The earlier tab could come to the front again over it.
- AI Assist with Google Gemini: when a request from Gemini is blocked and nothing is shared with it, the line under the question box names the sharing step, as the conversation does.
- AI Assist with Google Gemini: when a request from Gemini is blocked and nothing is shared with it, the conversation links to the StatsDirect Help page closest to your question. Gemini cannot search the Help itself. The page is found on your computer.

##[v5.4.17] 2026-12-23

### Added
- Graphical models lists the headings of the columns that you selected in the worksheet, when you choose it from the Graphics menu and at Refresh. A selection within one row lists those cells.
- File → Open opens a diagram file in Graphical models.

### Changed
- In Graphical models, Open JSON and Save JSON are now Open diagram and Save diagram. Save diagram asks for a name the first time and then saves to the same file; File → Save As asks for another name.
- Add to report is the main button of Graphical models.
- A workbook that holds diagrams saved by StatsDirect 5.4.14 to 5.4.16 still opens them and keeps them. Changes to one are not written to the workbook: Save diagram keeps it as a file.

### Removed
- Save in workbook and the Workbook diagrams list in Graphical models. A diagram is kept as a file of its own, or added to a report.

### Fixed
- Closing a tab returns to the tab that was in front before it. It went to the first tab.
- AI Assist with Google Gemini: when a request from Gemini is blocked and nothing is shared with it, the message now says how to share the workbook, report or script.
- A worksheet selection made with Ctrl held from the first click no longer includes the cell where the cursor stood. An analysis could refuse such a selection, saying that a column provided 1 data row, and AI Assist and the transfer of worksheet data to R could misread it.

##[v5.4.16] 2026-12-23

### Added
- Logistic regression: Funnel plot, under Further analysis, compares units such as hospitals or surgeons. It plots each unit's risk-adjusted proportion against its number of cases, or its observed/expected ratio against its expected events, with exact 95% and 99.8% limits.
- In the funnel plot's results, units outside the limits are flagged, and units beyond the 99.8% limits are named on the plot.
- The funnel plot can be drawn about the overall proportion of events or a target that you enter, and can allow for over-dispersion between units.
- Continue in R gives the R code for the funnel plot.
- With the Graphical models tab in front, the File menu has Save, Save As, Print and Close for the diagram. Print shows the diagram alone under its name.

### Changed
- The Graphical models editor opens as a tab beside your workbooks and reports, with the full width of the main window, in place of the pane at the right. The tab's name ends in * while the diagram has unsaved changes.
- Closing the Graphical models tab ends the editor. StatsDirect asks first if the diagram has unsaved changes, as it does when it closes.
- A workbook that holds diagrams opens with the Graphical models tab behind it.
- After Add to report in Graphical models, the report comes to the front to show what was added.
- The Help button of Graphical models is in the editor's toolbar, beside How to.

### Fixed
- In an analysis's options at the top of the window, a question that depends on another choice no longer stays in view when the options follow a data selection.
- The Graphical models How-to guide names the versions of StatsDirect for Windows and Mac that show diagrams.
- Help: the Graphics output page describes SVG and PNG output as StatsDirect writes it, and the Normal plot page shows a normal plot.

##[v5.4.15] 2026-12-22

### Added
- Graphical models: Add to report puts the diagram into the report as a picture, with its exposure and outcome, the minimal adjustment sets, your own adjustment set if you ticked one, and the variables with their column links.
- The Graphical models editor has a Help button, which opens its Help page.

### Changed
- The Graphical models editor is a pane at the right of the main window, as Help is. Pop out makes it a window of its own and Dock brings it back. Close hides the pane and keeps the diagram; StatsDirect asks about unsaved diagram changes when it closes.
- In a narrow Graphical models pane the diagram is shown above the worksheet and effect panels.
- Side panes share the width of the window, each keeping a usable width, and keep the widths you give them by dragging.
- In AI Options, the request to IT for Microsoft Copilot is shown only when Microsoft Copilot is chosen as the AI provider. Microsoft Copilot (work or school) is listed also where an organisation has not yet set it up: choosing it there shows the request and leaves your AI provider as it is.
- With ChatGPT, columns that are selected apart, for example with Ctrl, are read as they are selected, without the columns between them.

### Fixed
- The Graphical models How-to guide said that a saved diagram reopens on Windows and Mac. StatsDirect for Mac does not show diagrams yet.
- After Help or another side pane has been closed, the edge of a remaining side pane can again be dragged as far as the window allows.

##[v5.4.14] 2026-12-22

### Added
- Graphics > Graphical models: draw a causal diagram and see the minimal sets of variables to adjust for when estimating the total effect of an exposure on an outcome. An arrow that would close a loop is refused.
- In Graphical models, check an adjustment set of your own choice against the diagram.
- Variables in a diagram can be linked to worksheet column headings. Only the headings are read; the observations stay in the worksheet.
- Diagrams are saved in the Excel workbook (.xlsx), up to 32 in one workbook, and reopen with their column links, also after the workbook has been saved in Excel.
- A diagram can be saved as a separate JSON file, opened from one, and exported as an SVG picture.

### Changed
- A workbook that holds graphical models is saved only as an Excel workbook (.xlsx), so that its diagrams are kept. One worksheet of several can still be saved as an R data file (.rds).
- In AI Options, the reason why an action such as Continue with Google failed is shown in a strong colour.

### Fixed
- Google Gemini: Continue with Google no longer stops with "The temporary folder inherits project instructions" on a computer where Google's Antigravity app or another tool keeps a .gemini or .agents folder in your Windows profile folder.

##[v5.4.13] 2026-12-22

### Changed
- With Claude, Microsoft Copilot or Google Gemini, AI Assist and Learning say as the question goes when a shared worksheet goes without its cells because it is too large or has hidden rows or columns. Learning marks that workbook "no cells sent" under the reply.
- With Claude, Microsoft Copilot or Google Gemini, a column of dates or of percentages is sent with that unit, so that answers read the values as dates or percentages.
- With Microsoft Copilot, the summary of selected numbers worked out on your computer shows dates as dates and percentages as percentages.
- With Microsoft Copilot, a long conversation carries on from its latest ten questions and answers instead of starting again at each question.
- With Microsoft Copilot, questions about one lesson in Learning continue one Copilot conversation.
- Microsoft Copilot receives the list of StatsDirect menus only when the question asks for a method.
- Claude and Google Gemini receive the full method guidance and the list of StatsDirect menus only when the question asks for a method. Other questions go with brief instructions, as with Microsoft Copilot, and use far fewer tokens.
- Claude receives the latest 30,000 characters of a conversation with each question, instead of 60,000.
- With Claude or Google Gemini, StatsDirect answers on your computer what a common term means and what the selected numbers come to, as with Microsoft Copilot. Nothing is sent. More > Prepare draft for Claude, or for Gemini, sends such a question to the assistant instead.
- With Google Gemini, Continue with Google installs Google's Antigravity CLI when it is missing, as the ChatGPT component is installed: StatsDirect downloads the program from Google, checks Google's checksum and signature, and goes on to the sign-in. Before, you had to install it yourself, and the wording could lead to the Antigravity app, which StatsDirect cannot use.
- Help names Mac version 1.2.7 beside Windows version 5.4.12 for Google Gemini, Copilot's answers on your computer and the whole worksheet.

### Fixed
- Number formats far from the data no longer stop a small worksheet from being sent whole.
- Whole columns or whole rows are no longer refused because of data elsewhere on the worksheet.
- If you press Stop before a question has gone and have already typed the next one, the first question stays in the conversation as an unsent draft.
- With Microsoft Copilot, a question sent again after an interrupted reply goes once, and the conversation continues.
- With Claude, a question sent again after an interrupted reply goes once.
- Google Gemini is no longer stopped after a minute without reply text while it reports that it is still thinking. The three-minute limit still applies.
- Claude, Microsoft Copilot and Google Gemini no longer receive an internal header-row marker with the selected cells. Google Gemini had remarked on it in its answers.
- With Microsoft Copilot, "What is the arithmetic mean?" and "What is the standard error of the mean?" are answered on your computer.
- With Microsoft Copilot, the summary of selected numbers works under a heading longer than 200 characters, and no longer reads the worksheet when no block is selected.
- R code from an AI assistant that miscopied its reference to the worksheet values now runs: Open in R, Run and Copy correct the reference, and the script says so.

##[v5.4.12] 2026-12-21

### Added
- Google Gemini is an AI provider. It works through Google Antigravity, which you install from Google, and a free personal Google account.
- StatsDirect keeps the Google sign-in for Gemini on this computer, protected for your Windows account, until you choose Disconnect.
- With Microsoft Copilot, AI Assist answers routine questions on your computer without a Copilot request: what a common term means, a summary of the selected numbers and an explanation of a paired t test result.
- More in AI Assist shows how many requests have gone to Copilot since StatsDirect started.
- Administrators can limit the Copilot requests of one run of StatsDirect with the CopilotRequestsPerLaunch value.

### Changed
- Microsoft Copilot receives shorter instructions with each question, and follow-up questions continue one Copilot conversation.
- The card that checks two columns accepts columns that are not side by side: hold Ctrl while you select the second.
- With Claude, Microsoft Copilot or Google Gemini and a shared workbook, a question sent with no block of cells selected takes the whole worksheet in view, up to 4,000 cells in 32 columns. A selected block is sent as before.
- AI Assist highlights the message that says why a question was not sent, or went without its cells.

### Fixed
- When your organisation's Copilot credit is used up, AI Assist says so and what to ask your administrator.

##[v5.4.11] 2026-12-21

### Changed
- Help me choose a method: with more than two columns of measurements selected, AI Assist looks for a method for them all, such as two way analysis of variance or Friedman.
- The card that checks two columns says when one of them may hold group codes, labels or row numbers and not measurements.
- AI Assist checks that the layout of the selected data is what a method takes, and offers R code when no StatsDirect method fits.
- Claude and Microsoft Copilot name StatsDirect's methods and menus from StatsDirect's own list.

### Fixed
- Help me choose a method no longer leads to the paired or unpaired t test when more than two columns of measurements are selected.
- A card that is waiting for your answer in AI Assist stays when you switch workbook sharing on or off.
- After an analysis that offers further analyses, such as analysis of variance, AI Assist says that it has run and offers to interpret its results.
- Signing out of ChatGPT no longer fails when it is chosen just as a question is being sent.

##[v5.4.10] 2026-12-20

### Added
- R sessions can be saved and opened again: File > Save R Session keeps the Script, the Console's output and charts, R's variables and the worksheet data in one file.
- Opening a saved R session shows it as it was and runs nothing again.
- A session that StatsDirect did not save on this computer asks before loading its R variables.
- Worksheet data opened in R can arrive in both forms at once: worksheet_data, a data frame, and worksheet_columns, a list of vectors without missing values.
- "Import as" remembers your last choice for worksheet data opened in R, and starts at both forms.

### Changed
- Closing an R window, or quitting, asks whether to save its session when it holds commands you typed, a Script you changed or AI Assist code you ran.
- An R window opened for AI Assist code or a tutor example is named "AI suggestion" or "Tutor example", so its tab and file names are shorter.
- StatsDirect is built with the newest releases of DOMPurify (3.5.2) and emf-converter (5.0.19).

### Fixed
- Copy on R code in an AI reply also copies the worksheet values the code reads, so the code runs wherever it is pasted.

##[v5.4.9] 2026-12-20

### Changed
- The Help has shorter page titles, a main heading on every page and descriptions of its charts for screen readers.

### Fixed
- A report is no longer exported as a Jupyter notebook too large for StatsDirect to open again, and a notebook already under that name is kept: export fewer analyses together.
- When two copies of StatsDirect save the same notebook or R script at the same moment, the first save is kept and the second asks you to try again.

##[v5.4.8] 2026-12-19

### Fixed
- A file that changes while StatsDirect is saving over it is kept: save again to replace it, or use another name.

##[v5.4.7] 2026-12-19

### Fixed
- LOESS fitted values, residuals and standard errors stay on their own rows when some rows have missing values.
- A command no longer writes results worked out from cells that changed while its prompts were open: it says so, and your change is kept.
- Results are offered beside the data on its own sheet, even when another sheet was brought forward while the prompts were open.
- In a workbook that calculates manually, analyses, R data files and AI Assist use formula results brought up to date as F9 does; the workbook still calculates manually.
- A workbook or script that cannot be saved stays open with its changes, also when StatsDirect is closing, and a file is written in full before it replaces the old one.
- Saving a workbook that changed on disk after it was opened offers to save a copy instead of overwriting those changes, and opening a workbook that is already open switches to its window.
- Saving a report that changed on disk since it was opened or saved offers to save a copy instead of overwriting those changes.
- A file saved over keeps its permissions, so a file that only you may open stays that way.
- A file that Windows does not let you replace is left unchanged, with a message to use Save As, and your changes stay open.
- A file that someone else saves under the new name you chose, while StatsDirect is still saving, is kept.
- A file that Excel has open can be opened in StatsDirect.
- An R data file holding objects that the worksheet cannot keep opens for saving under another name, so the original stays intact.
- R data files keep a factor's NA level in its place, and values in that level stay apart from missing values.
- An R data file saved without changes keeps its dates and times exactly, to the last digit.
- Opening and saving R data files can be cancelled and no longer stop the window responding.
- Saving an R script with its data can no longer leave the script reading the wrong data after a crash.
- Cancelling a CSV or TAB export keeps the existing file, and large text files import much faster.
- A text file with both commas and semicolons asks which one separates the columns.
- A number too large to read is reported with its cell, and text sent to R keeps its backslashes and control characters.
- Opening files from Explorer while StatsDirect is running opens each file once, in your own StatsDirect.
- Two copies of StatsDirect running at once no longer undo each other's changes to preferences, and a damaged preferences file is set aside so that preferences save again.
- Opening the learning record in a second window no longer makes the next save in the first a conflict.
- When the learning record cannot be saved, the save status says so, and says whether a separate copy was saved.
- Learning edits that could not be saved survive a restart of the learning page, and the message about the failure goes once a save succeeds.
- ChatGPT: a very long answer or a stalled connection ends with a clear message, Stop also works while ChatGPT is signing in or starting, and a stopped question sends nothing more.
- AI Assist keeps a question you type while a question about a report is being sent.
- A report snapshot that stalls ends instead of waiting indefinitely, and Find and Replace is unavailable where there is nothing to search.
- A report of more than 1,000 sections opens again, and large reports open much faster; a report now holds up to 10,000.
- A full report refuses a further result, or Add Text, without being marked as changed.
- An upgrade that fails part way leaves the previous version installed.

### Changed
- StatsDirect keeps its temporary files, including R's session files and charts, in private folders that it removes once no running StatsDirect uses them; it no longer deletes files in your R folder by their names.
- R charts are added to a report only when the current R session made them.
- Converting a StatsDirect 2 worksheet uses a private folder and no longer writes beside your files.

##[v5.4.6] 2026-12-19

### Changed
- R session data is temporary: the R console's and R pane's own files, the charts of R script runs and R's temporary folders are removed when StatsDirect closes, and any left by a crash are removed when it next starts. Files you name from R, and saved reports and notebooks, are kept.

##[v5.4.5] 2026-12-19

### Fixed
- In Set up R, Check installation waits up to 30 seconds for a newly installed R to start, so a slow first start is no longer reported as R not being ready.

##[v5.4.4] 2026-12-19

### Added
- AI Options offers Claude's reasoning effort under Advanced, for models that have a choice of levels.

### Changed
- When an AI answer is stopped or cut off, the line that says so is shown on its own, not at the end of the last paragraph or list item.
- A worksheet column without a text heading in row 1 is named to the AI by its letter, such as Column C, and the AI asks which column is meant instead of guessing.
- In a short window, the Learning conversation keeps a readable height and the page scrolls instead.

##[v5.4.3] 2026-12-18

### Added
- Answers from Claude and Microsoft Copilot appear as they are written, in Worksheet AI Assist, Script AI, Report AI and Learning. Stop ends an answer at once.
- An answer from Claude or Microsoft Copilot that was stopped or cut off is kept as incomplete. Its R code cannot be run from the conversation.

### Changed
- StatsDirect is built with the newest release of highlight.js (11.13.0).

### Fixed
- In a short AI pane, a notice under the conversation no longer stops it following a new answer.
- In Learning, sending a question brings the conversation to its end, and it keeps following the answer when the window changes size.
- In Learning, Copy and Open in R are off on an answer that is still arriving.
- When an answer is stopped inside R code, the line that says so is shown after the code, not inside it.

##[v5.4.2] 2026-12-17

### Added
- Where Microsoft Copilot has not been set up, Help > AI Options has a request for your IT team to email or copy into a support ticket, and a setup guide for IT.
- The Help page “Set up Microsoft Copilot for your organisation” covers setup, policy settings, pilot checks and removal on Windows and Mac.

### Changed
- On a small screen or with large text, AI Options keeps its sign-in buttons and Close in view.
- The Help page for Script AI says that the names of the workbook and worksheet go to Claude and Microsoft Copilot with the selected cells.

### Fixed
- A question that was blocked or cancelled before it was sent no longer goes out with your next question. It returns to the question box.
- After you turn worksheet sharing off, each question goes on its own until you share again or start a new conversation.
- In Learning, an answer that was stopped while quoting a shared script or report no longer goes out with later Lessons only questions.
- If the network fails while checking a Microsoft Copilot sign-in, AI Options offers Retry. If Microsoft refuses the sign-in, it asks you to sign in again.
- In Claude setup, a box holding only spaces no longer uses the clipboard. Only Paste key and connect reads it.

##[v5.4.1] 2026-12-17

### Fixed
- R code from Microsoft Copilot no longer stops with “unexpected '['” when Copilot splits the brackets of a worksheet data lookup over two lines.
- Microsoft Copilot no longer asks you to sign in again when two checks of the account happen at once.

##[v5.4.0] 2026-12-17

### Added
- Choose ChatGPT or Claude (API key) in Help > AI Options. Microsoft Copilot (work or school) is offered too where your organisation has set it up. To connect Claude, create and copy a key in Claude Console, then choose Paste key and connect. Organisations can require a provider and control document sharing separately.
- With Claude or Microsoft Copilot, share one visible selection and its column headings. Open Data used in the worksheet chat to check which cells went with a reply.

### Changed
- The Help pages for Script AI, Learning and Worksheet Learn and AI Assist explain the choice of AI provider.
- StatsDirect is built with the newest releases of the WebView2 SDK (1.0.4402.50), Microsoft's .NET compilers (5.13.0) and emf-converter (5.0.17).

##[v5.3.50] 2026-12-14

### Changed
- The Help page for Worksheet Learn and AI Assist no longer says “On Windows” of the plot and the record kept after Continue: StatsDirect for Mac has them too.
- StatsDirect is built with the newest release of emf-converter (5.0.16).

##[v5.3.49] 2026-12-13

### Fixed
- In the R window, Add output to report could ignore a quick second click. The button now stays dimmed until the report is ready.

##[v5.3.48] 2026-12-13

### Changed
- A small spinner beside “Reply in progress…” shows when AI Assist, Script AI or Report AI is responding.

##[v5.3.47] 2026-12-13

### Fixed
- AI Options: a choice's description no longer stays over the model or reasoning effort box after its menu closes.

##[v5.3.46] 2026-12-13

### Added
- AI Options: under Advanced, choose how much reasoning effort the model uses, or leave the model's recommended level.

### Fixed
- AI Options now says when it is connecting to ChatGPT, loading the models or checking your allowance.

##[v5.3.45] 2026-12-13

### Changed
- After the ChatGPT component is updated, StatsDirect removes the earlier versions from your computer. Each took several hundred megabytes.

### Fixed
- A ChatGPT service that could not be reached could ask you to sign in again. StatsDirect now asks only when ChatGPT says that your sign-in is not accepted.

##[v5.3.44] 2026-12-12

### Added
- Help > AI Options… shows your AI provider and the account you are signed in with. You can sign in, switch account and sign out there.
- Rest the pointer on Send, or move to it with the keyboard, to see which ChatGPT account your question goes to. Learning and every AI pane show it.
- In AI Options, follow ChatGPT's default or choose a model for your next questions. Each reply names the model that answered.
- AI Options shows how much of your allowance you have used and any reset times ChatGPT reports. At 90% you get a reminder that a smaller model may use less.

### Changed
- Use my ChatGPT is now Use my AI…, and opens AI Options.
- StatsDirect checks your saved ChatGPT sign-in first. You sign in again only after you sign out, or when ChatGPT no longer accepts the saved sign-in.
- When ChatGPT cannot be reached, Send changes to Retry and your draft is kept.
- After a change of ChatGPT account or workspace, StatsDirect sends nothing that was said or shared before it. Earlier messages stay on your computer, and StatsDirect asks again before it shares a document.
- A question written for one account is not sent to another. It goes back to its box and StatsDirect says why.
- Signing out takes away any question card or permission that was waiting.
- The choices to share a document name ChatGPT.
- Learning fits a narrow window beside a docked assistant.
- When your organisation restricts data sharing, AI Options and Learning explain what is sent.
- The Help pages for Learning, Script AI and Worksheet AI describe AI Options, switching accounts and what is shared.

### Fixed
- Asking to sign in more than once opens one ChatGPT sign-in page.
- In Learning, the list of documents to share starts each line with a bullet instead of stray characters.
- Closing StatsDirect while an R script window is closing no longer causes an error.
- Closing Learning when no other document is open no longer ends StatsDirect with an error.
- Help, Calculator and AI Assist stay docked while you use About, an update or a set-up window.
- Help, Calculator and AI Assist show the StatsDirect icon when you pop them out.

##[v5.3.43] 2026-12-11

### Added
- In AI Assist, the card for choosing a paired test can plot the paired differences. It shows a histogram above 100 pairs, or when the points would stack more than 12 high.
- After Continue to analysis, the conversation keeps the method you chose, the selection it used and the reason for the choice.

### Changed
- Setup includes Microsoft's newest WebView2 Runtime installer (1.3.327.23).
- Setting up ChatGPT now installs OpenAI's Codex app-server 0.177.1, in place of 0.175.0. StatsDirect sets it up again the first time you use ChatGPT after this update; the download is about 163 MB.
- StatsDirect is built with the newest release of emf-converter (5.0.15).
- The Help page for Worksheet Learn and AI Assist describes the plot and the record kept after Continue to analysis.

##[v5.3.42] 2026-12-09

### Fixed
- AI Assist now keeps to the rows you select when you ask it to analyse your selection.
- Open in R no longer asks you to check the data rows when ChatGPT read the rows you selected, or the rows of a report you allowed, together with the column headings above them.

##[v5.3.41] 2026-12-09

### Fixed
- In AI Assist, an analysis of columns that you named, with no rows selected, could use only the first rows read and not say so. ChatGPT is now told which rows of those columns hold data, and is asked to read them all and to state the rows it used.
- When a reply's R code uses only part of the data rows in the columns read, a note above Suggested R code now names the cells read and the rows that hold data, and Open in R asks you to check the data rows before it opens that code. It does not ask when those are the rows you selected or the range of a report you allowed.
- AI Assist is asked to mention R code only in a reply that contains it.

### Changed
- Setting up ChatGPT now installs OpenAI's Codex app-server 0.175.0, in place of 0.174.0. StatsDirect sets it up again the first time you use ChatGPT after this update; the download is about 160 MB.
- The Help page for Worksheet Learn and AI Assist describes the note about data rows and the question that Open in R asks.

##[v5.3.40] 2026-12-09

### Fixed
- In AI Assist, Help me choose a method no longer shows the same list again after you answer I'm not sure. For the sort of investigation, StatsDirect now asks what you measured and what you would like to find out, and waits for your description. For the measurement scale and the study design, the assistant asks about your data in everyday words. Before, the same list could return each time.
- In AI Assist with no ChatGPT account connected, an answer that the assistant must take further now stays on its card, and StatsDirect says to connect first and then choose the answer again. Before, the card was cleared.

### Changed
- In AI Assist, Script AI and Report AI, a reply's R code now follows the explanation in one closed Suggested R code section; open it to see the code and its buttons. In Script AI and Report AI, a reply with several R blocks has Copy all R code after them, with Run all blocks in an R script window and Open all in R elsewhere. The row of R buttons under the conversation has gone.
- Code in a reply that you stopped before it was complete can be copied, but no longer run from the conversation.
- The Help page for Script AI describes the Suggested R code section and its buttons.
- Setup includes the .NET 10.0.16 Desktop security update of 8 December 2026 and upgrades an older .NET 10 Desktop runtime; the standalone MSI keeps its runtime minimum.
- StatsDirect is built with the newest releases of SpreadsheetGear (9.3.94), marked (18.4.1) and emf-converter (5.0.14).

##[v5.3.39] 2026-12-07

### Fixed
- Edit > Undo after an analysis or a function has written its results into a worksheet now puts back every cell that the results moved. Before, cells to the right of the new column could stay one column out of place. Edit > Redo now writes the results again; before, it did nothing.
- Edit > Undo now reverses the worksheet's Insert and Delete commands for cells, rows and columns completely. Before, it could leave moved cells out of place, and an inserted row or column could not be undone.

##[v5.3.38] 2026-12-07

### Fixed
- Analyses that read categories, such as Frequencies and crosstabs, now read a date or a number at the top of a selection as its first value when the cells below it are of the same kind. Before, ten dates selected without their title were read as nine, with the first date as the title. A number or a date above values of another kind, such as a year above category names, can still be a title.
- Date and Time Intervals now reads a date typed as text at the top of a selection as its first date when the cells below it are also dates typed as text. Before, ten such dates selected without their title were read as nine, with the first as the title.
- The paired t test now refuses with a message when fewer than two rows have a number in both columns, as when one column holds text. Before, it wrote a report with n = 0 and -1 degrees of freedom.

### Changed
- Help > About StatsDirect now shows the licence and the other suppliers' notices in paragraphs that wrap at the width of the box. Before, many lines broke twice and left a word or two on a line of their own. The words are unchanged.

##[v5.3.37] 2026-12-06

### Changed
- Help > About StatsDirect now opens its licence text with a short statement: StatsDirect's own code is released under the MIT License, where its source code is published, and that the components from other suppliers have their own terms. The full licence and the other suppliers' notices follow it, unchanged. Before, the box began with the licence file itself.

##[v5.3.36] 2026-12-06

### Fixed
- Every analysis that matches one selection to another row by row now checks that the later selection gives its data from the same worksheet rows as the one it is matched to, as the five regression analyses have done since 5.3.35. This covers 67 analyses, among them simple, polynomial and nonparametric linear regression, crossover, Kaplan-Meier and log-rank (deaths and groups against times), the meta-analyses, Mantel-Haenszel, probit and logit, crosstabs, and the labels of plotted values. If a selection gives the right number of values from other rows, such as a range one row out, StatsDirect names the column and its rows and asks you to select again. Before, these analyses checked only the number of values, so a range one row out could pair every value with the wrong row. Where StatsDirect cannot tell a column's rows, as with hidden rows in some of these analyses, it checks the number of values as before.
- In AI Assist, a Yes to StatsDirect's offer to interpret a new result now waits for the result to reach the report. Before, a Yes given while the report was still being drawn, most likely in a new report window, could be refused with "The report in front has changed."
- In AI Assist, a question about a paired t result now states the confidence level of the result's interval for the mean difference, as it already stated the level of the limits of agreement. Before, a Bayesian alternative asked straight after an interpretation could come back with a 95% credible interval for a report at another level, such as 99%; the reply said that it had used 95%.

### Changed
- Report import reads EMF pictures with emf-converter 5.0.9, which corrects how a text line made only of spaces in a metafile picture is wrapped. This matters only when you open an old report (.rtf) that holds such a picture.

##[v5.3.35] 2026-12-06

### Fixed
- Multiple linear, logistic, Poisson, Cox and conditional logistic regression now check that each column you select gives its data from the same worksheet rows as the column it is matched to: the outcome or response, the times in Cox regression, or the matched sets in conditional logistic regression. This covers the predictors and the other columns paired row by row, such as weights, exposure, totals, events, strata and the case-control indicator. If a predictor gives a different number of data rows, or any of these columns gives the same number from other rows, such as a range one row out that reads the heading as data, StatsDirect names the column and its rows and asks you to select again. Before, such a column could be accepted, and a range one row out paired every value with the wrong row.
- In AI Assist, typing Yes or No on its own, with or without a full stop, now answers StatsDirect's question about reading a report, or its offer to interpret one, as the Yes and No buttons do. A typed No also answers it while ChatGPT is still connecting; a typed Yes stays in the question box, to send once ChatGPT has connected. Before, the typed answer was sent to ChatGPT as an ordinary message.
- Once you have allowed AI Assist to read the report in front, it now reads the report before asking you for anything the report shows, such as the confidence level of its limits of agreement. Before, it could ask you for the level instead of reading the report.
- AI Assist and Learning now show HTML that a reply gives after inline code as text. Before, such text could appear as a stray button, and Open in R then did nothing on the R blocks after it.
- In Learning, Open in R now checks the code of an empty R block before opening it, as it does for any other block.

##[v5.3.34] 2026-12-06

### Fixed
- Open in R and Run in this R session now act only when the R code that StatsDirect reads in the saved reply matches the conversation up to the block you clicked. Otherwise StatsDirect says that it could not match the block. Before, a reply laid out in an unusual way that repeated earlier code could open a script that left out later R code.
- StatsDirect's third-party notices now include the notices that come with the ANTLR runtime.
- AI Assist now keeps a report's limits of agreement at the report's level when you ask for a Bayesian alternative at another level, such as a 90% interval after a 95% report. Its R code sets the Bayesian level and the agreement level on separate lines. Before, a follow-up could move the limits of agreement to the new level.
- When you answer Yes to StatsDirect's question about reading a report, AI Assist now goes on to answer the question you asked. Before, it sometimes described the report instead. If the report or its sharing changes before you answer, StatsDirect asks you to send your question again.
- For a paired analysis of two worksheet columns with no report behind it, AI Assist now takes each difference as the left column minus the right one, as StatsDirect's paired t test does, unless you ask for the other order, and says which order it used.

### Changed
- Learning, the AI transcript and report import show Markdown with marked 18.4.0, and report import reads EMF pictures with emf-converter 5.0.8.

##[v5.3.33] 2026-12-05

### Changed
- Setup includes the .NET 10.0.15 Desktop security update and the newest WebView2 Runtime installer, and upgrades an older .NET 10 Desktop runtime; the standalone MSI keeps its runtime minimum.
- StatsDirect is built with the newest releases of the WebView2 SDK (1.0.4370.26), SpreadsheetGear (9.3.91) and Microsoft's .NET compilers (5.12.0).
- The report editor, Learning and AI transcript bundles use DOMPurify 3.5.1. Learning uses KaTeX 0.19.1, and the report editor uses docx 9.16.2 for Word export and emf-converter 4.29.1.
- Setting up ChatGPT now installs OpenAI's Codex app-server 0.174.0, in place of 0.157.1. The download is about 160 MB, and StatsDirect sets it up again the first time you use ChatGPT after this update.
- StatsDirect now turns off the ChatGPT component's own sub-agent tools and thread goals, which it never used. Before, the component offered them to the model, which could spend turns on them.

##[v5.3.32] 2026-12-05

### Fixed
- When you ask AI Assist for a Bayesian alternative to a paired t test, its reply is now guided to quote only figures from results it was allowed to read, shared output or details you gave, and to leave new figures to its R code. Before, the reply could give an interval or a probability that differed from what the R code printed.
- For a new Bayesian analysis with no earlier result to match, AI Assist is now guided to say in its reply that it uses 95%.
- When your analysis included agreement, the Bayesian R code from AI Assist in the worksheet is now guided to print the interval for a future pair, which it could leave out, with the credible interval, the probability that the mean is above zero and the limits of agreement.
- In a report and in the R window, AI Assist is now guided to say that the credible interval matches the paired t interval only when there are at least two pairs whose differences vary. In the R window, it compares with the original result in your shared output or script, and takes a t.test call without conf.level to use R's default 95% level.

##[v5.3.31] 2026-12-05

### Fixed
- When you ask AI Assist for a Bayesian alternative to a paired t test, it is now guided to use the confidence level of that analysis's interval for the mean difference, or a level you give, and to ask which level to use when it cannot tell. StatsDirect now passes that level on with the paired t results that AI Assist is allowed to read. Before, AI Assist could give a 95% credible interval and say that it matched the report's interval when your analysis used another level, such as 99%. A level you ask for is used as you ask, and the limits of agreement then stay at the level of your analysis unless you ask to change them. A new Bayesian analysis with no earlier result to match uses 95%, and AI Assist says so.

### Changed
- When you ask AI Assist in the worksheet for an alternative to an analysis, such as a Bayesian alternative, it is now guided to read the report in front first, as it already was for a question about the results. If you have not yet allowed it to read that report in the conversation, StatsDirect asks you first.

##[v5.3.30] 2026-12-05

### Fixed
- When AI Assist gives R code that draws the Bland–Altman plot for the agreement analysis, it is now guided to set the vertical axis so that every difference, the mean difference and both limits of agreement show. Before, base R took the axis from the differences alone, so the lines for the limits of agreement could fall outside the plot.
- In the R code that StatsDirect gives for a paired t test, a comment no longer calls the limits of agreement 95% limits; they follow the confidence level you chose, as the printed limits already did.

##[v5.3.29] 2026-12-04

### Changed
- When AI Assist gives R code for the agreement analysis, the limits of agreement now follow the confidence level of your analysis, as StatsDirect's own results do, instead of always using 1.96 standard deviations. If AI Assist cannot tell the level, it asks for it. The plot is titled "Mean difference and 95% limits of agreement", with the level of your analysis, and has no legend drawn over it.
- With a question about an analysis in a report, StatsDirect now tells AI Assist which worksheet, columns and rows the analysis read its data from, when the workbook is shared. AI Assist can then read those data itself, whatever is selected at the time, and is less likely to ask you to select them.
- For a Bayesian alternative to a paired analysis, AI Assist in the worksheet is guided to a stated default: a normal model for the differences with the reference prior, for which the credible interval for the mean has the same limits as the paired t confidence interval. It states the prior, and uses another if you name one.
- In the R window, StatsDirect tells AI Assist that your script included the agreement analysis, or did not, only when the script and its output show which. When they do not, it says neither, and AI Assist is guided to ask whether to include the agreement analysis if that matters to your question.
- The Help page for AI Assist in the worksheet says that, after you run a method opened through AI Assist, the assistant may ask for permission to read the report and offer to interpret the results.

##[v5.3.28] 2026-12-04

### Changed
- When you ask AI Assist for an alternative to a paired analysis, such as a Bayesian one, StatsDirect now tells it with your question whether your analysis included the agreement analysis. The R code is then more dependable in drawing the agreement plot and printing the limits of agreement when your analysis had them, and in leaving them out when it did not. This applies in the worksheet for a report you have allowed AI Assist to read, and in a report or the R window when you share it with AI Assist.
- With a paired t test result, StatsDirect also tells AI Assist that the differences are the first measurement minus the second, and which of the two was higher on average, so that an increase or a decrease is stated the right way round.
- When a workbook is shared with AI Assist, StatsDirect tells it with each question that it can read the data itself. AI Assist is then less likely to ask you to select or share data that it can already read.

##[v5.3.27] 2026-12-04

### Changed
- When you ask AI Assist in the worksheet, in a report or in the R window for an alternative to a paired analysis, such as a Bayesian one, it is guided to include the agreement analysis only if your analysis included it. The R code then draws the agreement plot, prints the limits of agreement and gives an interval for a future pair. When your analysis had no agreement analysis, the plot and the limits are left out unless you ask for them.

### Fixed
- A menu that was open over a report, the R window, Help, Learning or an AI Assist conversation stayed on screen when you clicked in that page or pressed Escape, and the arrow keys did not move through it. Main menus and right-click menus over these pages now close when you click in the page or press Escape, and the keyboard works in them. Alt followed by the arrow keys now works on the main menu while one of these pages is in use.

##[v5.3.26] 2026-12-03

### Changed
- AI Assist in the worksheet has a new layout. The workbook and your selection are shown at the top, the conversation scrolls in the middle, and Your reply with Send stays at the bottom. Enter sends and Shift+Enter adds a line. Stop takes the place of Send while a reply is in progress.
- New conversation, Browse methods, Pop out and ChatGPT connection are on a More menu at the top of the AI Assist pane. Browse methods is there throughout a conversation when the workbook has data.
- Workbook sharing in AI Assist is one control beside Send. It reads Workbook not shared, Confirm workbook sharing, Workbook shared or Sharing the public Example workbook, and opens the sharing options. The options close when you confirm. If two open workbooks have the same name, the options show the file's location.
- The privacy notice and confirmation for sharing a workbook are shorter: "Remove names, IDs and anything else that could identify someone before sharing." and "This workbook contains no information that identifies people."
- When AI Assist helps you choose a method, you can type an answer such as Interval or ratio instead of choosing its button. After you choose the investigation and an interval or ratio scale, the sample size and distribution card follows without asking again. Help me choose a method and Browse methods leave the conversation once it has started. When you choose Continue to analysis, AI Assist says that the method's setup is open at the top of the window and to choose Run.
- The Help page for AI Assist in the worksheet describes the new layout.
- For a Bayesian alternative to a paired analysis, AI Assist in the worksheet and in reports is guided to R's own functions first, as in StatsDirect for Mac, so the R code usually needs no extra package.
- When you have answered one of AI Assist's questions in the worksheet on its buttons (the investigation, the measurement scale or the study design), the answer is kept for the method you are choosing, as in StatsDirect for Mac. You are not shown the same question again, the sample size and distribution card is offered only for an interval or ratio comparison, and for unordered categories AI Assist asks what it still needs to know. A new question that you type, or Help me choose a method, starts afresh.
- When AI Assist asks for the measurement scale in the worksheet, you can type that your measurements are continuous and it is taken as Interval or ratio. When you ask for a named test on data you identify, such as a paired t test on two columns, AI Assist is guided to set it up without first asking about the scale. It is guided to offer the card's own check of normality on your computer and not to ask you whether the data are normally distributed.
- When an analysis that you opened from AI Assist in the worksheet has run, the conversation says so. If the workbook is shared with AI Assist, it then offers to interpret the results: it asks “May I read the report … and interpret the results?” and reads nothing unless you answer Yes.
- AI Assist and the Learning tutor are given the same guidance as in StatsDirect for Mac wherever the two programs work the same way. R code they offer uses the worksheet data you approved, or example data that is clearly labelled, and not placeholder values. For a paired result they check which measurement was subtracted from which before describing an increase or a decrease. In a report, a follow-up that asks for an alternative is taken as a question about the reported analysis. In the worksheet, a reply that shows a card does not repeat the card's question, and suggestions of methods stay out of interpretations of results and R alternatives.
- When AI Assist asks for the measurement scale in the worksheet, Interval or ratio now says “Choose this for continuous measurements such as blood pressure.” The Help pages for choosing a method say the same, and the measurement scales page explains that continuous describes the values a variable can take and is not a measurement scale. Those pages also say what is counted for the large-sample choice (complete pairs, or the usable observations in each group, above 100) and advise reading the Shapiro-Wilk result with a plot. They have a number of corrections, including a link in the relationship grid that opened the wrong page, and Ratio scale is in the Help index.

### Fixed
- When R code from AI Assist needs a package that is not part of R itself, the code now checks for the package and installs it from CRAN into StatsDirect's own R library when you run the script, and the reply says which packages the first run will download. Before, the install line was written as a comment, so the script stopped with "there is no package called" until you installed the package yourself. This applies to AI Assist in the worksheet, in reports and in R scripts, and to the Learning tutor.

##[v5.3.25] 2026-12-02

### Changed
- The Help page for AI Assist in the worksheet is brought up to date for StatsDirect for Mac: its sharing options, the example workbook, reading a report, the method selection cards and adding R output to a report. Nothing changes for Windows.

### Fixed
- In the R window, a click on the title bar, the main menu or a document tab while the More menu was open could close StatsDirect with the error "Cannot access a disposed object", and unsaved work was lost. The menu now closes as it should.
- A report's right-click menu no longer stays on screen after the report is closed. A right-click that was still being prepared when the report closed no longer shows a menu.

##[v5.3.24] 2026-11-29

### Added
- In the R window, Add output to report adds one run to the last selected report. It adds the newest run that has output unless you choose an earlier run from the list beside the button. The report names the script and the run, and says if the run was interrupted or if some of its output is no longer in the console.
- AI Assist shows Connecting to ChatGPT while it starts the connection or checks your saved account. Your draft is kept, and Send returns when the connection is ready.
- The worksheet toolbar shows the label Help beside its question-mark icon.
- AI Assist in the worksheet shares the workbook opened from Help > Example workbook without asking while it is unchanged, because it holds example data only. If you change it, rename a worksheet or save it under another name, its sharing turns off until you confirm it yourself. A new conversation starts with sharing off, and a copy of the file opened in the usual way needs your confirmation.
- When workbook sharing is on, AI Assist in the worksheet can read the analysis results in the report in front when you ask about them. Before it first reads a report it asks: May I read the report, with the report's name. It reads nothing unless you answer Yes. Your Yes is remembered for that report until you start a new conversation or turn sharing off. It reads the text of the results and the method names, newest first. It does not read notes, chart images or other open reports.

### Changed
- AI Assist is asked to include R code whenever it offers an alternative method or a different answer, in the worksheet, in reports and in scripts.
- Help me choose a method in AI Assist follows the Help's Statistical Method Selection, in the Help's own words. StatsDirect asks what sort of investigation you are tackling, then asks you to select a measurement scale, and shows the Help's definition or example under each answer. For an interval or ratio scale the size and distribution card follows at once and checks the two columns you have selected.
- If you choose I'm not sure on either question, the assistant receives the relevant Statistical Method Selection page so that it explains the choices in the Help's words.
- The size and distribution cards offer the Help's three choices in its words: Large sample (n > 100), Small to medium sample from a normal distribution, and Small to medium sample from a non-normal distribution. A card offers only the choices that fit the counts it shows. Above 100 a non-normal choice remains.
- For two independent groups, two selected columns are taken as the two samples without a further step. If they hold the same number of observations, the card first asks whether they are independent groups or paired measurements.
- The independent groups card gives the verdict of its Shapiro-Wilk results in one short sentence. The reason on the paired card is shorter, and both cards tell you to look at plots as well.
- In worksheet AI Assist, the notice about sharing workbook data and its two check boxes are shorter. The confirmation reads: I confirm this workbook does not contain person identifiable information.
- When you send a question, AI Assist brings it into view and follows the reply as it is written. If you scroll back or select text, the view stays where it is until you send again or return to the end.
- A reply that read no worksheet cells no longer shows the General guidance notice. Data used still appears under a reply that read cells.
- The Help's Statistical Method Selection page ends with a short note that points to AI Assist and to a statistician, in place of its old warning.
- The Help page for AI Assist in the worksheet says which features StatsDirect for Mac now has, how to add an earlier R run to a report, what the method selection questions and the size and distribution cards ask on Windows, and when AI Assist can read the results in a report.

### Fixed
- In AI Assist for reports and scripts, Copy R code and Open R code under the conversation are greyed when the last reply holds no R code. They used to look active and do nothing.
- R code written by AI Assist from worksheet values no longer carries a long run of NA when you had selected whole columns. A read now leaves out the rows at its end that are blank in every column read, and AI Assist is told which rows were left out.
- The decision card for two independent groups no longer accepts the large-sample choice for small groups, so it cannot lead to the two-sample z test for them.
- When Shapiro-Wilk cannot be calculated for paired differences that meet its requirements, the decision card says so.
- In the R window, par() alone no longer shows the previous chart again, including after Clear output.
- A message that the assistant repeats within one reply is shown once.

##[v5.3.23] 2026-11-28

### Fixed
- Windows checks separators in worksheet numbers stored as text and names the cell when a separator needs correcting. It preserves date-like headings and labels in categorical data.

##[v5.3.22] 2026-11-27

### Added
- AI Assist can help you choose a method from the start of a conversation. A workbook without data offers the example workbook and workbook Help. Clickable answers let you say what you want to find out, how the outcome was measured and how the observations were collected.
- For two sets of quantitative measurements, AI Assist shows a decision card that checks the selected columns on your computer. It counts the complete pairs or the observations in each group and summarises their distribution. For paired measurements, it then suggests a branch of the Help's method selection, with its reason, or asks you to review the differences. For separate groups, it shows each group's count, with a Shapiro-Wilk result for a group of up to 100 observations, and you say how the groups are distributed. You choose the method, and the checks send nothing to ChatGPT. Above 100 pairs, Wilcoxon signed ranks remains available.
- The current selection shows above the question, and AI Assist's cards update when you select other cells.
- Data used, under each AI Assist reply, lists the worksheet cells it read, including row-1 headings sent as column titles.
- Reply in progress appears beside Stop while AI Assist prepares or writes a reply.

### Changed
- In AI Assist, Choose a method is now Browse methods.

##[v5.3.21] 2026-11-26

### Fixed
- The R console displays long runs of output sooner. It keeps the latest output when you run another command, and Add output to report includes that retained text.
- A chart's Open and Copy buttons in the R console keep keyboard focus when new output arrives.
- When the R console runs each command through Rscript (R before 4.2 or 32-bit R), messages now appear in order with printed results. During very large runs, the console can skip older output that has not been shown yet, and it says when earlier text has been omitted.


##[v5.3.20] 2026-11-25

### Fixed
- The R console stays responsive when commands print large amounts of output. Before, a long loop that printed many lines could stop the console answering for minutes.


##[v5.3.19] 2026-11-24

### Added
- Learn opens the course from the worksheet toolbar. AI Assist helps you choose an analysis and can answer questions about a workbook you choose to share. It asks about the measurement scale, study design and comparison goal when it needs more detail. Choose a method opens the same list as Analyse. Check the method and report destination in chat, then select Continue to analysis. StatsDirect opens the usual controls or runs the method with the available settings. AI Assist can also provide R code in a collapsible section. After you run the code locally, Add output to report keeps the results and charts in your report.

### Changed
- Script AI and Report AI now ask you to confirm sharing for each script and report. The Learning tutor asks again when you choose to share a document it has not already listed for confirmation.
- Worksheet AI remembers confirmation for each workbook as you move between open workbooks. When data sharing is restricted, you can still ask for guidance and review a suggested analysis to run locally.
- AI Assist follows the active workbook after any reply finishes, restoring that workbook’s conversation and sharing choice. Its workbook sharing and confirmation checkboxes work like those in Script AI.
- In Script AI, Run in this R session runs the suggested code in your current R window, where you can keep using its variables and see the output.


##[v5.3.18] 2026-11-22

### Fixed
- An R script saved with its worksheet data keeps a comment of your own on its first line when that comment begins "# StatsDirect worksheet data:". Before, StatsDirect took any such line for its own and removed it when the script was opened or saved. The same holds for the second line of a script that begins with #!.


##[v5.3.17] 2026-11-22

### Changed
- When StatsDirect updates itself, it downloads the installer from the release's page at GitHub, where the installers are now kept. StatsDirect reads the new version from a small file on www.statsdirect.com, together with the installer's address, size and SHA-256, and opens the downloaded installer only if it is exactly that file: of that size and SHA-256, signed by StatsDirect Limited, and the version offered. A download that fails any of these checks is removed and StatsDirect stays open.
- On a network that blocks GitHub, StatsDirect fetches the same installer from www.statsdirect.com instead, and checks it in the same way.
- If the update information cannot be read, StatsDirect says so and gives the address of the download page.


##[v5.3.16] 2026-11-21

### Added
- The worksheet toolbar has Analyse, R and R+. Analyse searches the Analysis, Data and Graphics commands; their results go to the report last selected, or to a new report when none is open. R opens StatsDirect's own R session and R+ opens R's own window. Both can copy the entire worksheet or the selected cells into R as worksheet_data, as a data frame or a list of vectors, with the first row as column names and optional R-friendly names.
- Worksheet data arrives in R by rules shared with StatsDirect for Mac: blank cells, StatsDirect's missing-value marker * and the other markers, and spreadsheet errors are NA; numbers arrive exactly; dates without a time of day are R dates; formulas send their current results, and a workbook set to calculate manually is calculated first.
- The R script window's toolbar has R+, to continue the script in R or RStudio. Each use saves a new file in StatsDirect's R folder, named after the window and the time, so a script handed to R earlier, and the worksheet data beside it, are never replaced. A script holding worksheet data keeps the data in a file beside it when it is saved (analysis.R has analysis.worksheet-data.csv, named in the script's first line). Each R window works on its own copy of its data, so nothing written beside a script later, by another script saved under the same name or by another program, changes what the window runs, saves or hands to R, and StatsDirect asks before saving over a data file that holds other data. A saved script whose data file is missing, or held open by another program, asks you to put the file back or close it before the script opens.

### Changed
- StatsDirect reopens at its saved position and size, and hides its window as soon as a close is accepted.
- R's own window, when opened from the R script window, runs your own R start-up file first, as R does.

### Fixed
- R processes started from R's own window, opened from the R script window, no longer run the script again. Two such windows opened in quick succession each run their own script, and a script runs whatever R's language setting.
- When closing StatsDirect is stopped by one window (for example by Cancel at its question about saving), the windows asked before it stay open, with their tabs. Before, a clean workbook asked earlier could disappear.
- Close and update starts the installer when a report or an R window is open. StatsDirect closed after the report's question, but the update did not start, so StatsDirect stayed on the earlier version.


##[v5.3.15] 2026-11-20

### Changed
- When StatsDirect updates itself, it checks the downloaded installer before starting it: the file must be signed by StatsDirect Limited and be a newer version of StatsDirect than the one running. A download that fails the check is removed and StatsDirect stays open.
- The check for a new version uses a secure (https) connection to www.statsdirect.com from the start.


##[v5.3.14] 2026-11-20

### Fixed
- The Copy and Open in R buttons on a code block in an AI conversation now work wherever the block appears. In Script AI they did nothing when the R code was indented with tabs, or sat inside a numbered step or a quotation, and Copy still said "Copied". In Learning, Open in R could open a different block of the same reply. StatsDirect now finds the block that was clicked; where it cannot, it says so, and "Copied" appears only when the code has been copied.
- Copy R code and Open R code in Script AI include R code that a reply placed inside a numbered step or a quotation.
- A code block labelled with options, such as "r echo=FALSE", is shown as R in the conversation, as Copy R code and Open R code already treated it.


##[v5.3.13] 2026-11-17

### Fixed
- A large learning record can be exported again. A practice question is given in full the first time it appears in the exported record and referred to on later attempts, with every answer, confidence rating and line of reasoning kept, so a record of many repeated attempts stays within the export size limit. In such a record the attempts are numbered and each question in the PDF carries its identifier. A record in which no question repeats is exported as before.


##[v5.3.12] 2026-11-17

### Changed
- Learning makes better use of the window: the tutor and the lesson materials fit wide, narrow and short windows. The study-context and assessment options are clearer, and StatsDirect's own lessons are told apart from an imported course pack.
- Notices in Learning can be dismissed.
- The ChatGPT sign-in messages use the same wording as StatsDirect for Mac and say that the Codex allowance of any ChatGPT plan, including Free, applies. The tip on the Batch option explains that StatsDirect will ask for new data for the next run.
- The Script AI help page inside StatsDirect describes the administrator AI policy, and the kappa help page carries its current worked example.
- StatsDirect's program files no longer record the folder they were built in.

### Fixed
- The learning record stays small: each practice question is saved once instead of once with every attempt, so repeated practice no longer reaches the size limit at which the record could not be saved. Records from earlier versions open as before; an earlier version refuses a record saved by this one and leaves it unchanged.
- An exported learning record lists only the answered questions of a practice attempt that was ended early.

##[v5.3.11] 2026-11-15

### Added
- Administrators can restrict online AI in Learning, Script AI and Report AI with the Windows policy value AISecurityLevel. Level 2 sends only the typed question, keeping workbooks, scripts, reports and earlier conversation on the computer, and can require an organisation's ChatGPT Enterprise workspace. Level 3 blocks online AI. Restrictions are off unless an administrator sets them.
- Learning has an expanded biostatistics and epidemiology course of 37 lessons and 108 practice questions, up from 12 lessons and 35 questions. New topics include study design, trial appraisal and power, diagnostic evidence, screening, survival with competing risks, regression models, measurement agreement, audit and control charts, causal adjustment, evidence synthesis, comparisons of three or more groups, complex surveys, interrupted time series, small-area rates and health economic evaluation.

### Changed
- The study context and R stage are set in Learning Options, and learners can practise every built-in question without changing their study context.

##[v5.3.10] 2026-11-11

### Changed
- Windows installers and application binaries use Microsoft Artifact Signing.

### Fixed
- R replay uses the selected confidence level for printed exact tests, summary t-test power and Kruskal–Wallis comparisons. Frequency replay includes every selected column in the chosen sort order, and 2-by-2 cohort replay includes risk difference and power.

- Continue in R handles single-study meta-analyses and prints no Cochran Q P value with zero degrees of freedom. The effect size replay shows the individual estimate and leaves out pooled results, as the report does.
- Correlation and proportion meta-analysis omit incomplete studies while keeping the labels on the corresponding rows in the report and the replay.
- Exact incidence rate ratio meta-analysis uses the same eligible strata as the rest of the analysis when a group has no person-time.
- Rate standardization replays show the report's fallback label for a blank stratum name. Meta-analysis replay labels show confidence intervals with consistent spacing and use the selected level in the effect size plot annotation.
- Report imports and pastes remove external SVG presentation references written with CSS escapes or image functions, while keeping references to the chart's own definitions.
- Continue in R and Jupyter notebook export write exact hexadecimal literals for numbers with more than 15 significant decimal figures. A comment shows the original decimal values.
- Royston's adjusted K-squared uses a more accurate normal tail approximation for large deviates.
- Weighted kappa uses the report's grade order in R, including for saved analyses from the Mac, and explains the order beside the weighted result when grades are text.
- R replay shows the Donner-Eliasziw confidence interval for Scott's pi when two grades have usable counts.
- Kappa uses a 95% interval when the recorded level is 0% or 100%.
- The lower confidence limit of multi-rater kappa stops at -1/(m - 1) with m ratings for every subject and at -1 when the number varies.
- Gwet's AC1 confidence limits stop at -1 and 1 in the report and in R.
- Continuing in R from a simulated kappa P value uses the confidence level from the original agreement analysis for the kappa intervals.
- Logistic and Poisson regression leave out later predictors that are determined by earlier ones, name them in the report and count only the fitted rank in the Akaike and Schwarz criteria. Logistic regression can fit a single or a few distinct covariate patterns when the remaining model is estimable.
- Poisson regression accepts an exact fit when the number of complete observations with positive weight equals the number of parameters. The fits report leaves both incidence columns unavailable throughout when there is no exposure column.
- Multiple regression keeps an exact fit after dropping redundant predictors and warns about both the dropped predictors and the lack of residual degrees of freedom. Its ANOVA labels the total uncorrected when the model has no intercept.
- Cox predictor coding ignores categories found only on rows without a time or event. R replay gives the fitted rank and marks aliased coefficients as unavailable.
- Logistic and Poisson regression use the default precision for a zero or negative entry and keep the effective precision when continuing an analysis in R.
- Poisson incidence-rate ratio replay uses the selected sub-population even when an earlier predictor is aliased. An older selection from a different list asks for a new choice.
- Polynomial regression reports an area of zero when all predictor values are identical, and its R replay finishes with the intercept-only fit.
- Offline report HTML sanitization uses DOMPurify 3.4.17 again: the report editor, import and export bundles of 5.3.9 had been built with 3.4.16, although the licence notice and this changelog said 3.4.17, and the build now refuses to bundle a library at a version other than the stated one.
- A recently used file on a drive that is not there, such as a USB stick not plugged in or a network drive that is mapped later, stays in the recent files list, both when StatsDirect starts and when the file is chosen from the list and cannot be opened: a file is taken off the list only when its drive is there and the file is not, or cannot be read.
- The default workbook font and the chart title and label fonts keep their sizes between regional settings: a size is saved with a point as its decimal separator and is read with a point or a comma, so that the 10.5 points saved as "10,5" where the decimal separator is a comma are no longer 105 points where it is a point.
- The "Precision of estimates" box of logistic regression and of Poisson regression takes a value of any length: it stopped at 12 characters, so that a precision typed as 0.00000000001 was cut at 0.0000000000 and was taken as zero.
- Time Series Summary and Contract show the missing-data message when a selected identifier or category is blank or marked missing, including at the end of the selection.
- Kappa replay of two raters, from their columns or from a typed table, gives the report's Maxwell test when a grade is never taken for another, grouping the grades that disagreements join as the report does, instead of stopping at a matrix with no inverse; when the raters never disagree it says that the Maxwell and generalised McNemar tests were not calculated.
- Kappa of more than two raters replays its own analysis in R (the Fleiss-Cuzick kappa of two categories, or the kappa of each category and of all together with the Fleiss-Nee-Landis test) instead of the two-rater analysis of its first two columns; the simulated P of kappa that follows a typed table replays that table instead of a script with no data.
- Kappa of more than two raters stops the upper limit of its confidence interval at 1, the most that kappa can be, as the two-rater report already did; the two-rater R replay stops the limits of kappa and weighted kappa at -1 and 1 as its report does, instead of printing limits beyond them.
- Multiple comparisons saved before 5.2.3, whose record does not name the analysis of variance they followed, ask in Continue in R for that analysis to be rerun instead of replaying a one-way analysis of variance that may not be theirs (the behaviour since 5.3.9, which its notes did not mention).
- The incidence rate ratios that follow a Poisson regression, and the bootstrap odds ratios that follow a logistic regression, mark the row of an aliased predictor "* error: drop this variable *" as the main reports do, instead of showing a ratio of 1 with limits of 1 to 1; an aliased predictor is no longer offered as a sub-population for the incidence rate ratios, and R replay marks the same rows.
- Polynomial regression through as many points as it has coefficients (a quadratic through three points) keeps its exact fit and reports t, P and the partial correlations as unavailable, with a warning that the model is saturated, instead of fitting again by singular value decomposition with "QR solution failed and SVD used" and t = 0; its R replay, which had stopped with an error, prints * for t, P, F, root MSE and adjusted R squared.
- Polynomial regression with fewer complete pairs of observations than coefficients (a cubic through three points) is refused with a message, from the analysis and from a change of degree alike, instead of stopping with an internal error; and R replay of a polynomial that drops powers it cannot estimate (fewer distinct values of x than coefficients) names the dropped powers and prints the equation, degrees of freedom and areas under the curve of the polynomial that is left, where it had repeated a coefficient for a dropped power, given the degrees of freedom of the degree that was asked for, and stopped with an error.
- The Hosmer–Lemeshow test groups whole frequencies as it did before 5.3.9 however large the total: above a total of about a hundred million the tolerance of its cut points, 1e-9 of the total, could merge two groups and lose a degree of freedom, and it now stays below a tenth of a count, natively and in R replay.
- Incidence rate ratio and incidence rate difference meta-analysis replay completes when a stratum has no events in one group, adding the recorded continuity correction (0.5 or 0.01) to the events of both groups of such a stratum as the report does, instead of stopping at a missing value or pooling uncorrected variances; it gives the exact conditional block only when the exact methods were on, and now has the report's I-squared interval and bias indicators (with more than three strata, Egger's interval at 1 - 2(1 - confidence)). A record saved by an earlier version replays with the exact methods on and the default correction.
- The meta-analysis continuity correction chosen in the calculation options is the one applied and shown where the decimal separator is a comma: there a choice of 0.01 or 0.5 was read as 1 or 5, so 0.5 was added whichever was chosen, study labels read [CC = 1] or [CC = 5], and the dialog did not open on the stored choice. Labels give the constant with a decimal point in every language setting.
- Peto odds ratio meta-analysis refuses a study with no subjects, as the relative risk, risk difference and Mantel-Haenszel analyses do, instead of reporting it with a weight of minus infinity.
- The exact confidence limits of I-squared are found to full precision: a limit near 0 agreed with R's to about five significant figures only (0.4052802% against 0.4052719%). Limits already printed are unchanged at the precision shown.
- Meta-analysis replay labels a study whose cell in the labels column is blank as the report and its plots do, stratum (or study) and its place among the studies kept, instead of leaving the label blank.
- Meta-analysis replay gives the forest plot axis the confidence level of the analysis, instead of always 95%, in the relative risk, risk difference, Peto and correlation analyses, and so does the line above each effect size forest plot that gives the pooled estimate with its interval; notes low power beside the Begg-Mazumdar test only with fewer than eleven studies, as the report does; and, when studies tie, gives the report's Kendall tau b with its tie-corrected and continuity-corrected normal P.

##[v5.3.9] 2026-11-09

### Fixed
- Multiple linear regression refuses fewer usable rows than parameters (it still fits, as before, a model whose aliased predictors once dropped leave residual degrees of freedom), refits without a lone constant or all-zero predictor, runs its analysis of variance and other follow-ons when every predictor is dropped, and reports an exact fit (as many usable rows as parameters) with its true sums of squares and its tests unavailable, natively and in R replay.
- Logistic and Poisson regression treat a constant predictor beside the intercept as aliased, giving the intercept-only fit with its rank and residual degrees of freedom instead of failing or reporting invalid degrees of freedom.
- Logistic regression counts only covariate patterns with positive prior weight in the Schwarz criterion and puts Hosmer–Lemeshow cut points in the same place in any row order when decimal weights land on a cut, natively and in R replay; its missing-data warning counts every row that lacks a predictor value.
- The Poisson model analysis shows an unavailable scaled Wald P wherever the scaled z is unavailable, and no-intercept logistic and Poisson replay give the report's likelihood-ratio degrees of freedom.
- Cox survival and hazard plots are split by the chosen predictor even when it is titled None or Strata or shares its title with another predictor, natively and in R replay; the replay also judges a predictor binary by the records the fit uses, as the report does, when a record left out holds a third value.
- LOESS fits both of two predictors with the same title, natively and in R replay.
- Continue in R and notebook export can read back a saved category selection of more than 5,000 values, such as the columns of a frequency, kappa or crosstabs result, when an earlier column's range is longer than the last column's, instead of reporting that the data could not be read.
- Results of more than 5,000 values saved after padding unequal columns with missing values, as 5.3.5 and 5.3.6 saved them, replay from their workbook: Continue in R and notebook export recognise the padding by the recorded hash instead of reporting a changed column, and an edited column is still reported.
- A report's context menu offers Continue in R only for a result whose script will run an R recipe: a reopened follow-on saved without the analysis it continued, whose script has only its data and settings, offers Open data and settings in R.
- Time series summary and contraction of frequencies refuse a blank or missing subject identifier or category with the missing-data message when it is selected, instead of failing with an object reference or index error.
- Opening an HTML report or a notebook removes external url(...) references from chart fill, stroke, filter, clip-path, mask and marker attributes, as pasting already did; a chart's references to its own definitions are kept.
- Pasting into a report removes video and audio elements and poster and background addresses, as opening a report already did, and both remove animateColor animations; on either path a style attribute keeps only its permitted declarations, never an image-set() address.
- Kappa of raters whose columns differ in length, when the jagged ends are padded with missing data as the selection's warning offers, leaves the padded rows out as missing ratings instead of counting them as ratings of the shorter column's first category, both natively and in Continue in R.
- Preferences are kept between sessions: at start-up StatsDirect reads back the preferences it saves in Documents\StatsDirect\statsdirect.json, which it has saved since 2023 but never read, so the main window's position, size and maximised state, decimal places, the default confidence interval, data selection, meta-analysis, worksheet font and chart options, and the recent files that still exist are restored. A missing, damaged or older file, a value StatsDirect cannot use, or a window position no longer on any screen leaves that preference at its default, and nothing is written while the preferences load.
- Continue in R reproduces the analysis of variance of a weighted multiple linear regression that drops collinear predictors, and gives predictors with the same or a blank title their own columns.
- A new analysis result takes the focus in the report, so the ? button and F1 open the help for that analysis instead of the general report help.
- Meta-analysis forest plots number studies without labels by their place among the studies analysed, as the report's tables and Continue in R do, when an incomplete study is left out.
- With the exact methods off, the I-squared interval of two studies is given when Cochran's Q exceeds 2, by Higgins and Thompson's test-based method, as meta's isquared gives it, in the report and in Continue in R.
- Meta-analysis replay gives the bias indicators only with more than three studies, as the report does, and Egger's and Harbord's intervals at the report's level of 1 - 2(1 - confidence), 90% for a 95% analysis, instead of always 90%.
- Summary meta-analysis replay of a risk difference or another difference names the statistic and draws its forest plots on a linear scale about 0, instead of stopping at a logarithmic axis.
- Meta-analysis replay of tables with empty cells, including a study with an event in every subject of one group and in none of the other, completes with the report's figures: it leaves out the studies the report leaves out and applies the recorded continuity correction (treatment arm, 0.5 or 0.01, delayed or not) in the relative risk, risk difference, Peto and Mantel-Haenszel analyses and the typed-in Mantel-Haenszel test.
- Proportion meta-analysis replay gives the report's pooled proportion of 0 or 1, and no Harbord figure, when no study has a responder, every subject responds or the double arcsine inverse reaches 0 or 1, instead of stopping at Harbord's test or giving figures that the report does not.
- Summary meta-analysis replay puts confidence limits selected the wrong way round the right way round, as the report does, instead of giving Egger's bias the opposite sign.
- Odds ratio meta-analysis and Mantel-Haenszel test replay counts a total exactly as probable as the observed one in the exact two sided Fisher P, as the report does.
- Chi-square goodness of fit replay accepts expected counts, percentages or proportions that do not add up to 1, scaling them to the observed total as the report does, and leaves out a category whose observed or expected value is missing, as the report does, instead of stopping.
- Kendall rank correlation replay handles ties as the report does (tau b, the tie-adjusted variance and the report's count of tied pairs), gives the report's exact P from 50 pairs, and keeps the limits of tau within -1 and 1.
- Mann-Whitney replay uses the report's normal approximations for large samples, its exact count without ties, and only the rank sums that can occur with ties, so it no longer runs out of time or memory where the report completes; like the report, it gives no interval for the difference with fewer than 4 values in a sample or when the samples are too small for the confidence asked for.
- Multiple comparisons after a two-way or replicated two-way analysis of variance replay that analysis rather than a one-way analysis, and the analysis of variance after a polynomial regression replays the polynomial regression.
- Agreement replay shows Kendall's tau and its P as unavailable when every subject has the same standard deviation or mean, instead of stopping, and gives the report's P above 1,000 subjects without ties.
- A confidence level typed as 0% or 100% is taken as 95% by the R replay of every report that takes it so, including Mann-Whitney, Wilcoxon, Spearman, Kendall, the z test of two samples, reference ranges and quantiles; the Cox hazard ratios now take it so in the report too, where 100% gave a point interval.
- Paired t replay completes for differences that are constant but for rounding, such as decimal data with a constant shift.
- Principal components replay names items with repeated worksheet titles as the report does.
- The normality report's K2 with Royston's adjustment is accurate when the raw K2 is 1,400 or more, where it was wrong in the seventh figure.

##[v5.3.8] 2026-11-09

### Fixed
- Weighted multiple linear regression retains the selected prior weights when it refits after dropping collinear predictors.
- Risk difference replay gives valid Miettinen–Nurminen confidence limits for symmetric tables and when one study arm has all events and the other has none.
- Meta-analysis replay excludes incomplete studies with their labels and uses the recorded exact or approximate method for heterogeneity intervals and Mantel–Haenszel limits.
- Principal components coefficient replay uses the same covariance or correlation method as the original analysis.
- Cox replay shows the fitted formula, and Wilcoxon replay prints the full rank sum and confidence interval rank for large samples.

##[v5.3.7] 2026-11-09

### Fixed
- Continue in R and notebook replay trim trailing blank worksheet rows even when selections exceed the embedded-data limit, while keeping acquisition hashes and row alignment intact.
- Recorded filtered selections retain the physical worksheet rows of their observations; legacy filtered origins without a row map keep their original bounds.
- R replay retains explicitly typed missing markers in numeric selections without shortening their worksheet pointers or falsely reporting changed data. Only positional acquisition modes trim unused blank-row tails.
- Continue in R and notebook export trim unused blank rows across aligned worksheet and dummy-coded frames together, including in follow-on analyses, and preserve explicitly padded selections. Small observed selections can be embedded even when the selected worksheet range is large, within the existing 5,000-value limit. Conditional logistic replay refuses unequal input lengths before R can recycle values.
- Independent-sample R recipes omit missing observations within each sample, while matched tests and models omit incomplete observations jointly. Summary missing-value counts are retained; weighted summaries and Poisson exposure rules match the native analyses.
- Variance-ratio replay orders the samples with the native double-precision variance calculation and uses the selected group names, matching the native F statistic and degrees of freedom even for near-equal variances.
- Paired t and signed-rank replay support a single column of differences as well as two matched columns. Agreement is offered only for paired measurements. Power calculations use the selected significance level in t tests, simple regression and prospective-risk replay. Exact signed-rank probabilities and advanced confidence limits are preserved.
- Grouped logistic R replay combines matching predictor patterns and prior weights before fitting and uses frequency-weighted goodness-of-fit diagnostics, including zero prior weights and weighted totals below ten.
- Poisson confidence intervals and diversity replay omit typed missing counts; diversity also applies the native positive-integer count rule.
- Reference-range replay distinguishes population coverage from confidence in the limits, retains distribution-free results at all supported sample sizes, and calculates lognormal results only for positive data.
- Risk, diagnostic and number-needed-to-treat replay uses the selected confidence level throughout. Exact heterogeneity intervals in meta-analysis use its selected confidence tails.
- Agreement uses exact Kendall probabilities where available and consistent groups for near ties. Signed ranks uses bounded, appropriate approximations for large samples; Spearman works beyond twelve observations. PCA reliability retains the selected confidence, method and item names and handles two-item scales.
- Normality, Poisson confidence intervals and diversity replay every selected column. Diversity handles absent singletons or doubletons and nonnegative variances; t, z and regression replay handle the native confidence defaults and degenerate paired differences.
- Model replay keeps responses, exposures and weights distinct from predictor headings, preserves exact predictor patterns, and improves GLM standard errors without treating aliased columns as independent. Native weighted models omit zero-weight rows correctly; Hosmer–Lemeshow grouping is deterministic and safe with fractional weights. Undefined diagnostics are reported as unavailable.
- Cox, agreement and LOESS replay use the selected confidence levels. Meta-analysis records its exact or approximate method, including the chosen I-squared and study intervals.
- Acquisition, missing-data and numerical R replay regressions, including a native filtered-grid reread, now block Windows CI.
- Automated tests and diagnostic test modes use isolated user-data folders instead of writing to the user's preferences, R workspace or example workbook.
- R regression checks clean only their own temporary files. Failed diagnostics retain their isolated crash evidence, and replay tests compare acquired data with native results and real R.
##[v5.3.6] 2026-11-08

### Fixed
- Continue in R, Open in R and saved notebooks no longer carry the blank rows that a whole-column selection takes in from a sheet whose other columns are longer. The run record keeps the selected columns up to the last row that holds a value in any of them, the same row count for every frame of the analysis, so the R script's vectors, their row ranges and the hashes that detect a changed worksheet all describe the same rows, and the recipes' summary lines and plots that read from the raw vectors match the report instead of showing NA. Missing values among the data, including a trailing blank in only some of the columns, are kept, so paired and sequentially selected columns keep their row alignment.

##[v5.3.5] 2026-11-08

### Changed
- Desktop Help has Home, Contents and the authored keyword Index in its toolbar, with the same published help and tutor content available to the Windows and Mac builds.
- Offline report HTML sanitization uses DOMPurify 3.4.17.
- Setup includes the .NET 10.0.14 Desktop security update and upgrades older .NET 10 Desktop prerequisites; the standalone MSI retains its compatible runtime minimum.

### Fixed
- Grouped analyses preserve leading and trailing missing observations and filtered-row alignment, avoiding incorrect unequal-length selection errors. Recorded data replay retains each column's header and worksheet context; groups without usable observations are refused.
- Selection errors report both required and provided row counts. Repeated-data selection can retry after a missing identifier, and handles pivot/cancel returns safely. Separate repeated-measures matrices retain their subject rows and header context across repeats.
- Matched observations retain their original row positions in paired tests, rank correlations, agreement and repeated-measures/data-matrix analyses. A leading blank no longer shifts a paired sample before missing-value padding; independent samples and count tables keep their existing acquisition behaviour.
- Sequential numeric selections for regression, crossover analyses and weighted summaries retain matching rows before incomplete observations are removed. Formula transformations retain missing operands in their original output rows, and selected empty headers are normalized before determining later column lengths.
- All pairwise differences use each sample's own observed length and allocate the Cartesian product, avoiding incorrect zero-filled values, bounds errors and an incorrect output-size check when the sample sizes differ.
- Missing categorical predictor values remain missing during dummy coding instead of becoming the reference category. Mixed regression selections retain their source rows before incomplete records are removed; domain checks retain strict count-table rules.
- Grouped logistic regression excludes incomplete totals before stacking equal predictor patterns, so a missing row cannot discard a valid duplicate pattern.

##[v5.3.4] 2026-11-06

### Fixed
- Desktop Help uses the native Home, Browse topics and search controls without the extra website header. Selecting a parent title expands its branch and keeps the current topic in place. Overview links open the parent pages.

##[v5.3.3] 2026-11-06

### Changed
- In Learning, Stop keeps the question and the part of the reply already received in the transcript, with a note that the reply was stopped; asking again is a new question.
- The lesson guide no longer shows a review line; who reviewed a lesson and when stays in the lesson's record and the learning-record exports.
- While the tutor reads a document you have shared, the status line says so.

##[v5.3.2] 2026-11-06

### Changed
- A question R asks in the console appears in the transcript as its own line when it is asked, and stays there when Stop or an error comes before an answer; the answer follows on its own line. A screen reader hears each question once, by its number, from a region of its own, and the input box is announced as the R console input with its prompt; the status line no longer carries the question. The console page is the one the Mac program shares
- The desktop help and the help website are built by the StatsDirect Help Editor instead of MadCap Flare: the same topics and context-sensitive links, with a new reader and search.
- The built-in tutor's lessons, questions and learning pathways are built from the authored content maintained in the StatsDirect Help Editor, including each question's difficulty and learner goals.

### Fixed
- Executed R commands remain available to Up/Down recall after Clear output and display reload, independently of the transcript. Multiline batches remain intact; answers to R questions and unexecuted Script edits are excluded. On the Mac, whose console has no Clear output yet, recall is unchanged.
- Clear output removes old R questions from the console's replay history, so reloading the display does not bring answered or cancelled questions back. A question R is still waiting for remains available to answer after clearing or reloading the display. This is Windows only until the Mac console gains Clear output.
- In Learning, a tutor question with lettered options gets Answer A to E buttons beneath it, and the reply box says it takes an answer. Returning to a lesson no longer repeats its study-guide question, and repeats already in a record are shown once. The line naming the lesson and content version under a tutor reply is gone; only further-reading links remain.

##[v5.3.1] 2026-11-01

### Changed
- Windows installers use WiX 7.0.1, retaining the post-UAC foreground handover extension and existing upgrade identities.

### Fixed
- The installer requests foreground for its visible progress window after successful Windows elevation, addressing the Explorer/UAC focus handover. Hidden or minimised windows are left alone.
- The request is made on the installer window's own thread, and when Windows refuses it the window is raised once and at once returned to its ordinary place in the window order, so it is seen without staying on top; hidden, disabled, minimised and already-topmost windows are left alone
- The R script window running each command through Rscript, because the installed R is older than 4.2 or 32-bit, says so in its status line rather than that the workspace is retained
- A worker file that Windows cannot run, as distinct from a missing one, sends the R script window to Rscript with a notice, as a worker that cannot start does, rather than leaving the window without R

##[v5.3.0] 2026-11-01

Version 5.3.0 brings an interactive R console into the R script window. Console and Script share a persistent workspace, so users can explore results, answer R prompts and continue calculations without rerunning the whole script. The statistical engine's results are unchanged.

### Added
- R SVG and PNG charts open in a separate viewer with zoom, pan and Fit controls. Copy and Save use the full retained chart independently of the visible area, and each chart revision keeps its own viewer.
- The R script window has Console and Script views of one persistent R workspace, with real input prompts, Stop and Restart. Console commands join the editable script, while opening an R file, notebook or AI suggestion leaves execution to the user.
- Each R window runs R in its own native child process. Stop interrupts a calculation or question while retaining completed assignments; Restart explicitly clears the workspace while preserving the script.
- R chart cards retain their own complete plot and earlier revisions, with Open and Copy actions; ordinary Windows plots use SVG with a PNG clipboard alternative. Saving and closing use the current editable script, and restoring the display does not rerun R code.
- Desktop and web help describe the integrated console and the simplified Analysis menu.

### Changed
- A compact Data info button replaces the trolley icon wherever data information was available. Hover or click to inspect the variables already supplied; current instructions and variable controls retain their original layout.
- Calculator has a separate section in Analysis immediately before Options. The Tools menu, external program shortcuts and separate R launcher are retired; File > New R session and contextual R actions remain.
- The R script window runs R through a worker that takes any 64-bit R from 4.2 (April 2022, the first R for Windows with UTF-8 as its native encoding): the newest such R installed is used, and when none is installed More > Set up R offers the current one, R 4.6.2, from CRAN. R before 4.2 and 32-bit R are not taken by the R window, which says so; R's own templates still run with any installed R. Verified on R 4.6.2 and R 4.2.3.

### Fixed
- The Windows R console no longer nests R's DLL REPL inside an incompatible error wrapper, which could underflow R's protection stack and cause intermittent heap corruption during startup. Balanced parsing and evaluation preserve Stop, errors, continuation, completed assignments, printing, warnings and charts.
- The R console follows charts through image loading and input resizing when the reader is at the end; scrolling up, selecting text or holding a chart button preserves the reader's position. Open and Copy remain beneath each chart.
- Console Up/Down command recall includes code run from Script or Continue in R, including the startup script. Multi-line submissions stay intact and are not appended to Script a second time; opening unexecuted code and answers to R questions do not enter command history.
- Native report charts copied as SVG carry their labels as positioned vector outlines, matching the reliable R-chart copy in Word's Convert to Shape. Label sizes and rotations survive conversion; the original report and its private clipboard fragment retain their text.
- The R chart popup keeps its menu alive after closing, preventing a disposed-menu exception when Copy runs. It offers Copy, Save chart as SVG and Save chart as PNG, and targets the selected chart revision even when two cards contain identical pictures. Saved SVGs keep Office-compatible label positions; PNG exports preserve native pixels or render SVG at higher resolution.
- The Learning and AI transcript bundles use DOMPurify 3.4.17, matching their pinned dependency manifests and licence notice.
- The report editor's third-party notice names marked (MIT), bundled since 5.2.9 for a notebook's Markdown, in its opening line with the project's address, and lists its licence in order as the notice builder writes it; the builder finds the bundled packages on Windows as on other systems
- A long script runs in time proportional to its length: the R worker parses a submission once, as R's source() does, and the functions it defines share one source reference rather than each keeping a copy of the text that follows them
- A global calling handler installed by one console command still fires in the next, as in R's own console; a tilde in a path means what it means in Rscript and Rgui, the Documents folder by default; closing an R window asks R to end its session, so R removes its temporary folder, and the session's chart snapshots leave the R folder with it; the weekly housekeeping of automatic chart files covers the console's files and runs for the console too
- An answered R question keeps its question in the transcript, and a screen reader hears the question; Stop shows as interrupting until R unwinds; a worker that cannot start or a console page that cannot load reports so at once rather than showing R running for ever; a file the console reports written opens if it is a document and is shown in its folder otherwise; a template's own R output files are not reported as a console command's
- Report chart labels copied as vector outlines use the nonzero fill rule, so fonts with overlapping strokes stay solid, and a label with a character the font cannot draw keeps its text for the receiving program's own fallback; Help on Check for Updates opens the Help menu topic
- Values saved to a picked sheet, such as the fits and residuals of a multiple linear regression and the fits of LOESS, go to that sheet: the sheet picked for an operation's output comes before the selection its steps keep, which had sent the values into the workbook of the data after the current selection whatever sheet was picked; the frames after the first follow it, and a pick of a new sheet makes one sheet

##[v5.2.9] 2026-10-24

Version 5.2.9 exports a report as a Jupyter notebook and opens StatsDirect notebooks again, including notebooks saved by Jupyter tooling such as JupyterLab, VS Code and nbconvert. The statistical engine's results are unchanged.

### Fixed
- A StatsDirect notebook saved by Jupyter tooling, which writes JSON objects with sorted keys and splits text into line arrays, opens again: File > Open matched a dataset's columns with the run's held data by position in the saved object and refused such a notebook as conflicting with the held values; it now matches by column title
- A report's charts show in JupyterLab, VS Code and nbconvert: an exported notebook's chart attachment now lists its PNG first, which JupyterLab renders, and carries its SVG as base64 text, which every notebook renderer decodes; the attachment had carried the SVG text itself, which rendered as a broken image. Opening a notebook accepts an SVG attachment as base64 or as text, and a report block carries no blank lines, at which a Markdown renderer would end the block: a blank line inside preformatted text is written as a character reference, which reads back as the line itself
- The script that Continue in R writes from a notebook's run record keeps the record's run stamp inside its comment line, so a crafted notebook cannot add R code to the script that runs
- A result keeps its help topic through the notebook and back, so Help and F1 on a reopened result open the method's topic; the exporter's own notes, which it writes afresh at each export, no longer come back as report sections, so a report of up to 1,000 sections reopens, while such a note edited in a notebook editor is kept as a report note; titles' dollar signs and tildes are escaped, so a renderer neither typesets them as mathematics nor strikes through
- File > Open refuses a notebook whose worksheet text exceeds Excel's 32,767-character cell limit rather than writing it cut short, refuses a notebook nested too deeply for the report browser before any document is created, and tells a notebook of another kernel without StatsDirect metadata apart from a StatsDirect notebook with the wrong kernel; a notebook that fails to open leaves the recent files; a result that a running analysis appends while a notebook opens is kept
- Export Jupyter notebook refuses a notebook that would exceed the 90 MB limit StatsDirect opens, and two workbook inputs under one held-data key, with guidance, rather than writing a notebook that cannot be opened; an oversize report reply is reported at once rather than after 45 seconds
- Opening a notebook or a report drops media elements and the poster, cite, background and download URL attributes, which the sanitizer had kept

### Added
- File > Export Jupyter notebook saves a report as a portable `.ipynb` with its edited narrative, original StatsDirect tables and charts, complete recorded analysis inputs and available R replay. The R cells are unexecuted, with empty outputs; running them in an R Jupyter kernel leaves the original report cells in place. Missing or changed required input data stops export with recovery guidance.
- File > Open imports StatsDirect-exported R notebooks into new, unsaved report, R script and data documents. It restores the notebook's current report cells, notes, supported saved R outputs and current R code without running it; embedded typed data also support Continue in R when the original workbook is absent. Save the components separately as HTML, R and XLSX: opening leaves the `.ipynb` unchanged. Unsupported notebooks or incomplete data are refused, and a failed import removes only its own new documents.

### Changed
- The report File menu replaces the duplicate Word/PDF Export submenu with Export Jupyter notebook. Word and PDF remain available through Save As; exporting a notebook preserves the editable HTML report's path and unsaved edits.

##[v5.2.8] 2026-10-22

Version 5.2.8 completes the charts of Continue in R: every chart follow-on now draws its plots in the script, the Cox regression's survival and hazard plots, the logistic regression's diagnostic plots, the linearized estimate plot and the polynomial regression's curve with its bands joining the regression plots of 5.2.7. The statistical engine's results are unchanged.

### Fixed
- Continue in R from the remaining chart follow-ons draws their charts in R after the analysis: the Cox regression's survival and cumulative hazard plots, split by the strata or by a binary predictor as chosen, with the log-log plot for a split; the logistic regression's eight diagnostic plots; the linearized estimates' selected model through the data; and the polynomial regression's curve alone and with its confidence and prediction bands, which had no R recipe at all

##[v5.2.7] 2026-10-21

Version 5.2.7 restores the Further analysis drop-down after an analysis whose first follow-on waits for Run, such as multiple linear regression, logistic regression, Cox regression and Poisson regression, and makes Continue in R draw the plots of a simple or multiple linear regression's chart follow-ons. The statistical engine's results are unchanged.

### Fixed
- The Further analysis drop-down shows after an analysis whose first follow-on waits for Run, such as multiple linear regression and logistic regression: the top bar grows to its content whenever it is too short for it. Since 5.2.0, when the report's toolbar took the main toolbar's place, the main toolbar hides while a report is in front and the bar had shrunk to the window tabs, so the row holding the drop-down was laid out below its visible edge; a follow-on that starts on its own, such as the simple linear regression's interpolation, re-sized the bar and so hid the fault
- Continue in R from a chart follow-on of a simple or multiple linear regression draws the chart in R after the regression: the residual plots, the regression line through the data, the line with its standard error and confidence bands, and the line with its prediction interval; the R script window had shown the regression's tables and no chart

##[v5.2.6] 2026-10-18

Version 5.2.6 makes a chart copied from the R script output paste into PowerPoint and Word as a vector graphic, as a chart copied from a report does, and keeps the labels of either chart in place when PowerPoint converts the graphic to shapes. The statistical engine's results are unchanged.

### Fixed
- Copy image on an SVG chart in the R script output pastes into PowerPoint and Word as a vector graphic, which Office can convert to shapes, with the PNG and bitmap forms in Paste Special, as a chart copied from a report does: the copy is now published as the report publishes a chart, in the same forms, order and lifetimes, where the pane's own publication had PowerPoint taking the PNG. The copy's SVG root carries plain numbers in place of points, as the report's copy does, and its labels go as positioned paths rather than R's references to glyph symbols, whose offsets PowerPoint's Convert to Shape drops
- A chart copied from a report, or saved as an SVG file, positions its labels by their measured left edges, as PowerPoint's conversion of a graphic to shapes places them whatever the alignment says, so that the labels keep their places after Convert to Shape

##[v5.2.5] 2026-10-18

Version 5.2.5 changed the chart copy from the R script output for PowerPoint and Word; the change proved insufficient, and 5.2.6 completes it. The statistical engine's results are unchanged.

### Changed
- Copy image on an SVG chart in the R script output no longer carries an HTML form, and its SVG root carries plain numbers in place of points; PowerPoint's Paste still took the PNG

##[v5.2.4] 2026-10-18

Version 5.2.4 makes the document tabs easier to tell apart and corrects four faults found in a review of 5.2.3. The statistical engine's results are unchanged.

### Changed
- The document tabs are drawn by the program: a gap between tabs, a border, and a coloured bar on the selected tab, in the system's colours and in high contrast, so that the open documents are easier to distinguish.

### Fixed
- Continue in R for a probit or logit analysis with a control group stopped with "did not converge" on ordinary data although the fit had reached its optimum: the script's polishing step, which used the expected information, walked away from the optimum when the natural response was small. The script now polishes with Newton's method on the observed curvature; the expected information still gives the standard errors, and the results in the cases that did converge are unchanged.
- Pasting a picture copied from Word, PowerPoint or a browser into a report gave "[External image omitted]"; the picture on the clipboard is now taken when the copied fragment is nothing but a picture pointing at a file or a web address.
- Chart axes labelled ticks below 0.0001 as 2E-05 beside plain decimals on the same axis; one notation now labels the whole axis, plain decimals unless a label would be much longer so.
- Continue in R labelled the user's data with the help example's names in the paired t test's agreement plot and the unpaired t test's means; the scripts now carry each column's title, as <variable>_title, and the recipes use it. The relative-risk meta-analysis L'Abbe plot's axes follow the data instead of the help example's 0 to 25%.
- Report pictures exported or copied as PNG are drawn on a canvas prepared for reading back, shared with the Mac version, so that an exported picture cannot come out blank.
- The automatic chart files of R runs, named by run, device and page, accumulated in the R folder; those a week old or more are removed when a run starts.
- A Tukey box-and-whisker plot drawn horizontally in R takes its exact value-axis limits; the axis option R ignores for that orientation is no longer used.
- When the open workbooks change after sharing was confirmed in the AI pane, Send keeps the explanation that they changed instead of the general reminder.
- Help from the Learning window opens the Learning topic, and Help from a report whose cursor is in no result opens the Report window topic, rather than the help's contents page.

##[v5.2.3] 2026-10-17

### Changed
- Box-and-whisker plots offer Tukey hinges, alongside the existing interpolated quartiles. Continue in R for this option emits a direct native `boxplot()` call, adding only the code needed for the selected options; the existing default remains unchanged.
- File > New R session opens a blank, editable R script window.
- Report and Script AI use one "Share open workbook data" option for all open workbooks, with workbook identities retained in data reads and R snapshots. The workbook chooser is removed; sharing remains explicit and is confirmed again when the open-workbook scope changes.
- Continue in R uses standard R graphics and statistical results where equivalent, with compact, readable plotting code. It omits unrelated help demonstrations and duplicate analyses while retaining StatsDirect's advanced intervals, exact and mid-P inference, and selected analysis settings.
- Ordinary R-session plots on Windows default to SVG, with one uniquely named file per page and isolated chart drawing definitions. Explicit devices, filenames and SVG options remain effective. Mac ordinary R output retains its PDF default; integrated report charts use SVG on both platforms.

### Fixed
- The R script editor has a standard right-click menu for Undo, Redo, Cut, Copy, Paste, Delete and Select All, acting on the selected code.
- A single selected report picture copies into chat and Office as an image, preserving SVG for applications that support it. Picture selection remains stable after a click in a short report window; text and mixed-content copies retain their formatting.
- The paired t-test R agreement chart places its caption above the plotting area so it cannot overlap the agreement limits.
- Enter after a chart or picture creates a normal paragraph in the same report result, including when the picture is selected. Typing, undo and redo work without adding a separate text section.
- SVG, PNG and bitmap pictures copied from an R session or another Windows application paste into editable report text, with images embedded for saving and undo/redo. R's Copy image preserves SVG vectors and supplies a PNG fallback for other applications.
- Chart axes omit insignificant decimal zeros while retaining genuine fractional values and local decimal separators. Automatic axis selection also handles very small ranges without a decimal underflow error.
- R recipes honour selected confidence levels and exposure values, keep weighted observations paired and ordered for centiles, and handle random integer ranges containing a single value. Deming regression retains the selected error ratio and BCa bootstrap intervals; it and meta-analysis exports report the selected analysis without conflicting duplicate calculations. Kaplan-Meier curves retain the chosen censoring ticks and event markers.
- Probit/logit R replay supports fitted natural response from positive controls and heterogeneity-adjusted dose intervals, with the full nuisance-adjusted covariance, selected confidence and explicit unbounded confidence sets. Its exported helper is self-contained and uses base R. Shared follow-ons retain the selected model, complete observations, adjusted plots and both excess/total forward responses.
- Native dose-response analysis no longer counts low-dose observations twice when initializing the background response. Pearson goodness of fit includes the independent controls, Fieller intervals use the adjusted covariance and critical value throughout, and unused unbounded intervals do not cancel valid selected limits. Further statistics retain all complete treated rows in selection order and consistent slope variance/standard errors; plotted confidence bands use the full selected covariance.
- R replay preserves probit versus logit models, selected confidence, interpolation requests and actual parent analysis for shared follow-ons. Quantiles and summaries include every selected column; nonparametric regression intervals use the chosen confidence; Friedman/Cochran use the selected blocks without unrelated examples.
- Survival and forest R plots retain selected observations, intervals and axis choices. Optional survival limits remain aligned with their groups, including when other groups omit limits. ROC curves, areas, confidence intervals and cutoff markers now consistently follow the selected comparison direction, and redraws retain manually chosen cutoffs without reopening their calculator.
- Fresh simple regressions rebuild their fit from newly selected observations, and Friedman multiple comparisons refresh ranks when their selected data change.
- Continue in R preserves acquired input order, worksheet hashes, missing rows and original origins even when an analysis sorts or filters its working data, including polynomial regression follow-ons. Large selections retain worksheet references, and genuine worksheet changes remain detectable. Spread and histogram drawing sort private copies.
- Graphical R recipes use the selected chart data, titles, labels and recorded choices instead of extra help illustrations. Bar, frequency bar, histogram, normal-score, spread, line, scatter, ladder, error-bar, pyramid and control plots reproduce the requested chart; histograms keep their selected bins without an unrequested logarithm, frequency bars use native proportions for multiple columns, and pyramids made from totals split the counts equally. R charts use readable native typography and retain the selected axes and analysis settings.
- Continue in R for a box-and-whisker plot uses R's native `bxp()` drawing and standard statistical functions, preserving the selected columns, summary method, fences, confidence level, orientation, titles, labels and numeric axes. Readable R font sizes and wrapped captions replace the desktop drawing emulation. Chart choices are stored with new report results; older results use standard options with a notice when their original choices were not recorded. Native box-and-whisker charts also honour the Box axes option in both orientations.
- Finding box-and-whisker chart scales and drawing charts preserve the selected data's original order. Large worksheet selections no longer falsely report changed data in Continue in R after the chart options sorted the recorded values. Long R chart titles and axis descriptions wrap to fit the page, and the default mean-confidence-interval label uses the intended plus/minus sign.
- Automatic R chart filenames include a unique run identity as well as device and page numbers, preserving charts and their file links across reruns, concurrent script windows and application restarts. Each script window shows only its own automatic charts, and temporary runner scripts are excluded from output links.
- Imported and pasted report charts preserve their own SVG glyphs, colours, clipping and gradients, including repeated charts and R identifiers containing `=`. Chart styles and local drawing references remain separate through editing, HTML reopening and Word/PDF export.

##[v5.2.2] 2026-10-16

Version 5.2.2 corrects the display of multiple R charts in the script output pane, preserving each chart's lettering and drawing styles.

### Fixed
- R charts in the script output pane display in separate SVG documents, preventing lettering, clipping and other drawing definitions from one chart corrupting later charts on the same page.

##[v5.2.1] 2026-10-16

Version 5.2.1 shows the charts an R script draws in the script window, corrects the tabs of the document windows and fixes opening older RTF reports. The statistical engine, its operations, the Continue in R recipes and the help are unchanged from 5.2.0.

### Added
- The R script window shows the charts a run writes, SVG as the program's scripts draw and PNG or other pictures, in its output under R's transcript, each after its name and with its file as a link, as the Mac's script window shows them; the output pane is a web page, so a chart is drawn at its own size or narrowed to the pane, and the pane scrolls, selects and copies as a page does. The files written are still listed as links. A plot drawn without a device of its own goes to an SVG file in the R folder, one per page, rather than to R's default PDF for a run, and a PDF a script writes is shown in the pane too.
- Report Save As offers Word documents (.docx) and PDF alongside the default editable HTML format. Word and PDF save a copy, preserving the report's HTML save location and any unsaved edits.

### Fixed
- Help > Example workbook opened with its tab blank, because the workbook is named after its tab is made; the tab of every document now follows its title, so the example, an imported file and a renamed report show their names, and the tab's tooltip gives the saved file's path, or the name of an unsaved copy.
- Opening an older RTF report immediately after starting StatsDirect could fail with a `RtfPipe.TextEncoding` error and leave an empty report. The importer now enables legacy text encodings itself; it no longer depends on first importing a CSV or XLSB file.
- The startup logo stays visible until the main window has finished opening and painted, avoiding an empty interval while the workspace loads.
- Closing the last report window no longer encounters a disposed-icon error while Windows rebuilds its document controls.

##[v5.2.0] 2026-10-13

Version 5.2.0 brings the Windows workspace into step with the Mac version and adds learning. Reports, scripts and data grids share one document toolbar in the Mac's order and with the same symbols, report charts align and keep their alignment, and start-up opens a worksheet without a chooser. Help > Learning offers lessons, provider courses and practice with records kept on the computer, and an AI tutor that works through the learner's own ChatGPT account, with the connection component downloaded and verified on first use rather than installed. R scripts gain a read-only AI assistant, and a missing R is installed from CRAN's verified installer when first needed. The statistical engine, its operations, the Continue in R recipes and the help are unchanged from 5.1.1.

### Changed
- Help remains after Window; Check for Updates is in Help, and Example workbook has its own section before About StatsDirect, which stays last. Script tools end with AI then R+, using the same symbols as Mac; R+ retains the accessible Open in R label.
- Report charts start left aligned. Left, Centre and Right work on a single selected SVG or raster picture as well as text, with undo/redo and alignment retained during resizing, copying, HTML reopening and Word/PDF export.
- Reports, scripts and data grids use one document toolbar, with the same Windows-style icons and command order as the Mac version: Save, Undo/Redo, Cut/Copy/Paste, Find, document tools, then Help and R where available. Report formatting moves into More at narrower widths; scripts and grids use native More overflow. File menus retain New, Open, Save As and printing. The script's separate lower Run row is removed, with its language selector available through More.
- The report toolbar's R button is disabled, with the reason in its tooltip, while the cursor is in a note without a record of a run or the report has no recorded result; enabled, its tooltip names the result it continues. The Mac version follows the same rule.
- Startup opens the supplied document or a blank worksheet, without a compulsory Open/New chooser.
- Missing-R setup offers a verified official installer with progress, cancel/retry and an executable-readiness check before resuming the pending Run/Open in R action.
- Script AI replies update incrementally without resetting the conversation on every chunk, and the conversation scrolls with a reply as it arrives while the reader is at its end. Scrolling back or selecting text pauses automatic following; returning to the bottom resumes it. Replies are read as UTF-8, so a minus sign or a Greek letter shows as itself; a dropped connection says why, and Send reconnects by itself while the sign-in is held. The conversation is a page rather than plain text: headings, lists, tables, emphasis and links are rendered, and each R code block has Copy and Open in R.
- Selecting text within a growing reply preserves the selection and reading position as further chunks arrive, including backwards selections and selections across formatting. If the conversation browser fails, closing and reopening the pane recreates it and restores the latest conversation with the same security restrictions.
- Connection diagnostics record only error types, recognised protocol message types, identifiers and lengths. Raw responses and exception details are excluded, and upgrading removes diagnostics written in the older format.
- Script AI's Open R code and per-block Open in R retain the source script snapshot, worksheet values actually read and preceding R blocks, so follow-up code can use the data and variables discussed. Opening code does not execute it or reread edited worksheets.
- Learning replies retain highlighted text and reading position as chunks arrive and when the completed reply replaces them. Copying preserves the selected text at paragraph boundaries and across formatting, including backwards selections.
- Reopening Learning after its browser fails restores the saved conversation, draft and latest reply without sending the question again. Closing a failed window retains received partial text, marked incomplete. Learning's Open in R retains approved source snapshots, worksheet values and earlier R blocks within the selected lesson; local replay data survives reopening and stays out of learning-record exports and AI conversation text.

### Added
- Help > Learning and Learning Options reuse the Mac lesson library, provider courses, learner preferences, independent practice and learning-record exports. Records stay local; sharing document context with the user's ChatGPT account requires confirmation for each question.
- R scripts have a dockable, read-only AI assistant in the existing toolbar. Suggested code opens for review before execution.
- Script AI groups sharing, question entry and Send/Stop at the top, with the conversation and code actions below. Help > Example workbook opens an editable unsaved copy of the supplied workbook.
- The Learning assistant can run ten supported analyses through the unchanged StatsDirect engine on approved worksheet ranges, adding normal HTML/SVG report results with Continue in R. Stale, cancelled, unapproved and duplicate requests are checked before publication.
- The ChatGPT connection component, OpenAI's app server, is downloaded on the first Use my ChatGPT rather than installed: the pinned release is fetched from OpenAI's GitHub over HTTPS, checked against its pinned size and hashes and OpenAI's publisher signature, and kept in the user's local application data, where a damaged copy is repaired without touching account data. Opening Learning or the AI pane downloads nothing, and a policy value under Software\Policies\StatsDirect, DisableOnlineTutor, turns the online tutor off while the lessons, practice and R examples remain.
- AI assistance on the report toolbar as well as the script window: it answers questions about the result the cursor is in and offers that result's workbook for sharing; Enter sends the question and Shift+Enter adds a line.
- Mathematics in the assistant's replies is rendered offline, and sharing, once confirmed, holds for the application session until the shared documents change.
- R data files (.rds, .RData) open and save through R, Excel data are imported with their column types, earlier RTF reports open as new reports with their charts converted, and C#, VB and R scripts open in the script window.

##[v5.1.1] 2026-10-11

Version 5.1.1 corrects the scripts that Continue in R writes. Reviews of version 5.1.0, on Windows and through the Mac port of the engine, found that many scripts followed the help's example rather than the run: a fixed number of predictors, an intercept, no weights or the default of an option whatever the run had chosen, intervals at 95% whatever the level, and in two cases a setting that no run records, so that the script stopped. Each script now follows the run's data, options and confidence level, and scripts run at the same time from several script windows no longer share their files. The toolbar of a report gains an R button that continues the result the cursor is in, or the latest result, in R.

### Added
- Continue in R: an R button on the toolbar of a report, after Help, continues the result the cursor is in, or the latest result when the cursor is in none, as Continue in R on the right-click menu continues the result under the pointer.

### Fixed
- Continue in R: scripts run at the same time from several script windows shared two files, so that one run could show another's output or stop with "The process cannot access the file"; each run now has files of its own, removed when it is over.
- Continue in R: the script of a multiple linear regression fitted an intercept and ignored the weights whatever the run's options; it now follows the run's intercept option and weights, and its lines take the run's number of predictors.
- Continue in R: the script of a logistic regression assumed three predictors (one predictor stopped with "subscript out of bounds"), an intercept, no prior weights, grouped counts (individual responses of 0 and 1 stopped the script) and a 95% interval whatever the level chosen; it now takes the run's predictors, intercept option, prior weights and confidence level, and merges individual responses by covariate pattern as the report does.
- Continue in R: the script of a Poisson regression assumed eleven predictors, an exposure and an intercept, so that a run with one predictor or with counts alone stopped; it now takes the run's predictors, exposure, intercept option and prior weights.
- Continue in R: the script of a polynomial regression fitted degree 2 whatever the degree chosen; it now fits the run's degree.
- Continue in R: the script of a Cox regression left the strata out, so that a stratified run gave another model, and reported the first predictor only; it now stratifies as the run did and reports every predictor.
- Continue in R: the script of a log-rank test ran the help's own stratified example on the help's data after the run's test, and weighted the Wilcoxon test by Peto and Prentice whatever the method chosen; it now runs the stratified test on the run's strata, with the run's weighting method.
- Continue in R: the script of a conditional logistic regression assumed six predictors (one predictor stopped with "subscript out of bounds"); it now takes the run's predictors.
- Continue in R: the bar chart's script coloured three series and the box and whisker plot's script drew two groups whatever the run had; they now draw the run's series and groups.
- Continue in R: the scripts of other analyses also ignored options the run had set, so that the script fitted another model than the report: the weighting method and table of a weighted kappa; the frequency weights of the Gini coefficient; the score method of a normal plot; the utility weights of an abridged life table, and its fractions of the last interval of life when none were given; the type of an effect size meta-analysis (effect sizes given, or the weighted mean difference); the model of the linearized estimates; the logarithms of the doses and the other centile of a logit or probit model; the type of summary statistic and the standard errors of a meta-analysis of summary statistics; the population proportion exposed of a prospective study; the expected risk without treatment of a number needed to treat; the inverse transform of a proportion meta-analysis; the conservative limits of a reference range, which also stopped with fewer than 201 values; a time series summary's observation of 0 at time 0; the observer that is the reference standard of a universal agreement coefficient; the population standard deviation of a single sample z test; the baselines of a crossover trial; the two centiles of a univariate summary; the study type and exact test of a 2 by 2 chi-square test; the formula, predictors and chart labels of a LOESS fit; the regressions and seed of a method comparison; and the reversal correction and the covariance matrix of principal components. Each now follows the run.
- Continue in R: the help's own data and sizes were still in some scripts: the Gini coefficient's script computed Brown's G of the help's births and deaths; the z test's script compared the help's first and last 50 values; the time series summary's script compared two groups by the help's names; the universal agreement script compared the help's two groups and took three dimensions; the normal plot's script remarked on the help's four values of 75; the principal components script named four questions; the Cox regression's script reported the first predictor only. Each now takes the run's data.
- Continue in R: a setting the run skipped or was not asked for is NULL in the script, rather than left out so that the script stopped on it.
- Continue in R: intervals that the scripts gave at 95% whatever level the run chose now follow the run's level: the rate ratios of a Poisson regression; the odds ratios of a conditional logistic regression; the slope of a simple linear regression; the difference of a Mann-Whitney test; each study's proportion in a proportion meta-analysis; the exact limits of the diagnostic test's odds ratio and of the pooled rate ratio and rate difference; the exact and approximate limits of each effect size; the inconsistency's limits of the effect size, correlation and Mantel-Haenszel meta-analyses; the exact limits of the log-rank hazard ratio; the Monte Carlo limits of an abridged life table; and the intraclass correlation.
- Continue in R: the script of a conditional logistic regression stopped when a predictor's title had a space; the formula now quotes the titles.
- Continue in R: the scripts of a normal plot and of a method comparison regression stopped on every run, because they looked for a setting no run records; the normal plot takes the van der Waerden scores, the default of its chart options, and the method comparison takes the regressions as the dialog ticks them.

##[v5.1.0] 2026-10-11

Version 5.1.0 replaces the Windows rich-text report editor and compiled CHM help with HTML5 reports and help displayed through WebView2. Reports reuse the editor developed for the Mac version and retain the established statistical templates and result colours.

The release also follows the port of the engine to the Mac, whose checks of the shared code and replay of the help examples found faults on Windows too. The selection of data by group identifiers left out a row whose identifier cell was blank, so that the values after it were paired with the wrong groups without a warning, and the analysis of covariance by identifier took blank cells into its sums; such rows are now refused or left out, as the layout in separate columns has always left them out. The "Select model" follow-on of the linearized estimates regression and LOESS curve fitting with two or more predictors stopped with internal errors. Seven operations that no menu has reached since 2012, and the second menu layout that defined them, are removed.

Every result in a report can be continued in R: its right-click menu writes a short R script of the data, the settings and the analysis as the help gives it in R, into a script window that runs the script in the installed R and shows what R prints as a session shows it, or opens it in RStudio or in R's own window. Reports keep a record of each run, charts can be saved as SVG or PNG, and the results of one run make one item in the report.

### Changed
- Tools > Calculator opens an optional dockable pane with Pop out, Dock and Close, without a permanent tab. Expressions wrap; Enter calculates and Shift+Enter adds a line break. Expressions, results and saved calculations survive hiding and docking, and Calculator can stay open alongside Help.
- Reports are editable immediately, with Arial as the default report and chart font. Text, charts and whole results can be selected and deleted with ordinary editing commands and restored with undo. The ribbon is simpler and uses sharper icons.
- File > Save and Save As store editable HTML reports; Word and PDF exports are available from the File menu. Report templates retain consistent heading, table, font and colour styles. R charts are drawn as SVG, so that every chart in a report is a vector picture.
- Help opens offline in a resizable pane beside the worksheet or report. Pop out and Dock retain the same topic, navigation history, reading position and expanded R examples. F1 preserves the active worksheet/report and data selection; help temporarily floats during modal parameter dialogs and returns when they close.
- The installer supplies the WebView2 runtime when required and removes the retired CHM files and DevExpress components during upgrades.
- The panes in the body of a report are gone: the name and Help button above each result, and the width and Fit controls of each chart. Help is in the ribbon and the right-click menu, which also selects a result or all of them.
- The question whether to save a report's changes when it closes is asked in the program's message banner at the top of the main window, as a workbook or a script asks it, and in the same words; it came in a floating Windows message box of its own.
- The LOESS chart is drawn square, 6 by 6 inches; it was 6 by 4.
- The method comparison regression draws its test against reference plot square, with equal axes, so that the line of equality runs at 45 degrees; the difference, residual and bias plots stay 6 by 4.

### Added
- A right-click in a report shows a menu with Cut, Copy, Paste, Select result, Select all and Help for the result under the pointer.
- Continue in R: the right-click menu of a result offers a short R script of its data, its settings and the analysis as the help's R code gives it, to run, edit or take to R or RStudio; the data are read from the workbook by the pointers kept with the result, and found again by their content if columns have since been inserted or removed to their left; every analysis whose help shows the method in R, 180 in all, has such a script: the Distributions calculators, the sample size calculators, the meta-analyses, the survival analyses, the regressions, the tables typed on screen and the random number generators among them, and a follow-on operation such as a prediction or an exact P by simulation gives the script of the run it continues; and for the others "Open data and settings in R" gives the data and settings. The calculator keeps the values of its boxes with the result, so that its script reproduces the calculation. The script opens in a script window, runs at once in the installed R and shows what R prints below it, with the files it wrote, charts among them, listed as links to open; Run on the toolbar runs it again after edits, and Output folder opens the folder R writes to. Run while R is still running the script as it was stops that run and runs the script as edited; Clear output clears what R printed. What R prints appears as an R session shows it, each command after its prompt with its output under it. Open in R saves the script as an R file and opens it in RStudio when that is installed, else in R's own window, run in its console and open in its editor. A script that loads an R package installs it first when it is missing.
- A result keeps a record of its run in the report: the workbook, sheet, columns and rows of each input, with a hash of each column to tell whether the data have changed, the settings and the scalar results; the values themselves only when the run has few. The Mac version keeps the same record, so that a report moves between the two.
- A right-click on a chart in a report offers Save chart as SVG or as PNG: the SVG file is the chart itself, the PNG is drawn from it at twice its size on the page.
- Find on the toolbar of a workbook, a report and a script: in a workbook it opens Find and Replace; in a report or a script it opens a find bar under the toolbar, with Replace in a script, and shows the text found selected.

### Fixed
- Calculator undo/redo now includes typing, Recall and Insert and survives docking and hiding. Its own Edit menu works without a worksheet, and the main Edit menu targets the calculator when it has focus. Old standalone calculator shortcuts open this integrated pane.
- Report table borders and stylesheet-based formatting survive copying and HTML reopening. Copying into Windows Word and Excel retains the report's font and chart sizes at high display scaling.
- The offline setup passes only the supported installation switches to the .NET runtime installer, without repeating its executable name in the arguments.
- Groups by identifier: a row whose identifier cell is blank was left out of the identifiers, so that they were fewer than the rows selected, the data had to be cut to their number ("all columns selected must be the same length"), and the values after the blank were then paired with the wrong groups without a warning. Such a row now keeps its place, and a row that has a value but no identifier is refused by its row number. An identifier that is the label of a missing value, "* (missing)", is a missing identifier too, not a group.
- Groups by identifier: a group whose values are all missing (the box and whisker plot, the Mann-Whitney test, the spread plot and grouped linearity, which leave missing values out) gave the analysis a variable of no values, and it stopped with an error of the program; the selection is refused with a message that names the group.
- Frequencies, and the bar or column chart of frequencies: with the preference to select groups by identifier these two commands took the data as numbers, so that a column of text categories was refused as not numeric and the chart stopped with an error of the program; they no longer offer groups by identifier, and their columns are selected as they are.
- Grouped covariance with groups by identifier: a value whose identifier cell is blank, in the Y replicates or in the X column, was still left out without a warning; it is refused by its row number, as the other selections by identifier refuse it, and the identifiers are asked for again. After the warning of too few or too many groups the identifiers are asked for again as well, where the command used to end as if it had been cancelled.
- Analysis of covariance with groups by identifier: a blank cell in the x column or among the y replicates was taken into the sums as a number, so that the statistics were wrong without a warning. A row whose x is blank is now left out of its group, and a blank y replicate out of its x level, as the layout in separate columns leaves missing values out of each series; the layout by identifier can therefore take unequal numbers of replicates by leaving cells blank.
- Reports rendered as HTML: the text of a value was put into the HTML as it was, so that a P value below the display threshold, "P < 0.0001", and a title with an ampersand or an angle bracket gave HTML that was not well formed. The text is now encoded, as the rest of the report is.
- Simple linearized estimates regression: "Select model" from the follow-on box, to fit another model to the same data, stopped with an error of the program, because the follow-on took the fit of the first model rather than the data; each model is now fitted from the data.
- LOESS curve fitting with two or more predictors stopped before the fit with "Internal error: Cannot find parameter 'plotFitsAndCi'", because the confidence level was asked for on a condition that only the layout with one predictor sets.
- Example workbook: the heading GMTA of a column on the Nonparametric sheet, which the help calls GMAT, corrected; a workbook already copied to a Documents folder keeps its old heading.
- Copying results with charts into Word: the empty lines after each chart, which were reserved for Excel, are gone; Excel places the next result below the picture without them.
- The status line at the bottom of the report window, which shows "Unsaved changes" and the file saved, was cut off at a display scaling above 100%.
- A result added to a report scrolls into view, its top just below the toolbar; the window stayed where it was, usually at the top of the report.
- The chart of an analysis went into the report as a second item, with its own heading and Help button, and the window scrolled to it rather than to the start of the analysis; the outputs of one run of an analysis now make one item.
- Copying the whole report: Ctrl+A with the focus outside the results selected the whole page, toolbar and all, and that copy reached Word as raw markup, the charts as their axis text; Ctrl+A anywhere in the report now selects all results, and a selection that spills outside the results is clamped to them before a copy.

### Removed
- The DevExpress RichEdit report editor and RTF/EMF report generation. New reports use HTML and SVG. Existing RTF, MHTML and DOCX reports can be opened in Word or another compatible editor and saved as HTML for use in StatsDirect.
- Separate result/chart removal buttons, the replay-operation dropdown and the Edit report toggle.
- Compiled CHM help, replaced by the complete HTML5 help bundle with search and R equivalents.
- Seven operations that no menu reached and no help topic described, defined since StatsDirect 3 in 2012 for a second menu layout that the program never loads: the one way and two way analyses of variance grouped by a classifier (the analyses themselves take groups by identifier), sort by expression, the stacked bar plots, the explorer of continuous distributions, and the z score transform based on the empirical cumulative distribution.
- The second menu layout, menu-sd2.xml, which the program never loaded: the setting that names the menu file has always been menu.xml, and the seven operations that only this layout reached were retired in the change before.

##[v5.0.14] 2026-09-30

Version 5.0.14 follows checks of every function on the Randomization, Sample Size, Distributions, Clinical Epidemiology, Descriptive, Parametric Methods, Nonparametric and Analysis of Variance menus against figures calculated from the definitions, one routine at a time, with the routines commented as they were checked; this completes that pass over the Analysis menu. Among the corrections are the studentized range, whose refusal of a probability of 1 made the Newman-Keuls comparisons of 5.0.13 report no difference with some numbers of degrees of freedom; P values below 1e-16 that were given as 0; confidence levels of 0% or 100% that were taken as they are; counts that are not whole numbers; and sums of squares and confidence limits that lost figures with values that are very large or very small. The bootstraps of the Gini coefficient, the diversity indices and the method comparison regression take a seed, so that a run can be repeated, and the allocations and simulated P values that shuffle draw every arrangement with the same chance.

### Fixed
- Allocation by preference: with more places left than subjects, when some subjects could not be given any group that they preferred, the analysis stopped with "Index was outside the bounds of the array" (three subjects who all prefer a group of one place, with 50 places in another group, were enough). The subjects that are left are now given groups drawn in proportion to the places that the groups have left. Capacities that add up to more than 2,147,483,647 had been refused as fewer than the subjects; they are taken
- Random allocation into two independent groups, and randomising a series: the report had no seed if the seed was left blank. The program then takes a seed from the clock, and the report had "Randomized with seed:" with nothing after it, so that the allocation could not be made again; the seed that was used is now printed. Block randomization: the treatments after the 26th, which had the characters that come after Z as their names, are named AA, AB and so on
- Student's t and non-central t in the Distributions menu: a tail below 1e-16 on the side that was found as 1 less the other tail was shown as 0 (the lower tail of Student's t, and the two sided P with it; the upper tail of the non-central t), and the value for a small P of that side lost figures or was refused (Student's t for a lower tail P of 1e-12 with 1 degree of freedom: -318316927901.781 for -318309886183.791). Each tail is now worked out as itself.
- Spearman's rho in the Distributions menu: a Hotelling-Pabst T of 0 (a rho of 1) entered in its box became 1, so that with 4 pairs rho was shown as 0.9 and P as 0.1667 for 0.0417; an odd T was given the P of the even number two above it; T above the most that there can be, or a rho below -1, was given P = 1 and is now refused. With more than 1290 pairs for Spearman's rho, or more than 46341 observations for Kendall's tau, T or S and the P with them were wrong, because a product overflowed.
- Binomial distribution in the Distributions menu: a number of successes that is not a whole number, or is below 0, was given the probabilities 0, 1 and 0 and is now refused; the normal distribution gave a deviate that could not be read as a number the tails 0 and 1, and refuses it now.
- Studentized range: a probability of 1 was refused with some numbers of degrees of freedom (50, 800, 5000 and 25000 among them) when the range was large (13.25 or more with 50 degrees of freedom and 3 means), because the sum of the calculation passed 1 by its own rounding. The Distributions menu showed "error". The Newman-Keuls comparisons after analysis of variance gave such a range no P and took it as not significant, so that groups that were far apart were reported to have no significant difference (five groups of 11 with means 10 apart, and 50 residual degrees of freedom).
- Studentized range: the value for an upper tail P of a half or more with 20 samples or more was not found (the Distributions menu showed "error" for an upper tail P of 0.5 with 50 samples and 1000 degrees of freedom, for which the value is 4.45274).
- Studentized range with more than 20,000 degrees of freedom: the probability was off by up to 0.0001 (with 25,001 degrees of freedom, where the distribution for degrees of freedom without end was taken), and is now within 0.0000000001. With fewer degrees of freedom than twice the number of samples, a range so large that its probability is 1 had an upper tail just below 0 (the Distributions menu showed -1.423306E-012).
- Sample size for independent case-control and cohort studies: the number of controls was rounded down when the number of controls per case is not a whole number, so that there were fewer controls than the ratio asks for (306 for 1.3 times 236 cases, which is 306.8). It is rounded up, as it is for the t tests and the survival times.
- Sample size for t tests with a large difference: where only a few subjects are needed the report could give 2,147,483,647 and the warning that the sample size is greater than can be displayed (a difference of 3 standard deviations with a power of 50% at the 0.1% level, for which 6 pairs are needed).
- Sample size: a power or an alpha of 0% or 100%, which has no sample size, was given one by the independent and the matched studies (a power of 100% had the sample size of a power of 50%), and was replaced by 80% or 5% without notice for the correlation and the t tests; it is now refused. Also refused, with a message that says why: a probability outside 0 to 1, an odds ratio or relative risk of 0 or below, and a relative risk that gives a probability above 1, which were taken as the nearest probability (independent studies); a number of controls per case that is not whole (matched case-control study); a number of controls per subject of 0, which was taken as 1 (survival times, unpaired t test); a standard deviation of 0 or below (t tests).
- Sample size for correlation above 2,147,483,647 pairs: the number was the first estimate and not the smallest number that has the power (78,488,797,342 for 78,488,605,092 with a correlation of 0.00001 against 0).
- Risk analysis of a prospective study: a table in which no subject who was not exposed has the outcome was refused. The relative risk is then infinite and has a lower confidence limit; the report is now given, with the limits of the ratio and of the difference of the risks (3 of 4 exposed and 0 of 4 not exposed: infinity, 1.2162 to infinity; 0.75, 0.0361 to 0.9586).
- Diagnostic test: the change that is given after each predictive value was the difference of two percentages rounded to whole numbers, which can be 1 away from the change itself (17% for 17.58% in the example of the help). It is now the difference of the percentages themselves, to two decimal places.
- Likelihood ratios: a result that no subject without the feature has, and subjects with the feature have, was given no ratio, beside its confidence limits. Its likelihood ratio is infinite, as the diagnostic test gives it.
- Clinical epidemiology: counts that are not whole numbers were rounded for the exact odds ratio and its limits and taken as they are for the other figures of the same report; they are now rounded before anything is worked out. A count below 0, counts of thousands of millions, a diagnostic test table without subjects and a number needed to treat without treated subjects or controls gave messages of the program that say nothing to a user ("Index was outside the bounds of the array", "Invalid data"); each is refused with a message that says what is wrong. The 2 by 2 chi-square test of a cohort study, which shares the method of the risk ratio, keeps the frequencies as entered, as the chi-square and the other figures of its report do.
- Normal distribution (z) tests: a P value below 1e-16 was given as 0, because the tail was worked out as 1 less the other tail. It is now worked out as itself (1.3e-73 for a deviate of 18.1).
- Single sample z test: the reference range for lognormal data was wrong when the values are far from 1 and near one another (values of about 100,000,000 that differ by 2 had 99999950.76 to 100000048.93 for 99999994.87 to 100000004.82), or was not given. Values of 0 or below were left out of the geometric mean without notice; the geometric mean and its range are now given only if every value is above 0.
- Parametric methods: a confidence level of 0% or 100% was taken as it is by the t tests and the z tests, which gave an interval without width or without end and a power "for 100% significance"; they now take 95% and print it, as the other reports of the program do. t tests from summary statistics refuse a standard deviation below 0, with which the single sample test gave the confidence limits in the wrong order. The paired t test takes two columns of different length (it gave "Index was outside the bounds of the array"). The reference range refuses a reference interval of 0%.
- Poisson confidence interval: the names of the limits in the report. The limits are exact, and were called approximate. The one sided limits of a confidence level of 95% were given as "one sided 90% CI = a to b": each of them is a one sided 95% limit, and together they are the ends of the two sided 90% interval. The report now has "Exact one sided 95% confidence limits: lower a, upper b". The figures are as they were.
- Univariate summary: the skewness and the kurtosis of values far from 0 and near one another lost figures, because the differences from the mean had the rounding of the mean in them (30 values of about 100,000,000 that differ by 2 had the skewness -0.15573981 for -0.15573977); the mean is now corrected by the mean of the differences from it. Values of 1e150 had no variance, standard deviation or confidence limits, and values of 1e-150 no skewness or kurtosis; they are given now.
- Univariate summary of one value: the value was given as the mean, the sum, the maximum and the minimum, and the median, the quartiles, the centiles and the geometric mean had asterisks. One value is its own median, quartiles and centiles, and its own geometric mean if it is above 0. The time series summary shows the same for a time with one observation and for a group of one subject.
- Univariate summary: the names of the confidence limits and of the centiles. With a confidence level of 0% or 100% the limits of 95% were given under the names "Upper 0% CL of mean" or "Upper 100% CL of mean"; the names have the level that is used. A user defined centile of 7% was named "Centile 7.000000000000001" and one of 29% "Centile 28.999999999999996"; the name has the percentage as it was entered. A centile of 0% or 100% had no name and no figure: they are the minimum and the maximum.
- Time series summary: an area under the curve of 0 or below stopped the analysis with a message of the program ("Value was either too large or too small for a Decimal"), because the normal plot of the logarithms of the areas cannot be made of it. A subject with one observation has an area of 0, and observations below 0 have areas below 0. One subject alone, or areas that are all the same, stopped it with "Cannot draw an axis for a range of zero". The report is now given; a plot that cannot be drawn is left out, and the report says why. A row without an observation was counted as an observation, and a subject of whom every observation is missing was given an area of 0, which was part of the mean of the group; such rows are now left out. The same observation twice is taken once. A confidence level of 0% or 100% is taken as 95%. An interquartile range of no values was given as 0, and the normal limits of a group of one subject as infinite; they have asterisks. The P value of the comparison of two groups was 0 below 1e-16 when the first group has the smaller areas. The chart of the means was not drawn if a time has one observation; its mean is now drawn without a bar.
- Time series summary: two groups whose areas under the curve are all the same (three subjects in each, every area 2.5) were compared although the difference of the means, 0, has a standard error of 0 and no t; the bootstrap then gave P = 1 / (draws + 1), 0.00001 with 100,000 draws, because a draw without a t was counted as one that did not reach t. The comparison is now made only with two subjects or more in each group and a standard error above 0, and the report says why it is not made; a draw without a t is left out of the bootstrap. A group of which every observation is missing was compared as if it were there (a difference of the means of 1.7976931348623157e308); it is left out, and the report says so. The bootstrap limits of the mean area of one subject, or of areas that are all the same, have asterisks.
- Studentized range: the value for a small lower tail probability was wrong (0.9317641 for a lower tail of 1e-12 with 30 means and 60 degrees of freedom, where it is 0.8669439, whose lower tail was given as 1e-12 while it is 6.6e-12), because the search stopped and the value was accepted when the probability was within 1e-13 and 1e-7 of the one asked for, which for such a tail is no test, and the series is not accurate to such a tail. A lower tail below 0.01 is now found by the integration, which runs further into the tail of the residual standard deviation and stops on the difference of probabilities in proportion to the tail; a value is given only if its probability is within a part in a million of the one asked for. The probability of a value in such a tail is found by the integration too (the series gave 0 for the lower tail of 0.8669439).
- Nonparametric methods: a confidence level of 0% or 100%, which the form allows, was taken in eight ways (the Mann-Whitney test gave no report for 0% and an interval of no width for 100%; the Wilcoxon and Spearman tests stopped with "Gamma must be greater than zero"; the Gini coefficient and the diversity indices stopped without a word; the quantile interval gave the quantile as both limits for 0% and asterisks for 100%). Every report of the menu now takes 95% and prints it, as the other reports of the program do. The Kruskal-Wallis comparisons took a confidence of 0.05 as the 5% point of the studentized range, at which every pair was significant, while the Conover-Iman comparisons of the same report took it as a 5% test; the range is now at the 95% point for either.
- Nonparametric methods: a P value that is a small tail of the normal distribution (the one sided P of Cuzick's test and of the squared ranks test of two groups, the upper tail of the Mann-Whitney test with the normal approximation and of Kendall's score, and the two sided P of the nonparametric regression) was found as 1 less the other tail, which is 0 below 1e-16 and loses figures before that: Cuzick's test with a deviate of 8.6 gave P = 0, and with a deviate of 6.7 gave 2.3060442e-11 for 2.3060403e-11. Each tail is now worked out as itself.
- Friedman and Cochran Q tests: "Numbers are small: use simulated exact probability instead." was shown whenever P was 0.05 or less, whatever the numbers, and never otherwise. It is shown when the numbers are small, as the help says: with fewer than 25 blocks, or, with values of 0 and 1 only, fewer than 25 blocks that have a 1. Observations that are the same within every block have no statistic; the test gave asterisks, the simulated exact P gave 0, and the comparisons a t of 0 over 0. They are refused with a message, as are fewer than two blocks, for which the test gave T1 = 0 and T2 = 0.
- Mann-Whitney and Wilcoxon signed ranks tests: the confidence limits of the difference and the median difference had 5 decimal places at most (values of about 1 with more decimals: -0.54449 for -0.5444866, and 0.00962 for 0.0096234), because the differences were worked out in whole numbers of a hundred thousandth (of a ten thousandth for values above 21,000, and so on). They are worked out to 15 figures. In the Mann-Whitney test a second sample of one value was given the median of the first sample, and a first sample of one value the median 0; a sample of one value is its own median.
- Diversity indices of classes with equal counts: the large sample standard errors of Simpson's and Shannon's indices, and the limits from them, were asterisks (counts of 10, 10, 10 and 10), because the variance, which is 0 with equal counts, came out a little below 0 by rounding. It is taken as 0: the standard error is 0 and the limits are the index.
- Kendall's rank correlation: the P values called exact were from a series above 50 observations, which is within 0.0000005 of the exact probabilities at 51 observations and within 0.00000003 at 100 (with 60 observations 0.1593166 for 0.1593163). The orders are now counted up to 1000 observations; the series is used above that. The interval of the slope in nonparametric regression, which is from the same distribution, has the same change.
- Analysis of variance: a confidence level of 0% or 100%, which the form allows, gave the Bonferroni comparisons an interval without end or without width ("0% CI"), the Tukey comparisons a critical range of 0 for 0%, with which every pair was significant and the limits were the difference itself, and the crossover trial stopped with "GAMMA must be greater than zero" for 0% and gave an interval without end for 100%. Each report now takes 95% and prints it, as the other reports of the program do.
- Analysis of variance: sums of squares that lost figures when the values are large beside their spread. The residual sum of squares of the replicated two way analysis and of the nested analysis was the total less the other sums of squares, and the crossover trial had its variances as sums of squares less the squares of the sums: values of about a million that differ by a few units had P values off by a part in a hundred million, and the treatment-period test of the crossover trial a t off by a part in a million. Each is now the sum of the squared deviations about the mean it belongs to, and the means of the nested analysis are corrected by the mean of the deviations from them, as the univariate summary corrects its mean.
- Analysis of variance: what is refused, with a message that says why. The one way ANOVA gave asterisks for a group without observations, for one group alone, for groups of one observation each (no residual degrees of freedom) and for observations that are all the same; the two way and the replicated two way ANOVA stopped with "Invalid calculation" for fewer than two rows or columns and for observations that are all the same, and the two way gave an infinite variance ratio when the residual sum of squares is 0; the nested ANOVA gave its message about subgroups for observations that are all the same and for a residual of 0; the equality of variance tests gave asterisks for one group and for a group whose observations are all the same.
- 2 by 2 chi-square test of a cohort study with frequencies that are not whole numbers: the confidence limits of the risk difference were of the frequencies rounded to whole numbers, while the difference itself, the risk ratio and the chi-square were of the frequencies as entered; the limits are now of the frequencies as entered too.
- Chi-square goodness of fit, simulated exact P: the tables drawn are of whole numbers, and an observed count that is not one was rounded for them, while the chi-square that the draws were compared with was that of the counts as entered (which the test itself takes as they are, as the other chi-square tests do), so that the P value of such counts was of neither table: for 18.4, 5.6, 4.2 and 1.8 against 0.4, 0.3, 0.2 and 0.1 it was 0.126, where the counts as rounded, 18, 6, 4 and 2, have 0.168. The draws are compared with the chi-square of the counts as rounded, and the result says when counts were rounded, as the 2 by k test's does.
- Mann-Whitney and Wilcoxon signed ranks tests: the confidence limits and the median of very small values (below about 1e-290, such as 1e-300) were 0, because the multiplier that turns the values into whole numbers for the exact method could not go above 1e290. Each value is now divided by the largest among them before it is made a whole number, so that the limits are right at any scale a number can have.
- Chi-square goodness of fit, simulated exact P: observed counts that all round to 0 (0.1, 0.2 and 0.3, say) gave a P value of 0, as there was nothing to draw and no chi-square to compare with. They are refused, with a message that says so.
- Two way analyses of variance (randomized blocks and replicated) with values that are large beside their spread: the means were formed from the values as they are, so that with values of about 1e12 differing by units the sums of squares lost figures (a treatment F of 0.171206 where the data have 0.171218). The means and sums of squares are now of the values less the first value, which keeps their figures.

### Changed
- Intervention-control pairs with balanced allocation, and allocation by preference: every arrangement is equally likely. The order had been made by three passes in which each place is exchanged with a place drawn from all the places, which leaves the arrangements with chances that differ a little (the six arrangements of 4 balanced pairs had chances of 0.16663 to 0.16670, where each is to have 0.16667; the orders of 8 candidates differed by up to 0.5%). The shuffle of the other functions of the Randomization menu is now used, which has no such difference. An allocation that was made with a seed in an earlier version is not given again by that seed
- Simulated exact P values of the Kruskal-Wallis and Friedman tests: every order of the observations is equally likely. The shuffle had exchanged each place in turn with a place drawn from all the places, which leaves the orders with chances that differ (the six orders of 3 things had chances of 4/27 to 5/27, where each is to have 1/6). The shuffle of the Randomization menu is now used. A simulated P that was made with a seed in an earlier version is not given again by that seed

### Added
- Gini coefficient and diversity indices: a seed for the random numbers of the bootstrap. The box is filled with a seed from the clock, which can be changed, and the report gives the seed that was used, so that the same re-samples can be drawn again; the bootstrap figures used to differ from run to run, with no way to repeat a run.
- Method comparison regression: a seed for the bootstrap confidence intervals (Deming bootstrap, Passing-Bablok bootstrap and the nested bootstraps), which are of random re-samples drawn in R and differed from run to run; the seed is asked for, as it is for the Gini and diversity bootstraps, each regression starts from it, and the report shows it.

##[v5.0.13] 2026-09-29

Version 5.0.13 follows a check of every function on the Rates menu against figures calculated from the definitions, one routine at a time, with the routines commented as they were checked. Among the corrections are the exact confidence limits of rate ratios and odds ratios with hundreds of thousands of events, an SMR analysis that stopped when very few deaths were expected, and rate ratios that were not given for strata without events in the population that is not exposed. The confidence interval of the difference of two crude rates is now as R and SAS give it, and direct standardization takes strata with more events than person-time.

### Fixed
- Exact confidence limits of a rate ratio and of an odds ratio: the last figures with hundreds of thousands of events (compare two crude rates, exact tests on counts, Mantel-Haenszel test, meta-analysis). With so many events the exact method works on the scale of logarithms, where it added up a term at a time and lost a little at each of hundreds of thousands of steps: a limit was out in its sixth or seventh figure. For 400,000 events against 380,000 in the same person-time the lower 99% limit of the rate ratio was 1.0465057, and is 1.0465048, as the limit from the F distribution in the same report was. The sums are now made of the terms over the greatest of them
- Indirect standardization and SMR: a ratio of tens of millions (very few deaths expected, as when the multiplier of the reference rates is not the one that the rates have) had stopped the analysis with "Value was either too large or too small for an Int32"; the report is now given. An SMR times 100 that is below 1 is given as the whole number that the report says it is, where it had an exponent. Reference rates or person-times below zero in a worksheet had been taken as they were; they are refused. When no deaths are expected, or no stratum has both a rate and a person-time, the message says so, where it had been "Invalid data"
- Direct standardization: numbers of events or reference group sizes below zero in a worksheet had been taken as they were, and gave rates and weights below zero; they are refused. When no stratum has events, a person-time and a reference group size, or the reference group sizes add up to nothing, the message says so, where it had been "Invalid data". The analysis from a worksheet and the one from the screen form, which had been written out twice and had come to differ in what they refuse, are now one calculation
- Standardize and compare two rates: a stratum in which the population that is not exposed has no events had been given no rate ratio and no confidence limits, and so had the row of all strata together; the ratio is infinite and has a lower limit, which is now given, as the comparison of two crude rates gives it. When the exposed population has no events at all the standardized rate ratio is 0 and the limits, which had been "not a number", are not given. A person-time of zero, reference group sizes that add up to nothing, numbers below zero, and with the binomial model a number of events above the person-time had given a report with figures that were infinite or not a number; each is refused with a message that says what is wrong
- Compare two crude rates: a number of cases below zero had been taken as it was, and the report had a rate ratio below zero with limits that were "not a number"; it is refused. A person-time of zero, or no cases in either group, is refused with a message that says what is wrong, where it had been "Invalid data"

### Changed
- Compare two crude rates: the confidence interval of the rate difference is as R and SAS give it, from the standard error of the difference, the square root of a / PT1^2 + b / PT2^2. It had been a test-based interval, from the standard error that the difference has if the two rates are equal, the square root of m / (PT1 PT2); with two rates that are equal it was not given, or was given as 0 to 0, and with few cases it could be far from the interval that R and SAS give (for 4 cases in 4.729 years against 1 in 14.426 it was 0.246 to 1.307, and is -0.063 to 1.616). For 30 cases in 54308.7 person-years against 60 in 51477.5 the 95% interval was -0.000965 to -0.000261, and is -0.000968 to -0.000258. The chi-square test is as it was
- Direct standardization: a stratum with more events than person-time is taken, as R and SAS take it. Such a stratum has a rate above 1 for a unit of person-time, as events that a person can have more than once may have; the analysis had been refused ("The number of events must not exceed the person-time"). The figures of the Poisson model are given. Those of the binomial model, which has no place for a rate above 1, are not, and the report says why: that model needs the person-time as a number of persons, not scaled

##[v5.0.12] 2026-09-28

Version 5.0.12 follows a check of every function on the Survival Analysis, Meta-analysis, Crosstabs, Frequencies, Exact Tests on Counts, Chi-square Tests and Proportions menus against figures calculated from the definitions, one routine at a time, with the routines commented as they were checked. Among the corrections are exact and simulated P values that were wrong for some large or sparse tables (the Fisher-Freeman-Halton exact test, and the simulated exact P values of the chi-square tests), exact tests and limits that were approximate or not given for large samples (single and paired proportions, Fisher's exact test, odds ratios and rate ratios), and the confidence limits of the difference of two proportions. The median survival time of Kaplan-Meier and its confidence interval are now as R and SAS give them.

### Fixed
- Meta-analysis, effect size: the non-central t confidence limits could collapse to the same incorrect value for large studies or effects because the probability calculation underflowed. The non-central t routine now integrates the defining normal/chi-square mixture at large parameters, and the interval search checks the probability at each returned limit. With 5,001 subjects per group, means 1 and 0 and both standard deviations 1, the 95% interval for g = 1 is [0.958404, 1.041551]; it had been [0.820286, 0.820286]. The shared probability calculation also serves the calculator and power calculations with whole degrees of freedom.
- Meta-analysis, effect size: Hedges' bias correction uses a stable gamma ratio, preserving accuracy at very large sample sizes. Subtracting two large log-gamma values could make the correction exceed 1; at one billion degrees of freedom it was 1.0000010966 instead of 0.99999999925.
- Non-central t: broader checks also found errors of about 0.00000003 in the old odd-degree recurrence and loss of relative precision in very small tails. Odd degrees and small tails now use the mixture integral, with integration limits and tolerances adapted to the probability. Quantiles and the calculator's upper-tail and log-probability functions preserve the smaller tail directly for whole degrees of freedom.
- Kaplan-Meier: a record with a blank cell is left out, and the report says how many were. A blank time or a blank group had stopped the analysis ("Failed to compare two elements in the array", "Value was either too large or too small for an Int32"), and a record with a blank death/event code had been counted as censored. With a blank in the first cell of the group column each group had been given the label of another; the groups keep their own labels, in the report and in the keys of the plots
- Kaplan-Meier: when the survival proportion is exactly a half at a time, as it is without censoring when half of an even number of subjects have died, rounding could leave the proportion a little above a half, and the median survival time was then given as the next time of death. A proportion that differs from a half by rounding only is now taken as a half (for the median of such a curve see Changed, below)
- Log-rank and Wilcoxon: a record with a blank death/event code had been counted as censored. It is left out, as a record with a blank time, group or stratum is, and the report says how many records were left out
- Abridged life table: a blank population had been taken as a number, which gave its interval a death rate of zero and a table that was wrong without any sign of it; a blank length, a population of zero, an open interval without deaths, or columns of the wrong lengths had stopped the analysis ("Value was either too large or too small for an Int32", "Index was outside the bounds of the array"). Each is refused with a message that says what is wrong. Follow-up life table: numbers of deaths or withdrawals below zero are refused, and an interval that nobody is left to enter leaves the survivors as they were, where it had given survivors that were not a number
- Meta-analysis, relative risk: the pooled relative risk of Mantel and Haenszel, its confidence interval, its test and the fixed effects weights were a little out when a study had an empty cell. The cells of such a study are given a continuity correction, but its total had been left as it was before the correction. For two studies, 4 of 30 against 0 of 11 and 1 of 8 against 1 of 8, with 0.5 as the correction, the pooled relative risk had been given as 2.069444; it is 2.040541, as R's meta package gives it
- Meta-analysis (odds ratio, Peto odds ratio, relative risk): a study in which one of the two groups has no subjects is left out of the pooling and marked as excluded, as R's meta package leaves it out. It had been taken in with a continuity correction, as if it had subjects in both groups, and had moved the pooled figures
- Meta-analysis, risk difference: a study in which one of the two groups has no subjects had made Cochran Q, I-squared and the random effects figures "not a number". It is left out of the pooling and marked as excluded. The bias indicators (Begg-Mazumdar and Egger) had taken the standard error of each study from its confidence limits, which with the exact method are the limits of Miettinen and are not the estimate plus and minus a multiple of a standard error; they now take the standard error that the weights are made from, as they do for the odds ratio and the relative risk, and no longer change with the method of the confidence limits
- Meta-analysis, Peto odds ratio: a study of a single subject had made the whole analysis be refused ("Invalid data"). The study is left out and marked as excluded. When none of the studies can be pooled (none has an event, for example) the odds ratio, the Peto odds ratio and the relative risk say so; the first and the last had given a report of "undefined", "not a number" and infinity, and the Peto odds ratio had said only "Invalid data"
- Mantel-Haenszel chi-square (odds ratio meta-analysis, Mantel-Haenszel test, crosstabs with strata): the continuity correction of a half had been taken from the difference between the observed and expected totals whatever its size, so that a difference below a half gave a chi-square that was the greater the smaller the difference (0.2597 for a difference of 0.017, where the chi-square without the correction is 0.0003). The correction is now made only if the difference is a half or more, as in R. The chi-square is also worked out from the counts as they are, as in R: it had been worked out after the continuity correction of the cells of a table with an empty cell, which the test does not need
- Meta-analysis, odds ratio: when the pooled odds ratio of Mantel and Haenszel is infinite (no events in the second group of any study, with the continuity correction delayed), the lower confidence limit of Sato was not given: the report had an asterisk in its place. For six studies with 5 of 18, 2 of 14, 6 of 17, 3 of 12, 10 of 66 and 3 of 16 events in the first group and none in the second, the limit is 14.10782
- Meta-analysis, incidence rates: the bias indicators (Begg-Mazumdar and Egger) had taken the standard error of each study from its confidence limits, which for the rate ratio are exact limits and are not the logarithm of the ratio plus and minus a multiple of a standard error. They now take the standard error that the weights of the pooling are made from, and agree with R's meta package
- Meta-analysis, effect size: the exact lower confidence limit of g was missing for some studies, for which the search for it had not ended in the steps that it was allowed; it is now found by a search between two values that enclose it. The factor J that makes g unbiased is from its exact formula at every number of degrees of freedom; from 200 degrees of freedom it had been from an approximation, which differs from it in the seventh decimal place
- Meta-analysis, risk difference and incidence rate ratio: the bias assessment plot had taken the standard error of each study from its confidence limits, which with the exact methods are not the estimate plus and minus a multiple of a standard error. The plot now has the standard error that the bias indicators beside it and the weights of the pooling are made from, as the plots of the odds ratio and of the relative risk have
- Fisher-Freeman-Halton exact test: a table with many rows and columns took two to three times longer than it need, because every look-up in the table of sub-tables that the method keeps went through the entries one after another. The look-up now starts at the place that the sub-table has in the table. The P value is the same
- Crosstabs and the r by c chi-square test: trend scores that are specified were not used. With "Specify trend scores" the scores that were typed in were lost on their way to the analysis, which was made with the scores 1, 2, 3 and so on, and showed those in its report. The scores that are typed are now the scores of the analysis. The two lists of the dialog are headed "Row scores" and "Column scores": the first, which has a score for each row of the table, had been headed "Column Scores", and the second "Row Scores"
- Crosstabs and the r by c chi-square test: a table with an empty row or column, as a table that Crosstabs has made symmetrical by adding empty rows or columns. The warnings of small expected counts had counted the cells of the empty rows and columns, and given them out of all the cells ("3 out of 9 cells" under "TOTAL number of cells = 6"); Cramer's V had been too small, because its divisor counted the empty rows and columns; the Fisher-Freeman-Halton exact test was for some such tables "not possible"; and the simulation of the exact P values was refused. All are now of the rows and columns that have counts, as the chi-square and its degrees of freedom have always been
- Crosstabs: the questions about a large table and about making the table symmetrical were each asked twice; they are asked once. The first of them had a stray dollar sign before the number of columns. With more than one column variable, the empty rows that were added to make the table of one variable symmetrical had stayed in the tables of the variables after it; each table now starts from the categories of the row variable
- Simulated exact P values (r by c chi-square test, Crosstabs, chi-square test for trend, kappa): a large table, in which the product of a row total and a column total is above 2,147,483,647 (two totals of 46,341 or more), made the analysis fail with an error. Such tables are now simulated. The simulated P values of smaller tables are the same, number for number, for the same seed
- Fisher-Freeman-Halton exact test: the P value could be too small. A bound that the method uses to leave out parts of its search was too small for about 3 in 100 of the sets of row and column totals that it meets on its way, so that tables that are no more probable than the table observed could be left out. Of 6,000 small tables that were tried, each against the sum over every table with the same totals, one had a wrong P value: for the 5 by 4 table 1 0 1 0 / 0 0 2 0 / 0 0 1 1 / 3 3 0 6 / 0 1 0 0 it was given as 0.020285, and is 0.020475. The bound is now the right one for every set of totals that was tried
- Fisher-Freeman-Halton exact test: tables for which the test was "not possible" though it is. Some sparse tables of five or more rows and columns made a part of the search go on with a count below nothing, and fail: of 9,000 small tables that were tried, 5 (one of them the 5 by 6 table 0 0 1 0 0 1 / 0 1 0 1 0 0 / 0 1 2 2 0 1 / 0 1 0 0 0 0 / 1 0 1 0 1 2, whose P value is 0.833138). The test is now made for them
- Fisher-Freeman-Halton exact test: a wrong P value for some tables with large totals. A part of the method keeps the column totals that are left of a table under a key, which was worked out as a whole number of 32 bits; with totals in the hundreds and four or more rows and columns the key does not fit, and the totals that were read back from it were not those that had been put in. For the 4 by 6 table 1 2 0 1 0 0 / 0 0 1 0 0 1 / 1 1 1 0 1 0 / 294 264 274 201 268 186 the P value was given as 0.920227, and is 0.865318; for other such tables the test failed and was reported as "not possible". The key is now a whole number of 64 bits
- Fisher-Freeman-Halton exact test: tables that were refused at once ("not possible, use Monte Carlo") though the test can be made. The check that the keys of the method can be held in a whole number of 32 bits asked for far more room than the keys need: a table whose shorter side has 5 rows or columns was refused with more than about 50 subjects, and one with 4 with more than about 150. The test is now made for a table whose keys can be held. It may take minutes for a large table; where the work space of the method is not enough the hybrid approximation is given, as before, or the test is reported as not possible
- Frequencies, Crosstabs, kappa, Tabulate and the bar chart of frequencies: the order of categories whose labels are some of them numbers and some not. Two labels that were both numbers were compared as numbers, and any other two as text, which does not put such labels in an order: with 10, 2 and 1st, each is before one of the others. The categories could then be out of order, numbers among them (of 40,000 such columns that were tried, in 4,183). A label that is a number is now before one that is not; numbers are in order of size, and the other labels in the order of their characters, as they were. Columns whose labels are all numbers, or none of them, are as they were
- Frequencies of a column of numbers that a script hands over (the menu hands its columns over as categories): if the column began with a missing value, the first value that is not missing was counted twice; the missing values were counted in the total of which the percentages are, so that the percentages did not add up to 100, and had no row in the table; a column with no value that is not missing had a row for the value 0, and a column with no values made the analysis fail
- Exact odds ratio: a one sided P value of a small lower tail had few figures or none. The probability of the lower tail was worked out as 1 less the probability of the rest: a tail of 1.6e-12 was right to 4 figures, and one below 1e-16 was given as 0. The mid-P value had the same loss. The lower tail is now added up as the upper tail is. This serves the odds ratio confidence interval of the exact tests, the chi-square test of a 2 by 2 table, the risk analyses and the exact pooled odds ratio
- Exact odds ratio of a 2 by 2 table: counts that are not whole numbers. The method took the first count rounded and the totals of the rows and columns as they were, and so worked on the table of neither: for 2.5, 3.5, 4.5 and 5.5 the estimate was 0.5222, where that of the counts rounded (2, 4, 4 and 6) is 0.7635. The counts are now rounded, as they are for Fisher's exact test; the report of the odds ratio confidence interval shows the table that was analysed. This serves the odds ratio confidence interval of the exact tests, the chi-square test of a 2 by 2 table, the risk analyses, the diagnostic test and the limits of each study of a meta-analysis
- Exact odds ratio of a 2 by 2 table with an empty row or an empty column: such a table is the only one that its totals allow, and says nothing of the odds ratio. For an empty column the upper limit was missing, where for an empty row it was infinity; the mid-P limits and the P values were missing for both. Both now have the limits 0 to infinity and the P values of a table that is the only one possible (Fisher 1; mid-P a half one sided, 1 two sided)
- Expanded Fisher-Irwin test: a small probability was printed with few figures or none. The probabilities of the table were printed with 14 decimal places, or as a power of ten below 1.1e-16, so that 2.7e-15 was printed as 0.00000000000000 where a smaller one had its figures. A probability below 0.0000001 is now printed as a power of ten
- Fisher's exact test of a large table: the time that it takes, and its figures. For a table too large for its distribution to be tabulated from 0 each probability was worked out from the logarithm of the gamma function, for every value that the first count can have: the time taken was as the size of the table (53 seconds for a table of 180 million and 7 minutes for one of 1,800 million), with nothing on the screen to say that the program was at work, and the P values were right to 6 or 7 figures only. The probabilities are now worked out from the most probable value of the first count, as far as they add to the sums: a table takes less than a second whatever its size, and the P values are right to 10 figures or more. This is the test of the Exact Tests on Counts menu and of the 2 by 2 chi-square test
- 2 by 2 chi-square test: reports that were not given, or had asterisks and nothing to say why. A cohort study in which none of those without the characteristic has the outcome has no risk ratio, and for that the whole report was refused ("Relative risk can not be calculated for these data"): the chi-square test and Fisher's exact test are now given, and the report says that the risk ratio is not. A case-control study whose table is too large for the exact method of the odds ratio had asterisks for the exact limits and P values: the report now says why, and gives Fisher's exact test. A table with an empty row or column is refused with words that say why
- 2 by k chi-square test: scores that are all the same have no trend to test. The report had asterisks for the chi-square for trend, and the simulated exact P value, which is the share of the tables drawn whose chi-square is no less than that of the table observed, was given as "P < 0.0001" with a confidence interval: no table was counted, because the chi-square of the table observed had no value. The report now says that there is no trend to test, and nothing is simulated
- 2 by k chi-square test: the total chi-square of a table of very many subjects. It was worked out as a difference of two large numbers, which loses figures when the subjects are many and the chi-square is small: with 3,500 million subjects 0.424288579 was given for 0.424289414. It is now the sum over the cells of the squared difference of the observed and the expected count over the expected count. Tables of up to some millions have the figures that they had
- 2 by k chi-square test: the simulated exact P value of counts that are not whole numbers, and what the report says when there is no test. The simulation rounds such counts, and had compared the tables that it drew with the chi-square of the counts as they were given: for 2.5, 3.5 and 7.25 successes and 6.5, 4.5 and 1.75 failures 0.013 was given, where the table of the counts as rounded has 0.054. The chi-square of the table observed is now that of the counts as rounded, and the report says that they were rounded. A table without successes, or without failures, has no chi-square: the report now says so. A table of more than 5,000,000 observations cannot be simulated: the refusal now says that (it said that all row and column totals must be greater than zero), in the r by c test too
- Mantel-Haenszel test of tables that are typed: a table with an empty cell, and the table of the report. The tables are typed with the characteristic in their columns and the outcome in their rows, and were taken the other way about. The odds ratio of a table is the same either way, but a table with an empty cell had the continuity correction of the treatment arm from the wrong totals, and the pooled odds ratio differed from that of the same tables in a worksheet: for the tables 5, 0, 20, 7 and 12, 7, 5, 14 it was 5.517664 (95% CI 1.440034 to 21.141594), and is now 5.355275 (1.416161 to 20.251199). The table of the report, under "exposed +ve, control +ve, exposed -ve, control -ve", had the second and third counts in each other's place. Tables of which none can be pooled are refused with words that say why; they gave a report of asterisks
- Exact pooled odds ratio of tables whose counts are not whole numbers (Mantel-Haenszel test and odds ratio meta-analysis): the exact method is of counts, and took the first count of each table rounded with the totals as they were. The counts are rounded for it, a half to the even number, as they are for the exact odds ratio of one table
- Simulated exact P values (r by c chi-square test, Crosstabs, kappa): tables that were drawn without the totals of the table observed. A table is drawn a row at a time; when the columns that were still to be given a count had nothing left, the whole row was made nothing, the counts already drawn for it with the rest, so that the row and those columns lost observations. With the totals 5, 5, 5 of the rows and 13, 1, 1 of the columns, 1 table in 10 that was drawn was 3 1 1 / 0 0 0 / 5 0 0, in the place of 3 1 1 / 5 0 0 / 5 0 0. This was in tables of three or more columns of which a column has few observations, and the simulated P values of such tables were wrong for it; a table of two columns was not touched
- Simulated exact P values (2 by k test for trend, r by c chi-square test, Crosstabs): tables that have the statistic of the table observed were not all counted, and the P value was too small. A simulated P value is the share of the tables drawn whose statistic is no less than that of the table observed. Two tables that have the same statistic have it from sums that are rounded differently, and the two numbers could differ by more than the 2.2e-14 that was allowed. With the scores 1 to k and the same total in every row, the simulated P value of the 2 by k test for trend was about a sixth too small for some tables (17 in 100 of tables with up to 300 in a row): for the successes 72, 35 and 51 of 116 in each of three rows it was 0.005725, where the probability of the tables that are to be counted is 0.006818. With scores that are not whole numbers it could be far out: for the successes 4, 1 and 2 of 4 in each of three rows, with the scores -3, -2.7 and -2.4, it was 0.1108 for 0.3030; and in the r by c analysis the tests for trend and for the equality of the mean scores were wrong in the same way with such scores (0.4170 for 0.6667, for one table). What is compared is now the part of each statistic that differs from table to table, with a tolerance in proportion to the sums of which it is made. In the r by c analysis a test that there is not, because the scores are all the same, had a simulated P value of 0, and now has none
- Single proportion: the mid-P value of a small tail, and a null proportion of 0 or 1. The mid-P value was worked out from the upper tail as 1 less the lower tail, and lost figures when the tail is small: 5 of 5 responding with a null proportion of 0.01 gave 4.99996e-11 for 5e-11, and 2 of 3 with a null proportion of 0 gave a P value below 0. A null proportion of 0 had 1e-28 put in its place, and one of 1 had 0.9999999; with such a null proportion the count can have one value only, and the P value is now 1 if that is the value observed and 0 if it is not
- Confidence limits of the difference of two proportions (Miettinen): one sample without responders and the other with none but responders. Where the two samples are not of one size a limit was wrong: for 0 of 1 against 4 of 4 the upper limit was given as -0.25, and is -0.020218. A limit near 0 had 7 figures, and now has all of them. The limits are those of the two independent proportions, of the risk difference of the 2 by 2 chi-square test and of the clinical epidemiology menu, and of each study of the risk difference meta-analysis; the most likely proportions from which they are made are now found in one way for every pattern of counts
- Two independent proportions: the exact mid-P value of large samples, and numbers that are not whole numbers. The exact two sided mid-P value was left out of the report, with nothing to say so, for samples of some thousands (1,000 of 3,000 against 900 of 2,500 had none); it is now given for samples of any size. The sizes of the samples and the numbers responding could be given with decimal places: the proportions and the standard error were then of the numbers as given, and the confidence limits and the exact P value of the numbers rounded. They are now asked for as whole numbers, as those of the single and the paired proportions are
- Fisher-Freeman-Halton exact test: a wrong P value for tables of many columns (r by c chi-square test, Crosstabs). The method counts the ways of reaching each part of a table, and the counts were kept as whole numbers of 32 bits: a count of more than 2,147,483,647 was a wrong number, and the P value was made of it with nothing to say so. A 2 by 30 table with 2 in every column (10 columns of 2 and 0, 10 of 1 and 1, 10 of 0 and 2) had P = 0.008247, and its P value is 0.057909; the same table on its side had the same. This was in tables of many columns with few subjects in each: the smallest that was found has 6 rows and 12 columns, and 24 subjects (P = 0.001125 for 0.002903). The counts are now kept as they are, whatever their size
- Simulated exact P values, and the tests that have scores: scores with a large number in common, and tables of millions (2 by k test for trend, r by c chi-square test, Crosstabs). A test that has scores is the same whatever number is added to all of them, and the program did not give it so. With 1,000,000 added to the scores 1, 2, 3 of the rows of the table 1 9 / 5 5 / 9 1, the simulated P value of the test of the equality of the mean scores was 1, and is 0.00052; the chi-square for trend of another table was 92.03, and is 92.26; and with 1,000 million added there was no chi-square. In a table of 5 million subjects (1250006 1249994 / 1249994 1250006) the simulated P value of G-square was 1, where the probability is 0.9921. The simulated P values were so since the change to them that is above: tables whose statistic was less than that of the table observed were counted with those that have the same. The sums are now made of the scores less their mean, and what is compared of a table has nothing in it that is the same for every table
- Exact confidence limits of an odds ratio and of a rate ratio: limits that were not given (exact tests on counts, 2 by 2 chi-square test, incidence rates, Mantel-Haenszel test, meta-analysis). The exact method works on the ordinary scale, and on the scale of logarithms if that fails; but it went to the scale of logarithms only if the first part of its work failed, and not if a limit did. With totals of hundreds, of which one is much less than the others, a limit was not found, and the report said that the exact method could not be completed: for the table 400 0 / 0 3600 the lower limits of the odds ratio are 194,966.9 (Fisher) and 265,497.9 (mid-P), and for 400 events against none in the person-times 9 and 1 the lower limits of the rate ratio are 11.99 and 14.78. The whole of the work is now done again on the scale of logarithms if any part of it fails

### Changed
- Kaplan-Meier: the median survival time and the confidence interval of Brookmeyer and Crowley are now as R and SAS give them. Where the survival proportion is exactly a half from one time to the next time of death, the median is the middle of the two times, as the median of a list with an even number of values is; it had been the first of the two. The interval of Brookmeyer and Crowley now runs up to the time of death next after the last time at which the survival proportion does not differ from a half, where it had stopped at that last time: the limits are the times at which the confidence limits of the survival proportion come down to a half. If the upper confidence limit of the survival proportion never comes down to a half the interval has no upper limit, which is printed as infinity; it had been given the last such time, as if the data had set a limit. The interval from the slope of the curve (Andersen) is about the median as it now is
- Log-rank and Wilcoxon: the weight of Peto and Prentice at a time with more than one death is now as SAS gives it for the test of Peto and Peto: the estimate of the proportion surviving the time itself, which is the product over the times up to and with it of 1 - d / (n + 1), d being the deaths at a time and n the number at risk. It had been the product over the earlier times, times n / (n + 1), which is the same when there is one death at the time and a little more when there are several. Without tied times of death nothing changes; with them the chi-square changes a little (for the example of the help from 5.445 to 5.488)
- Kaplan-Meier: the confidence interval for the median from the slope of the survival curve (Andersen) takes the slope between the times at which the survival proportion is 0.55 and 0.45 at every confidence level. The margin of 0.05 to either side of a half had been 1 less the confidence level, so that at 99% the slope was taken between 0.51 and 0.49, over very little of the curve, and at 90% between 0.6 and 0.4. At 95% nothing changes
- Abridged life table: the expectation of life adjusted by weights (for example health adjusted life expectancy) is now worked out by Sullivan's method: the years lived in each interval are multiplied by the weight of that interval, and the adjusted expectation at the start of an interval is the sum of them over that interval and all those after it, divided by the number alive at the start of the interval. It had been the whole expectation of life at the start of the interval times the weight of that one interval, so that the weights of later life had no part in the adjusted expectation at birth. With every weight 1 the adjusted expectation is the expectation of life, as before
- Meta-analysis (odds ratio, relative risk, risk difference): with the continuity correction set to "treatment arm", which is the default, the treatment arm continuity correction is given to every study with an empty cell, as R's meta package gives it. It had been given only where neither the events of the second group nor the non-events of the first were zero; in the other studies 0.5 had been added to every cell, though the study was labelled "CC = treatment arm". The figures change only for sets of studies that have such a study
- Meta-analysis (odds ratio, Peto odds ratio, relative risk): The bias indicator of Harbord and Egger is worked out from the counts as they are, as R's meta package works it out: it is made from the score of each study and the variance of the score, which need no continuity correction. A continuity correction had been applied first in the studies with an empty cell. The figures change only for sets of studies that have such a study
- Meta-analysis, relative risk: "Delay continuity correction" is heeded, as it has been by the odds ratio: with it set, the pooled relative risk of Mantel and Haenszel, its confidence interval and the fixed effects weights are worked out from the counts as they are, as R's meta package works them out, provided that there is an event in each group among the studies. A study in which every subject of both groups has the event is taken into the pooling, with its continuity correction, as R takes it: it has a relative risk of 1. It had been left out
- Meta-analysis, risk difference: the pooled risk difference of Mantel and Haenszel, its confidence interval, its test and the fixed effects weights are all worked out from the counts with the continuity correction of the studies that have an empty cell, or all from the counts as they are if "Delay continuity correction" is set, as R's meta package works them out. The pooled difference and the weights had been from the counts as they are and the confidence interval from the corrected counts, whatever the setting. Without a study with an empty cell nothing changes
- Meta-analysis, effect size, weighted mean difference: the confidence limits of the mean difference of each study are from the variance of each of its two groups, as the weights of the pooling are and as R's meta package has them. They had been from the pooled standard deviation of the two groups, which did not belong with the weights. The bias indicators (Begg-Mazumdar and Egger), which take the standard error of a study from its limits, change with them; the pooled figures do not change
- Meta-analysis, incidence rate difference: the confidence limits of the rate difference of each study are the difference plus and minus the normal deviate times its standard error, the root of a / t1^2 + b / t2^2, which is the standard error that the weight of the study is made from, as R's meta package has them. They had been test-based limits, which are not from that standard error and have no value when the two rates of a study are the same
- Meta-analysis, incidence rates: a study without an event in one of its two groups is taken into the pooling with a continuity correction, as R's meta package takes it: 0.5 (or the number set in "Calculation Options", if one is set) is added to the events of both groups, for the rate ratio and its variance, and for the variance of the rate difference; the rate difference itself is from the events as they are. Such a study had been left out of the pooling of the rate ratio, and taken into that of the rate difference with the variance of its events as they are. Its exact limits of the rate ratio are from the events as they are, so that one of them is 0 or infinity, and it is labelled with the correction. A study without an event in either group is left out, as it has been, and is now marked as excluded; when none of the studies can be pooled the analysis says so
- Meta-analysis (odds ratio, relative risk, risk difference, incidence rate ratio), the Mantel-Haenszel test and crosstabs with strata: the column "Variance" has the variance of the estimate of each study on the scale of the pooling, which is the variance that Cochran Q, the random effects weights and the bias indicators are made from. It had the variance that the confidence limits of the study imply, which with the exact methods is not the variance of the estimate, and was given as infinity for a study with a limit of 0 or infinity. For the odds ratio, the relative risk and the risk difference nothing changes with the exact methods off. No other figure of the reports changes
- Fisher-Freeman-Halton exact test: a progress bar, with which the test can be stopped. The test of a large table can take minutes. When it has taken a second it shows the progress bar, which says which stage of its search the test is in and how much of that stage is done; how long the later stages will take is not known until they are reached, and they take longer. Cancel stops the test, and the report is given without the exact P value
- Frequencies: the row of the missing values is the first row of the table in every order. It has no part in the cumulative frequencies, but was sorted with the values: it was the last row in the descending order of the values, and anywhere among the values in the order of the frequencies. In the order of the frequencies, values that have the same frequency are now in the order of their values; they had been in the order that the sort left them in
- Frequencies: the report says how many of the records are missing, and that the percentages are of the others. The total of the report is the number of records, those that are missing with them, and the percentages are of the records that are not missing: with 3 of 8 missing, a value that is there once has 20%. After the total the report now has "(of which 3 missing: the percentages are of the other 5)"
- Odds ratio confidence interval of the exact tests: the report says when the table is too large for the exact method, which considers no more than a million values of the first count. It had asterisks in the place of its figures and nothing to say why
- Mantel-Haenszel test of tables that are typed: "Try exact methods?" is asked of all the exact methods of the report. It was asked of the conditional maximum likelihood estimate alone: the limits of the odds ratio of each table, and the limits of I-squared, were exact or not as "Calculation Options" of the meta-analysis menu had it
- Woolf's analysis of a series of 2 by 2 tables: a table that cannot be analysed is refused with words that name the table and say why (a row without observations, a count below 0 or, from a worksheet, more subjects with the outcome than the group has). The refusal had the words "Invalid data" alone
- Single proportion and paired proportions: the exact P values are given for samples of any size. A single proportion of more than 1,000,000 observations, and paired proportions with 1,075 or more pairs that differ, had P values from the normal approximation. With 1,000,001 observations and a null proportion of 0.2, 197,600 responding gave 9.91e-10 where the binomial probability is 9.39e-10, and 198,800 gave 0.001353 for 0.001344; a P value below about 1e-16 was given as 0; and where the number responding is what is expected the two sided P value was 0.9989, and is 1
- Fisher-Freeman-Halton exact test: the time that it takes for tables of few rows and many columns. One of the two bounds of the method is found by a search, which went through the same part of a table once for each order in which the cells before it could be filled: the time rose steeply with the number of columns. A table of 2 rows with 2 in each of 30 columns took 3 seconds, with 34 columns 47 seconds and with 36 columns 3 minutes; a 3 by 21 table of 42 subjects took 9 seconds. The search now keeps the parts of a table that it has reached, and each of these tables takes less than a twentieth of a second. The P values are the same to the last figure, and tables of other kinds take the time that they took

##[v5.0.11] 2026-09-27

Version 5.0.11 follows a check of every function on the Agreement menu against figures calculated from the definitions, one routine at a time, with the routines commented as they were checked: agreement of continuous measurements, kappa and the other measures of the agreement of categories, and the universal agreement measure. It also gives the warning of Cox regression, that a coefficient may be infinite, when several predictors separate the subjects between them.

### Fixed
- Agreement of continuous measurements: the intraclass correlation coefficient and its confidence limits lost accuracy when the measurements were large beside their spread (right to five figures with values about 100,000 and a spread of units, and to two with values about 10,000,000), as the sums of squares were taken about zero. They are taken about the means, as is the sum of squares behind the limits of agreement. In the same data, subjects with equal standard deviations were not seen as tied by Kendall's rank correlation of the standard deviations with the means
- Kappa and the other measures of agreement of two raters, from columns of ratings: the analysis stopped with "Object reference not set to an instance of an object" when one of the raters had not used the category that is last in order; and when the two raters had no category in common, the category that is first in order was left out of the table with the subjects put in it. The first of these is put right for Crosstabs too, when a table is made symmetrical by adding empty rows or columns
- Weighted kappa with weights given by the user that are not symmetric (the weight of a rating of A by the first rater and B by the second differing from that of B and A): the table of weights was read with its rows as columns and the totals of the rows and columns of the table of ratings were exchanged in the calculation, so that the weighted agreement, weighted kappa and its standard error for the confidence interval were wrong. Results with symmetric weights, which the linear and quadratic weights are, are unchanged
- Kappa for two raters, the generalised McNemar test of symmetry: a pair of categories in which no subject was put by either rater adds nothing to the chi-square statistic but was counted in its degrees of freedom, so that P was too great for a table with such a pair. The degrees of freedom are the number of pairs with a subject, and the test is not given when there is none
- Universal agreement R: the P value, from the Pearson type III distribution with the skewness of delta, was found by numerical integration over nine standard deviations to one side of the statistic, and what lay beyond was left out. With a positive skewness P was too great, by many times when P was small; with a skewness within 0.01 of zero it was taken from the normal distribution and could be out by 0.0007; with a skewness beyond 2 it could be out by 0.014; and with delta well above its mean it was too small. It is taken from the gamma distribution function. With the negative skewness and the delta below its mean that data with agreement give, P was within 0.00005 of the right value
- Compare two universal R values: the P value printed under each group was not that of its R, as the delta observed was worked out as the mean of delta over 1 - R where it is the mean of delta times 1 - R; the P values were too small for a positive R. The two sided P value of the difference was twice the lower tail whichever way the difference lay, so that with the greater R entered first it was printed as nearly 2; it is twice the lesser tail, and is the same whichever group is entered first
- Universal agreement R, simulated P: with perfect agreement between the observers the simulated P value was 0, as only rearrangements with a delta below the delta observed were counted and none is below zero. Rearrangements that agree as well as the data are counted. The random whole numbers drawn for this and for the other simulations could, once in about four thousand million draws, be one more than the greatest allowed, which would have stopped the analysis
- Cox regression: the warning that a coefficient may be infinite was not given when three or more predictors separate the subjects between them (the subjects with early events from the rest), as the test of how far one more iteration would move the fit looked at each predictor by itself. It looks at the predictors together, and names each whose coefficient is still moving with a part in the movement
- Kappa for two raters who agree on every subject: the standard errors behind the confidence intervals of kappa, weighted kappa and AC1 could come out as not a number, and were printed with both limits as asterisks, or as a few millionths where they should be 0. The variance, which is zero, was the difference of two equal quantities, and rounding could leave it either side of zero. It is worked out in a way that cannot give less than zero: with perfect agreement the standard error is 0 and both limits are 1
- Kappa for two raters, Maxwell's test of marginal homogeneity: when there is a category, or a set of categories, that the raters never took for any of the rest, the matrix of the test has no inverse. The test was then not given (asterisks were printed) or, for some tables, a chi-square was given that was wrong or had too many degrees of freedom. The statistic is worked out within each group of categories that disagreements join, and added up, on the number of categories less the number of groups as degrees of freedom. For a table in which disagreements join every category to every other, nothing changes

##[v5.0.10] 2026-09-27

Version 5.0.10 follows a check of every function on the Regression and Correlation menu against figures calculated from the definitions and against R, one routine at a time, with the routines commented as they were checked. Cox regression has the most changes: records with missing values, predictors that carry nothing of their own, the baseline survival with tied times, a warning when a coefficient may be infinite, and a finer default precision.

### Fixed
- Logistic and Poisson regression: the leverages of a fit with a constant and two or more predictors left unselected took in a column that did not belong to the model, and were wrong (they added up to more than the number of parameters). No report was affected: only the fits made for model selection leave predictors unselected, and they do not use the leverages
- Polynomial regression: the area under a fitted polynomial of degree 8 or 9 was wrong. The integration needs more than five stages for those degrees, and from the sixth stage the interpolation that finishes it started from the wrong one of its points. Areas for degrees 2 to 7 are unchanged
- Simple linear regression, Save regression and CI to worksheet: the three columns held a fitted value of zero and no confidence limits, as the regression was not fitted before they were worked out; and the standard error of the fitted value was taken at the y of each record where its x belongs. The columns now hold the fitted line and the confidence limits of the mean
- Logistic regression, diagnostic plots: the plots titled Delta Beta showed the standardised delta beta and those titled Delta Beta Std showed delta beta, and the size of the markers in the plot of delta chi-square followed the standardised figure. The plots now show what their titles say, as the table of the same figures always did
- Multiple linear regression: a negative weight is refused, with a message; it had been taken as it stood, and the record counted against the fit. In the least squares routine behind the fit, a record with a missing frequency or weight is passed over where it had stopped the fit, a negative one stops the fit where it had been let through, and a missing value in the last predictor or in the outcome is seen where it had not been looked for. The reports take out incomplete records before they fit, so no result of theirs changes
- Polynomial regression, back interpolation: the least x, from which the search starts, is now found as the greatest is; it had been taken to be the first x, which is the least when the records are in ascending order of x, as the fit leaves them. No result changes while they are
- Polynomial regression: a record in which x or y is missing is left out, with the warning that multiple regression gives, and the reports that follow (the area under the curve, the plots, the interpolations and the confidence limits) leave it out too. It had been fitted as if its missing value were a number, which made the report meaningless
- Cox regression: a predictor that does not vary, or that is determined by other predictors, is dropped from the model with a warning wherever it stands among the predictors, and is not counted in the degrees of freedom of the likelihood ratio chi-square. Unless it was the last predictor the analysis had stopped with "Error in calculation (5)"; when it was the last it was counted in the degrees of freedom and shown with P < 0.0001
- Cox regression: a record in which the time, the event code, a predictor or the stratum is missing is left out of the regression and of the reports that follow it, with a warning, and the values saved to the worksheet keep the rows of their records. With centred covariates (the default) a missing value of a predictor had made the coefficients zero; otherwise the record was left out of the fit but not of the log likelihood without covariates, the counts of subjects and events, or the baseline estimates and residuals
- Cox regression, baseline survival: at a time with one event and one or more censored observations, the survival is calculated from the hazard ratio of the subject who had the event. It had been calculated from the greatest hazard ratio among the subjects at that time, which made the survival from then on a little too small whenever that subject was a censored one
- Cox regression with an event code above 1 (the number of subjects who had the event): the baseline survival and cumulative hazard, the residuals that are calculated from them, and the number of subjects reported, count the record as that number of subjects, as the regression itself does. They had counted it as one
- Cox regression, baseline survival at a time with tied events: the iteration no longer fails when few subjects are left at risk beside those who had the event. When it failed, the survival at that time was not calculated and the survival at later times was wrong
- Cox regression, residuals and diagnostics: each deviance residual is plotted against the time of its own subject. When the last subject at risk in a stratum had the event, which is common, the residual of that subject was left out and a zero was plotted in its place, and with strata the residuals of the later strata were plotted against the times of other subjects. A censored subject with a time before the first event has a deviance residual of zero: it had been left out of the plots, and saved to the worksheet as a value that is not a number
- Cox regression: when the fit does not converge, the message says so ("Calculation failed to converge, try again with a lower precision or fewer predictors"). The message had been "Singularity in Hessian: try dropping predictor", with the name of a predictor that had nothing wrong with it; a precision of 0, or one finer than the arithmetic can reach, is the usual cause
- Cox regression: a fit that converges on the thirtieth iteration, the last that is allowed, is reported. It had been taken for a fit that did not converge
- Simple linear regression, and the other analyses that fit a line by least squares (the normal plots among them): the sums of squares and products are formed about the means, which keeps the slope, the correlation coefficient and the residual mean square accurate when the values are large beside their spread. With x in seconds since 1970 and a minute apart, the slope had been 0.3% out and the residual mean square thousands of times too large; dates as day numbers lost the seventh figure of the residual mean square
- Nonparametric linear regression with more than 46,341 pairs of observations: the report gives the rank correlation and says that the slope cannot be calculated, as it does for any number of pairs above 2,000. For some numbers of pairs it had stopped with an arithmetic overflow

### Changed
- Cox regression: when a predictor separates the subjects who had the event early from the rest, its coefficient has no finite estimate. The fit is now completed, with a warning that the coefficient may be infinite; the other coefficients and the likelihood ratio test stand, and the figures are those that R gives by Breslow's approximation at the same precision. Such data had given a very large coefficient without a warning, or had stopped the analysis with a message about convergence or a singular matrix, depending on the data
- Cox regression: the iterations use the matrix of second derivatives throughout. At a precision of 0.0000001 the coefficients are nearer to the values that make the likelihood greatest (in 400 sets of data the greatest error fell from 0.00004 to 0.0000008), so a figure may differ in its sixth decimal place from the one given before
- Cox regression: the precision of the estimates that the dialog box offers is 0.000000001, which is the default of R; it was 0.0000001, which could leave the sixth decimal place of a printed figure one out. In 400 sets of data the greatest error of a coefficient is now 0.000000007, and the fit takes no longer

### Removed
- Cox regression no longer asks for a splitting ratio. The ratio had no effect: the splitting of strata that it was for did not take place, whatever the ratio, so no result changes

##[v5.0.9] 2026-09-26

The Excel link add-in retired, and its copies removed from users' machines by the installer and at start-up.

### Removed
- The Excel link add-in (a StatsDirect menu in Excel that sent a copy of the open workbook to StatsDirect) retired, with its first-run prompt and its On/Off switch in Setup Tools: open the workbook with File_Open, or copy and paste, instead
- The old add-in's copies removed: by the installer, on an installation, upgrade or repair, from the Excel start-up and add-in folders of the local user profiles and from the shared Office folders; and by StatsDirect at start-up, from the current user's Excel start-up folders, start-up registrations and add-in list, together with StatsDirect's own settings for the link. Nothing else in Excel is touched, Excel is never started or closed, and while Excel is open the removal waits for a later start of StatsDirect

##[v5.0.8] 2026-09-25

Student's t, F and the incomplete beta ratio computed by the methods of DiDonato and Morris, right at extreme probabilities and degrees of freedom, with the chi-square and normal limits at infinite degrees of freedom, the chi-square tail areas and percentage points through the same routines, and the update downloaded within the program.

### Fixed
- F, Student's t and the incomplete beta ratio, everywhere they are used: the ratio is computed by the methods of DiDonato and Morris (NSWC report TR 88-365, the methods behind ACM Algorithm 708), which keep every figure at large degrees of freedom (the F tail at 100,000 degrees of freedom was right to 11 figures, at 100 million to 8; both are now right to at least 14) and give the smaller tail and its logarithm directly, so a small tail is never lost as one minus the larger and a log probability no longer becomes minus infinity when the probability itself underflows. Its inverse finds the quantile by Newton's method in log odds within a bracket and reports a failure to converge instead of returning its last trial value, so F and t quantiles, and the confidence limits built on them, are right at extreme probabilities and degrees of freedom: the exact 99.8% limits of a rate ratio for one event in 100 person-time units against 50,000,000 in 150 were 3.00E-11 to 1.92E-07 where 3.00E-11 to 2.77E-07 is right, with no error reported, and the F quantile for a lower tail of 0.5% or less with 1 numerator degree of freedom on 5,000 or more denominator degrees of freedom was up to 24% out (1.19E-06 for a lower tail of 0.1% on 1 and 1,000,000 degrees of freedom, where 1.57E-06 is right). The calculator's F and t functions use the same routines, keep the figures of a probability entered as a logarithm, above 2 million degrees of freedom no longer fall back to an approximation (QT) or give up (QF: an upper tail of 0.0005 on 1 and 100,000,000 degrees of freedom had no answer; it is 12.1157), and give the normal and chi-square limits for infinite degrees of freedom, where PT gave 0.5 for every t, PF a tail of 0 or 1, or none, for every F, and QT and QF no answer; TTAIL and INVTTAIL of a missing value are missing (TTAIL gave 1). No report line in the help's worked examples changes; the last of a quantile's 15 figures can move by one, as the t for an upper tail of 0.025 on 20 degrees of freedom, 2.08596344726586 exactly, now shows as 2.08596344726587
- Chi-square tail areas and percentage points, everywhere they are used (the calculator's PCHISQ and QCHISQ, the chi-square tests, the exact Poisson limits): computed as the F on the same degrees of freedom and an infinite denominator, so that they keep every figure at any number of degrees of freedom and at any tail area, where the old routines lost figures from about 10,000 degrees of freedom (PCHISQ(1e12, 1e12) gave 0.4986 where 0.5000 is right) and QCHISQ gave no answer for an upper tail area below the smallest normal double or a log probability below -708. With an infinite number of degrees of freedom, the tail of an F or t so far out that its logarithm is near the largest double no longer overflows (the log upper tail of F = 1e308 on 2 and infinite degrees of freedom is -1e308, not minus infinity), a quantile that far out is inverted from the incomplete gamma function exactly (the F on 2 and infinite degrees of freedom for a log upper tail of -1e12 is 1e12, where 1e12 + 5000 was given), and a very small shape keeps its figures (the lower tail of F = 1e308 on 2 and 2e-20 degrees of freedom was 7.552476E-18 where 7.552479E-18 is right)
- Updating StatsDirect: the installer is downloaded over HTTPS within the program, with its progress shown and a Cancel button, and started once StatsDirect has closed, after the prompts to save unsaved work (cancelling one cancels the update); the downloads of earlier updates are removed from the temporary folder at start-up. A browser no longer opens, over http, to fetch the installer and stay in front of it

##[v5.0.7] 2026-09-25

The F distribution tail at extreme arguments, the normality tests' moments and P values, and the test workbook's population pyramid columns brought up to the mid-2024 estimates in every age band.

### Fixed
- Test workbook: the population pyramid columns of the Graphics worksheet (UK Mid-98 Age Bands, Males, Females, Persons) lacked the 5-9 and 10-14 age bands; they are replaced by the Office for National Statistics mid-2024 estimates for the United Kingdom in all 19 five-year bands, in thousands (UK Mid-2024 Age Bands, Males, Females, Persons), and the help's population pyramid example follows them
- F distribution: an F so large that the product of the numerator degrees of freedom and F overflows gave an upper tail of 0 since 5.0.6 (and an undefined value before); the tail is not 0 when the denominator degrees of freedom are small (7.9e-155 for F = 1e308 on 30 and 1 degrees of freedom, 3.5e-16 on 5 and 0.1). The reciprocal ratio dfd / (dfn F) is now formed directly for a ratio above 1, so every F up to the largest double gives its tail
- Normality tests: the mean and the central moments behind the skewness and kurtosis tests are formed from the values taken relative to the first one and then about the provisional mean, with compensated sums, and the deviations are scaled before they are raised to powers. A sample with a large common offset (readings near 100,000,000 spread over 1) lost figures in the deviations from its mean, and the skewness test's P was off in the sixth figure (0.519622 where 0.519624 is right); values of 1e75 and above overflowed the fourth moment and were refused as too large, a spread of 1e-80 overflowed the kurtosis and a spread of 1e-150 underflowed the cubes, so that a normal sample was reported as unlikely to be normal. The P values of the skewness and kurtosis tests are formed from the upper tail directly: a P below about 1e-16 printed as 0, and one of 1e-8 was off in the ninth figure. Ordinary samples are unchanged
- Normality tests: values alternating between -1e307 and 1e307 overflowed the sum behind the mean, and the report then said that all the values were the same. The values are scaled by their widest difference before the mean is formed, so any sample whose differences the program can hold is tested, and only a difference beyond the largest double is refused as too large
- Normality tests: the Shapiro-Wilk and Shapiro-Francia statistics take the ordered values to the unit interval before the correlation with the scores (W does not depend on location or scale), so values near the largest double no longer overflow them; and a P value that could not be calculated is left out of the conclusion, which said "No non-normality detected" for 100 values alternating between -1e307 and 1e307 where W = 0.636401 and P < 0.0001

##[v5.0.6] 2026-09-25

Everything found while R code sections were added to every worked example in the help: the fixes from independent checks of 135 examples against R, the report formatting, and two boundary cases from a further independent review.

### Fixed
- Grouped linear regression with covariance analysis, with Y replicates: the covariance table's sums of squares were over every replicate but its degrees of freedom counted the dose levels, and the standard errors of the corrected means and line separations divided by the levels per group instead of the observations, so the residual mean square was about ten times too large and every test and interval in that part of the report was wrong (the help's vitamin D example found no separation between the preparations where there is a highly significant one; the same sum of squares was printed with 75 and with 8 degrees of freedom in one report). With one observation per x value nothing changes
- Simple linear regression: the power of the test of r applied Hotelling's correction to Fisher's z twice, added bias terms with no source and scaled by root(n - 1), so it disagreed with the program's own sample size routine for a correlation, which uses root(n - 3) and no correction (September 2026). The report now uses the same formula as that routine: 99.15% where it printed 99.01% for the help example
- Poisson regression, rate ratios relative to a dichotomous covariate: in the covariate = 0 table each ratio was divided by the covariate's own ratio, and in both tables the confidence limits multiplied the coefficient and its standard error by that ratio rather than shifting the interval, so they were not centred on the estimate. The covariate = 1 table now gives exp(b + b_covariate) with the standard error of the sum (using the covariance of the two coefficients), and the covariate = 0 table is the baseline population's own ratios
- Logistic regression with "Use weights for responses": the weights were read from the wrong parameter, so ticking the option ended in an error; and had they been read they would not have reached the fit, and the weighted log likelihood multiplied its running total by each weight. The weights now work (checked against R for a weighted fit: the same coefficients, the deviance and log likelihood scaled by the weights). Further: rows with the same covariate pattern are merged only when their weights are equal (a row of weight 1 was merged into any earlier row with the same pattern and took that row's weight, so the fit depended on the row order); a blank weight cell is dropped with the missing-data message rather than stopping the run; ticking the option and then skipping the weight selection, as its prompt offers, runs unweighted instead of ending in an error (Poisson regression too); and the Hosmer-Lemeshow statistic of the model analysis applies the weights as the Pearson chi-square and deviance of the same report do
- Logistic regression, the model selection guide: each candidate model's equation took its coefficients from the predictors' positions in the full model rather than from the fitted model's own vector, so a model that leaves out a predictor printed the wrong value for every predictor after it (the full model's value, or a neighbour's), and the count of significant coefficients used the same positions; the intercepts, deviances and AICs were right
- Agreement of categorical measurements (kappa): under Gwet's AC1 the "Observed agreement" line printed the coefficient itself as a percentage (35.06% for the help example, whose observed agreement is 47.38%); the weight labels read "1-abs(i-j)/(1-k)" for weights that are 1-abs(i-j)/(k-1), and the quadratic weights' label from worksheet data had lost its squared sign
- Polynomial regression: the equation line now begins with the outcome variable's name, as the multiple regression line does
- The panel that asks for a run's options cut short the caption of a radio-button group when the caption was longer than the buttons ("Which type of study produced your data?" in the 2 by 2 chi-square test); the group is now at least as wide as its caption
- Polynomial regression: the equation line printed the coefficients unrounded, run together and without the variable names ("= -1216.1438870008062.3989301771044125-0.00045004021834108216"); it now reads as the multiple regression equation does, for example "KW Hrs/Mnth = -1,216.143887 +2.39893 Home Size -0.00045 Home Size^2"
- Probit and logit analysis: the t test of the slope printed "(23 df_slope)", a template placeholder, where "(23 df)" was meant
- Multiple linear and polynomial regression, the analysis of variance report that follows: R squared was printed unrounded (20.181177391278226%)
- Poisson regression: the equation line named the first predictor as the offset ("[offset log(Veterans)]"); it now names the exposure variable
- Logistic and Poisson regression, the model analysis report: the two pseudo R-squares were mislabelled. The value labelled McFadden's was 1 minus the ratio of the deviances, and McFadden's own measure, 1 minus the ratio of the log likelihoods, was labelled the likelihood ratio index (its other name). The lines now read "Pseudo (deviance based) R-square" and "Pseudo (McFadden, likelihood ratio index) R-square"; the logistic model selection table's column is headed "Deviance based R-square" for the same reason
- Follow-up life table: a blank cell in the times, deaths or withdrawals column crashed the operation with an exception from the sort (the valid rows were stored at their original positions but sorted as if packed); rows with a blank are now left out, as was intended, the report says how many, the dialog's least number alive at the start counts the deaths and withdrawals of the rows used, and a table with no complete row is refused with a message
- Follow-up life table: a repeated starting time in the last row was not merged with the earlier rows of the same time, so the report showed a zero-length interval ("2 to 2") with its own probability of death and a wrong survival for the open interval (47.715442 where 56.390977 is right for times 2, 0, 1, 2 with 1, 4, 2, 3 deaths and 1, 0, 1, 2 withdrawals); the rows are now merged wherever they fall
- Follow-up life table: a single interval crashed with an index error; it now gives the one-row table (survival 100% at the start of the open interval)
- Follow-up life table: deaths and withdrawals that were not whole numbers were rounded to whole numbers (half to even) without a message, so 2.5, 3.5 and 0.5, 1.5 were analysed as 2, 4 and 0, 2; the counts are now used as entered
- Follow-up life table: the column headed "SD of lx%" printed 100 times the standard error of log(-log lx), the scale on which the confidence interval is calculated, not the standard deviation of lx% (10.57424 at "1 to 2" of the help example, where Greenwood's SD of lx% is 2.210411); it now prints Greenwood's SD of lx%. The survival and its confidence limits are unchanged
- Kaplan-Meier: the mean survival time, its "[limit: ... on ...]" label and its confidence interval were wrong when the last death time also had a censored observation: that row was passed over as censored, so the curve was held at the previous survival to the end of follow-up, the label named the previous death time and the variance stopped a row early (6.166667 "[limit: 9 on 4]" with limits 3.314225 to 9.019108, for times 2, 4, 4, 6, 6, 9 with the last two censored, where 5.666667 "[limit: 9 on 6]" with limits 3.241641 to 8.091693 is right). The last death is now found from the deaths in each row. The tail of the curve beyond the last death was always counted in the variance, and still is
- Kaplan-Meier: with no deaths at all the mean survival time was printed as the first time, labelled "[limit: 9 on 0]"; it is now the last follow-up time, the area under a survival of 1, labelled "[limit: 9, no deaths]"
- Kaplan-Meier: the cumulative hazard H was printed as "-0" for rows with S = 1
- Abridged life table: the Monte Carlo confidence intervals for the median and for the expectation of life at birth were always the 5th and 95th percentiles of the simulation, a 90% band, whatever confidence level was chosen, but were labelled with that level; they now take the percentiles for the chosen level. For the help example the 95% limits for the expectation of life at birth widen from 71.888706 to 72.015902 to about 71.877 to 72.028 (the simulation is random), which agrees with the Chiang limits 71.879085 to 72.025541
- Abridged life table: when half of the cohort is still alive at the start of the open interval the median expectation of life was printed as that interval's starting age, and its Monte Carlo interval as "10 to 10"; it is now printed as "more than" that age, and so is any Monte Carlo limit that lies beyond the table
- Abridged life table: deaths too many for the population and length of a closed interval (a probability of dying above 1) gave a negative cohort and nonsense expectations of life; the table is now refused with a message naming the interval
- Abridged life table: the interval labels rounded the ages to whole numbers, so intervals of a fraction of a year were labelled "0 to 0", "0 to 0"; the labels now use the ages as given ("0 to 0.5", "0.5 to 1"), in the saved worksheet too. The figures were right
- Log-rank test: every group having exactly one observation crashed with an index error (the list of group identifiers was one element too short); it now runs
- Log-rank test: the approximate hazard ratio was printed as "0 (0 to 0)" when the first group had no deaths, and as "*" when the second had none; it is now 0 or infinity with no interval, since the interval on the log scale does not exist
- Wei-Lachin test: a repeat time with zero variance (no failures in that repeat, or one subject per group) stopped the whole analysis with "Error in calculation, report invalid"; that repeat's variance, chi-square and P are now printed as asterisks and the other repeats and the multivariate tests are reported, the multivariate tests taking the generalised inverse of the covariance matrix as they already did
- Wei-Lachin test: with a singular covariance matrix (exactly collinear repeat times) the omnibus chi-square was referred to the number of repeat times as its degrees of freedom although the generalised inverse it is formed from has a lower rank, and nothing said the matrix was singular (P = 0.9952 on 2 degrees of freedom where P = 0.9222 on 1 is right, for a repeat that is a copy of another); the rank is now the degrees of freedom and the report says so
- Cox regression: with three or fewer subjects the run ended in an internal error (an index outside the array that carries the fit to the follow-on reports had room for only as many rows as subjects, and five are needed for the summary values); the model is now fitted, and agrees with R for three subjects
- Cox regression: with no events at all (every observation censored) the report printed "0 events", a deviance chi-square of "-0", a coefficient of 0 with "z = *" followed by "P < 0.0001", and a hazard ratio of 1 (1 to 1); the run is now refused with a message saying that there are no events
- Cox regression, baseline survival and hazard estimates: at a tied time at which everyone still at risk dies, the survival probability was printed as a tiny positive value (0.000096, 4.756500E-012) or the row repeated the previous time's survival and cumulative hazard, because the tied-death equation has no solution there; the survival is now 0 and the cumulative hazard is carried on as usual. The Cox residuals use the same estimates and are corrected in the same way
- Cox regression, the proportional hazards plot of -ln(-ln S) against ln t: a time at which everyone still at risk died, whose survival is 0, has no finite point, and the chart was replaced by "(Chart not drawn: Value was either too large or too small for a Decimal.)"; such a point is now left out and the chart is drawn from the others
- Cox regression with grouped data (an events value above 1 is taken as a frequency): the log likelihood with no covariates, and so the deviance chi-square and its P, were those of a model with the frequency column as its covariate, because the dummy variable of that fit was placed in the frequency column's position (times 1, 2, 3, 4 with 3, 1, 0, 2 events and a covariate 1, 0, 1, 0 printed -7.534925 and a deviance chi-square of -0.928927, where -8.610319 and 1.221862 are right); the dummy variable now takes the first covariate column
- Meta-analysis, the confidence interval for I2 (inconsistency) in every meta-analysis report (including the odds ratio meta-analyses reached from the chi-square and tables menus) under the default "try exact" preference: the limits were the 2.5% and 97.5% points of the non-central chi-square distribution with its non-centrality parameter held at Q - df, each divided by df as if it were a Q, which is not a confidence interval for the non-centrality parameter. The interval is now the one the heterogeneity topic describes: the distribution function at the observed Q is inverted for the non-centrality parameter, and I2 = lambda/(df + lambda) (the risk difference example prints 0% to 77.4% where it printed 0% to 74.4%; the correlation example 46.2% to 86.5% where it printed 37% to 85.7%; when Q is below the lower 2.5% point of the central chi-square distribution both limits are 0%)
- Meta-analysis, the I2 interval with the "try exact" preference off: it was a symmetric interval on I2 with a variance that is not in Higgins and Thompson's paper, cut off at 0% and 100% (0% to 92.3% for the risk difference example); it is now their test-based interval for ln H converted to I2, as the heterogeneity topic says (0% to 75.9%)
- Meta-analysis: the I2 interval was left blank ("*% to *%") at a confidence level above 99% while every other interval of the report was printed at that level; it is now printed at any level. And when Q could not be computed (a study with an infinite variance) the line read "0% to -infinity%"; both limits are now *
- Meta-analysis, the Harbord-Egger test (odds ratio, relative risk and proportion): with two or three studies a bias was printed (with "* to *" and "P = *" at two, an interval and P at three) while the Begg-Mazumdar and Egger tests report too few strata below four studies; it now prints * below four studies as they do, and likewise when every study has the same precision or the regression fits every study exactly (it printed "bias = 0.347403 (90% CI = 0.347403 to 0.347403) P < 0.0001" for twenty identical tables and a tenfold larger one with the same proportions)
- Meta-analysis, Begg-Mazumdar test with tied ranks: a Kendall's tau of exactly zero printed a P value below 1 (P = 0.8425 for a Peto odds ratio meta-analysis with tied variances) because the continuity correction was applied past zero; the correction now stops at zero and P = 1 (shown as P > 0.9999) is printed. The Kendall test of the agreement report shares the routine and is corrected in the same way
- Meta-analysis, Egger's test: when every study has the same precision (five correlations of the same sample size) a meaningless bias was printed ("bias = -1.833334E+015 (90% CI = -1.075830E+016 to 7.091634E+015) P = 0.6619"), and when the regression fits every study exactly (every proportion zero) "bias = 0 (90% CI = 0 to 0) P = *"; both cases now print * throughout
- Meta-analysis, Begg-Mazumdar test: the "(low power)" note after the P value, due with fewer than eleven studies and shown in the help's examples, was computed but never printed; it is printed again
- Proportion meta-analysis: the "Standardized effect" column of the weights table showed each study's proportion beside the variance of its Freeman-Tukey double arcsine transform; it now shows the transform, which is what the variance, the weights and the pooling use (as the correlation meta-analysis shows Fisher's z)
- Peto odds ratio meta-analysis: the "Variance" column of the standardized effect table printed V, the Peto weight (the inverse variance of the log odds ratio), which appeared again under "V" in the next table; it now prints the variance 1/V of the log odds ratio, as the other meta-analysis reports do (0.038016 for MRC-1 in the help example, where 26.304751 was printed)
- Peto odds ratio meta-analysis: the L'Abbe plot's dashed pooled line was drawn flat along the control axis, because the pooled odds ratio was never passed to the plot; it now receives the pooled Peto odds ratio
- Peto odds ratio meta-analysis: a stratum with an empty arm (no exposed subjects, or no controls), whose V is 0, was still counted for Cochran Q, so Q, its P and I-squared printed as asterisks and the I-squared interval as "0% to -infinity%". Such a stratum is now excluded and labelled "* (excluded)", as one with no events at all already was; the pooled odds ratio is unchanged
- Odds ratio meta-analysis (Mantel-Haenszel), also the stratified odds ratio of crosstabs and the Mantel-Haenszel test on 2 by 2 by k tables: the per-stratum exact conditional limits of a table with an empty cell were computed from the continuity-corrected, non-integer table (0.011613 to 78.288189 for the table 0, 1, 22, 20, whose exact limits are 0 to 37.227273). They are now those of the observed table, with a limit of 0 or infinity where a cell is empty (0 to infinity for a stratum with an empty arm); the odds ratio in that row is still the continuity-corrected one, labelled [CC], and its variance, recovered from the limits, prints as infinity. The pooled figures were unaffected
- Odds ratio meta-analysis (Mantel-Haenszel), and the Mantel-Haenszel test on 2 by 2 by k tables: Breslow-Day printed an asterisk when the pooled Mantel-Haenszel odds ratio was exactly 1, because the quadratic for the fitted cell then has no quadratic term and its formula divided by zero; the linear root is now taken (identical tables give 0, P > 0.9999)
- Incidence rate ratio meta-analysis: the exact conditional pooled rate ratio with its Fisher and mid-P limits and P values was computed from the case-control (hypergeometric) likelihood, taking the person-times as group sizes, instead of the binomial likelihood for person-time data that the single-table incidence rate comparison uses (help example data: 1.533524, 1.146171 to 2.044845 printed, where 1.495096, 1.128054 to 1.974067 is right)
- Incidence rate ratio and difference meta-analysis: I-squared and its interval were computed with the number of strata entered where Cochran Q and its degrees of freedom count the informative strata only, so with an uninformative stratum I-squared was too small (18.6% where 59.3% is right) and an interval was printed where the two informative strata give none
- Incidence rate ratio meta-analysis: a stratum with no events in the exposed group was given weight 0 and effect 0 yet counted in the degrees of freedom, the between studies variance and the random effects estimate; it is now uninformative, as a stratum with no events in the non-exposed group already was (Q on 1 df, P = 0.0531, where 2 df and P = 0.154 were printed; random effects 0.799555 where 0.816089). The fixed effects estimate is unchanged
- Incidence rate difference meta-analysis: an uninformative stratum (no events at all) printed 0 in the Variance column where its other cells print asterisks; both incidence rate reports now print asterisks for the standardized effect and variance of such a stratum
- Correlation meta-analysis: a sample size of exactly 3 was accepted although the variance of Fisher's z, 1/(n - 3), is infinite there, so the study printed an infinite variance, was silently left out of the Hedges-Olkin pooling but counted by Schmidt-Hunter, and every chart failed; n must now exceed 3. A correlation of exactly 1 or -1, whose Fisher z is infinite, blanked the Hedges-Olkin section and failed the charts; it is now refused too
- Correlation meta-analysis: the Schmidt-Hunter headings said "95% CI" and "95% Credibility interval" whatever confidence level was chosen, while the limits followed the chosen level; the headings now show the level
- Summary meta-analysis: a study with a blank confidence limit was pooled with a made-up limit (0 for a lower limit, 1 for the upper limit of a ratio), giving a false standard error: tiny, so that the study dominated the pooling (SE 0.056925 and 67% of the weight for an odds ratio of 1.1 with limits 0.8 to blank), or infinite, so that the study had no weight but still counted in the degrees of freedom, the between studies variance and the random effects result. A study with a blank limit is now left out, as one with a blank statistic already was, and the screen route refuses a selection with a blank limit, as it already did for the upper limit of a difference
- Summary meta-analysis: the "Standardized Effect" column printed the ratio itself beside the standard error of its logarithm; it now prints the log ratio, the effect on the scale of the standard error and the weights, as the other meta-analysis reports do (differences are unchanged)
- Peto odds ratio meta-analysis, the "Peto O-E vs. V plot": the reciprocal of each study's observed minus expected was plotted on the axis labelled Observed-Expected, and the corner-to-corner diagonal of the axis box was drawn. The plot now shows O-E against its variance V, both axes including the origin, with the line through the origin whose slope is the pooled log odds ratio (the sum of O-E over the sum of V), about which the studies scatter
- L'Abbe plot of the odds ratio and Peto odds ratio meta-analyses, and of the odds ratio analysis of stratified tables: the dashed pooled line was the straight line through the origin with slope equal to the pooled odds ratio, which is the locus of a constant relative risk. It is now the curve on which a study with that odds ratio lies whatever its control rate. The relative risk reports keep the straight line, which is right for them
- Kaplan-Meier: the hazard, log hazard and lognormal survival plots were not drawn for a group with a single death (every plotted value equal), and no plot but the survival plot was drawn for a group of one or two subjects; the message was the axis error or "Value was either too large or too small for an Int32" (or Decimal). A range of zero is now widened by a tenth of the value and the plots are drawn, and the hazard plot's axis includes 0, where its line starts (a widened axis that excluded it sent the first step off the plot); a plot with no point at all (the hazard of a group whose only subject died, the log hazard of a group with no death) says so instead of overflowing
- Scatter plot (text): a point whose cell lies on an axis line (a y value at the scale minimum, or an x value at the scale minimum) was silently left out, however many points shared the cell; the help example lost the baby of 125 oz with a 27% gain. The point is now drawn over the axis character
- Scatter plot (text): the eleventh and later points in one cell turned its X mark into Y, Z, [ and so on; ten or more points are marked X
- Histogram (text): a single value, or all values equal, gave "Index was outside the bounds of the array"; one bin of width 2 centred on the value is now drawn, with the count
- Histogram (text): the bars were scaled to the largest count while the ruler beneath them is labelled to the neat axis maximum, so a bar read off the ruler as a larger count than it held (33 drawn to the full width under a ruler ending at 35); the bars are now scaled as the ruler is
- Histogram (text): a mid-point label of five or more characters (values near 10000000.8) ran over the axis line column; the labels, bars and ruler now move right to make room
- Charts: the mapping from data values to the canvas was in single precision, so data whose magnitude dwarfs their range (10000000.1 to 10000000.9) collapsed onto one or two positions, the histogram drawing three bars of zero width and one of the full width; it is now in double precision. Every other chart's coordinates move by a twentieth of a pixel at most, usually far less
- Normal plot with expected normal order scores: a tied value's mid-rank was rounded to a whole rank (to the even neighbour), so a tie group took the score of the rank above or below it; it now takes the mean of the two neighbouring expected order statistics, as the normal scores transform does
- Bar chart drawn without the chart options control, which fills the marker types (the frequency bar chart, and a caller that gives none): the legend failed with a null reference, or the labels column was taken for a numeric series. Marker types are now made from the series descriptors when none are given
- Charts: a column with a single value, or all values equal, was refused with "Cannot create a suitable axis based on the specified data or scale values"; the message now says that no axis can be drawn for a range of zero because the values are all equal, or there is only one
- McNemar and exact (Liddell) test: with no pairs in cell b and some in cell c the exact confidence interval for R' was printed the wrong way round, as the true upper limit "to infinity" (10, 0, 5, 8 gave "1.091279 to infinity" for a point estimate of 0, and 6, 0, 12, 9 declared R' significantly different from unity with an interval that contained 1); it now reads 0 to 1.091279. The mirror case, no pairs in cell c, was right
- McNemar and exact (Liddell) test: when b = c the Yates' continuity corrected chi-square was 1/(b + c) instead of 0, because the correction took the zero difference to -1 before squaring (5, 7, 7, 5 printed 0.071429, P = 0.7893); it is now 0, P > 0.9999
- Sign test: with 1075 or more observations the exact cumulative probabilities gave way to "sample is too large for an exact calculation", because the sum started from 0.5^n, which underflows; the tail is now summed from its largest term downwards and is given for any sample size (1075 observations with 500 on one side: two sided P = 0.024, one sided P = 0.012, where before only the normal approximation was printed)
- Fisher's exact test (expanded): the A = 0 row of the table had its Lower Tail and Upper Tail columns transposed (the help example printed "0 1.000000000000000 0.030956848030019 0.030956848030019"); the row now reads 0.030956848030019, 0.030956848030019, 1.000000000000000 like the rows below it. The P values under the table were unaffected
- Fisher's exact test, and the 2 by 2 chi-square report that includes it: for a table too large for the hypergeometric distribution to be tabulated (about 250 per cell and above) the one sided P was printed without its tail label, the two sided P was found by reflecting the observed count about its expectation rather than by summing the tables no more probable than the observed one, and the mid-P lines read "One sided mid-not possible, use Monte Carlo". The P values are now formed from the log gamma function, with the same tail labels, two sided summation and mid-P values as for smaller tables (1020, 980, 980, 1020: one sided (upper tail) P = 0.1087, two sided (by summation) P = 0.2175, one sided mid-P = 0.1031). In the same report and the 2 by 2 chi-square report the expectation of A overflowed for very large tables (100000, 200000, 150000, 180000 printed 3,151.68 where it is 119,047.62), and its wrong value chose the tail for the one sided P
- Poisson rate confidence interval: a time at risk of zero was silently replaced by 1 and printed as the input ("Time spent at risk of event = 1", with the limits for one unit of time); it is now refused with a message. A confidence level of 0% or 100% gave the 95% limits labelled "Exact 0% confidence interval" or "Exact 100% ..."; the label now says 95%, the level the program falls back to, as the other exact routines do
- 2 by 2 chi-square, retrospective risk, exact confidence limits for a 2 by 2 odds ratio, and every other report with an exact conditional odds ratio block (Mantel-Haenszel, crosstabs, log-rank, compare two crude rates, the odds ratio and incidence rate ratio meta-analyses): the exact Fisher two sided P left out the table in the opposite tail that is exactly as probable as the observed one whenever the recurrence that builds the conditional distribution left its probability a rounding error larger, so the two sided P could equal the one sided P (0.0163 for the table 10, 0, 5, 5, where the Fisher's exact test block of the same report gives 0.0325) or fall short of it (0.0321 for 20, 30, 10, 40, where 0.0486 is right). A table whose probability is within one part in ten million of the observed one now counts as no more probable; the one sided P, the mid-P values and the limits were right and are unchanged
- Exact confidence limits for a 2 by 2 odds ratio, retrospective risk and number needed to treat: "Observed odds ratio = 0" (in number needed to treat, "Odds ratio of event in treated cf. controls = 0") was printed for a table with an empty row or column, where 0 x 5 over 0 x 5 is undefined; it now prints as missing (*). The 2 by 2 chi-square test refuses such a table before this line
- Exact conditional estimates on the log scale (used when a table is too large for the natural scale), the matched case-control polynomial: the leading coefficient of the binomial expansion was log(c) x log(n) where n x log(c) was meant. No operation uses that data type, so no report changes
- Chi-square 2 by k with trend: the root of the trend chi-square was printed with its sign under the label |Chi| (|Chi| = -2.68193 for a falling trend); the absolute value is now printed, as the label says and as the total chi-square line does
- Chi-square 2 by k with trend: with two rows the "Remaining Chi2 (non-linearity)" line was printed on 0 degrees of freedom with a rounding residue for its value (-1.776357E-015 (0 DF) P = *), and with more rows a trend that accounts for the whole chi-square printed a residue (5.329071E-015) instead of 0. The line is now left out with two rows, where the trend chi-square is the total, and an exact zero prints as 0
- Chi-square 2 by k (all three forms): a table with a single row was accepted and gave a report with 0 and -1 degrees of freedom and asterisks; it is now refused with a message asking for at least two rows
- Chi-square 2 by 2, case-control study: the Fisher's exact test block was appended after the odds ratio analysis whenever the expected values were small or n was below 20, repeating the exact P values that the odds ratio block already gives, because the flag that marks the exact analysis as done was set when the conditional likelihood routine failed rather than when it succeeded (so on a failure nothing exact would have been shown). The block is now appended only when that routine fails
- Crosstabs with a third classifier, the generalised Cochran-Mantel-Haenszel tests: scores that were all equal for either classifier (2, 2, 2, 2, say) hung the program in the check that was meant to refuse them, so the run never finished. Such scores leave the statistics that use them undefined (a zero covariance) and those lines now print "*": with equal column-classifier scores the ordinal association and the nominal rows vs. ordinal columns statistics, with equal row-classifier scores the ordinal association statistic; the nominal association statistic does not depend on the scores and is unchanged
- Crosstabs with a third classifier that has a single category (or whose other categories are all missing): the run ended in the error "Cannot find parameter 'doExact'", because the options of the unstratified analysis (exact test, percentages, expected counts, cell chi-square, trend scores, Monte Carlo) were asked only when no third classifier had been selected at all. They are now asked whenever the table turns out not to be stratified, and such a run gives the ordinary two-way report
- Crosstabs with a third classifier, the scores grid: when the grid was shown again with the scores used before and the two classifiers had different numbers of categories, the column classifier's previous scores were replaced by 1, 2, 3, ... (screen route only)
- Woolf's test with "Show intermediates": each table's interval was labelled "Approximate 0% CI for log odds ratio" whatever the confidence level asked for (the limits themselves were right); the label now gives the level
- Woolf's test from worksheet columns: a confidence level of 100% was accepted and printed zero-width intervals ("Approximate 100% CI for mean log odds ratio = -0.716211 to -0.716211"); it now falls back to 95%, as the test from tables typed on screen already did (worksheet route only)
- Woolf's test with "Show intermediates": a table with a zero column total printed "*" for its uncorrected and Yates' corrected chi-square with no explanation; the report now says "CHI-SQUARE NOT COMPUTABLE: A COLUMN TOTAL IS ZERO" under those lines
- Two independent proportions: the exact two sided (mid) P was printed as "> 0.9999" when the observed table was the most probable one (0 of 1 v 1 of 1, or two equal proportions), because the scan of the other tail ran through the observed table to the far end; it now stops at the observed table (0 of 1 v 1 of 1 gives 0.5). The two sided convention itself is unchanged
- Single proportion and two independent proportions: a number responding larger than its total was silently exchanged with the total, and the single proportion report then echoed the numbers as entered above the results for the exchanged pair. Both now refuse the entry with a message
- Paired proportions: with 1,075 or more discordant pairs, where the exact binomial gives way to the normal approximation, the "Approximate two sided" and "Approximate one sided" lines were printed with no P values; they now give the P values of the printed z
- Sign test, single proportion and paired proportions: the counts were accepted as decimals and used inconsistently (rounded for the P values, taken as typed for the proportion and its limits); they are now whole-number entries
- Screening test errors: n below 1 (a case rate above 1 in 1) was accepted and negative probabilities printed, and n = 0 gave an infinite case rate; n must now be at least 1. A sensitivity or 1 - specificity of exactly 0 or 1, which the entry allowed, was refused as invalid data; both are now accepted (a false positive or false negative probability that is then 0 / 0 prints as an asterisk)
- Diagnostic test: a likelihood ratio that is 0 (no diseased subject with that result) or infinite (no disease-free subject with it), and an observed odds ratio that is 0 or infinite, were printed as asterisks beside limits and a conditional maximum likelihood estimate that print 0 or infinity; they now print 0 or infinity
- Number needed to treat: the "rounded up" NNT of a whole number was the next whole number (5 for an NNT of 4) and could differ between two lines of one report by floating-point noise; an infinite NNT rounded up to -2147483648 and an undefined one to 1; both lines now agree (infinity and an asterisk respectively). The relative risk reduction printed 0 when no control had the event (it is minus infinity when the treated have events and undefined when neither group has any), and with no events in either group an NNT [odds ratio] was computed from an undefined odds ratio and its missing limit; an NNT that depends on an undefined or infinite relative measure now prints as an asterisk. An expected risk entered as 1 was taken as 100%; 1 to 100 are now read as percentages (1 is 1%, and the report says "(from percentage)")
- Risk (prospective): with the population exposure entered at the prompt, the confidence interval for the population attributable risk still used Walter's variance, which is for an exposure estimated from the cohort; it is now carried from the Koopman limits of the risk ratio through the attributable risk formula, and the report labels the exposure "(as entered)" and the interval accordingly. With the exposure estimated from the cohort nothing changes
- Compare two crude rates: a decimal number of cases was accepted, and the conditional maximum likelihood part of the report then analysed different (rounded) counts from the first part with no warning; with that analysis ticked, whole numbers of cases are now required. The exact confidence interval for the rate ratio was printed only when the conditional analysis was ticked; it is now printed either way
- Confidence limits for a ratio of two proportions by Koopman's method (the likelihood ratios of the diagnostic test and likelihood ratios reports, the relative risks of number needed to treat and prospective risk, the stratum relative risks of the relative risk meta-analysis with the exact option, and the rate ratios of the standardized rate comparison with the binomial option): when every subject of a group had the event the routine added 0.5 to that group's size before solving for the limits, and gave 0 to infinity when both groups were full, so the limits were not Koopman's for those data while the point estimate was (6 of 10 treated against 10 of 10 controls: relative risk 0.6 with limits 0.325528 to 1.010062, which reach 1, where Koopman's are 0.312674 to 0.907317; 8 of 8 against 9 of 9: limits 0 to infinity where they are 0.675592 to 1.426829). The score equation is now solved with the counts as given, in the form that stays finite where a constrained estimate is 1, and the limits are the same whichever group is called the numerator
- The same limits: the search stopped when the score statistic was within a ten-millionth of its critical value rather than when the limit itself was resolved, so a wide limit was accurate to about seven significant figures (311.581715 for the upper limit of the first likelihood ratio in the help example, where 311.581703 is right) and a number needed to treat derived from a relative risk limit could be out in its sixth decimal. The limit is now refined until it is resolved
- Retrospective (odds ratio) and prospective (relative risk) risk, the approximate power line: the Fisher-adjusted power is found by bisection in beta, and the tolerance was a proportion of the smaller of the unexposed proportion and its complement, so with no cases or no controls in the unexposed column (b = 0 or d = 0) the tolerance was zero, the search never ended and the uncorrected normal-approximation power was printed in its place (90.65% for the table 10, 0, 5, 5 where the Fisher-adjusted power is 58.86%, which the same report prints for the mirror table 0, 10, 5, 5); whether a given zero-cell table showed the fault depended on rounding, since the search could still stop on an exact zero. The tolerance is now absolute and small
- The same power line: the tolerance was also loose enough to move the second decimal printed (99.38% for the help example's table at an 80% confidence level, where the root of the equation is 99.385%, printed 99.39%)
- Direct standardization: with no events at all, or with every stratum rate equal to 1, the standard error and the confidence limits of the adjusted rate printed as "infinity" and "-infinity" (the binomial model's standard error as "*"), because a zero variance was treated as missing; they now print a zero standard error and limits equal to the adjusted rate, and the Dobson interval, which needs at least one event, prints as missing instead of "-infinity to -infinity". Both the worksheet and the screen data routes
- Direct standardization: the message refusing a stratum with more events than person-time said the opposite of the check ("Number of events must be greater then person-time"); it now says that the number of events must not exceed the person-time (the worksheet route, the screen data route and the screen form's own check)
- Direct standardization, worksheet route: a stratum with zero person-time was accepted, and its rate, the adjusted rate and the intervals printed as asterisks and infinities; it is now refused with "Person-time must be greater than zero", as the screen data form already did
- Indirect standardization and SMR, the Screen Data form: could not run at all ("Cannot find parameter 'rates'"), because its two-column grid reached the calculation under a name the calculation did not read; it now runs and prints the report the worksheet route prints. The grid is checked for missing values, negative values and both columns before the run
- Indirect standardization and SMR (the label column), direct standardization, and standardize and compare two rates (every further column), worksheet route: the dialog's check that a further column is the same length as the first named a parameter that does not exist, so a column of any length was accepted, and a label column shorter than the data then ended in an error (index out of range). The lengths are now checked against the first column selected, and a label column that is still shorter, however it arrives, gets the default label for the rows it does not cover
- Indirect standardization and SMR: the number of observed events accepted a fraction, which the SMR and its interval used as it was while the two probability lines used it rounded to a whole number (14.5 gave "SMR = 3.224658" beside "Probability of observing 14 or more deaths"); it is now asked for as a whole number of zero or more, on both routes
- Standardize and compare two rates, binomial model: the chart's "Standardized" row showed the Poisson model's confidence limits of the standardized rate ratio (1.91 to 2.81 for the help example under the binomial option) while the report printed the binomial model's (1.92 to 2.79); the chart now shows the limits the report prints
- Sample size for an unpaired t test with a fractional number of controls per experimental subject (0.5, 1.3, 1.7): the controls were rounded down and the degrees of freedom and the power search used the fractional number, so the report gave a design (25 subjects and 12 controls, "Degrees of freedom = 35.5") whose power is below the power asked for, and a ratio below 1/n gave "0 controls". The controls are now rounded up to a whole number, the degrees of freedom are those of the whole-number design, and the size is the smallest number of subjects at which that design reaches the power: 25 subjects and 13 controls with 36 degrees of freedom for the case above. With a whole number of controls per subject nothing changes
- Sample size for paired and unpaired t tests and for a correlation: an alpha of 100% (or below 0.0001%) reset the power to 5% instead of alpha to 5%, so the report read "Alpha = 1, Power = 0.05" and gave 2 pairs or subjects (34 pairs, 123 subjects per group and 47 subjects are the sizes for the intended 5%); an alpha of 0 gave "Alpha = 0" with 3 pairs in the paired t test and 19 subjects per group in the unpaired t test, and an error in the correlation routine, and is now reset to 5% too
- Sample size for a paired or unpaired t test, the note printed when power is low: the upper bound on the true power, power + alpha/2, could be exceeded when the smallest size of 2 is reported, because that size's power is exact (0.573 with two pairs where the note said "no greater than 0.45"); the bounds now include the power the reported size achieves. In every sample size report the bound is capped at 1 ("no greater than 1.05" for a survival study with alpha 50%)
- Sample size for a matched case-control study: the "Reduction in sample size, relative to paired design" was the ratio of the two sizes rounded to the nearest whole number, while the sizes reported are rounded up, so it did not agree with the reports (0.654481 for 555 and 849 cases, which are in the ratio 0.653710; 0.714286 where the reports say 5 and 8 cases). The help example (108 and 180) is unchanged. Zero controls per case reported a sample size of 1, a probability of exposure of 0 or 1 printed "NaN", an odds ratio of 1 printed an infinite size and more than 1000 controls per case crashed; each is now refused with a message, as is a correlation that no case-control table can have (this ended in "Invalid data")
- Sample size for a correlation: equal coefficients under the two hypotheses printed an infinite sample size, and a null coefficient of 1 was accepted and gave a sample size of 4 (Fisher's z is infinite there); both are refused with a message, as an out-of-range coefficient now is
- Sample size for a paired cohort study: an experimental event rate of 1 or more (entered directly, or as a relative risk times the control rate that reaches 1) was refused with a message blaming the correlation, and equal rates ended in "Invalid data". A rate of 0 or 1 in either group, equal rates and a correlation outside -1 to 1 are now refused with messages that name the input. The message caption read "Comparision"
- Sample size for independent case-control and cohort studies: zero controls per case (which the dialog allows) and equal probabilities in the two groups (an odds ratio or relative risk of 1, or a control probability of 0) ended in "Invalid data" with no explanation; each now says which input is at fault
- Sample size for an independent cohort study: the second option was labelled "Odds Ratio" but asks for and uses the relative risk of events between subjects and controls; it is now labelled "Relative Risk"
- Sample size for a population survey: a rate outside 0 to 100% was accepted and a negative sample size printed (-1497 for 150%), and 0% or 100% printed 1; the rate must now lie between 0% and 100%
- Sample size for survival analysis with an accrual time of 0: the report printed the small value the calculation substituted ("accrual time for recruitment = 0.00144") instead of the 0 entered; the calculation now takes every subject as followed for the whole study and prints 0. The sizes are unchanged
- Block randomization: the order of the treatments within a block was not uniform. Each place in a block was given a whole-number key drawn with replacement and the block was then sorted on the keys, so tied keys kept the pattern order A, B, ... and the earlier treatment letters tended to come first: with blocks of two the first subject of each pair received A about seven times in ten. Each block is now shuffled so that every order is equally likely. The allocation printed for a given seed therefore changes
- Block randomization: a fixed block size that does not divide the number of subjects ended in an internal error (an index outside the array) instead of the warning that the final block will be smaller; ten subjects in blocks of four now give blocks of four, four and two with the warning
- Block randomization: with random block sizes the "Block size:" line of the report was blank; it now reads "random between 4 and 8" (for two treatments)
- Block randomization: fewer than four subjects were silently raised to four; two subjects in two treatments are now a single block of two, and fewer than two subjects are refused
- Random allocation into two independent groups: an odd number of subjects was accepted (the evenness test always passed) and one subject was then never allocated, with no message; an odd number is now refused with a message saying the number must be even
- Random allocation into two independent groups, and randomising a number series from x to y: the shuffle swapped each position with a position drawn from the whole series rather than from the positions not yet fixed, which is the well-known biased variant of the Fisher-Yates shuffle, so the possible allocations were not equally likely (for four subjects the six possible intervention groups had probabilities from 0.145 to 0.188 instead of 1/6; the series routine ran the loop three times, which left a much smaller bias (below 0.3% for series of up to eight numbers, growing with the length of the series)). Both now use the Fisher-Yates shuffle, under which every allocation and every order is equally likely. The allocation and series printed for a given seed therefore change
- Randomise a number series from x to y: a series starting at 0 printed a blank position label for the first row; and negative limits, or 0 to 0, were refused with a bare "Invalid data" although the help says only that the user defines the beginning and end points. Any whole-number limits are now accepted
- Random allocation guided by group preference: a capacity or a preference that was not a whole number was silently truncated (a capacity of 2.9 counted as 2, a preference of 1.7 as 1), and a negative capacity was accepted and reduced the total capacity that the number of subjects is checked against. Both are now refused with a message naming the row
- Binomial distribution (the distributions calculator and the workbook functions BINOMIAL and BINOMIALP): the probabilities were summed from exponentials of log-gamma differences, accurate only to about n x 1e-16, so the last one to three of the fifteen figures shown were noise (0.246093750000001 for 5 successes in 10 trials at p = 0.5, where 252/1024 is exactly 0.24609375; 0.508919505573399 for 1000 or fewer in 2000, where it is 0.508919505572927), and the probability of r or more successes was formed as 1 - P(r or fewer) + P(r), so a small upper tail was wrong (0.00000000000091 for 20 of 20 at p = 0.25, where 0.25^20 = 0.000000000000909; 0.000000000000014 for 50 of 50 at p = 0.1, where it is 1E-50) and a moderate one off in its sixth figure (0.000000000135845 for 600 or more of 1000 at p = 0.5, where it is 0.000000000136423). Each probability is now taken relative to that of the most probable count, and each tail is summed as itself, so all three agree with the exact values to the figures shown. The same routine serves the confidence intervals of quantiles, whose printed figures do not change
- Binomial distribution: a probability of success of 0 or 1 printed "error" for the point and upper tail probabilities and 0 for the lower tail, where all three are 1 (5 successes in 5 trials at p = 1); the three probabilities are now each 0 or 1 as the count requires
- Normal distribution: z for a small upper tail or two sided P was found from the lower tail 1 - P formed in double precision, so it lost figures for a P below about 1e-5, the more the smaller the P (7.65073090515564 for an upper tail of 1e-14, where z is 7.65062809293527; 4.75342430881709 for 1e-6, where it is 4.7534243088229); the typed tail is now inverted itself, by symmetry (1.95996398454005 for 0.025 is unchanged)
- Normal distribution: the upper tail of z was formed as 1 minus the lower tail, so for z of 8 it printed 6.661338E-016 (the tail is 6.22096057427178E-16) and for z of 9 or more it printed 0; it is now the lower tail of -z. A tail below 1E-15 printed as the raw double (1.1285884059538324E-19); it prints to 15 significant figures
- Every value typed into a box, in the distributions calculator and elsewhere, was rounded to 14 decimal places on reading, so a P below 5E-15 became 0 (a lower tail of 1E-20 gave "error" where z is -9.26234008979841, the help's own validation case), a z typed to 15 decimal places was tidied (0.674489750196082 became 0.67448975019608 and its tails 0.250000000000001 and 0.749999999999999), and the two sided P of the normal and Student t calculators, formed from the displayed tail read back, could be off in its fourteenth figure (0.90179035707396 for z = 0.1234, where it is 0.901790357073971). Values are now read as typed and the two sided P is twice the smaller tail itself
- Distributions calculator: a value shown to 15 places was rounded twice, to 15 significant digits and then to 15 places, so its last figure could be off by one (the upper tail of z = 1.96 printed 0.024997895148221 where the tail 0.024997895148220484 rounds to 0.02499789514822, which the calculator printed for the same tail of z = -1.96); it is rounded once
- Chi-square distribution: the chi-square for a small upper tail P was found from the lower tail 1 - P formed in double precision, so it lost figures (25.2638207260669 for an upper tail of 5e-7 with 1 degree of freedom, where it is 25.2638207259082; 62.9454574850416 for 1e-9 with 10, where it is 62.9454574205586), and an upper tail below 5E-15 gave "error"; the typed tail is now solved for itself (1E-20 with 5 degrees of freedom gives 103.428977237758)
- Poisson distribution: the report line of the inverse labelled the two tail probabilities the wrong way round ("fewer" for the probability of n or more events and "more" for n or fewer), unlike the boxes; the labels are swapped
- Poisson distribution: the inverse for 0 events silently solved for 1 event (the count below 1 was replaced by 1 as degrees of freedom are); the mean at which 0 or fewer events has probability P is now given as -ln P (2.99573227355399 for P = 0.05), and the inverse for 0 or more events, whose probability is 1 whatever the mean, is refused
- Kendall's tau distribution: the range of tau was not checked when tau was typed (the test read a variable that was never set), an S of 0 or below typed directly was replaced by 1, and a sample size of 1 was accepted; whichever box is filled, the sample size must now be at least 2 and S within the n(n - 1)/2 pairs (tau within -1 to 1), otherwise "error"
- Poisson distribution: the cumulative probabilities were accurate to about 13 places while the distributions calculator shows 15 (the probability of 14 or more events with a mean of 8 printed as 0.034180701793823 where 0.034180701793819 is right), because each term was formed by recursion from the one before, and the inverse means inherited the error (the mean at which 100 or more events has a probability of 0.025 printed as 81.3639912509248 for 81.3639912509231). Each term is now formed on its own, the smaller tail is summed and the larger taken as its complement, and the tails agree with exact arithmetic to the last place. The same routine serves the workbook's Poisson functions and the exact Poisson P values of the rate reports, whose printed figures do not change
- Distributions calculator, Kendall's tau: inverting an upper tail probability whose answer is a score of 0, 1 or 2 gave an error (P = 0.5 with 10 pairs, where a score of 1 has exactly half the orderings above it; P = 0.5 with 4 or 20 pairs, where the score is 0), because the search stopped at 3. Above 50 pairs, where an Edgeworth series stands in for the exact distribution, the search could also stop at a score of the wrong parity (307 for the 2.5% point with 60 pairs, where scores are even and 306 is the largest with an upper tail of at least 0.025). The same search sets the limits of the nonparametric regression slope, which could not be calculated at a confidence level low enough for the score to fall below 3, and for more than 50 pairs could be one ordered slope too wide at each end
- Distributions calculator, Student t and F: the tail area for a t near zero (an F near zero) lost figures, because the complement of the point at which the incomplete beta function is evaluated was formed as 1 minus a number rounded next to 1: P(t > 0.0001) on 30 degrees of freedom printed as 0.499960436779935 where 0.499960436781579 is right, and a t below about 1e-8 gave exactly 0.5. The point and its complement are now each formed directly
- Studentized range, and the Tukey and Newman-Keuls critical values and P values: the series routine was used from five residual degrees of freedom, where in the far tail with many means it is accurate only to five or six figures (the 99.9% point of 8 means on 8 degrees of freedom printed as 10.6318423 where 10.6318175 is right, the 99% point of 10 means on 5 degrees of freedom as 10.2392811 for 10.239256). The direct numerical integration introduced in 5.0.5 for fewer than five degrees of freedom is now used below eight degrees of freedom and below twice the number of means, where it agrees with independent quadrature to about ten decimals; no P value changes at four places (R's ptukey and qtukey differ from the program there in the sixth or seventh figure). A Tukey or Newman-Keuls report with k groups and fewer than 2k residual degrees of freedom takes about k(k - 1)/2 x 0.05 s longer
- Forest (Cochrane) plot: on a linear axis (a summary statistic whose name does not contain "ratio", such as a risk difference or a mean difference) the axis started at the smallest positive value, so negative estimates and lower limits were clipped to the left edge with arrows, and when every value was negative the chart was not drawn at all ("Value was either too large or too small for a Decimal"). The axis now spans all the values, and the line of no effect at zero is drawn when the values reach it. Ratio (logarithmic) plots are unchanged
- Forest (Cochrane) plot: a blank lower limit on a ratio (logarithmic) axis was labelled "-infinity"; it is now labelled 0, the lower bound of a ratio. The arrow to the edge of the axis is drawn as before, and on a linear axis the label stays "-infinity"
- Control chart with user-specified limits: the lower control line was drawn at the mean minus three standard deviations of the data while labelled with the lower control limit that was entered (for the help example's data with a lower control limit of 21 entered in the chart options, the red line sat at 21.451, the mean minus three SD); it is now drawn at the entered limit, as the other three lines already were
- Control chart: a mean and SD entered in the chart options were replaced by the mean and SD of the first k observations when the first k observations ("Use the first k observations to calculate the statistics above") had been chosen on an earlier visit to the options, and the chart was captioned "On first k points:"; the entered mean and SD now stand, captioned "External:", whatever number of observations was chosen before them
- Control chart options: once the first k observations had been chosen, the list of observations to use ran from k down to 3, so all of the observations could not be chosen again without drawing the chart afresh; the list now always runs from the number of observations plotted
- Charts with a date axis (a control chart or x-y plot whose sequence values are dates): a span of hours was labelled at each hour, and a span of 1 to 15 days at each day, with the full date and time ("19/01/1999 00:00:00") where the other spans use the short date or time format set in Windows, as the help says; those labels now read "06:00" and "19/01/1999"
- Population pyramid: the chart was not drawn ("Object reference not set to an instance of an object") when the group labels were skipped, as the prompt offers, when the last label was blank, or when a count was blank (the row is left out of the chart, which then had one label too many). The labels now go with the rows that are drawn, a blank label reads "group n" for the row's position in the data as a blank label in the middle already did, and skipping the labels draws the bars unlabelled
- Population pyramid: counts that are all zero ended in the error "Cannot create a suitable axis based on the specified data or scale values" (there is no axis scale for 0 to 0); they now draw an empty pyramid with "Scale maximum = 1"
- Box and whisker plot (graphical, either orientation): when the interquartile range was zero (most values tied, so that the quartiles coincide) a value beyond the fences was not drawn at all: the fence coincides with the box edge, the whisker was gated only when the fence lay strictly outside the box, so the whisker ended at the box with an end bracket as if it reached the extreme and the outlier loops were skipped (1, 1, 1, 1, 1, 1, 1, 5 plotted no 5, though the axis was scaled to it). A fence in use now gates the whisker whenever a value lies beyond it, so the 5 is drawn as an outlier. The same test also gated on a fence that was not in use: with the mean and standard deviation, standard error or confidence interval box and a fence switched off in the chart options, the unused fence was set to zero, so data straddling zero with a box edge above zero had the values below zero drawn as outliers beyond a fence the plot did not have (reachable only through the chart options dialog); a fence not in use no longer gates
- Box and whisker plot (text): the inner fence (1.5 interquartile ranges, 1.96 standard deviations) was calculated and named in the axis label but not drawn: a value beyond it only was drawn inside the whisker. As in the graphical plot, the whisker now ends with a bar at the innermost fence in use that a value lies beyond, and the values beyond are marked "o" (beyond the inner fence) or "." (beyond the outer fence); the zero interquartile range and unused fence cases above are fixed here too
- Box and whisker plot (text): the "[" of the box and the "<" of the upper whisker were written one column to the left of the lower quartile and maximum columns (the ">" and "]" were on the minimum and upper quartile columns); every mark now sits on its own column, and the median's asterisk is written last so that it shows when the median shares a column with a quartile
- Box and whisker plot (text): the first column selected was listed at the bottom; it is now at the top, as in the graphical plot
- Meta-analysis, every method: the Begg-Mazumdar bias line printed "Kendall's -0.428571" without saying what the figure was; it now reads "Kendall's tau = -0.428571", as the help does
- Effect size meta-analysis (weighted mean difference) and incidence rate difference and ratio meta-analysis: "Cohran Q" is now "Cochran Q"
- Summary meta-analysis: the fixed effects test line read "Z (test test Odds Ratio differs from 1)" with the word doubled. In that report and in the Mantel-Haenszel, Peto, relative risk, risk difference, proportion and incidence rate meta-analyses, the I-squared of the "(inconsistency)" line was marked up as a subscript (I₂); it is now the superscript I² that the effect size and correlation reports and the help print
- Fisher's exact test, the expanded report: "Expectation of A" was printed unrounded ("2.380952380952381"); it is now rounded to the display precision, as in the standard report
- Screening test errors: the overall case rate per ten thousand was printed unrounded ("3333.333333333333" for a sample of 3)
- Diagnostic test analysis (and the ROC cut-off report): the braces around "{change = 17%}" after each predictive value were lost, because the rich-text renderer reads a brace as a control character; the templates now write them as character codes, and the double space before them is gone
- Woolf's test: "Number of Tables" in the first block is now "Number of tables", as in the second
- Standardized mortality ratio: the total of the expected deaths was printed unrounded ("144.266059288838")
- Sample size for a matched case-control study: the reduction in sample size relative to a paired design was printed unrounded ("0.6544811320754716")
- Sample size (independent and matched case-control, independent and paired cohort, t tests, survival): the note printed when power is low gave its bounds unrounded ("no less than 0.15000000000000002 and no greater than 0.17500000000000002"), read "NB:Assumptions" and "low.  However", and for the paired cohort study said "cases" where it counts pairs
- Sample size for t tests: the degrees of freedom were printed unrounded ("502.90000000000003"), and the unpaired report had two spaces in "123  experimental subjects"
- Two independent proportions: the exact two sided mid-P is now twice the smaller one sided mid-P, the central convention that the Fisher exact test report already uses, so the two reports agree for the same table (0.0049 for the help example, where the proportions report printed 0.0044). It had added the observed tail's mid-P to the opposite tail summed up to the last table no more probable than the observed one, a rule with no reference that only symmetric tables reconciled with the Fisher report
- Expanded Fisher exact test: the table of probabilities is printed to 14 decimal places. The 15th place was not reliable in tables larger than the help example, the cumulative columns being running sums of the individual probabilities
- The F and Student's t tail areas, the exact binomial probabilities and every calculation that uses the incomplete beta ratio: the log of the complete beta function was formed as the difference of three log-gamma values, which loses figures when the degrees of freedom or the counts are large (at 100,000 degrees of freedom the F tail was right to 11 figures, at 100 million to 8; a binomial tail for a million trials to 10). It is now computed from the Stirling forms with their correction terms, so that it agrees with independent references to all 16 figures; the F tail at those degrees of freedom is now right to 12 to 14 figures and the binomial tails to 13 to 15. No P value printed to four places changes
- Every report: a rounded value of 1000 or more was printed with thousands separators (Total Chi² = 1,250,000; Cochran Q = 1,553.004499) while the raw counts beside it, the worksheet and the calculator have none; separators are no longer printed, nor in the number of Monte Carlo samples or the units of person time. A value above 100,000,000 was printed in exponent form (a population estimate of 1000000000 as 1.000000E+009); values up to 1e15, the largest a double holds exactly as a whole number, are printed in full. A negative zero is printed as 0
- Meta-analysis with a single stratum: Cochran Q, and the Breslow-Day statistic of the Mantel-Haenszel analysis, are 0; they printed the rounding residue of one squared deviation from its own mean (4.412006E-032). With two or three studies the bias indicator lines printed placeholders (Begg-Mazumdar: Kendall's tau = <too few strata>  P = *; Egger: bias = * (90% CI = * to *)  P = *); one line now says that bias indicators need more than three studies with an estimate. With two studies the confidence interval for I² printed as *% to *%; the exact interval, from the non-central chi-square distribution on one degree of freedom, is now given (the test-based interval, whose standard error needs three studies, is still withheld)
- 2 by k chi-square without the test for linear trend: the table had a Score column (1 to k) although no scores are used
- Distributions calculator, Poisson: a mean of 0 was refused as an error. It is the degenerate distribution with all its probability at 0 events, so for 0 events the three probabilities are 1, and for any other number of events 0 (that number, or more) and 1 (that number or fewer)
- F distribution: an F near the largest number a double holds gave an undefined upper tail, because the product of the numerator degrees of freedom and F overflowed while F itself did not (PDF.fvalp of 1e308 on 5 and 10 degrees of freedom); the tail is 0. The two arguments of the incomplete beta ratio are now formed from the ratio dfn F / dfd
- Names and labels: the number needed to treat operation was listed as "Nunber needed to treat", the binomial random numbers operation as "Random numbers: uniform a to b", the logistic one as "Random numbers: Logit" and the diagnostic test as "Dignostic test performance analysis" (the random numbers names now all capitalise the distribution); the histogram options dialog offered "Freedman-Daconis" for the Freedman-Diaconis rule; an error bar plot drawn from a named series was titled "Error bar plot plot from ..."; the simple linear regression report printed r2, with a subscript, for r²
- Test workbook: the trial label "Kottkle" in the Meta-analysis worksheet is Kottke, as the help's effect size example and the source have it

##[v5.0.5] 2026-09-23

Version 5.0.4 was built and signed but not released; everything under it is in 5.0.5, together with the fixes from two further independent audits (analysis of variance; parametric, nonparametric and descriptive methods) made the same night.

### Fixed
- Latin square: the operation listed its report twice, so the analysis appeared twice, and the sums of squares, mean squares and F ratios were printed unrounded
- Latin square: the row, column and treatment codes were shifted by the smallest code among the first n rows only and then used as array indexes, so any row order in which the first n rows did not hold each factor's smallest code, or codes that were not consecutive integers, gave negative sums of squares, "P = *" or a crash. The codes are now ranked to 1..n whatever they are and wherever they fall. A layout that is not a Latin square (a row and column combination missing or repeated, or a treatment not once in every row and once in every column), a 2 by 2 square, or non-numeric codes are refused with a message
- Crossover: the treatment-period interaction block (sum 1 - sum 2, its SE and t) was printed unrounded, and "diff 1 - diff 2" had a stray double space
- Crossover: a missing value in a baseline column was not treated as missing, so that subject's period means became enormous and every test was wrong. Such a subject is now left out, as one with a missing drug or placebo value already was, and the report says how many subjects were left out
- Two way ANOVA with replicates: a missing repeat observation was replaced by the mean of the others in its cell, as the help says, but the residual and total degrees of freedom were not reduced, so the residual mean square was too small and all three F ratios too large. The degrees of freedom are now reduced by the number of substitutions, and the warning says so
- Tukey multiple comparisons: |q*| was printed as an asterisk with four or more groups, because the routine that bracketed its root used (k - 1)/(2k) where the number of pairwise comparisons k(k - 1)/2 was meant. It is now taken as the Studentized range point divided by root 2, which is its value for the equal correlations that routine was given, and the bracketing is corrected as well
- Tukey, Scheffe and Dunnett after a two way ANOVA (the follow-on the two way topic offers): the two way residual mean square was used with the one way residual degrees of freedom, which are larger, so the critical values and P values were too small; after a replicated two way the standard errors also took the number of blocks for the number of observations per treatment. All five methods now take the residual degrees of freedom and the observations per treatment from the analysis they follow
- Tukey and Scheffe crashed (an exception while sorting the contrasts) when the within groups mean square was zero with three or more groups; they now report the contrasts with an infinite statistic and P < 0.0001, as Bonferroni and Dunnett already did and Newman-Keuls now does too. All three refuse a design with no residual degrees of freedom (one observation per group) instead of printing asterisks
- Newman-Keuls: the summary of significant contrasts counted a pair of means as different when its own P value was below the level, even though a wider range of ordered means containing the pair was not significant, contradicting the "stop" marker and the step-down rule. The summary now applies the rule, and since the Newman-Keuls P values are not in order, its single "stop" marker is replaced by "not tested" on every pair inside a wider range that is not significant; the P values are printed as before
- Studentized range: with two means the quantile and probability now come exactly from Student's t, and with three or more means and fewer than five residual degrees of freedom from direct numerical integration. The series routine was accurate only to two or three decimals there (22.56 printed for the 99% point of four means at two residual degrees of freedom, where 22.29 is right), which affected Tukey and Newman-Keuls on very small designs
- Dunnett multiple comparisons: the critical value and the P values were accurate only to about four significant figures (2.452195 where 2.452127 is right, for three treatments and 36 residual degrees of freedom; P = 0.0005 where it is 0.0004), because the integration over the residual standard deviation cut off five millionths of its distribution at each end; the cut-off is now a ten-thousand-millionth. Above 360 residual degrees of freedom the P values also switched to a known-variance approximation while the critical value did not until 3600, so a contrast could be called significant while its own interval included zero; both now use the exact integral up to ten million degrees of freedom. The values agree with direct numerical integration to seven figures throughout, the integration being finer below five degrees of freedom. The method is now available from two residual degrees of freedom (it needed four), and refusing it says why
- Squared ranks equality of variance test with three or more samples: the pairwise contrasts were printed whenever the overall P was below 0.95, that is almost always, instead of when the overall test rejected at the chosen level
- Bartlett's test formed the group variances from raw sums of squares and lost figures when the values were large compared with their spread (0.505718 for 0.343929 with values near 100,000,000); the variances are now formed about the group means, as Levene's and Welch's already were
- One way analysis of variance: the within groups sum of squares is accumulated from the deviations about the group means rather than taken as the total less the between groups sum, which loses figures when the groups account for nearly all of the variation; the pooled variance used by the multiple comparison methods is found the same way
- Bonferroni: the "critical P for k comparisons" line always divided 0.05 by k whatever confidence level was chosen; it now divides 1 minus the chosen level
- Nested ANOVA: a subgroup with no observations gave a report with empty cells; it is now refused with a message
- Messages: the equality of variance tests said "zero length group" for a group with one observation, and Dunnett said "Fault in calculation" for too few degrees of freedom
- Two way ANOVA with replicates: a design with more treatments than blocks failed with an index error before the table was printed, and one with more blocks than treatments passed the comparison methods an extra, empty treatment (Tukey, Scheffe and Dunnett then failed, Newman-Keuls refused and Bonferroni counted three groups): the frame kept for the comparisons now has one column per treatment
- Two way ANOVA with replicates: the multiple comparisons that follow took each treatment's size as blocks times repeats even when repeat observations were missing, so the substituted values counted as observations and the standard errors were too small (0.5774 where 0.7071 is right, in a two block, two treatment design with two of twelve observations missing) and the intervals too narrow. The methods now take the equivalent size, blocks squared over the sum across blocks of 1/(observations present in the cell), which gives exactly the variance of a treatment mean from the observations present, so Tukey becomes Tukey-Kramer and Dunnett prints the equivalent sizes and says so; Newman-Keuls, which needs equal sizes, says why it refuses when they differ
- Two way ANOVA with replicates, data selected by group identifiers: a block and treatment combination with no rows at all crashed with an internal error; it is now refused with the message about whole cells
- Single sample z test: a negative population standard deviation was accepted and reversed the sign of z; it is now refused
- Gini coefficient: the bootstrap standard error printed as an asterisk when every re-sample gave the same coefficient (all values equal); it is 0
- Bonferroni after an analysis with no residual degrees of freedom (one observation per group) printed asterisks; it now refuses with a message, as the other methods do
- Single sample z test: when a population standard deviation was given the confidence interval still used the sample's standard error, while z used the population's, so the interval and P could contradict each other (an interval excluding zero with P = 0.40). The interval now uses the same standard error as z
- Variance ratio (F) test: the two sided P capped the upper tail at 0.5 before doubling it, which printed P > 0.9999 when the upper tail was the larger, as it can be with the larger variance on top when the degrees of freedom differ (F = 1.01 on 100 and 2 degrees of freedom, where P = 0.7503). It is now twice the smaller tail
- Gini coefficient, BCa interval: the bias correction counted the re-sampled coefficients at or below the observed one; the reference method counts those strictly below it, and with a small sample many re-samples tie with the observed coefficient, so the lower limit was too high (0.132 where 0.112 is right for the help example; 0.25 where 0.083 is right for the values 1, 2, 3, 4). When every re-sample lies on one side of the observed coefficient the correction is infinite and the BCa limits are now reported as not defined instead of being taken from a correction of zero
- Time series summary: answering yes to "Treat observation value at time zero as zero?" added time zero to the table but left every observation there missing, so the baselines were blank and the areas under the curve started from the first observation. Each subject without an observation at time zero now gets a zero there

### Changed
- The Tukey and Newman-Keuls tables head their statistic column "q", the Studentized range statistic (the difference divided by the standard error of a mean), rather than "|L/SE(L)|", which is the Scheffe table's statistic and root 2 smaller
- The grouped one way and two way ANOVA reports (not on the menu) print rounded figures
- The Tukey, Scheffe and Dunnett tables put a space between a difference and its confidence interval
##[v5.0.3] 2026-09-22

### Fixed
- The check for a new version at start-up still did not run in 5.0.1 and 5.0.2. The registry helper that reads the CheckForUpdates value returned 0, not "absent", when the value does not exist: in "val is null ? default : (int)val" the default literal takes the type of the other branch, int. Version 5.0.1 corrected the test on the result but not the helper, and that correction was checked by reading the code rather than by running it. This time the path was traced in a running copy: the check runs, and its dialog is shown once the opening dialog has closed. Installed copies of 5.0.1 and 5.0.2 will therefore not announce 5.0.3 by themselves: use Help > Check for Updates
- The application object was created without thread safety, and the background check reaches it from a thread-pool thread about a second after start, before the main thread does; each could have created its own copy, and a dialog waiting in the copy that lost would never have been shown
- Exceptions swallowed by the main window's start-up handler, and the steps of the start-up check, are now written to StatsDirect-diagnostics.log in the temporary folder, so that "nothing happened" can be traced

##[v5.0.2] 2026-09-22

Version 5.0.2 extends the check described under 5.0.1 to the Parametric and Descriptive menus and to the Gini coefficient: each function's worked example and a range of other data were run through the program's own report and through R, and two independent reviews read every changed routine and ran about 300 further cases. The faults found are corrected below; two of them (the BCa interval of the Gini coefficient, and the unpaired t test when the mean is large compared with the spread) change results for data a user could well have. The web help now ends every worked example of the Parametric and Descriptive sections with R code that reproduces it, including the plots the report draws, and three topics that had no worked example (F test, z tests, summary data t tests) have one.

### Changed
- Shapiro-Wilk and Shapiro-Francia tests: the normal score for each ordered value is now taken from its position, as in the published algorithms (Royston 1995 and 1983) and in R; tied values had been given the same score, from their mid-rank. W, V and P change only when there are ties: for the help's example (two values of -0.0363) W is 0.892184 with P = 0.0054 where 0.892516 and 0.0055 were printed, and W' is 0.873427 with P = 0.0034 where 0.873776 and 0.0035 were printed. Without ties nothing changes

### Fixed
- Unpaired t test, from data or from summary statistics: t was always printed as a positive number, while the confidence interval for the difference between means carried the sign of the difference (first sample less second), so the two disagreed whenever the first sample had the smaller mean (t = 1.891436 with an interval of -40.193679 to 2.193679 for the help's example with the columns selected in the other order). Both t and t(d) now carry the same sign as the interval (-1.891436). The P values, the power and the F test are unchanged
- Paired t test with no variation in the differences: identical columns gave "t = *" and "One sided P < 0.0001"; P is now not calculated either. Differences that are all the same non-zero value give an infinite t with P < 0.0001, as the single sample test reports them
- Normality tests on a column of identical values (or a single value) stopped with an exception from the normal plot ("Cannot create a suitable axis"); the report now says that normality cannot be tested because there is no variation. The skewness and kurtosis lines now have a comma before their P value, as the omnibus test line has and as the help shows
- Normal plot with Blom scores (the normality report's plot, and the Blom option of the normal plot on the Graphics menu): the score for the value of rank r was taken as the normal deviate of r / (n + 1), which is van der Waerden's score, so the Blom and van der Waerden options drew the same plot. Blom's score, the normal deviate of (r - 3/8) / (n + 1/4), is now used, which moves the points a little towards the ends of the line
- Gini coefficient, BCa confidence interval: the acceleration constant comes from the coefficients with each value left out in turn. Those were calculated with the ranks and n of the full sample, so they were wrong, and the cubed differences in the formula had the opposite sign to Efron and Tibshirani's (and to the help's technical note). The BCa limits were therefore off for all data: for one sample of 20 values 0.443 to 0.671 was printed (100,000 re-samples) where 0.484 to 0.711 is right. The coefficient, its unbiased form and the percentile interval were right
- Gini coefficient: zero values were included in the calculation although the help says, and the report's count is labelled, that only positive values are used (and re-samples made up of zeros gave "Bias = *"). They are now left out and counted with the observations not used
- Single sample z test: the sample mean was printed unrounded and followed by ":roundu" (a mistyped placeholder in the report template), and the interval printed beside the geometric mean, exp(mean of logs plus or minus z times their sd), was labelled a confidence interval; it is the reference range the help describes
- Unpaired t test from data with a mean that is large compared with the spread (values of about 1e5 times their standard deviation or more, such as timestamps or large readings with a small spread): the pooled sums of squares were formed from the raw sums, which loses digits, so t, both standard errors, both P values and both intervals drifted (t = -1.07736 where -1.077632 is right for five values near 1e7; wrong from about 1e8; t = -infinity and P < 0.0001 at 1e9). They are now formed about the means, as the standard deviations already were. The single sample and paired tests, and the tests from summary statistics, were not affected
- Shapiro-Wilk and Shapiro-Francia tests with a mean that is large compared with the spread: the correlation behind W and W' was formed from raw sums in the same way (W = 0.937173 where 0.936739 is right for 20 values near 1e6; 0.926823 where 0.921361 near 1e7, which changed the report's conclusion). It is now formed about the means. The same routine set a correlation of -1 to +1; only the sign given to the principal components used it
- Normality tests: an adjusted P below about 1e-16 left the omnibus chi-square unadjusted (278.17 printed for 15 zeros and 15 ones, where the adjusted value is 168.41; the P was < 0.0001 either way), and so did a raw chi-square above about 1490, whose P underflows a step earlier (1,780 printed for 17 zeros and 17 ones where the adjusted value is 1,047); the adjustment is now made in log space whatever the size; a kurtosis so far below normal that the approximation's cube root has a negative base (two point data with more than about 35 values) gave "P = *" for the kurtosis and the omnibus test, and now gives P < 0.0001; with 3 observations the Shapiro-Wilk P used a polynomial approximation to the arcsine, out by up to 0.00005 and occasionally negative (P = 0.0847 printed where 0.0848 is right); values of size above about 1e75 are now reported as too large rather than "all the same"; 2 observations get "too few observations" rather than "Error in calculation"
- Paired t test with the agreement analysis option and differences that do not vary (identical columns, a constant shift, or a single pair): the report stopped with an exception from the agreement plot. The limits of agreement are now printed with a note that there is no plot
- Unpaired t test: when the F test cannot be calculated (a sample with one value, or two constant samples) the report said that the two sided F test is not significant and that there is no need to assume unequal variances; it now says that the F test was not calculated
- Poisson confidence interval: a confidence level of 50% or less blanked the mean (the one sided interval, which does not exist at such a level, is still blank); and a non-integer total between 0.9 and 1.1 was given the lower limit for a total of exactly 1
- Reference range: the minimum of 8 observations was checked on the column length including blank cells
- Time series summary with a missing observation: the subject's minimum was printed as "*" (the missing value code was taken as the minimum), and the area under the curve left out the whole slice belonging to the missing time (each time's slice being the observation times half the gap between its neighbours), so it was too small: 253.95 for a subject whose 45 minute value was missing where the trapezium rule over the observations present gives 289.28. The area is now the trapezium rule over the observations the subject has, which is unchanged when none is missing
- A chart that cannot be drawn no longer loses the report: values near 1e8 or more with a small spread broke the axis layout of the normal plot with an exception, and the whole normality report with it. The report now prints "(Chart not drawn: ...)" in place of any chart that fails, with the tests intact

##[v5.0.1] 2026-09-22

Version 5.0.1 follows a check of every function on the Nonparametric menu, one at a time, against R and against exact calculations: the help's worked example and a range of other data (ties, missing values, very small and very large samples, values of unusual size, degenerate data) were run through the program's own report and through R, and an independent review then read every changed routine and ran about 190 further cases. The faults found are corrected below; two of them (the slope interval of nonparametric linear regression, at the top of the interval and with more than about 130 pairs) change results for ordinary data. The web help now ends each worked example of the Nonparametric section with R code that reproduces it, and those scripts, the help's examples and the program's reports are checked against one another automatically.

### Changed
- Mann-Whitney and Wilcoxon signed ranks reports: K is printed again beside the confidence interval for the difference (K = 134 and K = 14 in the help's examples), as the help describes and as earlier versions did; the interval runs from the Kth smallest to the Kth largest difference (or average of two differences). An approximate K is labelled "(approx)": in the signed ranks test that is from 200 pairs, where K comes from a normal approximation, and above 1000 pairs the confidence level is headed "Approximate", because it is then the level asked for rather than the level achieved

### Fixed
- The check for a new version at start-up never ran. It runs unless a registry value (CheckForUpdates) is present and zero, but nothing writes that value, and since version 4.0.5 an absent value has been read as "do not check", so no installed copy ever looked. Had it looked, the result would have come back on a background thread before the main window existed, and the dialog would have been put on the wrong thread. The check now runs when the value is absent, and a newer version is announced once the main window is on the screen, after the opening dialog. Help > Check for Updates was not affected. Because of this, version 5.0.0 does not announce 5.0.1 by itself: use Help > Check for Updates
- Nonparametric linear regression with many pairs: the quantile of Kendall's statistic that sets the confidence limits of the slope was searched for only up to a score of 1000, which it passes at about 133 pairs for a 95% interval (111 at 99%). Beyond that the interval was too narrow, and more so the larger the sample: for one set of 200 pairs a "95%" interval of 0.240 to 0.320 was printed where 0.201 to 0.353 is right, and for 400 pairs 0.298 to 0.316 where 0.257 to 0.355 is right. Such intervals cover the true slope about 71% of the time at 200 pairs and about 29% at 400. The search now runs to the largest possible score. The same quantile gives the critical values of Kendall's tau in the Distributions dialog, which were wrong for the same sample sizes. The slope, the intercept and the rank correlation were right. Present in version 5.0.0 and earlier
- Data > Pairwise slopes with a median slope and confidence interval: the tool had its own copy of the slope interval and now gives the same limits as the regression report (0 to 0.008 for the help's example, where it gave 0 to 0.0075), says when there are too few pairs for an interval, and does not write a slope of minus zero
- Kendall's rank correlation: with fewer than two rows that have a value in both columns the report still gave "z (continuity corrected) = -infinity" and "Two sided P < 0.0001"; it now says that there are too few pairs. With a score of exactly zero the continuity corrected z was -1 divided by the standard error where it should be zero (two sided P 0.73 where it is 1 for four pairs); the same correction is in the nonparametric linear regression report
- Wilcoxon signed ranks test: the normal approximation was chosen on the number of pairs, including pairs that do not differ, not on the number of differences that are ranked, so 196 identical pairs and 5 differences got a normal P from five ranks (two sided 0.0431 where the exact P is 0.0625). It is now chosen when more than 200 differences are ranked
- Spearman's rank correlation with ties and rho of exactly 1 or -1: all three P values were printed as "P = *"; the t approximation gives 0 and 1 there
- Mann-Whitney and Wilcoxon signed ranks confidence intervals with values of unusual size: the data are scaled to whole numbers, and the scale was chosen from the largest value, not the largest in size, so negative values below about -21,000 lost the whole Mann-Whitney report, P values included; values above about 200,000,000 gave no interval; and values of about 0.00001 or smaller gave limits of 0. The scale is now chosen from the largest value in size and can rise for very small values; results for ordinary data are unchanged
- Chi-square goodness of fit: expected totals of 2,147,483,648 or more stopped the analysis; expected values adding up to zero gave a report of asterisks; negative observed counts were accepted. Each now gives a message, and large totals are handled. The simulated exact P follow-on, and the column of category names, are also hardened in the same way as the main calculation (four entries below) for a blank cell or a short column, which the worksheet does not let through
- Quantile confidence interval with more than 200 observations: the conservative option was ignored although the line was labelled "(conservative)"; each limit is now moved outwards until no more than half of the remaining probability lies beyond it, as for smaller samples (95.98% for the median of 400 values where the unconservative interval has 94.90%)
- Nonparametric linear regression with every outcome value the same now gives a message (the rank correlation was 0/0)
- Nonparametric linear regression, confidence interval for the slope: the upper limit was taken one ordered slope too low, so the interval was too short at the top and its coverage fell below the level asked for (94.6% for a 95% interval with 12 pairs, where Conover's rule gives 95.5%). With N slopes and w the quantile of Kendall's statistic the limits are the rth smallest and the rth largest slope, r = (N - w) / 2 rounded down; the ((N + w) / 2)th smallest had been used for the upper limit in place of the (N + 1 - r)th. For the help's example the interval is 0 to 0.008, as Conover (1999) and the help's own discussion give it, where 0 to 0.0075 was printed. The lower limit, the slope, the intercept and the rank correlation are unchanged. A predictor column with every value the same stopped the analysis with an index out of range and now gives a message; a slope of minus zero was printed as "-0". With too few pairs for an interval at the level asked for (5 pairs at 99%, or fewer slopes because of ties in the predictor) the report printed false limits such as "0 to 0"; it now shows no limits and says that there are too few pairs
- Chi-square goodness of fit: expected values entered as percentages adding up to 100, as the help's example states them, no longer bring the warning that the expected total differs from the observed total. The calculation is also hardened for two cases that the worksheet does not let through, a blank cell and columns of different lengths: a row with a blank cell was left out of the comparison but still counted in the totals, so the chi-square was wrong (20.45 where 17.05 is right for the help's example with such a row added), and unequal columns stopped the calculation with an index out of range. Neither could be reached from the worksheet, which refuses blank cells for this analysis and requires the columns to be the same length; they were found by the test harness, which drives the calculation directly
- Friedman, Cuzick and nonparametric linear regression reports: uneven spacing ("T2 (F) =  3.192198", "Ez =  3.022222", "z   = 2.114639", "tau b =  0.439039"), and the tie-corrected variance in the Cuzick report is labelled Var(T) like the uncorrected one (it was "VarT")
- Quantile confidence interval with more than 200 observations: the "exact confidence level" was worked out from a different term of the binomial distribution from the one the limits use, so it could be out by one term (95.48% reported for an interval from the 349th to the 372nd of 400 ordered values, whose level is 94.54%). The limits themselves, and everything for 200 observations or fewer, are unchanged
- Smirnov two sample test: a one sided P above 0.5 was shown as "P > 0.4999", a leftover from when the one sided P was half of the two sided P; the exact value is now shown (0.9644 for a sample shifted the other way)
- Kruskal-Wallis test and its pairwise comparisons with every observation the same: the report gave mean ranks of 0 and T = -3(N + 1), a negative chi-square; it now says that the test cannot be calculated. The names in the titles of the pairwise comparisons are spelt Critchlow and Iman (they were "Chritchlow", and "Inman" in the one sided report)
- Spearman's rank correlation: with ties the two one sided P values were printed as "P = *"; they now come from the same t approximation as the two sided P (0.0109 and 0.9891 for a tied sample of 8 where the two sided P is 0.0219). With 3 pairs the report gave a confidence interval of "-1 to *", where Fisher's interval does not exist; with rho equal to 1 or -1 it could give "1 to 1" instead of saying that the interval is not calculated, because rho worked out from ranks can miss 1 by a rounding error. Results without ties and with 4 or more pairs are unchanged
- Spearman and Kendall rank correlation with a column in which every value is the same: Kendall's report gave a continuity corrected z of minus infinity with "Two sided P < 0.0001", a significant result from data that cannot be ranked, and Spearman's analysis stopped with an arithmetic overflow. Both now say that rank correlation cannot be calculated when all of the values in a column are the same
- Spearman and Kendall rank correlation reports: uneven spacing around the equals signs ("(Rho) =  0.684848", "Concordant pairs  =  34", "Kendall's tau  = 0.511111"), and "Can not" for "Cannot" in two reports. No figure changes
- Wilcoxon signed ranks test with more than 200 pairs, where a normal approximation is used: the one sided P values were wrong, because the statistic was divided by the sum of the squared ranks rather than its square root, and the upper side took a lower tail area when the statistic was negative; both came out close to 0.5 (for 201 pairs with a normalised statistic of 1.980751 the lower side P was 0.5005 where 0.9762 is right; with the columns exchanged both sides were 0.4995 where 0.0238 and 0.9762 are right). The two sided P was right, and so was the upper side P when the statistic was positive. The sum of ranks for positive differences was printed under the label "Sum of signed ranks for all differences", and the line for the normalised statistic had a misplaced space when there were ties. The exact test, used for up to 200 pairs, is unchanged
- Wilcoxon signed ranks test and Mann-Whitney test, confidence interval with very small samples: when even the widest possible interval falls short of the confidence asked for (4 or 5 pairs at 95%, 7 or fewer at 99%; 4 and 4 observations at 99%), the report gave a "100% confidence interval" with an upper limit a little above the largest difference (-2 to 5.000005 for the pairs 1, 3, 0, 5 and 0, 0, 2, 0, where -2 to 5 has 87.5% confidence). It now says that the interval is not calculated and why. The message for fewer than 4 observations in the Mann-Whitney report had lost its ending ("not calculated if n1 or n2")

##[v5.0.0] 2026-09-20

Version 5 follows an independent audit of the calculation layer against R (and more accurate references where R has none), which found 24 defects. A second audit on 19 September 2026, again against R, and the reviews of its fixes found more; they are listed below with the rest. All are corrected here, and each correction was confirmed on the Windows build. Results from the procedures listed below can differ from version 4.

### Changed
- Intraclass correlation (Agreement > Continuous) is the one-way ANOVA estimator ICC(1) with an exact F-based confidence interval, as R and Shrout and Fleiss, not Fisher's symmetrical-table form
- Power for the t tests uses the exact non-central t distribution; sample sizes for the paired t test, independent proportions and correlation are one smaller in some cases
- Two-sample Smirnov P values are exact and conditional on ties, as R's ks.test, at any sample size
- Harbord's test uses the hypergeometric variance of the score for odds-ratio analyses; the exact confidence interval for Hedges g converges to 1e-9
- Meta-analysis bias indicators: the confidence intervals for the Egger and Harbord-Egger bias estimates are given at twice the alpha of the analysis, so 90% by default, matching the P < 0.1 convention for these low-powered tests. Egger's interval was previously at the level of the analysis (95%); Harbord's was at 92.5% by mistake, where earlier versions and the help gave 90%. The bias estimates and P values are unchanged
- A Bonferroni-adjusted (simultaneous) confidence interval is added to the Bonferroni multiple comparison report
- Time series summary: the precision of the mean AUC comes from the subjects' own AUCs, the group comparison is a Welch t test, and the bootstrap resamples whole subjects
- The multi-rater kappa report no longer prints the line labelled weighted kappa, which was a Berry-Mielke coefficient on per-column codes
- Bootstrap and random allocation draws are uniform, so bootstrap and randomisation results differ from version 4 even with the same seed
- DevExpress.Win.RichEdit updated to 26.1.5
- SpreadsheetGear updated to 9.3.84
- Dependencies updated
- The setup executable bundles the .Net 10.0.12 Windows Desktop runtime, up from 10.0.0
- LOESS: the default polynomial degree is 2, as the help says and as in R itself, not 1
- The installer puts about 490 files on the machine instead of 1,503 and is 6 MB smaller: it no longer carries a superseded copy of the web help, the compiler's messages in twelve other languages, the test framework, a separate debug symbols file or the help maintainer's mapping workbook. Error messages still give source line numbers, because the symbols are now inside StatsDirect.dll
- Signed builds use the StatsDirect Ltd certificate on its USB token, timestamp at GlobalSign, verify each signature, and sign StatsDirect.exe and StatsDirect.dll as well as the installer and setup executable
- The licence shown by setup and in Help is now the MIT License under which StatsDirect is released, followed by the terms of the components from other suppliers (SpreadsheetGear and DevExpress remain proprietary and may not be redistributed), in place of the former proprietary licence. The former licence's exclusion of liability for reliance on the software or its results is kept, in the name of the authors and copyright holders rather than of StatsDirect Limited, which is closing; copyright statements now name Professor Iain E. Buchan at The University of Liverpool, as LICENSE does. LICENSE.txt and THIRD-PARTY-NOTICES.txt are installed with the program, and Help > About shows them
- StatsDirect starts faster and the first analysis of a session is quicker (about a quarter to nearly a half less time in measurements of start-up work); a few calculation-heavy analyses take slightly longer the first time they run. .Net's tiered compilation, switched off since June 2024, is back at its default. Results are unchanged
- The installer no longer tries to generate native images with the .NET Framework's ngen, a step left from version 3 that could do nothing for a .NET 10 program; the About box no longer reports "JIT-compiled"
- Help: the Search tab finds words. The help file now carries a full-text search index, which the version 4 help never had
- Help: a citation in a topic opens the entry it cites in the reference list, not the top of the list. The reference list is in one consistent style, with a DOI link wherever the work has one (257 entries, where 71 had one), and misspelt authors and wrong years in citations are corrected
- Calculator and worksheet functions (User defined function, Fill series, Search and replace): a minus sign now works in front of anything, not only a number: -X1, -PI, -(3+2), -LOG(2), X1^-X2, --5. It binds less tightly than ^ and !, as the help has always said and as in R and Visual Basic, so -2^2 is -4 and -3! is -6, where version 4 gave 4 and an error; 4^-2 is still 0.0625, and a chain of powers is still worked from left to right. Formulas typed into worksheet cells follow Excel instead, where =-2^2 is 4. Also: the factorial of a variable can be written X1!; whole numbers above 2,147,483,647 are accepted; the typographic minus sign that word processors and web pages use is read as a minus sign
- Calculator and worksheet functions: INVPOISSONTAIL(mean, k) is the probability of k or a more extreme number of events, in the direction away from the mean: k or more when k is at or above the mean, k or fewer when it is below. It used to take a probability and return a count, from a search that could never give 0 or 1
- Sample size for survival: the hazard ratio is that of experimental subjects relative to controls, as the prompt says: with exponential survival, the control median divided by the experimental median. Earlier versions read an entered hazard ratio the other way up, so 0.5 gave 49 per group where 75 is right (control median 10, accrual 5, follow-up 10, 80% power, 5% alpha); entering two medians gave the right size but echoed the reciprocal. The report shows both medians and says which way the ratio runs, the number of controls is rounded up, and a design with no accrual and no follow-up is refused instead of printing NaN. The size is rounded as the other sample size functions round it; one subject was added before rounding up, so it is now one fewer than before
- Risk (retrospective): when no population exposure is entered it is estimated from the controls, not from cases and controls pooled, which moved with the number of controls sampled; the attributable risk then belongs with its (Walter) confidence interval, and the report says which exposure was used (51.29% where version 4 gave 55.29% for the help's example). When an exposure is entered, the interval comes from the odds ratio's logit limits; Walter's variance was used there too and could be several times too wide, or too narrow
- Multiple regression: adjusted R² is reported as calculated when it is negative, as R, Stata and SAS do, where earlier versions showed 0%; without an intercept its total degrees of freedom are n, not n - 1, as in R

### Fixed
- Chi-square quantile: at several million degrees of freedom the routine could go round for ever without settling, which froze the program (the 99.9% point with ten million degrees of freedom, from the calculator or the Distributions dialog, and in principle from an interval for a very large count); it now hands over to a bisection after 100 steps, and every calculation that used to finish gives exactly the same answer
- Calculator and Distributions dialog: a mistyped function name is reported as such (it said "Object reference not set to an instance of an object"); a quotation mark or backslash inside a text value is handled (the text after the quotation mark used to be read as part of the formula); PF and FTAIL of a missing value are missing (PF of the missing answer of another function came out as 1), and an F quantile beyond 1e304 is found. In the Distributions dialog a P value typed into the upper tail or two sided box was not noticed unless Invert was pressed, so the report could carry the previous calculation
- Calculator and worksheet functions: a number in an expression was searched for thousands separators, which nobody types in a formula but which an argument list typed without spaces contains. PT(2,120), PBINOM(3,100,0.5) and PNORM(90,100,15) stopped with "input string was not in a correct format", and PT(10,120.25,0.5) was silently worked out as PT(10120.25, 0.5). Numbers are now digits, a decimal separator and an exponent only, as in a spreadsheet formula; an expression that does contain a thousands separator (1,234.5 - 0.5) is refused, with a hint about thousands separators. Where the comma is the decimal separator, PT(2, 10) could not be read at all because "2," was taken for a number; it now can, and a semicolon is accepted between arguments everywhere, so PT(2,5; 10) is unambiguous. For regional settings that group digits with a space, every space used to be removed from an expression before it was read. The built-in unit conversions are written with a decimal point and 60 of the 68 could not be read where the comma is the decimal separator (on the screen version the error closed the program); they are now read the same way everywhere. A negative whole number (-2) could not be evaluated under Norwegian, Swedish or Finnish settings, which write the minus sign typographically
- Chi-square P values: the upper tail area was taken as 1 minus the lower, so no P value could be smaller than about 1e-16 and a large chi-square gave exactly 0 (a chi-square of 80 with 1 degree of freedom, where P is 3.7e-19). It is now computed directly, throughout the program; other P values change, if at all, in the sixteenth decimal place. In the Distributions dialog a second very small P value was not written over the first (a chi-square of 100 after one of 80 went on showing 3.7e-19)
- Calculator functions: the lower tails of PCHISQ and PF were taken as 1 minus the upper and a small one was lost altogether (PCHISQ(5, 100) was 0 where it is 2.2e-46); each tail is now computed as itself, the logarithm of a tail is given even where the tail is too small to hold, and a negative value answers 0 and 1 for the two tails. QCHISQ, INVCHI2TAIL, QF and INVFTAIL gave no answer for a small tail area (INVCHI2TAIL(1, 1e-20) is 87.16) or, for some degrees of freedom, a wrong one (QF with a lower tail area of 1.1e-6 and 1 and 1000 degrees of freedom was negative): a small tail area is now inverted directly, and QF and INVFTAIL keep the usual result only when the tail area at it comes back as asked
- Regression without an intercept: predicting from a logistic model fitted without an intercept stopped with an error, as did prediction and parameter detail (with collinearity) for multiple linear regression; the multiple linear regression report labelled the first slope "Intercept" and left its name out of the equation, and best subset named the wrong predictors and did not offer the first one to be kept. Models with an intercept are unchanged. In multiple linear regression prediction a blank or non-numeric value for a predictor gave a prediction such as -9E+307 with infinite limits, where the prediction and its intervals are now shown as missing
- Calculator functions: ASEC, ACSC and ACOT (and their other names) used formulas that are not the inverses of SEC, CSC and COT, so ASEC(2) was 0.857 where it is 1.047, ACSC(2) 0.857 where it is 0.524 and ACOT(2) 2.678 where it is 0.464; ACOT now runs from 0 to pi and passes through pi/2 at 0. The hyperbolic functions failed at sizes where the answer is an ordinary number: ASINH(-1e8) and ASINH(1e200) were infinite, ASINH(1e-20) and ATANH(1e-20) were 0, TANH(1000) and COTH(1000) were not a number and SINH(710) was infinite. PT and QT with a non-centrality parameter rounded fractional degrees of freedom down without saying so, even for a non-centrality of 0; fractional degrees of freedom are now used as given (QT then gives no answer for a probability within 1e-10 of 0 or 1, which cannot be located reliably). PNORM, UZ, QNORM and IZ lost an upper tail below about 1e-16 (PNORM(10, 0, 1, FALSE) was 0 where it is 7.6e-24; QNORM(1e-20, 0, 1, FALSE) gave no answer), and the logarithm of a probability too small to hold was minus infinity in PNORM, DPOIS and DBINOM and unusable in QNORM
- Calculator and worksheet functions: a character the evaluator did not know, such as a typographic minus sign, an en dash or a multiplication sign pasted from a document, was dropped without a word, so EXP(−X1) was evaluated as EXP(X1). The typographic minus is now understood and any other unknown character is a syntax error
- Calculator and worksheet functions: comparing a whole number with an integer division, as in 3 = 7\2, stopped with an error; checking whether a piece of text is a valid expression could itself stop with an error (for a text search such as abc) instead of answering no
- Search and replace (advanced) evaluated missing cells, so a rule such as X < 0 matched blanks and a replacement such as ABS(X) turned them into 1.8E308; Fill series discarded any formula shorter than three characters, such as -X
- Kruskal-Wallis, Conover-Iman comparisons: with tied data the variance of the ranks and the Kruskal-Wallis statistic in the comparison now allow for the ties, as Conover (1999) and the R packages PMCMRplus and conover.test do; the untied forms were used before, which was slightly conservative (0.0078 where 0.0071 is right for the first comparison in the help's example). Nothing changes without ties
- Random numbers: gamma deviates were generated for a scaling parameter B of zero (a column of zeros) or below zero (negative "gamma" deviates) without complaint; the prompt for the second parameter of beta deviates called it a non-centrality parameter, where it is the second shape parameter
- Reference range: the log-normal results are left out when the data contain a zero, as they are for a negative value; a zero used to give meaningless lines, because its logarithm is minus infinity
- The Distributions menu said Binomal
- Mann-Whitney test: the exact one sided P values were the wrong way round whenever U was above half of n1 x n2, that is when the first sample tended to be the larger: the smaller tail was always printed as the lower side. Each one sided P now includes the observed U, and the two sided P is twice the smaller of them, as wilcox.test in R; a sample of one or two no longer stops the test with an error
- Quantile confidence interval and percentile reference range: a quantile below the first ordered value was interpolated towards zero instead of being the minimum, so a 95% percentile reference range was wrong for fewer than 39 observations
- Logistic and Poisson regression: the Schwarz criterion counted one parameter more than the Akaike criterion (12.016 where 9.936 is right for the help's logistic example), both counted an intercept when none was fitted, and model selection gave every candidate the full model's penalty, so its Akaike column always favoured the largest model
- Log-rank and Wilcoxon tests: the matrix printed as the variance-covariance matrix had its leading block inverted (0.088912 where 11.24706 belongs in the help's example); the combined strata table headed its column of groups Stratum. Test statistics and P values were right
- Stratified log-rank and Wilcoxon tests with more than two groups: the chi-square for trend across the combined strata was calculated from a partly inverted covariance matrix, so it was wrong and could be negative; a singular last stratum made the combined test missing
- Normal scores: the sample size counted missing cells inside the column, so the scores were too small and not centred on zero; expected normal order scores of tied values are the mean of the two neighbouring scores, where they took the even-numbered neighbour's
- Calculator functions: the integer division operator \ and the functions CLOG and COSH could not be used at all; TRUNC and FIX rounded down instead of giving the integer part; PT, PCHISQ and PF returned the opposite tail, QF the wrong quantile, QT needed a third argument, INVCHI2TAIL did not invert CHI2TAIL, QNORM ignored its mean and standard deviation, QPOIS could not return 0 or 1, PBINOM and DBINOM with a log option took the exponential of the success probability, and the upper tails of PPOIS and PBINOM included the value itself; POISSONTAIL, BINOMIALTAIL and the upper tails of PPOIS and PBINOM lost any probability below about 1e-16, because they were taken as 1 minus the other tail, and the logarithm of a probability too small to hold was minus infinity; QPOIS was short by one count for a probability very close to 1 with a large mean; PBINOM with a success probability of 0 or 1 and PCHISQ of a negative value gave no answer
- Calculator, user defined functions, fill series and unit conversion could not evaluate any number with a decimal fraction when Windows uses a decimal comma
- Weighted descriptive statistics: a missing observation shifted the weights against the data in every later row, so the mean, variance, confidence interval, moments and centiles were wrong, sometimes wildly (values 1, missing, 3 with weights 1, 100, 1 gave a mean of 150.5)
- Weighted geometric mean multiplied each value by its weight inside the logarithm; it is the exponential of the weighted mean of the logs (values 2, 2, 2 with weights 1, 2, 3 gave 1.817)
- Weighted centiles: whether the cumulative weight fell exactly on a centile, where two neighbouring values are averaged, was tested exactly on weights that carry rounding error, so the average was often missed (values 1, 2 with weights 49, 49 gave a median of 2). The same tolerance applies to unweighted data, where it changes one thing: a user-defined centile for which centile x n is a whole number that the computer's arithmetic just misses (the 29th, 57th or 7th centile of 100 values, where 0.29 x 100 is held as 28.999999999999996) is now the average of the two neighbouring values, as the definition says and as the 10th centile of 100 values always was; the median and quartiles are not affected
- Descriptive statistics of a single valid observation left the mean, range and variance coefficient at zero or at the previous variable's values
- Weighted descriptive statistics saved to a worksheet put the weighted sum of the data in the row labelled Sum of weights
- Diversity: the standard error of Chao's estimate of the number of classes was too small, because two divisors were inside their powers (16.2 where 23.2 is right for the help's example); its confidence interval is now the log-normal interval of Chao (1987), as the R package SPECIES computes it, which cannot fall below the number of classes observed (33 to 141 for the help's example, where the symmetrical interval gave 22 to 86)
- Logistic regression prediction: a linear predictor of exactly zero gave a missing probability in place of 0.5, and very large ones gave missing in place of 0 or 1; a blank or non-numeric predictor gives a missing prediction
- Calculator: ALOGIT of a number above about 709 returned NaN in place of 1
- Conditional maximum likelihood estimates printed as 0 in the diagnostic test, exact odds ratio interval, retrospective risk, comparison of two rates, log-rank hazard ratio and Mantel-Haenszel (exact option) reports; the intervals and P values were right. Introduced in April 2024, so versions 4.0.0 to 4.0.5 are affected
- Two-rater kappa from worksheet columns always stopped with "Invalid data"; multi-rater kappa stopped with an error for three or more categories with unequal numbers of ratings, and its standard errors used the number of columns rather than the number of ratings
- Spearman's rank correlation with ties reported a one sided P as two sided; the exact P for 10 or fewer pairs excluded the observed statistic on the lower side
- Kendall's rank correlation: the exact lower side P excluded the observed statistic, so it, and the two sided P whenever tau was negative, were too small (for tau = -0.733333 with 10 pairs, two sided P = 0.0009 where 0.0022 is right). The same error affected the Begg-Mazumdar bias indicator in meta-analysis and Kendall's tau in the agreement report when there are no ties
- Correlation meta-analysis: the Begg-Mazumdar and Egger bias indicators left out any study whose correlation or lower confidence limit was zero or negative; the Egger line was printed unrounded
- Incidence rate difference meta-analysis printed the lower limit of the Egger interval unformatted
- Unpaired t test: the unequal-variance (Welch) confidence interval used the pooled degrees of freedom, and power was calculated with the second sample size in place of the ratio of sample sizes
- Woolf's pooled odds ratio without Haldane correction, its interval and chi-square statistics were contaminated by the corrected analysis
- Two-sample Smirnov one sided P values were half the two sided P; P values ignored ties
- Time series summary understated the standard error of the mean AUC by treating time points as independent
- Time series summary printed the correlation coefficient r under the label R-square for AUC and log(AUC) against normal scores; it now prints r squared
- Durbin-Watson statistic omitted the first squared residual difference in multiple linear and polynomial regression
- Compare two standardized rates: the "All" (crude) row was not printed
- Agreement report: Kendall's tau b of within-subject standard deviation against mean overcounted tie groups of three or more, and could exceed 1
- Conditional logistic regression: cases and controls were swapped in the optional counts table with more than one control per case; coefficients and odds ratios were unaffected
- Two sided binomial P could exceed 1
- Hedges g confidence limit could be lost for odd degrees of freedom (non-central t returned 0 in three special cases)
- Chi-square quantiles failed outside 0.000002 < p < 0.999998; chi-square P values and quantiles were inaccurate in the tails above about 2000 degrees of freedom
- Smaller numerical corrections: t quantile for extremely small P with 60 to 65 degrees of freedom, error function for tiny arguments, singular value decomposition with exactly collinear variables
- Charts: every line meant to be green was drawn in red, including the 1 SD lines of the control chart and the Lorenz curve of the Gini chart
- Histogram: the overlaid normal curve was shifted and too wide (by 11% to 18% in the help's examples), and stopped at the first and last bin mid-points
- Charts: a fitted line or band with an end outside the plot area lost the whole of that segment, so polynomial regression curves stopped short of the axes; it is now clipped at the edge. Polynomial regression curves and bands were drawn as about 16 straight pieces
- Charts: labels on a horizontal log axis overlapped when it spanned four or five decades (meta-analysis plots with very wide intervals); such axes now label the decades only
- Charts in HTML reports: line thickness and dash patterns were ignored, filled squares and diamonds were black whatever their colour (hiding the confidence interval of the pooled estimate in meta-analysis plots), and bold or italic text was drawn plain
- Histogram: a value equal to a bin's upper limit was counted in the bin above, and inconsistently so because of floating-point error in the bin edges (the help's IgM example had 3 and 120 in its first two bins where the documented rule gives 10 and 113)
- Histogram: the x axis is again labelled at the bin mid-points, as its title says and as earlier versions did, rather than at round values that fell between the bars
- Box and whisker plot: the quartiles were the (np + 0.5)th ordered values, which matched neither the descriptive statistics nor the help nor earlier versions; they are now the conventional p(n + 1)th values (centile type 2)
- Stacked bar charts: the legend listed the value columns as well as the bar labels (seven entries for four segments in the help's example) and the fourth segment was filled with the first colour
- Scatter chart with more than one series and a legend failed with "Don't know how to draw style's shape" the first time it was drawn
- Kaplan-Meier: "Save estimates and CIs to worksheet" wrote a spurious extra first row for each group (the first time repeated, marked as a non-event)
- Charts: a linear axis scale built directly rather than by the automatic scaler recursed until the stack overflowed; no menu route that reaches it was found, so this is a latent crash
- Error bar plot: with two or more series, the default option that moves overlapping bars apart moved the later series' bars, markers and lines dozens of units along the axis, usually off the chart
- LOESS: with missing values the curve was drawn against the wrong x values, and the saved fits, standard errors and residuals were shorter than the data and out of step with it from the first missing row; the "Plot fits" options and the confidence level were ignored (the fit and a band of 2 standard errors were always drawn)
- Analyses run through R: accented and other non-ASCII characters in column titles and labels were turned into "?", a Windows user name containing such a character stopped R from running at all, a double quote or backslash in a column title stopped the analysis, and results containing missing values could not be read back
- Method comparison regression looked only in its own R library, so it ignored an installed mcr package and downloaded another copy over an unencrypted connection; it now uses installed packages and downloads over https
- The Help buttons of the Export Graphic dialog and of the regression predictor prompt, and two unlisted functions, asked for topics that do not exist in the help file
- Help: on a display with scaling above 100% the charts and equations were drawn at their raw pixel size (two fifths of their intended size at 250%) and the equations were soft. Pictures now follow the display scaling; the equations are drawn with twice the dots, at the size they had in the version 4 help (the current help authoring tool had drawn them a quarter smaller); and the charts carry two dots to the pixel rather than three, because the help viewer dropped thin lines and parts of the lettering from the larger pictures on a display at 100%
- Help: the density formulas for beta and logistic random deviates had been exchanged and the beta formula garbled, and the sample size formula for matched case-control studies gave q0 = 1 = p0 for q0 = 1 - p0
- Help: links. About thirty links to references and web sites were dead, opened the wrong item or, in two cases, had been taken over by unrelated sites; they now point at durable addresses, a DOI wherever the cited article has one. Forty links to web sites opened the site inside the help window, where modern sites fail; all links to web sites now open in the browser. Six links between topics opened the wrong topic. The help's home page links to the licence again
- Help: about eighty errors in formulas and explanations are corrected on 43 pages. An outside audit of 19 September 2026 reported 32, and two review passes, which recomputed each formula in R and read what the program does, confirmed them and found the rest on the same pages. Among them: the normal, lognormal, uniform and gamma densities; the binomial, F and t distribution formulas; weighted variance; the Kruskal-Wallis and Mann-Whitney statistics; both quantile definitions; the Shannon index; reference range limits; adjusted R squared; nested ANOVA sums of squares; the inverse Freeman-Tukey transformation; sample sizes for the unpaired t test, survival and cohort studies; the log-rank covariance; the interpretation of the screening example; which confidence intervals are wider; and the floating-point limits
- Help: the worked examples follow the corrections above (Mann-Whitney one sided P values, Conover-Inman comparisons, Schwarz criterion, the log-rank covariance matrix, Chao's interval, retrospective risk, survival sample size); the calculator pages describe the minus sign, the priority of operators and how formulas typed into worksheet cells differ; the diversity page describes the centred bootstrap-t interval the program calculates; Mann-Whitney is no longer advised as a remedy for unequal variances
- Help: the screening test page spells out which probabilities its false positive and false negative rates are (1 - positive and 1 - negative predictive value) and notes that other texts use the names for 1 - specificity and 1 - sensitivity; the quantile pages state the two end points, Q(0) the smallest and Q(1) the largest observation, and what the second method gives at the last ordered value
- The tabs for open workbooks and reports kept a fixed height of 25 pixels whatever the display scaling, so at 150% their captions lost everything below the baseline (underscores vanished) and at 200% or more most of each caption was cut off; the tabs, and the panel they share with the toolbar, now take their height from the text
- Charts drawn by R (LOESS, method comparison regression) filled only the top left of their picture on a display with scaling above 100%, about two fifths of it at 225%, because R was started as a program that is not DPI-aware
- The logo shown while StatsDirect starts was stretched sideways on a display with scaling above 100% (to nearly twice its width at 250%) and was not enlarged with the display
- Agreement > Continuous never printed the limits of agreement for two columns
- The distribution calculator's critical values of Spearman's rho were wrong for 71 or more pairs (for 100 pairs, 0.699946 at every P), and an error was shown where the critical value is rho = 1; its critical values and P now include the observed statistic for more than 10 pairs too, as they already did for 10 or fewer
- Help > Check for Updates never finished, in version 4.0.5 as well: the downloaded page was written to the console instead of being examined, so the dialog stayed at "Contacting www.statsdirect.com..." and the check at start-up could not announce a new version. The same fault stopped the check for a newer R. Once examined, the page could still never yield a newer version: the running version was read as invalid because of the source revision that current .Net SDKs append to it, and only versions numbered 4 were looked for
- Data > Cleaning and Encoding > Search and Replace (Basic), and the Count action of Search and Replace (Advanced), failed with a script compilation error
- The Release build configuration tried to sign the installers, so failed without a signing key; only ReleaseWithSigning signs now
- Setup removed the .Net runtime it depends on, in version 4.0.5 and earlier, and in earlier test builds of 5.0.0: uninstalling StatsDirect uninstalled the bundled .Net Windows Desktop runtime even when other programs used it, and installing a newer setup over an older one that bundles the same runtime left StatsDirect unable to start ("You must install or update .NET to run this application"), because the old setup removed the runtime after the new one had found it present. Setup now installs the runtime when it is missing and otherwise leaves it alone, and no longer keeps a 60 MB copy of the runtime installer in the package cache. Upgrading from version 4.0.5 or earlier can still remove the .Net 6 or 8 runtime that version installed, once, because the old setup does the removing; StatsDirect 5 does not use it
- Installing a build over another build with the same version number (a test build, or an unsigned build before the signed one) left the old StatsDirect.exe and StatsDirect.dll on disk, because Windows Installer does not replace a file with one of the same version; the installer now removes a same-version build first, as it does older versions
- After an upgrade, an entry for StatsDirect 4 could stay in Windows' list of installed apps beside the new version, and its Uninstall asked for the original StatsDirectSetup.exe. A version 4 setup can only remove itself with its own copy of Microsoft's .Net installer, which versions 4.0.0 to 4.0.4 kept in one shared folder that the first upgrade between them deleted; this also happened when 4.0.5 replaced such a setup. The installer now retires a version 4 setup that cannot remove itself (its cached files and its registration, never the .Net runtime), and one that would uninstall the .Net 10 runtime; other version 4 setups remove themselves as before
- The installer's own runtime check (used when the .msi is run without the setup executable) accepted a PC that has only a later major version of .Net, on which StatsDirect cannot start; it now applies the program's own roll-forward policy
- The installer's own runtime check still asked for .NET 6, so a .msi run on its own would have installed on a machine whose runtime is too old to start the program; it now requires the .NET 10 Desktop Runtime and says so

##[v4.0.5] 2025-12-05

### Changed
- DevExpress.Win.RichEdit updated to 25.1.7
- Runs on .Net 8, rather than .Net 6 (which is no longer supported)
- Dependencies updated
- WiX v6 used for Windows Installer preparation, up from v5
- Repository prepared for open source release

##[v4.0.4] 2024-06-24

### Changed
- DevExpress.Win.RichEdit updated to 24.1.3

##[v4.0.3] 2024-06-10
### Changed
- Removed check of Windows version from installer.

### Fixed
- Update to check update.aspx for a new update if available, fixes [#23](https://github.com/statsdirect/statsdirect4/issues/23)
- Added more information in message about missing .Net 6 in Installer [#24](https://github.com/statsdirect/statsdirect4/issues/24)

##[v4.0.2] 2024-06-07
### Changed
- Updated website check for newer version, changed major version check from 3 to 4

##[v4.0.1] 2024-06-06
### Changed
- Updated where the MSI and installer are compiled to. Now compiled to \ReleaseBuilds folder.
- Added sided option to Kruskal-Wallis analysis [#19](https://github.com/statsdirect/statsdirect4/issues/19)

##[v4.0.0] 2024-05-23
### Changed

### Fixed
- Dialog artefact in Kruskal-Wallis follow-on function transitions [#21](https://github.com/statsdirect/statsdirect4/issues/21)
- Dialog dropdowns for follow-on functions need making longer to accommodate function title [#20](https://github.com/statsdirect/statsdirect4/issues/20)
- Context sensitive help no longer works in the dialog boxes for follow-on functions [#18](https://github.com/statsdirect/statsdirect4/issues/18)
- SD v4 - Excel integration not working on clean systems [#17](https://github.com/statsdirect/statsdirect4/issues/17)
- SD - 4 Testing - Analysis - Non-Parametric - LOESS - reporting error [#15](https://github.com/statsdirect/statsdirect4/issues/15)
- Scaling issue in dialogue area [#12](https://github.com/statsdirect/statsdirect4/issues/12)
- SD4 - tab issue in report generation [#7](https://github.com/statsdirect/statsdirect4/issues/7)
- SD4 - Update CHM [#6](https://github.com/statsdirect/statsdirect4/issues/6)
- SD4 - Wordpad is not invokable - issue with path [#4](https://github.com/statsdirect/statsdirect4/issues/4)

### Deprecated

### Removed

### Added

### Security
