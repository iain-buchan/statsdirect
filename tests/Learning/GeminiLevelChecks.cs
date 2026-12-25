using StatsDirect.UI;
using StatsDirect.UI.Learning;
using StatsDirect.UI.ToolWindows;
using System.Text.Json.Nodes;

internal static partial class Program
{
    /// <summary>
    /// Gemini's level of thinking (5.4.22). StatsDirect follows Google's own level, which is High, and asks for another only when it was chosen
    /// in AI Options: then in every chat. A program that offers no levels, or refuses one, still answers.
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
            Check(f.LevelRequests.Count == 0 && t.SelectedEffort?.Name == "Model default (High)" && t.SelectedEffort.Id == null
                && t.Efforts.Select(level => level.Name).SequenceEqual(["Model default (High)", "Low", "Medium", "High", "Extra"]) && !File.Exists(file),
                "the connection offers Google's own level by its name, then the four levels, and StatsDirect follows Google's own");
            await Answered(t, "a question in the chat opened with the connection");
            await Answered(t, "a question in a chat of its own");
            Check(f.Sessions == 2 && f.LevelRequests.Count == 0, "no level is asked for");
            t.ChooseEffort(t.Efforts[2]);
            Check(t.SelectedEffort.Name == "Medium" && t.ModelNotice == null && JsonNode.Parse(File.ReadAllText(file)).S("level") == "medium", "a level is kept for the next start");
            await Answered(t, "a question at Medium");
            await Answered(t, "and another");
            Check(f.Sessions == 4 && f.LevelRequests.SequenceEqual(["medium", "medium"]) && t.Efforts[0].Name == "Model default (High)",
                "each chat is asked for the level once, and Google's own level keeps its name");
            t.ChooseEffort(t.Efforts[3]);
            await Answered(t, "a question at High by name");
            Check(f.Sessions == 5 && f.LevelRequests.Count == 2 && t.SelectedEffort.Name == "High", "a level that a new chat has already needs no request");
            t.ChooseEffort(t.Efforts[1]);
            await Answered(t, "a question at Low");
            Check(f.LevelRequests.Count == 3 && f.LevelRequests[^1] == "low", "the next chat has the level chosen last");
            var stale = t.Efforts[2] with { };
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
            t.ChooseEffort(t.Efforts[4]);
            await Answered(t, "a question after a choice made since the connection");
            Check(f.LevelRequests.SequenceEqual(["low", "xhigh"]) && f.Questions.Count > 0, "the chat that is open already is set to the new level before the question");
            var frames = f.Frames.Select(json => JsonNode.Parse(json)).ToList();
            Check(frames.FindLastIndex(x => x["params"].S("value") == "xhigh") < frames.FindLastIndex(x => x.S("method") == "session/prompt"), "and before it is sent");
        }
        using (var t = f.Start())
        {
            f.LevelRequests.Clear();
            await t.SignInAsync();
            Check(f.LevelRequests.SequenceEqual(["xhigh"]) && t.SelectedEffort.Name == "Extra" && t.Efforts[0].Name == "Model default (High)", "the choice is used after another restart");
            t.ChooseEffort(t.Efforts[0]);
            Check(t.SelectedEffort.Name == "Model default (High)" && JsonNode.Parse(File.ReadAllText(file))["level"] == null, "the choice can be given up");
            await Answered(t, "a question in the chat that had the former choice");
            await Answered(t, "and in a new one");
            Check(f.LevelRequests.SequenceEqual(["xhigh", "high"]), "the chat that is open already goes back to Google's own level, and a new one has it");
        }
        using (var t = f.Start())
        {
            f.LevelRequests.Clear();
            await t.SignInAsync();
            Check(f.LevelRequests.Count == 0 && t.SelectedEffort.Name == "Model default (High)", "and it stays given up after a restart");
        }
        foreach (string saved in new[] { "{", "[]", "{\"level\":7}", "{\"level\":\"gone\"}", new string(' ', 5000), "" })
        {
            File.WriteAllText(file, saved);
            var g = new GeminiFixture { Levels = "plain", Folder = folder };
            using var t = g.Start();
            await t.SignInAsync();
            Check(g.LevelRequests.Count == 0 && t.SelectedEffort.Name == "Model default (High)", "a setting that cannot be read is Google's own level");
        }
        File.Delete(file);

        // The option in the other forms that Google's program may use, and a program that does not do what is asked.
        foreach (string form in new[] { null, "no-category", "groups", "variant", "no-medium", "refused", "ignored", "other-model" })
        {
            string label = "levels of the form " + (form ?? "none");
            var g = new GeminiFixture { Levels = form };
            using var t = g.Start();
            await t.SignInAsync();
            var reply = await Ask(t); await Answered(t, "a second question with " + label);
            Check(reply.Text == "Synthetic answer." && g.Sessions == 2 && g.Closed == 0 && g.LevelRequests.Count == 0
                && t.SelectedEffort?.Name == (form == null ? null : "Model default (High)"), label + ": both questions are answered, and nothing is asked for");
            if (form == null) { Check(t.Efforts.Count == 0, "a program without levels offers no choice"); continue; }
            Check(t.Efforts.Select(level => level.Name).SequenceEqual(form == "no-medium" ? ["Model default (High)", "Low", "High", "Extra"]
                : ["Model default (High)", "Low", "Medium", "High", "Extra"]), label + ": the choices");
            foreach (string choice in new[] { "Low", "Extra" })
            {
                g.LevelRequests.Clear();
                t.ChooseEffort(t.Efforts.Single(level => level.Name == choice));
                await Answered(t, "a question at " + choice + " with " + label);
                reply = await Ask(t);
                string id = choice == "Low" ? "low" : "xhigh";
                bool refused = form is "refused" or "ignored" or "other-model";
                Check(reply.Text == "Synthetic answer." && g.LevelRequests.SequenceEqual(refused ? [id] : [id, id])
                    && t.SelectedEffort.Name == (refused ? "Model default (High)" : choice),
                    label + (refused ? ": the choice is asked for once, and the dialog says what is in use" : ": the choice is asked for in each chat"));
            }
            Check(!g.Frames.Any(x => x.Contains("Gemini Flash")) && reply.Model == "Gemini Helium" && g.Closed == 0, label + ": the model stays Gemini Helium");
        }

        // Google's program says nothing here while Google's servers have no capacity for the level. The message names the next step.
        foreach (string form in new[] { null, "plain" })
        {
            var g = new GeminiFixture { Levels = form, IdleTimeout = TimeSpan.FromMilliseconds(250) };
            using var t = g.Start();
            await t.SignInAsync();
            g.Fault = "stall";
            string said = null;
            try { await Ask(t).WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (GeminiTurnException ex) { said = ex.Message; }
            Check(said == "Gemini did not begin to answer. Google may be busy. Your question is ready to try again."
                + (form == null ? "" : " If it happens again, choose another Reasoning effort under Advanced in AI Options.") && t.Connected && g.Questions.Count == 1,
                "a question that brings no thought and no word is not sent again, and the message says what to do" + (form == null ? "" : ", another level included"));
            g.Fault = null;
            await Answered(t, "and the next Send is answered");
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
        await TestGeminiWait(main);

        async Task InTheWindow(frmMain main)
        {
            var g = new GeminiFixture { Levels = "plain", Fault = "thinking", ThinkingStep = TimeSpan.FromMilliseconds(120), IdleTimeout = TimeSpan.FromMilliseconds(1500),
                Folder = Path.Combine(root, "gemini-level-window") };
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

                // A question that Google does not begin to answer. The message is read in the pane, and the question can be sent again at once.
                {
                    var status = Part<Label>(view, "aiStatus"); var tips = (ToolTip)Field(pane, "detail");
                    g.Fault = "stall"; g.ThinkingStep = TimeSpan.Zero;
                    pane.Composer.Text = question;
                    int asked = g.Questions.Count;
                    await pane.SendAsync();
                    await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    string expected = GeminiAcp.NotBegun + GeminiAcp.OtherLevel;
                    Check(status.Visible && status.Text == expected && (await pane.Transcript.TextAsync()).Contains(expected)
                        && pane.Composer.Text == question && pane.Send.Visible && pane.Send.Enabled && g.Questions.Count == asked + 1,
                        "the pane says that Gemini did not begin to answer, and what to do, with the question back in its box");
                    Check(tips.GetToolTip(status) == "" && status.Height >= status.PreferredHeight && status.Parent.ClientRectangle.Contains(status.Bounds),
                        "the whole message shows, and no tooltip repeats it over Send");
                    // Words that do not fit have their tooltip, and lose it with them.
                    status.Text = string.Join(" ", Enumerable.Repeat("A long message for a narrow pane.", 40));
                    Check(tips.GetToolTip(status) == status.Text, "a message that is cut off has a tooltip with all of its words");
                    status.Text = expected;
                    Check(tips.GetToolTip(status) == "", "and a shorter one has none");
                    g.Fault = null;
                    pane.Send.PerformClick();
                    await Wait(() => Field(pane, "pending") == null && g.Questions.Count == asked + 2, "Send asks again at once");
                    Check(status.Text != expected && pane.Composer.Text == "" && ((JsonArray)Field(Field(pane, "chat"), "Messages")).Last().S("text") == "Synthetic answer.",
                        "and the answer comes");
                }

                using var form = new frmAIOptions(service) { StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000) };
                form.Show(main);
                var advanced = Part<Button>(form, "aiAdvanced"); var effort = Part<Button>(form, "aiEffort");
                await Wait(() => advanced.Visible, "AI Options offers Advanced for Gemini");
                Check(Part<Label>(form, "aiModelStatus").Text == "Gemini Helium" && !effort.Visible, "the model is named, and the level is out of sight until Advanced");
                advanced.PerformClick();
                Check(effort.Visible && effort.Text == "Model default (High)" && effort.AccessibleName == "Reasoning effort: Model default (High)"
                    && effort.AccessibleDescription == "Use the level Google sets for this model, even if it changes."
                    && TextRenderer.MeasureText(effort.Text, effort.Font).Width < effort.Width, "the level in use is Google's own, by its name");
                var list = (ContextMenuStrip)Field(form, "effortList");
                effort.PerformClick();
                Check(list.Items.Cast<ToolStripMenuItem>().Select(item => item.Text.Replace("&", "")).SequenceEqual(["Model default (High)", "Low", "Medium", "High", "Extra"])
                    && list.Items.Cast<ToolStripMenuItem>().Single(item => item.Checked).Text.Replace("&", "") == "Model default (High)", "Google's own level and the four levels are listed, with the one in use marked");
                list.Items[1].PerformClick(); list.Close();
                Check(effort.Text == "Low" && tutor.SelectedEffort.Name == "Low" && !Part<Label>(form, "aiModelNotice").Visible, "the level chosen is shown at once");
                // The setting cannot be written: a folder has its name.
                string kept = Path.Combine(g.Folder, "gemini-level.json"); File.Delete(kept); Directory.CreateDirectory(kept);
                effort.PerformClick(); list.Items[3].PerformClick(); list.Close();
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
