using StatsDirect.UI;
using StatsDirect.UI.Learning;
using StatsDirect.UI.ToolWindows;
using System.Text.Json.Nodes;

internal static partial class Program
{
    /// <summary>
    /// Gemini's level of thinking (5.4.22). Google's own level is High, and most of the wait for an answer was thinking. StatsDirect asks for
    /// Medium, or for the level chosen in AI Options, in every chat. A program that offers no levels, or refuses one, still answers.
    /// </summary>
    private static async Task TestGeminiLevel(frmMain main)
    {
        const string question = "How do I compare two independent groups?";
        Task<ChatGPTTutor.Reply> Ask(ChatGPTTutor tutor, Action<string> partial = null) =>
            tutor.ConverseAsync("", new JsonArray(new JsonObject { ["role"] = "user", ["text"] = question }), new JsonArray(), false, partial,
                (_, _) => throw new Exception("Tool invoked"), default, guidanceOnly: true, recipient: tutor.Account?.Recipient);
        async Task Answered(ChatGPTTutor tutor, string name) => Check((await Ask(tutor)).Text == "Synthetic answer." && tutor.Connected, name);
        string folder = Path.Combine(root, "gemini-level"), file = Path.Combine(folder, "gemini-level.json");

        var f = new GeminiFixture { Levels = "plain", Folder = folder };
        using (var t = f.Start())
        {
            Check(t.Efforts.Count == 0 && t.SelectedEffort == null, "no level is offered before the connection");
            await t.SignInAsync();
            Check(f.LevelRequests.SequenceEqual(["medium"]) && t.SelectedEffort?.Name == "Medium"
                && t.Efforts.Select(level => level.Name).SequenceEqual(["Low", "Medium", "High", "Extra"]) && !File.Exists(file),
                "the connection offers Google's four levels, and StatsDirect asks for Medium");
            await Answered(t, "a question in the chat opened with the connection");
            await Answered(t, "a question in a chat of its own");
            Check(f.Sessions == 2 && f.LevelRequests.SequenceEqual(["medium", "medium"]), "each chat is asked for the level once");
            t.ChooseEffort(t.Efforts[2]);
            Check(t.SelectedEffort.Name == "High" && t.ModelNotice == null && JsonNode.Parse(File.ReadAllText(file)).S("level") == "high", "another level is kept for the next start");
            await Answered(t, "a question at Google's own level");
            Check(f.Sessions == 3 && f.LevelRequests.Count == 2, "Google's own level needs no request");
            t.ChooseEffort(t.Efforts[0]);
            await Answered(t, "a question at Low");
            Check(f.LevelRequests.Count == 3 && f.LevelRequests[^1] == "low", "the next chat has the level chosen last");
            var stale = t.Efforts[1] with { };
            t.ChooseEffort(stale);
            Check(t.SelectedEffort.Name == "Low", "a choice from an earlier list is ignored");
            await t.SignOutAsync();
            Check(t.Efforts.Count == 0 && t.SelectedEffort == null && File.Exists(file), "Disconnect hides the levels and keeps the setting");
        }
        using (var t = f.Start())
        {
            f.LevelRequests.Clear();
            await t.SignInAsync();
            Check(f.LevelRequests.SequenceEqual(["low"]) && t.SelectedEffort.Name == "Low", "the level is used from the first chat after a restart");
            // The first chat is open already when another level is chosen.
            t.ChooseEffort(t.Efforts[3]);
            await Answered(t, "a question after a choice made since the connection");
            Check(f.LevelRequests.SequenceEqual(["low", "xhigh"]) && f.Questions.Count > 0, "the chat that is open already is set to the new level before the question");
            var frames = f.Frames.Select(json => JsonNode.Parse(json)).ToList();
            Check(frames.FindLastIndex(x => x["params"].S("value") == "xhigh") < frames.FindLastIndex(x => x.S("method") == "session/prompt"), "and before it is sent");
        }
        foreach (string saved in new[] { "{", "[]", "{\"level\":7}", "{\"level\":\"gone\"}", new string(' ', 5000), "" })
        {
            File.WriteAllText(file, saved);
            var g = new GeminiFixture { Levels = "plain", Folder = folder };
            using var t = g.Start();
            await t.SignInAsync();
            Check(g.LevelRequests.SequenceEqual(["medium"]) && t.SelectedEffort.Name == "Medium", "a setting that cannot be read is Medium");
        }
        File.Delete(file);

        // The option in the other forms that Google's program may use, and a program that does not do what is asked.
        foreach (var (form, asked, shown) in new (string, string[], string)[]
        {
            (null, [], null), ("no-category", ["medium", "medium"], "Medium"), ("groups", ["medium", "medium"], "Medium"), ("variant", ["medium", "medium"], "Medium"),
            ("no-medium", [], "High"), ("refused", ["medium"], "High"), ("ignored", ["medium"], "High"), ("other-model", ["medium"], "High")
        })
        {
            var g = new GeminiFixture { Levels = form };
            using var t = g.Start();
            await t.SignInAsync();
            var reply = await Ask(t); await Answered(t, "a second question with levels of the form " + (form ?? "none"));
            Check(reply.Text == "Synthetic answer." && g.Sessions == 2 && g.Closed == 0 && g.LevelRequests.SequenceEqual(asked) && t.SelectedEffort?.Name == shown,
                $"levels of the form {form ?? "none"}: both questions are answered; asked for {(asked.Length == 0 ? "nothing" : string.Join(", ", asked))}; the dialog says {shown ?? "nothing"}");
            Check(!g.Frames.Any(x => x.Contains("Gemini Flash")) && reply.Model == "Gemini Helium", "the model stays Gemini Helium");
            if (form is not ("refused" or "ignored" or "other-model")) continue;
            // The user's own choice is tried again, once.
            t.ChooseEffort(t.Efforts[0]);
            await Answered(t, "a question after a level that is refused");
            await Answered(t, "and the next one");
            Check(g.LevelRequests.SequenceEqual(["medium", "low"]) && t.SelectedEffort.Name == "High", "a refused choice is asked for once, and the dialog says what is in use");
        }

        // Thinking is announced before the first words only, and its content goes nowhere.
        {
            var g = new GeminiFixture { Fault = "thinking", ThinkingStep = TimeSpan.FromMilliseconds(20) };
            using var t = g.Start();
            await t.SignInAsync();
            var order = new List<string>();
            t.Thinking += () => order.Add("thinking");
            var reply = await Ask(t, text => order.Add(text));
            Check(order[0] == "thinking" && order.LastIndexOf("thinking") < order.IndexOf("Synthetic ") && order[^1] == "Synthetic answer."
                && !order.Concat([reply.Text]).Any(text => text.Contains("PRIVATE")), "Gemini's thinking is announced until its first words, without what it thinks");
        }
        await InTheWindow(main);

        async Task InTheWindow(frmMain main)
        {
            var g = new GeminiFixture { Levels = "plain", Fault = "thinking", ThinkingStep = TimeSpan.FromMilliseconds(120), Folder = Path.Combine(root, "gemini-level-window") };
            using var tutor = g.Start();
            using var service = UseService(main, "Gemini level", tutor, new List<Uri>());
            var grid = (frmSpreadsheetGear)main.CreateGrid("Test workbook");
            try
            {
                await tutor.SignInAsync();
                service.ShowWorksheetAI(grid);
                var pane = (ScriptAIPane)Field(service, "ai");
                var view = (Control)Field(pane, "view");
                var activity = Part<AIReplyActivity>(view, "aiReplyActivity");
                ((ToolPaneSession)Field(pane, "session")).DockHost.Panel.Width = 330 * view.DeviceDpi / 96;
                for (int round = 1; round <= 2; round++)
                {
                    var words = new List<string>();
                    void Note(object sender, EventArgs e) => words.Add(activity.Text);
                    pane.Composer.Text = question;
                    activity.TextChanged += Note;
                    var sending = pane.SendAsync();
                    string first = activity.Text;
                    await Wait(() => activity.Text == AIReplyActivity.GeminiThinking, "the pane says that Gemini is thinking (question " + round + ")");
                    Check(activity.Visible && activity.Width >= TextRenderer.MeasureText(activity.Text, activity.Font).Width + activity.Padding.Left - 4
                        && activity.Parent.ClientRectangle.Contains(activity.Bounds), "the words fit");
                    await sending;
                    activity.TextChanged -= Note;
                    Check(first == AIReplyActivity.InProgress && words.SequenceEqual([AIReplyActivity.GeminiThinking, AIReplyActivity.InProgress]) && !activity.Visible,
                        "from the sending through the thinking to the answer: " + string.Join(" / ", words.Prepend(first)));
                }

                using var form = new frmAIOptions(service) { StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000) };
                form.Show(main);
                var advanced = Part<Button>(form, "aiAdvanced"); var effort = Part<Button>(form, "aiEffort");
                await Wait(() => advanced.Visible, "AI Options offers Advanced for Gemini");
                Check(Part<Label>(form, "aiModelStatus").Text == "Gemini Helium" && !effort.Visible, "the model is named, and the level is out of sight until Advanced");
                advanced.PerformClick();
                Check(effort.Visible && effort.Text == "Medium" && effort.AccessibleName == "Reasoning effort: Medium" && effort.AccessibleDescription == "Thinks at Medium", "the level in use is Medium");
                var list = (ContextMenuStrip)Field(form, "effortList");
                effort.PerformClick();
                Check(list.Items.Cast<ToolStripMenuItem>().Select(item => item.Text.Replace("&", "")).SequenceEqual(["Low", "Medium", "High", "Extra"])
                    && list.Items.Cast<ToolStripMenuItem>().Single(item => item.Checked).Text.Replace("&", "") == "Medium", "the four levels are listed, with the one in use marked");
                list.Items[0].PerformClick(); list.Close();
                Check(effort.Text == "Low" && tutor.SelectedEffort.Name == "Low" && !Part<Label>(form, "aiModelNotice").Visible, "the level chosen is shown at once");
                // The setting cannot be written: a folder has its name.
                string kept = Path.Combine(g.Folder, "gemini-level.json"); File.Delete(kept); Directory.CreateDirectory(kept);
                effort.PerformClick(); list.Items[2].PerformClick(); list.Close();
                Check(effort.Text == "High" && Part<Label>(form, "aiModelNotice") is { Visible: true, Text: "This reasoning effort could not be saved. It applies to this session only." },
                    "a level that cannot be saved is used, and the dialog says that it will not last");
                Directory.Delete(kept);
                await tutor.SignOutAsync();
                form.UpdateConnection();   // as the service does for the dialog that it opens
                Check(!advanced.Visible && !effort.Visible, "Disconnect hides the level");
                form.Close();
            }
            finally
            {
                CloseTestDocument(grid);
                typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
            }
        }
    }
}
