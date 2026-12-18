# Claude in StatsDirect for Windows

## Connect for the first time

1. Open **Help > AI Options**, choose **Claude (API key)** and select **Set up Claude…**, then **Open Claude Console**.
2. Check your Claude Console organisation’s balance, spending limits and automatic top-ups. API usage can cost extra. If your plan includes monthly API credits, see [Anthropic’s instructions for linking an organisation](https://support.claude.com/en/articles/17154008-monthly-api-credits-for-max-ultra-and-team-plans).
3. On the [API keys page of Claude Console](https://platform.claude.com/keys/api-keys), choose **Keys > Create key**. If asked where you’ll use it, choose **Somewhere else** or **Continue with an API key**. The local-machine option is for command-line sign-in. See [Anthropic’s key guide](https://platform.claude.com/docs/en/get-api-key).
4. Create a developer key called StatsDirect, linked to you and scoped to one approved workspace. Ask your administrator if this option is unavailable. Never use an admin key or paste a key into a chat, workbook or support message.
5. Copy the full key when it appears, return to StatsDirect and select **Paste key and connect**. StatsDirect reads the clipboard only then, and uses nothing from it except a Claude key. You can also paste the key into the masked **Claude API key** field and select **Connect**. StatsDirect requests the available models directly from Anthropic. Verification sends no question or document and does not check your credit balance.
6. Check **Key verified** and review the **Model** selection. StatsDirect prefers an active Sonnet model when available. Prices may vary by model. The model list does not establish a user's email address.

## Use or change the connection

The same choice applies to Worksheet AI Assist, Script AI, Report AI and the Learning tutor. Windows Data Protection encrypts the key for the current Windows user. StatsDirect verifies it on reconnect. **Change API key…** replaces the saved key after successful verification. Changing providers or keys separates previous conversations and clears sharing approvals. Switching away retains the key for a later return. **Remove key** forgets it locally. Revoke it separately in Claude Console if needed.

Each question goes directly to Anthropic with the permitted conversation and reference material. Claude cannot open documents or run local tools. When sharing one workbook, select a visible rectangle of 2 to 4,000 cells in up to 32 columns. Row 1 headings can accompany the selection. A single cursor position sends no cell values. Check **Data used** in the worksheet chat. The unchanged public Example workbook shares automatically. Worksheet AI asks before reading a report. Review suggested R code before running it.

An answer appears as Claude writes it. Suggested R code stays folded, and its buttons wait until the answer is complete. **Stop** ends the answer at once. An answer that was stopped, cut off by the network or ended at Claude’s output limit is kept as incomplete, and its R code cannot be run from the conversation. StatsDirect shows only Claude’s answer text, never its reasoning.

## For administrators

Under `HKLM\Software\Policies\StatsDirect` (64-bit view), set the string `AIProvider` to `Claude` to require Claude. Each user supplies a key. This setting alone does not enforce a particular Claude organisation. Keep keys out of registry policy. Only permit approved providers and data categories. Connections use HTTPS to `api.anthropic.com`. There is no automatic fallback to another provider.

The [existing AI restrictions](README.md#windows-administrator-ai-policy) apply. Level 2 allows the current question and built-in teaching material only. A required ChatGPT workspace at that level conflicts with a Claude lock and blocks online access. Level 3 disables all online AI.
