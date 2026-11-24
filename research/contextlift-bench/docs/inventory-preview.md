# Inventory preview (read-only look, Nov 13, 2026)

Full M0 inventory (checksums for every artifact) is the first implementation step. What was observed so far:

- Dataset root: `~/local-databases/bird/`
  - `dev/dev_20240627/`: `dev.json` (1,534 questions, sha256 prefix `630272f2b1c44d8c`), `dev.sql`, `dev_tables.json`,
    `dev_tied_append.json`, `dev_databases.zip`
  - `dev/dev_databases/dev_databases/<db>/<db>.sqlite` and `database_description/*.csv` for 11 databases
  - `train/train/`: `train.json`, `train_gold.sql`, `train_tables.json` (69 databases)
  - `question_catalog.csv/json`: locally generated catalog; dev rows labelled `dev_20251106`, same 1,534 questions
- Difficulty (dev): simple 925, moderate 464, challenging 145. Empty evidence: 148 questions.
- **Not found locally:** BIRD's official evaluator script and licence files (fetch from the BIRD repo at a pinned commit).
- The same BIRD databases are also loaded into local Docker Postgres / MySQL / SQL Server / Oracle (`load_bird.py`).
  The core study uses the **native SQLite** databases (BIRD's dialect and official evaluator); multi-engine runs are an
  optional extension.

Context sizes (question-weighted, ~4 characters per token):

| Database | Questions | Schema tokens | Description tokens |
|---|---|---|---|
| california_schools | 89 | 984 | 3,573 |
| card_games | 191 | 1,197 | 3,146 |
| codebase_community | 186 | 1,134 | 1,320 |
| debit_card_specializing | 64 | 263 | 298 |
| european_football_2 | 129 | 1,824 | 3,008 |
| financial | 106 | 735 | 1,241 |
| formula_1 | 174 | 1,354 | 2,026 |
| student_club | 158 | 553 | 1,339 |
| superhero | 129 | 563 | 1,277 |
| thrombosis_prediction | 163 | 751 | 1,348 |
| toxicology | 145 | 243 | 358 |
| **Weighted average** | | **920** | **1,763** |
