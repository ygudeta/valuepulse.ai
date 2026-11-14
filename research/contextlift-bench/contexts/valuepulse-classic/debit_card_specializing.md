semantic_models:
  - table_name: customers
    name: "Debit Card Customer Base"
    type: Physical Table
    measures:
      - id: customer_count
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [number of customers, active accounts, customer total, unique customers]
        desc: "Number of distinct customers (accounts) in the table."
      - id: czk_customer_count
        expr: "COUNT(DISTINCT CASE WHEN Currency = 'CZK' THEN CustomerID END)"
        synonyms: [Czech koruna customers, CZK accounts, domestic currency customers]
        desc: "Number of distinct customers whose Currency is CZK (Czech koruna)."
      - id: eur_customer_count
        expr: "COUNT(DISTINCT CASE WHEN Currency = 'EUR' THEN CustomerID END)"
        synonyms: [Euro customers, EUR accounts, eurozone currency customers]
        desc: "Number of distinct customers whose Currency is EUR (Euro)."
      - id: czk_customer_share
        expr: "CAST(COUNT(DISTINCT CASE WHEN Currency = 'CZK' THEN CustomerID END) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [CZK percentage, Czech koruna mix, domestic currency share]
        desc: "Share of distinct customers whose Currency is CZK, as a proportion of all distinct customers."
    dimensions:
      - id: Currency
        type: physical
        column: "Currency"
        column_in_sql: "Currency"
        synonyms: [currency code, denomination, currency type]
        role: SliceKey
      - id: Segment
        type: physical
        column: "Segment"
        column_in_sql: "Segment"
        synonyms: [customer segment, market segment, cohort group]
        role: SliceKey
      - id: currency_code
        type: derived
        logic: "Currency"
        synonyms: [currency, ISO currency, denomination, currency code]
        role: SliceKey
      - id: currency_name
        type: derived
        logic: "CASE WHEN Currency = 'CZK' THEN 'Czech Koruna' WHEN Currency = 'EUR' THEN 'Euro' ELSE 'Other' END"
        synonyms: [currency description, currency label, money type]
        role: SliceKey
      - id: customer_segment
        type: derived
        logic: "Segment"
        synonyms: [segment, customer tier, customer class, market segment, customer category]
        role: SliceKey
      - id: customer_id
        type: derived
        logic: "CustomerID"
        synonyms: [customer key, account ID, customer number, client ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Currency (longtext): The currency code or name in which a transaction or monetary amount is denominated.
        observed: 32,461 rows, 0% empty, 2 distinct, range CZK .. EUR
        values: 'CZK' (30,459) = Czech koruna, the national currency of the Czech Republic.; 'EUR' (2,002) = Euro, the shared currency of eurozone countries.
      - CustomerID (bigint): The unique identifier assigned to each customer.
        observed: 32,461 rows, 0% empty, 32,461 distinct
      - Segment (longtext): The customer or market segment to which a record is assigned for grouping and analysis.
        observed: 32,461 rows, 0% empty, 3 distinct
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.customers.CustomerID = debit_card_specializing.transactions_1k.CustomerID"
        cardinality: many_to_one
      - target_table: yearmonth
        condition: "LEFT JOIN debit_card_specializing.yearmonth ON debit_card_specializing.customers.CustomerID = debit_card_specializing.yearmonth.CustomerID"
        cardinality: many_to_one
  - table_name: gasstations
    name: "Gas Station Network Directory"
    type: Physical Table
    measures:
      - id: station_count
        expr: "COUNT(GasStationID)"
        synonyms: [number of stations, station total, gas station count, network size]
        desc: "Number of gas station locations in the selection."
      - id: chain_count
        expr: "COUNT(DISTINCT ChainID)"
        synonyms: [distinct chains, brand count, number of chains, franchise count]
        desc: "Number of distinct gas station chains or brands with at least one station in the selection."
      - id: stations_per_chain
        expr: "CAST(COUNT(GasStationID) AS REAL) / NULLIF(COUNT(DISTINCT ChainID), 0)"
        synonyms: [average stations per chain, chain density, avg stations per brand]
        desc: "Average number of gas stations per distinct chain in the selection."
      - id: czech_station_count
        expr: "COUNT(CASE WHEN Country = 'CZE' THEN GasStationID END)"
        synonyms: [CZE stations, Czech stations, Czech Republic station count]
        desc: "Number of gas stations located in the Czech Republic (CZE)."
      - id: slovak_station_count
        expr: "COUNT(CASE WHEN Country = 'SVK' THEN GasStationID END)"
        synonyms: [SVK stations, Slovak stations, Slovakia station count]
        desc: "Number of gas stations located in Slovakia (SVK)."
      - id: premium_station_count
        expr: "COUNT(CASE WHEN Segment = 'Premium' THEN GasStationID END)"
        synonyms: [high-end stations, premium stations, premium segment count]
        desc: "Number of gas stations with the Premium segment, meaning high-end positioning with premium fuel and services."
      - id: budget_station_count
        expr: "COUNT(CASE WHEN Segment IN ('Discount', 'Value for money') THEN GasStationID END)"
        synonyms: [low-price stations, discount and value stations, affordable station count]
        desc: "Number of gas stations in the Discount or Value for money segments, which emphasize lowest or affordable pricing."
      - id: unbranded_station_count
        expr: "COUNT(CASE WHEN Segment = 'Noname' THEN GasStationID END)"
        synonyms: [noname stations, non-branded stations, independent station count]
        desc: "Number of gas stations in the Noname segment, meaning unbranded stations without a recognized brand name."
      - id: premium_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN Segment = 'Premium' THEN GasStationID END) AS REAL) / NULLIF(COUNT(GasStationID), 0)"
        synonyms: [premium percentage, premium mix, share of premium stations]
        desc: "Percentage of gas stations in the selection that belong to the Premium segment."
      - id: budget_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN Segment IN ('Discount', 'Value for money') THEN GasStationID END) AS REAL) / NULLIF(COUNT(GasStationID), 0)"
        synonyms: [budget percentage, discount mix, share of budget stations]
        desc: "Percentage of gas stations in the selection that belong to the Discount or Value for money segments."
    dimensions:
      - id: Segment
        type: physical
        column: "Segment"
        column_in_sql: "Segment"
        synonyms: [market segment, business segment, classification]
        role: SliceKey
      - id: Country
        type: physical
        column: "Country"
        column_in_sql: "Country"
        synonyms: [nation, country name, location country]
        role: SliceKey
      - id: segment_group
        type: derived
        logic: "CASE WHEN Segment = 'Premium' THEN 'Premium' WHEN Segment IN ('Discount', 'Value for money') THEN 'Budget' WHEN Segment = 'Noname' THEN 'Unbranded' ELSE 'Other' END"
        synonyms: [positioning group, segment category, price positioning]
        role: SliceKey
      - id: country_code
        type: derived
        logic: "Country"
        synonyms: [country, ISO country, nation code]
        role: SliceKey
      - id: country_name
        type: derived
        logic: "CASE WHEN Country = 'CZE' THEN 'Czech Republic' WHEN Country = 'SVK' THEN 'Slovakia' ELSE Country END"
        synonyms: [country, market country, nation]
        role: SliceKey
      - id: chain_id
        type: derived
        logic: "ChainID"
        synonyms: [brand ID, franchise ID, chain identifier]
        role: MeasureCandidate
      - id: gas_station_id
        type: derived
        logic: "GasStationID"
        synonyms: [station ID, location ID, site ID]
        role: MeasureCandidate
      - id: is_unbranded
        type: derived
        logic: "CASE WHEN Segment = 'Noname' THEN 'Unbranded' ELSE 'Branded or Other' END"
        synonyms: [unbranded flag, brand status, branded vs unbranded]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - ChainID (bigint): The unique identifier for the gas station chain or brand to which a station belongs.
        observed: 5,716 rows, 0% empty, 233 distinct, range 1 .. 290
      - Country (longtext): The country in which the gas station is located.
        observed: 5,716 rows, 0% empty, 2 distinct, range CZE .. SVK
        values: 'CZE' (4,836) = Czech Republic (ISO code); 'SVK' (880) = Slovakia (ISO code)
      - GasStationID (bigint): The unique identifier for an individual gas station location.
        observed: 5,716 rows, 0% empty, 5,716 distinct, range 44 .. 5772
      - Segment (longtext): The market or business segment classification assigned to a gas station or its operations.
        observed: 5,716 rows, 0% empty, 5 distinct, range Discount .. Value for money
        values: 'Other' (2,392) = Miscellaneous segment not fitting other categories; 'Premium' (1,428) = High-end positioning with premium fuel and services; 'Noname' (1,005) = Unbranded station without a recognized brand name; 'Value for money' (597) = Budget-conscious positioning emphasizing affordable pricing and value; 'Discount' (294) = Lowest-price positioning focused on discounted fuel
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.gasstations.GasStationID = debit_card_specializing.transactions_1k.GasStationID"
        cardinality: many_to_one
  - table_name: products
    name: "Product Catalog Reference Data"
    type: Physical Table
    measures:
      - id: total_products
        expr: "COUNT(*)"
        synonyms: [product count, catalog size, number of products, item count]
        desc: "Count of all product catalog rows."
      - id: distinct_product_ids
        expr: "COUNT(DISTINCT ProductID)"
        synonyms: [unique products, unique product IDs, distinct SKUs]
        desc: "Count of unique ProductID values in the catalog."
      - id: distinct_product_descriptions
        expr: "COUNT(DISTINCT Description)"
        synonyms: [unique descriptions, distinct product text, unique product narratives]
        desc: "Count of unique product description texts. Comparing this with Distinct Product IDs shows how many products share identical descriptions."
      - id: avg_description_length
        expr: "AVG(LENGTH(Description))"
        synonyms: [average description size, mean description length, avg text length]
        desc: "Average number of characters in the product description text."
    dimensions:
      - id: product_id
        type: derived
        logic: "ProductID"
        synonyms: [product key, SKU, item ID, product code]
        role: MeasureCandidate
      - id: product_description
        type: derived
        logic: "Description"
        synonyms: [product name, product details, item description, product narrative]
        role: SliceKey
      - id: product_id_range
        type: derived
        logic: "CASE WHEN ProductID BETWEEN 1 AND 150 THEN '001-150' WHEN ProductID BETWEEN 151 AND 300 THEN '151-300' WHEN ProductID BETWEEN 301 AND 450 THEN '301-450' WHEN ProductID BETWEEN 451 AND 630 THEN '451-630' ELSE 'Other' END"
        synonyms: [product ID group, product ID band, SKU range]
        role: SliceKey
      - id: description_initial_letter
        type: derived
        logic: "UPPER(LEFT(Description, 1))"
        synonyms: [description first letter, alphabetical group, name starting letter]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Description (longtext): A free-text narrative explaining the features, specifications, or details of the product.
        observed: 591 rows, 0% empty, 523 distinct, range **Acquirer Event Fee** .. Zprostredk.p
      - ProductID (bigint): The unique identifier assigned to each product in the catalog.
        observed: 591 rows, 0% empty, 591 distinct, range 1 .. 630
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.products.ProductID = debit_card_specializing.transactions_1k.ProductID"
        cardinality: many_to_one
  - table_name: transactions_1k
    name: "Debit Card Transactions Sample"
    type: Physical Table
    measures:
      - id: Price
        expr: "SUM(Price)"
        synonyms: [cost, unit price, sale price]
        desc: "The unit or total price charged for the product in a transaction."
      - id: Amount
        expr: "SUM(Amount)"
        synonyms: [quantity, volume, units purchased]
        desc: "The quantity of the product purchased in a single transaction."
      - id: transaction_count
        expr: "COUNT(TransactionID)"
        synonyms: [number of transactions, transaction volume, total transactions]
        desc: "Number of debit card transactions in the sample."
      - id: total_spend
        expr: "SUM(Price)"
        synonyms: [total amount, total transaction value, gross spend, total sales]
        desc: "Sum of the Price values across all transactions, in USD."
      - id: average_transaction_value
        expr: "AVG(Price)"
        synonyms: [average ticket size, avg transaction amount, mean transaction value]
        desc: "Average Price per transaction, in USD."
      - id: maximum_transaction_value
        expr: "MAX(Price)"
        synonyms: [highest transaction amount, peak transaction value]
        desc: "Largest Price recorded for a single transaction, in USD."
      - id: total_quantity
        expr: "SUM(Amount)"
        synonyms: [total units, total volume, total items purchased]
        desc: "Sum of the purchased quantity (Amount) across all transactions."
      - id: average_quantity_per_transaction
        expr: "AVG(Amount)"
        synonyms: [average units per transaction, avg purchase volume]
        desc: "Average purchased quantity (Amount) per transaction."
      - id: maximum_quantity_per_transaction
        expr: "MAX(Amount)"
        synonyms: [peak units in a transaction, largest purchase quantity]
        desc: "Largest purchased quantity (Amount) recorded for a single transaction."
      - id: distinct_customers
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [unique customers, active customers, customer count]
        desc: "Count of unique customers who made at least one transaction."
      - id: distinct_cards
        expr: "COUNT(DISTINCT CardID)"
        synonyms: [unique cards, cards used, card count]
        desc: "Count of unique payment cards used in transactions."
      - id: distinct_gas_stations
        expr: "COUNT(DISTINCT GasStationID)"
        synonyms: [unique stations, station count, active locations]
        desc: "Count of unique gas station locations where transactions occurred."
      - id: distinct_products
        expr: "COUNT(DISTINCT ProductID)"
        synonyms: [unique products, product count, product mix size]
        desc: "Count of unique products sold across transactions."
      - id: transactions_per_customer
        expr: "CAST(COUNT(TransactionID) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [purchase frequency, transactions per shopper, customer frequency]
        desc: "Average number of transactions per distinct customer."
      - id: transactions_per_card
        expr: "CAST(COUNT(TransactionID) AS REAL) / NULLIF(COUNT(DISTINCT CardID), 0)"
        synonyms: [card usage rate, card transaction frequency]
        desc: "Average number of transactions per distinct payment card."
    dimensions:
      - id: transaction_date
        type: derived
        logic: "DATE(Date)"
        synonyms: [sale date, purchase date, day]
        role: TimeIndex
      - id: day_of_week
        type: derived
        logic: "DAYNAME(DATE(Date))"
        synonyms: [weekday, day name]
        role: SliceKey
      - id: transaction_time
        type: derived
        logic: "Time"
        synonyms: [time of day, purchase time]
        role: SliceKey
      - id: quantity_band
        type: derived
        logic: "CASE WHEN Amount = 0 THEN 'Zero' WHEN Amount BETWEEN 1 AND 10 THEN '1-10' WHEN Amount BETWEEN 11 AND 100 THEN '11-100' ELSE 'Over 100' END"
        synonyms: [quantity bucket, purchase size category, volume band]
        role: SliceKey
      - id: transaction_id
        type: derived
        logic: "TransactionID"
        synonyms: [transaction key, transaction number]
        role: MeasureCandidate
      - id: customer_id
        type: derived
        logic: "CustomerID"
        synonyms: [customer account, shopper ID, account ID]
        role: MeasureCandidate
      - id: card_id
        type: derived
        logic: "CardID"
        synonyms: [card token, payment card ID]
        role: MeasureCandidate
      - id: gas_station_id
        type: derived
        logic: "GasStationID"
        synonyms: [station ID, location ID, store ID]
        role: MeasureCandidate
      - id: product_id
        type: derived
        logic: "ProductID"
        synonyms: [product code, SKU, item ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Amount (bigint): The quantity of the product purchased in a single transaction.
        observed: 1,000 rows, 0% empty, 83 distinct, range 0 .. 264
      - CardID (bigint): The unique identifier for the payment card used in a transaction.
        observed: 1,000 rows, 0% empty, 902 distinct
      - CustomerID (bigint): The unique identifier for the customer who made the transaction.
        observed: 1,000 rows, 0% empty, 517 distinct
      - Date (longtext): The calendar date on which the transaction occurred.
        observed: 1,000 rows, 0% empty, 4 distinct, range 2012-08-23 .. 2012-08-26, format YYYY-MM-DD
      - GasStationID (bigint): The unique identifier for the gas station location where the transaction occurred.
        observed: 1,000 rows, 0% empty, 437 distinct, range 48 .. 5481
      - Price (double) [unit: USD]: The unit or total price charged for the product in a transaction.
        observed: 1,000 rows, 0% empty, 930 distinct, unit USD
      - ProductID (bigint): The unique identifier for the product sold in a transaction.
        observed: 1,000 rows, 0% empty, 28 distinct, range 2 .. 352
      - Time (longtext): The time of day when the transaction occurred.
        observed: 1,000 rows, 0% empty, 599 distinct
      - TransactionID (bigint): The unique identifier for a single fuel or product transaction.
        observed: 1,000 rows, 0% empty, 1,000 distinct, range 1 .. 1000
    joins:
      - target_table: products
        condition: "LEFT JOIN debit_card_specializing.products ON debit_card_specializing.transactions_1k.ProductID = debit_card_specializing.products.ProductID"
        cardinality: many_to_one
      - target_table: yearmonth
        condition: "LEFT JOIN debit_card_specializing.yearmonth ON debit_card_specializing.transactions_1k.CustomerID = debit_card_specializing.yearmonth.CustomerID"
        cardinality: many_to_one
      - target_table: customers
        condition: "LEFT JOIN debit_card_specializing.customers ON debit_card_specializing.transactions_1k.CustomerID = debit_card_specializing.customers.CustomerID"
        cardinality: many_to_one
      - target_table: gasstations
        condition: "LEFT JOIN debit_card_specializing.gasstations ON debit_card_specializing.transactions_1k.GasStationID = debit_card_specializing.gasstations.GasStationID"
        cardinality: many_to_one
  - table_name: yearmonth
    name: "Monthly Debit Card Spending Summary"
    type: Physical Table
    measures:
      - id: Consumption
        expr: "SUM(Consumption)"
        synonyms: [usage, usage amount, consumed quantity]
        desc: "The quantity of a resource or service used by a customer during a given period."
      - id: total_consumption
        expr: "SUM(Consumption)"
        synonyms: [total usage, total consumption volume, overall consumption]
        desc: "Sum of consumption volume across all customer-month records."
      - id: average_consumption_per_record
        expr: "AVG(Consumption)"
        synonyms: [average consumption, mean consumption, avg usage per record]
        desc: "Average consumption value per customer-month record."
      - id: average_consumption_per_customer
        expr: "CAST(SUM(Consumption) AS REAL) / COUNT(DISTINCT CustomerID)"
        synonyms: [spend per customer, consumption per account, average customer usage]
        desc: "Total consumption divided by the number of distinct customers in the selected slice."
      - id: distinct_customers
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [active customers, unique customers, customer count]
        desc: "Count of unique customer accounts with consumption activity."
      - id: record_count
        expr: "COUNT(*)"
        synonyms: [row count, number of records, activity count]
        desc: "Number of customer-month consumption records."
      - id: negative_consumption_records
        expr: "SUM(CASE WHEN Consumption < 0 THEN 1 ELSE 0 END)"
        synonyms: [negative usage count, credit records, reversal count]
        desc: "Count of records where consumption is below zero, which may indicate reversals or credits."
      - id: max_consumption
        expr: "MAX(Consumption)"
        synonyms: [peak consumption, highest usage, max usage]
        desc: "Highest consumption value recorded for a customer-month."
    dimensions:
      - id: consumption_year
        type: derived
        logic: "SUBSTRING(Date, 1, 4)"
        synonyms: [year, activity year, reporting year]
        role: SliceKey
      - id: consumption_month
        type: derived
        logic: "SUBSTRING(Date, 5, 2)"
        synonyms: [month, month number, seasonal month]
        role: SliceKey
      - id: consumption_month_start_date
        type: derived
        logic: "STR_TO_DATE(Date || '01', '%Y%m%d')"
        synonyms: [month start, period start date, month date]
        role: TimeIndex
      - id: consumption_quarter
        type: derived
        logic: "CASE WHEN SUBSTRING(Date, 5, 2) IN ('01', '02', '03') THEN 'Q1' WHEN SUBSTRING(Date, 5, 2) IN ('04', '05', '06') THEN 'Q2' WHEN SUBSTRING(Date, 5, 2) IN ('07', '08', '09') THEN 'Q3' ELSE 'Q4' END"
        synonyms: [quarter, seasonal quarter, fiscal quarter]
        role: SliceKey
      - id: consumption_volume_band
        type: derived
        logic: "CASE WHEN Consumption < 0 THEN 'Negative' WHEN Consumption < 10000 THEN '0 - 9,999' WHEN Consumption < 100000 THEN '10,000 - 99,999' WHEN Consumption < 1000000 THEN '100,000 - 999,999' ELSE '1,000,000 and above' END"
        synonyms: [usage band, spend tier, consumption tier, volume segment]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Consumption (double): The quantity of a resource or service used by a customer during a given period.
        observed: 383,282 rows, 0% empty, 279,091 distinct, range -582092.86 .. 2052187.11
      - CustomerID (bigint): The unique identifier assigned to a customer account.
        observed: 383,282 rows, 0% empty, 30,566 distinct, range 5 .. 52353
      - Date (longtext): The calendar date on which the consumption activity was recorded.
        observed: 383,282 rows, 0% empty, 21 distinct, range 201112 .. 201311, format YYYYMM
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.yearmonth.CustomerID = debit_card_specializing.transactions_1k.CustomerID"
        cardinality: many_to_one
      - target_table: customers
        condition: "LEFT JOIN debit_card_specializing.customers ON debit_card_specializing.yearmonth.CustomerID = debit_card_specializing.customers.CustomerID"
        cardinality: many_to_one
