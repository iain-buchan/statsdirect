using StatsDirect.UI;

internal static partial class Program
{
    static async Task CheckNewRSession(frmMain main, object app)
    {
        var file = (ToolStripMenuItem)Field(main, "fileToolStripMenuItem");
        var command = (ToolStripMenuItem)file.DropDownItems["newScriptToolStripMenuItem"]!;
        Check(command.Available && command.Enabled && command.Text == "New R session"
            && file.DropDownItems.IndexOf(command) == file.DropDownItems.IndexOfKey("newReportToolStripMenuItem") + 1
            && file.DropDownItems.IndexOf(command) < file.DropDownItems.IndexOfKey("openToolStripMenuItem"),
            "File offers New R session beside New Data Workbook and New Report, before Open");
        var before = main.MdiChildren.ToHashSet();
        command.PerformClick();
        Form[] NewDocuments() => main.MdiChildren.Where(child => !before.Contains(child)).ToArray();
        var created = NewDocuments();
        // The document-tab timer can activate the new editor after the click callback returns.
        for (int attempt = 0; attempt < 80 && (created.Length != 1 || main.ActiveMdiChild != created[0]); attempt++)
        {
            await Task.Delay(25);
            created = NewDocuments();
        }
        Check(created.Length == 1 && created[0].GetType().Name == "frmScript" && main.ActiveMdiChild == created[0],
            $"File > New R session creates and activates one script editor through the normal document workflow (new editors {created.Length}, active {main.ActiveMdiChild?.GetType().Name ?? "none"})");
        using var session = created[0];
        var console = RConsole(session);
        await ((Task)Get(console, "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
        Check(Get(console, "Session") == null && (string)Get(console, "Script") == "",
            "a blank R console is ready for input without starting R or executing code");
        Check((string)Get(session, "LearningLanguage") == "R"
            && ((RichTextBox)Field(session, "rtbDoc")).TextLength == 0
            && !(bool)Get(session, "LearningRunning") && (string)Get(session, "LearningOutput") == "",
            "New R session opens a blank R editor without executing code or starting a result");
        await CheckCalculatorMenuForDocument(main, app, session, "an active R session");
        Check(!(bool)Get(session, "LearningRunning") && (string)Get(session, "LearningOutput") == ""
            && ((RichTextBox)Field(session, "rtbDoc")).TextLength == 0,
            "opening Calculator from an R session preserves its script and starts no R execution");
    }
}
