semantic_models:
  - table_name: account
    name: "Financial Account Register"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account_id (bigint) · customer account identifier
        observed: 4,500 rows, 0% empty, 4,500 distinct, range 1 .. 11382
        rule: Unique per row; ids are sparse, reaching 11382 across 4,500 rows.
        points to: many rows here → one disp row (join disp.account_id); many rows here → one trans row (join trans.account_id); many rows here → one order row (join order.account_id); many rows here → one loan row (join loan.account_id)
      - date (nvarchar) · account record calendar date
        observed: 4,500 rows, 0% empty, 1,535 distinct, range 1993-01-01 .. 1997-12-29, format YYYY-MM-DD
        rule: Stored as nvarchar in YYYY-MM-DD format; cast to date before date arithmetic, though text order matches chronological order.
      - district_id (bigint) · geographic district identifier
        observed: 4,500 rows, 0% empty, 77 distinct, range 1 .. 77
        rule: Identifier code, not a quantity; do not sum or average it.
        points to: many rows here → one district row (join district.district_id)
      - frequency (nvarchar) · statement issuance schedule
        observed: 4,500 rows, 0% empty, 3 distinct, range POPLATEK MESICNE .. POPLATEK TYDNE
        values: 'POPLATEK MESICNE' (4,167) = Monthly statement issuance (Czech: 'monthly fee'); 'POPLATEK TYDNE' (240) = Weekly statement issuance (Czech: 'weekly fee'); 'POPLATEK PO OBRATU' (93) = Statement issued after each transaction (Czech: 'after turnover')
        rule: Czech codes: MESICNE monthly, TYDNE weekly, PO OBRATU after each transaction.
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON account.account_id = disp.account_id"
        cardinality: many_to_one
      - target_table: district
        condition: "LEFT JOIN district ON account.district_id = district.district_id"
        cardinality: many_to_one
      - target_table: trans
        condition: "LEFT JOIN trans ON account.account_id = trans.account_id"
        cardinality: many_to_one
      - target_table: order
        condition: "LEFT JOIN order ON account.account_id = order.account_id"
        cardinality: many_to_one
      - target_table: loan
        condition: "LEFT JOIN loan ON account.account_id = loan.account_id"
        cardinality: many_to_one
    measures:
      - id: account_count
        expr: "COUNT(account_id)"
        synonyms: [total accounts, number of accounts, account total, tracked accounts]
        desc: "Number of account records in the table."
      - id: active_district_count
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [district count, districts with accounts, distinct districts]
        desc: "Number of distinct districts that hold at least one account."
      - id: avg_accounts_per_district
        expr: "CAST(COUNT(account_id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [accounts per district, district density, average district account load]
        desc: "Average number of accounts held per district that has at least one account."
      - id: distinct_account_date_count
        expr: "COUNT(DISTINCT date)"
        synonyms: [unique account dates, distinct record dates, active account days]
        desc: "Number of distinct account record dates."
      - id: monthly_statement_account_count
        expr: "SUM(CASE WHEN frequency = 'POPLATEK MESICNE' THEN 1 ELSE 0 END)"
        synonyms: [monthly accounts, monthly fee accounts, monthly statement count]
        desc: "Number of accounts with monthly statement issuance (POPLATEK MESICNE)."
      - id: weekly_statement_account_count
        expr: "SUM(CASE WHEN frequency = 'POPLATEK TYDNE' THEN 1 ELSE 0 END)"
        synonyms: [weekly accounts, weekly fee accounts, weekly statement count]
        desc: "Number of accounts with weekly statement issuance (POPLATEK TYDNE)."
      - id: after_transaction_statement_account_count
        expr: "SUM(CASE WHEN frequency = 'POPLATEK PO OBRATU' THEN 1 ELSE 0 END)"
        synonyms: [after turnover accounts, per-transaction statement accounts, transaction-triggered statement count]
        desc: "Number of accounts with a statement issued after each transaction (POPLATEK PO OBRATU)."
      - id: monthly_statement_share_pct
        expr: "100.0 * SUM(CASE WHEN frequency = 'POPLATEK MESICNE' THEN 1 ELSE 0 END) / NULLIF(COUNT(account_id), 0)"
        synonyms: [monthly share, percent monthly statements, monthly statement mix]
        desc: "Percentage of accounts with monthly statement issuance."
  - table_name: card
    name: "Payment Card Portfolio Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - card_id (bigint) · payment card identifier
        observed: 892 rows, 0% empty, 892 distinct, range 1 .. 1247
        rule: Every value is unique across rows; one row per card.
      - disp_id (bigint) · disposition record identifier
        observed: 892 rows, 0% empty, 892 distinct, range 9 .. 13660
        rule: Every value is unique across rows; links the card to a client-account disposition.
        points to: many rows here → one disp row (join disp.disp_id)
      - issued (nvarchar) · card issue date
        observed: 892 rows, 0% empty, 607 distinct, range 1993-11-07 .. 1998-12-29, format YYYY-MM-DD
        rule: Stored as text in YYYY-MM-DD format; compare as strings or cast to date before range logic.
      - type (nvarchar) · card product tier
        observed: 892 rows, 0% empty, 3 distinct, range classic .. junior
        values: 'classic' (659) = Standard everyday card product tier; 'junior' (145) = Youth card tier for younger account holders; 'gold' (88) = Premium card product tier
        rule: Three values: classic (659), junior (145), gold (88); classic is the most common tier.
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON card.disp_id = disp.disp_id"
        cardinality: many_to_one
    measures:
      - id: total_card_count
        expr: "COUNT(card_id)"
        synonyms: [number of cards, card portfolio size, total cards issued]
        desc: "Count of all payment card records in the card table."
      - id: distinct_card_count
        expr: "COUNT(DISTINCT card_id)"
        synonyms: [unique cards, unique card count]
        desc: "Count of unique payment cards by card identifier."
      - id: distinct_disposition_count
        expr: "COUNT(DISTINCT disp_id)"
        synonyms: [unique dispositions, client account links, disposition count]
        desc: "Count of unique disposition records linked to cards."
      - id: classic_card_count
        expr: "SUM(CASE WHEN type = 'classic' THEN 1 ELSE 0 END)"
        synonyms: [standard card count, everyday card count]
        desc: "Count of cards in the classic tier, the standard everyday card product."
      - id: gold_card_count
        expr: "SUM(CASE WHEN type = 'gold' THEN 1 ELSE 0 END)"
        synonyms: [premium card count, premium cards]
        desc: "Count of cards in the gold tier, the premium card product."
      - id: junior_card_count
        expr: "SUM(CASE WHEN type = 'junior' THEN 1 ELSE 0 END)"
        synonyms: [youth card count, young client cards]
        desc: "Count of cards in the junior tier, the youth card product for younger account holders."
      - id: gold_card_share
        expr: "CAST(SUM(CASE WHEN type = 'gold' THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(card_id), 0)"
        synonyms: [premium card mix, gold percentage, gold card ratio]
        desc: "Proportion of all cards that are gold tier premium cards."
      - id: first_issue_date
        expr: "MIN(DATE(issued))"
        synonyms: [earliest issue date, portfolio start date]
        desc: "Earliest card issue date in the selected population."
      - id: latest_issue_date
        expr: "MAX(DATE(issued))"
        synonyms: [most recent issue date, last issued date]
        desc: "Most recent card issue date in the selected population."
  - table_name: client
    name: "Financial Client Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - birth_date (nvarchar) · client birth date text
        observed: 5,369 rows, 0% empty, 4,738 distinct
        rule: Stored as nvarchar, not a date type. Cast before date arithmetic, age calculations, or chronological ordering.
      - client_id (bigint) · unique client identifier
        observed: 5,369 rows, 0% empty, 5,369 distinct, range 1 .. 13998
        rule: Unique per row, so one row per client.
        points to: many rows here → one disp row (join disp.client_id)
      - district_id (bigint) · geographic district identifier
        observed: 5,369 rows, 0% empty, 77 distinct, range 1 .. 77
        points to: many rows here → one district row (join district.district_id)
      - gender (nvarchar) · self-reported client gender
        observed: 5,369 rows, 0% empty, 2 distinct
        values: 'M' (2,724) = Male client; 'F' (2,645) = Female client
        rule: Only codes 'M' and 'F' observed; filter on these codes.
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON client.client_id = disp.client_id"
        cardinality: many_to_one
      - target_table: district
        condition: "LEFT JOIN district ON client.district_id = district.district_id"
        cardinality: many_to_one
    measures:
      - id: client_count
        expr: "COUNT(DISTINCT client_id)"
        synonyms: [active clients, total clients, client total, number of clients]
        desc: "Number of distinct clients in the table."
      - id: male_client_count
        expr: "COUNT(DISTINCT CASE WHEN gender = 'M' THEN client_id END)"
        synonyms: [male clients, men clients, male client total]
        desc: "Number of distinct clients whose gender is 'M' (Male)."
      - id: female_client_count
        expr: "COUNT(DISTINCT CASE WHEN gender = 'F' THEN client_id END)"
        synonyms: [female clients, women clients, female client total]
        desc: "Number of distinct clients whose gender is 'F' (Female)."
      - id: male_client_share
        expr: "COUNT(DISTINCT CASE WHEN gender = 'M' THEN client_id END) * 1.0 / NULLIF(COUNT(DISTINCT client_id), 0)"
        synonyms: [percent male, male percentage, male mix]
        desc: "Share of distinct clients who are male, as a proportion of all distinct clients."
      - id: female_client_share
        expr: "COUNT(DISTINCT CASE WHEN gender = 'F' THEN client_id END) * 1.0 / NULLIF(COUNT(DISTINCT client_id), 0)"
        synonyms: [percent female, female percentage, female mix]
        desc: "Share of distinct clients who are female, as a proportion of all distinct clients."
      - id: district_count
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [districts served, active districts, district coverage]
        desc: "Number of distinct geographic districts that have at least one client."
      - id: avg_clients_per_district
        expr: "COUNT(DISTINCT client_id) * 1.0 / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [clients per district, district density, average district client load]
        desc: "Average number of distinct clients per district with clients, a measure of geographic concentration."
  - table_name: disp
    name: "Customer Account Ownership Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account_id (bigint) · bank account identifier
        observed: 5,369 rows, 0% empty, 4,500 distinct
        rule: Not unique per row. 5,369 rows cover 4,500 accounts, so accounts can have several linked clients.
        points to: many rows here → one account row (join account.account_id); many rows here → one trans row (join trans.account_id); many rows here → one order row (join order.account_id); many rows here → one loan row (join loan.account_id)
      - client_id (bigint) · bank client identifier
        observed: 5,369 rows, 0% empty, 5,369 distinct, range 1 .. 13998
        rule: Unique within this table, so each client appears in only one row.
        points to: many rows here → one client row (join client.client_id)
      - disp_id (bigint) · client-account link identifier
        observed: 5,369 rows, 0% empty, 5,369 distinct, range 1 .. 13690
        points to: many rows here → one card row (join card.disp_id)
      - type (nvarchar) · client disposition on account
        observed: 5,369 rows, 0% empty, 2 distinct, range DISPONENT .. OWNER
        values: 'OWNER' (4,500) = Client is the primary owner of the account; 'DISPONENT' (869) = Client is an authorized user with delegated access to the account
        rule: Two values only. Appears to be one OWNER per account, since 4,500 OWNER rows match 4,500 distinct accounts.
    joins:
      - target_table: client
        condition: "LEFT JOIN client ON disp.client_id = client.client_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON disp.account_id = account.account_id"
        cardinality: many_to_one
      - target_table: trans
        condition: "LEFT JOIN trans ON disp.account_id = trans.account_id"
        cardinality: many_to_one
      - target_table: order
        condition: "LEFT JOIN order ON disp.account_id = order.account_id"
        cardinality: many_to_one
      - target_table: loan
        condition: "LEFT JOIN loan ON disp.account_id = loan.account_id"
        cardinality: many_to_one
      - target_table: card
        condition: "LEFT JOIN card ON disp.disp_id = card.disp_id"
        cardinality: many_to_one
    measures:
      - id: disposition_count
        expr: "COUNT(*)"
        synonyms: [total dispositions, client account links, relationship count, disposition records]
        desc: "Count of client-to-account disposition records. Each row links one client to one account with one access right."
      - id: distinct_accounts
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [account count, unique accounts, number of accounts]
        desc: "Number of unique bank accounts that have at least one client disposition."
      - id: distinct_clients
        expr: "COUNT(DISTINCT client_id)"
        synonyms: [client count, unique clients, number of customers, customer count]
        desc: "Number of unique clients linked to at least one account."
      - id: owner_disposition_count
        expr: "SUM(CASE WHEN type = 'OWNER' THEN 1 ELSE 0 END)"
        synonyms: [owner count, primary owners, owner relationships]
        desc: "Number of disposition records where the client is the primary owner of the account (type = 'OWNER')."
      - id: disponent_disposition_count
        expr: "SUM(CASE WHEN type = 'DISPONENT' THEN 1 ELSE 0 END)"
        synonyms: [disponent count, authorized user count, delegated access count, authorized parties]
        desc: "Number of disposition records where the client is an authorized user with delegated access (type = 'DISPONENT')."
      - id: owner_share
        expr: "CAST(SUM(CASE WHEN type = 'OWNER' THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(*), 0)"
        synonyms: [owner percentage, ownership ratio, owner rate]
        desc: "Proportion of all disposition records that are owner relationships (type = 'OWNER')."
      - id: disponent_share
        expr: "CAST(SUM(CASE WHEN type = 'DISPONENT' THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(*), 0)"
        synonyms: [disponent percentage, authorized user rate, delegated access share]
        desc: "Proportion of all disposition records that are authorized disponent relationships (type = 'DISPONENT')."
      - id: accounts_with_owner
        expr: "COUNT(DISTINCT CASE WHEN type = 'OWNER' THEN account_id END)"
        synonyms: [owned accounts, accounts with primary owner, ownership coverage count]
        desc: "Number of distinct accounts that have at least one client recorded as OWNER."
      - id: accounts_with_disponent
        expr: "COUNT(DISTINCT CASE WHEN type = 'DISPONENT' THEN account_id END)"
        synonyms: [accounts with authorized users, delegated accounts, shared accounts]
        desc: "Number of distinct accounts that have at least one client recorded as DISPONENT."
      - id: authorized_access_account_rate
        expr: "CAST(COUNT(DISTINCT CASE WHEN type = 'DISPONENT' THEN account_id END) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [shared account rate, accounts with delegated access share, multi-party account rate]
        desc: "Share of distinct accounts that have at least one authorized disponent."
      - id: avg_parties_per_account
        expr: "CAST(COUNT(*) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [average clients per account, parties per account, account involvement ratio, customer-to-account coverage]
        desc: "Average number of client dispositions (owners plus authorized parties) per distinct account."
  - table_name: district
    name: "Regional Financial Districts Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - A10 (float) · urban inhabitant share [unit: %]
        observed: 77 rows, 0% empty, 70 distinct, range 33.9 .. 100, unit %
        rule: Percent scale (33.9 to 100), not a fraction.
      - A11 (bigint) · average local wage [unit: local currency]
        observed: 77 rows, 0% empty, 76 distinct, range 8110 .. 12541, unit local currency
      - A12 (float) · unemployment rate, first period [unit: %]
        observed: 77 rows, 1.3% empty, 41 distinct, range 0.2 .. 7.3, unit %
        rule: About 1.3% of rows are empty; percent scale, not a fraction.
      - A13 (float) · unemployment rate, second period [unit: %]
        observed: 77 rows, 0% empty, 73 distinct, range 0.43 .. 9.4, unit %
        rule: Percent scale (0.43 to 9.4), not a fraction.
      - A14 (bigint) · business enterprises per 1000 inhabitants [unit: per 1000 inhabitants]
        observed: 77 rows, 0% empty, 44 distinct, range 81 .. 167, unit per 1000 inhabitants
        rule: Per 1000 inhabitants, not a raw enterprise count.
      - A15 (bigint) · crimes recorded, first period
        observed: 77 rows, 1.3% empty, 75 distinct, range 818 .. 85677
        rule: About 1.3% of rows are empty; check for nulls before aggregating.
      - A16 (bigint) · crimes recorded, second period
        observed: 77 rows, 0% empty, 76 distinct, range 888 .. 99107
      - A2 (nvarchar) · district name
        observed: 77 rows, 0% empty, 77 distinct, range Benesov .. Znojmo
      - A3 (nvarchar) · administrative region name
        observed: 77 rows, 0% empty, 8 distinct, range central Bohemia .. west Bohemia
        values: 'south Moravia' (14) = South Moravia region (Jihomoravský kraj), southeastern Czech Republic; 'central Bohemia' (12) = Central Bohemia region (Středočeský kraj), surrounding Prague; 'east Bohemia' (11) = East Bohemia region (Východočeský kraj), northeastern Czech Republic; 'north Moravia' (11) = North Moravia region, northeastern Czech Republic; 'north Bohemia' (10) = North Bohemia region (Ústí nad Labem area), northern Czech Republic; 'west Bohemia' (10) = West Bohemia region (Plzeň area), western Czech Republic; 'south Bohemia' (8) = South Bohemia region (České Budějovice area), southern Czech Republic; 'Prague' (1) = Prague, the Czech capital city district
      - A4 (nvarchar) · inhabitant count
        observed: 77 rows, 0% empty, 77 distinct, range 102609 .. 95907
        rule: Stored as text; min and max are lexical, so cast to integer before ranges or sorting.
      - A5 (nvarchar) · population-related text count
        observed: 77 rows, 0% empty, 53 distinct, range 0 .. 99
        rule: Stored as text; cast to integer for numeric comparison.
      - A6 (nvarchar) · municipalities in a smaller size band
        observed: 77 rows, 0% empty, 36 distinct, range 0 .. 8
        rule: Stored as text; cast to integer for numeric comparison.
      - A7 (nvarchar) · municipalities with 2,000-9,999 inhabitants
        observed: 77 rows, 0% empty, 17 distinct, range 0 .. 9
        values: '4' (12) = Four municipalities with 2,000 to 9,999 inhabitants; '6' (11) = Six municipalities with 2,000 to 9,999 inhabitants; '7' (10) = Seven municipalities with 2,000 to 9,999 inhabitants; '5' (9) = Five municipalities with 2,000 to 9,999 inhabitants; '10' (5) = Ten municipalities with 2,000 to 9,999 inhabitants; '3' (5) = Three municipalities with 2,000 to 9,999 inhabitants; '8' (5) = Eight municipalities with 2,000 to 9,999 inhabitants; '0' (4) = No municipalities with 2,000 to 9,999 inhabitants; '2' (3) = Two municipalities with 2,000 to 9,999 inhabitants; '1' (3) = One municipality with 2,000 to 9,999 inhabitants; '13' (2) = Thirteen municipalities with 2,000 to 9,999 inhabitants; '12' (2) = Twelve municipalities with 2,000 to 9,999 inhabitants; '18' (2) = Eighteen municipalities with 2,000 to 9,999 inhabitants; '9' (1) = Nine municipalities with 2,000 to 9,999 inhabitants; '20' (1) = Twenty municipalities with 2,000 to 9,999 inhabitants; '14' (1) = Fourteen municipalities with 2,000 to 9,999 inhabitants; '11' (1) = Eleven municipalities with 2,000 to 9,999 inhabitants
        rule: Stored as text; cast to integer for numeric comparison, since text sorting puts '10' before '2'.
      - A8 (bigint) · municipalities above 10,000 inhabitants
        observed: 77 rows, 0% empty, 6 distinct, range 0 .. 5
        values: '1' (34) = One municipality above 10,000 inhabitants; '2' (23) = Two municipalities above 10,000 inhabitants; '3' (12) = Three municipalities above 10,000 inhabitants; '0' (4) = No municipalities above 10,000 inhabitants; '4' (3) = Four municipalities above 10,000 inhabitants; '5' (1) = Five municipalities above 10,000 inhabitants
      - A9 (bigint) · cities in district
        observed: 77 rows, 0% empty, 11 distinct, range 1 .. 11
      - district_id (bigint) · district identifier
        observed: 77 rows, 0% empty, 77 distinct, range 1 .. 77
        rule: Unique per row; use as the join key.
        points to: many rows here → one client row (join client.district_id); many rows here → one account row (join account.district_id)
    joins:
      - target_table: client
        condition: "LEFT JOIN client ON district.district_id = client.district_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON district.district_id = account.district_id"
        cardinality: many_to_one
    measures:
      - id: A16
        expr: "SUM(A16)"
        synonyms: [crime count, recorded offenses, criminal incidents]
        desc: "The number of crimes recorded in the district for the second reporting period, likely 1996."
      - id: A15
        expr: "SUM(A15)"
        synonyms: [crime count, recorded offenses, criminal incidents]
        desc: "The number of crimes recorded in the district for the first reporting period, likely 1995."
      - id: A14
        expr: "SUM(A14)"
        synonyms: [business count, company count, number of businesses]
        desc: "The count of business enterprises operating in the district."
      - id: A13
        expr: "AVG(A13)"
        synonyms: [jobless rate, unemployment percentage, later-period unemployment]
        desc: "The unemployment rate in the district for the second reporting period, likely 1996."
      - id: A12
        expr: "AVG(A12)"
        synonyms: [jobless rate, unemployment percentage, early-period unemployment]
        desc: "The unemployment rate in the district for the first reporting period, likely 1995."
      - id: A11
        expr: "AVG(A11)"
        synonyms: [mean wage, average income, average pay]
        desc: "The average wage earned by workers in the district, typically in local currency."
      - id: A10
        expr: "AVG(A10)"
        synonyms: [urban population ratio, urbanization rate, percent urban]
        desc: "The proportion of the district's inhabitants who live in urban areas."
      - id: A9
        expr: "SUM(A9)"
        synonyms: [city count, total cities, urban locality count]
        desc: "The total count of cities located within the district."
      - id: A8
        expr: "SUM(A8)"
        synonyms: [large municipality count, cities over 10k population, major towns]
        desc: "The number of municipalities in the district with 10,000 or more inhabitants."
      - id: total_crimes_second_period
        expr: "SUM(A16)"
        synonyms: [crimes 1996, second period crime total, total crime count later period]
        desc: "Sum of recorded crimes in the second reporting period (likely 1996) across the selected districts."
      - id: total_crimes_first_period
        expr: "SUM(A15)"
        synonyms: [crimes 1995, first period crime total, baseline crime total]
        desc: "Sum of recorded crimes in the first reporting period (likely 1995) across the selected districts."
      - id: crime_change_count
        expr: "SUM(A16) - SUM(A15)"
        synonyms: [change in crimes, crime increase, absolute crime variation]
        desc: "Difference in total recorded crimes between the second and first reporting periods."
      - id: crime_change_pct
        expr: "(SUM(A16) - SUM(A15)) * 100.0 / NULLIF(SUM(A15), 0)"
        synonyms: [crime growth rate, crime percent change, crime trend percentage]
        desc: "Percentage change in recorded crimes from the first to the second reporting period, computed on aggregated totals."
      - id: avg_unemployment_second_period
        expr: "AVG(A13)"
        synonyms: [unemployment 1996, avg jobless rate later period, mean unemployment rate]
        desc: "Average unemployment rate (%) across districts for the second reporting period (likely 1996)."
      - id: avg_unemployment_first_period
        expr: "AVG(A12)"
        synonyms: [unemployment 1995, avg jobless rate earlier period, baseline unemployment rate]
        desc: "Average unemployment rate (%) across districts for the first reporting period (likely 1995)."
      - id: unemployment_rate_change_pts
        expr: "AVG(A13) - AVG(A12)"
        synonyms: [unemployment change, jobless rate shift, unemployment trend points]
        desc: "Change in average unemployment rate in percentage points between the second and first reporting periods."
      - id: avg_entrepreneurs_per_1000
        expr: "AVG(A14)"
        synonyms: [enterprise density, business density, businesses per 1000 people]
        desc: "Average count of business enterprises per 1,000 inhabitants across districts."
      - id: avg_wage
        expr: "AVG(A11)"
        synonyms: [mean wage, average salary, avg earnings]
        desc: "Average of district average wages in local currency."
      - id: avg_urban_population_share
        expr: "AVG(A10)"
        synonyms: [urbanization rate, urban share, average urban percentage]
        desc: "Average percentage of inhabitants living in urban areas across districts."
      - id: total_cities
        expr: "SUM(A9)"
        synonyms: [city count, number of cities, total cities in districts]
        desc: "Sum of the number of cities located within the selected districts."
      - id: avg_cities_per_district
        expr: "AVG(A9)"
        synonyms: [mean cities per district, avg city count]
        desc: "Average number of cities located within each district."
      - id: total_municipalities_over_10k
        expr: "SUM(A8)"
        synonyms: [large municipality count, municipalities above 10k, major municipalities total]
        desc: "Sum of municipalities with 10,000 or more inhabitants across the selected districts."
      - id: district_count
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [number of districts, district total, distinct districts]
        desc: "Count of distinct districts in the selection."
  - table_name: loan
    name: "Loan Portfolio Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account_id (bigint) · linked bank account identifier
        observed: 682 rows, 0% empty, 682 distinct
        rule: Each account appears once in this table, so one loan per account.
        points to: many rows here → one disp row (join disp.account_id); many rows here → one account row (join account.account_id)
      - amount (bigint) · approved and disbursed principal amount
        observed: 682 rows, 0% empty, 645 distinct
      - date (nvarchar) · loan grant date as text
        observed: 682 rows, 0% empty, 559 distinct, range 1993-07-05 .. 1998-12-08, format YYYY-MM-DD
        rule: Stored as text in YYYY-MM-DD; cast to a date type before date arithmetic.
      - duration (bigint) · loan term in months [unit: months]
        observed: 682 rows, 0% empty, 5 distinct, range 12 .. 60, unit months
        values: '60' (145) = Loan term of 60 months (five years); '48' (138) = Loan term of 48 months (four years); '24' (138) = Loan term of 24 months (two years); '12' (131) = Loan term of 12 months (one year); '36' (130) = Loan term of 36 months (three years)
        rule: Only 12, 24, 36, 48 or 60 occur, so values are discrete terms.
      - loan_id (bigint) · unique loan record identifier
        observed: 682 rows, 0% empty, 682 distinct, range 4959 .. 7308
      - payments (float) · scheduled payment amount per period
        observed: 682 rows, 0% empty, 577 distinct
        rule: Appears to relate to amount divided by duration; interest is not visible, so verify before deriving.
      - status (nvarchar) · current repayment status code
        observed: 682 rows, 0% empty, 4 distinct, range A .. D
        values: 'C' (403) = Running contract, payments up to date; 'A' (203) = Finished contract, fully repaid without problems; 'D' (45) = Running contract, client in debt (confirmed by a person); 'B' (31) = Finished contract, loan not repaid
        rule: A and B are finished, C and D are running. B (finished, not repaid) and D (running, in debt) flag problem loans.
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON loan.account_id = disp.account_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON loan.account_id = account.account_id"
        cardinality: many_to_one
    measures:
      - id: payments
        expr: "SUM(payments)"
        synonyms: [payment amount, installment amount, repayment amount]
        desc: "The amount of each scheduled loan payment made by the borrower."
      - id: duration
        expr: "AVG(duration)"
        synonyms: [loan term, term length, loan period]
        desc: "The length of the loan term, typically measured in months."
      - id: amount
        expr: "SUM(amount)"
        synonyms: [principal, loan value, disbursed amount]
        desc: "The total principal amount of money approved and disbursed in the loan."
      - id: loan_count
        expr: "COUNT(loan_id)"
        synonyms: [number of loans, total loans, loan volume]
        desc: "Number of loan records in the portfolio."
      - id: total_loan_amount
        expr: "SUM(amount)"
        synonyms: [total principal, disbursed amount, total loan volume, total credit extended]
        desc: "Sum of the principal amounts approved and disbursed across all loans."
      - id: average_loan_amount
        expr: "AVG(CAST(amount AS REAL))"
        synonyms: [average principal, mean loan size, average loan size]
        desc: "Average principal amount per loan."
      - id: total_scheduled_payments
        expr: "SUM(payments)"
        synonyms: [total payments, payment total, total installments]
        desc: "Sum of the scheduled loan payment amounts across all loans."
      - id: average_payment_amount
        expr: "AVG(payments)"
        synonyms: [average installment, mean payment, average monthly payment]
        desc: "Average scheduled payment amount per loan."
      - id: average_loan_term_months
        expr: "AVG(CAST(duration AS REAL))"
        synonyms: [average term, mean duration, average loan length]
        desc: "Average loan term in months."
      - id: running_loan_count
        expr: "COUNT(CASE WHEN status IN ('C', 'D') THEN loan_id END)"
        synonyms: [active loans, open loans, outstanding loan count]
        desc: "Number of loans with a running contract, either payments up to date (C) or client in debt (D)."
      - id: running_loan_amount
        expr: "SUM(CASE WHEN status IN ('C', 'D') THEN amount END)"
        synonyms: [outstanding exposure, active credit exposure, open loan balance]
        desc: "Sum of principal amounts for running loans, either up to date (C) or client in debt (D)."
      - id: finished_loan_count
        expr: "COUNT(CASE WHEN status IN ('A', 'B') THEN loan_id END)"
        synonyms: [closed loans, completed loans, settled loans]
        desc: "Number of loans with a finished contract, either fully repaid (A) or not repaid (B)."
      - id: default_loan_count
        expr: "COUNT(CASE WHEN status IN ('B', 'D') THEN loan_id END)"
        synonyms: [problem loans, delinquent loans, bad loans, non-performing loans]
        desc: "Number of loans in default risk: running with client in debt (D) or finished but not repaid (B)."
      - id: default_exposure_amount
        expr: "SUM(CASE WHEN status IN ('B', 'D') THEN amount END)"
        synonyms: [credit loss exposure, bad debt amount, non-performing amount]
        desc: "Sum of principal amounts for loans in default risk (status B or D)."
      - id: default_rate
        expr: "COUNT(CASE WHEN status IN ('B', 'D') THEN loan_id END) * 1.0 / NULLIF(COUNT(loan_id), 0)"
        synonyms: [default ratio, delinquency rate, bad loan rate, non-performing rate]
        desc: "Share of all loans that are in default risk (status B or D)."
      - id: full_repayment_rate
        expr: "COUNT(CASE WHEN status = 'A' THEN loan_id END) * 1.0 / NULLIF(COUNT(CASE WHEN status IN ('A', 'B') THEN loan_id END), 0)"
        synonyms: [repayment success rate, clean closure rate, finished loan repayment rate]
        desc: "Share of finished loans that were fully repaid without problems (status A) out of all finished loans (A or B)."
  - table_name: order
    name: "Customer Order Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account_id (bigint) · internal customer account identifier
        observed: 6,471 rows, 0% empty, 3,758 distinct, range 1 .. 11362
        rule: Repeats across rows; one account can appear in several records.
        points to: many rows here → one disp row (join disp.account_id); many rows here → one account row (join account.account_id)
      - account_to (bigint) · recipient account number
        observed: 6,471 rows, 0% empty, 6,446 distinct
      - amount (float) · transaction amount in base currency
        observed: 6,471 rows, 0% empty, 4,412 distinct
      - bank_to (nvarchar) · recipient bank code
        observed: 6,471 rows, 0% empty, 13 distinct, range AB .. YZ
        values: 'QR' (531); 'YZ' (521); 'AB' (519); 'WX' (515); 'ST' (511); 'KL' (500); 'UV' (499); 'IJ' (496); 'GH' (487); 'OP' (485); 'EF' (483); 'MN' (466); 'CD' (458)
      - k_symbol (nvarchar) · transaction purpose code
        observed: 6,471 rows, 21.3% empty, 4 distinct, range LEASING .. UVER
        values: 'SIPO' (3,502) = Household expense payment (Czech 'domácnost'); 'UVER' (717) = Loan payment (Czech 'úvěr'); 'POJISTNE' (532) = Insurance payment (Czech 'pojistné'); 'LEASING' (341) = Leasing payment
        rule: Blank in 21.3% of rows; blank means no purpose code recorded, not one of the four listed codes.
      - order_id (bigint) · standing payment order identifier
        observed: 6,471 rows, 0% empty, 6,471 distinct, range 29401 .. 46338
        rule: Unique per row, so it can serve as a row key.
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON order.account_id = disp.account_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON order.account_id = account.account_id"
        cardinality: many_to_one
    measures:
      - id: amount
        expr: "SUM(amount)"
        synonyms: [transaction amount, transaction value, payment amount]
        desc: "The monetary value of the transaction or order in the bank's base currency."
      - id: total_order_amount
        expr: "SUM(amount)"
        synonyms: [total order value, total amount, order value sum, total payments]
        desc: "Sum of the monetary amount across all order records in the bank's base currency."
      - id: average_order_amount
        expr: "AVG(amount)"
        synonyms: [average order value, AOV, mean order amount, average payment amount]
        desc: "Average monetary amount per order record in the bank's base currency."
      - id: min_order_amount
        expr: "MIN(amount)"
        synonyms: [smallest order, minimum order value, lowest order amount]
        desc: "Smallest monetary amount among order records."
      - id: max_order_amount
        expr: "MAX(amount)"
        synonyms: [largest order, maximum order value, highest order amount]
        desc: "Largest monetary amount among order records."
      - id: order_count
        expr: "COUNT(order_id)"
        synonyms: [number of orders, order volume, total orders, order records]
        desc: "Number of order records (standing payment orders)."
      - id: distinct_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [active accounts, unique accounts, customer accounts with orders, ordering accounts]
        desc: "Number of unique customer account IDs that placed orders."
      - id: orders_per_account
        expr: "COUNT(order_id) * 1.0 / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [order frequency, average orders per customer, orders per customer]
        desc: "Average number of order records per customer account that placed orders."
      - id: distinct_recipient_account_count
        expr: "COUNT(DISTINCT account_to)"
        synonyms: [unique recipients, counterparty count, beneficiary accounts, distinct payees]
        desc: "Number of unique recipient or counterparty accounts receiving order funds."
      - id: orders_with_purpose_code_count
        expr: "COUNT(k_symbol)"
        synonyms: [coded orders, orders with symbol, classified orders]
        desc: "Number of order records that have a non-empty k_symbol purpose code."
      - id: purpose_code_coverage_pct
        expr: "COUNT(k_symbol) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [k_symbol completeness, purpose code fill rate, classification coverage]
        desc: "Share of order records that carry a k_symbol purpose code. Computed as a ratio from 0 to 1."
      - id: household_payment_amount
        expr: "SUM(CASE WHEN k_symbol = 'SIPO' THEN amount END)"
        synonyms: [household expenses, household spend, SIPO amount]
        desc: "Sum of order amounts where k_symbol is SIPO (household expense payment)."
      - id: loan_payment_amount
        expr: "SUM(CASE WHEN k_symbol = 'UVER' THEN amount END)"
        synonyms: [loan repayments, credit payments, UVER amount]
        desc: "Sum of order amounts where k_symbol is UVER (loan payment)."
      - id: insurance_payment_amount
        expr: "SUM(CASE WHEN k_symbol = 'POJISTNE' THEN amount END)"
        synonyms: [insurance premiums, insurance spend, POJISTNE amount]
        desc: "Sum of order amounts where k_symbol is POJISTNE (insurance payment)."
      - id: leasing_payment_amount
        expr: "SUM(CASE WHEN k_symbol = 'LEASING' THEN amount END)"
        synonyms: [lease payments, leasing spend, LEASING amount]
        desc: "Sum of order amounts where k_symbol is LEASING (leasing payment)."
  - table_name: trans
    name: "Account Transaction Activity Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account (bigint) · counterparty account number
        observed: 1,056,320 rows, 72% empty, 7,665 distinct
        rule: 72% of rows are empty; handle blanks explicitly when filtering or counting counterparties.
      - account_id (bigint) · internal account identifier
        observed: 1,056,320 rows, 0% empty, 4,500 distinct, range 1 .. 11382
        points to: many rows here → one disp row (join disp.account_id); many rows here → one account row (join account.account_id)
      - amount (bigint) · transaction monetary value
        observed: 1,056,320 rows, 0% empty, 35,890 distinct
        rule: Direction is given by the type column; sign convention is not shown in the evidence.
      - balance (bigint) · balance after transaction
        observed: 1,056,320 rows, 0% empty, 111,042 distinct
        rule: Post-processing value; prior balance appears to equal this minus the signed amount.
      - bank (nvarchar) · counterparty bank code
        observed: 1,056,320 rows, 74.1% empty, 13 distinct, range AB .. YZ
        values: 'QR' (22,285); 'AB' (21,720); 'ST' (21,711); 'YZ' (21,582); 'GH' (21,499); 'EF' (21,293); 'KL' (21,234); 'UV' (21,167); 'OP' (21,094); 'IJ' (20,525); 'WX' (20,178); 'MN' (19,623); 'CD' (19,597)
        rule: 74.1% of rows are empty; blanks mean no bank code recorded in the data.
      - date (nvarchar) · transaction processing date
        observed: 1,056,320 rows, 0% empty, 2,191 distinct, range 1993-01-01 .. 1998-12-31, format YYYY-MM-DD
        rule: Stored as text in YYYY-MM-DD format; sort and filter as strings or cast before date arithmetic.
      - k_symbol (nvarchar) · transaction purpose classification code
        observed: 1,056,320 rows, 45.6% empty, 8 distinct, range   .. UVER
        values: 'UROK' (183,114) = Interest credited to the account; 'SLUZBY' (155,832) = Payment for statement or bank service fees; 'SIPO' (118,065) = Household expense payment; ' ' (53,433) = No classification recorded; 'DUCHOD' (30,338) = Pension payment received; 'POJISTNE' (18,500) = Insurance payment; 'UVER' (13,580) = Loan repayment; 'SANKC. UROK' (1,577) = Penalty interest charged
        rule: A single space ' ' (53,433 rows) means no classification recorded; 45.6% of rows are empty overall.
      - operation (nvarchar) · transaction method or channel
        observed: 1,056,320 rows, 17.3% empty, 5 distinct, range PREVOD NA UCET .. VYBER KARTOU
        values: 'VYBER' (434,918) = Cash withdrawal at teller or ATM; 'PREVOD NA UCET' (208,283) = Transfer out to another account; 'VKLAD' (156,743) = Cash deposit into account; 'PREVOD Z UCTU' (65,226) = Transfer in from another account; 'VYBER KARTOU' (8,036) = Credit card cash withdrawal
        rule: 17.3% of rows are empty, so blanks mean no channel recorded.
      - trans_id (bigint) · unique transaction record identifier
        observed: 1,056,320 rows, 0% empty, 1,056,320 distinct, range 1 .. 3682987
        rule: Unique per row, so it can serve as the row key.
      - type (nvarchar) · transaction direction
        observed: 1,056,320 rows, 0% empty, 3 distinct, range PRIJEM .. VYDAJ
        values: 'VYDAJ' (634,571) = Debit: funds withdrawn or spent from account; 'PRIJEM' (405,083) = Credit: funds received into account; 'VYBER' (16,666) = Withdrawal: cash taken out of account
        rule: 'VYBER' here means withdrawal; the same token in operation means cash withdrawal, so they are different fields.
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON trans.account_id = disp.account_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON trans.account_id = account.account_id"
        cardinality: many_to_one
    measures:
      - id: balance
        expr: "AVG(balance)"
        synonyms: [account balance, post-transaction balance, running balance]
        desc: "The account balance remaining after the transaction is processed."
      - id: amount
        expr: "SUM(amount)"
        synonyms: [transaction amount, payment value, transaction value]
        desc: "The monetary value of the transaction."
      - id: transaction_count
        expr: "COUNT(trans_id)"
        synonyms: [number of transactions, transaction volume, trans count]
        desc: "Number of transaction records."
      - id: total_amount
        expr: "SUM(amount)"
        synonyms: [total volume, gross transaction value, total transaction value]
        desc: "Sum of the monetary value of all transactions, regardless of direction."
      - id: average_transaction_amount
        expr: "AVG(amount)"
        synonyms: [average transaction value, avg amount, mean transaction size]
        desc: "Average monetary value per transaction."
      - id: max_transaction_amount
        expr: "MAX(amount)"
        synonyms: [maximum transaction, peak transaction amount]
        desc: "Highest single transaction amount."
      - id: total_inflow
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN amount ELSE 0 END)"
        synonyms: [total credits, money in, total receipts]
        desc: "Sum of amounts credited to accounts (type PRIJEM, credit: funds received into account)."
      - id: total_outflow
        expr: "SUM(CASE WHEN type IN ('VYDAJ', 'VYBER') THEN amount ELSE 0 END)"
        synonyms: [total debits, money out, total withdrawals and spending]
        desc: "Sum of amounts withdrawn or spent from accounts (type VYDAJ debit or VYBER withdrawal)."
      - id: net_cash_flow
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN amount WHEN type IN ('VYDAJ', 'VYBER') THEN -amount ELSE 0 END)"
        synonyms: [net flow, inflow minus outflow, net balance movement]
        desc: "Total inflow minus total outflow; positive values mean more funds came in than went out."
      - id: average_balance
        expr: "AVG(balance)"
        synonyms: [average balance after transaction, mean account balance]
        desc: "Average balance remaining after transactions are processed."
      - id: distinct_accounts
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [unique accounts, number of accounts, account count]
        desc: "Count of distinct internal account IDs with transactions."
      - id: distinct_counterparty_accounts
        expr: "COUNT(DISTINCT account)"
        synonyms: [unique counterparties, distinct counterparty account numbers]
        desc: "Count of distinct counterparty bank account numbers (nulls excluded)."
      - id: transactions_per_account
        expr: "CAST(COUNT(trans_id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [transaction frequency, activity per account, average transactions per customer]
        desc: "Average number of transactions per active internal account."
      - id: cash_withdrawal_count
        expr: "SUM(CASE WHEN operation = 'VYBER' THEN 1 ELSE 0 END)"
        synonyms: [ATM withdrawals, teller cash withdrawals]
        desc: "Number of transactions executed as cash withdrawal at teller or ATM (operation VYBER)."
      - id: card_withdrawal_amount
        expr: "SUM(CASE WHEN operation = 'VYBER KARTOU' THEN amount ELSE 0 END)"
        synonyms: [credit card cash advances, card cash withdrawals]
        desc: "Sum of amounts withdrawn in cash via credit card (operation VYBER KARTOU)."
      - id: interest_credited_amount
        expr: "SUM(CASE WHEN k_symbol = 'UROK' THEN amount ELSE 0 END)"
        synonyms: [interest income, interest paid to account]
        desc: "Sum of amounts where the transaction purpose is interest credited to the account (k_symbol UROK)."
      - id: penalty_interest_amount
        expr: "SUM(CASE WHEN k_symbol = 'SANKC. UROK' THEN amount ELSE 0 END)"
        synonyms: [penalty charges, late interest charges]
        desc: "Sum of amounts where penalty interest was charged (k_symbol 'SANKC. UROK')."
      - id: loan_repayment_amount
        expr: "SUM(CASE WHEN k_symbol = 'UVER' THEN amount ELSE 0 END)"
        synonyms: [loan payments, credit repayments]
        desc: "Sum of amounts classified as loan repayments (k_symbol UVER)."
      - id: pension_received_amount
        expr: "SUM(CASE WHEN k_symbol = 'DUCHOD' THEN amount ELSE 0 END)"
        synonyms: [pension income, pension payments]
        desc: "Sum of amounts classified as pension payments received (k_symbol DUCHOD)."
