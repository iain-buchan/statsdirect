using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private const string UnsureInvestigation = "I am not sure what sort of investigation this is. Help me work it out.";
    private const string StudyDescription = "I measured blood pressure in the same patients before and after treatment and want to know whether it changed.";
    private const string VagueDescription = "I measured something in my patients and want to learn about it.";

    /// <summary>
    /// Help me choose a method, then I'm not sure on the investigation card (the expectations StatsDirect for Mac tests too,
    /// 8 December 2026). StatsDirect asks its own question on this computer: what was measured and what the user would like
    /// to find out. The list is retired and is not shown again, the draft in the question box is kept and takes the focus,
    /// and nothing is sent until the user sends their description. A request by the assistant for the same list is refused,
    /// and the description of the same patients before and after moves on to the paired size and distribution card. The
    /// answers last no longer than the method selection. With no account connected the question says that a connection is
    /// needed and the usual connection dialog opens as well; another answer that the assistant must take further keeps its
    /// card and says what is needed.
    /// </summary>
    private static async Task CheckWorksheetUnsureInvestigation(ScriptAIPane pane, string trace, Action<string> chooseRange, string[] goals)
    {
        var service = (LearningService)Field(pane, "service");
        var tutor = service.Tutor;
        JsonArray Messages() => (JsonArray)Field(Field(pane, "chat"), "Messages");
        int Requests(string method) => ReadWorksheetTrace(trace).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Count(line => JsonNode.Parse(line).S("method") == method);
        bool ComposerHasFocus()
        {
            if (pane.Composer.Focused) return true;
            for (ContainerControl container = pane.Composer.FindForm(); container != null; container = container.ActiveControl as ContainerControl)
                if (container.ActiveControl == pane.Composer) return true;
            return false;
        }
        async Task GoalCard()
        {
            pane.NewConversation();
            chooseRange("A1");
            await WaitForWorksheetAction(pane, "compare", ["guide", "browse"]);
            await ClickWorksheetAction(pane, "guide");
            await WaitForWorksheetAction(pane, "clarify", goals);
        }
        const string draft = "A draft the user was writing";

        // With the mock account connected.
        await GoalCard();
        pane.Composer.Text = draft;
        int turns = WorksheetTurns(trace), traffic = WorksheetAnalysisDataTraffic(trace).Length;
        await ClickWorksheetAction(pane, "unsure");
        await Wait(() => Messages().Count >= 2 && Messages()[^1].S("text") == ScriptAIPane.DescribeStudyQuestion,
            "I'm not sure on the investigation card is answered by StatsDirect's own question: what was measured and what the user would like to find out");
        await Task.Delay(300);
        Check(Messages()[^2].S("role") == "user" && Messages()[^2].S("text") == UnsureInvestigation && Messages()[^1].S("role") == "assistant"
            && (await pane.Transcript.TextAsync()).Contains("For example, you could say, ‘I measured blood pressure before and after treatment and want to know whether it changed.’", StringComparison.Ordinal),
            "the conversation shows the answer and StatsDirect's question with its example");
        Check(await WorksheetActionSnapshot(pane) == null, "the list of investigations is retired");
        Check(pane.Composer.Text == draft, "the draft in the question box is kept");
        Check(ComposerHasFocus(), "the question box takes the focus");
        Check(WorksheetTurns(trace) == turns && WorksheetAnalysisDataTraffic(trace).Length == traffic && Field(pane, "pending") == null,
            "nothing is sent until the user sends their description");

        var (described, tools) = await WorksheetCardTurn(pane, trace, async () => { pane.Composer.Text = StudyDescription; await pane.SendAsync(); },
            "the user's description goes to the assistant");
        var reference = JsonNode.Parse(described.S("referenceContext"));
        Check(described.A("conversation").Last().S("text") == StudyDescription
            && described.A("conversation").Any(message => message.S("role") == "assistant" && message.S("text") == ScriptAIPane.DescribeStudyQuestion),
            "the description goes with StatsDirect's question in the conversation");
        Check(reference.A("unsureStudyDetails").Select(detail => detail.GetValue<string>()).SequenceEqual(["goal"])
            && reference.A("methodSelectionHelp").Select(page => page.S("topic")).SequenceEqual(["methods/method_selection.htm"])
            && described.S("referenceContext").Contains("Birth weights of babies", StringComparison.Ordinal),
            "it says that the sort of investigation was not known, and carries the Help's Statistical Method Selection page");
        Check(tools.Select(tool => tool.S("state")).SequenceEqual(["user_unsure", "awaiting_distribution"]),
            "the assistant's request for the same list is refused, and its paired decision card is accepted: "
            + string.Join(", ", tools.Select(tool => tool.S("state"))));
        await WaitForWorksheetAction(pane, "paired-interval");
        Check(pane.Composer.Text.Length == 0 && !(await pane.Transcript.TextAsync()).Contains("Assess agreement", StringComparison.Ordinal),
            "the description of the same patients before and after moves on to the paired size and distribution card, without the list");

        // The answers last no longer than the method selection. Once a method has been offered, a new typed question starts
        // afresh, and the assistant may then offer the list again.
        var (later, laterTools) = await WorksheetCardTurn(pane, trace,
            async () => { pane.Composer.Text = "TRE_METHOD_SELECTION_RESTART"; await pane.SendAsync(); },
            "a new question after the method card reaches the assistant");
        Check(laterTools.Select(tool => tool.S("state")).SequenceEqual(["awaiting_clarification"])
            && !later.S("referenceContext").Contains("methodSelectionHelp", StringComparison.Ordinal)
            && !later.S("referenceContext").Contains("unsureStudyDetails", StringComparison.Ordinal),
            "once a method has been offered, a new typed question starts a fresh method selection without the earlier answers");
        await WaitForWorksheetAction(pane, "clarify", goals);

        // A description that leaves the sort of investigation open: the assistant asks about the study, and the list stays
        // away for as long as it is asking.
        await GoalCard();
        await ClickWorksheetAction(pane, "unsure");
        await Wait(() => Messages().Count >= 2 && Messages()[^1].S("text") == ScriptAIPane.DescribeStudyQuestion,
            "StatsDirect asks its question again in a new method selection");
        var (_, vagueTools) = await WorksheetCardTurn(pane, trace, async () => { pane.Composer.Text = VagueDescription; await pane.SendAsync(); },
            "a description that leaves the investigation open goes to the assistant");
        Check(vagueTools.Select(tool => tool.S("state")).SequenceEqual(["user_unsure"]) && await WorksheetActionSnapshot(pane) == null
            && (await pane.Transcript.TextAsync()).Contains("Were the same patients measured more than once?", StringComparison.Ordinal),
            "the list is refused and the assistant asks about the study in plain words");
        var (answered, answeredTools) = await WorksheetCardTurn(pane, trace,
            async () => { pane.Composer.Text = "TRE_METHOD_SELECTION_RESTART"; await pane.SendAsync(); },
            "the user's answer to the assistant's question reaches the assistant");
        var answeredReference = JsonNode.Parse(answered.S("referenceContext"));
        Check(answeredTools.Select(tool => tool.S("state")).SequenceEqual(["user_unsure"]) && await WorksheetActionSnapshot(pane) == null
            && answeredReference.A("unsureStudyDetails").Select(detail => detail.GetValue<string>()).SequenceEqual(["goal"])
            && answeredReference["methodSelectionHelp"] == null,
            "while the assistant is still asking, the list is not shown again and the Help page is not sent twice");

        // With no ChatGPT account connected.
        await GoalCard();
        Check(true, "Help me choose a method shows the list again when the user asks for it");
        pane.Composer.Text = draft;
        await tutor.SignOutAsync();
        await Wait(() => tutor.Email == null && pane.Send.Text == "Use my ChatGPT", "the mock account is signed out and Send offers Use my ChatGPT");
        await WaitForWorksheetAction(pane, "clarify", goals);
        turns = WorksheetTurns(trace);
        int logins = Requests("account/login/start");
        var dialog = CancelMessageBox("Use my ChatGPT");
        await ClickWorksheetAction(pane, "unsure");
        Check(await dialog, "with no account connected, I'm not sure also opens the usual connection dialog");
        await Wait(() => !service.ConnectingTutor, "the cancelled connection dialog leaves the connection as it was");
        Check(Messages().Count >= 2 && Messages()[^2].S("text") == UnsureInvestigation
            && Messages()[^1].S("text") == ScriptAIPane.DescribeStudyQuestion + " Connect to ChatGPT to send your reply."
            && await WorksheetActionSnapshot(pane) == null && pane.Composer.Text == draft
            && WorksheetTurns(trace) == turns && Requests("account/login/start") == logins,
            "signed out, StatsDirect asks the same question and says that a connection is needed to send the reply, retires the list, keeps the draft and sends nothing");

        // Another answer that the assistant must take further: the card stays, and the conversation says what is needed, once.
        const string association = "My investigation is the relationship between two variables measured on the same group.";
        await GoalCard();
        pane.Composer.Text = draft;
        int before = Messages().Count;
        dialog = CancelMessageBox("Use my ChatGPT");
        await ClickWorksheetAction(pane, "association");
        Check(await dialog, "signed out, an answer for the assistant opens the connection dialog");
        await Wait(() => !service.ConnectingTutor, "the cancelled connection dialog leaves the connection as it was");
        await WaitForWorksheetAction(pane, "clarify", goals);
        Check(Messages().Count == before + 2 && Messages()[^2].S("text") == association && Messages()[^1].S("text") == ScriptAIPane.ConnectFirstReply
            && pane.Composer.Text == draft && WorksheetTurns(trace) == turns,
            "its card stays, the conversation says to connect and choose the answer again, the draft is kept and nothing is sent");
        dialog = CancelMessageBox("Use my ChatGPT");
        await ClickWorksheetAction(pane, "association");
        Check(await dialog, "choosing the answer again while signed out opens the connection dialog again");
        await Wait(() => !service.ConnectingTutor, "the cancelled connection dialog leaves the connection as it was");
        Check(Messages().Count == before + 2 && WorksheetTurns(trace) == turns, "and does not repeat the reply");

        await tutor.SignInAsync();
        await Wait(() => tutor.Email == "mock@example.invalid" && pane.Send.Text == "Send", "the mock account is connected again");
        await WaitForWorksheetAction(pane, "clarify", goals);
        var (chosenAgain, _) = await WorksheetCardTurn(pane, trace, () => ClickWorksheetAction(pane, "association"),
            "once connected, the answer chosen again goes to the assistant");
        Check(chosenAgain.A("conversation").Last().S("text") == association && pane.Composer.Text == draft,
            "the answer is sent as the card's answer and the draft is still in the question box");
        await WaitForWorksheetAction(pane, "clarify", ["interval", "ordinal", "nominal-ordered", "nominal", "dichotomous", "unsure"]);
    }

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, ThreadWindow callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    private delegate bool ThreadWindow(IntPtr window, IntPtr parameter);

    /// <summary>
    /// Waits for a message box of this program with the given title and answers it. Call it on the window thread
    /// before the action that opens the box: the wait goes on inside the box's own message loop. False when none appeared.
    /// </summary>
    private static Task<bool> CancelMessageBox(string title, int ms = 15000) => AnswerMessageBox(title, 2 /* IDCANCEL */, ms);
    private static async Task<bool> AnswerMessageBox(string title, int answer, int ms = 15000)
    {
        uint thread = GetCurrentThreadId();
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            IntPtr box = IntPtr.Zero;
            EnumThreadWindows(thread, (window, _) =>
            {
                var name = new StringBuilder(64);
                var caption = new StringBuilder(256);
                GetClassName(window, name, name.Capacity);
                GetWindowText(window, caption, caption.Capacity);
                if (name.ToString() != "#32770" || caption.ToString() != title) return true;
                box = window;
                return false;
            }, IntPtr.Zero);
            if (box != IntPtr.Zero)
            {
                PostMessage(box, 0x0111 /* WM_COMMAND */, answer, IntPtr.Zero);
                return true;
            }
            await Task.Delay(30);
        }
        return false;
    }
}
