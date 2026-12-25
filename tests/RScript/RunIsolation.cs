using System.Diagnostics;
using System.Reflection;
using System.Text;
using StatsDirect.Configuration;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;

internal static partial class Program
{
    private static void CheckRIsolation()
    {
        string previous = Environment.GetEnvironmentVariable("STATSDIRECT_USER_DATA_ROOT");
        string profile = Path.Combine(TemporaryRoot, "R isolation étudiant");
        Environment.SetEnvironmentVariable("STATSDIRECT_USER_DATA_ROOT", profile);
        try
        {
            string work = Directory.CreateDirectory(SDConfiguration.MyStatsDirectRFolder).FullName;
            string[] sentinels = { "script.r", "error.txt", "results.txt", "metafile1.svg" };
            foreach (string file in sentinels) File.WriteAllText(Path.Combine(work, file), "keep " + file);

            double[] x = Enumerable.Range(1, 20).Select(i => (double)i).ToArray();
            double[] y = x.Select(v => v + Math.Sin(.3 * v)).ToArray();
            double[] z = x.Select(v => Math.Sin(.8 * v)).ToArray();
            x[1] = z[2] = Constant.MISSING;
            ParameterBag Fit(string formula, bool extra, bool omitFifth)
            {
                var predictor = x.ToArray();
                if (omitFifth) predictor[4] = Constant.MISSING;
                var inputs = new DataFrame(Column("x", predictor));
                if (extra) inputs.Variables.Add(Column("z", z));
                return Run("LOESS", new()
                {
                    ["outcome"] = new DataFrame(Column("y", y)), ["predictors"] = inputs, ["model"] = formula,
                    ["title"] = "y vs x", ["ylab"] = "y", ["xlab"] = "x", ["span"] = .8, ["degree"] = "2",
                    ["plotFits"] = false, ["plotFitsAndCi"] = false, ["saveFitsAndSe"] = false, ["saveRScript"] = false
                }).output.ParameterBag;
            }

            foreach (bool transformed in new[] { false, true })
            {
                var expected = Fit("y~x", false, transformed);
                var actual = Fit(transformed ? "y~I(ifelse(x == 5, NA, x))" : "y~x", true, false);
                foreach (string name in new[] { "residuals", "fits", "sefits" })
                {
                    double[] Read(ParameterBag results) => ((DoubleVariable)results[name].AsDataFrame.Variables.Single()).Data;
                    var values = Read(actual);
                    Check(values.Length == 20 && values[1] == Constant.MISSING && values[2] != Constant.MISSING &&
                        (!transformed || values[4] == Constant.MISSING) && values.SequenceEqual(Read(expected)),
                        "LOESS realigns " + name + " to the fitted rows, including unused z and transformation=" + transformed);
                }
                Check(expected["metafile1"].AsObject is ReportVectorPicture chart && chart.Svg.Contains("<svg"),
                    "LOESS report keeps its embedded SVG once the private run has ended");
            }
            CheckTemplateOverlap();
            CheckTemplateStop();
            Check(sentinels.All(file => File.ReadAllText(Path.Combine(work, file)) == "keep " + file),
                "user files with the former template names survive successful and failed template runs");
            Check(Directory.GetFiles(work).Length == sentinels.Length, "the template runner leaves no worksheet data in the R folder");

            string[] codes = { @"C:\temp\new", "β\"ο", "a\tb\nc\r", @"A\trial", "line\u0001end" };
            var frame = new DataFrame(new VariantVariable(codes.Cast<object>().ToArray(), "codes"));
            var source = new StringBuilder();
            RConvert.ToR(source, "copied.data", frame, FrameType.Long);
            source.AppendLine("\nfor (value in codes) cat(paste(as.integer(charToRaw(enc2utf8(value))), collapse=' '), '\\n', sep='')");
            string[] bytes = RunR(source.ToString(), Path.Combine(TemporaryRoot, "quoted")).Trim().Split('\n').Select(row => row.Trim()).ToArray();
            Check(bytes.SequenceEqual(codes.Select(v => string.Join(" ", Encoding.UTF8.GetBytes(v)))),
                "clipboard R export preserves literal backslashes, Unicode, quotes, controls and line breaks byte for byte");
        }
        finally { Environment.SetEnvironmentVariable("STATSDIRECT_USER_DATA_ROOT", previous); }
    }

    private static void CheckTemplateOverlap()
    {
        Type type = typeof(RController).GetNestedType("TemplateRun", BindingFlags.NonPublic);
        string[] folders;
        using (var first = (IDisposable)Activator.CreateInstance(type))
        using (var second = (IDisposable)Activator.CreateInstance(type))
        using (var bad = (IDisposable)Activator.CreateInstance(type))
        {
            Process Start(IDisposable run, string source) => (Process)type.GetMethod("Start").Invoke(run, new object[] { source, null });
            ParameterBag Read(IDisposable run, Process child) => (ParameterBag)type.GetMethod("Results").Invoke(run, new object[] { child.ExitCode });
            using var a = Start(first, "writeLines(c('start~names','n','start~data','15'), 'results.txt')\nSys.sleep(1)");
            using var b = Start(second, "writeLines(c('start~names','n','start~data','33'), 'results.txt')");
            using var fail = Start(bad, "stop('synthetic error')");
            var all = new[] { a, b, fail };
            folders = all.Select(child => child.StartInfo.WorkingDirectory).ToArray();
            foreach (var child in all)
                if (!child.WaitForExit(15000)) { child.Kill(true); throw new TimeoutException("R did not end."); }
            Check(folders.Distinct().Count() == 3 && Read(second, b)["n"].AsInt32 == 33 && Read(first, a)["n"].AsInt32 == 15,
                "overlapping R template runs return their own numbers in reverse consumption order");
            bool refused = false;
            try { Read(bad, fail); }
            catch (TargetInvocationException e) when (e.InnerException?.Message.Contains("synthetic error") == true) { refused = true; }
            Check(refused, "each failed template reads its own diagnostic");
        }
        Check(!folders.Any(Directory.Exists), "all three template exchanges disappeared after disposal");
    }

    private static void CheckTemplateStop()
    {
        static string Quoted(string path)
        {
            var code = new StringBuilder();
            RConvert.ToR(code, path.Replace('\\', '/'));
            return code.ToString();
        }
        string id = Path.Combine(TemporaryRoot, "child.pid"), source = Path.Combine(TemporaryRoot, "child.R");
        File.WriteAllText(source, $"writeLines(as.character(Sys.getpid()), {Quoted(id)})\nSys.sleep(12)\n");
        Process observed = null;
        var host = new Host(new())
        {
            CancelProgress = () =>
            {
                string written;
                try { written = File.ReadAllText(id); }
                catch (IOException) { return false; }   // not there yet, or R is still writing it
                if (!int.TryParse(written, out int pid)) return false;
                observed = Process.GetProcessById(pid);
                _ = observed.SafeHandle;
                return true;
            }
        };
        try
        {
            string launch = $"system2(file.path(R.home('bin'), 'Rscript.exe'), c('--vanilla', shQuote({Quoted(source)})))";
            host.GetScriptEngine("R").Run("R", launch, ScriptType.Method, host, new ParameterBag(), null, null);
            throw new Exception("R template did not stop.");
        }
        catch (StatsDirect.Utilities.TemplateOperationCancelledException)
        {
            Check(observed != null && observed.WaitForExit(3000), "cancelling an R analysis stops the nested worker too");
        }
        finally { observed?.Dispose(); }
    }
}
