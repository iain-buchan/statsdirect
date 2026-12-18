using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Claude's reasoning effort in AI Options: the levels each model's list offers, a level sent only when it was chosen,
    // a larger response limit only at the two highest, never above the model's own, and the choice kept with its model and key.
    private static async Task TestClaudeEffort(frmMain main)
    {
        var fixture = new ClaudeFixture("claude-effort")
        {
            Policy = new("Claude", null, null),
            ModelList = """
                {"data":[
                {"id":"claude-sonnet-y","type":"model","display_name":"Claude Sonnet Y","line":"sonnet","created_at":"2026-06-01T00:00:00Z","max_tokens":128000,"capabilities":{"effort":{"supported":true,"low":{"supported":true},"medium":{"supported":true},"high":{"supported":true},"xhigh":{"supported":true},"max":{"supported":true}}}},
                {"id":"claude-sonnet-old","type":"model","display_name":"Claude Sonnet Old","line":"sonnet","created_at":"2025-01-01T00:00:00Z","capabilities":{"effort":{"supported":false}}},
                {"id":"claude-haiku-x","type":"model","display_name":"Claude Haiku X","line":"haiku","max_tokens":32000,
                 "capabilities":{"effort":{"supported":true,"low":{"supported":true},"medium":{"supported":true},"high":{"supported":true},"xhigh":null,"max":{"supported":true},"ultra":{"supported":true}}}}
                ],"has_more":false}
                """
        };
        JsonNode Sent() => fixture.Bodies[^1];
        static string Level(JsonNode body) => body["output_config"]?["effort"]?.GetValue<string>();
        LearningService Start() => UseService(main, "Claude effort Learning", fixture.Start(), fixture.Pages);
        string recipient;
        using (var service = Start())
        {
            var tutor = service.Tutor;
            await tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
            recipient = tutor.Account.Recipient;
            Check(tutor.Choice?.Id == "claude-sonnet-y"
                && tutor.Efforts.Select(level => level.Name).SequenceEqual(["Model default", "Low", "Medium", "High", "Extra high", "Max"])
                && tutor.SelectedEffort?.Id == null && tutor.SelectedEffort == tutor.Efforts[0],
                "Claude offers the levels its model list gives, lowest first, and starts at the model's own default");
            await AskAs(tutor, recipient, "Synthetic question at the default");
            Check(Sent()["output_config"] == null && Sent().I("max_tokens") == ClaudeClient.MaxTokens,
                "at the model's own default no level is sent and the response limit is as before");

            var options = InAIOptions(async form =>
            {
                var advanced = Part<Button>(form, "aiAdvanced");
                var effort = Part<Button>(form, "aiEffort");
                await Wait(() => advanced.Visible, "Advanced is offered for a Claude model with a choice of levels");
                Check(!effort.Visible, "Advanced starts collapsed for Claude");
                advanced.PerformClick();
                Check(effort.Visible && effort.Text == "Model default" && effort.AccessibleName == "Reasoning effort: Model default",
                    "the Claude level is shown and named for assistive technology");
                effort.PerformClick();
                var menu = (ContextMenuStrip)Field(form, "effortList");
                var items = menu.Items.Cast<ToolStripMenuItem>().ToArray();
                Check(menu.Visible && items.Select(item => item.Text).SequenceEqual(["Model default", "Low", "Medium", "High", "Extra high", "Max"])
                    && items[0].Checked && items.Count(item => item.Checked) == 1 && items.All(item => !string.IsNullOrEmpty(item.AccessibleDescription)),
                    "the Claude effort menu describes each level and checks the default");
                items[5].PerformClick();
                menu.Close();
                Check(effort.Text == "Max" && tutor.SelectedEffort?.Id == "max", "choosing Max in the menu sets it");
                var model = Part<Button>(form, "aiModel");
                var models = (ContextMenuStrip)Field(form, "modelList");
                model.PerformClick();
                models.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Claude Sonnet Old").PerformClick();
                models.Close();
                Check(!advanced.Visible && !effort.Visible && tutor.Efforts.Count == 0,
                    "a model whose list offers no choice of level has no Advanced row");
                model.PerformClick();
                models.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Claude Sonnet Y").PerformClick();
                models.Close();
                Check(advanced.Visible && tutor.SelectedEffort?.Id == null, "a model chosen again starts at its own default");
                advanced.PerformClick();
                effort.PerformClick();
                menu.Items.Cast<ToolStripMenuItem>().Last().PerformClick();
                menu.Close();
                Check(effort.Text == "Max", "Max is chosen again");
            });
            service.ShowAIOptions(main);
            await options;

            await AskAs(tutor, recipient, "Synthetic question at Max");
            Check(Level(Sent()) == "max" && Sent()["output_config"].AsObject().Count == 1 && Sent().S("model") == "claude-sonnet-y"
                && Sent().I("max_tokens") == ClaudeClient.LargeMaxTokens, "a chosen Max is sent as the effort, with the larger response limit");

            var staleMax = tutor.Efforts[^1];
            tutor.ChooseModel(tutor.Models.Single(item => item.Id == "claude-haiku-x"));
            Check(tutor.SelectedEffort?.Id == null && tutor.Efforts.Select(level => level.Name).SequenceEqual(["Model default", "Low", "Medium", "High", "Max"]),
                "another model starts at its own default and offers only its own levels, and none that StatsDirect does not know");
            tutor.ChooseEffort(staleMax);
            Check(tutor.SelectedEffort?.Id == null, "a level from another model's menu is ignored");
            tutor.ChooseEffort(tutor.Efforts[^1]);
            await AskAs(tutor, recipient, "Synthetic question at Max on a smaller model");
            Check(Level(Sent()) == "max" && Sent().I("max_tokens") == 32_000, "the larger limit never exceeds the model's own maximum");
            tutor.ChooseEffort(tutor.Efforts[3]);
            await AskAs(tutor, recipient, "Synthetic question at High");
            Check(Level(Sent()) == "high" && Sent().I("max_tokens") == ClaudeClient.MaxTokens, "a chosen High is sent with the usual limit");
        }

        using (var service = Start())
        {
            var tutor = service.Tutor;
            await service.CheckConnectionAsync();
            Check(tutor.Account?.Recipient == recipient && tutor.Choice?.Id == "claude-haiku-x" && tutor.SelectedEffort?.Id == "high",
                "after a restart the chosen model keeps its level");
            await AskAs(tutor, recipient, "Synthetic question after a restart");
            Check(Level(Sent()) == "high", "a question after the restart uses the saved level");
        }

        // The model no longer offers the saved level: its own default applies and nothing is sent.
        fixture.ModelList = fixture.ModelList.Replace("""
            "high":{"supported":true},"xhigh":null
            """, """
            "high":{"supported":false},"xhigh":null
            """);
        using (var service = Start())
        {
            var tutor = service.Tutor;
            await service.CheckConnectionAsync();
            Check(tutor.Choice?.Id == "claude-haiku-x" && tutor.SelectedEffort?.Id == null && !tutor.Efforts.Any(level => level.Id == "high"),
                "a saved level the model no longer offers gives way to the model's default");
            await AskAs(tutor, recipient, "Synthetic question after the level was withdrawn");
            Check(Sent()["output_config"] == null, "no level is sent once the model has withdrawn it");
            tutor.ChooseEffort(tutor.Efforts.Single(level => level.Id == "low"));
            await tutor.SignOutAsync();
            await tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
            Check(tutor.Account.Recipient == recipient && tutor.Choice?.Id == "claude-haiku-x" && tutor.SelectedEffort?.Id == null,
                "removing the key keeps its model but not its level, as signing out of ChatGPT does");
            tutor.ChooseEffort(tutor.Efforts.Single(level => level.Id == "low"));
            await tutor.ConnectClaudeAsync(ClaudeFixture.Second, CancellationToken.None);
            Check(tutor.Account.Recipient != recipient && tutor.Choice?.Id == "claude-sonnet-y" && tutor.SelectedEffort?.Id == null,
                "another key does not inherit the first key's model or level");
            await AskAs(tutor, tutor.Account.Recipient, "Synthetic question with the second key");
            Check(Sent()["output_config"] == null, "the second key's question uses its model's default");
        }
    }
}
