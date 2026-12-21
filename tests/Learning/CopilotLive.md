# Copilot checks and spending

## Routine checks

Use `STATSDIRECT_LEARNING_ONLY=copilot` with no arguments to exercise the client, sharing rules and live-test spending guard with simulated accounts and responses. The guard contributes 17 checks covering authorisation, request limits, continued chats and answer recording. Use `STATSDIRECT_LEARNING_ONLY=streaming` with no arguments for paced, interrupted replies. Both are offline. Run in a fresh StatsDirect profile and WebView2 folder with the usual Learning test prerequisites. Neither mode needs any Microsoft credentials.

## Separately approved live verification

Work IQ can charge for each question. A live test requires current permission for the specific run. Machine policy must allow the selected provider and data sharing. The `CopilotRequestsPerLaunch` machine policy still applies. Repeating a command can incur additional charges.

Use only made-up fixtures and the authorised Microsoft 365 work or school test account for the configured tenant and client. The account comes from the dedicated `STATSDIRECT_LIVE_STORAGE` folder. With no cached sign-in, `STATSDIRECT_LIVE_SIGNIN=1` opens sign-in for the account holder. Keep that folder private, separate from the user's profile and outside the artifacts. Use isolated `STATSDIRECT_USER_DATA_ROOT` and `WEBVIEW2_USER_DATA_FOLDER` folders. Keep reply artifacts private and leave `STATSDIRECT_LIVE_RAW` unset unless raw streams are specifically needed. Streams may echo prompts and synthetic data.

Select `STATSDIRECT_LEARNING_ONLY=copilot-live` **and** pass the approved arguments to `StatsDirect.LearningChecks.exe` for that invocation. A script selecting live mode without these arguments fails before the fixture opens the sign-in store. Leave `STATSDIRECT_LIVE_PART` unset or set it to the exact part approved on the command line. A conflicting value stops the run.

Each live question includes the test prompt and the context the selected assistant permits, such as StatsDirect guidance, method names, teaching material, approved synthetic data and permitted chat history. The Work IQ request also includes a time zone hint. The same client and sharing checks apply as in the installed program.

| Arguments | Maximum question attempts | Coverage |
| --- | ---: | --- |
| `--allow-paid-copilot` | 1 | One paired t test question with a synthetic selection, a streamed answer and local validation of the suggested R |
| `--allow-paid-copilot stream` | 1 | Same as the default live check |
| `--allow-paid-copilot columns` | 1 | A paired t test question on two synthetic columns without headings |
| `--allow-paid-copilot panes` | 6 | One shared column question, two after withdrawal, one made-up R script, one made-up report result and one Learning question |
| `--allow-paid-copilot full` | 12 | Six worksheet R questions and the six pane checks |
| `--allow-paid-copilot followup` | 2 | Two questions in a row in a worksheet conversation that shares nothing. The second must continue the same Copilot conversation: one conversation start, two questions |
| `--allow-paid-copilot methods` | 15 | The separate 5.4.11 method matrix, with 13 shared synthetic selections and two unshared scenarios |

The guard counts conversation starts and question POSTs separately across all clients in the test process. Each has the table's maximum. A continued chat needs no new start. A failed POST uses its allowance. The test reports both counts and the number of recorded replies, without identifying the account.

The default live check allows 11 fewer questions than `full` alone (91.7% fewer) or 26 fewer than `full` plus `methods` (96.3% fewer). These are question counts. Actual credit costs vary. The smaller check covers fewer cases. Replacing a routine live run with the offline checks uses zero Copilot credits. A simulated pass does not verify the live service.

## Method matrix and Claude

The existing `STATSDIRECT_LIVE_PART=methods` runner needs `--allow-paid-copilot methods` when it selects `copilot-live`. For either provider, `STATSDIRECT_LIVE_ONLY_METHODS` narrows the matrix to scenario names containing the given text. An unmatched filter fails the run.

The separate paid Claude runner uses `STATSDIRECT_LEARNING_ONLY=claude-live` and the Anthropic account whose saved test API key is in its dedicated `STATSDIRECT_LIVE_STORAGE` folder. It needs its own approval and no Copilot arguments. Set `STATSDIRECT_LIVE_PART=methods` for the same 15 method scenarios. Other Claude parts remain `stream` (1), `columns` (1), `panes` (6), `effort` (the first worksheet R question twice at different settings) and the full run (12 when unset). The Copilot guard does not limit Claude usage.
