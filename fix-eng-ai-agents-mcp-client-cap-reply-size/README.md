# Connected MCP servers: a tool reply of any size is read whole into memory and passed on to the agent unclipped

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/134

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open PulseIQ home
2. Open Connectors
3. Add custom MCP server factory-test mcp long-reply
4. Add custom MCP server factory-test mcp short-reply
5. Ask PulseIQ to call the long-text tool
6. Control: ask the short-reply connector
7. Delete the factory-test connectors

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-mcp-client-cap-reply-size-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-mcp-client-cap-reply-size-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-home.png](before/01-home.png)
![02-connectors.png](before/02-connectors.png)
![03-added-long.png](before/03-added-long.png)
![03-form-long.png](before/03-form-long.png)
![04-added-short.png](before/04-added-short.png)
![04-form-short.png](before/04-form-short.png)
![05-answer-long.png](before/05-answer-long.png)
![05-asked.png](before/05-asked.png)
![06-answer-short.png](before/06-answer-short.png)
![07-cleaned.png](before/07-cleaned.png)
![07-cleanup-error.png](before/07-cleanup-error.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open PulseIQ home
2. Open Connectors
3. Add custom MCP server factory-test mcp long-reply
4. Add custom MCP server factory-test mcp short-reply
5. Add custom MCP server factory-test mcp endless-reply
6. Ask PulseIQ to call the long-text tool
7. Ask the endless-reply connector: refused quickly
8. Control: ask the short-reply connector
9. Delete the factory-test connectors

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-mcp-client-cap-reply-size-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-ai-agents-mcp-client-cap-reply-size-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-home.png](after/01-home.png)
![02-connectors.png](after/02-connectors.png)
![03-added-long.png](after/03-added-long.png)
![03-form-long.png](after/03-form-long.png)
![04-added-short.png](after/04-added-short.png)
![04-form-short.png](after/04-form-short.png)
![05-added-endless.png](after/05-added-endless.png)
![05-form-endless.png](after/05-form-endless.png)
![06-answer-long.png](after/06-answer-long.png)
![06-asked.png](after/06-asked.png)
![07-answer-endless.png](after/07-answer-endless.png)
![08-answer-short.png](after/08-answer-short.png)
![09-cleaned.png](after/09-cleaned.png)
