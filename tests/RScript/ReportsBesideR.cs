using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;

internal static partial class Program
{
    // The inputs in the 31 December reports beside R. Run each recipe in a
    // fresh R environment, including a parent recipe where the analysis follows one.
    private static void CheckReportsBesideR(string folder)
    {
        RRecipes.Folder = Metadata("Recipes");
        void Replay(string id, string recipe, string input, string assertions, string followOn = null)
        {
            string body = RRecipes.Recipe(recipe + ".R");
            if (followOn != null) body += "\n" + RRecipes.Recipe(followOn + ".R");
            if (body.Contains("sd_begg(")) body = RRecipes.Recipe("begg-common.R") + "\n" + body;
            if (body.Contains("sd_table")) body = RRecipes.Recipe("report-table.R") + "\n" + body;
            if (body.Contains("sd_summary(")) body = RRecipes.Recipe("summary-common.R") + "\n" + body;
            string program = "pdf(NULL)\n" + input + "\nlines <- capture.output({\n" + body +
                "\n})\nhas <- function(text) any(grepl(text, lines, fixed = TRUE))\n" +
                "stopifnot(" + assertions + ")\ncat('verified')\n";
            Check(RunR(program, Path.Combine(folder, id)).Contains("verified"), "R " + id + " " + recipe);
        }

        // Printing must not round the whole column to the scale of its largest entry.
        // Check the actual residual line, independently of the follow-on report.
        (string Recipe, string Inputs, int Df, double Rss)[] tables =
        [
            ("one-way-anova", "groups <- list(A=w, B=w+2e6)", 126, 7.5),
            ("two-way", "blocks <- cbind(A=w,B=2e6+rev(w))", 63, 4d),
            ("replicate-two-way", "data2d <- list(list(w,w+2e6),list(2*w,2*w+2e6))", 252, 37.5),
            ("two-way-nested", "data2d <- list(list(w,2*w),list(w+2e6,2*w+2e6))", 252, 37.5),
            ("latin-square", "position <- rep(1:4,4); rabbit <- rep(1:4,each=4); order <- (position+rabbit) %% 4; blister <- 2e6*position+rabbit+order+(1:16==1)", 6, 0.375),
            ("simple-regression-anova", "x <- 1:10; y <- 2e6*x+(x==5)", 8, 148d / 165),
            ("linearized-regression-anova", "model <- 2; x <- 1/(1:10); y <- 1/(2e6*(1:10)+(1:10==5))", 8, 148d / 165),
            ("multiple-linear-regression", "outcome <- 2e6*(1:10)+(1:10==5); predictors <- list(X=1:10); weights <- NULL; intercept <- TRUE", 8, 148d / 165),
            ("grouped-linearity", "dose <- 1:4; bd <- lapply(dose, function(x) 2e6*x+w/8)", 254, 0.234375),
            ("grouped-covariance", "gcd <- list(c(list(A=1:4),lapply(1:4,function(x) 2e6*x+w/8)),c(list(B=1:4),lapply(1:4,function(x) 2000001*x+w/8)))", 508, 0.46875),
            ("agreement", "raters <- list(A=2e6*(1:20),B=2e6*(1:20)+.125)", 20, 0.15625)
        ];
        foreach (var table in tables)
        {
            string prefix = "w <- c(rep(1, 4), rep(0, 60))\nconfidence <- .95\n";
            Replay("table-" + table.Recipe, table.Recipe, prefix + table.Inputs, $$"""
                local({
                  row <- grep("^ *Residuals +[0-9]", lines, value=TRUE)[1]
                  cols <- as.numeric(strsplit(trimws(row), "[[:space:]]+")[[1]][2:4])
                  rss <- {{table.Rss.ToString("R", inv)}}
                  df <- {{table.Df}}
                  all(is.finite(cols)) && cols[1] == df &&
                    abs(cols[2]/rss-1) < 1e-4 && abs(cols[3]*df/rss-1) < 1e-4
                })
                """);
        }

        // Check both report templates and the script composed from the saved run.
        foreach (string method in new[] { "d", "m" })
        {
            var (_, f) = Meta5310Sheet([2,2,2,5,2,4,1,4], [3,2,5,2,3,3,1,2], [4,5,4,5,4,4,3,1],
                [3,1,3,1,5,2,4,3], [3,3,1,3,2,1,4,4], [2,5,8,11,14,17,20,23]);
            Host host = new(new Dictionary<string, object>
            {
                ["type"] = method, ["strata"] = null, ["g"] = null, ["gamma"] = .95,
                ["en"] = f[0], ["em"] = f[1], ["es"] = f[2], ["cn"] = f[3], ["cm"] = f[4], ["cs"] = f[5]
            });
            ITemplateProcessor processor = new StatsDirect.TemplateProcessing.TemplateProcessor(host);
            processor.Execute(Load("Effect"), new ParameterBag());
            var report = (ReportTemplateAndParameters)host.FirstReport;
            string html = new StatsDirect.TemplateProcessing.CreoleHtmlReportRenderer().Render(host, report.Template.Content, report.Parameters);
            var text = System.Text.RegularExpressions.Regex.Replace(System.Net.WebUtility.HtmlDecode(
                System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ");
            Check(new[] { 2, 4, 7 }.All(i => text.Contains($"Excluded stratum {i} because a group has fewer than two subjects.")),
                "3 " + method + " identifies all omitted studies in the rendered report");
            string script = RScriptWriter.Write(Record(host.LastRun), null, null).Text;
            string printed = RunR(script, Path.Combine(folder, "3-writer-" + method));
            Check(printed.Contains("stratum 2, stratum 4, stratum 7") && printed.Contains("Begg-Mazumdar"),
                "3 " + method + " identifies the same exclusions in the generated script");
        }

        Replay("1", "meta-incidence-rate-ratio", """
            pt1 <- c(2, 1, 1, 2, 2, 2, 2, 1, 1)
            a <- c(2, 3, 4, 5, 6, 7, 8, 9, 10)
            pt2 <- c(2, 1, 2, 2, 1, 1, 2, 2, 1)
            b <- c(2, 3, 4, 5, 6, 7, 8, 9, 10)
            strata <- paste("row", seq_along(a))
            confidence <- 0.95
            exact_meta <- FALSE
            continuity <- 0
            """, "has('tau = 0  P = 1'), identical(bias_figures$begg, c(0, 1))");

        foreach (string offset in new[] { "0", "6e14", "-6e14" })
        foreach (bool paired in new[] { false, true })
            Replay($"begg-{offset}-{paired}", "meta-summary", $"""
                or <- {offset} + rep(c(0, 1), each = 4)
                half <- {(paired ? "c(1:4,4:1)" : "1:8")}
                lower <- or - half
                upper <- or + half
                se_in <- study <- NULL
                exact_meta <- FALSE
                confidence <- .95
                type <- "otherDifference"
                """, paired ? "abs(kt$estimate) < 1e-14, abs(kt$p.value - 1) < 1e-14" :
                    "abs(kt$estimate - 4/7) < 1e-14, abs(kt$p.value - .06101190476190477) < 1e-14");

        Replay("3", "effect", """
            en <- c(2, 2, 2, 5, 2, 4, 1, 4)
            em <- c(3, 2, 5, 2, 3, 3, 1, 2)
            es <- c(4, 5, 4, 5, 4, 4, 3, 1)
            cn <- c(3, 1, 3, 1, 5, 2, 4, 3)
            cm <- c(3, 3, 1, 3, 2, 1, 4, 4)
            cs <- c(2, 5, 8, 11, 14, 17, 20, 23)
            gin <- NULL
            trial <- paste("row", seq_along(en))
            confidence <- 0.95
            type <- "d"
            exact_meta <- FALSE
            """, "has('row 2, row 4, row 7'), identical(trial, paste('row', c(1,3,5,6,8))), has('Pooled d+ = 0.09051'), has('tau = 0.6')");

        Replay("3-gap", "effect", """
            en <- c(4, NA, 1, 5)
            cn <- c(4, NA, 3, 5)
            gin <- c(.1, NA, .2, .3)
            trial <- es <- cs <- em <- cm <- NULL
            confidence <- 0.95
            type <- "g"
            exact_meta <- FALSE
            """, "has('subjects: stratum 2'), identical(trial, c('stratum 1', 'stratum 3'))");

        Replay("3-none", "effect", """
            en <- c(1, 3)
            cn <- c(2, 1)
            trial <- c("100% example", "")
            es <- cs <- c(NA, 2)
            em <- cm <- c(1, 1)
            gin <- NULL
            confidence <- 0.95
            type <- "m"
            exact_meta <- FALSE
            """, "has('100% example, stratum 2'), has('No study can be pooled.'), k == 0");

        Replay("6", "mantel", """
            smokers <- c(1, 4, 3, 3, 3, 5, 2, 4, 5, 1, 4, 3, 5, 3)
            smokers_cancer <- c(1, 2, 2, 2, 3, 5, 2, 4, 5, 1, 4, 3, 1, 1)
            nonsmokers <- c(1, 1, 5, 5, 4, 5, 5, 4, 5, 4, 2, 2, 2, 3)
            nonsmokers_cancer <- c(1, 1, 1, 5, 3, 2, 3, 3, 2, 2, 1, 2, 1, 3)
            strata <- paste("row", seq_along(smokers))
            confidence <- 0.95
            exact_meta <- FALSE
            continuity <- 0
            delay_cc <- FALSE
            """, "has('tau = -0.434122'), has('P = 0.0622')");

        Replay("7", "time-series-summary", """
            time <- c(2.2, 0.2, 0.8, 2.9, 3.7, 1.6, 1.1, 1, 1.5)
            zidovudine <- c(0.6, 0.9, 0.4, 3.8, 0.1, 0.3, 2.5, 1.9, 2.1)
            patient <- c("group A", "group B", "group C", "group A", "group A", "group C", "group C", "group C", "group B")
            group <- c("group A", "group B", "group B", "group A", "group A", "group A", "group B", "group B", "group B")
            confidence <- 0.95
            zero_at_start <- TRUE
            """, "has('Mean (SD) area under curve (AUC): 2 (2.49)'), has('AUC difference ( 95% CI): 0.68')");

        Replay("7-gap", "time-series-summary", """
            time <- c(1,2,1,2,3,3,3)
            zidovudine <- c(1,2,1,3,NA,NA,NA)
            patient <- c("a","a","b","b","a","c","d")
            group <- c(rep("kept",6),"omitted")
            confidence <- .95
            zero_at_start <- TRUE
            """, "nrow(d) == 6, identical(names(aucs), 'kept'), identical(unname(aucs$kept), c(2, 2.5)), has('left out: omitted')");
        Replay("7-duplicate", "time-series-summary", """
            time <- c(1,1,2,1,2,3)
            zidovudine <- c(1,1,2,3,4,NA)
            patient <- c("a","a","a","b","b","b")
            group <- NULL
            confidence <- .95
            zero_at_start <- FALSE
            """, "nrow(d) == 4, mean(d$Zidovudine[d$Time==1])==2, identical(unname(aucs$All), c(1.5,3.5))");
        Replay("7-empty", "time-series-summary", """
            time <- 1:3
            zidovudine <- rep(NA_real_,3)
            patient <- rep("a",3)
            group <- NULL
            confidence <- .95
            zero_at_start <- TRUE
            """, "nrow(d) == 0, length(aucs) == 0, has('No observations available')");

        Replay("8", "rate-direct", """
            deaths <- c(3, 10, 12, 1, 3, 9, 2, 11, 9, 10)
            person_time <- c(11, 11, 11, 11, 11, 11, 11, 11, 11, 11)
            reference <- c(2, 8, 3, 6, 8, 1, 4, 12, 11, 9)
            age <- paste("row", seq_along(deaths))
            per <- "1"
            conf <- 0.95
            """, "has('standard error of R = *'), has('standard error of R = 0.095414'), has('0.520039 to 0.906324')");

        Replay("9", "agreement", """
            raters <- list("data1" = c(0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1),
              "data2" = c(0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1))
            confidence <- 0.95
            """, "has('random effects) = * (95% CI = * to *'), has('within-subjects standard deviation = 0')");

        Replay("11", "cox-regression", """
            time <- c(NA, 0.02, 0.01, 0.03, 0.02, 0.04, 0.03, 0.05)
            censor <- c(NA, 0, 1, 1, 0, 1, 1, 0)
            predictors <- list("predictors1" = c(NA, 0.05, 0.03, 0.04, 0.02, 0.03, 0.01, 0.02),
              "predictors2" = c(NA, 0.06, 0.05, 0.07, 0.06, 0.08, 0.07, 0.09),
              "predictors3" = c(NA, 0.04, 0.01, 0.05, 0.01, 0.05, 0.01, 0.01),
              "predictors4" = c(NA, 0.05, 0.03, 0.04, 0.02, 0.03, 0.01, 0.02))
            stratum <- c(NA, "group A", "group B", "group C", "group C", "group A", "group B", "group B")
            confidence <- NULL
            """, "df == 2, has('predictors3, predictors4'), has('P = 0.1667'), any(gsub(' +',' ',lines) == 'predictors4 * *')");

        Replay("11-matched", "conditional-logistic", """
            stratum <- rep(1:4, each = 2)
            case <- rep(c(1, 0), 4)
            x <- c(1, 0, 0, 1, 1, 0, 0, 1)
            predictors <- list(x = x, bySet = stratum, alias = 2*x + stratum)
            confidence <- 0.95
            # This direct recipe test bypasses the writer. Supply its ordinary fit metadata.
            sd_unavailable <- ""
            sd_unstable <- FALSE
            """, "!sd_unstable, !nzchar(sd_unavailable), identical(names(coef(fit)), 'x'), has('bySet * error: drop'), has('alias * error: drop'), is.na(s['alias','coef']), all(is.na(ci['alias',]))");

        Replay("11-flat", "cox-regression", """
            time <- 1:6
            censor <- rep(1, 6)
            predictors <- list(flat = rep(2, 6))
            stratum <- NULL
            confidence <- 0.95
            """, "df == 0, has('Dropped predictors'), any(gsub(' +',' ',lines) == 'flat * *'), has('First baseline rows')");

        Replay("12a", "unpaired-t", """
            high <- c(1.6, 1.6, 1.6, 1.6)
            high_title <- "data1"
            low <- c(1.6, 1.6, 1.6, 1.6)
            low_title <- "data2"
            confidence <- 0.95
            """, "has('t = *'), has('t(d) = *'), has('difference between means = 0 to 0'), has('F test not calculated')");

        Replay("12b", "zunpaired", """
            samples <- list("data1" = c(0.1, 0.1, 0.1, 0.1),
              "data2" = c(0.1, 0.1, 0.1, 0.1))
            confidence <- 0.95
            """, "has('z = *'), has('standard error is zero'), has('interval for the difference = 0 to 0')");

        Replay("12c", "grouped-covariance", """
            gcd <- list(
              list("group 1" = c(0.03, 0.05), c(0.01, 0.01), c(0.01, 0.01)),
              list("group 2" = c(0.06, 0.01), c(0.01, 0.01), c(0.01, 0.01)),
              list("group 3" = c(0.03, 0.05), c(0.01, 0.01), c(0.01, 0.01)))
            confidence <- 0
            mx0 <- 0x1.3a06d3a06d3ap-5
            """, "has('P = *'), has('Vertical separation = 0'), has('Corrected Y means')");

        Replay("12d", "abridged-lifetable", """
            n <- c(1, 1)
            P <- c(3, 4, 5)
            D <- c(3, 3, 2)
            a <- c(0.3, 0.3)
            u <- c(1, 1, 1)
            confidence <- 0.95
            """, "has('= 0.85'), has('to more than 2'), has('at birth = 1.381389'), has('to *')");

        Replay("12e", "log-rank", """
            stage <- c("group A", "group B", "group C", "group B", "group A", "group A")
            time <- c(0.3, 0.1, 0.1, 0.1, 0.1, 0.1)
            dead <- c(0, 1, 0, 1, 1, 0)
            stratum <- c("group A", "group B", "group C", "group B", "group C", "group C")
            scores <- c(3, 7, 1)
            confidence <- 0.95
            wt_method <- "2"
            """, "has('COMBINED STRATA'), has('overall chi-square = *'), has('Chi-square for trend = 0.5')");

        Replay("12f", "log-rank", """
            stage <- c("group A", "group B", "group A")
            time <- c(4, 8, 7)
            dead <- c(0, 1, 0)
            stratum <- c("group A", "group B", "group B")
            scores <- NULL
            confidence <- 0.95
            wt_method <- "2"
            """, "has('nobody died with both groups at risk'), has('COMBINED STRATA'), has('overall chi-square = *')");

        Replay("12g", "wei-lachin", """
            group <- c("group A", "group B", "group A", "group A", "group B", "group A", "group A")
            times <- list("scrapTimes" = c(0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1))
            censor <- list("scrapCensor" = c(1, 1, 1, 1, 1, 1, 1))
            """, "has('rank = 0'), has('stochastic ordering z = *'), has('chi-square omnibus statistic = 0')");

        Replay("12h", "effect", """
            en <- c(2, NA, 1, 2, 3, 1, 1, 2)
            em <- c(1, NA, 1, 1, 2, 3, 1, 2)
            es <- c(3, NA, 3, 3, 3, 3, 3, 3)
            cn <- c(3, NA, 3, 3, 3, 1, 3, 1)
            cm <- c(2, NA, 3, 1, 3, 1, 3, 1)
            cs <- c(1, NA, 2, 3, 4, 5, 6, 7)
            gin <- NULL
            trial <- c("row 1", "", "row 2", "row 3", "row 4", "row 5", "row 6", "row 7")
            confidence <- 0.95
            type <- "d"
            exact_meta <- FALSE
            """, "has('row 2, row 5, row 6, row 7'), k == 3, has('Pooled d+ = -0.202103'), !has('Begg-Mazumdar')");

        Replay("12i", "effect", """
            en <- c(2, 1, NA, 2)
            em <- NULL
            es <- NULL
            cn <- c(2, 1, NA, 1)
            cm <- NULL
            cs <- NULL
            gin <- c(1, 1, NA, 2)
            trial <- c("row 1", "row 2", "", "row 3")
            confidence <- 0.95
            type <- "g"
            exact_meta <- FALSE
            """, "has('row 2, row 3'), k == 1, has('0.56419'), !has('Begg-Mazumdar')");

        Replay("12j", "linearized-estimates", """
            kwh <- c(NA, 3, 3)
            size <- c(NA, 3, 3)
            model <- "0"
            """, "has('At least three complete pairs'), all(is.na(linearized_result)), has('A = *')");

        Replay("12k", "multiple-linear-regression", """
            outcome <- c(0.02, 0.01, 0.02)
            predictors <- list("predictors1" = c(0.02, 0.01, 0.02),
              "predictors2" = c(0.02, 0.01, 0.01),
              "predictors3" = c(0.01, 0.01, 0.01))
            weights <- NULL
            confidence <- 0.95
            intercept <- FALSE
            kept <- list(FALSE, TRUE, TRUE)
            selector <- "maximumF"
            """, "has(\"Mallows' Cp = *\"), has('Selected variables: predictors2, predictors3'), has('F = 8.5')", "multiple-linear-regression-best-subset");

        Replay("12l", "crosstabs-strata", """
            rows <- c("group A", "group B")
            rows_title <- "c1"
            columns <- c("group A", "group B")
            columns_title <- "c2"
            strata <- c("group A", "group B")
            strata_title <- "c3"
            confidence <- 0.95
            study_type <- "casecontrol"
            symmetrical <- list(FALSE)
            exact_meta <- FALSE
            continuity <- 0
            delay_cc <- FALSE
            """, "has('Bias assessment plot not drawn'), has('Pooled odds ratio = *'), has('Exact Fisher one sided P = *, two sided P = *')", "mantel");

        // A study that is named below the last figures, and one between them without a correlation
        Replay("13", "meta-correlation", """
            r <- c(0.8, 0.4, NA, 0.5, 0.6)
            n <- c(10, 11, 12, 13, 14)
            study <- c("first", "second", "third", "fourth", "fifth", "sixth")
            confidence <- 0.95
            exact_meta <- FALSE
            """, "has('fifth'), !has('third'), !has('sixth')");

        // The plots of a Cox regression from which every predictor has been dropped: one curve, one for each stratum, and the same curve for both groups
        Replay("14-flat", "cox-regression", """
            time <- 1:6
            censor <- rep(1, 6)
            predictors <- list(flat = rep(2, 6))
            stratum <- NULL
            confidence <- 0.95
            split <- NULL
            use_tics <- TRUE
            use_markers <- TRUE
            """, "!length(sd_kept), curve_count == 1", "cox-regression-plots");

        Replay("14-strata", "cox-regression", """
            time <- 1:6
            censor <- rep(1, 6)
            predictors <- list(flat = rep(2, 6))
            stratum <- rep(c("a", "b"), 3)
            confidence <- 0.95
            split <- NULL
            use_tics <- FALSE
            use_markers <- TRUE
            """, "!length(sd_kept), curve_count == 2", "cox-regression-plots");

        Replay("14-groups", "cox-regression", """
            time <- 1:5
            censor <- c(0, 0, 1, 1, 1)
            predictors <- list(x = c(0, 0, 1, 1, 1))
            stratum <- NULL
            confidence <- 0.95
            split <- NULL
            use_tics <- FALSE
            use_markers <- TRUE
            """, "!length(sd_kept), curve_count == 2, identical(curves$surv[, 1], curves$surv[, 2])", "cox-regression-plots");

        // A polynomial through every point, for an outcome that varies and for one that does not
        Replay("15", "polynomial-regression", """
            kwh <- c(0.02, 0.01, 0.02, 0.01)
            size <- c(0.05, 0.03, 0.05, 0.03)
            degree <- "3"
            confidence <- 0.95
            """, "has('Durbin-Watson test statistic = *'), has('Root MSE = 0'), has('F = Infinity'), has('R2 = 100%')");

        Replay("15-flat", "polynomial-regression", """
            kwh <- rep(0.1, 6)
            size <- c(0.3, 0.1, 0.2, 0.6, 0.4, 0.7)
            degree <- "2"
            confidence <- 0.95
            """, "has('Durbin-Watson test statistic = *'), has('F = *'), has('b1 = 0 '), has('b0 = 0.1 ')");

        // The centred outcome is orthogonal to all three columns of the quadratic design.
        Replay("15-origin", "polynomial-regression", """
            size <- 1:8
            kwh <- 1e15 + c(0,-1,-1,0,-1,0,0,-1)
            degree <- "2"
            confidence <- level <- .95
            """, "!perfect, abs(ssres-2)<1e-12, abs(f[1])<1e-12, has('P = 1'), has('R2 = 0%'), all(estimate[, 'fit']==1e15-.5)", "polynomial-regression-plots");

        // The diagonal of the linear fit projection at x = 5 is 17/165.
        // An isolated change d leaves RSS = d^2 (1 - 17/165), including
        // a shift or change of units in the predictor and a linear trend.
        foreach (string recipe in new[] { "simple-linear-regression", "simple-regression-anova" })
        {
            bool simple = recipe == "simple-linear-regression";
            string prefix = "i <- 1:10; confidence <- level <- .95\n";
            Replay(recipe + "-shifted", recipe, prefix + """
                weight <- x <- 1e14+i
                increase <- y <- 1e14*i+.5*(i==5)
                """, "abs(deviance(fit)-37/165)<1e-12, fit$rank==2L, " +
                (simple ? "abs(ct$statistic/1e14/sqrt(82.5*8*165/37)-1)<1e-12, all(is.finite(estimate$se.fit))"
                    : "abs(regression_anova['f']/1e28/(82.5*8*165/37)-1)<1e-12"),
                simple ? "simple-linear-regression-se-ci-plot" : null);
            Replay(recipe + "-day", recipe, prefix + """
                weight <- x <- 46000+i*2^-24
                increase <- y <- i+2^-15*(i==5)
                """, "abs(deviance(fit)*2^30-148/165)<1e-9");
            Replay(recipe + "-exact", recipe, prefix + """
                weight <- x <- 3*i
                increase <- y <- 1e10*i+100
                """, "deviance(fit)==0, abs(coef(fit)[1]-100)<1e-10" +
                (simple ? ", is.null(ct$statistic)" : ""));
            Replay(recipe + "-baseline", recipe, prefix + """
                weight <- x <- i
                increase <- y <- 1e12+3*i+(i==5)
                """, "abs(deviance(fit)-148/165)<1e-12");
            // Exact rational reference on these binary64 inputs.
            Replay(recipe + "-fractional", recipe, prefix + """
                weight <- x <- 1e-6*i
                increase <- y <- 1e14*i+.5*(i==5)
                """, "abs(deviance(fit)-.2618610047455942)<1e-12");
        }
        foreach (string recipe in new[] { "linearized-estimates", "linearized-regression-anova" })
            Replay(recipe + "-trend", recipe, """
                i <- 1:10
                model <- 2
                size <- x <- 1/i
                kwh <- y <- 1/(2^47*i+.5*(i==5))
                """, "abs(deviance(fit)-37/165)<1e-12, abs(coef(fit)[1]-1/15)<1e-12");

        foreach (var (slope, delta, probability) in new[] { (12, 132, ".0503460472227408"), (24, 262, ".0488881183187492") })
            Replay("simple-tail-" + slope, "simple-linear-regression", $"""
                i <- 1:10
                weight <- i
                increase <- 1e14 + ({slope}*i + {delta}*(i==5))/64
                confidence <- .95
                """, $"abs(ct$p.value-{probability})<1e-12, abs(reported$fstatistic[1]-ct$statistic^2)<1e-12");
        foreach (string recipe in new[] { "multiple-linear-regression", "polynomial-regression" })
        {
            string fraction = recipe == "multiple-linear-regression" ? "148/165" : "128/165";
            string prefix = "i <- 1:10; intercept <- TRUE; weights <- NULL; degree <- 2; confidence <- .95\n";
            Replay(recipe + "-day", recipe, prefix + """
                size <- 46000+i*2^-24
                predictors <- list(x=size)
                kwh <- outcome <- i+2^-15*(i==5)
                """, $"abs(ssres*2^30-{fraction})<1e-9");
            Replay(recipe + "-shifted", recipe, prefix + """
                size <- 1e14+i
                predictors <- list(x=size)
                kwh <- outcome <- 1e14*i+.5*(i==5)
                """, $"abs(4*ssres-{fraction})<1e-12");
        }


        // The slope and intercept must be removed together. Reversing the
        // input order and negating either axis preserves the residual sum.
        foreach (string recipe in new[] { "simple-linear-regression", "simple-regression-anova",
            "linearized-estimates", "linearized-regression-anova" })
        {
            string data = recipe switch
            {
                "simple-linear-regression" => "i <- 1:10; weight <- i+4; increase <- 1e14*i+.5*(i==5); confidence <- .95",
                "simple-regression-anova" => "i <- 10:1; x <- i-5; y <- -(1e14*i+.5*(i==5))",
                "linearized-estimates" => "i <- 10:1; model <- 2; size <- -1/(i+4); kwh <- 1/(2^47*(i-5)+.5*(i==5))",
                _ => "i <- 1:10; model <- 2; x <- 1/i; y <- -1/(2^47*(i-5)+.5*(i==5))"
            };
            Replay(recipe + "-two-origins", recipe, data, "abs(deviance(fit)-37/165)<1e-12");
        }

        // Rescaling the observations by a power of two does not erase
        // the eight-step departure in the fifth observation.
        foreach (int bits in new[] { 30, 48 })
        foreach (string recipe in new[] { "simple-linear-regression", "simple-regression-anova",
            "multiple-linear-regression", "polynomial-regression", "linearized-estimates", "linearized-regression-anova" })
        {
            string data = $"""
                i <- 1:10
                weight <- size <- x <- i
                increase <- kwh <- outcome <- y <- (1e14*i+.5*(i==5))/2^{bits}
                confidence <- .95
                predictors <- list(X=x)
                degree <- 2
                intercept <- TRUE
                weights <- NULL
                """;
            if (recipe.StartsWith("linearized", StringComparison.Ordinal))
                data += $"\nmodel <- 2; size <- x <- 1/i; kwh <- y <- 2^{bits}/(2^46*i+.5*(i==5))";
            string fraction = recipe == "polynomial-regression" ? "32/165" : "37/165";
            Replay(recipe + "-units-" + bits, recipe, data, $"!perfect, abs(deviance(fit)*2^{2 * bits}-{fraction})<1e-12");
        }

        // Residuals of +/-.5 around a large exactly representable trend remain measurable.
        Replay("15-large-slope", "polynomial-regression", """
            size <- 1:8
            kwh <- 1.1e14 * size + c(0,-1,-1,0,-1,0,0,-1)
            degree <- "2"
            confidence <- .95
            """, "!perfect, abs(ssres-2)<1e-12, abs(s[1,1]+.5)<1e-12, is.finite(f[1])");

        Replay("10a-large-slope", "multiple-linear-regression", """
            outcome <- 1.1e14 * (1:8) + c(0,-1,-1,0,-1,0,0,-1)
            predictors <- list(x=1:8, q=(1:8)^2)
            intercept <- TRUE
            weights <- NULL
            confidence <- .95
            """, "!perfect, abs(ssres-2)<1e-12, abs(s[1,1]+.5)<1e-12, is.finite(f[1])");

        Replay("10a-origin", "multiple-linear-regression", """
            outcome <- 1e15 + c(0,-1,-1,0,-1,0,0,-1)
            predictors <- list(x=1:8)
            intercept <- TRUE
            weights <- rep(2,8)
            confidence <- .95
            """, "!perfect, abs(ssres-4)<1e-12, abs(f[1])<1e-12, has('R2 = 0%')");

        Replay("15-rescaled", "polynomial-regression", """
            size <- (1:8)/2
            kwh <- 1.1e14 * (1:8) + c(0,-1,-1,0,-1,0,0,-1)
            degree <- "2"
            confidence <- .95
            """, "!perfect, abs(ssres-2)<1e-12, abs(s[1,1]+.5)<1e-12, is.finite(f[1])");

        Replay("10a-rescaled", "multiple-linear-regression", """
            outcome <- 1.1e14 * (1:8) + c(0,-1,-1,0,-1,0,0,-1)
            predictors <- list(x=(1:8)/2, q=((1:8)/2)^2)
            intercept <- TRUE
            weights <- NULL
            confidence <- .95
            """, "!perfect, abs(ssres-2)<1e-12, abs(s[1,1]+.5)<1e-12, is.finite(f[1])");

        Replay("15-decimal", "polynomial-regression", """
            size <- (1:8)/10
            kwh <- 1.1e14 * (1:8) + c(0,-1,-1,0,-1,0,0,-1)
            degree <- "2"
            confidence <- .95
            """, "!perfect, ssres>0, is.finite(f[1])");

        Replay("10a-decimal", "multiple-linear-regression", """
            outcome <- 1.1e14 * (1:8) + c(0,-1,-1,0,-1,0,0,-1)
            predictors <- list(x=(1:8)/10, q=((1:8)/10)^2)
            intercept <- TRUE
            weights <- NULL
            confidence <- .95
            """, "!perfect, ssres>0, is.finite(f[1])");

        Replay("10a-wide-unit", "multiple-linear-regression", """
            outcome <- 1.1e14 * (1:8) + c(0,-1,-1,0,-1,0,0,-1)
            predictors <- list(x=(1:8)*65536)
            intercept <- TRUE
            weights <- NULL
            confidence <- .95
            """, "!perfect, abs(ssres-2)<1e-12, abs(s[1,1]+.5)<1e-12, is.finite(f[1])");

        Replay("15-wide-unit", "polynomial-regression", """
            size <- (1:8)*65536
            kwh <- 1.1e14 * (1:8) + c(0,-1,-1,0,-1,0,0,-1)
            degree <- "2"
            confidence <- .95
            """, "!perfect, abs(ssres-2)<1e-12, abs(s[1,1]+.5)<1e-12, is.finite(f[1])");

        Replay("15-aliased", "polynomial-regression", """
            size <- c(1:10,1000)
            kwh <- 1:11
            degree <- "6"
            confidence <- .95
            """, "fit$rank < 7, nrow(s)==fit$rank, has('Reduced model in centred powers'), has('Root MSE')");

        Replay("15-scaled-line", "polynomial-regression", """
            size <- 1:8
            kwh <- 1e16 + 1.1e14 * size
            degree <- "2"
            confidence <- .95
            """, "perfect, ssres == 0, s[1,1] == 1e16, s[2,1] == 1.1e14");

        Replay("15-line", "polynomial-regression", """
            size <- (1:8)/2
            kwh <- 100 + 2 * size
            degree <- "2"
            confidence <- .95
            """, "perfect, ssres==0, has('b0 = 100 '), has('b1 = 2 '), has('F = Infinity')");

        Replay("10a-print", "multiple-linear-regression", """
            outcome <- 3000 + c(1,4,9,8,1,33,12,1)
            predictors <- list(x=1:8)
            intercept <- TRUE
            weights <- NULL
            confidence <- .95
            """, "!perfect, has('t value'), has('Analysis of Variance Table')");

        // A half-range of one still requires transforming the origin back.
        Replay("15-shift", "polynomial-regression", """
            size <- seq(0, 2, .25)
            kwh <- 1 + 2 * size
            degree <- "6"
            confidence <- .95
            """, "perfect, max(abs(s[,1]-c(1,2,rep(0,5))))<1e-12, all(is.na(s[3:7,4])), has('b0 = 1 ')");

        // All three draws for A have Gini below its observed value. BCa cannot be computed.
        Replay("gini-few", "gini", """
            samples <- list(A=c(1,2,3), B=c(1,1,4))
            weights <- NULL
            confidence <- .95
            boots <- 3L
            seed <- 4L
            """, "has('Analysis for B:'), has('BCa interval unavailable'), has('Unbiased percentile 95% CI = 0.125 to 0.285714'), has('Unbiased percentile 95% CI = 0.333333 to 0.5'), abs(G-1/3)<1e-10");

        // Two equal means from summary figures: t is 0, and the standard error of their difference is still there
        Replay("17", "unpaired-t-summary", """
            n1 <- 2
            xbar1 <- 2
            s1 <- 2
            n2 <- 2
            xbar2 <- 2
            s2 <- 9
            confidence <- 0.95
            """, "sum(grepl('Combined standard error = 6.519202 ', lines, fixed = TRUE)) == 2, !has('NaN')");

        // Several variables in one run: the script gives the figures of every one of them, as the report does.
        RecordCells several = new(
            new object[] { "a", 3d, 1d, null, 5d, 2d, 8d, 6.5 }, new object[] { "b", .1, .1, .1, .1, .1, .1, .1 },
            new object[] { "c", null, null, 4d, null, null, null, null }, new object[] { "d", -1.5, 1d, 2d, null, -1d, 1d, 3d },
            new object[] { "e", 7d, 1d, 2d, 9d, 4d, 1d, 3d }, new object[] { "weight", 2d, 1d, 3d, 1d, null, 4d, 0d });
        var (summaryRun, summaryOutput) = Run("WeightedUnivariateSummary", new()
        {
            ["data"] = Select539(several, 8, 0, 1, 2, 3, 4), ["weights"] = Select539(several, 8, 5), ["gamma"] = .9,
            ["report-centile-type"] = "1", ["report-udca"] = .1, ["report-udcb"] = .8, ["output-to-frame"] = false
        });
        string summaryText = Replay539(summaryRun, "stopifnot(length(summary_results) == 5)", Path.Combine(folder, "16-summary"));
        int compared = 0;
        foreach (ParameterBag field in DeferredBags538(summaryOutput.ParameterBag).Where(bag => bag.ContainsKey("title") && bag.ContainsKey("*results")))
        {
            string title = Convert.ToString(field["title"].AsObject, inv);
            // one line of a table with a column for each variable
            var line = System.Text.RegularExpressions.Regex.Matches(summaryText, "(?m)^" + System.Text.RegularExpressions.Regex.Escape(title) + @"((?:[ ]+(?:\*|-?[0-9.]+))+)\s*$").Single();
            string[] printed = line.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            IList<ParameterBag> native = Rows539(field, "*results");
            Check(printed.Length == 5 && native.Count == 5, "16 " + title + " is printed for every variable");
            for (int k = 0; k < 5; k++)
            {
                string figure = printed[k];
                object value = native[k]["result"].AsObject;
                bool none = value is string text ? text.Trim() == "*" : Convert.ToDouble(value, inv) == Constant.MISSING;
                Check(none ? figure == "*" : figure != "*" && Math.Abs(double.Parse(figure, inv) - Num539(native[k], "result")) <= 5.1e-7,
                    "16 " + title + " of variable " + (k + 1) + ": the script's " + figure + " is the report's " + Convert.ToString(value, inv));
                compared++;
            }
        }
        Check(compared == 110, "16 the script prints the 22 statistics of five variables, " + compared + " figures");

        var (giniRun, giniOutput) = Run("Gini", new() { ["data"] = Select539(several, 8, 0, 1, 4), ["gamma"] = .95, ["boots"] = 200, ["seed"] = 7 });
        string giniText = Replay539(giniRun, "stopifnot(length(samples) == 3)", Path.Combine(folder, "16-gini"));
        var coefficients = System.Text.RegularExpressions.Regex.Matches(giniText, @"(?m)^Gini coefficient = (\S+)");
        var unbiased = System.Text.RegularExpressions.Regex.Matches(giniText, @"(?m)^Unbiased estimator of population Gini coefficient = (\S+)");
        IList<ParameterBag> giniNative = Rows539(giniOutput.ParameterBag, "*data");
        Check(giniNative.Count == 3 && coefficients.Count == 3 && unbiased.Count == 3 && Enumerable.Range(0, 3).All(k =>
            Math.Abs(double.Parse(coefficients[k].Groups[1].Value, inv) - Num539(giniNative[k], "gini")) <= 5.1e-7 &&
            Math.Abs(double.Parse(unbiased[k].Groups[1].Value, inv) - Num539(giniNative[k], "gini-unbiased")) <= 5.1e-7),
            "16 the script gives the Gini coefficients of all three variables");
    }
}
