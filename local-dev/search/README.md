# Enterprise search regression

`seed.py` uploads `seed/*.md` to WorkIQ (six files for user 13; "Revenue note - confidential" for user 8, not shared),
then `search_test.py` runs the real search hub in Enterprise mode and checks:

- "revenue note" keeps both words (it used to search only "revenue");
- `Revenue note.md` first, then `Q3 Board Update.md` (the phrase is past the first 280 characters — it used to be missed),
  then `Revenue forecast.md`; generic notes ("Meeting notes", "Weekly notes") below every revenue file;
- another person's private file is never shown, but its owner finds it;
- "thrombosis" isn't cut to "thrombosi"; a question that is only a file type ("notes") still finds notes.

How it ranks: the question's own words are searched (the router's rewrite only when the question has none);
file-type words (note, memo, deck, slides, spreadsheet, sheet, workbook, pdf) steer towards that kind of file instead of
being required; files come from meaning (dense) and keyword (sparse, rank-fused) retrieval; passages are scored on their
full text; a file with every word outranks one with some; the exact phrase counts more than one word in a name.

## Business-user scenarios
`scenario_test.py` asks 19 everyday questions as a business user (user 13) and an admin (user 2): products
("loan portfolio"), dashboards ("which dashboards show fuel sales?"), synonyms ("credit card spending at gas stations"),
documents ("q3 board update"), typos ("formla 1" → formula, shown as "you typed formla 1"), nonsense (finds nothing),
and permissions — the business user sees only the Thrombosis dashboard they may open (no hidden product, KPIs,
tables or concepts), and a typo correction never reveals a hidden item; the admin sees all of it.

Also: a word counts only where a word starts ("action" doesn't match "transaction"); within a group, hits under a third
of the best are dropped; with three or more words, a hit needs at least two; meaning-only file matches use the raw
vector similarity (the reranker's boosted score let every file through); a word found nowhere is corrected to the nearest
word of the company's product, dashboard, query and file names — kept only when the corrected search finds something
the person can see.

## Relevance evaluation
`eval_set.json` holds 58 judged questions (business user and admin): topics, dashboards, paraphrases and synonyms,
documents, typos, nonsense (must find nothing) and permission cases (`forbid` must never appear). `eval.py` runs them
through `GET /search/everything` for ranking variants and reports nDCG@10 (graded), group MRR (rank of the best answer
inside its own group, as people see it), Recall@10, empty-query accuracy, permission leaks (must be 0) and median time.
```
ISO_TOKENS=<tokens> python3 eval.py scan arangosearch+auth arangosearch+auth+autorerank arangosearch+auth+rerank
```
Variants: `scan` (substring scan) or `arangosearch` (indexed BM25 with English stemming, view `vp_catalog_search`
over tables, columns, KPIs and concepts); `+auth` authority prior (dashboards on a product, 360s including it, saved
queries, views, favourites, certification — at most ×1.3); `+rerank` the AI model reorders the top 15 per group
(component "Search Reranker", 8 s limit, falls back to the usual ranking); `+autorerank` only when no result has every
word of the question. Settings: `Search:Engine`, `Search:Authority`, `Search:Rerank` (off | auto | always).
