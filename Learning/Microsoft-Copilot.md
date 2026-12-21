# Microsoft Copilot in StatsDirect for Windows

## For staff

StatsDirect offers Microsoft Copilot only where your organisation’s IT department has set it up (see below). Until then, **Help > AI Options** has a request to email to IT or copy into a support ticket, and opens the Help page **Set up Microsoft Copilot for your organisation**. StatsDirect sends nothing itself. Once it is set up, open **Help > AI Options**, choose **Microsoft Copilot (work or school)**, then **Sign in to Microsoft Copilot**. Choose your work or school account in the Microsoft sign-in window. Check the account in AI Options or focus **Send** to see who will receive the question. Your organisation may have fixed the choice of provider.

The same connection serves Worksheet AI Assist, Script AI, Report AI and the Learning tutor. Sign-in is separate from sharing. Switching provider keeps earlier messages local and clears sharing permissions. You can sign out of each provider in AI Options. Signing out of StatsDirect leaves your browser’s Microsoft session alone.

When sharing is allowed, select one visible rectangle in one shared workbook before sending a data question. **Send** includes that selection, its row 1 text headings and the names of the workbook and worksheet, up to 32 columns and 4,000 selected cells. A lone cursor sends no cell values. With several shared workbooks, the assistant gets workbook names and no cell values. Avoid hidden or filtered cells. Expand **Data used** in the worksheet conversation to see the cells included in a reply.

The unchanged public Example workbook is shared automatically when policy allows. Worksheet AI asks before it first reads a report. Script and Report AI can include excerpts of documents you confirm. Check the selected cells and headings, remove identifying information and follow your organisation’s rules. An online question goes to the selected provider.

### Using fewer Copilot requests

In the worksheet, report or script pane, **More > Quick answers on this computer** prepares a draft. Press **Send** to answer a supported question locally. You can also type one of these questions.

- **What is a confidence interval?** and other common definitions use explanations included with StatsDirect.
- **Help me choose a statistical method.** opens the worksheet method guide where policy allows. A later question that needs Copilot can use a request.
- **Summarise my selection.** uses a single approved selection of numeric cells. A missing or unsuitable selection gives a local explanation.
- **Explain the latest result.** checks for a complete paired t test. In Report AI, **Interpret this.** uses the focused entry. In Worksheet AI you must still have the workbook shared and give permission for the report. Permission for a local explanation grants no ongoing access to Copilot.

These answers are labelled **StatsDirect · on this computer**. Their text and questions are omitted from later online history. Workbook sharing still applies to later online questions. Review sharing every time you switch to online help. Other questions can go to Copilot as usual. To ask Copilot directly about a supported question, choose **More > Prepare draft for Copilot** and review the draft beginning with **Ask Copilot:** before pressing **Send**.

**More** shows the number of Copilot questions dispatched since launch. This includes requests stopped after dispatch and requests that returned an error. Only your organisation’s usage records can establish actual credit consumption.

Copilot answers from the supplied context. The Windows client does not turn Copilot’s text into commands. Use the local method choices, **Analyse** and the existing R review controls for actions. ChatGPT model, effort and allowance controls apply only to ChatGPT.

An answer appears as Copilot writes it. Suggested R code stays folded, and its buttons wait until the answer is complete. **Stop** ends the answer at once. An answer that was stopped or cut off by the network is kept as incomplete, and its R code cannot be run from the conversation.

## For IT administrators

Use a pilot group and synthetic data first. A Microsoft 365 sign-in alone does not establish Work IQ access or approval for clinical data. StatsDirect supplies no registration of its own. Each organisation provisions its own application and deploys its own two public identifiers. Until it does, **AI Options** does not list Microsoft Copilot as a provider and shows the request for IT instead, unless policy requires another provider or turns online AI off. If the settings are incomplete or invalid, it shows the explanation and the guide alone.

