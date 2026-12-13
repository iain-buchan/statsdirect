using StatsDirect.UI;
using StatsDirect.UI.Learning;

internal static partial class Program
{
    private static async Task TestAIOptionsLoading(frmMain main)
    {
        const string connecting = "Connecting to ChatGPT…", loading = "Loading available models…", checking = "Checking allowance…";
        var provider = new MockProvider("ai-options-loading") { Saved = Ada };
        var pages = new List<Uri>();
        var level = AISecurityLevel.Unrestricted;
        using var tutor = provider.Start(() => level);
        using var service = UseService(main, "AI Options loading", tutor, pages);
        provider.Set("read", "hold");
        provider.Set("models", new { first = "hold" });
        provider.Set("allowance", "hold");
        static Label Account(Form form) => Part<Label>(form, "aiAccount");
        static Button Model(Form form) => Part<Button>(form, "aiModel");
        static Label ModelStatus(Form form) => Part<Label>(form, "aiModelStatus");
        static Label Allowance(Form form) => Part<Label>(form, "aiAllowance");
        static ProgressBar Progress(Form form) => Part<ProgressBar>(form, "aiProgress");
        static bool Ended(Form form) => !Progress(form).Visible && Progress(form).MarqueeAnimationSpeed == 0;
        static void Busy(Form form, string expected)
        {
            var bar = Progress(form);
            var close = Part<Button>(form, "aiClose");
            Check(bar.Visible && bar.Style == ProgressBarStyle.Marquee && bar.MarqueeAnimationSpeed > 0 &&
                !bar.TabStop && bar.AccessibleName == expected && close.Visible && close.Enabled && form.CancelButton == close,
                "AI Options shows active progress and leaves Close and Escape usable during " + expected);
        }
        static void Capture(Form form, string state)
        {
            using var bitmap = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
            bitmap.Save(Path.Combine(artifacts, "options-" + state + ".png"));
        }
        async Task Open(Func<frmAIOptions, Task> inspect)
        {
            var done = InAIOptions(inspect);
            service.ShowAIOptions(main);
            await done;
        }
        try
        {
            using (var firstPaint = new frmAIOptions(service))
                Check(Account(firstPaint).Text == connecting && Part<Button>(firstPaint, "aiPrimary").Text == "" &&
                    firstPaint.AcceptButton == Part<Button>(firstPaint, "aiClose"), "no signed-out flash or sign-in action before Shown");
            await Open(async form =>
            {
                await Wait(() => provider.Requests("account/read") == 1, "the saved sign-in is being checked");
                Busy(form, connecting);
                Check(Account(form).Text == connecting && !Part<Button>(form, "aiPrimary").Visible &&
                    !Part<Button>(form, "aiSecondary").Visible && !Model(form).Visible && !Allowance(form).Visible,
                    "connection check hides unconfirmed account actions and data");
                Capture(form, "connecting");
            });

            await Open(async form =>
            {
                Busy(form, connecting);
                provider.Set("read", null);
                await Wait(() => provider.Requests("account/rateLimits/read") == 1 && provider.Requests("model/list") == 1,
                    "one account check leads to one pair of reads after reopening");
                Busy(form, loading);
                var model = Model(form);
                Check(Account(form).Text == Ada.Email && ModelStatus(form) is { Visible: true, Enabled: true, Text: loading } &&
                    !model.Visible && !model.Enabled && Allowance(form).Text == checking &&
                    Part<Button>(form, "aiSecondary") is { Visible: true, Enabled: true }, "the named account can sign out while both reads wait");
                int rowTop = Allowance(form).PointToScreen(Point.Empty).Y - form.Top;
                model.PerformClick();
                Check(!((ContextMenuStrip)Field(form, "modelList")).Visible && tutor.Choice == null,
                    "no model can be chosen before the list is complete");
                Capture(form, "both");
                provider.Set("models", new { first = new { data = new[] { new { id = "standard", displayName = "Standard", isDefault = true } } } });
                await Wait(() => model.Enabled && model.Text == "ChatGPT's default (Standard)", "the model picker works as soon as the list arrives");
                Busy(form, checking);
                Check(model.Visible && !ModelStatus(form).Visible && rowTop == Allowance(form).PointToScreen(Point.Empty).Y - form.Top,
                    "the picker replaces the loading label without moving the allowance row");
                tutor.ChooseModel(tutor.Models[1]);
                Check(model.Text == "Standard" && Allowance(form).Text == checking, "the saved choice can change during the allowance check");
                Capture(form, "allowance");
            });

            await Open(async form =>
            {
                Busy(form, checking);
                provider.Set("allowance", new { rateLimits = new { primary = new { usedPercent = 37, windowDurationMins = 300 } } });
                await Wait(() => Ended(form) && Allowance(form).Text == "5-hour: 37% used", "the last completed read stops progress");
                Check(provider.Requests("account/read") == 1 && provider.Requests("model/list") == 1 &&
                    provider.Requests("account/rateLimits/read") == 1 && Model(form).Text == "Standard",
                    "closing and reopening the dialog joins each outstanding request once");
            });

            provider.Set("models", new { first = "hold" });
            provider.Set("allowance", new { rateLimits = new { primary = new { usedPercent = 54 } } });
            await Open(async form =>
            {
                await Wait(() => Allowance(form).Text == "54% used", "the allowance can arrive first");
                Busy(form, loading);
                Check(!Model(form).Enabled && ModelStatus(form).Text == loading && Account(form).Text == Ada.Email,
                    "a slow model list keeps the account and new allowance visible");
                Capture(form, "models");
                provider.Set("models", "fail");
                await Wait(() => Ended(form) && Model(form).Enabled && Model(form).Text == "Standard", "a failed refresh leaves the saved model usable");
            });

            provider.Set("allowance", "hold");
            await Open(async form =>
            {
                await Wait(() => Model(form).Enabled && Allowance(form).Text == checking, "a failed model list does not end an allowance check");
                provider.Set("allowance", "fail");
                await Wait(() => Ended(form) && !Allowance(form).Visible, "a failed allowance read hides the earlier percentage and stops progress");
                Check(Account(form).Text == Ada.Email && Model(form).Enabled && Model(form).Text == "Standard",
                    "neither failed optional read signs the user out");
                provider.Set("models", new { first = "hold" });
                provider.Set("allowance", "hold");
                provider.Saved = Ben;
                provider.Notify();
                await Wait(() => Account(form).Text == Ben.Email && ModelStatus(form).Text == loading && Allowance(form).Text == checking,
                    "the new account loads its own models and allowance");
                level = AISecurityLevel.AIRestricted;
                form.UpdateConnection();
                Check(Ended(form) && !Model(form).Visible && !ModelStatus(form).Visible && !Allowance(form).Visible && Account(form).Text == "Not connected",
                    "a policy block immediately retires the indicator and account details");
            });
            Check(provider.Questions == 0 && provider.SignIns == 0 && pages.Count == 0,
                "opening, closing and rechecking options never sends a question or opens the browser");
        }
        finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, null); }
    }
}
