# MCP ask counts superheroes matching skin OR hair OR eye colour for 'blue eyes' (239 instea

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/43

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Blue eyes
2. Blue hair
3. Green skin
4. Superheroes by publisher
5. FAILED: Blue eyes: count 234 not found; Blue eyes: SQL still contains skin_colour_id; Blue eyes: SQL still contains hair_colour_

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-mcp-ask-eye-colour-filter-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-mcp-ask-eye-colour-filter-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-blue-eyes.png](before/01-blue-eyes.png)
![02-blue-hair.png](before/02-blue-hair.png)
![03-green-skin.png](before/03-green-skin.png)
![04-superheroes-by-publisher.png](before/04-superheroes-by-publisher.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the superhero data product
2. Expand its ontology and open the Superhero graph chat
3. Blue eyes: expect 234, eye colour only
4. Blue hair: hair colour only
5. Green skin: skin colour only
6. Single link: superheroes by publisher
7. Blue eyes or blue hair: those two colours only, never skin
8. Reverse direction: a hero's eye colour
9. PulseIQ, same product: blue eyes must match the graph count
10. PulseIQ: blue hair must match the graph count
11. PulseIQ: green skin must match the graph count

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-mcp-ask-eye-colour-filter-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-mcp-ask-eye-colour-filter-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-blue-eyes.png](after/01-blue-eyes.png)
![01-integrations.png](after/01-integrations.png)
![02-blue-hair.png](after/02-blue-hair.png)
![02-detail.png](after/02-detail.png)
![02-graph-chat.png](after/02-graph-chat.png)
![03-blue-eyes-sql.png](after/03-blue-eyes-sql.png)
![03-blue-eyes.png](after/03-blue-eyes.png)
![03-blue-hair.png](after/03-blue-hair.png)
![03-green-skin.png](after/03-green-skin.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-blue-hair-sql.png](after/04-blue-hair-sql.png)
![04-blue-hair.png](after/04-blue-hair.png)
![04-channel.png](after/04-channel.png)
![04-green-skin.png](after/04-green-skin.png)
![04-superheroes-by-publisher.png](after/04-superheroes-by-publisher.png)
![05-green-skin-sql.png](after/05-green-skin-sql.png)
![05-green-skin.png](after/05-green-skin.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![05-superheroes-by-publisher.png](after/05-superheroes-by-publisher.png)
![06-publisher-sql.png](after/06-publisher-sql.png)
![06-publisher.png](after/06-publisher.png)
![06-removed.png](after/06-removed.png)
![07-blue-eyes-pulseiq-answer.png](after/07-blue-eyes-pulseiq-answer.png)
![07-blue-eyes-pulseiq-question.png](after/07-blue-eyes-pulseiq-question.png)
![07-eyes-or-hair-sql.png](after/07-eyes-or-hair-sql.png)
![07-eyes-or-hair.png](after/07-eyes-or-hair.png)
![08-abe-eyes-sql.png](after/08-abe-eyes-sql.png)
![08-abe-eyes.png](after/08-abe-eyes.png)
![08-blue-hair-pulseiq-answer.png](after/08-blue-hair-pulseiq-answer.png)
![08-blue-hair-pulseiq-question.png](after/08-blue-hair-pulseiq-question.png)
![09-blue-eyes-pulseiq-answer.png](after/09-blue-eyes-pulseiq-answer.png)
![09-blue-eyes-pulseiq-question.png](after/09-blue-eyes-pulseiq-question.png)
![09-green-skin-pulseiq-answer.png](after/09-green-skin-pulseiq-answer.png)
![09-green-skin-pulseiq-question.png](after/09-green-skin-pulseiq-question.png)
![10-blue-hair-pulseiq-answer.png](after/10-blue-hair-pulseiq-answer.png)
![10-blue-hair-pulseiq-question.png](after/10-blue-hair-pulseiq-question.png)
![11-green-skin-pulseiq-answer.png](after/11-green-skin-pulseiq-answer.png)
![11-green-skin-pulseiq-question.png](after/11-green-skin-pulseiq-question.png)
![failure.png](after/failure.png)
