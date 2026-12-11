# Sample data licence

The code in this repository is under the [Apache License 2.0](../LICENSE). The **sample data** is not.

The files in `seed/products/` (semantic views, glossaries, KPIs, ontologies, dashboards and saved queries, including
values shown in their charts) are derived from the **BIRD** benchmark's dev set, and so are the sample databases that
`./setup.sh --with-samples` downloads from the BIRD site and loads. BIRD is published under the
[Creative Commons Attribution-NonCommercial 4.0 International licence (CC BY-NC 4.0)](https://creativecommons.org/licenses/by-nc/4.0/).
These derived files are shared under the same licence:

- **Attribution.** Credit BIRD (below) when you share them or work based on them.
- **Non-commercial.** Don't use the sample data, or the products built from it, for commercial purposes. Replace them
  with your own data for any commercial use.

Changes made: the BIRD SQLite databases were loaded into PostgreSQL, MySQL, SQL Server and Oracle (and optionally into
Iceberg tables on Snowflake, Databricks or BigQuery), and ValuePulse generated the semantic layer, glossary, KPIs,
ontology, dashboards and queries on top of them.

## Source

BIRD (BIg Bench for LaRge-scale Database Grounded Text-to-SQL Evaluation), <https://bird-bench.github.io/>.

> Jinyang Li, Binyuan Hui, Ge Qu, et al. *Can LLM Already Serve as A Database Interface? A BIg Bench for Large-Scale
> Database Grounded Text-to-SQLs.* Advances in Neural Information Processing Systems (NeurIPS) 2023.
