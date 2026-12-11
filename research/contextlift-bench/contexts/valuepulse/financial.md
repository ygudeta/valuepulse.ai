semantic_models:
  - table_name: account
    name: "Financial Account Register"
    type: Physical Table
    measures:
      - id: total_accounts
        expr: "COUNT(*)"
        synonyms: [account count, number of accounts, total account records, portfolio size]
        desc: "Count of all account records in the register."
      - id: distinct_accounts
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [unique accounts, unique account count, distinct account ids]
        desc: "Count of unique account identifiers, guarding against duplic..."
      - id: active_districts
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [districts with accounts, district count, geographic coverage]
        desc: "Count of distinct geographic districts that hold at least on..."
      - id: avg_accounts_per_district
        expr: "COUNT(DISTINCT account_id) * 1.0 / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [accounts per district, district density, average district portfolio]
        desc: "Average number of distinct accounts held per district."
      - id: accounts_with_statement_frequency
        expr: "COUNT(frequency)"
        synonyms: [accounts with frequency set, accounts with statement schedule]
        desc: "Count of accounts where a statement issuance frequency is re..."
      - id: monthly_statement_account_share
        expr: "SUM(CASE WHEN LOWER(frequency) LIKE '%month%' THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [monthly statement mix, percent monthly statements, monthly frequency rate]
        desc: "Proportion of accounts whose statement frequency indicates m..."
      - id: weekly_statement_account_share
        expr: "SUM(CASE WHEN LOWER(frequency) LIKE '%week%' THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [weekly statement mix, percent weekly statements, weekly frequency rate]
        desc: "Proportion of accounts whose statement frequency indicates w..."
      - id: accounts_missing_open_date
        expr: "SUM(CASE WHEN date IS NULL OR LTRIM(RTRIM(date)) = '' THEN 1 ELSE 0 END)"
        synonyms: [missing account dates, undated accounts, date data gaps]
        desc: "Count of account records with no recorded open or creation d..."
    dimensions:
      - id: frequency
        type: physical
        column: "frequency"
        column_in_sql: "frequency"
        synonyms: [statement frequency, issuance frequency, statement cycle]
        role: SliceKey
      - id: account_open_date
        type: derived
        logic: "STR_TO_DATE(date, 'yymmdd')"
        synonyms: [open date, account creation date, acquisition date, opening date]
        role: TimeIndex
      - id: account_open_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(date, 'yymmdd')))"
        synonyms: [opening year, acquisition year, vintage year, cohort year]
        role: MeasureCandidate
      - id: account_open_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(STR_TO_DATE(date, 'yymmdd'))), '-Q', EXTRACT(QUARTER FROM STR_TO_DATE(date, 'yymmdd')))"
        synonyms: [acquisition quarter, opening quarter, cohort quarter]
        role: SliceKey
      - id: account_open_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(date, 'yymmdd'))"
        synonyms: [acquisition month, opening month, monthly cohort, account growth month]
        role: SliceKey
      - id: statement_frequency
        type: derived
        logic: "frequency"
        synonyms: [statement cycle, statement schedule, issuance frequency, statement period]
        role: SliceKey
      - id: statement_frequency_group
        type: derived
        logic: "CASE WHEN LOWER(frequency) LIKE '%month%' THEN 'Monthly' WHEN LOWER(frequency) LIKE '%week%' THEN 'Weekly' WHEN LOWER(frequency) LIKE '%transaction%' THEN 'Per Transaction' ELSE 'Other' END"
        synonyms: [frequency category, statement cycle group, statement type]
        role: SliceKey
      - id: district_id
        type: physical
        column: "district_id"
        column_in_sql: "district_id"
        synonyms: [district, district code, geographic district, branch district]
        role: MeasureCandidate
      - id: account_id
        type: physical
        column: "account_id"
        column_in_sql: "account_id"
        synonyms: [account number, account key, account reference]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - account_id (bigint)
      - date (nvarchar)
      - district_id (bigint)
      - frequency (nvarchar)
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
  - table_name: card
    name: "Payment Card Portfolio Records"
    type: Physical Table
    measures:
      - id: total_cards
        expr: "COUNT(card_id)"
        synonyms: [card count, number of cards, total card records, card volume]
        desc: "Count of card records in the card table, including any dupli..."
      - id: distinct_cards
        expr: "COUNT(DISTINCT card_id)"
        synonyms: [unique cards, active card base, card portfolio size, unique card count]
        desc: "Count of unique payment cards issued to customers."
      - id: distinct_dispositions
        expr: "COUNT(DISTINCT disp_id)"
        synonyms: [unique dispositions, authorized client accounts, disposition count]
        desc: "Count of unique dispositions linked to cards, representing c..."
      - id: cards_with_type
        expr: "COUNT(DISTINCT CASE WHEN NOT type IS NULL AND LTRIM(RTRIM(type)) <> '' THEN card_id END)"
        synonyms: [typed cards, classified cards, cards with product tier]
        desc: "Count of distinct cards that have a populated product type v..."
      - id: gold_cards
        expr: "COUNT(DISTINCT CASE WHEN LOWER(LTRIM(RTRIM(type))) = 'gold' THEN card_id END)"
        synonyms: [premium cards, gold tier cards, top tier cards]
        desc: "Count of distinct cards with the gold product tier."
      - id: classic_cards
        expr: "COUNT(DISTINCT CASE WHEN LOWER(LTRIM(RTRIM(type))) = 'classic' THEN card_id END)"
        synonyms: [standard cards, classic tier cards, mid tier cards]
        desc: "Count of distinct cards with the classic product tier."
      - id: junior_cards
        expr: "COUNT(DISTINCT CASE WHEN LOWER(LTRIM(RTRIM(type))) = 'junior' THEN card_id END)"
        synonyms: [entry cards, junior tier cards, youth cards]
        desc: "Count of distinct cards with the junior product tier."
      - id: gold_card_share_pct
        expr: "100.0 * COUNT(DISTINCT CASE WHEN LOWER(LTRIM(RTRIM(type))) = 'gold' THEN card_id END) / NULLIF(COUNT(DISTINCT card_id), 0)"
        synonyms: [gold mix, premium card percentage, gold portfolio share]
        desc: "Percentage of distinct cards that are gold tier."
      - id: cards_issued_last_12_months
        expr: "COUNT(DISTINCT CASE WHEN DATETIME(issued) >= DATE(CURRENT_TIMESTAMP, '-12 MONTH') THEN card_id END)"
        synonyms: [recent issuance, trailing 12 month issuance, new cards last year, annual card issuance]
        desc: "Count of distinct cards issued within the trailing 12 months..."
      - id: earliest_issue_date
        expr: "MIN(DATETIME(issued))"
        synonyms: [first issue date, portfolio start date, oldest card issue date]
        desc: "Earliest card issuance date-time in the selected scope."
      - id: latest_issue_date
        expr: "MAX(DATETIME(issued))"
        synonyms: [last issue date, most recent card issue, newest card date]
        desc: "Most recent card issuance date-time in the selected scope."
      - id: cards_per_disposition
        expr: "1.0 * COUNT(card_id) / NULLIF(COUNT(DISTINCT disp_id), 0)"
        synonyms: [cards per authorization, card to disposition ratio, card density]
        desc: "Average number of card records per disposition; values above..."
    dimensions:
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [card tier, card category, card product type]
        role: SliceKey
      - id: card_type
        type: derived
        logic: "LTRIM(RTRIM(type))"
        synonyms: [product tier, card category, card product, card tier, card product type]
        role: SliceKey
      - id: card_tier_group
        type: derived
        logic: "CASE WHEN LOWER(LTRIM(RTRIM(type))) = 'gold' THEN 'Premium' WHEN LOWER(LTRIM(RTRIM(type))) = 'classic' THEN 'Standard' WHEN LOWER(LTRIM(RTRIM(type))) = 'junior' THEN 'Entry' ELSE 'Unclassified' END"
        synonyms: [tier band, product segment, card segment]
        role: SliceKey
      - id: issue_date
        type: derived
        logic: "DATE(DATETIME(issued))"
        synonyms: [issuance date, card issue day, date issued]
        role: TimeIndex
      - id: issue_year
        type: derived
        logic: "YEAR(DATE(DATETIME(issued)))"
        synonyms: [issuance year, year issued, vintage year]
        role: MeasureCandidate
      - id: issue_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(DATETIME(issued))), '-Q', EXTRACT(quarter FROM DATETIME(issued)))"
        synonyms: [issuance quarter, quarter issued, issue period quarter]
        role: SliceKey
      - id: issue_month
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(DATETIME(issued))), MONTH(DATE(DATETIME(issued))), 1)"
        synonyms: [issuance month, month issued, monthly issuance period]
        role: TimeIndex
      - id: issue_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', DATETIME(issued))"
        synonyms: [year month, issuance period, YYYY-MM issued]
        role: SliceKey
      - id: card_tenure_band
        type: derived
        logic: "CASE WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATETIME(issued))) / 365.0 AS INTEGER) <= 1 THEN '0-1 Years' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATETIME(issued))) / 365.0 AS INTEGER) <= 3 THEN '2-3 Years' WHEN CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATETIME(issued))) / 365.0 AS INTEGER) <= 5 THEN '4-5 Years' ELSE '6+ Years' END"
        synonyms: [card age band, card vintage bucket, time since issue]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - card_id (bigint)
      - disp_id (bigint)
      - issued (nvarchar)
      - type (nvarchar)
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON card.disp_id = disp.disp_id"
        cardinality: many_to_one
  - table_name: client
    name: "Financial Client Directory"
    type: Physical Table
    measures:
      - id: client_count
        expr: "COUNT(DISTINCT client_id)"
        synonyms: [total clients, customer count, number of clients, active client base]
        desc: "Number of distinct clients in the table."
      - id: district_count
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [districts served, geographic coverage, number of districts]
        desc: "Number of distinct districts that have at least one client."
      - id: clients_per_district
        expr: "CAST(COUNT(DISTINCT client_id) AS REAL) / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [average clients per district, district client density, client density]
        desc: "Average number of distinct clients per district."
      - id: female_client_count
        expr: "COUNT(DISTINCT CASE WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'F' THEN client_id END)"
        synonyms: [women clients, female customers]
        desc: "Number of distinct clients whose gender value begins with F."
      - id: male_client_count
        expr: "COUNT(DISTINCT CASE WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'M' THEN client_id END)"
        synonyms: [men clients, male customers]
        desc: "Number of distinct clients whose gender value begins with M."
      - id: female_client_pct
        expr: "100.0 * COUNT(DISTINCT CASE WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'F' THEN client_id END) / NULLIF(COUNT(DISTINCT client_id), 0)"
        synonyms: [female share, percent female clients, gender ratio female]
        desc: "Share of distinct clients identified as female, as a percent..."
      - id: clients_with_valid_birth_date
        expr: "COUNT(DISTINCT CASE WHEN NOT DATE(birth_date) IS NULL THEN client_id END)"
        synonyms: [valid DOB count, clients with parseable birth date]
        desc: "Number of distinct clients whose birth_date can be parsed as..."
      - id: missing_birth_date_count
        expr: "COUNT(DISTINCT CASE WHEN DATE(birth_date) IS NULL THEN client_id END)"
        synonyms: [unknown birth date count, data quality gap birth date]
        desc: "Number of distinct clients whose birth_date is null, blank, ..."
      - id: average_client_age
        expr: "AVG(CAST(CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END AS REAL))"
        synonyms: [mean age, average customer age, avg age]
        desc: "Average age in whole years of clients with a valid birth dat..."
    dimensions:
      - id: gender
        type: physical
        column: "gender"
        column_in_sql: "gender"
        synonyms: [sex, gender identity, gender category]
        role: SliceKey
      - id: district_id
        type: physical
        column: "district_id"
        column_in_sql: "district_id"
        synonyms: [district, region id, geographic district]
        role: MeasureCandidate
      - id: gender_group
        type: derived
        logic: "CASE WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'F' THEN 'Female' WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'M' THEN 'Male' ELSE 'Unknown' END"
        synonyms: [gender category, sex, gender segment]
        role: SliceKey
      - id: birth_date_parsed
        type: derived
        logic: "DATE(birth_date)"
        synonyms: [date of birth, DOB]
        role: TimeIndex
      - id: birth_year
        type: derived
        logic: "YEAR(DATE(DATE(birth_date)))"
        synonyms: [year of birth, birth yr]
        role: MeasureCandidate
      - id: birth_decade
        type: derived
        logic: "CAST((YEAR(DATE(DATE(birth_date))) / 10) * 10 AS TEXT(4)) + 's'"
        synonyms: [birth decade group, generation decade]
        role: SliceKey
      - id: client_age
        type: derived
        logic: "CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END"
        synonyms: [age, current age, years old]
        role: MeasureCandidate
      - id: age_band
        type: derived
        logic: "CASE WHEN DATE(birth_date) IS NULL THEN 'Unknown' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 25 THEN 'Under 25' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 35 THEN '25-34' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 45 THEN '35-44' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 55 THEN '45-54' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 65 THEN '55-64' ELSE '65+' END"
        synonyms: [age group, age bracket, age segment]
        role: SliceKey
      - id: birth_date_quality_flag
        type: derived
        logic: "CASE WHEN DATE(birth_date) IS NULL THEN 'Missing or Invalid' ELSE 'Valid' END"
        synonyms: [DOB quality, birth date validity]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - birth_date (nvarchar)
      - client_id (bigint)
      - district_id (bigint)
      - gender (nvarchar)
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON client.client_id = disp.client_id"
        cardinality: many_to_one
      - target_table: district
        condition: "LEFT JOIN district ON client.district_id = district.district_id"
        cardinality: many_to_one
  - table_name: disp
    name: "Customer Account Ownership Records"
    type: Physical Table
    measures:
      - id: disposition_count
        expr: "COUNT(disp_id)"
        synonyms: [total dispositions, relationship count, client account links]
        desc: "Total number of client-to-account disposition records."
      - id: distinct_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [accounts with clients, active account count, unique accounts]
        desc: "Number of unique bank accounts that have at least one linked..."
      - id: distinct_client_count
        expr: "COUNT(DISTINCT client_id)"
        synonyms: [unique customers, customer count, distinct clients]
        desc: "Number of unique bank clients linked to at least one account..."
      - id: owner_disposition_count
        expr: "SUM(CASE WHEN type = 'OWNER' THEN 1 ELSE 0 END)"
        synonyms: [primary owner count, owners, account owners]
        desc: "Number of disposition records where the client is the accoun..."
      - id: disponent_disposition_count
        expr: "SUM(CASE WHEN type = 'DISPONENT' THEN 1 ELSE 0 END)"
        synonyms: [authorized user count, secondary holders, authorized disponents]
        desc: "Number of disposition records where the client is an authori..."
      - id: owner_share_pct
        expr: "SUM(CASE WHEN type = 'OWNER' THEN 1.0 ELSE 0 END) / NULLIF(COUNT(disp_id), 0)"
        synonyms: [owner mix, owner ratio, primary holder percentage]
        desc: "Share of disposition records that are owner relationships, a..."
      - id: disponent_share_pct
        expr: "SUM(CASE WHEN type = 'DISPONENT' THEN 1.0 ELSE 0 END) / NULLIF(COUNT(disp_id), 0)"
        synonyms: [authorized user mix, disponent ratio, secondary holder percentage]
        desc: "Share of disposition records that are authorized disponent r..."
      - id: avg_clients_per_account
        expr: "CAST(COUNT(DISTINCT client_id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [customers per account, account holder density, holders per account]
        desc: "Average number of distinct clients linked to each account."
      - id: avg_accounts_per_client
        expr: "CAST(COUNT(DISTINCT account_id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT client_id), 0)"
        synonyms: [accounts per customer, product holding ratio, relationship depth]
        desc: "Average number of distinct accounts linked to each client."
      - id: multi_holder_account_count
        expr: "(SELECT COUNT(*) FROM (SELECT account_id FROM disp GROUP BY account_id HAVING COUNT(DISTINCT client_id) > 1) AS multi_holder)"
        synonyms: [joint accounts, shared accounts, multiple holder accounts]
        desc: "Number of accounts linked to more than one distinct client."
      - id: multi_holder_account_pct
        expr: "CAST((SELECT COUNT(*) FROM (SELECT account_id FROM disp GROUP BY account_id HAVING COUNT(DISTINCT client_id) > 1) AS multi_holder) AS REAL(18, 4)) / NULLIF((SELECT COUNT(DISTINCT account_id) FROM disp), 0)"
        synonyms: [joint account rate, shared account percentage, multi-holder rate]
        desc: "Share of accounts linked to more than one distinct client."
      - id: single_client_account_count
        expr: "(SELECT COUNT(*) FROM (SELECT account_id FROM disp GROUP BY account_id HAVING COUNT(DISTINCT client_id) = 1) AS single_holder)"
        synonyms: [individual accounts, sole holder accounts, single holder count]
        desc: "Number of accounts linked to exactly one distinct client."
      - id: accounts_with_disponent_count
        expr: "COUNT(DISTINCT CASE WHEN type = 'DISPONENT' THEN account_id END)"
        synonyms: [accounts with authorized users, accounts with secondary users, delegated accounts]
        desc: "Number of accounts that have at least one authorized dispone..."
    dimensions:
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [relationship type, account role, access type]
        role: SliceKey
      - id: relationship_type
        type: derived
        logic: "type"
        synonyms: [client role, account role, disposition type, holder type]
        role: SliceKey
      - id: relationship_type_group
        type: derived
        logic: "CASE WHEN type = 'OWNER' THEN 'Primary Owner' WHEN type = 'DISPONENT' THEN 'Authorized User' ELSE 'Other' END"
        synonyms: [role category, holder category, ownership group]
        role: SliceKey
      - id: is_primary_owner
        type: derived
        logic: "CASE WHEN type = 'OWNER' THEN 'Yes' ELSE 'No' END"
        synonyms: [owner flag, primary holder indicator, is owner]
        role: SliceKey
      - id: is_authorized_user
        type: derived
        logic: "CASE WHEN type = 'DISPONENT' THEN 'Yes' ELSE 'No' END"
        synonyms: [disponent flag, secondary user indicator, is disponent]
        role: SliceKey
      - id: missing_relationship_type_flag
        type: derived
        logic: "CASE WHEN type IS NULL OR LTRIM(RTRIM(type)) = '' THEN 'Missing' ELSE 'Provided' END"
        synonyms: [data quality flag, null role flag, unknown role indicator]
        role: SliceKey
      - id: account_id_bucket
        type: derived
        logic: "CASE WHEN account_id IS NULL THEN 'Unknown' ELSE CAST((account_id / 1000) * 1000 AS TEXT(20)) + ' - ' + CAST((account_id / 1000) * 1000 + 999 AS TEXT(20)) END"
        synonyms: [account range, account ID group, account cohort]
        role: SliceKey
      - id: client_id_bucket
        type: derived
        logic: "CASE WHEN client_id IS NULL THEN 'Unknown' ELSE CAST((client_id / 1000) * 1000 AS TEXT(20)) + ' - ' + CAST((client_id / 1000) * 1000 + 999 AS TEXT(20)) END"
        synonyms: [client range, client ID group, customer cohort]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - account_id (bigint)
      - client_id (bigint)
      - disp_id (bigint)
      - type (nvarchar)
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
  - table_name: district
    name: "Regional Financial Districts Reference"
    type: Physical Table
    measures:
      - id: A16
        expr: "SUM(A16)"
        synonyms: [incident count, number of cases, total events]
        desc: "Integer count metric for the record, likely a number of repo..."
      - id: A15
        expr: "SUM(A15)"
        synonyms: [incident count, number of cases, total events]
        desc: "Integer count metric for the record, likely a number of repo..."
      - id: A14
        expr: "SUM(A14)"
        synonyms: [count, number of entities, total incidents]
        desc: "Integer count metric for the record, likely a number of busi..."
      - id: A13
        expr: "AVG(A13)"
        synonyms: [rate, average value, percentage]
        desc: "Decimal measure for the record, likely a rate or average val..."
      - id: A12
        expr: "AVG(A12)"
        synonyms: [rate, average value, index]
        desc: "Decimal measure for the record, likely a rate or average val..."
      - id: A11
        expr: "SUM(A11)"
        synonyms: [count, number of entities, total number]
        desc: "Integer count metric for the record, likely a number of unit..."
      - id: A10
        expr: "AVG(A10)"
        synonyms: [ratio, proportion, percentage]
        desc: "Decimal measure for the record, likely a ratio, rate, or per..."
      - id: A9
        expr: "SUM(A9)"
        synonyms: [count, number of items, volume]
        desc: "Integer count metric for the record, likely a number of unit..."
      - id: A8
        expr: "SUM(A8)"
        synonyms: [count, number of units, total quantity]
        desc: "Integer count metric for the record, likely a number of unit..."
      - id: district_count
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [number of districts, district total, territory count]
        desc: "Number of distinct districts in the reference list."
      - id: total_a16
        expr: "SUM(A16)"
        synonyms: [total incidents, total events, A16 total]
        desc: "Sum of the A16 integer count, likely a number of reported in..."
      - id: total_a15
        expr: "SUM(A15)"
        synonyms: [total A15 events, A15 total, reported events]
        desc: "Sum of the A15 integer count, likely a number of reported in..."
      - id: total_a14
        expr: "SUM(A14)"
        synonyms: [total businesses, A14 total, business count]
        desc: "Sum of the A14 integer count, likely a number of businesses ..."
      - id: avg_a13
        expr: "AVG(A13)"
        synonyms: [average A13 ratio, mean A13, A13 rate]
        desc: "Average of the A13 decimal rate or average value across dist..."
      - id: avg_a12
        expr: "AVG(A12)"
        synonyms: [average A12 ratio, mean A12, A12 rate]
        desc: "Average of the A12 decimal rate or average value across dist..."
      - id: total_a11
        expr: "SUM(A11)"
        synonyms: [total amount, A11 total, monetary total]
        desc: "Sum of the A11 integer metric, treated as a monetary or unit..."
      - id: avg_a11_per_district
        expr: "SUM(A11) / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [A11 per district, average district amount, district average A11]
        desc: "Average A11 value per district, computed as total A11 divide..."
      - id: avg_a10
        expr: "AVG(A10)"
        synonyms: [average A10 percentage, mean A10, A10 ratio]
        desc: "Average of the A10 decimal ratio, rate, or percentage across..."
      - id: total_a9
        expr: "SUM(A9)"
        synonyms: [total A9 units, A9 total, occurrence count]
        desc: "Sum of the A9 integer count, likely a number of units or occ..."
      - id: total_a8
        expr: "SUM(A8)"
        synonyms: [total A8 units, A8 total, unit count]
        desc: "Sum of the A8 integer count, likely a number of units or occ..."
      - id: a16_to_a15_ratio
        expr: "SUM(A16) * 1.0 / NULLIF(SUM(A15), 0)"
        synonyms: [A16 per A15, event ratio, A16 A15 index]
        desc: "Ratio of total A16 count to total A15 count, indicating the ..."
    dimensions:
      - id: A3
        type: physical
        column: "A3"
        column_in_sql: "A3"
        synonyms: [region, area, geographic zone]
        role: SliceKey
      - id: district_key
        type: derived
        logic: "district_id"
        synonyms: [district id, district identifier, territory key]
        role: MeasureCandidate
      - id: state_region
        type: derived
        logic: "A3"
        synonyms: [state, region, state or province]
        role: SliceKey
      - id: district_name
        type: derived
        logic: "A2"
        synonyms: [district, city, territory name, market name]
        role: SliceKey
      - id: attribute_a4
        type: derived
        logic: "A4"
        synonyms: [district attribute 4, A4 category]
        role: SliceKey
      - id: attribute_a5
        type: derived
        logic: "A5"
        synonyms: [district attribute 5, A5 category]
        role: SliceKey
      - id: attribute_a6
        type: derived
        logic: "A6"
        synonyms: [district attribute 6, A6 category]
        role: SliceKey
      - id: attribute_a7
        type: derived
        logic: "A7"
        synonyms: [district attribute 7, A7 category]
        role: SliceKey
      - id: a13_band
        type: derived
        logic: "CASE WHEN A13 IS NULL THEN 'Unknown' WHEN A13 < 0.33 THEN 'Low' WHEN A13 < 0.66 THEN 'Medium' ELSE 'High' END"
        synonyms: [A13 category, A13 tier, rate band]
        role: SliceKey
      - id: a16_activity_level
        type: derived
        logic: "CASE WHEN A16 IS NULL THEN 'Unknown' WHEN A16 < 10 THEN 'Low' WHEN A16 < 50 THEN 'Medium' ELSE 'High' END"
        synonyms: [event activity level, incident level, A16 tier]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - A10 (float)
      - A11 (bigint)
      - A12 (float)
      - A13 (float)
      - A14 (bigint)
      - A15 (bigint)
      - A16 (bigint)
      - A2 (nvarchar)
      - A3 (nvarchar)
      - A4 (nvarchar)
      - A5 (nvarchar)
      - A6 (nvarchar)
      - A7 (nvarchar)
      - A8 (bigint)
      - A9 (bigint)
      - district_id (bigint)
    joins:
      - target_table: client
        condition: "LEFT JOIN client ON district.district_id = client.district_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON district.district_id = account.district_id"
        cardinality: many_to_one
  - table_name: loan
    name: "Loan Portfolio Records"
    type: Physical Table
    measures:
      - id: payments
        expr: "SUM(payments)"
        synonyms: [installment amount, periodic payment, repayment amount]
        desc: "The periodic loan payment amount due or made, in the bank's ..."
      - id: duration
        expr: "AVG(duration)"
        synonyms: [loan term, term length, tenure]
        desc: "The length of the loan term, typically expressed in months."
      - id: amount
        expr: "SUM(amount)"
        synonyms: [loan amount, principal, loan value]
        desc: "The total principal value of the loan granted to the custome..."
      - id: loan_count
        expr: "COUNT(DISTINCT loan_id)"
        synonyms: [number of loans, loan volume, total loans]
        desc: "Number of distinct loan records in the portfolio."
      - id: account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [borrowing accounts, customer accounts with loans, unique borrowers]
        desc: "Number of distinct bank accounts that hold at least one loan..."
      - id: total_loan_amount
        expr: "SUM(amount)"
        synonyms: [total principal, total loan principal, total credit granted, portfolio size, gross loan exposure]
        desc: "Sum of principal amounts granted across all loans. Represent..."
      - id: average_loan_amount
        expr: "AVG(CAST(amount AS REAL(18, 2)))"
        synonyms: [average principal, mean loan size, average loan size]
        desc: "Average principal amount per loan."
      - id: max_loan_amount
        expr: "MAX(amount)"
        synonyms: [largest loan, peak loan amount]
        desc: "Largest single loan principal in the selected scope."
      - id: min_loan_amount
        expr: "MIN(amount)"
        synonyms: [smallest loan, lowest loan amount]
        desc: "Smallest single loan principal in the selected scope."
      - id: total_periodic_payments
        expr: "SUM(payments)"
        synonyms: [total installments, total instalments, payment volume, total periodic payment amount]
        desc: "Sum of the periodic payment amounts due or made across loans..."
      - id: average_periodic_payment
        expr: "AVG(payments)"
        synonyms: [average installment, average instalment, mean monthly payment]
        desc: "Average periodic payment amount per loan."
      - id: estimated_total_repayment
        expr: "SUM(payments * duration)"
        synonyms: [total repayment obligation, total contractual repayment, total payable amount]
        desc: "Estimated total repayment obligation per loan, calculated as..."
      - id: average_loan_duration_months
        expr: "AVG(CAST(duration AS REAL(18, 2)))"
        synonyms: [average term, mean loan term, average tenor]
        desc: "Average contractual term length of loans, in months."
      - id: total_loan_months
        expr: "SUM(duration)"
        synonyms: [cumulative term months, total term months]
        desc: "Sum of loan term lengths in months across loans. Useful as a..."
      - id: problem_loan_count
        expr: "COUNT(DISTINCT CASE WHEN status IN ('B', 'D') THEN loan_id END)"
        synonyms: [non-performing loan count, delinquent loan count, defaulted loans, bad loan count]
        desc: "Number of loans in a non-performing or delinquent status. As..."
      - id: problem_loan_amount
        expr: "SUM(CASE WHEN status IN ('B', 'D') THEN amount ELSE 0 END)"
        synonyms: [non-performing exposure, delinquent exposure, credit at risk, defaulted principal]
        desc: "Total principal of loans in a non-performing or delinquent s..."
      - id: problem_loan_rate
        expr: "100.0 * COUNT(DISTINCT CASE WHEN status IN ('B', 'D') THEN loan_id END) / NULLIF(COUNT(DISTINCT loan_id), 0)"
        synonyms: [default rate, non-performing loan ratio, delinquency rate, bad loan percentage]
        desc: "Share of loans in a non-performing or delinquent status, as ..."
      - id: problem_exposure_rate
        expr: "100.0 * SUM(CASE WHEN status IN ('B', 'D') THEN amount ELSE 0 END) / NULLIF(SUM(amount), 0)"
        synonyms: [NPL ratio by amount, credit risk ratio, exposure at default ratio]
        desc: "Share of total principal held in non-performing or delinquen..."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [loan status, repayment status, contract state]
        role: SliceKey
      - id: loan_status
        type: derived
        logic: "status"
        synonyms: [repayment status, contract status, loan state, loan condition]
        role: SliceKey
      - id: loan_status_group
        type: derived
        logic: "CASE WHEN status IN ('A', 'C') THEN 'Performing' WHEN status IN ('B', 'D') THEN 'Non-Performing' ELSE 'Other' END"
        synonyms: [performance category, credit quality group, repayment health]
        role: SliceKey
      - id: loan_grant_date
        type: derived
        logic: "DATE(date)"
        synonyms: [origination date, disbursement date, grant date, loan date]
        role: TimeIndex
      - id: loan_grant_year
        type: derived
        logic: "EXTRACT(year FROM DATE(date))"
        synonyms: [origination year, vintage year, loan year]
        role: MeasureCandidate
      - id: loan_grant_quarter
        type: derived
        logic: "CONCAT(EXTRACT(year FROM DATE(date)), '-Q', EXTRACT(quarter FROM DATE(date)))"
        synonyms: [origination quarter, vintage quarter, grant quarter]
        role: SliceKey
      - id: loan_grant_month
        type: derived
        logic: "DATE_FROM_PARTS(EXTRACT(year FROM DATE(date)), EXTRACT(month FROM DATE(date)), 1)"
        synonyms: [origination month, loan month, monthly vintage]
        role: TimeIndex
      - id: loan_term_band
        type: derived
        logic: "CASE WHEN duration <= 12 THEN 'Short Term (up to 12 months)' WHEN duration <= 36 THEN 'Medium Term (13 to 36 months)' WHEN duration <= 60 THEN 'Long Term (37 to 60 months)' ELSE 'Extended Term (over 60 months)' END"
        synonyms: [term category, tenor band, loan duration group]
        role: SliceKey
      - id: loan_amount_band
        type: derived
        logic: "CASE WHEN amount < 50000 THEN 'Small (under 50K)' WHEN amount < 150000 THEN 'Medium (50K to 150K)' WHEN amount < 300000 THEN 'Large (150K to 300K)' ELSE 'Very Large (300K and above)' END"
        synonyms: [loan size band, principal band, exposure tier, loan size category]
        role: SliceKey
      - id: payment_band
        type: derived
        logic: "CASE WHEN payments < 1000 THEN 'Low (under 1K)' WHEN payments < 5000 THEN 'Moderate (1K to 5K)' WHEN payments < 10000 THEN 'High (5K to 10K)' ELSE 'Very High (10K and above)' END"
        synonyms: [installment band, instalment band, payment size category]
        role: SliceKey
      - id: account_id
        type: physical
        column: "account_id"
        column_in_sql: "account_id"
        synonyms: [bank account number, customer account, borrower account]
        role: MeasureCandidate
      - id: loan_id
        type: physical
        column: "loan_id"
        column_in_sql: "loan_id"
        synonyms: [loan number, loan account number, loan reference]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - account_id (bigint)
      - amount (bigint)
      - date (nvarchar)
      - duration (bigint)
      - loan_id (bigint)
      - payments (float)
      - status (nvarchar)
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON loan.account_id = disp.account_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON loan.account_id = account.account_id"
        cardinality: many_to_one
  - table_name: order
    name: "Customer Order Records"
    type: Physical Table
    measures:
      - id: amount
        expr: "SUM(amount)"
        synonyms: [transaction amount, payment value, transfer amount]
        desc: "The monetary value of the transaction or payment."
      - id: total_order_amount
        expr: "SUM(amount)"
        synonyms: [total order value, order value, total amount, gross order volume]
        desc: "Sum of the monetary amount across all order records."
      - id: average_order_amount
        expr: "AVG(amount)"
        synonyms: [average order value, avg order size, mean order amount, average order size]
        desc: "Average monetary amount per order record, excluding null amo..."
      - id: min_order_amount
        expr: "MIN(amount)"
        synonyms: [smallest order, minimum order value, lowest order amount]
        desc: "Smallest monetary amount recorded on any order."
      - id: max_order_amount
        expr: "MAX(amount)"
        synonyms: [largest order, maximum order value, highest order amount]
        desc: "Largest monetary amount recorded on any order."
      - id: order_amount_std_dev
        expr: "STDDEV(amount)"
        synonyms: [order value volatility, amount variability, order size spread]
        desc: "Sample standard deviation of order amounts, indicating sprea..."
      - id: order_count
        expr: "COUNT(*)"
        synonyms: [number of orders, order volume, total orders, transaction count]
        desc: "Total number of order records, including rows with null orde..."
      - id: distinct_order_count
        expr: "COUNT(DISTINCT order_id)"
        synonyms: [unique orders, distinct order volume, order id count]
        desc: "Number of unique order identifiers."
      - id: distinct_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [active accounts, unique customers, ordering accounts, customer count]
        desc: "Number of unique internal account IDs that placed orders."
      - id: distinct_beneficiary_account_count
        expr: "COUNT(DISTINCT account_to)"
        synonyms: [unique beneficiaries, payee count, receiving accounts]
        desc: "Number of unique beneficiary account numbers receiving order..."
      - id: distinct_beneficiary_bank_count
        expr: "COUNT(DISTINCT bank_to)"
        synonyms: [unique banks, receiving bank count, bank count]
        desc: "Number of unique beneficiary bank codes involved in orders."
      - id: orders_per_account
        expr: "CAST(COUNT(*) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [order frequency, orders per customer, purchase frequency]
        desc: "Average number of orders per distinct account, a measure of ..."
      - id: amount_per_account
        expr: "SUM(amount) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [spend per customer, revenue per account, average customer value]
        desc: "Average total order amount per distinct account, a measure o..."
    dimensions:
      - id: k_symbol
        type: physical
        column: "k_symbol"
        column_in_sql: "k_symbol"
        synonyms: [payment symbol, payment characteristic code, transaction purpose code]
        role: SliceKey
      - id: bank_to
        type: physical
        column: "bank_to"
        column_in_sql: "bank_to"
        synonyms: [beneficiary bank, recipient bank code, destination bank]
        role: SliceKey
      - id: payment_purpose_provided
        type: derived
        logic: "CASE WHEN k_symbol IS NULL OR LTRIM(RTRIM(k_symbol)) = '' THEN 'No' ELSE 'Yes' END"
        synonyms: [has purpose code, purpose specified, k symbol provided]
        role: SliceKey
      - id: payment_purpose_group
        type: derived
        logic: "CASE WHEN k_symbol IS NULL OR LTRIM(RTRIM(k_symbol)) = '' THEN 'Unspecified' ELSE LTRIM(RTRIM(k_symbol)) END"
        synonyms: [purpose category, payment category, purpose group]
        role: SliceKey
      - id: order_amount_band
        type: derived
        logic: "CASE WHEN amount IS NULL THEN 'Unknown' WHEN amount < 1000 THEN 'Under 1K' WHEN amount < 10000 THEN '1K to 10K' WHEN amount < 100000 THEN '10K to 100K' ELSE '100K and Above' END"
        synonyms: [order size band, amount tier, order value bracket, order size category]
        role: SliceKey
      - id: order_size_flag
        type: derived
        logic: "CASE WHEN amount IS NULL THEN 'Unknown' WHEN amount < 10000 THEN 'Small' WHEN amount < 100000 THEN 'Medium' ELSE 'Large' END"
        synonyms: [order tier, order size class, small medium large]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - account_id (bigint)
      - account_to (bigint)
      - amount (float)
      - bank_to (nvarchar)
      - k_symbol (nvarchar)
      - order_id (bigint)
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON order.account_id = disp.account_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON order.account_id = account.account_id"
        cardinality: many_to_one
  - table_name: trans
    name: "Account Transaction Activity Records"
    type: Physical Table
    measures:
      - id: balance
        expr: "AVG(balance)"
        synonyms: [account balance, running balance, post-transaction balance]
        desc: "The account balance remaining after the transaction is appli..."
      - id: amount
        expr: "SUM(amount)"
        synonyms: [transaction amount, value, payment amount]
        desc: "The monetary value of the transaction in the account's curre..."
      - id: transaction_count
        expr: "COUNT(trans_id)"
        synonyms: [number of transactions, transaction volume, trade count, record count]
        desc: "Number of individual transaction records."
      - id: distinct_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [active accounts, unique accounts, account count]
        desc: "Number of unique internal accounts with at least one transac..."
      - id: distinct_counterparty_account_count
        expr: "COUNT(DISTINCT account)"
        synonyms: [unique counterparties, counterparty accounts, distinct counterparties]
        desc: "Number of unique counterparty bank accounts involved in tran..."
      - id: total_transaction_amount
        expr: "SUM(amount)"
        synonyms: [gross transaction value, total volume, total amount, gross flow]
        desc: "Sum of gross transaction amounts across all credits and debi..."
      - id: total_credit_amount
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN amount ELSE 0 END)"
        synonyms: [total inflows, credits, money in, deposits total]
        desc: "Sum of amounts credited to accounts (type PRIJEM)."
      - id: total_debit_amount
        expr: "SUM(CASE WHEN type IN ('VYDAJ', 'VYBER') THEN amount ELSE 0 END)"
        synonyms: [total outflows, debits, money out, withdrawals total]
        desc: "Sum of amounts withdrawn from accounts (types VYDAJ and VYBE..."
      - id: net_cash_flow
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN amount WHEN type IN ('VYDAJ', 'VYBER') THEN -amount ELSE 0 END)"
        synonyms: [net flow, net cash position, net inflow, cash balance movement]
        desc: "Total credits minus total debits; positive values indicate n..."
      - id: credit_transaction_count
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN 1 ELSE 0 END)"
        synonyms: [number of credits, inflow count, deposit count]
        desc: "Number of transactions that credited funds to an account."
      - id: debit_transaction_count
        expr: "SUM(CASE WHEN type IN ('VYDAJ', 'VYBER') THEN 1 ELSE 0 END)"
        synonyms: [number of debits, outflow count, withdrawal count]
        desc: "Number of transactions that withdrew funds from an account."
      - id: credit_share_of_volume
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN 1 ELSE 0 END) * 100.0 / NULLIF(COUNT(trans_id), 0)"
        synonyms: [credit percentage, inflow ratio, credit rate]
        desc: "Percentage of transactions that are credits."
      - id: average_transaction_amount
        expr: "AVG(CAST(amount AS REAL(18, 2)))"
        synonyms: [avg transaction value, mean transaction size, average ticket]
        desc: "Mean monetary value per transaction."
      - id: average_balance
        expr: "AVG(CAST(balance AS REAL(18, 2)))"
        synonyms: [average account balance, mean balance, avg balance]
        desc: "Mean account balance remaining after transactions."
      - id: maximum_balance
        expr: "MAX(balance)"
        synonyms: [peak balance, highest balance, max balance]
        desc: "Highest account balance recorded after any transaction in th..."
      - id: largest_transaction_amount
        expr: "MAX(amount)"
        synonyms: [max transaction, largest transaction, peak transaction value]
        desc: "Maximum single transaction amount in the selected scope."
      - id: transactions_per_account
        expr: "COUNT(trans_id) * 1.0 / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [activity per account, transaction frequency, avg transactions per customer]
        desc: "Average number of transactions per distinct internal account..."
      - id: amount_per_account
        expr: "SUM(amount) * 1.0 / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [value per account, spend per customer, average volume per account]
        desc: "Average gross transaction amount per distinct internal accou..."
    dimensions:
      - id: bank
        type: physical
        column: "bank"
        column_in_sql: "bank"
        synonyms: [bank code, bank identifier, counterparty bank]
        role: SliceKey
      - id: k_symbol
        type: physical
        column: "k_symbol"
        column_in_sql: "k_symbol"
        synonyms: [transaction symbol, payment purpose code, characterization code]
        role: SliceKey
      - id: operation
        type: physical
        column: "operation"
        column_in_sql: "operation"
        synonyms: [transaction method, payment method, transaction channel]
        role: SliceKey
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [transaction type, credit/debit flag, movement type]
        role: SliceKey
      - id: transaction_direction
        type: derived
        logic: "CASE WHEN type = 'PRIJEM' THEN 'Credit' WHEN type IN ('VYDAJ', 'VYBER') THEN 'Debit' ELSE 'Unknown' END"
        synonyms: [money direction, flow direction, credit or debit, in or out]
        role: SliceKey
      - id: transaction_type_detail
        type: derived
        logic: "CASE WHEN type = 'PRIJEM' THEN 'Incoming Credit' WHEN type = 'VYDAJ' THEN 'Expense Withdrawal' WHEN type = 'VYBER' THEN 'Cash Withdrawal' ELSE 'Unknown' END"
        synonyms: [type description, transaction category detail, type name]
        role: SliceKey
      - id: operation_channel
        type: derived
        logic: "CASE WHEN operation = 'VYBER KARTOU' THEN 'Card Withdrawal' WHEN operation = 'VKLAD' THEN 'Cash Deposit' WHEN operation = 'VYBER' THEN 'Cash Withdrawal' WHEN operation = 'PREVOD Z UCTU' THEN 'Transfer In' WHEN operation = 'PREVOD NA UCET' THEN 'Transfer Out' ELSE 'Unknown' END"
        synonyms: [payment channel, transaction method, operation method, channel]
        role: SliceKey
      - id: payment_purpose
        type: derived
        logic: "CASE WHEN k_symbol = 'SIPO' THEN 'Household Payment' WHEN k_symbol = 'UVER' THEN 'Loan Payment' WHEN k_symbol = 'POJISTNE' THEN 'Insurance Payment' WHEN k_symbol = 'SLUZBY' THEN 'Statement Charge' WHEN k_symbol = 'UROK' THEN 'Interest Credited' WHEN k_symbol = 'SANKC. UROK' THEN 'Sanction Interest' WHEN k_symbol = 'DUCHOD' THEN 'Pension Payment' WHEN k_symbol = 'NEZNAMY' THEN 'Unspecified' ELSE 'Unknown' END"
        synonyms: [transaction purpose, payment category, k symbol description, spending category]
        role: SliceKey
      - id: counterparty_bank
        type: derived
        logic: "COALESCE(NULLIF(LTRIM(RTRIM(bank)), ''), 'Unknown')"
        synonyms: [bank code, partner bank, counterparty bank code, bank]
        role: SliceKey
      - id: transaction_date
        type: derived
        logic: "STR_TO_DATE(date, 'yymmdd')"
        synonyms: [posting date, date, trade date, event date]
        role: TimeIndex
      - id: transaction_year
        type: derived
        logic: "2000 + CAST(SUBSTRING(date, 1, 2) AS INTEGER)"
        synonyms: [year, calendar year, fiscal year]
        role: MeasureCandidate
      - id: transaction_year_month
        type: derived
        logic: "CONCAT('20', SUBSTRING(date, 1, 2), '-', SUBSTRING(date, 3, 2))"
        synonyms: [month, year month, monthly period, reporting month]
        role: SliceKey
      - id: transaction_month_number
        type: derived
        logic: "CAST(SUBSTRING(date, 3, 2) AS INTEGER)"
        synonyms: [month of year, seasonality month, calendar month]
        role: MeasureCandidate
      - id: amount_band
        type: derived
        logic: "CASE WHEN amount IS NULL THEN 'Unknown' WHEN amount < 1000 THEN 'Small (<1K)' WHEN amount < 10000 THEN 'Medium (1K-10K)' WHEN amount < 50000 THEN 'Large (10K-50K)' ELSE 'Very Large (50K+)' END"
        synonyms: [size band, transaction size category, amount category, ticket size]
        role: SliceKey
      - id: balance_band
        type: derived
        logic: "CASE WHEN balance IS NULL THEN 'Unknown' WHEN balance < 0 THEN 'Negative' WHEN balance < 10000 THEN 'Low (0-10K)' WHEN balance < 50000 THEN 'Medium (10K-50K)' WHEN balance < 100000 THEN 'High (50K-100K)' ELSE 'Very High (100K+)' END"
        synonyms: [balance segment, account balance category, wealth band]
        role: SliceKey
      - id: is_credit_flag
        type: derived
        logic: "CASE WHEN type = 'PRIJEM' THEN 1 ELSE 0 END"
        synonyms: [credit indicator, inflow flag, is inflow]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - account (bigint)
      - account_id (bigint)
      - amount (bigint)
      - balance (bigint)
      - bank (nvarchar)
      - date (nvarchar)
      - k_symbol (nvarchar)
      - operation (nvarchar)
      - trans_id (bigint)
      - type (nvarchar)
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON trans.account_id = disp.account_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON trans.account_id = account.account_id"
        cardinality: many_to_one
