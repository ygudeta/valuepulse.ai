# SQL parse responses fail to deserialize: 'ast' is not an object, so query-type detection always falls back and logs thousands of errors

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/69

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Explorer
2. Add the Formula 1 product as a new query tab
3. Type a SELECT query in the editor
4. Run the query

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-text-to-sql-sqlglot-ast-response-deserialize-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-text-to-sql-sqlglot-ast-response-deserialize-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-explorer.png](before/01-explorer.png)
![02-add-source.png](before/02-add-source.png)
![02-f1-tab.png](before/02-f1-tab.png)
![02-product-picker.png](before/02-product-picker.png)
![02-product-search.png](before/02-product-search.png)
![02-typed.png](before/02-typed.png)
![03-result.png](before/03-result.png)
![03-typed.png](before/03-typed.png)
![04-result.png](before/04-result.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Explorer
2. Add the Formula 1 product as a new query tab
3. Type a SELECT query in the editor
4. Run the query

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-text-to-sql-sqlglot-ast-response-deserialize-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-text-to-sql-sqlglot-ast-response-deserialize-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-explorer.png](after/01-explorer.png)
![02-add-source.png](after/02-add-source.png)
![02-f1-tab.png](after/02-f1-tab.png)
![02-product-picker.png](after/02-product-picker.png)
![03-typed.png](after/03-typed.png)
![04-result.png](after/04-result.png)
