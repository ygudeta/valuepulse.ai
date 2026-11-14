semantic_models:
  - table_name: customers
    name: "Debit Card Customer Base"
    type: Physical Table
    measures:
      - id: total_customers
        expr: "COUNT(CustomerID)"
        synonyms: [customer count, number of customers, customer records, customer base size]
        desc: "Count of customer records in the table, including any duplic..."
      - id: distinct_customers
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [unique customers, unique customer count, active customer base, distinct customer count]
        desc: "Count of unique customers based on CustomerID."
      - id: distinct_segments
        expr: "COUNT(DISTINCT Segment)"
        synonyms: [segment count, number of segments, customer tier count]
        desc: "Count of unique customer segments present in the customer ba..."
      - id: distinct_currencies
        expr: "COUNT(DISTINCT Currency)"
        synonyms: [currency count, number of currencies, currency variety]
        desc: "Count of unique currency codes associated with customers."
    dimensions:
      - id: Currency
        type: physical
        column: "Currency"
        column_in_sql: "Currency"
        synonyms: [currency code, monetary unit, denomination]
        role: SliceKey
      - id: Segment
        type: physical
        column: "Segment"
        column_in_sql: "Segment"
        synonyms: [customer segment, market segment, customer group]
        role: SliceKey
      - id: customer_id
        type: derived
        logic: "CustomerID"
        synonyms: [customer number, customer account ID, customer key, account ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - Currency (longtext)
      - CustomerID (bigint)
      - Segment (longtext)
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
        expr: "COUNT(DISTINCT GasStationID)"
        synonyms: [number of stations, total stations, station footprint, location count]
        desc: "Count of distinct gas station locations."
      - id: chain_count
        expr: "COUNT(DISTINCT ChainID)"
        synonyms: [number of chains, brand count, franchise count]
        desc: "Count of distinct gas station chains or brands."
      - id: country_count
        expr: "COUNT(DISTINCT Country)"
        synonyms: [number of countries, country coverage, geographic reach]
        desc: "Count of distinct countries with at least one gas station."
      - id: segment_count
        expr: "COUNT(DISTINCT Segment)"
        synonyms: [number of segments, market segment count, business segment count]
        desc: "Count of distinct market or business segments represented."
      - id: avg_stations_per_chain
        expr: "CAST(COUNT(DISTINCT GasStationID) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT ChainID), 0)"
        synonyms: [stations per brand, average chain size, chain density]
        desc: "Average number of gas stations per chain, calculated as dist..."
      - id: avg_stations_per_country
        expr: "CAST(COUNT(DISTINCT GasStationID) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT Country), 0)"
        synonyms: [stations per country, national station density, country station average]
        desc: "Average number of gas stations per country, calculated as di..."
      - id: avg_stations_per_segment
        expr: "CAST(COUNT(DISTINCT GasStationID) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT Segment), 0)"
        synonyms: [stations per market, segment station average, segment density]
        desc: "Average number of gas stations per market segment, calculate..."
      - id: avg_chains_per_country
        expr: "CAST(COUNT(DISTINCT CAST(ChainID AS TEXT) || '|' || Country) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT Country), 0)"
        synonyms: [brand presence per country, competitive intensity, chain diversity by country]
        desc: "Average number of distinct chains present per country, calcu..."
    dimensions:
      - id: Segment
        type: physical
        column: "Segment"
        column_in_sql: "Segment"
        synonyms: [market segment, business segment, customer category]
        role: SliceKey
      - id: Country
        type: physical
        column: "Country"
        column_in_sql: "Country"
        synonyms: [nation, country name, geographic region]
        role: SliceKey
      - id: chain_id
        type: derived
        logic: "ChainID"
        synonyms: [brand ID, franchise ID, chain identifier, brand code]
        role: MeasureCandidate
      - id: gas_station_id
        type: derived
        logic: "GasStationID"
        synonyms: [station ID, location ID, site ID, station key]
        role: MeasureCandidate
      - id: country_segment
        type: derived
        logic: "Country || ' - ' || Segment"
        synonyms: [country market, country segment combination, market by country]
        role: SliceKey
      - id: country_chain
        type: derived
        logic: "Country || ' - ' || CAST(ChainID AS TEXT)"
        synonyms: [country brand, brand by country, country chain combination]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - ChainID (bigint)
      - Country (longtext)
      - GasStationID (bigint)
      - Segment (longtext)
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.gasstations.GasStationID = debit_card_specializing.transactions_1k.GasStationID"
        cardinality: many_to_one
  - table_name: products
    name: "Product Catalog Reference Data"
    type: Physical Table
    measures:
      - id: product_count
        expr: "COUNT(DISTINCT ProductID)"
        synonyms: [number of products, distinct products, catalog size, SKU count]
        desc: "Number of distinct products in the catalog, counted by Produ..."
      - id: catalog_row_count
        expr: "COUNT(*)"
        synonyms: [row count, record count, total catalog entries]
        desc: "Total number of rows in the product catalog table."
      - id: avg_description_length
        expr: "AVG(LENGTH(Description))"
        synonyms: [avg description size, mean description length, average text length]
        desc: "Average number of characters in the product description text..."
    dimensions:
      - id: product_id
        type: derived
        logic: "ProductID"
        synonyms: [product key, item ID, SKU ID, product number]
        role: MeasureCandidate
      - id: product_description
        type: derived
        logic: "Description"
        synonyms: [product details, product text, item description, product name]
        role: SliceKey
      - id: description_length_band
        type: derived
        logic: "CASE WHEN LENGTH(Description) < 50 THEN 'Short' WHEN LENGTH(Description) < 150 THEN 'Medium' WHEN LENGTH(Description) < 400 THEN 'Long' ELSE 'Very Long' END"
        synonyms: [description size category, text length group, description richness]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - Description (longtext)
      - ProductID (bigint)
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
        synonyms: [unit price, cost, charge]
        desc: "The monetary price charged for the product or fuel in the tr..."
      - id: Amount
        expr: "SUM(Amount)"
        synonyms: [quantity, transaction amount, volume]
        desc: "The numeric quantity or monetary amount recorded for the tra..."
      - id: transaction_count
        expr: "COUNT(TransactionID)"
        synonyms: [number of transactions, transaction volume, total transactions]
        desc: "Number of individual debit card transaction records."
      - id: total_spend
        expr: "SUM(Price)"
        synonyms: [total amount spent, total transaction value, gross spend, total sales]
        desc: "Sum of the monetary price charged across all transactions."
      - id: average_transaction_value
        expr: "AVG(Price)"
        synonyms: [average spend per transaction, avg transaction amount, mean transaction value, average ticket size]
        desc: "Average monetary price charged per transaction."
      - id: min_transaction_value
        expr: "MIN(Price)"
        synonyms: [lowest transaction value, minimum spend]
        desc: "Smallest monetary price charged in a single transaction."
      - id: max_transaction_value
        expr: "MAX(Price)"
        synonyms: [highest transaction value, maximum spend, peak transaction amount]
        desc: "Largest monetary price charged in a single transaction."
      - id: total_quantity
        expr: "SUM(Amount)"
        synonyms: [total volume, total units purchased, total amount sold]
        desc: "Sum of the recorded quantity or volume purchased across all ..."
      - id: average_quantity_per_transaction
        expr: "AVG(Amount)"
        synonyms: [average units per transaction, avg purchase volume]
        desc: "Average quantity or volume purchased per transaction."
      - id: active_customer_count
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [unique customers, distinct customers, customer count]
        desc: "Number of distinct customers who made at least one transacti..."
      - id: active_card_count
        expr: "COUNT(DISTINCT CardID)"
        synonyms: [unique cards, distinct cards used, card count]
        desc: "Number of distinct payment cards used in at least one transa..."
      - id: active_gas_station_count
        expr: "COUNT(DISTINCT GasStationID)"
        synonyms: [unique stations, distinct gas stations, station count]
        desc: "Number of distinct gas stations where transactions occurred."
      - id: spend_per_customer
        expr: "CAST(SUM(Price) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [average customer spend, customer spend ratio, revenue per customer]
        desc: "Total monetary spend divided by the number of distinct custo..."
    dimensions:
      - id: transaction_date
        type: derived
        logic: "STR_TO_DATE(Date, '%Y-%m-%d')"
        synonyms: [purchase date, transaction day, date of transaction]
        role: TimeIndex
      - id: transaction_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(Date, '%Y-%m-%d')))"
        synonyms: [year, annual period]
        role: MeasureCandidate
      - id: transaction_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(Date, '%Y-%m-%d'))"
        synonyms: [month, monthly period, year-month]
        role: SliceKey
      - id: transaction_day_of_week
        type: derived
        logic: "DAYNAME(STR_TO_DATE(Date, '%Y-%m-%d'))"
        synonyms: [weekday, day name, day of week]
        role: SliceKey
      - id: is_weekend
        type: derived
        logic: "CASE WHEN DAY_OF_WEEK(DATE(STR_TO_DATE(Date, '%Y-%m-%d'))) IN (1, 7) THEN 'Weekend' ELSE 'Weekday' END"
        synonyms: [weekend vs weekday, day type]
        role: SliceKey
      - id: transaction_hour
        type: derived
        logic: "CAST(SUBSTRING(Time, 1, 2) AS INTEGER)"
        synonyms: [hour of day, purchase hour]
        role: MeasureCandidate
      - id: time_of_day_segment
        type: derived
        logic: "CASE WHEN CAST(SUBSTRING(Time, 1, 2) AS INTEGER) BETWEEN 5 AND 11 THEN 'Morning' WHEN CAST(SUBSTRING(Time, 1, 2) AS INTEGER) BETWEEN 12 AND 16 THEN 'Afternoon' WHEN CAST(SUBSTRING(Time, 1, 2) AS INTEGER) BETWEEN 17 AND 21 THEN 'Evening' ELSE 'Night' END"
        synonyms: [daypart, time band, part of day]
        role: SliceKey
      - id: price_band
        type: derived
        logic: "CASE WHEN Price < 50 THEN 'Low' WHEN Price < 200 THEN 'Medium' ELSE 'High' END"
        synonyms: [spend band, transaction value tier, amount tier]
        role: SliceKey
      - id: quantity_band
        type: derived
        logic: "CASE WHEN Amount < 10 THEN 'Small' WHEN Amount < 50 THEN 'Medium' ELSE 'Large' END"
        synonyms: [volume band, purchase size tier]
        role: SliceKey
      - id: product_id
        type: derived
        logic: "ProductID"
        synonyms: [product, item code, product code]
        role: MeasureCandidate
      - id: gas_station_id
        type: derived
        logic: "GasStationID"
        synonyms: [station, station ID, merchant location]
        role: MeasureCandidate
      - id: card_id
        type: derived
        logic: "CardID"
        synonyms: [payment card, card token, debit card]
        role: MeasureCandidate
      - id: customer_id
        type: derived
        logic: "CustomerID"
        synonyms: [customer, account ID, client ID]
        role: MeasureCandidate
      - id: transaction_id
        type: derived
        logic: "TransactionID"
        synonyms: [transaction number, transaction reference, record ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - Amount (bigint)
      - CardID (bigint)
      - CustomerID (bigint)
      - Date (longtext)
      - GasStationID (bigint)
      - Price (double)
      - ProductID (bigint)
      - Time (longtext)
      - TransactionID (bigint)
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
        synonyms: [usage, volume consumed, units used]
        desc: "The quantity of a resource or service used by a customer dur..."
      - id: total_consumption
        expr: "SUM(Consumption)"
        synonyms: [total spend, total usage, overall consumption, total volume]
        desc: "Sum of debit card consumption across all customers and month..."
      - id: average_monthly_consumption
        expr: "AVG(Consumption)"
        synonyms: [avg monthly spend, mean consumption, average usage per record, average monthly usage]
        desc: "Average consumption per customer-month record."
      - id: average_consumption_per_customer
        expr: "CAST(SUM(Consumption) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [spend per customer, average customer spend, usage per customer, ARPU proxy]
        desc: "Total consumption divided by the number of distinct customer..."
      - id: active_customer_count
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [distinct customers, unique customers, customer count, active users]
        desc: "Number of distinct customers with at least one consumption r..."
      - id: customer_month_record_count
        expr: "COUNT(*)"
        synonyms: [record count, number of transactions periods, row count, customer months]
        desc: "Number of customer-month consumption records."
      - id: max_monthly_consumption
        expr: "MAX(Consumption)"
        synonyms: [peak consumption, highest monthly usage, maximum spend]
        desc: "Highest single customer-month consumption value in the curre..."
      - id: min_monthly_consumption
        expr: "MIN(Consumption)"
        synonyms: [lowest consumption, minimum monthly usage, minimum spend]
        desc: "Lowest single customer-month consumption value in the curren..."
      - id: consumption_stddev
        expr: "STDDEV_SAMP(Consumption)"
        synonyms: [usage volatility, spend variability, consumption std dev]
        desc: "Sample standard deviation of customer-month consumption, ind..."
      - id: zero_consumption_record_count
        expr: "SUM(CASE WHEN Consumption = 0 THEN 1 ELSE 0 END)"
        synonyms: [inactive months, zero usage months, dormant records]
        desc: "Number of customer-month records with zero consumption, usef..."
    dimensions:
      - id: customer_id
        type: derived
        logic: "CustomerID"
        synonyms: [account id, customer number, client id]
        role: MeasureCandidate
      - id: consumption_date
        type: derived
        logic: "CASE WHEN LENGTH(Date) = 6 THEN STR_TO_DATE(Date || '01', '%Y%m%d') ELSE STR_TO_DATE(Date, '%Y-%m-%d') END"
        synonyms: [period start date, month start date, billing month]
        role: TimeIndex
      - id: year_month_label
        type: derived
        logic: "SUBSTRING(Date, 1, 4) || '-' || SUBSTRING(Date, 5, 2)"
        synonyms: [month, period, year-month, consumption month]
        role: SliceKey
      - id: consumption_year
        type: derived
        logic: "CAST(SUBSTRING(Date, 1, 4) AS UBIGINT)"
        synonyms: [year, fiscal year proxy, annual period]
        role: MeasureCandidate
      - id: consumption_quarter
        type: derived
        logic: "SUBSTRING(Date, 1, 4) || '-Q' || CEIL(CAST(CAST(SUBSTRING(Date, 5, 2) AS UBIGINT) AS REAL) / 3)"
        synonyms: [quarter, calendar quarter, qtr]
        role: SliceKey
      - id: consumption_month_number
        type: derived
        logic: "CAST(SUBSTRING(Date, 5, 2) AS UBIGINT)"
        synonyms: [month number, calendar month, seasonality month]
        role: MeasureCandidate
      - id: consumption_band
        type: derived
        logic: "CASE WHEN Consumption = 0 THEN 'Zero' WHEN Consumption < 100 THEN 'Low' WHEN Consumption < 1000 THEN 'Medium' ELSE 'High' END"
        synonyms: [usage tier, spend band, consumption category, usage level]
        role: SliceKey
      - id: is_zero_consumption
        type: derived
        logic: "CASE WHEN Consumption = 0 THEN 'Yes' ELSE 'No' END"
        synonyms: [inactive flag, zero usage indicator, dormant period flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - Consumption (double)
      - CustomerID (bigint)
      - Date (longtext)
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.yearmonth.CustomerID = debit_card_specializing.transactions_1k.CustomerID"
        cardinality: many_to_one
      - target_table: customers
        condition: "LEFT JOIN debit_card_specializing.customers ON debit_card_specializing.yearmonth.CustomerID = debit_card_specializing.customers.CustomerID"
        cardinality: many_to_one
