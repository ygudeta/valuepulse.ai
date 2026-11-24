semantic_models:
  - table_name: account
    name: "Financial Account Register"
    type: Physical Table
    measures:
      - id: total_accounts
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [account count, number of accounts, active accounts, account total]
        desc: "Count of distinct account records in the table."
      - id: monthly_statement_accounts
        expr: "SUM(CASE WHEN frequency = 'POPLATEK MESICNE' THEN 1 ELSE 0 END)"
        synonyms: [monthly statement count, monthly fee accounts, monthly accounts]
        desc: "Count of accounts whose statements are issued monthly (frequency 'POPLATEK MESICNE')."
      - id: weekly_statement_accounts
        expr: "SUM(CASE WHEN frequency = 'POPLATEK TYDNE' THEN 1 ELSE 0 END)"
        synonyms: [weekly statement count, weekly fee accounts, weekly accounts]
        desc: "Count of accounts whose statements are issued weekly (frequency 'POPLATEK TYDNE')."
      - id: per_transaction_statement_accounts
        expr: "SUM(CASE WHEN frequency = 'POPLATEK PO OBRATU' THEN 1 ELSE 0 END)"
        synonyms: [after-transaction statement accounts, transaction statement count, after turnover accounts]
        desc: "Count of accounts whose statements are issued after each transaction (frequency 'POPLATEK PO OBRATU')."
      - id: monthly_statement_share
        expr: "CAST(SUM(CASE WHEN frequency = 'POPLATEK MESICNE' THEN 1.0 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [monthly statement percentage, share of monthly accounts, monthly mix]
        desc: "Proportion of accounts with monthly statement issuance out of all accounts."
      - id: districts_with_accounts
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [active districts, district count, number of districts]
        desc: "Count of distinct districts that hold at least one account."
      - id: avg_accounts_per_district
        expr: "COUNT(DISTINCT account_id) * 1.0 / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [accounts per district, district density, average district accounts]
        desc: "Average number of accounts held per district that has accounts."
      - id: earliest_account_date
        expr: "MIN(DATE(date))"
        synonyms: [first account date, earliest open date, minimum account date]
        desc: "Earliest account date in the selected set, parsed from the text date column."
      - id: latest_account_date
        expr: "MAX(DATE(date))"
        synonyms: [most recent account date, latest open date, maximum account date]
        desc: "Latest account date in the selected set, parsed from the text date column."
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
        synonyms: [account number, account key, account identifier]
        role: MeasureCandidate
      - id: district_id
        type: physical
        column: "district_id"
        column_in_sql: "district_id"
        synonyms: [district, district code, branch district]
        role: MeasureCandidate
      - id: statement_frequency
        type: derived
        logic: "CASE WHEN frequency = 'POPLATEK MESICNE' THEN 'Monthly' WHEN frequency = 'POPLATEK TYDNE' THEN 'Weekly' WHEN frequency = 'POPLATEK PO OBRATU' THEN 'After Transaction' ELSE 'Other' END"
        synonyms: [statement type, statement issuance, statement cycle, frequency]
        role: SliceKey
      - id: account_open_date
        type: derived
        logic: "DATE(date)"
        synonyms: [account date, open date, creation date]
        role: TimeIndex
      - id: account_open_year
        type: derived
        logic: "YEAR(DATE(DATE(date)))"
        synonyms: [open year, account year, vintage year]
        role: MeasureCandidate
      - id: account_open_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(DATE(date))), '-Q', EXTRACT(quarter FROM DATE(date)))"
        synonyms: [open quarter, account quarter, vintage quarter]
        role: SliceKey
      - id: account_vintage_band
        type: derived
        logic: "CASE WHEN YEAR(DATE(DATE(date))) <= 1994 THEN '1993-1994' WHEN YEAR(DATE(DATE(date))) <= 1996 THEN '1995-1996' ELSE '1997' END"
        synonyms: [vintage group, cohort band, account age group, opening period]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account_id (bigint): The unique identifier for a bank account.
        observed: 4,500 rows, 0% empty, 4,500 distinct
      - date (nvarchar): The date associated with the account record, stored as a text value.
        observed: 4,500 rows, 0% empty, 1,535 distinct, range 1993-01-01 .. 1997-12-29, format YYYY-MM-DD
      - district_id (bigint): The unique identifier of the geographic district where the account is held.
        observed: 4,500 rows, 0% empty, 77 distinct, range 1 .. 77
      - frequency (nvarchar): The statement issuance frequency for the account, such as monthly or after each transaction.
        observed: 4,500 rows, 0% empty, 3 distinct, range POPLATEK MESICNE .. POPLATEK TYDNE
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
        expr: "COUNT(DISTINCT card_id)"
        synonyms: [number of cards, total cards, card portfolio size]
        desc: "Number of distinct payment cards."
      - id: disposition_link_count
        expr: "COUNT(DISTINCT disp_id)"
        synonyms: [disposition count, linked account holders, card holder links]
        desc: "Number of distinct client-to-account disposition links that have a card attached."
      - id: classic_card_count
        expr: "COUNT(CASE WHEN type = 'classic' THEN card_id END)"
        synonyms: [standard card count, classic cards]
        desc: "Number of cards in the classic everyday product tier."
      - id: junior_card_count
        expr: "COUNT(CASE WHEN type = 'junior' THEN card_id END)"
        synonyms: [youth card count, junior cards]
        desc: "Number of cards in the youth junior product tier."
      - id: gold_card_count
        expr: "COUNT(CASE WHEN type = 'gold' THEN card_id END)"
        synonyms: [premium card count, gold cards]
        desc: "Number of cards in the premium gold product tier."
      - id: gold_card_share_pct
        expr: "100.0 * COUNT(CASE WHEN type = 'gold' THEN card_id END) / NULLIF(COUNT(card_id), 0)"
        synonyms: [premium card mix, gold penetration]
        desc: "Percentage of all cards that are gold tier."
      - id: junior_card_share_pct
        expr: "100.0 * COUNT(CASE WHEN type = 'junior' THEN card_id END) / NULLIF(COUNT(card_id), 0)"
        synonyms: [youth card mix, junior penetration]
        desc: "Percentage of all cards that are junior youth tier."
      - id: distinct_issue_dates
        expr: "COUNT(DISTINCT DATE(issued))"
        synonyms: [active issuance days, issuance days]
        desc: "Number of distinct calendar dates on which at least one card was issued."
      - id: first_issue_date
        expr: "MIN(DATE(issued))"
        synonyms: [earliest issue date, start of issuance]
        desc: "Earliest card issue date in the selection."
      - id: latest_issue_date
        expr: "MAX(DATE(issued))"
        synonyms: [last issue date, most recent issuance]
        desc: "Most recent card issue date in the selection."
    dimensions:
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [card type, card tier, card category]
        role: SliceKey
      - id: card_product_tier
        type: derived
        logic: "type"
        synonyms: [card type, product tier, card category]
        role: SliceKey
      - id: card_tier_group
        type: derived
        logic: "CASE WHEN type = 'gold' THEN 'Premium' WHEN type = 'junior' THEN 'Youth' WHEN type = 'classic' THEN 'Standard' END"
        synonyms: [tier segment, card segment]
        role: SliceKey
      - id: issue_date
        type: derived
        logic: "DATE(issued)"
        synonyms: [card issue date, issuance date, date issued]
        role: TimeIndex
      - id: issue_year
        type: derived
        logic: "YEAR(DATE(issued))"
        synonyms: [issuance year, year issued, vintage]
        role: MeasureCandidate
      - id: issue_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(issued)), '-Q', EXTRACT(QUARTER FROM DATE(issued)))"
        synonyms: [issuance quarter, issue year quarter]
        role: SliceKey
      - id: issue_period_bucket
        type: derived
        logic: "CASE WHEN YEAR(DATE(issued)) <= 1995 THEN '1993-1995' WHEN YEAR(DATE(issued)) BETWEEN 1996 AND 1997 THEN '1996-1997' WHEN YEAR(DATE(issued)) = 1998 THEN '1998' END"
        synonyms: [issuance era, vintage period]
        role: SliceKey
      - id: card_id
        type: physical
        column: "card_id"
        column_in_sql: "card_id"
        synonyms: [card number, card key]
        role: MeasureCandidate
      - id: disposition_id
        type: derived
        logic: "disp_id"
        synonyms: [disp id, account disposition key]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - card_id (bigint): The unique identifier for a payment card issued to a customer.
        observed: 892 rows, 0% empty, 892 distinct, range 1 .. 1247
      - disp_id (bigint): The unique identifier linking a client to an account with disposition rights, such as owner or user.
        observed: 892 rows, 0% empty, 892 distinct, range 9 .. 13660
      - issued (nvarchar): The date on which the payment card was issued to the account holder, stored as text.
        observed: 892 rows, 0% empty, 607 distinct, range 1993-11-07 .. 1998-12-29, format YYYY-MM-DD
      - type (nvarchar): The product tier or category of the payment card, such as classic, junior, or gold.
        observed: 892 rows, 0% empty, 3 distinct, range classic .. junior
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
        expr: "COUNT(client_id)"
        synonyms: [client count, number of clients, customer count, client base size]
        desc: "Count of client records in the register."
      - id: active_districts
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [districts with clients, district coverage, distinct districts]
        desc: "Count of distinct geographic districts that have at least one assigned client."
      - id: male_clients
        expr: "SUM(CASE WHEN gender = 'M' THEN 1 ELSE 0 END)"
        synonyms: [male customers, men count, male client count]
        desc: "Count of clients whose gender code is M (Male client)."
      - id: female_clients
        expr: "SUM(CASE WHEN gender = 'F' THEN 1 ELSE 0 END)"
        synonyms: [female customers, women count, female client count]
        desc: "Count of clients whose gender code is F (Female client)."
      - id: male_client_share_pct
        expr: "100.0 * SUM(CASE WHEN gender = 'M' THEN 1 ELSE 0 END) / NULLIF(COUNT(client_id), 0)"
        synonyms: [percent male clients, male mix, male percentage]
        desc: "Percentage of all clients whose gender code is M."
      - id: female_client_share_pct
        expr: "100.0 * SUM(CASE WHEN gender = 'F' THEN 1 ELSE 0 END) / NULLIF(COUNT(client_id), 0)"
        synonyms: [percent female clients, female mix, female percentage]
        desc: "Percentage of all clients whose gender code is F."
      - id: male_to_female_ratio
        expr: "1.0 * SUM(CASE WHEN gender = 'M' THEN 1 ELSE 0 END) / NULLIF(SUM(CASE WHEN gender = 'F' THEN 1 ELSE 0 END), 0)"
        synonyms: [gender ratio, M:F ratio, male female balance]
        desc: "Number of male clients per female client."
      - id: avg_clients_per_district
        expr: "1.0 * COUNT(client_id) / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [clients per district, district density, average district size]
        desc: "Average number of clients assigned to each district that has at least one client."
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
      - id: gender_label
        type: derived
        logic: "CASE WHEN gender = 'M' THEN 'Male' WHEN gender = 'F' THEN 'Female' ELSE 'Unknown' END"
        synonyms: [client gender, sex, gender category]
        role: SliceKey
      - id: district
        type: derived
        logic: "district_id"
        synonyms: [district id, geographic district, region code, district number]
        role: MeasureCandidate
      - id: district_group
        type: derived
        logic: "CASE WHEN district_id BETWEEN 1 AND 19 THEN '01-19' WHEN district_id BETWEEN 20 AND 39 THEN '20-39' WHEN district_id BETWEEN 40 AND 59 THEN '40-59' WHEN district_id BETWEEN 60 AND 77 THEN '60-77' ELSE 'Unknown' END"
        synonyms: [district range, district band, district bucket]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - birth_date (nvarchar): The date on which the client was born, stored as text and used to derive client age.
        observed: 5,369 rows, 0% empty, 4,738 distinct
      - client_id (bigint): The unique identifier assigned to each client in the system.
        observed: 5,369 rows, 0% empty, 5,369 distinct, range 1 .. 13998
      - district_id (bigint): The unique identifier of the geographic district to which a client is assigned.
        observed: 5,369 rows, 0% empty, 77 distinct, range 1 .. 77
      - gender (nvarchar): The self-reported gender identity of the client.
        observed: 5,369 rows, 0% empty, 2 distinct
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
        desc: "Count of all client-to-account disposition records."
      - id: distinct_clients
        expr: "COUNT(DISTINCT client_id)"
        synonyms: [unique clients, client count, customers with accounts]
        desc: "Count of unique clients linked to at least one account through a disposition."
      - id: distinct_accounts
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [unique accounts, account count, active linked accounts]
        desc: "Count of unique bank accounts that have at least one linked client disposition."
      - id: owner_dispositions
        expr: "SUM(CASE WHEN type = 'OWNER' THEN 1 ELSE 0 END)"
        synonyms: [primary owner count, owner links, owners]
        desc: "Count of disposition records where the client is the primary owner of the account."
      - id: disponent_dispositions
        expr: "SUM(CASE WHEN type = 'DISPONENT' THEN 1 ELSE 0 END)"
        synonyms: [authorized user count, delegated access count, authorized disponents]
        desc: "Count of disposition records where the client is an authorized user with delegated access to the account."
      - id: avg_clients_per_account
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [clients per account, customers per account, average account holders]
        desc: "Average number of client dispositions per linked account, calculated as total dispositions divided by distinct accounts."
      - id: account_ownership_coverage
        expr: "COUNT(DISTINCT CASE WHEN type = 'OWNER' THEN account_id END) * 1.0 / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [owner coverage, percent of accounts with owner, ownership rate]
        desc: "Share of distinct accounts that have at least one client recorded as OWNER."
      - id: delegated_access_account_share
        expr: "COUNT(DISTINCT CASE WHEN type = 'DISPONENT' THEN account_id END) * 1.0 / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [share of accounts with authorized users, delegated access rate, accounts with disponents percent]
        desc: "Share of distinct accounts that have at least one DISPONENT (authorized user with delegated access)."
      - id: disponent_disposition_share
        expr: "SUM(CASE WHEN type = 'DISPONENT' THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [percent delegated dispositions, authorized user rate, disponent ratio]
        desc: "Share of all disposition records that are DISPONENT (delegated access) records."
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
        synonyms: [relationship type, account role, client role, access type]
        role: SliceKey
      - id: access_role_label
        type: derived
        logic: "CASE WHEN type = 'OWNER' THEN 'Primary Owner' WHEN type = 'DISPONENT' THEN 'Delegated User' ELSE 'Unknown' END"
        synonyms: [role label, access level, ownership status]
        role: SliceKey
      - id: is_primary_owner
        type: derived
        logic: "CASE WHEN type = 'OWNER' THEN 1 ELSE 0 END"
        synonyms: [owner flag, primary owner indicator, is owner]
        role: MeasureCandidate
      - id: disp_id_range
        type: derived
        logic: "CASE WHEN disp_id BETWEEN 1 AND 4563 THEN '1 - 4563' WHEN disp_id BETWEEN 4564 AND 9127 THEN '4564 - 9127' WHEN disp_id BETWEEN 9128 AND 13690 THEN '9128 - 13690' ELSE 'Unknown' END"
        synonyms: [disposition ID band, record sequence group, disp id bucket]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account_id (bigint): The unique identifier for a bank account.
        observed: 5,369 rows, 0% empty, 4,500 distinct
      - client_id (bigint): The unique identifier for a bank client, linking the client to their accounts and dispositions.
        observed: 5,369 rows, 0% empty, 5,369 distinct
      - disp_id (bigint): The unique identifier for a disposition record that links a client to an account and its access role.
        observed: 5,369 rows, 0% empty, 5,369 distinct, range 1 .. 13690
      - type (nvarchar): The relationship type between a client and an account, such as owner or authorized disponent.
        observed: 5,369 rows, 0% empty, 2 distinct, range DISPONENT .. OWNER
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
      - id: total_crimes_second_year
        expr: "SUM(A16)"
        synonyms: [crime count year 2, crimes recorded later year, second year crime total]
        desc: "Sum of recorded crimes across districts for the second reference year."
      - id: total_crimes_first_year
        expr: "SUM(A15)"
        synonyms: [crime count year 1, crimes recorded earlier year, first year crime total]
        desc: "Sum of recorded crimes across districts for the first reference year."
      - id: crime_change_pct
        expr: "(SUM(A16) - SUM(A15)) * 100.0 / NULLIF(SUM(A15), 0)"
        synonyms: [crime growth rate, year over year crime change, crime trend percent]
        desc: "Percentage change in total recorded crimes from the first reference year to the second reference year."
      - id: crimes_per_1000_inhabitants
        expr: "SUM(A16) * 1000.0 / NULLIF(SUM(CAST(A4 AS INTEGER)), 0)"
        synonyms: [crime rate, crime intensity, crimes per capita thousand]
        desc: "Recorded crimes in the second reference year per 1,000 inhabitants."
      - id: avg_entrepreneurs_per_1000
        expr: "AVG(CAST(A14 AS REAL(18, 2)))"
        synonyms: [entrepreneurship rate, business owner density, entrepreneurs per thousand]
        desc: "Average number of entrepreneurs per 1,000 inhabitants across districts."
      - id: avg_unemployment_rate_second_year
        expr: "AVG(A13)"
        synonyms: [unemployment year 2, jobless rate later year, avg unemployment]
        desc: "Average unemployment rate (%) across districts for the second reference year."
      - id: avg_unemployment_rate_first_year
        expr: "AVG(A12)"
        synonyms: [unemployment year 1, jobless rate earlier year, base year unemployment]
        desc: "Average unemployment rate (%) across districts for the first reference year."
      - id: avg_unemployment_change_pts
        expr: "AVG(A13 - A12)"
        synonyms: [unemployment trend, jobless rate change, unemployment delta]
        desc: "Average change in unemployment rate in percentage points from the first to the second reference year."
      - id: avg_salary
        expr: "AVG(CAST(A11 AS REAL(18, 2)))"
        synonyms: [mean wage, average income, average pay]
        desc: "Average of district average resident salaries, in CZK."
      - id: avg_urban_share_pct
        expr: "AVG(A10)"
        synonyms: [urbanization rate, urban population percent, city dwellers share]
        desc: "Average share (%) of district inhabitants living in urban areas."
      - id: total_inhabitants
        expr: "SUM(CAST(A4 AS INTEGER))"
        synonyms: [population, total population, resident count]
        desc: "Sum of inhabitants across districts."
      - id: avg_inhabitants_per_district
        expr: "AVG(CAST(CAST(A4 AS INTEGER) AS REAL(18, 2)))"
        synonyms: [average population per district, mean district population]
        desc: "Average population per district."
      - id: total_cities
        expr: "SUM(A9)"
        synonyms: [city count, number of cities, urban centers]
        desc: "Sum of cities located within districts."
      - id: total_municipalities_over_10k
        expr: "SUM(A8)"
        synonyms: [large municipalities, municipalities above 10k]
        desc: "Total count of municipalities with more than 10,000 inhabitants."
      - id: total_municipalities_2k_to_9999
        expr: "SUM(CAST(A7 AS INTEGER))"
        synonyms: [mid-size municipalities, towns 2k to 10k]
        desc: "Total count of municipalities with between 2,000 and 9,999 inhabitants."
      - id: total_municipalities_500_to_1999
        expr: "SUM(CAST(A6 AS INTEGER))"
        synonyms: [small municipalities, villages 500 to 2k]
        desc: "Total count of municipalities with between 500 and 1,999 inhabitants."
      - id: total_municipalities_under_500
        expr: "SUM(CAST(A5 AS INTEGER))"
        synonyms: [tiny municipalities, very small villages]
        desc: "Total count of municipalities with fewer than 500 inhabitants."
      - id: total_municipalities
        expr: "SUM(A8) + SUM(CAST(A7 AS INTEGER)) + SUM(CAST(A6 AS INTEGER)) + SUM(CAST(A5 AS INTEGER))"
        synonyms: [municipality count, total localities]
        desc: "Total count of municipalities across all population size bands."
      - id: district_count
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [number of districts, district total]
        desc: "Count of districts."
    dimensions:
      - id: A3
        type: physical
        column: "A3"
        column_in_sql: "A3"
        synonyms: [geographic region, territory, zone]
        role: SliceKey
      - id: region
        type: derived
        logic: "A3"
        synonyms: [state, province, kraj, geographic region]
        role: SliceKey
      - id: district_name
        type: derived
        logic: "A2"
        synonyms: [district, locality, area name]
        role: SliceKey
      - id: district_id
        type: physical
        column: "district_id"
        column_in_sql: "district_id"
        synonyms: [district key, district code]
        role: MeasureCandidate
      - id: prague_flag
        type: derived
        logic: "CASE WHEN A3 = 'Prague' THEN 'Prague' ELSE 'Regional' END"
        synonyms: [capital vs regions, Prague indicator]
        role: SliceKey
      - id: urbanization_band
        type: derived
        logic: "CASE WHEN A10 < 50 THEN 'Under 50%' WHEN A10 < 75 THEN '50% to 74.9%' ELSE '75% and above' END"
        synonyms: [urban share group, urbanization tier, urban category]
        role: SliceKey
      - id: salary_band
        type: derived
        logic: "CASE WHEN A11 < 9000 THEN 'Below 9,000 CZK' WHEN A11 < 11000 THEN '9,000 to 10,999 CZK' ELSE '11,000 CZK and above' END"
        synonyms: [income band, wage tier, salary group]
        role: SliceKey
      - id: unemployment_band_second_year
        type: derived
        logic: "CASE WHEN A13 < 2 THEN 'Under 2%' WHEN A13 < 5 THEN '2% to 4.99%' WHEN A13 < 7.5 THEN '5% to 7.49%' ELSE '7.5% and above' END"
        synonyms: [jobless band, unemployment tier]
        role: SliceKey
      - id: entrepreneurship_band
        type: derived
        logic: "CASE WHEN A14 < 100 THEN 'Under 100' WHEN A14 < 130 THEN '100 to 129' ELSE '130 and above' END"
        synonyms: [business density band, entrepreneur tier]
        role: SliceKey
      - id: crime_trend
        type: derived
        logic: "CASE WHEN A16 > A15 THEN 'Increased' WHEN A16 < A15 THEN 'Decreased' WHEN A16 = A15 THEN 'Unchanged' ELSE 'Unknown' END"
        synonyms: [crime direction, crime change category]
        role: SliceKey
      - id: large_municipality_presence
        type: derived
        logic: "CASE WHEN A8 = 0 THEN 'None' WHEN A8 = 1 THEN 'One' ELSE 'Two or more' END"
        synonyms: [large town presence, municipality over 10k group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - A10 (float) [unit: %]: The share of the district's inhabitants who live in urban areas, likely expressed as a percentage or ratio.
        observed: 77 rows, 0% empty, 70 distinct, range 33.9 .. 100, unit %
      - A11 (bigint) [unit: CZK]: The average salary earned by residents of the district, likely in local currency.
        observed: 77 rows, 0% empty, 76 distinct, range 8110 .. 12541, unit CZK
      - A12 (float) [unit: %]: The unemployment rate in the district for the first reference year, likely expressed as a percentage.
        observed: 77 rows, 1.3% empty, 41 distinct, range 0.2 .. 7.3, unit %
      - A13 (float) [unit: %]: The unemployment rate in the district for the second reference year, likely expressed as a percentage.
        observed: 77 rows, 0% empty, 73 distinct, range 0.43 .. 9.4, unit %
      - A14 (bigint) [unit: per 1000]: The number of entrepreneurs per 1,000 inhabitants in the district.
        observed: 77 rows, 0% empty, 44 distinct, range 81 .. 167, unit per 1000
      - A15 (bigint): The number of crimes recorded in the district for the first reference year.
        observed: 77 rows, 1.3% empty, 75 distinct, range 818 .. 85677
      - A16 (bigint): The number of crimes recorded in the district for the second reference year.
        observed: 77 rows, 0% empty, 76 distinct, range 888 .. 99107
      - A2 (nvarchar): The name of the district, likely identifying the locality or administrative area it covers.
        observed: 77 rows, 0% empty, 77 distinct, range Benesov .. Znojmo
      - A3 (nvarchar): The broader geographic region to which the district belongs.
        observed: 77 rows, 0% empty, 8 distinct, range central Bohemia .. west Bohemia
        values: 'south Moravia' (14) = South Moravia region (Jihomoravský kraj), southeastern Czech Republic; 'central Bohemia' (12) = Central Bohemia region (Středočeský kraj), surrounding Prague; 'east Bohemia' (11) = East Bohemia region (Východočeský kraj), northeastern Czech Republic; 'north Moravia' (11) = North Moravia region, northeastern Czech Republic; 'north Bohemia' (10) = North Bohemia region (Ústí nad Labem area), northern Czech Republic; 'west Bohemia' (10) = West Bohemia region (Plzeň area), western Czech Republic; 'south Bohemia' (8) = South Bohemia region (České Budějovice area), southern Czech Republic; 'Prague' (1) = Prague, the Czech capital city district
      - A4 (nvarchar): The total number of inhabitants in the district. Stored as text, so it should be cast to a numeric type before aggregation.
        observed: 77 rows, 0% empty, 77 distinct, range 102609 .. 95907
      - A5 (nvarchar): The count of municipalities in the district with fewer than 500 inhabitants. Stored as text, so it should be cast to a numeric type before aggregation.
        observed: 77 rows, 0% empty, 53 distinct, range 0 .. 99
      - A6 (nvarchar): The count of municipalities in the district with between 500 and 1,999 inhabitants. Stored as text, so it should be cast to a numeric type before aggregation.
        observed: 77 rows, 0% empty, 36 distinct, range 0 .. 8
      - A7 (nvarchar): The count of municipalities in the district with between 2,000 and 9,999 inhabitants. Stored as text, so it should be cast to a numeric type before aggregation.
        observed: 77 rows, 0% empty, 17 distinct, range 0 .. 9
        values: '4' (12) = Four municipalities with 2,000 to 9,999 inhabitants; '6' (11) = Six municipalities with 2,000 to 9,999 inhabitants; '7' (10) = Seven municipalities with 2,000 to 9,999 inhabitants; '5' (9) = Five municipalities with 2,000 to 9,999 inhabitants; '10' (5) = Ten municipalities with 2,000 to 9,999 inhabitants; '3' (5) = Three municipalities with 2,000 to 9,999 inhabitants; '8' (5) = Eight municipalities with 2,000 to 9,999 inhabitants; '0' (4) = No municipalities with 2,000 to 9,999 inhabitants; '2' (3) = Two municipalities with 2,000 to 9,999 inhabitants; '1' (3) = One municipality with 2,000 to 9,999 inhabitants; '13' (2) = Thirteen municipalities with 2,000 to 9,999 inhabitants; '12' (2) = Twelve municipalities with 2,000 to 9,999 inhabitants; '18' (2) = Eighteen municipalities with 2,000 to 9,999 inhabitants; '9' (1) = Nine municipalities with 2,000 to 9,999 inhabitants; '20' (1) = Twenty municipalities with 2,000 to 9,999 inhabitants; '14' (1) = Fourteen municipalities with 2,000 to 9,999 inhabitants; '11' (1) = Eleven municipalities with 2,000 to 9,999 inhabitants
      - A8 (bigint): The count of municipalities in the district with more than 10,000 inhabitants.
        observed: 77 rows, 0% empty, 6 distinct, range 0 .. 5
        values: '1' (34) = One municipality above 10,000 inhabitants; '2' (23) = Two municipalities above 10,000 inhabitants; '3' (12) = Three municipalities above 10,000 inhabitants; '0' (4) = No municipalities above 10,000 inhabitants; '4' (3) = Four municipalities above 10,000 inhabitants; '5' (1) = Five municipalities above 10,000 inhabitants
      - A9 (bigint): The total number of cities located within the district.
        observed: 77 rows, 0% empty, 11 distinct, range 1 .. 11
        values: '6' (14) = Six cities located within the district; '4' (12) = Four cities located within the district; '7' (11) = Seven cities located within the district; '5' (10) = Five cities located within the district; '10' (7) = Ten cities located within the district; '9' (7) = Nine cities located within the district; '8' (7) = Eight cities located within the district; '1' (4) = One city located within the district; '11' (2) = Eleven cities located within the district; '3' (2) = Three cities located within the district; '2' (1) = Two cities located within the district
      - district_id (bigint): The unique identifier for a district.
        observed: 77 rows, 0% empty, 77 distinct, range 1 .. 77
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
        expr: "COUNT(loan_id)"
        synonyms: [number of loans, total loans, loan volume]
        desc: "Number of loan records in the table."
      - id: total_loan_amount
        expr: "SUM(amount)"
        synonyms: [total principal, total lent, loan volume amount, credit extended]
        desc: "Sum of principal amounts lent across all loans."
      - id: average_loan_amount
        expr: "AVG(CAST(amount AS REAL))"
        synonyms: [average principal, mean loan size, avg loan amount]
        desc: "Average principal amount per loan."
      - id: max_loan_amount
        expr: "MAX(amount)"
        synonyms: [maximum loan, biggest loan, peak loan size]
        desc: "Largest principal amount of any single loan."
      - id: total_scheduled_payments
        expr: "SUM(payments)"
        synonyms: [total periodic payments, scheduled repayment volume, total installments]
        desc: "Sum of scheduled periodic repayment amounts across all loans."
      - id: average_scheduled_payment
        expr: "AVG(payments)"
        synonyms: [average installment, mean payment, avg monthly payment]
        desc: "Average scheduled periodic repayment amount per loan."
      - id: running_scheduled_payments
        expr: "SUM(CASE WHEN status IN ('C', 'D') THEN payments ELSE 0 END)"
        synonyms: [active payment volume, current installment flow, running payments]
        desc: "Sum of scheduled periodic repayments for loans whose contracts are still running (status C or D)."
      - id: average_loan_term_months
        expr: "AVG(CAST(duration AS REAL))"
        synonyms: [average term, mean duration, avg loan length]
        desc: "Average total term length of loans in months."
      - id: running_loan_count
        expr: "COUNT(CASE WHEN status IN ('C', 'D') THEN loan_id END)"
        synonyms: [active loans, open loans, outstanding contracts]
        desc: "Number of loans whose contracts are still running (status C or D)."
      - id: finished_loan_count
        expr: "COUNT(CASE WHEN status IN ('A', 'B') THEN loan_id END)"
        synonyms: [closed loans, completed loans, terminated contracts]
        desc: "Number of loans whose contracts have finished (status A or B)."
      - id: current_loan_count
        expr: "COUNT(CASE WHEN status = 'C' THEN loan_id END)"
        synonyms: [performing loans, loans in good standing, up-to-date loans]
        desc: "Number of running loans with payments up to date (status C)."
      - id: delinquent_loan_count
        expr: "COUNT(CASE WHEN status = 'D' THEN loan_id END)"
        synonyms: [loans in debt, problem loans, clients in arrears]
        desc: "Number of running loans where the client is confirmed in debt (status D)."
      - id: unrepaid_finished_loan_count
        expr: "COUNT(CASE WHEN status = 'B' THEN loan_id END)"
        synonyms: [loan losses count, written-off loans, failed loans]
        desc: "Number of finished loans that were not repaid (status B)."
      - id: delinquent_loan_amount
        expr: "SUM(CASE WHEN status = 'D' THEN amount ELSE 0 END)"
        synonyms: [debt exposure, arrears principal, problem loan exposure]
        desc: "Sum of principal amounts for loans where the client is confirmed in debt (status D)."
      - id: unrepaid_finished_loan_amount
        expr: "SUM(CASE WHEN status = 'B' THEN amount ELSE 0 END)"
        synonyms: [credit loss amount, unrecovered principal, charged-off amount]
        desc: "Sum of principal amounts for finished loans that were not repaid (status B)."
      - id: delinquency_rate
        expr: "CAST(SUM(CASE WHEN status = 'D' THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(loan_id), 0)"
        synonyms: [debt rate, arrears rate, problem loan ratio]
        desc: "Share of all loans whose client is confirmed in debt (status D)."
      - id: unrepaid_loss_rate
        expr: "CAST(SUM(CASE WHEN status = 'B' THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(loan_id), 0)"
        synonyms: [default rate, loss ratio, non-repayment rate]
        desc: "Share of all loans that finished without being repaid (status B)."
      - id: unrepaid_amount_share
        expr: "CAST(SUM(CASE WHEN status = 'B' THEN amount ELSE 0 END) AS REAL) / NULLIF(SUM(amount), 0)"
        synonyms: [loss share of exposure, principal loss ratio, charge-off ratio]
        desc: "Share of total lent principal that belongs to finished loans not repaid (status B)."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [loan status, contract status, account state]
        role: SliceKey
      - id: loan_status_label
        type: derived
        logic: "CASE WHEN status = 'A' THEN 'Finished - Repaid' WHEN status = 'B' THEN 'Finished - Not Repaid' WHEN status = 'C' THEN 'Running - Current' WHEN status = 'D' THEN 'Running - In Debt' END"
        synonyms: [contract status, loan state, status description]
        role: SliceKey
      - id: contract_state
        type: derived
        logic: "CASE WHEN status IN ('C', 'D') THEN 'Running' WHEN status IN ('A', 'B') THEN 'Finished' END"
        synonyms: [contract lifecycle, open or closed, running or finished]
        role: SliceKey
      - id: repayment_outcome
        type: derived
        logic: "CASE WHEN status IN ('A', 'C') THEN 'Good Standing' WHEN status = 'D' THEN 'In Debt' WHEN status = 'B' THEN 'Not Repaid' END"
        synonyms: [credit performance, payment health, loan health bucket]
        role: SliceKey
      - id: loan_term_label
        type: derived
        logic: "CASE WHEN duration = 12 THEN '1 Year' WHEN duration = 24 THEN '2 Years' WHEN duration = 36 THEN '3 Years' WHEN duration = 48 THEN '4 Years' WHEN duration = 60 THEN '5 Years' END"
        synonyms: [term length, loan duration, contract length]
        role: SliceKey
      - id: grant_year
        type: derived
        logic: "YEAR(DATE(date))"
        synonyms: [origination year, loan year, vintage year]
        role: MeasureCandidate
      - id: grant_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(date)), '-Q', EXTRACT(QUARTER FROM DATE(date)))"
        synonyms: [origination quarter, vintage quarter, loan quarter]
        role: SliceKey
      - id: grant_month
        type: derived
        logic: "STRFTIME('%Y-%m', DATE(date))"
        synonyms: [origination month, loan month, vintage month]
        role: SliceKey
      - id: loan_id
        type: physical
        column: "loan_id"
        column_in_sql: "loan_id"
        synonyms: [loan number, loan account number, loan key]
        role: MeasureCandidate
      - id: account_id
        type: physical
        column: "account_id"
        column_in_sql: "account_id"
        synonyms: [bank account number, customer account, account key]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account_id (bigint): The unique identifier for the bank account associated with the loan.
        observed: 682 rows, 0% empty, 682 distinct
      - amount (bigint): The total principal amount of money lent to the borrower under the loan.
        observed: 682 rows, 0% empty, 645 distinct
      - date (nvarchar): The date on which the loan was granted or the associated record was created, stored as text.
        observed: 682 rows, 0% empty, 559 distinct, range 1993-07-05 .. 1998-12-08, format YYYY-MM-DD
      - duration (bigint) [unit: months]: The total term length of the loan, typically measured in months.
        observed: 682 rows, 0% empty, 5 distinct, range 12 .. 60, unit months
        values: '60' (145) = Loan term of 60 months (five years); '48' (138) = Loan term of 48 months (four years); '24' (138) = Loan term of 24 months (two years); '12' (131) = Loan term of 12 months (one year); '36' (130) = Loan term of 36 months (three years)
      - loan_id (bigint): The unique identifier for an individual loan record.
        observed: 682 rows, 0% empty, 682 distinct
      - payments (float): The scheduled periodic repayment amount due on the loan.
        observed: 682 rows, 0% empty, 577 distinct
      - status (nvarchar): The current state of the loan contract, such as active, finished, or in default.
        observed: 682 rows, 0% empty, 4 distinct, range A .. D
        values: 'C' (403) = Running contract, payments up to date; 'A' (203) = Finished contract, fully repaid without problems; 'D' (45) = Running contract, client in debt (confirmed by a person); 'B' (31) = Finished contract, loan not repaid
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
        synonyms: [total amount, order value total, total transaction value, sum of amount]
        desc: "Sum of the monetary amount across all order records."
      - id: average_order_amount
        expr: "AVG(amount)"
        synonyms: [avg order value, mean amount, average transaction amount]
        desc: "Mean monetary amount per order record."
      - id: max_order_amount
        expr: "MAX(amount)"
        synonyms: [largest order, max amount, highest order value]
        desc: "Largest single order amount in the selected set."
      - id: min_order_amount
        expr: "MIN(amount)"
        synonyms: [smallest order, min amount, lowest order value]
        desc: "Smallest single order amount in the selected set."
      - id: order_count
        expr: "COUNT(order_id)"
        synonyms: [number of orders, order volume, total orders, transaction count]
        desc: "Number of order records (each order_id is unique)."
      - id: distinct_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [unique accounts, active accounts, account count]
        desc: "Number of unique internal accounts associated with orders."
      - id: distinct_counterparty_account_count
        expr: "COUNT(DISTINCT account_to)"
        synonyms: [unique receiving accounts, unique payee accounts, counterparty count]
        desc: "Number of unique counterparty (receiving) accounts."
      - id: distinct_receiving_bank_count
        expr: "COUNT(DISTINCT bank_to)"
        synonyms: [unique banks, receiving bank count, bank count]
        desc: "Number of unique banks holding the receiving counterparty accounts."
      - id: orders_with_payment_symbol_count
        expr: "COUNT(k_symbol)"
        synonyms: [classified orders, orders with category, coded order count]
        desc: "Number of orders that have a populated payment category code (k_symbol)."
      - id: orders_without_payment_symbol_count
        expr: "SUM(CASE WHEN k_symbol IS NULL THEN 1 ELSE 0 END)"
        synonyms: [unclassified orders, missing category count, uncoded orders]
        desc: "Number of orders with no payment category code (k_symbol is empty)."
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
      - id: payment_purpose
        type: derived
        logic: "CASE WHEN k_symbol = 'SIPO' THEN 'Household Expense' WHEN k_symbol = 'UVER' THEN 'Loan Payment' WHEN k_symbol = 'POJISTNE' THEN 'Insurance Payment' WHEN k_symbol = 'LEASING' THEN 'Leasing Payment' WHEN k_symbol IS NULL THEN 'Unspecified' ELSE 'Other' END"
        synonyms: [payment type, order purpose, transaction purpose, payment category]
        role: SliceKey
      - id: payment_symbol_code
        type: derived
        logic: "k_symbol"
        synonyms: [k symbol, category code, payment code]
        role: SliceKey
      - id: has_payment_symbol
        type: derived
        logic: "CASE WHEN k_symbol IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [classified flag, has category, coded flag]
        role: SliceKey
      - id: receiving_bank_code
        type: derived
        logic: "bank_to"
        synonyms: [counterparty bank, payee bank, beneficiary bank, bank to]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account_id (bigint): The unique internal identifier of the bank account associated with a transaction or order.
        observed: 6,471 rows, 0% empty, 3,758 distinct, range 1 .. 11362
      - account_to (bigint): The account number of the counterparty receiving funds in a transaction.
        observed: 6,471 rows, 0% empty, 6,446 distinct
      - amount (float): The monetary value of a transaction, typically in the bank's base currency.
        observed: 6,471 rows, 0% empty, 4,412 distinct
      - bank_to (nvarchar): The code of the bank holding the counterparty account that receives a transaction.
        observed: 6,471 rows, 0% empty, 13 distinct, range AB .. YZ
        values: 'QR' (531); 'YZ' (521); 'AB' (519); 'WX' (515); 'ST' (511); 'KL' (500); 'UV' (499); 'IJ' (496); 'GH' (487); 'OP' (485); 'EF' (483); 'MN' (466); 'CD' (458)
      - k_symbol (nvarchar): A code classifying the purpose or category of a bank transaction, such as insurance payment, sanction interest, or household expense.
        observed: 6,471 rows, 21.3% empty, 4 distinct, range LEASING .. UVER
        values: 'SIPO' (3,502) = Household expense payment (Czech 'domácnost'); 'UVER' (717) = Loan payment (Czech 'úvěr'); 'POJISTNE' (532) = Insurance payment (Czech 'pojistné'); 'LEASING' (341) = Leasing payment
      - order_id (bigint): The unique identifier for a standing (permanent) payment order linked to an account.
        observed: 6,471 rows, 0% empty, 6,471 distinct, range 29401 .. 46338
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
        synonyms: [number of transactions, transaction volume, total transactions]
        desc: "Number of individual banking transactions."
      - id: total_amount
        expr: "SUM(amount)"
        synonyms: [total transaction value, gross transaction volume, total amount moved]
        desc: "Sum of the monetary value of all transactions, regardless of direction."
      - id: average_transaction_amount
        expr: "AVG(CAST(amount AS REAL(18, 2)))"
        synonyms: [average transaction value, mean transaction size, avg transaction amount]
        desc: "Mean monetary value per transaction."
      - id: total_credit_amount
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN amount ELSE 0 END)"
        synonyms: [total deposits, inflow amount, money received, credits]
        desc: "Sum of amounts where funds were received into the account (type PRIJEM)."
      - id: total_debit_amount
        expr: "SUM(CASE WHEN type IN ('VYDAJ', 'VYBER') THEN amount ELSE 0 END)"
        synonyms: [total withdrawals, outflow amount, money spent, debits]
        desc: "Sum of amounts where funds were withdrawn or spent (type VYDAJ or VYBER)."
      - id: net_cash_flow
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN amount WHEN type IN ('VYDAJ', 'VYBER') THEN -amount ELSE 0 END)"
        synonyms: [net flow, cash flow balance, net inflow]
        desc: "Credits minus debits and withdrawals; positive values mean net inflow."
      - id: credit_transaction_count
        expr: "COUNT(CASE WHEN type = 'PRIJEM' THEN trans_id END)"
        synonyms: [deposit count, number of credits, inflow transaction count]
        desc: "Number of transactions where funds were received (type PRIJEM)."
      - id: debit_transaction_count
        expr: "COUNT(CASE WHEN type IN ('VYDAJ', 'VYBER') THEN trans_id END)"
        synonyms: [withdrawal count, number of debits, outflow transaction count]
        desc: "Number of transactions where funds were withdrawn or spent (type VYDAJ or VYBER)."
      - id: deposit_share_pct
        expr: "100.0 * COUNT(CASE WHEN type = 'PRIJEM' THEN trans_id END) / NULLIF(COUNT(trans_id), 0)"
        synonyms: [credit mix, deposit ratio, percent deposits]
        desc: "Percentage of transactions that are credits (type PRIJEM) out of all transactions."
      - id: average_balance
        expr: "AVG(CAST(balance AS REAL(18, 2)))"
        synonyms: [mean balance, average post-transaction balance, avg balance]
        desc: "Mean balance recorded after transactions were processed."
      - id: max_balance
        expr: "MAX(balance)"
        synonyms: [peak balance, highest balance]
        desc: "Highest balance recorded after any transaction in the selection."
      - id: active_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [active accounts, accounts with activity, distinct accounts]
        desc: "Number of distinct internal account IDs with at least one transaction."
      - id: distinct_account_number_count
        expr: "COUNT(DISTINCT account)"
        synonyms: [account number count, distinct bank accounts]
        desc: "Number of distinct domestic account numbers present on transactions (nulls excluded)."
      - id: interest_credited_amount
        expr: "SUM(CASE WHEN k_symbol = 'UROK' THEN amount ELSE 0 END)"
        synonyms: [interest income, interest earned]
        desc: "Sum of amounts classified as interest credited to the account (k_symbol UROK)."
      - id: penalty_interest_amount
        expr: "SUM(CASE WHEN k_symbol = 'SANKC. UROK' THEN amount ELSE 0 END)"
        synonyms: [penalty interest, interest penalties charged]
        desc: "Sum of penalty interest charged to the account (k_symbol SANKC. UROK)."
      - id: loan_repayment_amount
        expr: "SUM(CASE WHEN k_symbol = 'UVER' THEN amount ELSE 0 END)"
        synonyms: [loan payments, debt repayments]
        desc: "Sum of amounts classified as loan repayments (k_symbol UVER)."
      - id: credit_card_withdrawal_count
        expr: "COUNT(CASE WHEN operation = 'VYBER KARTOU' THEN trans_id END)"
        synonyms: [card cash advances, credit card cash withdrawals]
        desc: "Number of cash withdrawals made using a credit card (operation VYBER KARTOU)."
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
      - id: transaction_date
        type: derived
        logic: "DATE(date)"
        synonyms: [posting date, date of transaction, day]
        role: TimeIndex
      - id: transaction_year
        type: derived
        logic: "YEAR(DATE(date))"
        synonyms: [year, fiscal year, annual period]
        role: MeasureCandidate
      - id: transaction_quarter
        type: derived
        logic: "EXTRACT(QUARTER FROM DATE(date))"
        synonyms: [quarter, Q number, quarterly period]
        role: MeasureCandidate
      - id: transaction_month
        type: derived
        logic: "MONTH(DATE(date))"
        synonyms: [month, month number, monthly period]
        role: MeasureCandidate
      - id: transaction_year_month
        type: derived
        logic: "SUBSTRING(date, 1, 7)"
        synonyms: [year month, period, monthly bucket]
        role: SliceKey
      - id: bank_code
        type: derived
        logic: "COALESCE(bank, 'Unassigned')"
        synonyms: [bank, institution code, bank id]
        role: SliceKey
      - id: operation_channel
        type: derived
        logic: "CASE WHEN operation = 'VYBER' THEN 'Cash Withdrawal (Teller or ATM)' WHEN operation = 'PREVOD NA UCET' THEN 'Transfer Out' WHEN operation = 'VKLAD' THEN 'Cash Deposit' WHEN operation = 'PREVOD Z UCTU' THEN 'Transfer In' WHEN operation = 'VYBER KARTOU' THEN 'Credit Card Cash Withdrawal' ELSE 'Unspecified' END"
        synonyms: [channel, transaction method, operation type]
        role: SliceKey
      - id: transaction_direction
        type: derived
        logic: "CASE WHEN type = 'PRIJEM' THEN 'Credit' WHEN type = 'VYDAJ' THEN 'Debit' WHEN type = 'VYBER' THEN 'Withdrawal' ELSE 'Unspecified' END"
        synonyms: [transaction type, credit or debit, money direction]
        role: SliceKey
      - id: cash_flow_direction
        type: derived
        logic: "CASE WHEN type = 'PRIJEM' THEN 'Inflow' WHEN type IN ('VYDAJ', 'VYBER') THEN 'Outflow' ELSE 'Unspecified' END"
        synonyms: [inflow outflow, cash flow group, money in or out]
        role: SliceKey
      - id: payment_purpose
        type: derived
        logic: "CASE WHEN k_symbol = 'UROK' THEN 'Interest Credited' WHEN k_symbol = 'SLUZBY' THEN 'Statement or Bank Service Fees' WHEN k_symbol = 'SIPO' THEN 'Household Expense' WHEN k_symbol = 'DUCHOD' THEN 'Pension Received' WHEN k_symbol = 'POJISTNE' THEN 'Insurance Payment' WHEN k_symbol = 'UVER' THEN 'Loan Repayment' WHEN k_symbol = 'SANKC. UROK' THEN 'Penalty Interest Charged' WHEN k_symbol IS NULL OR TRIM(k_symbol) = '' THEN 'Not Classified' ELSE 'Other' END"
        synonyms: [transaction purpose, category, k symbol, purpose code]
        role: SliceKey
      - id: payment_purpose_group
        type: derived
        logic: "CASE WHEN k_symbol IN ('UROK', 'SANKC. UROK', 'SLUZBY') THEN 'Interest and Fees' WHEN k_symbol IN ('SIPO', 'POJISTNE') THEN 'Household and Insurance' WHEN k_symbol IN ('DUCHOD', 'UVER') THEN 'Income and Loans' WHEN k_symbol IS NULL OR TRIM(k_symbol) = '' THEN 'Not Classified' ELSE 'Other' END"
        synonyms: [purpose category, transaction category group, expense group]
        role: SliceKey
      - id: account_number_status
        type: derived
        logic: "CASE WHEN account IS NULL THEN 'Missing' ELSE 'Recorded' END"
        synonyms: [account data quality, has account number]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - account (bigint): The account number associated with the banking transaction or balance record.
        observed: 1,056,320 rows, 72% empty, 7,665 distinct
      - account_id (bigint): The internal system key uniquely identifying an account record.
        observed: 1,056,320 rows, 0% empty, 4,500 distinct, range 1 .. 11382
      - amount (bigint): The monetary value of the transaction.
        observed: 1,056,320 rows, 0% empty, 35,890 distinct
      - balance (bigint): The account balance recorded after the transaction was processed.
        observed: 1,056,320 rows, 0% empty, 111,042 distinct
      - bank (nvarchar): The code identifying the bank that holds the account or processed the transaction.
        observed: 1,056,320 rows, 74.1% empty, 13 distinct, range AB .. YZ
        values: 'QR' (22,285); 'AB' (21,720); 'ST' (21,711); 'YZ' (21,582); 'GH' (21,499); 'EF' (21,293); 'KL' (21,234); 'UV' (21,167); 'OP' (21,094); 'IJ' (20,525); 'WX' (20,178); 'MN' (19,623); 'CD' (19,597)
      - date (nvarchar): The calendar date on which the transaction or record occurred, stored as text.
        observed: 1,056,320 rows, 0% empty, 2,191 distinct, range 1993-01-01 .. 1998-12-31, format YYYY-MM-DD
      - k_symbol (nvarchar): The classification code describing the purpose or category of a transaction, such as insurance payment, interest, or household expense.
        observed: 1,056,320 rows, 45.6% empty, 8 distinct, range   .. UVER
        values: 'UROK' (183,114) = Interest credited to the account; 'SLUZBY' (155,832) = Payment for statement or bank service fees; 'SIPO' (118,065) = Household expense payment; ' ' (53,433) = No classification recorded; 'DUCHOD' (30,338) = Pension payment received; 'POJISTNE' (18,500) = Insurance payment; 'UVER' (13,580) = Loan repayment; 'SANKC. UROK' (1,577) = Penalty interest charged
      - operation (nvarchar): The method or channel used to execute the transaction, such as cash deposit, credit card withdrawal, or bank transfer.
        observed: 1,056,320 rows, 17.3% empty, 5 distinct, range PREVOD NA UCET .. VYBER KARTOU
        values: 'VYBER' (434,918) = Cash withdrawal at teller or ATM; 'PREVOD NA UCET' (208,283) = Transfer out to another account; 'VKLAD' (156,743) = Cash deposit into account; 'PREVOD Z UCTU' (65,226) = Transfer in from another account; 'VYBER KARTOU' (8,036) = Credit card cash withdrawal
      - trans_id (bigint): The unique identifier for an individual banking transaction.
        observed: 1,056,320 rows, 0% empty, 1,056,320 distinct, range 1 .. 3682987
      - type (nvarchar): The direction of the transaction, indicating whether funds were credited to or withdrawn from the account.
        observed: 1,056,320 rows, 0% empty, 3 distinct, range PRIJEM .. VYDAJ
        values: 'VYDAJ' (634,571) = Debit: funds withdrawn or spent from account; 'PRIJEM' (405,083) = Credit: funds received into account; 'VYBER' (16,666) = Withdrawal: cash taken out of account
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON trans.account_id = disp.account_id"
        cardinality: many_to_one
      - target_table: account
        condition: "LEFT JOIN account ON trans.account_id = account.account_id"
        cardinality: many_to_one
