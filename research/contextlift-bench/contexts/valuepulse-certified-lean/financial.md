semantic_models:
  - table_name: account
    name: "Financial Account Register"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account_id (bigint): account id; the id of the account (confirmed by a person)
        observed: 4,500 rows, 0% empty, 4,500 distinct
      - date (nvarchar): the creation date of the account. Values: in the form YYMMDD (confirmed by a person)
        observed: 4,500 rows, 0% empty, 1,535 distinct, range 1993-01-01 .. 1997-12-29, format YYYY-MM-DD
      - district_id (bigint): location of branch (confirmed by a person)
        observed: 4,500 rows, 0% empty, 77 distinct, range 1 .. 77
      - frequency (nvarchar): frequency of the acount (confirmed by a person)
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
    measures:
      - id: account_count
        expr: "COUNT(account_id)"
        synonyms: [number of accounts, total accounts, account volume, account base size]
        desc: "Number of accounts in the register. Each row is one account, so this counts all accounts."
      - id: district_count
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [districts with accounts, active districts, district coverage]
        desc: "Number of distinct districts that hold at least one account."
      - id: accounts_per_district
        expr: "CAST(COUNT(account_id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [average accounts per district, district account density, accounts per branch district]
        desc: "Average number of accounts per district that holds accounts."
      - id: monthly_statement_account_count
        expr: "SUM(CASE WHEN frequency = 'POPLATEK MESICNE' THEN 1 ELSE 0 END)"
        synonyms: [monthly statement accounts, accounts with monthly statements, monthly fee accounts]
        desc: "Number of accounts with monthly statement issuance (frequency value 'POPLATEK MESICNE', Czech for monthly fee)."
      - id: weekly_statement_account_count
        expr: "SUM(CASE WHEN frequency = 'POPLATEK TYDNE' THEN 1 ELSE 0 END)"
        synonyms: [weekly statement accounts, accounts with weekly statements, weekly fee accounts]
        desc: "Number of accounts with weekly statement issuance (frequency value 'POPLATEK TYDNE', Czech for weekly fee)."
      - id: after_transaction_statement_account_count
        expr: "SUM(CASE WHEN frequency = 'POPLATEK PO OBRATU' THEN 1 ELSE 0 END)"
        synonyms: [per-transaction statement accounts, after turnover statement accounts, transaction-triggered statement accounts]
        desc: "Number of accounts that receive a statement after each transaction (frequency value 'POPLATEK PO OBRATU', Czech for after turnover)."
      - id: monthly_statement_share_pct
        expr: "CAST(SUM(CASE WHEN frequency = 'POPLATEK MESICNE' THEN 1 ELSE 0 END) AS REAL(18, 4)) * 100.0 / NULLIF(COUNT(account_id), 0)"
        synonyms: [monthly statement percentage, share of monthly statement accounts, monthly statement rate]
        desc: "Percentage of all accounts that receive monthly statements."
      - id: distinct_opening_date_count
        expr: "COUNT(DISTINCT date)"
        synonyms: [days with account openings, distinct opening days, active opening dates]
        desc: "Number of distinct calendar dates on which at least one account was opened."
      - id: earliest_account_open_date
        expr: "MIN(DATE(date))"
        synonyms: [first account open date, earliest opening date, start of account history]
        desc: "Earliest date on which an account in the selection was opened."
      - id: latest_account_open_date
        expr: "MAX(DATE(date))"
        synonyms: [last account open date, latest opening date, end of account history]
        desc: "Most recent date on which an account in the selection was opened."
  - table_name: card
    name: "Payment Card Portfolio Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - card_id (bigint): credit card id; id number of credit card (confirmed by a person)
        observed: 892 rows, 0% empty, 892 distinct, range 1 .. 1247
      - disp_id (bigint): disposition id (confirmed by a person)
        observed: 892 rows, 0% empty, 892 distinct, range 9 .. 13660
      - issued (nvarchar): the date when the credit card issued. Values: in the form YYMMDD (confirmed by a person)
        observed: 892 rows, 0% empty, 607 distinct, range 1993-11-07 .. 1998-12-29, format YYYY-MM-DD
      - type (nvarchar): type of credit card. Values: "junior": junior class of credit card; "classic": standard class of credit card; "gold": high-level credit card (confirmed by a person)
        observed: 892 rows, 0% empty, 3 distinct, range classic .. junior
        values: 'classic' (659) = Standard everyday card product tier; 'junior' (145) = Youth card tier for younger account holders; 'gold' (88) = Premium card product tier
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON card.disp_id = disp.disp_id"
        cardinality: many_to_one
    measures:
      - id: total_cards
        expr: "COUNT(card_id)"
        synonyms: [card count, number of cards, portfolio size, cards issued]
        desc: "Count of all card records in the portfolio."
      - id: distinct_dispositions
        expr: "COUNT(DISTINCT disp_id)"
        synonyms: [linked dispositions, authorized accounts, unique disposition count]
        desc: "Count of unique account dispositions linked to cards."
      - id: classic_card_count
        expr: "SUM(CASE WHEN type = 'classic' THEN 1 ELSE 0 END)"
        synonyms: [standard card count, everyday card count]
        desc: "Count of cards in the classic tier, the standard everyday card product."
      - id: junior_card_count
        expr: "SUM(CASE WHEN type = 'junior' THEN 1 ELSE 0 END)"
        synonyms: [youth card count, young cardholder count]
        desc: "Count of cards in the junior tier, the youth card product for younger account holders."
      - id: gold_card_count
        expr: "SUM(CASE WHEN type = 'gold' THEN 1 ELSE 0 END)"
        synonyms: [premium card count, premium cards]
        desc: "Count of cards in the gold tier, the premium card product."
      - id: gold_card_share
        expr: "CAST(SUM(CASE WHEN type = 'gold' THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(card_id), 0)"
        synonyms: [premium card mix, gold mix percentage, gold penetration]
        desc: "Proportion of all cards that are gold-tier premium cards."
      - id: first_issue_date
        expr: "MIN(DATE(issued))"
        synonyms: [earliest issue date, portfolio start date, min issue date]
        desc: "Earliest card issue date in the selected records."
      - id: latest_issue_date
        expr: "MAX(DATE(issued))"
        synonyms: [most recent issue date, last issued date, max issue date]
        desc: "Most recent card issue date in the selected records."
  - table_name: client
    name: "Financial Client Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - birth_date (nvarchar): birth date (confirmed by a person)
        observed: 5,369 rows, 0% empty, 4,738 distinct
      - client_id (bigint): the unique number (confirmed by a person)
        observed: 5,369 rows, 0% empty, 5,369 distinct, range 1 .. 13998
      - district_id (bigint): location of branch (confirmed by a person)
        observed: 5,369 rows, 0% empty, 77 distinct, range 1 .. 77
      - gender (nvarchar): Values: F：female M：male (confirmed by a person)
        observed: 5,369 rows, 0% empty, 2 distinct
        values: 'M' (2,724) = Male client; 'F' (2,645) = Female client
    joins:
      - target_table: disp
        condition: "LEFT JOIN disp ON client.client_id = disp.client_id"
        cardinality: many_to_one
      - target_table: district
        condition: "LEFT JOIN district ON client.district_id = district.district_id"
        cardinality: many_to_one
    measures:
      - id: total_clients
        expr: "COUNT(client_id)"
        synonyms: [client count, number of clients, client base size, total customers]
        desc: "Count of client records in the table."
      - id: assigned_districts
        expr: "COUNT(DISTINCT district_id)"
        synonyms: [district coverage, districts served, active districts]
        desc: "Count of distinct districts that have at least one assigned client."
      - id: clients_per_district
        expr: "COUNT(client_id) * 1.0 / NULLIF(COUNT(DISTINCT district_id), 0)"
        synonyms: [average clients per district, district client density, district load]
        desc: "Average number of clients per district with at least one assigned client."
      - id: male_clients
        expr: "SUM(CASE WHEN gender = 'M' THEN 1 ELSE 0 END)"
        synonyms: [male customers, number of male clients, men clients]
        desc: "Count of clients whose recorded gender is M (Male)."
      - id: female_clients
        expr: "SUM(CASE WHEN gender = 'F' THEN 1 ELSE 0 END)"
        synonyms: [female customers, number of female clients, women clients]
        desc: "Count of clients whose recorded gender is F (Female)."
      - id: male_client_share_pct
        expr: "100.0 * SUM(CASE WHEN gender = 'M' THEN 1 ELSE 0 END) / NULLIF(COUNT(client_id), 0)"
        synonyms: [percent male clients, male mix, male percentage]
        desc: "Percentage of all client records that are male."
      - id: female_client_share_pct
        expr: "100.0 * SUM(CASE WHEN gender = 'F' THEN 1 ELSE 0 END) / NULLIF(COUNT(client_id), 0)"
        synonyms: [percent female clients, female mix, female percentage]
        desc: "Percentage of all client records that are female."
  - table_name: disp
    name: "Customer Account Ownership Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account_id (bigint): id number of account (confirmed by a person)
        observed: 5,369 rows, 0% empty, 4,500 distinct
      - client_id (bigint): id number of client (confirmed by a person)
        observed: 5,369 rows, 0% empty, 5,369 distinct, range 1 .. 13998
      - disp_id (bigint): disposition id; unique number of identifying this row of record (confirmed by a person)
        observed: 5,369 rows, 0% empty, 5,369 distinct, range 1 .. 13690
      - type (nvarchar): type of disposition. Values: "OWNER" : "USER" : "DISPONENT" commonsense evidence: the account can only have the right to issue permanent orders or apply for loans (confirmed by a person)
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
    measures:
      - id: disposition_record_count
        expr: "COUNT(disp_id)"
        synonyms: [relationship count, client account links, total dispositions, account access records]
        desc: "Count of client-to-account relationship records in the disp table, covering both owners and authorized disponents."
      - id: distinct_client_count
        expr: "COUNT(DISTINCT client_id)"
        synonyms: [unique clients, active client count, customers with accounts, client reach]
        desc: "Number of unique clients linked to at least one account."
      - id: distinct_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [unique accounts, account count, accounts with clients]
        desc: "Number of unique bank accounts that have at least one linked client."
      - id: owner_relationship_count
        expr: "SUM(CASE WHEN type = 'OWNER' THEN 1 ELSE 0 END)"
        synonyms: [owner count, primary owner records, owned account links]
        desc: "Number of disposition records where the client is the primary owner of the account."
      - id: disponent_relationship_count
        expr: "SUM(CASE WHEN type = 'DISPONENT' THEN 1 ELSE 0 END)"
        synonyms: [authorized user count, delegated access count, disponent count, secondary access records]
        desc: "Number of disposition records where the client is an authorized user with delegated access to the account."
      - id: owner_share_pct
        expr: "1.0 * SUM(CASE WHEN type = 'OWNER' THEN 1 ELSE 0 END) / NULLIF(COUNT(disp_id), 0)"
        synonyms: [owner ratio, percent owner relationships, primary ownership share]
        desc: "Share of disposition records that are owner relationships, as a fraction of all records."
      - id: disponent_share_pct
        expr: "1.0 * SUM(CASE WHEN type = 'DISPONENT' THEN 1 ELSE 0 END) / NULLIF(COUNT(disp_id), 0)"
        synonyms: [delegated access share, authorized user ratio, percent disponent relationships]
        desc: "Share of disposition records that are delegated (disponent) access relationships, as a fraction of all records."
      - id: accounts_with_delegated_access
        expr: "COUNT(DISTINCT CASE WHEN type = 'DISPONENT' THEN account_id END)"
        synonyms: [accounts with authorized users, shared accounts, delegated account count]
        desc: "Number of distinct accounts that have at least one authorized disponent linked."
      - id: delegated_access_account_share
        expr: "1.0 * COUNT(DISTINCT CASE WHEN type = 'DISPONENT' THEN account_id END) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [percent accounts with joint access, shared account rate, delegated account penetration]
        desc: "Share of distinct accounts that have at least one authorized disponent, as a fraction of all distinct accounts."
      - id: clients_per_account
        expr: "1.0 * COUNT(DISTINCT client_id) / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [customers per account, average account holders, client to account ratio, holders per account]
        desc: "Average number of distinct clients linked to each distinct account, calculated as distinct clients divided by distinct accounts."
      - id: accounts_per_client
        expr: "1.0 * COUNT(DISTINCT account_id) / NULLIF(COUNT(DISTINCT client_id), 0)"
        synonyms: [accounts per customer, products per client, account depth, cross-sell ratio]
        desc: "Average number of accounts linked to each distinct client, calculated as distinct accounts divided by distinct clients."
  - table_name: district
    name: "Regional Financial Districts Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - A10 (float) [unit: %]: ratio of urban inhabitants (confirmed by a person)
        observed: 77 rows, 0% empty, 70 distinct, range 33.9 .. 100, unit %
      - A11 (bigint) [unit: local currency]: average salary (confirmed by a person)
        observed: 77 rows, 0% empty, 76 distinct, range 8110 .. 12541, unit local currency
      - A12 (float) [unit: %]: unemployment rate 1995 (confirmed by a person)
        observed: 77 rows, 1.3% empty, 41 distinct, range 0.2 .. 7.3, unit %
      - A13 (float) [unit: %]: unemployment rate 1996 (confirmed by a person)
        observed: 77 rows, 0% empty, 73 distinct, range 0.43 .. 9.4, unit %
      - A14 (bigint) [unit: per 1,000 inhabitants]: no. of entrepreneurs per 1000 inhabitants (confirmed by a person)
        observed: 77 rows, 0% empty, 44 distinct, range 81 .. 167, unit per 1,000 inhabitants
      - A15 (bigint): no. of committed crimes 1995 (confirmed by a person)
        observed: 77 rows, 1.3% empty, 75 distinct, range 818 .. 85677
      - A16 (bigint): no. of committed crimes 1996 (confirmed by a person)
        observed: 77 rows, 0% empty, 76 distinct, range 888 .. 99107
      - A2 (nvarchar): district_name (confirmed by a person)
        observed: 77 rows, 0% empty, 77 distinct, range Benesov .. Znojmo
      - A3 (nvarchar): region (confirmed by a person)
        observed: 77 rows, 0% empty, 8 distinct, range central Bohemia .. west Bohemia
        values: 'south Moravia' (14) = South Moravia region (Jihomoravský kraj), southeastern Czech Republic; 'central Bohemia' (12) = Central Bohemia region (Středočeský kraj), surrounding Prague; 'east Bohemia' (11) = East Bohemia region (Východočeský kraj), northeastern Czech Republic; 'north Moravia' (11) = North Moravia region, northeastern Czech Republic; 'north Bohemia' (10) = North Bohemia region (Ústí nad Labem area), northern Czech Republic; 'west Bohemia' (10) = West Bohemia region (Plzeň area), western Czech Republic; 'south Bohemia' (8) = South Bohemia region (České Budějovice area), southern Czech Republic; 'Prague' (1) = Prague, the Czech capital city district
      - A4 (nvarchar): number of inhabitants (confirmed by a person)
        observed: 77 rows, 0% empty, 77 distinct, range 102609 .. 95907
      - A5 (nvarchar): no. of municipalities with inhabitants < 499; municipality < district < region (confirmed by a person)
        observed: 77 rows, 0% empty, 53 distinct, range 0 .. 99
      - A6 (nvarchar): no. of municipalities with inhabitants 500-1999; municipality < district < region (confirmed by a person)
        observed: 77 rows, 0% empty, 36 distinct, range 0 .. 8
      - A7 (nvarchar): no. of municipalities with inhabitants 2000-9999; municipality < district < region (confirmed by a person)
        observed: 77 rows, 0% empty, 17 distinct, range 0 .. 9
        values: '4' (12) = Four municipalities with 2,000 to 9,999 inhabitants; '6' (11) = Six municipalities with 2,000 to 9,999 inhabitants; '7' (10) = Seven municipalities with 2,000 to 9,999 inhabitants; '5' (9) = Five municipalities with 2,000 to 9,999 inhabitants; '10' (5) = Ten municipalities with 2,000 to 9,999 inhabitants; '3' (5) = Three municipalities with 2,000 to 9,999 inhabitants; '8' (5) = Eight municipalities with 2,000 to 9,999 inhabitants; '0' (4) = No municipalities with 2,000 to 9,999 inhabitants; '2' (3) = Two municipalities with 2,000 to 9,999 inhabitants; '1' (3) = One municipality with 2,000 to 9,999 inhabitants; '13' (2) = Thirteen municipalities with 2,000 to 9,999 inhabitants; '12' (2) = Twelve municipalities with 2,000 to 9,999 inhabitants; '18' (2) = Eighteen municipalities with 2,000 to 9,999 inhabitants; '9' (1) = Nine municipalities with 2,000 to 9,999 inhabitants; '20' (1) = Twenty municipalities with 2,000 to 9,999 inhabitants; '14' (1) = Fourteen municipalities with 2,000 to 9,999 inhabitants; '11' (1) = Eleven municipalities with 2,000 to 9,999 inhabitants
      - A8 (bigint): no. of municipalities with inhabitants > 10000; municipality < district < region (confirmed by a person)
        observed: 77 rows, 0% empty, 6 distinct, range 0 .. 5
        values: '1' (34) = One municipality above 10,000 inhabitants; '2' (23) = Two municipalities above 10,000 inhabitants; '3' (12) = Three municipalities above 10,000 inhabitants; '0' (4) = No municipalities above 10,000 inhabitants; '4' (3) = Four municipalities above 10,000 inhabitants; '5' (1) = Five municipalities above 10,000 inhabitants
      - A9 (bigint): Values: not useful (confirmed by a person)
        observed: 77 rows, 0% empty, 11 distinct, range 1 .. 11
        values: '6' (14) = Six cities located within the district; '4' (12) = Four cities located within the district; '7' (11) = Seven cities located within the district; '5' (10) = Five cities located within the district; '10' (7) = Ten cities located within the district; '9' (7) = Nine cities located within the district; '8' (7) = Eight cities located within the district; '1' (4) = One city located within the district; '11' (2) = Eleven cities located within the district; '3' (2) = Three cities located within the district; '2' (1) = Two cities located within the district
      - district_id (bigint): location of branch (confirmed by a person)
        observed: 77 rows, 0% empty, 77 distinct, range 1 .. 77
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
        synonyms: [crime count, number of offenses, reported crimes]
        desc: "Integer count of recorded crimes in the district for a later reporting period, enabling comparison with A15."
      - id: A15
        expr: "SUM(A15)"
        synonyms: [crime count, number of offenses, reported crimes]
        desc: "Integer count of recorded crimes in the district for an earlier reporting period."
      - id: A14
        expr: "SUM(A14)"
        synonyms: [business count, enterprise count, number of businesses]
        desc: "Integer count, likely the number of business enterprises in the district, possibly normalized per 1,000 inhabitants."
      - id: A13
        expr: "AVG(A13)"
        synonyms: [unemployment rate, jobless rate, unemployment percentage]
        desc: "Decimal rate, likely the district unemployment rate for a later reporting period, enabling period-over-period comparison with A12."
      - id: A12
        expr: "AVG(A12)"
        synonyms: [unemployment rate, jobless rate, unemployment percentage]
        desc: "Decimal rate, likely the district unemployment rate for an earlier reporting period."
      - id: A11
        expr: "AVG(A11)"
        synonyms: [average wage, mean income, salary level]
        desc: "Integer value, likely the average salary in the district, expressed in local currency."
      - id: A10
        expr: "AVG(A10)"
        synonyms: [urban ratio, urban population share, urbanization rate]
        desc: "Decimal ratio, likely the proportion of a district's population living in urban areas."
      - id: A9
        expr: "SUM(A9)"
        synonyms: [count, number of cities, municipality count]
        desc: "Integer count of inhabitants or units within a district, likely a municipality or city-size bucket count."
      - id: A8
        expr: "SUM(A8)"
        synonyms: [count, number of residents, population count]
        desc: "Integer count of inhabitants or units within a district, likely a population-size bucket count."
      - id: total_crimes_later_period
        expr: "SUM(A16)"
        synonyms: [later period crime count, recent crimes, current crimes total]
        desc: "Sum of recorded crimes in the later reporting period across the selected districts."
      - id: total_crimes_earlier_period
        expr: "SUM(A15)"
        synonyms: [earlier period crime count, prior crimes total, baseline crimes]
        desc: "Sum of recorded crimes in the earlier reporting period across the selected districts."
      - id: crime_change_pct
        expr: "(SUM(A16) - SUM(A15)) * 100.0 / NULLIF(SUM(A15), 0)"
        synonyms: [crime growth rate, period over period crime change, crime trend percent]
        desc: "Percentage change in total recorded crimes from the earlier period to the later period."
      - id: avg_unemployment_rate_later_period
        expr: "AVG(A13)"
        synonyms: [current unemployment rate, recent unemployment, later unemployment average]
        desc: "Average district unemployment rate in the later reporting period, in percent."
      - id: avg_unemployment_rate_earlier_period
        expr: "AVG(A12)"
        synonyms: [prior unemployment rate, baseline unemployment, earlier unemployment average]
        desc: "Average district unemployment rate in the earlier reporting period, in percent."
      - id: unemployment_rate_change_pts
        expr: "AVG(A13) - AVG(A12)"
        synonyms: [unemployment change, unemployment trend points, unemployment delta]
        desc: "Difference in average unemployment rate between the later and earlier periods, in percentage points."
      - id: avg_salary
        expr: "AVG(A11)"
        synonyms: [mean salary, average wage, avg pay]
        desc: "Average district salary in local currency."
      - id: avg_urban_population_share
        expr: "AVG(A10)"
        synonyms: [urban share, urbanization rate, avg urban percent]
        desc: "Average proportion of district population living in urban areas, in percent."
      - id: total_business_enterprises
        expr: "SUM(A14)"
        synonyms: [enterprise count, business count, total businesses]
        desc: "Sum of the business enterprise counts (per 1,000 inhabitants basis) across the selected districts."
      - id: avg_business_enterprises_per_1000
        expr: "AVG(A14)"
        synonyms: [business density, enterprises per thousand, business rate]
        desc: "Average business enterprise rate per 1,000 inhabitants across districts."
      - id: total_cities
        expr: "SUM(A9)"
        synonyms: [city count, number of cities, urban centers total]
        desc: "Sum of the number of cities located within the selected districts."
      - id: total_municipalities_over_10k
        expr: "SUM(A8)"
        synonyms: [large municipalities, municipalities over 10k, big towns count]
        desc: "Sum of municipalities with more than 10,000 inhabitants across the selected districts."
      - id: district_count
        expr: "COUNT(district_id)"
        synonyms: [number of districts, district total, districts]
        desc: "Number of districts in the selected scope."
  - table_name: loan
    name: "Loan Portfolio Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account_id (bigint): the id number identifying the account (confirmed by a person)
        observed: 682 rows, 0% empty, 682 distinct
      - amount (bigint): approved amount. Values: unit：US dollar (confirmed by a person)
        observed: 682 rows, 0% empty, 645 distinct
      - date (nvarchar): the date when the loan is approved (confirmed by a person)
        observed: 682 rows, 0% empty, 559 distinct, range 1993-07-05 .. 1998-12-08, format YYYY-MM-DD
      - duration (bigint) [unit: months]: loan duration. Values: unit：month (confirmed by a person)
        observed: 682 rows, 0% empty, 5 distinct, range 12 .. 60, unit months
        values: '60' (145) = Loan term of 60 months (five years); '48' (138) = Loan term of 48 months (four years); '24' (138) = Loan term of 24 months (two years); '12' (131) = Loan term of 12 months (one year); '36' (130) = Loan term of 36 months (three years)
      - loan_id (bigint): the id number identifying the loan data (confirmed by a person)
        observed: 682 rows, 0% empty, 682 distinct, range 4959 .. 7308
      - payments (float): monthly payments. Values: unit：month (confirmed by a person)
        observed: 682 rows, 0% empty, 577 distinct
      - status (nvarchar): repayment status. Values: 'A' stands for contract finished, no problems; 'B' stands for contract finished, loan not paid; 'C' stands for running contract, OK so far; 'D' stands for running contract, client in debt (confirmed by a person)
        observed: 682 rows, 0% empty, 4 distinct, range A .. D
        values: 'C' (403) = Running contract, payments up to date; 'A' (203) = Finished contract, fully repaid without problems; 'D' (45) = Running contract, client in debt (confirmed by a person); 'B' (31) = Finished contract, loan not repaid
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
        synonyms: [periodic payment, installment amount, loan payment]
        desc: "The scheduled or actual periodic payment amount due on the loan."
      - id: duration
        expr: "AVG(duration)"
        synonyms: [loan term, term length, repayment period]
        desc: "The length of the loan term, typically expressed in months."
      - id: amount
        expr: "SUM(amount)"
        synonyms: [loan amount, principal, borrowed amount]
        desc: "The total principal amount of money borrowed under the loan."
      - id: loan_count
        expr: "COUNT(loan_id)"
        synonyms: [number of loans, total loans, loan volume]
        desc: "Number of individual loan records."
      - id: total_loan_amount
        expr: "SUM(amount)"
        synonyms: [total principal, originated volume, total disbursed amount, loan book value]
        desc: "Sum of principal amounts borrowed across all loans."
      - id: average_loan_amount
        expr: "AVG(CAST(amount AS REAL(18, 2)))"
        synonyms: [average principal, mean loan size, average loan size]
        desc: "Average principal amount borrowed per loan."
      - id: max_loan_amount
        expr: "MAX(amount)"
        synonyms: [largest loan, peak loan amount]
        desc: "Largest principal amount borrowed on a single loan."
      - id: total_scheduled_payments
        expr: "SUM(payments)"
        synonyms: [total periodic payments, payment total, total instalments]
        desc: "Sum of periodic payment amounts across all loans."
      - id: average_payment_amount
        expr: "AVG(payments)"
        synonyms: [average instalment, mean payment, average periodic payment]
        desc: "Average periodic payment amount per loan."
      - id: average_loan_duration_months
        expr: "AVG(CAST(duration AS REAL(10, 2)))"
        synonyms: [average term, mean loan term, average tenor]
        desc: "Average loan term in months."
      - id: running_loan_count
        expr: "COUNT(CASE WHEN status IN ('C', 'D') THEN loan_id END)"
        synonyms: [active loans, open loans, ongoing contracts]
        desc: "Number of loans still in progress, either payments up to date (C) or client in debt (D)."
      - id: finished_loan_count
        expr: "COUNT(CASE WHEN status IN ('A', 'B') THEN loan_id END)"
        synonyms: [closed loans, completed loans, terminated contracts]
        desc: "Number of loans whose contract has ended, either fully repaid (A) or not repaid (B)."
      - id: problem_loan_count
        expr: "COUNT(CASE WHEN status IN ('B', 'D') THEN loan_id END)"
        synonyms: [non-performing loans, bad loans, delinquent loans, credit problem count]
        desc: "Number of loans with a credit problem, either client in debt on a running contract (D) or finished without repayment (B)."
      - id: problem_loan_rate
        expr: "COUNT(CASE WHEN status IN ('B', 'D') THEN loan_id END) * 1.0 / NULLIF(COUNT(loan_id), 0)"
        synonyms: [default rate, credit risk ratio, non-performing loan ratio, delinquency rate]
        desc: "Share of all loans that are problem loans (status B or D)."
      - id: unrepaid_loan_amount
        expr: "SUM(CASE WHEN status = 'B' THEN amount ELSE 0 END)"
        synonyms: [loss amount, written-off principal, unrecovered principal]
        desc: "Principal amount of finished loans that were not repaid (status B), a realised loss exposure."
      - id: debt_in_arrears_amount
        expr: "SUM(CASE WHEN status = 'D' THEN amount ELSE 0 END)"
        synonyms: [debt exposure, overdue principal, at-risk amount]
        desc: "Principal amount of running loans where the client is confirmed in debt (status D)."
  - table_name: order
    name: "Customer Order Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account_id (bigint): id number of account (confirmed by a person)
        observed: 6,471 rows, 0% empty, 3,758 distinct, range 1 .. 11362
      - account_to (bigint): account of the recipient. Values: each bank has unique two-letter code (confirmed by a person)
        observed: 6,471 rows, 0% empty, 6,446 distinct
      - amount (float): debited amount (confirmed by a person)
        observed: 6,471 rows, 0% empty, 4,412 distinct
      - bank_to (nvarchar): bank of the recipient (confirmed by a person)
        observed: 6,471 rows, 0% empty, 13 distinct, range AB .. YZ
        values: 'QR' (531); 'YZ' (521); 'AB' (519); 'WX' (515); 'ST' (511); 'KL' (500); 'UV' (499); 'IJ' (496); 'GH' (487); 'OP' (485); 'EF' (483); 'MN' (466); 'CD' (458)
      - k_symbol (nvarchar): characterization of the payment; purpose of the payment. Values: "POJISTNE" stands for insurance payment "SIPO" stands for household payment "LEASING" stands for leasing "UVER" stands for loan payment (confirmed by a person)
        observed: 6,471 rows, 21.3% empty, 4 distinct, range LEASING .. UVER
        values: 'SIPO' (3,502) = Household expense payment (Czech 'domácnost'); 'UVER' (717) = Loan payment (Czech 'úvěr'); 'POJISTNE' (532) = Insurance payment (Czech 'pojistné'); 'LEASING' (341) = Leasing payment
      - order_id (bigint): identifying the unique order (confirmed by a person)
        observed: 6,471 rows, 0% empty, 6,471 distinct, range 29401 .. 46338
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
        synonyms: [transaction amount, payment value, transaction value]
        desc: "The monetary value of the transaction in the bank's base currency."
      - id: total_order_amount
        expr: "SUM(amount)"
        synonyms: [total order value, total transaction amount, order volume value, total payments]
        desc: "Sum of the monetary amount across all orders in the bank's base currency."
      - id: average_order_amount
        expr: "AVG(amount)"
        synonyms: [average order value, AOV, mean order amount, average payment amount]
        desc: "Average monetary amount per order in the bank's base currency."
      - id: minimum_order_amount
        expr: "MIN(amount)"
        synonyms: [smallest order, lowest order value, min order amount]
        desc: "Smallest order amount in the selected population."
      - id: maximum_order_amount
        expr: "MAX(amount)"
        synonyms: [largest order, highest order value, max order amount]
        desc: "Largest order amount in the selected population."
      - id: order_count
        expr: "COUNT(DISTINCT order_id)"
        synonyms: [number of orders, total orders, order volume, order transactions count]
        desc: "Number of orders (distinct order identifiers) in the selected population."
      - id: active_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [distinct accounts, accounts with orders, customer accounts]
        desc: "Number of distinct internal bank accounts that placed orders."
      - id: counterparty_account_count
        expr: "COUNT(DISTINCT account_to)"
        synonyms: [distinct receiving accounts, unique payees, distinct counterparties]
        desc: "Number of distinct receiving (counterparty) accounts referenced by orders."
      - id: household_payment_amount
        expr: "SUM(CASE WHEN k_symbol = 'SIPO' THEN amount END)"
        synonyms: [household expenses, domestic payments total, SIPO amount]
        desc: "Total amount of orders classified with k_symbol SIPO (household expense payment)."
      - id: loan_payment_amount
        expr: "SUM(CASE WHEN k_symbol = 'UVER' THEN amount END)"
        synonyms: [loan repayments, credit payments total, UVER amount]
        desc: "Total amount of orders classified with k_symbol UVER (loan payment)."
      - id: insurance_payment_amount
        expr: "SUM(CASE WHEN k_symbol = 'POJISTNE' THEN amount END)"
        synonyms: [insurance premiums, insurance payments total, POJISTNE amount]
        desc: "Total amount of orders classified with k_symbol POJISTNE (insurance payment)."
      - id: leasing_payment_amount
        expr: "SUM(CASE WHEN k_symbol = 'LEASING' THEN amount END)"
        synonyms: [lease payments, leasing total, LEASING amount]
        desc: "Total amount of orders classified with k_symbol LEASING (leasing payment)."
      - id: unclassified_order_count
        expr: "COUNT(DISTINCT CASE WHEN k_symbol IS NULL OR LTRIM(RTRIM(k_symbol)) = '' THEN order_id END)"
        synonyms: [missing category orders, orders without symbol, uncoded orders]
        desc: "Number of orders with no k_symbol purpose code (NULL or blank)."
  - table_name: trans
    name: "Account Transaction Activity Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - account (bigint): account of the partner (confirmed by a person)
        observed: 1,056,320 rows, 72% empty, 7,665 distinct
      - account_id (bigint): The unique internal identifier of the account in the system.
        observed: 1,056,320 rows, 0% empty, 4,500 distinct, range 1 .. 11382
      - amount (bigint): amount of money. Values: Unit：USD (confirmed by a person)
        observed: 1,056,320 rows, 0% empty, 35,890 distinct
      - balance (bigint): balance after transaction. Values: Unit：USD (confirmed by a person)
        observed: 1,056,320 rows, 0% empty, 111,042 distinct
      - bank (nvarchar): bank of the partner. Values: each bank has unique two-letter code (confirmed by a person)
        observed: 1,056,320 rows, 74.1% empty, 13 distinct, range AB .. YZ
        values: 'QR' (22,285); 'AB' (21,720); 'ST' (21,711); 'YZ' (21,582); 'GH' (21,499); 'EF' (21,293); 'KL' (21,234); 'UV' (21,167); 'OP' (21,094); 'IJ' (20,525); 'WX' (20,178); 'MN' (19,623); 'CD' (19,597)
      - date (nvarchar): date of transaction (confirmed by a person)
        observed: 1,056,320 rows, 0% empty, 2,191 distinct, range 1993-01-01 .. 1998-12-31, format YYYY-MM-DD
      - k_symbol (nvarchar): characterization of the transaction. Values: "POJISTNE": stands for insurrance payment "SLUZBY": stands for payment for statement "UROK": stands for interest credited "SANKC. UROK": sanction interest if negative balance "SIPO": stands for household "DUCHOD": stands for old-age pension "UVER": stands for loan payment (confirmed by a person)
        observed: 1,056,320 rows, 45.6% empty, 8 distinct, range   .. UVER
        values: 'UROK' (183,114) = Interest credited to the account; 'SLUZBY' (155,832) = Payment for statement or bank service fees; 'SIPO' (118,065) = Household expense payment; ' ' (53,433) = No classification recorded; 'DUCHOD' (30,338) = Pension payment received; 'POJISTNE' (18,500) = Insurance payment; 'UVER' (13,580) = Loan repayment; 'SANKC. UROK' (1,577) = Penalty interest charged
      - operation (nvarchar): mode of transaction. Values: "VYBER KARTOU": credit card withdrawal "VKLAD": credit in cash "PREVOD Z UCTU" :collection from another bank "VYBER": withdrawal in cash "PREVOD NA UCET": remittance to another bank (confirmed by a person)
        observed: 1,056,320 rows, 17.3% empty, 5 distinct, range PREVOD NA UCET .. VYBER KARTOU
        values: 'VYBER' (434,918) = Cash withdrawal at teller or ATM; 'PREVOD NA UCET' (208,283) = Transfer out to another account; 'VKLAD' (156,743) = Cash deposit into account; 'PREVOD Z UCTU' (65,226) = Transfer in from another account; 'VYBER KARTOU' (8,036) = Credit card cash withdrawal
      - trans_id (bigint): transaction id (confirmed by a person)
        observed: 1,056,320 rows, 0% empty, 1,056,320 distinct, range 1 .. 3682987
      - type (nvarchar): +/- transaction. Values: "PRIJEM" stands for credit "VYDAJ" stands for withdrawal (confirmed by a person)
        observed: 1,056,320 rows, 0% empty, 3 distinct, range PRIJEM .. VYDAJ
        values: 'VYDAJ' (634,571) = Debit: funds withdrawn or spent from account; 'PRIJEM' (405,083) = Credit: funds received into account; 'VYBER' (16,666) = Withdrawal: cash taken out of account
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
        synonyms: [account balance, running balance, post-transaction balance]
        desc: "The account balance remaining after the transaction is processed."
      - id: amount
        expr: "SUM(amount)"
        synonyms: [transaction amount, value, transaction value]
        desc: "The monetary value of the transaction."
      - id: transaction_count
        expr: "COUNT(trans_id)"
        synonyms: [number of transactions, transaction volume, trans count]
        desc: "Number of individual banking transactions."
      - id: total_transaction_amount
        expr: "SUM(amount)"
        synonyms: [total amount, transaction value, gross transaction value]
        desc: "Sum of the monetary value of all transactions, regardless of direction."
      - id: average_transaction_amount
        expr: "AVG(amount)"
        synonyms: [avg transaction value, mean transaction amount, average ticket size]
        desc: "Mean monetary value per transaction."
      - id: max_transaction_amount
        expr: "MAX(amount)"
        synonyms: [largest transaction, peak transaction value, max amount]
        desc: "Largest single transaction value in the selected scope."
      - id: total_credit_amount
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN amount ELSE 0 END)"
        synonyms: [total inflows, money received, credits total]
        desc: "Sum of amounts received into accounts (type PRIJEM, credit)."
      - id: total_debit_amount
        expr: "SUM(CASE WHEN type IN ('VYDAJ', 'VYBER') THEN amount ELSE 0 END)"
        synonyms: [total outflows, money spent, debits total, withdrawals total]
        desc: "Sum of amounts withdrawn or spent from accounts (types VYDAJ debit and VYBER withdrawal)."
      - id: net_cash_flow
        expr: "SUM(CASE WHEN type = 'PRIJEM' THEN amount WHEN type IN ('VYDAJ', 'VYBER') THEN -amount ELSE 0 END)"
        synonyms: [net flow, net inflow, net balance movement]
        desc: "Total credits minus total debits and withdrawals; positive values mean net inflow."
      - id: average_account_balance_after_transaction
        expr: "AVG(balance)"
        synonyms: [average balance, avg remaining balance, mean account balance]
        desc: "Mean account balance remaining after transactions are processed."
      - id: active_account_count
        expr: "COUNT(DISTINCT account_id)"
        synonyms: [distinct accounts, accounts with activity, unique accounts]
        desc: "Number of distinct internal accounts with at least one transaction."
      - id: transactions_per_account
        expr: "COUNT(trans_id) * 1.0 / NULLIF(COUNT(DISTINCT account_id), 0)"
        synonyms: [activity per account, transaction frequency, avg transactions per account]
        desc: "Average number of transactions per active internal account."
      - id: interest_credited_amount
        expr: "SUM(CASE WHEN k_symbol = 'UROK' THEN amount ELSE 0 END)"
        synonyms: [interest income, interest paid to customers, UROK total]
        desc: "Total interest credited to accounts (k_symbol UROK)."
      - id: penalty_interest_amount
        expr: "SUM(CASE WHEN k_symbol = 'SANKC. UROK' THEN amount ELSE 0 END)"
        synonyms: [penalty interest, sanction interest, late charges]
        desc: "Total penalty interest charged to accounts (k_symbol SANKC. UROK)."
      - id: loan_repayment_amount
        expr: "SUM(CASE WHEN k_symbol = 'UVER' THEN amount ELSE 0 END)"
        synonyms: [loan payments, credit repayments, UVER total]
        desc: "Total loan repayments made from accounts (k_symbol UVER)."
      - id: pension_income_amount
        expr: "SUM(CASE WHEN k_symbol = 'DUCHOD' THEN amount ELSE 0 END)"
        synonyms: [pension receipts, retirement income, DUCHOD total]
        desc: "Total pension payments received into accounts (k_symbol DUCHOD)."
