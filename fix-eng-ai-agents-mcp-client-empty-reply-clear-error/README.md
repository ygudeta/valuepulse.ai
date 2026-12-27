# Connected MCP servers: an empty or cut-off reply is reported as a success with no text, or as a raw JSON parse error

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/133

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open PulseIQ and the Connectors dialog
2. Add custom MCP server: factory-test mcp early-close
3. Add custom MCP server: factory-test mcp empty-body
4. Read what each card says about its tools
5. FAILED: card does not show the plain error:
factory-test mcp early-close
http://127.0.0.1:53773/mcp · 0 tools
Disconnect

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-mcp-client-empty-reply-clear-error-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-mcp-client-empty-reply-clear-error-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-connectors-dialog.png](before/01-connectors-dialog.png)
![02-connected-early-close.png](before/02-connected-early-close.png)
![03-connected-empty-body.png](before/03-connected-empty-body.png)
![04-cards.png](before/04-cards.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open PulseIQ and the Connectors dialog
2. Add custom MCP server: factory-test mcp early-close
3. Add custom MCP server: factory-test mcp empty-body
4. Add custom MCP server: factory-test notes broken
5. Add custom MCP server: factory-test notes working
6. Read what each card says about its tools
7. PulseIQ: ask the broken notes app (its tool list works, its tool call comes back empty)
8. PulseIQ: control, ask the working notes app
9. Clean up the factory-test connectors

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-mcp-client-empty-reply-clear-error-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-mcp-client-empty-reply-clear-error-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-connectors-dialog.png](after/01-connectors-dialog.png)
![02-connected-early-close.png](after/02-connected-early-close.png)
![03-connected-empty-body.png](after/03-connected-empty-body.png)
![04-cards.png](after/04-cards.png)
![04-connected-call-empty.png](after/04-connected-call-empty.png)
![05-cleaned-up.png](after/05-cleaned-up.png)
![05-connected-working.png](after/05-connected-working.png)
![06-cards.png](after/06-cards.png)
![07-pulseiq-broken.png](after/07-pulseiq-broken.png)
![08-pulseiq-working.png](after/08-pulseiq-working.png)
![09-cleaned-up.png](after/09-cleaned-up.png)