1. [Enable Work IQ](https://learn.microsoft.com/en-us/microsoft-365/copilot/extensibility/work-iq/enable-work-iq) in your organisation. Configure billing and eligibility for your intended users. Review spending limits and alerts.
2. Register a [desktop application](https://learn.microsoft.com/en-us/entra/identity-platform/scenario-desktop-app-configuration) in your Microsoft Entra directory for accounts in this organisation only. Under **Mobile and desktop applications**, add `http://localhost` as a redirect URI for browser sign-in. Use the public client flow with PKCE. No client secret belongs in StatsDirect or in policy.
3. Request the delegated [WorkIQAgent.Ask permission](https://learn.microsoft.com/en-us/microsoft-365/copilot/extensibility/work-iq/permissions). Review it before granting administrator consent. The scope includes read and write access to Microsoft 365 resources within the signed-in user’s and Work IQ agent’s permissions. Apply your organisation’s user assignment, access and data governance controls.
4. Deploy the following **REG_SZ** values to the 64-bit machine key `HKLM\SOFTWARE\Policies\StatsDirect` using Group Policy or your device management system. Deploy the values together while StatsDirect is closed, then restart it.

| Value name | Copilot-only configuration |
| --- | --- |
| `AIProvider` | `MicrosoftCopilot` |
| `CopilotTenantId` | Your Entra Directory (tenant) ID in GUID form |
| `CopilotClientId` | Your registered Application (client) ID in GUID form |

Omit `AIProvider` to allow a choice with the organisation’s configured registration. Set it to `ChatGPT` to require ChatGPT. To remove the deployment, remove the three values together. **AI Options** then shows the request for IT again, and anyone who had chosen it is asked to choose another provider. A locked Copilot provider needs both IDs. Invalid settings or a conflicting ChatGPT workspace requirement block online AI. There is no fallback to another provider after a connection failure.

Optionally set `CopilotRequestsPerLaunch` as a **REG_DWORD** in the same machine key. Omit it for no local cap. A value of zero blocks Copilot questions while retaining permitted local answers. Positive values up to 2,147,483,647 limit dispatched questions per running instance of StatsDirect. An invalid or unreadable setting blocks sending. The client checks the limit again before sending each question. The count resets on application restart. Keep organisation-wide spending controls in place.

Keep [AI sharing restrictions](README.md#windows-administrator-ai-policy) independent. For a questions-only pilot set the **DWORD** `AISecurityLevel` to `2`. This keeps documents and earlier turns out of the request. Level `3` disables online AI. At level 2 a `ChatGPTWorkspaceId` requires ChatGPT, so resolve any conflicting workspace policy before deploying Copilot only. Microsoft 365 may still use workplace context available to the user. StatsDirect requests web search off for each Work IQ turn.

## Check a pilot workstation

1. Start StatsDirect with the policy applied. Check **AI Options** shows **Microsoft Copilot (work or school)**, a disabled provider list and the organisation restriction. Confirm that a saved ChatGPT session does not open.
2. Sign in using an eligible work account and restart. Check the same Microsoft account is shown. Under level 2 check sharing is disabled. Confirm level 3 blocks sign-in and sending.
3. Only where sharing is allowed, enter a heading and the fictional values 26, 53 and 68. Select the three values, confirm workbook sharing and ask **What is the mean of the selected values?** Check for 49, the local label and an unchanged request count. Only during an approved online check, use **Prepare draft for Copilot** with the same question and check the **Data used** receipt. Sign out and confirm the account no longer restores.

StatsDirect protects the Microsoft token cache using Windows data protection for the current Windows user, scoped to the tenant and client. The worksheet, script and report panes can reuse a [Work IQ conversation](https://learn.microsoft.com/en-us/microsoft-365/copilot/extensibility/work-iq/rest/copilotconversation-chat) for consecutive document-free questions. Reuse requires an exact match to the permitted history, instructions, account and sharing state in the same chat. Active sharing, restricted mode, a new conversation, expired history, interrupted replies and changes to the permitted context require a separate conversation. Each online question still sends a chat request. Continuation state is held only in memory. Ending a local session does not delete information already processed by a provider.

Developers can run `tests/Learning` with `STATSDIRECT_LEARNING_ONLY=copilot`, `STATSDIRECT_TEST_NODE` set to the Node executable and isolated user and WebView2 profiles. `STATSDIRECT_LEARNING_ONLY=streaming` runs both services’ answers as paced synthetic streams, from the cases in `tests/Learning/Fixtures/Streams/streams.json`. These suites use simulated accounts and HTTP responses. They require no organisation sign-in and send no live requests. Use `copilot-economy` for a shorter comparison of synthetic requests and UTF-8 prompt sizes. Live checks incur potential charges and require separate approval. See [Copilot checks and spending](../tests/Learning/CopilotLive.md).
