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
