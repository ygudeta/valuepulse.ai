semantic_models:
  - table_name: account
    name: "Financial Account Register"
    type: Physical Table
    measures:
      - id: active_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [account count, total accounts, number of accounts, distinct accounts]
        desc: "Number of distinct accounts in the account master table."
      - id: account_record_count
        expr: "COUNT(*)"
        synonyms: [row count, account rows]
        desc: "Total number of account rows, including any duplicate account_id rows."
      - id: district_count
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [number of districts, districts with accounts]
        desc: "Number of distinct districts that hold at least one account."
      - id: avg_accounts_per_district
        expr: "COUNT(DISTINCT account_id) * 1.0 / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [accounts per district, district account density, average district accounts]
        desc: "Average number of distinct accounts per district."
      - id: monthly_statement_account_count
        expr: "COUNT(DISTINCT CASE WHEN frequency = 'POPLATEK MESICNE' THEN account_id END)"
        synonyms: [monthly accounts, accounts with monthly statements]
        desc: "Number of distinct accounts with monthly statement issuance frequency (POPLATEK MESICNE)."
      - id: weekly_statement_account_count
        expr: "COUNT(DISTINCT CASE WHEN frequency = 'POPLATEK TYDNE' THEN account_id END)"
        synonyms: [weekly accounts, accounts with weekly statements]
        desc: "Number of distinct accounts with weekly statement issuance frequency (POPLATEK TYDNE)."
      - id: per_transaction_statement_account_count
        expr: "COUNT(DISTINCT CASE WHEN frequency = 'POPLATEK PO OBRATU' THEN account_id END)"
        synonyms: [transaction statement accounts, after-transaction statement accounts]
        desc: "Number of distinct accounts that receive a statement after each transaction (POPLATEK PO OBRATU)."
      - id: monthly_statement_account_share
        expr: "COUNT(DISTINCT CASE WHEN frequency = 'POPLATEK MESICNE' THEN account_id END) * 1.0 / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [monthly statement percentage, percent monthly statement accounts]
        desc: "Share of distinct accounts with monthly statement issuance frequency."
    dimensions:
      - id: frequency
        type: physical
        column: "frequency"
        column_in_sql: "frequency"
        synonyms: [statement frequency, issuance frequency, statement cycle]
        role: SliceKey
      - id: account_id
        type: physical
        column: "account_id"
        column_in_sql: "account_id"
        synonyms: [account number, account key]
        role: MeasureCandidate
      - id: district_id
        type: physical
        column: "district_id"
        column_in_sql: "district_id"
        synonyms: [district, district code, region id]
        role: MeasureCandidate
      - id: statement_frequency
        type: derived
        logic: "frequency"
        synonyms: [statement frequency, issuance frequency, statement cycle]
        role: SliceKey
      - id: statement_frequency_group
        type: derived
        logic: "CASE WHEN frequency = 'POPLATEK MESICNE' THEN 'Monthly' WHEN frequency = 'POPLATEK TYDNE' THEN 'Weekly' WHEN frequency = 'POPLATEK PO OBRATU' THEN 'Per Transaction' ELSE 'Other' END"
        synonyms: [statement cycle group, issuance category, frequency category]
        role: SliceKey
      - id: account_open_date
        type: derived
        logic: "STR_TO_DATE(date, 'yymmdd')"
        synonyms: [account date, opening date, account creation date]
        role: TimeIndex
      - id: account_open_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(date, 'yymmdd')))"
        synonyms: [opening year, account vintage year, cohort year]
        role: MeasureCandidate
      - id: account_open_month
        type: derived
        logic: "MONTH(DATE(STR_TO_DATE(date, 'yymmdd')))"
        synonyms: [opening month, account month]
        role: MeasureCandidate
      - id: account_open_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(date, 'yymmdd'))"
        synonyms: [account cohort month, opening year month, account growth period]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account_id (bigint): The unique identifier for a bank account.
      - date (nvarchar): The date associated with the account record, stored as a text value.
      - district_id (bigint): The unique identifier of the geographic district where the account is held.
      - frequency (nvarchar): The statement issuance frequency for the account, such as monthly or after each transaction.
        values: 'POPLATEK MESICNE' (4,167) = Monthly statement issuance (Czech: 'monthly fee'); 'POPLATEK TYDNE' (240) = Weekly statement issuance (Czech: 'weekly fee'); 'POPLATEK PO OBRATU' (93) = Statement issued after each transaction (Czech: 'after turnover')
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
      - id: card_count
        expr: "COUNT(card_id)"
        synonyms: [number of cards, total cards, card volume, card portfolio size]
        desc: "Total number of payment card records in the table."
      - id: distinct_card_count
        expr: "COUNT(DISTINCT card_id)"
        synonyms: [unique cards, unique card count, distinct cards issued]
        desc: "Number of unique payment cards identified by card_id."
      - id: linked_disposition_count
        expr: "COUNT(DISTINCT disp_id)"
        synonyms: [disposition count, cardholder account links, linked dispositions]
        desc: "Number of unique client-to-account disposition links that hold at least one payment card."
      - id: cards_per_disposition
        expr: "CAST(COUNT(card_id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT disp_id), 0)"
        synonyms: [card density, average cards per account holder, cards per disposition ratio]
        desc: "Average number of payment cards per client-to-account disposition. Indicates card penetration depth within accounts."
      - id: classic_card_count
        expr: "SUM(CASE WHEN type = 'classic' THEN 1 ELSE 0 END)"
        synonyms: [classic cards, standard card count]
        desc: "Number of payment cards of type classic."
      - id: gold_card_count
        expr: "SUM(CASE WHEN type = 'gold' THEN 1 ELSE 0 END)"
        synonyms: [gold cards, premium card count]
        desc: "Number of payment cards of type gold, the premium tier."
      - id: junior_card_count
        expr: "SUM(CASE WHEN type = 'junior' THEN 1 ELSE 0 END)"
        synonyms: [junior cards, youth card count]
        desc: "Number of payment cards of type junior."
      - id: premium_card_share_pct
        expr: "100.0 * SUM(CASE WHEN type = 'gold' THEN 1 ELSE 0 END) / NULLIF(COUNT(type), 0)"
        synonyms: [gold card percentage, premium mix, gold card share]
        desc: "Share of payment cards that are of type gold, expressed as a percentage of all cards with a non-null type."
      - id: earliest_issue_date
        expr: "MIN(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER)))"
        synonyms: [first issue date, oldest card date, min issue date]
        desc: "Earliest parsed card issue date. Assumes issued is stored as YYMMDD HHMMSS with a 1900 century base."
      - id: latest_issue_date
        expr: "MAX(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER)))"
        synonyms: [last issue date, newest card date, max issue date]
        desc: "Most recent parsed card issue date. Assumes issued is stored as YYMMDD HHMMSS with a 1900 century base."
    dimensions:
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [card type, card tier, card category]
        role: SliceKey
      - id: card_type
        type: derived
        logic: "type"
        synonyms: [card tier, product type, card category, card product]
        role: SliceKey
      - id: card_tier_group
        type: derived
        logic: "CASE WHEN type = 'gold' THEN 'Premium' WHEN type = 'classic' THEN 'Standard' WHEN type = 'junior' THEN 'Youth' ELSE 'Other' END"
        synonyms: [tier segment, card segment, product tier group]
        role: SliceKey
      - id: issue_date
        type: derived
        logic: "DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER))"
        synonyms: [card issued date, issuance date, date issued]
        role: TimeIndex
      - id: issue_year
        type: derived
        logic: "YEAR(DATE(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER))))"
        synonyms: [year issued, issuance year, card vintage year]
        role: MeasureCandidate
      - id: issue_quarter
        type: derived
        logic: "CAST(YEAR(DATE(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER)))) AS TEXT(4)) + '-Q' + CAST(EXTRACT(QUARTER FROM DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER))) AS TEXT(1))"
        synonyms: [issuance quarter, quarter issued]
        role: SliceKey
      - id: issue_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER)))"
        synonyms: [issuance month, month issued, monthly issue period]
        role: SliceKey
      - id: issue_day_of_week
        type: derived
        logic: "STRFTIME('%A', CAST(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER)) AS TIMESTAMP))"
        synonyms: [weekday issued, issue weekday]
        role: SliceKey
      - id: issue_age_bucket
        type: derived
        logic: "CASE WHEN CAST((JULIANDAY(MAX(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER))) OVER ()) - JULIANDAY(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER)))) / 365.0 AS INTEGER) < 1 THEN '0-1 Years' WHEN CAST((JULIANDAY(MAX(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER))) OVER ()) - JULIANDAY(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER)))) / 365.0 AS INTEGER) < 2 THEN '1-2 Years' WHEN CAST((JULIANDAY(MAX(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER))) OVER ()) - JULIANDAY(DATE_FROM_PARTS(1900 + CAST(SUBSTRING(issued, 1, 2) AS INTEGER), CAST(SUBSTRING(issued, 3, 2) AS INTEGER), CAST(SUBSTRING(issued, 5, 2) AS INTEGER)))) / 365.0 AS INTEGER) < 3 THEN '2-3 Years' ELSE '3+ Years' END"
        synonyms: [card vintage bucket, card tenure group, issue age band]
        role: SliceKey
      - id: disposition_id
        type: derived
        logic: "disp_id"
        synonyms: [disp id, client account link id, disposition key]
        role: MeasureCandidate
      - id: card_id
        type: physical
        column: "card_id"
        column_in_sql: "card_id"
        synonyms: [card key, card number id, payment card id]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - card_id (bigint): The unique identifier for a payment card issued to a customer.
      - disp_id (bigint): The unique identifier linking a client to an account with disposition rights, such as owner or user.
      - issued (nvarchar): The date on which the payment card was issued to the account holder, stored as text.
      - type (nvarchar): The product tier or category of the payment card, such as classic, junior, or gold.
        values: 'classic' (659) = Standard everyday card product tier; 'junior' (145) = Youth card tier for younger account holders; 'gold' (88) = Premium card product tier
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON card.disp_id = disp.disp_id"
        cardinality: many_to_one
  - table_name: client
    name: "Financial Client Directory"
    type: Physical Table
    measures:
      - id: total_clients
        expr: "COUNT(*)"
        synonyms: [client count, number of clients, customer count, total customers]
        desc: "Count of all client records in the register."
      - id: distinct_clients
        expr: "COUNT(DISTINCT client_id)"
        synonyms: [unique clients, unique customers, distinct customers]
        desc: "Count of unique client identifiers."
      - id: active_districts
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [districts with clients, district count, covered districts]
        desc: "Count of distinct districts that have at least one assigned client."
      - id: avg_clients_per_district
        expr: "CAST(COUNT(DISTINCT client_id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [clients per district, district density, average district size]
        desc: "Average number of distinct clients per district with assigned clients."
      - id: female_clients
        expr: "SUM(CASE WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'F' THEN 1 ELSE 0 END)"
        synonyms: [women clients, female customers, number of female clients]
        desc: "Count of clients whose gender value normalizes to Female."
      - id: male_clients
        expr: "SUM(CASE WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'M' THEN 1 ELSE 0 END)"
        synonyms: [men clients, male customers, number of male clients]
        desc: "Count of clients whose gender value normalizes to Male."
      - id: female_share_pct
        expr: "100.0 * SUM(CASE WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'F' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [female percentage, women share, percent female clients]
        desc: "Percentage of client records with a Female gender value."
      - id: avg_client_age
        expr: "AVG(CAST((CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) AS REAL(10, 2)))"
        synonyms: [mean age, average age, client age average]
        desc: "Average age in whole years of clients with a parseable birth date, as of today."
      - id: clients_with_valid_birth_date
        expr: "COUNT(DATE(birth_date))"
        synonyms: [valid DOB count, clients with birth date, dated clients]
        desc: "Count of clients whose birth_date text converts to a valid date."
      - id: missing_birth_date_count
        expr: "SUM(CASE WHEN DATE(birth_date) IS NULL THEN 1 ELSE 0 END)"
        synonyms: [invalid birth dates, missing DOB, birth date data gaps]
        desc: "Count of clients whose birth_date is null or cannot be converted to a date. Useful for data quality monitoring."
      - id: missing_gender_count
        expr: "SUM(CASE WHEN gender IS NULL OR LTRIM(RTRIM(gender)) = '' THEN 1 ELSE 0 END)"
        synonyms: [unknown gender count, blank gender, gender data gaps]
        desc: "Count of clients with a null or blank gender value."
    dimensions:
      - id: district_id
        type: physical
        column: "district_id"
        column_in_sql: "district_id"
        synonyms: [district number, district code, region ID]
        role: MeasureCandidate
      - id: gender
        type: physical
        column: "gender"
        column_in_sql: "gender"
        synonyms: [sex, gender identity, client gender]
        role: SliceKey
      - id: gender_group
        type: derived
        logic: "CASE WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'F' THEN 'Female' WHEN UPPER(LEFT(CAST(LTRIM(RTRIM(gender)) AS TEXT), 1)) = 'M' THEN 'Male' ELSE 'Unknown' END"
        synonyms: [gender, sex, gender category]
        role: SliceKey
      - id: client_age_years
        type: derived
        logic: "(CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END)"
        synonyms: [age, current age, age in years]
        role: MeasureCandidate
      - id: age_band
        type: derived
        logic: "CASE WHEN DATE(birth_date) IS NULL THEN 'Unknown' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 25 THEN 'Under 25' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 35 THEN '25-34' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 45 THEN '35-44' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 55 THEN '45-54' WHEN (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER) - CASE WHEN DATE(DATE(birth_date), (CAST((JULIANDAY(CURRENT_TIMESTAMP) - JULIANDAY(DATE(birth_date))) / 365.0 AS INTEGER)) || ' YEAR') > CURRENT_TIMESTAMP THEN 1 ELSE 0 END) < 65 THEN '55-64' ELSE '65+' END"
        synonyms: [age group, age bracket, age segment]
        role: SliceKey
      - id: birth_year
        type: derived
        logic: "YEAR(DATE(DATE(birth_date)))"
        synonyms: [year of birth, born year, birth yr]
        role: MeasureCandidate
      - id: birth_decade
        type: derived
        logic: "CAST((YEAR(DATE(DATE(birth_date))) / 10) * 10 AS TEXT(4)) + 's'"
        synonyms: [decade of birth, birth era, born decade]
        role: SliceKey
      - id: generation_cohort
        type: derived
        logic: "CASE WHEN DATE(birth_date) IS NULL THEN 'Unknown' WHEN YEAR(DATE(DATE(birth_date))) < 1946 THEN 'Silent' WHEN YEAR(DATE(DATE(birth_date))) <= 1964 THEN 'Baby Boomer' WHEN YEAR(DATE(DATE(birth_date))) <= 1980 THEN 'Gen X' WHEN YEAR(DATE(DATE(birth_date))) <= 1996 THEN 'Millennial' ELSE 'Gen Z' END"
        synonyms: [generation, age generation, cohort]
        role: SliceKey
      - id: birth_date_validity
        type: derived
        logic: "CASE WHEN birth_date IS NULL OR LTRIM(RTRIM(birth_date)) = '' THEN 'Missing' WHEN DATE(birth_date) IS NULL THEN 'Invalid' ELSE 'Valid' END"
        synonyms: [DOB quality, birth date status, date validity flag]
        role: SliceKey
      - id: client_id
        type: physical
        column: "client_id"
        column_in_sql: "client_id"
        synonyms: [customer id, client key, client number]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - birth_date (nvarchar): The date on which the client was born, stored as text and used to derive client age.
      - client_id (bigint): The unique identifier assigned to each client in the system.
      - district_id (bigint): The unique identifier of the geographic district to which a client is assigned.
      - gender (nvarchar): The self-reported gender identity of the client.
        values: 'M' (2,724) = Male client; 'F' (2,645) = Female client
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
      - id: total_dispositions
        expr: "COUNT(*)"
        synonyms: [disposition count, total client-account links, total access records]
        desc: "Count of disposition records linking clients to accounts."
      - id: distinct_clients
        expr: "COUNT(DISTINCT client_id)"
        synonyms: [unique clients, client count, customers with access]
        desc: "Count of unique clients that have at least one disposition."
      - id: distinct_accounts
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [unique accounts, account count, accounts with holders]
        desc: "Count of unique accounts that have at least one linked client disposition."
      - id: owner_dispositions
        expr: "COUNT(CASE WHEN type = 'OWNER' THEN 1 END)"
        synonyms: [owner count, owner links, primary holder records]
        desc: "Count of disposition records where the client's role is OWNER."
      - id: disponent_dispositions
        expr: "COUNT(CASE WHEN type = 'DISPONENT' THEN 1 END)"
        synonyms: [authorized user count, delegated access records, secondary access count]
        desc: "Count of disposition records where the client is an authorized disponent (delegated access)."
      - id: avg_clients_per_account
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [clients per account, average account holders, avg customers per account]
        desc: "Average number of client dispositions per account, computed as total dispositions divided by distinct accounts."
      - id: avg_accounts_per_client
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT client_id), 0)"
        synonyms: [accounts per customer, average portfolio size, avg links per client]
        desc: "Average number of account links per client, computed as total dispositions divided by distinct clients."
      - id: owner_coverage_rate
        expr: "CAST(COUNT(DISTINCT CASE WHEN type = 'OWNER' THEN account_id END) AS REAL) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [account ownership coverage, accounts with owner percent, ownership coverage]
        desc: "Share of distinct accounts that have at least one owner disposition."
      - id: delegated_access_share
        expr: "CAST(COUNT(DISTINCT CASE WHEN type = 'DISPONENT' THEN account_id END) AS REAL) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [share of accounts with delegated access, disponent account rate, delegated access rate]
        desc: "Share of distinct accounts that have at least one authorized disponent."
      - id: distinct_owner_clients
        expr: "COUNT(DISTINCT CASE WHEN type = 'OWNER' THEN client_id END)"
        synonyms: [unique account owners, owner customers, primary customers]
        desc: "Count of unique clients holding an OWNER role on at least one account."
    dimensions:
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [relationship type, access type, role type]
        role: SliceKey
      - id: disposition_type
        type: derived
        logic: "type"
        synonyms: [access role, relationship type, client role on account]
        role: SliceKey
      - id: access_category
        type: derived
        logic: "CASE WHEN type = 'OWNER' THEN 'Ownership' WHEN type = 'DISPONENT' THEN 'Delegated Access' ELSE 'Other' END"
        synonyms: [access group, role category, ownership vs delegated]
        role: SliceKey
      - id: is_owner_flag
        type: derived
        logic: "CASE WHEN type = 'OWNER' THEN 1 ELSE 0 END"
        synonyms: [owner indicator, primary holder flag]
        role: MeasureCandidate
      - id: is_delegated_access_flag
        type: derived
        logic: "CASE WHEN type = 'DISPONENT' THEN 1 ELSE 0 END"
        synonyms: [authorized user flag, delegated access indicator, disponent flag]
        role: MeasureCandidate
      - id: account_id
        type: physical
        column: "account_id"
        column_in_sql: "account_id"
        synonyms: [account number, account key, bank account identifier]
        role: MeasureCandidate
      - id: client_id
        type: physical
        column: "client_id"
        column_in_sql: "client_id"
        synonyms: [customer ID, client key, customer identifier]
        role: MeasureCandidate
      - id: disposition_id
        type: derived
        logic: "disp_id"
        synonyms: [disp id, link ID, access record ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account_id (bigint): The unique identifier for a bank account.
      - client_id (bigint): The unique identifier for a bank client, linking the client to their accounts and dispositions.
      - disp_id (bigint): The unique identifier for a disposition record that links a client to an account and its access role.
      - type (nvarchar): The relationship type between a client and an account, such as owner or authorized disponent.
        values: 'OWNER' (4,500) = Client is the primary owner of the account; 'DISPONENT' (869) = Client is an authorized user with delegated access to the account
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
        synonyms: [criminal offenses, crime count, recorded crimes]
        desc: "The number of crimes recorded in the district for the second reference year."
      - id: A15
        expr: "SUM(A15)"
        synonyms: [criminal offenses, crime count, recorded crimes]
        desc: "The number of crimes recorded in the district for the first reference year."
      - id: A14
        expr: "AVG(A14)"
        synonyms: [business owner density, entrepreneurship rate, entrepreneurs per capita]
        desc: "The number of entrepreneurs per 1,000 inhabitants in the district."
      - id: A13
        expr: "AVG(A13)"
        synonyms: [jobless rate, unemployment percentage, unemployment rate second period]
        desc: "The unemployment rate in the district for the second reference year, likely expressed as a percentage."
      - id: A12
        expr: "AVG(A12)"
        synonyms: [jobless rate, unemployment percentage, unemployment rate first period]
        desc: "The unemployment rate in the district for the first reference year, likely expressed as a percentage."
      - id: A11
        expr: "AVG(A11)"
        synonyms: [mean wage, average income, typical salary]
        desc: "The average salary earned by residents of the district, likely in local currency."
      - id: A10
        expr: "AVG(A10)"
        synonyms: [urban population percentage, urbanization rate, percent urban]
        desc: "The share of the district's inhabitants who live in urban areas, likely expressed as a percentage or ratio."
      - id: A9
        expr: "SUM(A9)"
        synonyms: [city count, urban centers, total cities]
        desc: "The total number of cities located within the district."
      - id: A8
        expr: "SUM(A8)"
        synonyms: [large municipality count, big cities count, municipalities over 10000]
        desc: "The count of municipalities in the district with more than 10,000 inhabitants."
      - id: A7
        expr: "SUM(A7)"
        synonyms: [mid-size town count, municipalities 2000-9999, medium municipalities]
        desc: "The count of municipalities in the district with between 2,000 and 9,999 inhabitants. Stored as text, so it should be cast to a numeric type before aggregation."
      - id: A6
        expr: "SUM(A6)"
        synonyms: [small town count, municipalities 500-1999, mid-small municipalities]
        desc: "The count of municipalities in the district with between 500 and 1,999 inhabitants. Stored as text, so it should be cast to a numeric type before aggregation."
      - id: A5
        expr: "SUM(A5)"
        synonyms: [small municipalities, tiny villages count, municipalities under 500]
        desc: "The count of municipalities in the district with fewer than 500 inhabitants. Stored as text, so it should be cast to a numeric type before aggregation."
      - id: A4
        expr: "SUM(A4)"
        synonyms: [population, residents, total population]
        desc: "The total number of inhabitants in the district. Stored as text, so it should be cast to a numeric type before aggregation."
      - id: total_inhabitants
        expr: "SUM(CAST(A4 AS INTEGER))"
        synonyms: [population, total population, residents, inhabitant count]
        desc: "Sum of inhabitants across districts. Source column A4 is stored as text, so it is converted with TRY_CAST before summing."
      - id: district_count
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [number of districts, district total, distinct districts]
        desc: "Number of distinct districts in the selected scope."
      - id: total_cities
        expr: "SUM(A9)"
        synonyms: [city count, cities in districts, number of cities]
        desc: "Sum of the number of cities located within the districts."
      - id: total_municipalities
        expr: "SUM(A8) + SUM(CAST(A7 AS INTEGER)) + SUM(CAST(A6 AS INTEGER)) + SUM(CAST(A5 AS INTEGER))"
        synonyms: [municipality count, total towns, municipal units]
        desc: "Sum of municipalities across all four population size bands (over 10,000, 2,000 to 9,999, 500 to 1,999, and under 500 inhabitants)."
      - id: municipalities_over_10k
        expr: "SUM(A8)"
        synonyms: [large municipalities, municipalities above 10000]
        desc: "Count of municipalities with more than 10,000 inhabitants."
      - id: municipalities_2k_to_9_9k
        expr: "SUM(CAST(A7 AS INTEGER))"
        synonyms: [mid-size municipalities, small town count]
        desc: "Count of municipalities with 2,000 to 9,999 inhabitants. Converted from text with TRY_CAST."
      - id: municipalities_500_to_1_9k
        expr: "SUM(CAST(A6 AS INTEGER))"
        synonyms: [village count, small municipalities]
        desc: "Count of municipalities with 500 to 1,999 inhabitants. Converted from text with TRY_CAST."
      - id: municipalities_under_500
        expr: "SUM(CAST(A5 AS INTEGER))"
        synonyms: [micro municipalities, very small municipalities]
        desc: "Count of municipalities with fewer than 500 inhabitants. Converted from text with TRY_CAST."
      - id: avg_salary
        expr: "AVG(CAST(A11 AS REAL))"
        synonyms: [mean salary, average income, avg wage]
        desc: "Average of the average resident salary across districts, in local currency."
      - id: avg_unemployment_rate_year1
        expr: "AVG(A12)"
        synonyms: [unemployment rate first year, baseline unemployment]
        desc: "Average unemployment rate across districts for the first reference year."
      - id: avg_unemployment_rate_year2
        expr: "AVG(A13)"
        synonyms: [unemployment rate second year, current unemployment]
        desc: "Average unemployment rate across districts for the second reference year."
      - id: unemployment_rate_change
        expr: "AVG(A13) - AVG(A12)"
        synonyms: [unemployment delta, unemployment trend]
        desc: "Change in average unemployment rate from year 1 to year 2. Positive values indicate rising unemployment."
      - id: total_crimes_year1
        expr: "SUM(A15)"
        synonyms: [crime count year 1, baseline crimes]
        desc: "Total crimes recorded across districts for the first reference year."
      - id: total_crimes_year2
        expr: "SUM(A16)"
        synonyms: [crime count year 2, current crimes]
        desc: "Total crimes recorded across districts for the second reference year."
      - id: crime_change_pct
        expr: "(SUM(A16) - SUM(A15)) * 100.0 / NULLIF(SUM(A15), 0)"
        synonyms: [crime growth rate, crime trend percent, year over year crime change]
        desc: "Percentage change in total crimes from year 1 to year 2. Positive values indicate an increase."
      - id: crimes_per_1000_inhabitants
        expr: "SUM(A16) * 1000.0 / NULLIF(SUM(CAST(A4 AS INTEGER)), 0)"
        synonyms: [crime rate, crimes per thousand residents, crime intensity]
        desc: "Year 2 crimes normalized per 1,000 inhabitants."
      - id: avg_entrepreneurs_per_1000
        expr: "AVG(CAST(A14 AS REAL))"
        synonyms: [entrepreneur density, business owner rate, entrepreneurship rate]
        desc: "Average number of entrepreneurs per 1,000 inhabitants across districts."
      - id: avg_urban_share
        expr: "AVG(A10)"
        synonyms: [urbanization rate, urban share, percent urban]
        desc: "Average share of inhabitants living in urban areas across districts."
      - id: inhabitants_per_city
        expr: "SUM(CAST(A4 AS INTEGER)) * 1.0 / NULLIF(SUM(A9), 0)"
        synonyms: [city size, average city population, population density per city]
        desc: "Average number of inhabitants per city across the selected scope."
    dimensions:
      - id: A3
        type: physical
        column: "A3"
        column_in_sql: "A3"
        synonyms: [geographic region, territory, zone]
        role: SliceKey
      - id: district_id
        type: physical
        column: "district_id"
        column_in_sql: "district_id"
        synonyms: [district key, district code]
        role: MeasureCandidate
      - id: district_name
        type: derived
        logic: "A2"
        synonyms: [district, locality, area name, administrative area]
        role: SliceKey
      - id: region
        type: derived
        logic: "A3"
        synonyms: [geographic region, area, state, province]
        role: SliceKey
      - id: population_size_band
        type: derived
        logic: "CASE WHEN CAST(A4 AS INTEGER) IS NULL THEN 'Unknown' WHEN CAST(A4 AS INTEGER) < 50000 THEN 'Small' WHEN CAST(A4 AS INTEGER) < 200000 THEN 'Medium' ELSE 'Large' END"
        synonyms: [district size, population tier, population category]
        role: SliceKey
      - id: urbanization_band
        type: derived
        logic: "CASE WHEN A10 IS NULL THEN 'Unknown' WHEN A10 < 50 THEN 'Predominantly Rural' WHEN A10 < 80 THEN 'Mixed' ELSE 'Predominantly Urban' END"
        synonyms: [urban rural class, urbanization level, settlement type]
        role: SliceKey
      - id: unemployment_level_band
        type: derived
        logic: "CASE WHEN A13 IS NULL THEN 'Unknown' WHEN A13 < 5 THEN 'Low' WHEN A13 < 10 THEN 'Moderate' ELSE 'High' END"
        synonyms: [unemployment tier, jobless rate band, labor market risk band]
        role: SliceKey
      - id: salary_band
        type: derived
        logic: "CASE WHEN A11 IS NULL THEN 'Unknown' WHEN A11 < 10000 THEN 'Low Income' WHEN A11 < 15000 THEN 'Middle Income' ELSE 'High Income' END"
        synonyms: [income band, salary tier, wage level]
        role: SliceKey
      - id: crime_trend
        type: derived
        logic: "CASE WHEN A15 IS NULL OR A16 IS NULL THEN 'Unknown' WHEN A16 > A15 THEN 'Increasing' WHEN A16 < A15 THEN 'Decreasing' ELSE 'Stable' END"
        synonyms: [crime direction, crime movement, crime change category]
        role: SliceKey
      - id: entrepreneurship_level_band
        type: derived
        logic: "CASE WHEN A14 IS NULL THEN 'Unknown' WHEN A14 < 50 THEN 'Low' WHEN A14 < 100 THEN 'Medium' ELSE 'High' END"
        synonyms: [entrepreneur density band, business activity level]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - A10 (float) [unit: %]: The share of the district's inhabitants who live in urban areas, likely expressed as a percentage or ratio.
      - A11 (bigint) [unit: CZK]: The average salary earned by residents of the district, likely in local currency.
      - A12 (float) [unit: %]: The unemployment rate in the district for the first reference year, likely expressed as a percentage.
      - A13 (float) [unit: %]: The unemployment rate in the district for the second reference year, likely expressed as a percentage.
      - A14 (bigint) [unit: per 1000]: The number of entrepreneurs per 1,000 inhabitants in the district.
      - A15 (bigint): The number of crimes recorded in the district for the first reference year.
      - A16 (bigint): The number of crimes recorded in the district for the second reference year.
      - A2 (nvarchar): The name of the district, likely identifying the locality or administrative area it covers.
      - A3 (nvarchar): The broader geographic region to which the district belongs.
        values: 'south Moravia' (14) = South Moravia region (Jihomoravský kraj), southeastern Czech Republic; 'central Bohemia' (12) = Central Bohemia region (Středočeský kraj), surrounding Prague; 'east Bohemia' (11) = East Bohemia region (Východočeský kraj), northeastern Czech Republic; 'north Moravia' (11) = North Moravia region, northeastern Czech Republic; 'north Bohemia' (10) = North Bohemia region (Ústí nad Labem area), northern Czech Republic; 'west Bohemia' (10) = West Bohemia region (Plzeň area), western Czech Republic; 'south Bohemia' (8) = South Bohemia region (České Budějovice area), southern Czech Republic; 'Prague' (1) = Prague, the Czech capital city district
      - A4 (nvarchar): The total number of inhabitants in the district. Stored as text, so it should be cast to a numeric type before aggregation.
      - A5 (nvarchar): The count of municipalities in the district with fewer than 500 inhabitants. Stored as text, so it should be cast to a numeric type before aggregation.
      - A6 (nvarchar): The count of municipalities in the district with between 500 and 1,999 inhabitants. Stored as text, so it should be cast to a numeric type before aggregation.
      - A7 (nvarchar): The count of municipalities in the district with between 2,000 and 9,999 inhabitants. Stored as text, so it should be cast to a numeric type before aggregation.
        values: '4' (12) = Four municipalities with 2,000 to 9,999 inhabitants; '6' (11) = Six municipalities with 2,000 to 9,999 inhabitants; '7' (10) = Seven municipalities with 2,000 to 9,999 inhabitants; '5' (9) = Five municipalities with 2,000 to 9,999 inhabitants; '10' (5) = Ten municipalities with 2,000 to 9,999 inhabitants; '3' (5) = Three municipalities with 2,000 to 9,999 inhabitants; '8' (5) = Eight municipalities with 2,000 to 9,999 inhabitants; '0' (4) = No municipalities with 2,000 to 9,999 inhabitants; '2' (3) = Two municipalities with 2,000 to 9,999 inhabitants; '1' (3) = One municipality with 2,000 to 9,999 inhabitants; '13' (2) = Thirteen municipalities with 2,000 to 9,999 inhabitants; '12' (2) = Twelve municipalities with 2,000 to 9,999 inhabitants; '18' (2) = Eighteen municipalities with 2,000 to 9,999 inhabitants; '9' (1) = Nine municipalities with 2,000 to 9,999 inhabitants; '20' (1) = Twenty municipalities with 2,000 to 9,999 inhabitants; '14' (1) = Fourteen municipalities with 2,000 to 9,999 inhabitants; '11' (1) = Eleven municipalities with 2,000 to 9,999 inhabitants
      - A8 (bigint): The count of municipalities in the district with more than 10,000 inhabitants.
        values: '1' (34) = One municipality above 10,000 inhabitants; '2' (23) = Two municipalities above 10,000 inhabitants; '3' (12) = Three municipalities above 10,000 inhabitants; '0' (4) = No municipalities above 10,000 inhabitants; '4' (3) = Four municipalities above 10,000 inhabitants; '5' (1) = Five municipalities above 10,000 inhabitants
      - A9 (bigint): The total number of cities located within the district.
        values: '6' (14) = Six cities located within the district; '4' (12) = Four cities located within the district; '7' (11) = Seven cities located within the district; '5' (10) = Five cities located within the district; '10' (7) = Ten cities located within the district; '9' (7) = Nine cities located within the district; '8' (7) = Eight cities located within the district; '1' (4) = One city located within the district; '11' (2) = Eleven cities located within the district; '3' (2) = Three cities located within the district; '2' (1) = Two cities located within the district
      - district_id (bigint): The unique identifier for a district.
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
        synonyms: [monthly payment, installment amount, repayment amount]
        desc: "The scheduled periodic repayment amount due on the loan."
      - id: duration
        expr: "AVG(duration)"
        synonyms: [loan term, term length, loan period]
        desc: "The total term length of the loan, typically measured in months."
      - id: amount
        expr: "SUM(amount)"
        synonyms: [loan amount, principal, loan principal]
        desc: "The total principal amount of money lent to the borrower under the loan."
      - id: loan_count
        expr: "COUNT(DISTINCT loan_id)"
        synonyms: [number of loans, loan volume, total loans]
        desc: "Number of distinct loan records."
      - id: total_loan_amount
        expr: "SUM(amount)"
        synonyms: [total principal, total credit exposure, total loaned, loan volume amount]
        desc: "Sum of principal amounts lent across all loans."
      - id: average_loan_amount
        expr: "AVG(CAST(amount AS REAL(18, 2)))"
        synonyms: [avg loan size, mean loan amount, average principal]
        desc: "Average principal amount per loan."
      - id: max_loan_amount
        expr: "MAX(amount)"
        synonyms: [largest loan, peak loan amount]
        desc: "Largest principal amount lent on a single loan."
      - id: min_loan_amount
        expr: "MIN(amount)"
        synonyms: [smallest loan, lowest loan amount]
        desc: "Smallest principal amount lent on a single loan."
      - id: total_scheduled_payments
        expr: "SUM(payments)"
        synonyms: [total periodic payments, total installments, scheduled repayments]
        desc: "Sum of scheduled periodic repayment amounts across loans."
      - id: average_monthly_payment
        expr: "AVG(payments)"
        synonyms: [avg payment, average installment, mean payment]
        desc: "Average scheduled periodic repayment amount per loan."
      - id: average_loan_duration_months
        expr: "AVG(CAST(duration AS REAL(10, 2)))"
        synonyms: [avg term, average term length, mean duration]
        desc: "Average total term length of loans in months."
      - id: payment_to_principal_ratio
        expr: "SUM(payments) / NULLIF(SUM(amount), 0)"
        synonyms: [repayment ratio, payment burden, payment to loan ratio]
        desc: "Total scheduled payments divided by total principal lent, indicating the repayment burden relative to loan size."
      - id: distinct_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [borrower accounts, accounts with loans, unique accounts]
        desc: "Number of distinct bank accounts that hold at least one loan."
      - id: problem_loan_count
        expr: "SUM(CASE WHEN status IN ('B', 'D') THEN 1 ELSE 0 END)"
        synonyms: [defaulted loans, loans in default, delinquent loan count, bad loan count]
        desc: "Number of loans whose status indicates non-payment or client debt (status codes B and D under the assumed Berka-style coding)."
      - id: problem_loan_rate
        expr: "CAST(SUM(CASE WHEN status IN ('B', 'D') THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT loan_id), 0)"
        synonyms: [default rate, delinquency rate, non-performing loan rate, NPL ratio]
        desc: "Share of loans in problem status (codes B and D under the assumed coding) out of all loans."
      - id: problem_loan_amount
        expr: "SUM(CASE WHEN status IN ('B', 'D') THEN amount ELSE 0 END)"
        synonyms: [defaulted exposure, bad debt amount, at-risk principal]
        desc: "Total principal amount tied up in loans whose status indicates non-payment or client debt (codes B and D)."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [loan status, contract status, account state]
        role: SliceKey
      - id: loan_status
        type: derived
        logic: "status"
        synonyms: [contract status, loan state, status code]
        role: SliceKey
      - id: loan_status_group
        type: derived
        logic: "CASE WHEN status IN ('A', 'C') THEN 'Good Standing' WHEN status IN ('B', 'D') THEN 'Problem' ELSE 'Unknown' END"
        synonyms: [status category, performance group, credit quality]
        role: SliceKey
      - id: loan_grant_date
        type: derived
        logic: "STR_TO_DATE(\"date\", 'yymmdd')"
        synonyms: [origination date, grant date, booking date, start date]
        role: TimeIndex
      - id: loan_grant_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(\"date\", 'yymmdd')))"
        synonyms: [origination year, vintage year, year granted]
        role: MeasureCandidate
      - id: loan_grant_quarter
        type: derived
        logic: "CAST(YEAR(DATE(STR_TO_DATE(\"date\", 'yymmdd'))) AS TEXT(4)) + '-Q' + CAST(EXTRACT(quarter FROM STR_TO_DATE(\"date\", 'yymmdd')) AS TEXT(1))"
        synonyms: [origination quarter, vintage quarter, quarter granted]
        role: SliceKey
      - id: loan_grant_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(\"date\", 'yymmdd'))"
        synonyms: [origination month, vintage month, month granted]
        role: SliceKey
      - id: loan_amount_band
        type: derived
        logic: "CASE WHEN amount < 100000 THEN 'Small (<100K)' WHEN amount < 250000 THEN 'Medium (100K-250K)' WHEN amount < 500000 THEN 'Large (250K-500K)' ELSE 'Very Large (500K+)' END"
        synonyms: [loan size band, principal band, loan size tier]
        role: SliceKey
      - id: loan_duration_band
        type: derived
        logic: "CASE WHEN duration <= 12 THEN 'Short (<=12 months)' WHEN duration <= 36 THEN 'Medium (13-36 months)' WHEN duration <= 60 THEN 'Long (37-60 months)' ELSE 'Extended (60+ months)' END"
        synonyms: [term band, maturity bucket, duration group]
        role: SliceKey
      - id: payment_band
        type: derived
        logic: "CASE WHEN payments < 1000 THEN 'Low (<1K)' WHEN payments < 3000 THEN 'Medium (1K-3K)' WHEN payments < 6000 THEN 'High (3K-6K)' ELSE 'Very High (6K+)' END"
        synonyms: [installment band, payment tier, repayment band]
        role: SliceKey
      - id: loan_id
        type: physical
        column: "loan_id"
        column_in_sql: "loan_id"
        synonyms: [loan number, loan account number, loan reference]
        role: MeasureCandidate
      - id: account_id
        type: physical
        column: "account_id"
        column_in_sql: "account_id"
        synonyms: [customer account, account number, bank account ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account_id (bigint): The unique identifier for the bank account associated with the loan.
      - amount (bigint): The total principal amount of money lent to the borrower under the loan.
      - date (nvarchar): The date on which the loan was granted or the associated record was created, stored as text.
      - duration (bigint) [unit: months]: The total term length of the loan, typically measured in months.
        values: '60' (145) = Loan term of 60 months (five years); '48' (138) = Loan term of 48 months (four years); '24' (138) = Loan term of 24 months (two years); '12' (131) = Loan term of 12 months (one year); '36' (130) = Loan term of 36 months (three years)
      - loan_id (bigint): The unique identifier for an individual loan record.
      - payments (float): The scheduled periodic repayment amount due on the loan.
      - status (nvarchar): The current state of the loan contract, such as active, finished, or in default.
        values: 'C' (403) = Running contract, payments up to date; 'A' (203) = Finished contract, fully repaid without problems; 'D' (45) = Running contract, client in debt; 'B' (31) = Finished contract, loan not repaid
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
        synonyms: [transaction amount, payment value, transaction value]
        desc: "The monetary value of a transaction, typically in the bank's base currency."
      - id: total_order_amount
        expr: "SUM(amount)"
        synonyms: [total amount, order value total, total order value, sum of amount]
        desc: "Sum of the monetary amount across all orders."
      - id: average_order_amount
        expr: "AVG(amount)"
        synonyms: [average order value, mean order amount, avg order value, average amount]
        desc: "Average monetary amount per order, ignoring null amounts."
      - id: min_order_amount
        expr: "MIN(amount)"
        synonyms: [smallest order, lowest order amount, min order value]
        desc: "Smallest monetary amount among orders."
      - id: max_order_amount
        expr: "MAX(amount)"
        synonyms: [largest order, highest order amount, max order value]
        desc: "Largest monetary amount among orders."
      - id: order_count
        expr: "COUNT(*)"
        synonyms: [number of orders, total orders, order volume, row count]
        desc: "Number of order rows recorded."
      - id: distinct_order_count
        expr: "COUNT(DISTINCT order_id)"
        synonyms: [unique orders, distinct orders, order id count]
        desc: "Number of unique order identifiers."
      - id: distinct_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [unique accounts, active accounts, account count, distinct customers]
        desc: "Number of unique internal accounts associated with orders."
      - id: distinct_counterparty_account_count
        expr: "COUNT(DISTINCT account_to)"
        synonyms: [unique receiving accounts, distinct payee accounts, counterparty count]
        desc: "Number of unique counterparty (receiving) accounts across orders."
    dimensions:
      - id: k_symbol
        type: physical
        column: "k_symbol"
        column_in_sql: "k_symbol"
        synonyms: [transaction symbol, payment category code, transaction purpose code]
        role: SliceKey
      - id: bank_to
        type: physical
        column: "bank_to"
        column_in_sql: "bank_to"
        synonyms: [beneficiary bank, receiving bank, destination bank code]
        role: SliceKey
      - id: k_symbol_category
        type: derived
        logic: "CASE WHEN k_symbol = 'POJISTNE' THEN 'Insurance Payment' WHEN k_symbol = 'SIPO' THEN 'Household' WHEN k_symbol = 'UVER' THEN 'Loan Payment' WHEN k_symbol = 'LEASING' THEN 'Leasing' WHEN k_symbol = 'UROK' THEN 'Interest Credited' WHEN k_symbol = 'SANKC. UROK' THEN 'Sanction Interest' WHEN k_symbol = 'DUCHOD' THEN 'Pension' ELSE 'Other' END"
        synonyms: [purpose category, order purpose, payment purpose, transaction purpose group]
        role: SliceKey
      - id: amount_band
        type: derived
        logic: "CASE WHEN amount IS NULL THEN 'Unknown' WHEN amount < 1000 THEN 'Under 1K' WHEN amount < 5000 THEN '1K to 5K' WHEN amount < 10000 THEN '5K to 10K' ELSE '10K and Above' END"
        synonyms: [order value band, amount range, order size category, value tier]
        role: SliceKey
      - id: has_counterparty_account
        type: derived
        logic: "CASE WHEN account_to IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [counterparty recorded, payee account present, has payee]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account_id (bigint): The unique internal identifier of the bank account associated with a transaction or order.
      - account_to (bigint): The account number of the counterparty receiving funds in a transaction.
      - amount (float): The monetary value of a transaction, typically in the bank's base currency.
      - bank_to (nvarchar): The code of the bank holding the counterparty account that receives a transaction.
        values: 'QR' (531); 'YZ' (521); 'AB' (519); 'WX' (515); 'ST' (511); 'KL' (500); 'UV' (499); 'IJ' (496); 'GH' (487); 'OP' (485); 'EF' (483); 'MN' (466); 'CD' (458)
      - k_symbol (nvarchar): A code classifying the purpose or category of a bank transaction, such as insurance payment, sanction interest, or household expense.
        values: 'SIPO' (3,502) = Household expense payment (Czech 'domácnost'); 'UVER' (717) = Loan payment (Czech 'úvěr'); 'POJISTNE' (532) = Insurance payment (Czech 'pojistné'); 'LEASING' (341) = Leasing payment
      - order_id (bigint): The unique identifier for a standing (permanent) payment order linked to an account.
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
        synonyms: [account balance, running balance, closing balance]
        desc: "The account balance recorded after the transaction was processed."
      - id: amount
        expr: "SUM(amount)"
        synonyms: [transaction amount, transaction value, payment amount]
        desc: "The monetary value of the transaction."
      - id: transaction_count
        expr: "COUNT(trans_id)"
        synonyms: [number of transactions, transaction volume, txn count]
        desc: "Number of individual banking transactions."
      - id: total_transaction_amount
        expr: "SUM(ABS(amount))"
        synonyms: [total volume, gross transaction value, total transacted]
        desc: "Sum of the absolute monetary value of all transactions, regardless of direction."
      - id: average_transaction_amount
        expr: "AVG(CAST(amount AS REAL(18, 2)))"
        synonyms: [average transaction value, avg txn value, mean transaction size]
        desc: "Average monetary value per transaction."
      - id: total_deposits
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN amount ELSE 0 END)"
        synonyms: [total credits, money in, total inflows, deposit volume]
        desc: "Sum of amounts credited to accounts (transaction type PRIJEM)."
      - id: total_withdrawals
        expr: "SUM(CASE WHEN type IN ('VYDAJ', 'VYBER') THEN ABS(amount) ELSE 0 END)"
        synonyms: [total debits, money out, total outflows, withdrawal volume]
        desc: "Sum of amounts withdrawn from accounts (transaction types VYDAJ and VYBER)."
      - id: net_cash_flow
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN ABS(amount) WHEN type IN ('VYDAJ', 'VYBER') THEN -ABS(amount) ELSE 0 END)"
        synonyms: [net flow, net cash position, net inflow, cash flow balance]
        desc: "Deposits minus withdrawals; positive values indicate net inflow to accounts."
      - id: deposit_share_pct
        expr: "100.0 * SUM(CASE WHEN type = 'PRIJEM' THEN ABS(amount) ELSE 0 END) / NULLIF(SUM(ABS(amount)), 0)"
        synonyms: [deposit percentage, credit mix, inflow share]
        desc: "Deposits as a percentage of total transaction amount, showing the deposit-versus-withdrawal mix."
      - id: withdrawal_share_pct
        expr: "100.0 * SUM(CASE WHEN type IN ('VYDAJ', 'VYBER') THEN ABS(amount) ELSE 0 END) / NULLIF(SUM(ABS(amount)), 0)"
        synonyms: [debit percentage, outflow share, withdrawal mix]
        desc: "Withdrawals as a percentage of total transaction amount, showing the withdrawal side of the deposit-versus-withdrawal mix."
      - id: average_balance
        expr: "AVG(CAST(balance AS REAL(18, 2)))"
        synonyms: [avg balance, mean balance, average account value]
        desc: "Average account balance recorded after transactions were processed."
      - id: max_balance
        expr: "MAX(balance)"
        synonyms: [peak balance, highest balance]
        desc: "Highest account balance recorded across transactions."
      - id: active_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [active customers, distinct accounts, accounts with activity]
        desc: "Number of distinct accounts with at least one transaction in the selected context."
      - id: avg_transactions_per_account
        expr: "CAST(COUNT(trans_id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [transactions per customer, activity intensity, avg txn per account]
        desc: "Average number of transactions per active account."
      - id: largest_transaction_amount
        expr: "MAX(ABS(amount))"
        synonyms: [max transaction, peak transaction, largest txn]
        desc: "Largest absolute transaction amount in the selected context, useful for risk review."
    dimensions:
      - id: bank
        type: physical
        column: "bank"
        column_in_sql: "bank"
        synonyms: [bank code, bank identifier, financial institution]
        role: SliceKey
      - id: operation
        type: physical
        column: "operation"
        column_in_sql: "operation"
        synonyms: [operation mode, transaction method, payment channel]
        role: SliceKey
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [transaction type, credit debit flag, movement type]
        role: SliceKey
      - id: transaction_direction
        type: derived
        logic: "CASE WHEN type = 'PRIJEM' THEN 'Credit' WHEN type IN ('VYDAJ', 'VYBER') THEN 'Debit' ELSE 'Unknown' END"
        synonyms: [cash flow direction, credit or debit, money in or out, transaction side]
        role: SliceKey
      - id: transaction_type_label
        type: derived
        logic: "CASE WHEN type = 'PRIJEM' THEN 'Credit (Deposit)' WHEN type = 'VYDAJ' THEN 'Withdrawal' WHEN type = 'VYBER' THEN 'Cash Withdrawal' ELSE COALESCE(type, 'Unknown') END"
        synonyms: [type, txn type, direction detail]
        role: SliceKey
      - id: operation_channel
        type: derived
        logic: "CASE WHEN operation = 'VKLAD' THEN 'Cash Deposit' WHEN operation = 'VYBER' THEN 'Cash Withdrawal' WHEN operation = 'VYBER KARTOU' THEN 'Credit Card Withdrawal' WHEN operation = 'PREVOD Z UCTU' THEN 'Transfer From Bank' WHEN operation = 'PREVOD NA UCET' THEN 'Transfer To Bank' ELSE COALESCE(operation, 'Unknown') END"
        synonyms: [channel, payment method, transaction method, operation type]
        role: SliceKey
      - id: transaction_purpose
        type: derived
        logic: "CASE WHEN k_symbol = 'SIPO' THEN 'Household' WHEN k_symbol = 'UROK' THEN 'Interest Credited' WHEN k_symbol = 'DUCHOD' THEN 'Old-Age Pension' WHEN k_symbol = 'SLUZBY' THEN 'Statement Payment' WHEN k_symbol = 'POJISTNE' THEN 'Insurance Payment' WHEN k_symbol = 'UVER' THEN 'Loan Payment' ELSE 'Other / Unspecified' END"
        synonyms: [purpose, category, transaction category, k symbol]
        role: SliceKey
      - id: bank_code
        type: derived
        logic: "COALESCE(bank, 'Unknown')"
        synonyms: [bank, bank name, institution code]
        role: SliceKey
      - id: transaction_date
        type: derived
        logic: "STR_TO_DATE('19' + \"date\", '%Y%m%d')"
        synonyms: [date, posting date, txn date, activity date]
        role: TimeIndex
      - id: transaction_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE('19' + \"date\", '%Y%m%d')))"
        synonyms: [year, fiscal year, calendar year]
        role: MeasureCandidate
      - id: transaction_year_month
        type: derived
        logic: "CAST(STRFTIME('%Y-%m-%d %H:%M:%S', STR_TO_DATE('19' + \"date\", '%Y%m%d')) AS TEXT(7))"
        synonyms: [month, year month, period, monthly period]
        role: SliceKey
      - id: transaction_quarter
        type: derived
        logic: "CAST(YEAR(DATE(STR_TO_DATE('19' + \"date\", '%Y%m%d'))) AS TEXT(4)) + '-Q' + CAST(EXTRACT(quarter FROM STR_TO_DATE('19' + \"date\", '%Y%m%d')) AS TEXT(1))"
        synonyms: [quarter, qtr, year quarter]
        role: SliceKey
      - id: account_id
        type: physical
        column: "account_id"
        column_in_sql: "account_id"
        synonyms: [system account key, internal account id, account key]
        role: MeasureCandidate
      - id: account_number
        type: derived
        logic: "account"
        synonyms: [bank account number, account no, customer account]
        role: MeasureCandidate
      - id: transaction_id
        type: derived
        logic: "trans_id"
        synonyms: [txn id, transaction key, transaction number]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account (bigint): The account number associated with the banking transaction or balance record.
      - account_id (bigint): The internal system key uniquely identifying an account record.
      - amount (bigint): The monetary value of the transaction.
      - balance (bigint): The account balance recorded after the transaction was processed.
      - bank (nvarchar): The code identifying the bank that holds the account or processed the transaction.
        values: 'QR' (22,285); 'AB' (21,720); 'ST' (21,711); 'YZ' (21,582); 'GH' (21,499); 'EF' (21,293); 'KL' (21,234); 'UV' (21,167); 'OP' (21,094); 'IJ' (20,525); 'WX' (20,178); 'MN' (19,623); 'CD' (19,597)
      - date (nvarchar): The calendar date on which the transaction or record occurred, stored as text.
      - k_symbol (nvarchar): The classification code describing the purpose or category of a transaction, such as insurance payment, interest, or household expense.
        values: 'UROK' (183,114) = Interest credited to the account; 'SLUZBY' (155,832) = Payment for statement or bank service fees; 'SIPO' (118,065) = Household expense payment; ' ' (53,433) = No classification recorded; 'DUCHOD' (30,338) = Pension payment received; 'POJISTNE' (18,500) = Insurance payment; 'UVER' (13,580) = Loan repayment; 'SANKC. UROK' (1,577) = Penalty interest charged
      - operation (nvarchar): The method or channel used to execute the transaction, such as cash deposit, credit card withdrawal, or bank transfer.
        values: 'VYBER' (434,918) = Cash withdrawal at teller or ATM; 'PREVOD NA UCET' (208,283) = Transfer out to another account; 'VKLAD' (156,743) = Cash deposit into account; 'PREVOD Z UCTU' (65,226) = Transfer in from another account; 'VYBER KARTOU' (8,036) = Credit card cash withdrawal
      - trans_id (bigint): The unique identifier for an individual banking transaction.
      - type (nvarchar): The direction of the transaction, indicating whether funds were credited to or withdrawn from the account.
        values: 'VYDAJ' (634,571) = Debit: funds withdrawn or spent from account; 'PRIJEM' (405,083) = Credit: funds received into account; 'VYBER' (16,666) = Withdrawal: cash taken out of account
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON trans.account_id = disp.account_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON trans.account_id = account.account_id"
        cardinality: many_to_one
