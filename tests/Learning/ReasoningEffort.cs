using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // The mock advertises a catalogue, acknowledges the actual model on thread/start and records each turn/start.
    private static async Task TestReasoningEffort(frmMain main)
    {
        var provider = new MockProvider("ai-reasoning") { Saved = Ada };
        static object Model(string id, string recommended, bool standard, params string[] levels) => new
        {
            id, model = "wire-" + id, displayName = id, isDefault = standard, defaultReasoningEffort = recommended,
            supportedReasoningEfforts = levels.Select(reasoningEffort => new { reasoningEffort, description = "Help for " + reasoningEffort })
        };
        void Offer(string recommended = "medium", bool high = true, bool changed = false)
        {
            provider.Set("models", new
            {
                first = new { data = new[] { Model("simple", "low", false, "low"), Model("other", "low", changed, "low", "high") }, nextCursor = "last" },
                last = new { data = new[] { Model("regular", recommended, !changed, "low", "medium", high ? "high" : "low", "xhigh", "max", "ultra", "persistent") } }
            });
        }
        Offer();
        provider.Set("replyModel", "wire-regular");
        static Button Advanced(Form form) => Part<Button>(form, "aiAdvanced");
        static Button Effort(Form form) => Part<Button>(form, "aiEffort");
        static ContextMenuStrip List(frmAIOptions form) => (ContextMenuStrip)Field(form, "effortList");
        static void Pick(frmAIOptions form, int index)
        {
            Effort(form).PerformClick();
            List(form).Items[index].PerformClick();
            List(form).Close();
        }
        // The tooltip windows of this thread that are on screen.
        static int Tips()
        {
            int count = 0;
            EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
            {
                var kind = new StringBuilder(200);
                GetClassName(window, kind, kind.Capacity);
                if (IsWindowVisible(window) && kind.ToString().Contains("tooltips_class32")) count++;
                return true;
            }, IntPtr.Zero);
            return count;
        }
        static void Capture(frmAIOptions form, string name)
        {
            using var image = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
            image.Save(Path.Combine(artifacts, "effort-" + name + ".png"));
        }
        async Task Open(LearningService service, Func<frmAIOptions, Task> inspect)
        {
            var done = InAIOptions(inspect);
            service.ShowAIOptions(main);
            await done;
        }
        JsonObject Last(string method) => provider.Lines.Select(line => JsonNode.Parse(line)).Last(x => x.S("method") == method)["params"].AsObject();
        async Task Ask(ChatGPTTutor tutor, string expected, string label, string pane = "learning", bool restricted = false, Action<string> started = null)
        {
            int before = provider.Questions;
            await tutor.ConverseAsync("", Message("Synthetic question"), new JsonArray(), pane == "script", null,
                (_, _) => Task.FromResult<JsonNode>(new JsonObject()), CancellationToken.None,
                report: pane == "report", guidanceOnly: restricted, worksheet: pane == "worksheet", recipient: tutor.Account.Recipient,
                modelReported: started);
            var start = Last("thread/start");
            var turn = Last("turn/start");
            Check(before + 1 == provider.Questions && !start.ContainsKey("effort") &&
                (expected == null ? !turn.ContainsKey("effort") : turn.S("effort") == expected) &&
                !turn.ContainsKey("reasoningEffort") && !turn.ContainsKey("model") && !turn.ToJsonString().Contains("Help for "),
                label);
        }
        var level = AISecurityLevel.Unrestricted;
        try
        {
            using (var tutor = provider.Start(() => level))
            using (var service = UseService(main, "Reasoning", tutor, new List<Uri>()))
            {
                await service.CheckConnectionAsync();
                await Open(service, async form =>
                {
                    await Wait(() => Advanced(form).Visible && !tutor.LoadingAllowance, "a multi-level default on the second page offers Advanced");
                    Check(Advanced(form).AccessibleName == "Advanced" && !Effort(form).Visible,
                        "Advanced starts collapsed, with a keyboard-accessible name");
                    Capture(form, "collapsed");
                    Advanced(form).PerformClick();
                    Check(Effort(form).Visible && Effort(form).Text == "Model default (Medium)" && Effort(form).AccessibleName.Contains("Reasoning effort") &&
                        Effort(form).Parent.ClientRectangle.Contains(Effort(form).Bounds), "the recommended level fits and is named for assistive technology");
                    Capture(form, "expanded");
                    var key = new KeyEventArgs(Keys.F4);
                    typeof(Control).GetMethod("OnKeyDown", Members)!.Invoke(Effort(form), [key]);
                    var menu = List(form);
                    Check(key.SuppressKeyPress && menu.Visible, "F4 opens the native effort menu from the keyboard");
                    var items = menu.Items.Cast<ToolStripMenuItem>().ToArray();
                    Check(items.Select(item => item.Text).SequenceEqual(["Model default (Medium)", "Low", "Medium", "High", "Extra high", "Max"])
                        && items[0].Checked && items.Count(item => item.Checked) == 1 && items[4].ToolTipText == "Help for xhigh"
                        && items[4].AccessibleDescription == items[4].ToolTipText, "effort menu follows catalogue order with help, distinct from the default");
                    Check(!tutor.Efforts.Any(item => item.Id is "ultra" or "persistent"), "no automatic delegation or disabled-effort aliases");
                    using (var picture = new Bitmap(menu.Width, menu.Height))
                    {
                        menu.DrawToBitmap(picture, new Rectangle(Point.Empty, menu.Size));
                        picture.Save(Path.Combine(artifacts, "effort-menu.png"));
                    }
                    Check(items.All(item => menu.GetItemAt(menu.ClientSize.Width - 8, item.Bounds.Top + item.Height / 2) == item),
                        "the full visible width of every effort option responds to a click");
                    await Wait(() => (string)Field(form, "choiceShown") == "Use the level recommended by the model, even if it changes.",
                        "the open effort menu describes its highlighted choice");
                    items[4].Select();
                    await Wait(() => (string)Field(form, "choiceShown") == "Help for xhigh", "and the next choice the keyboard or the mouse moves to");
                    await Task.Delay(1500);
                    menu.Close();
                    await Task.Delay(1500);
                    Check(Tips() == 0 && (string)Field(form, "choiceShown") == "" && !menu.ShowItemToolTips,
                        "no tooltip stays on screen once the effort menu has closed");
                    Check(provider.Questions == 0 && provider.SignIns == 0, "expanding Advanced sends no question and starts no sign-in");
                    await Ask(tutor, null, "the recommended level leaves the turn free of overrides");
                    Pick(form, 4);
                    await Task.Delay(1500);
                    Check(Tips() == 0, "a choice made before the menu's tooltip was due leaves no tooltip behind");
                    Check(Effort(form).Text == "Extra high" && tutor.Choice == null && provider.Questions == 1, "selecting effort neither pins the default model nor sends a question");
                    foreach (var pane in new[] { "learning", "script", "worksheet", "report" })
                        await Ask(tutor, "xhigh", pane + " sends the selected wire value only on the turn", pane);
                    Check(!Last("thread/start").ContainsKey("model"), "an explicit effort on the current default does not pin that model");
                    await Ask(tutor, "xhigh", "a change after thread start leaves the prepared question alone",
                        started: _ => tutor.ChooseEffort(tutor.Efforts[5]));
                    await Ask(tutor, "max", "the next question receives the new effort");
                    Pick(form, 4);
                    Advanced(form).PerformClick();
                    Check(!Effort(form).Visible && tutor.SelectedEffort.Id == "xhigh", "collapsing Advanced retains the choice");
                });
                Check(PersonalWords.All(word => !provider.Kept.Contains(word, StringComparison.OrdinalIgnoreCase)) &&
                    !provider.Kept.Contains("Help for ") && !provider.Kept.Contains("wire-regular"), "no identity, descriptions or wire names in saved effort settings");
            }

            using (var tutor = provider.Start(() => level))
            using (var service = UseService(main, "Reasoning again", tutor, new List<Uri>()))
            {
                await service.CheckConnectionAsync();
                int lists = provider.Requests("model/list");
                await Ask(tutor, "xhigh", "the first question after restart restores effort for the same model and account");
                Check(provider.Requests("model/list") == lists + 2, "a saved effort on a following model is checked against all pages first");
                provider.Set("replyModel", "wire-other");
                await Ask(tutor, null, "a substituted model never receives another model's effort");
                provider.Set("replyModel", "wire-regular");
                provider.Set("models", new { first = new { data = new[] { Model("regular", "low", true, "low", "xhigh") }, nextCursor = "last" }, last = "fail" });
                await tutor.ReadOptionsAsync();
                Check(tutor.Efforts.Count == 0, "a failed continuation hides the incomplete level list");
                await Ask(tutor, null, "a failed refresh suspends the saved effort");
                Offer("low");
                await tutor.ReadOptionsAsync();
                await Ask(tutor, "xhigh", "a verified effort survives a temporary failure and a change to the recommended level");
                using (var initial = new frmAIOptions(service))
                    Check(Effort(initial).Text == "" && Part<Label>(initial, "aiModelStatus").Text == "Loading available models…",
                        "reopening cannot offer a stale effort before the model check begins");
                await Open(service, async form =>
                {
                    await Wait(() => Advanced(form).Visible, "reopening the dialog retrieves the effort choices");
                    Check(!Effort(form).Visible, "reopening starts collapsed");
                    Advanced(form).PerformClick();
                    Check(Effort(form).Visible, "the first click on Advanced after reopening is honoured");
                    Pick(form, 0);
                    Check(Effort(form).Text == "Model default (Low)", "returning to the default shows the new recommendation");
                    await Ask(tutor, null, "returning to the recommendation removes the override");
                    Pick(form, 1);
                    await Ask(tutor, "low", "a manual choice equal to today's default is still explicit");
                    Offer("medium");
                    await tutor.ReadOptionsAsync();
                    Check(tutor.SelectedEffort.Id == "low" && tutor.Efforts[0].Name == "Model default (Medium)", "a manual choice survives a new recommended level");
                    var old = tutor.Efforts[3];
                    Advanced(form).PerformClick();
                    Effort(form).PerformClick();
                    Check(List(form).Visible, "the refreshed effort menu opens");
                    tutor.ChooseModel(tutor.Models[1]);
                    Check(!List(form).Visible, "a model change dismisses the old menu");
                    Check(!Advanced(form).Visible && !Effort(form).Visible, "a single-level model hides Advanced");
                    tutor.ChooseModel(tutor.Models[2]);
                    tutor.ChooseEffort(old);
                    Check(tutor.SelectedEffort.Id == null && tutor.Efforts.Count == 3 && tutor.SelectedEffort.Name == "Model default (Low)",
                        "a new model starts on its own default and ignores a stale menu item");
                    Advanced(form).PerformClick();
                    Pick(form, 2);
                    provider.Set("replyModel", null);
                    await Ask(tutor, "high", "a pinned model receives its explicit level");
                    Check(Last("thread/start").S("model") == "wire-other", "the pinned model is still started by its wire name");
                    level = AISecurityLevel.DataSharingRestricted;
                    await Ask(tutor, "high", "question-only mode keeps the level without granting access", "worksheet", restricted: true);
                    Check(Last("thread/start").A("dynamicTools").Count == 0, "reasoning does not add tools");
                    level = AISecurityLevel.AIRestricted;
                    form.UpdateConnection();
                    Check(!Advanced(form).Visible && !Effort(form).Visible, "administrator restrictions hide the effort controls");
                    level = AISecurityLevel.Unrestricted;
                });
            }
            using (var tutor = provider.Start())
            {
                await tutor.RefreshAccountAsync();
                await Ask(tutor, "high", "pinned model effort survives a restart with the same recipient");
                tutor.ChooseModel(tutor.Models[0]);
                provider.Set("replyModel", "wire-regular");
                tutor.ChooseEffort(tutor.Efforts[3]);
                Offer(high: false);
                await tutor.ReadOptionsAsync();
                await Ask(tutor, null, "withdrawn levels return to the recommendation");
                Offer();
                await tutor.ReadOptionsAsync();
                Check(tutor.SelectedEffort.Id == null, "a withdrawn level stays retired when it returns");
                tutor.ChooseEffort(tutor.Efforts[3]);
                Offer(changed: true);
                await tutor.ReadOptionsAsync();
                provider.Set("replyModel", "wire-other");
                await Ask(tutor, null, "even a shared High choice does not carry to a replacement default model");
                tutor.ChooseEffort(tutor.Efforts[2]);
                var stale = tutor.Efforts[2];
                provider.Saved = AdaAtHospital;
                await tutor.RefreshAccountAsync();
                await tutor.ReadOptionsAsync();
                tutor.ChooseEffort(stale);
                await Ask(tutor, null, "the same user in another workspace receives no old effort, including a late click");
                tutor.ChooseEffort(tutor.Efforts[2]);
                provider.Saved = Ben;
                await tutor.RefreshAccountAsync();
                await tutor.ReadOptionsAsync();
                await Ask(tutor, null, "switching accounts clears the old choice");
                tutor.ChooseEffort(tutor.Efforts[2]);
                await tutor.SignOutAsync();
                provider.Saved = Ben;
                await tutor.RefreshAccountAsync();
                await tutor.ReadOptionsAsync();
                await Ask(tutor, null, "sign-out retires the preference even for the same account");
                provider.Saved = Ada with { UserId = null };
                await tutor.RefreshAccountAsync();
                await tutor.ReadOptionsAsync();
                tutor.ChooseEffort(tutor.Efforts[2]);
                await Ask(tutor, "high", "a partially identified account can choose effort during this connection");
                Check(!File.ReadAllText(Path.Combine(provider.Storage, "ai-connection.json")).Contains("reasoningEffort"),
                    "one-connection choices are never stored");
            }
            using (var tutor = provider.Start())
            {
                await tutor.RefreshAccountAsync();
                await Ask(tutor, null, "no override for a partially identified account after a restart");
                provider.Set("models", new { first = new { data = new[] { new { id = "plain", isDefault = true } } } });
                await tutor.ReadOptionsAsync();
                Check(tutor.Efforts.Count == 0 && tutor.Models.Count == 2, "older models without effort metadata stay usable");
                provider.Set("models", new { first = new { data = new[] { Model("other", "low", true, "", " ", "high", "high", "huge\nlevel", "mock&token", "ultra", "persistent") } } });
                await tutor.ReadOptionsAsync();
                Check(tutor.Efforts.Count == 0, "invalid and duplicate entries do not create additional choices");
                provider.Set("models", new { first = new { data = new[] { Model("other", "missing", true, "low", "new_level") } } });
                await tutor.ReadOptionsAsync();
                Check(tutor.Efforts.Count == 3 && tutor.SelectedEffort.Name == "Model default" && tutor.Efforts[2].Name == "New level",
                    "a future level is listed without inventing a missing recommendation");
                tutor.ChooseEffort(tutor.Efforts[2]);
                await Ask(tutor, "new_level", "a valid new level is sent with its exact provider spelling");
                provider.Set("models", new { first = new { data = new[] { Model("other", "low", false, "low", "high") } } });
                await tutor.ReadOptionsAsync();
                Check(tutor.Efforts.Count == 0, "a catalogue without a named default cannot guess which levels apply");
                await Ask(tutor, null, "an unidentified default uses no effort override");
            }
        }
        finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, null); }
    }
}
