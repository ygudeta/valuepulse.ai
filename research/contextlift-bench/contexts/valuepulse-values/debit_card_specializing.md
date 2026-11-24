semantic_models:
  - table_name: customers
    name: "Debit Card Customer Base"
    type: Physical Table
    measures:
      - id: total_customers
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [customer count, number of customers, active accounts, account count]
        desc: "Count of distinct customer accounts in the table."
      - id: distinct_segment_count
        expr: "COUNT(DISTINCT Segment)"
        synonyms: [segment count, number of segments, tier count]
        desc: "Number of distinct customer segments represented in the data."
      - id: distinct_currency_count
        expr: "COUNT(DISTINCT Currency)"
        synonyms: [currency count, number of currencies, currency variety]
        desc: "Number of distinct currency codes associated with customer records."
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
      - id: customer_segment
        type: derived
        logic: "Segment"
        synonyms: [segment, customer tier, customer classification, market segment]
        role: SliceKey
      - id: currency_code
        type: derived
        logic: "Currency"
        synonyms: [currency, ISO currency, denomination, currency type]
        role: SliceKey
      - id: currency_group
        type: derived
        logic: "CASE WHEN Currency = 'USD' THEN 'USD' ELSE 'Non-USD' END"
        synonyms: [USD vs non-USD, currency category, domestic vs foreign currency]
        role: SliceKey
      - id: customer_id
        type: derived
        logic: "CustomerID"
        synonyms: [customer key, account ID, customer number, client ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Currency (longtext): The currency code or name in which a transaction or monetary amount is denominated.
        values: 'CZK' (30,459) = Czech koruna, the national currency of the Czech Republic.; 'EUR' (2,002) = Euro, the shared currency of eurozone countries.
      - CustomerID (bigint): The unique identifier assigned to each customer.
      - Segment (longtext): The customer or market segment to which a record is assigned for grouping and analysis.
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
        synonyms: [number of stations, total stations, station total, location count, network size]
        desc: "Count of gas station locations in the current selection."
      - id: distinct_chain_count
        expr: "COUNT(DISTINCT ChainID)"
        synonyms: [number of chains, brand count, franchise count, unique chains]
        desc: "Number of unique gas station chains or brands represented in the selection."
      - id: distinct_country_count
        expr: "COUNT(DISTINCT Country)"
        synonyms: [number of countries, country coverage, countries covered]
        desc: "Number of unique countries with at least one gas station in the selection."
      - id: distinct_segment_count
        expr: "COUNT(DISTINCT Segment)"
        synonyms: [number of segments, segment coverage, market segments count]
        desc: "Number of unique market or business segments represented in the selection."
      - id: avg_stations_per_chain
        expr: "CAST(COUNT(GasStationID) AS REAL) / NULLIF(COUNT(DISTINCT ChainID), 0)"
        synonyms: [stations per brand, average chain size, avg network size per chain]
        desc: "Average number of gas station locations per chain or brand, calculated as total stations divided by distinct chains."
      - id: avg_stations_per_country
        expr: "CAST(COUNT(GasStationID) AS REAL) / NULLIF(COUNT(DISTINCT Country), 0)"
        synonyms: [stations per country, country density, average country footprint]
        desc: "Average number of gas station locations per country, calculated as total stations divided by distinct countries."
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
      - id: chain_id
        type: derived
        logic: "ChainID"
        synonyms: [brand ID, franchise ID, chain identifier, brand code]
        role: MeasureCandidate
      - id: gas_station_id
        type: derived
        logic: "GasStationID"
        synonyms: [station ID, location ID, site ID, station identifier]
        role: MeasureCandidate
      - id: segment_by_country
        type: derived
        logic: "Country || ' - ' || Segment"
        synonyms: [country segment, market segment by country, country and segment]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - ChainID (bigint): The unique identifier for the gas station chain or brand to which a station belongs.
      - Country (longtext): The country in which the gas station is located.
        values: 'CZE' (4,836) = Czech Republic (ISO code); 'SVK' (880) = Slovakia (ISO code)
      - GasStationID (bigint): The unique identifier for an individual gas station location.
      - Segment (longtext): The market or business segment classification assigned to a gas station or its operations.
        values: 'Other' (2,392) = Miscellaneous segment not fitting other categories; 'Premium' (1,428) = High-end positioning with premium fuel and services; 'Noname' (1,005) = Unbranded station without a recognized brand name; 'Value for money' (597) = Budget-conscious positioning emphasizing affordable pricing and value; 'Discount' (294) = Lowest-price positioning focused on discounted fuel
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
        synonyms: [number of products, catalog size, product total, SKU count]
        desc: "Number of distinct products in the catalog."
      - id: products_with_description
        expr: "COUNT(DISTINCT CASE WHEN TRIM(Description) <> '' THEN ProductID END)"
        synonyms: [described products, products with details, documented products]
        desc: "Number of products that have a non-blank description."
      - id: description_coverage_pct
        expr: "CAST(100.0 * SUM(CASE WHEN TRIM(Description) <> '' THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [description completeness, description fill rate, description coverage]
        desc: "Percentage of catalog rows that contain a non-blank product description."
      - id: avg_description_length
        expr: "AVG(LENGTH(Description))"
        synonyms: [mean description length, average text length, avg description characters]
        desc: "Average number of characters in product descriptions."
      - id: max_description_length
        expr: "MAX(LENGTH(Description))"
        synonyms: [longest description, max description characters]
        desc: "Longest product description measured in characters."
      - id: avg_description_word_count
        expr: "AVG(LENGTH(TRIM(Description)) - LENGTH(REPLACE(TRIM(Description), ' ', '')) + 1)"
        synonyms: [average words per description, mean word count, avg description words]
        desc: "Average number of words in product descriptions, estimated by counting spaces."
    dimensions:
      - id: product_id
        type: derived
        logic: "ProductID"
        synonyms: [product key, SKU id, item id, product number]
        role: MeasureCandidate
      - id: product_id_band
        type: derived
        logic: "FLOOR(CAST((ProductID - 1) AS REAL) / 100) * 100 + 1 || '-' || FLOOR(CAST((ProductID - 1) AS REAL) / 100) * 100 + 100"
        synonyms: [product ID range, product code group, ID bucket]
        role: SliceKey
      - id: has_description
        type: derived
        logic: "CASE WHEN TRIM(Description) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [description present, documented flag, has details]
        role: SliceKey
      - id: description_length_band
        type: derived
        logic: "CASE WHEN LENGTH(Description) < 50 THEN 'Short' WHEN LENGTH(Description) < 150 THEN 'Medium' WHEN LENGTH(Description) < 300 THEN 'Long' ELSE 'Very Long' END"
        synonyms: [description size, text length category, detail level]
        role: SliceKey
      - id: description_word_count
        type: derived
        logic: "LENGTH(TRIM(Description)) - LENGTH(REPLACE(TRIM(Description), ' ', '')) + 1"
        synonyms: [word count, description words, text word count]
        role: MeasureCandidate
      - id: description_preview
        type: derived
        logic: "LEFT(Description, 100)"
        synonyms: [short description, description snippet, product summary text]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Description (longtext): A free-text narrative explaining the features, specifications, or details of the product.
      - ProductID (bigint): The unique identifier assigned to each product in the catalog.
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
      - id: total_transaction_spend
        expr: "SUM(Price)"
        synonyms: [total spend, total sales, gross transaction value, total revenue]
        desc: "Sum of the Price charged across all transactions in the selected scope."
      - id: average_transaction_value
        expr: "AVG(Price)"
        synonyms: [avg transaction value, average ticket size, mean transaction amount, average spend per transaction]
        desc: "Average Price per transaction line in the selected scope."
      - id: max_transaction_value
        expr: "MAX(Price)"
        synonyms: [largest transaction, peak transaction value, max spend]
        desc: "Highest single-transaction Price in the selected scope."
      - id: min_transaction_value
        expr: "MIN(Price)"
        synonyms: [smallest transaction, lowest transaction value, min spend]
        desc: "Lowest single-transaction Price in the selected scope."
      - id: total_quantity_sold
        expr: "SUM(Amount)"
        synonyms: [total units, total volume, total quantity purchased, units sold]
        desc: "Sum of the Amount (units purchased) across all transactions in the selected scope."
      - id: average_quantity_per_transaction
        expr: "AVG(Amount)"
        synonyms: [avg units per transaction, average basket quantity, mean quantity]
        desc: "Average number of units purchased per transaction."
      - id: average_price_per_unit
        expr: "CAST(SUM(Price) AS REAL) / NULLIF(SUM(Amount), 0)"
        synonyms: [weighted unit price, effective unit price, price per unit]
        desc: "Total Price divided by total Amount, giving the weighted average price per unit purchased."
      - id: transaction_count
        expr: "COUNT(TransactionID)"
        synonyms: [number of transactions, transaction volume, transaction total, txn count]
        desc: "Number of distinct transaction records."
      - id: distinct_customer_count
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [unique customers, active customers, customer count, buyers]
        desc: "Number of unique customers who made at least one transaction."
      - id: distinct_card_count
        expr: "COUNT(DISTINCT CardID)"
        synonyms: [unique cards, active cards, card count]
        desc: "Number of unique payment cards used in transactions."
      - id: distinct_gas_station_count
        expr: "COUNT(DISTINCT GasStationID)"
        synonyms: [unique stations, active stations, station count, location count]
        desc: "Number of unique gas station locations with transactions."
      - id: distinct_product_count
        expr: "COUNT(DISTINCT ProductID)"
        synonyms: [unique products, product count, sku count, product variety]
        desc: "Number of unique products sold."
      - id: transactions_per_customer
        expr: "CAST(COUNT(TransactionID) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [purchase frequency, avg transactions per customer, visit frequency]
        desc: "Average number of transactions per distinct customer."
      - id: spend_per_customer
        expr: "CAST(SUM(Price) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [customer spend, average customer value, revenue per customer, ARPU]
        desc: "Total Price divided by distinct customer count, giving average customer spend in the scope."
      - id: spend_per_card
        expr: "CAST(SUM(Price) AS REAL) / NULLIF(COUNT(DISTINCT CardID), 0)"
        synonyms: [card spend, spend per payment instrument, average card spend]
        desc: "Total Price divided by distinct card count, giving average spend per payment card."
    dimensions:
      - id: transaction_date
        type: derived
        logic: "DATE(Date)"
        synonyms: [sale date, purchase date, date of transaction, day]
        role: TimeIndex
      - id: transaction_month
        type: derived
        logic: "STRFTIME('%Y-%m', DATE(Date))"
        synonyms: [month, monthly period, year month, transaction period]
        role: SliceKey
      - id: transaction_year
        type: derived
        logic: "YEAR(DATE(Date))"
        synonyms: [year, fiscal year, calendar year]
        role: MeasureCandidate
      - id: day_of_week
        type: derived
        logic: "DAYNAME(DATE(Date))"
        synonyms: [weekday, day name, dow]
        role: SliceKey
      - id: weekday_weekend_flag
        type: derived
        logic: "CASE WHEN DAY_OF_WEEK(DATE(Date)) IN (1, 7) THEN 'Weekend' ELSE 'Weekday' END"
        synonyms: [weekend flag, day type, weekend indicator]
        role: SliceKey
      - id: transaction_hour
        type: derived
        logic: "HOUR(Time)"
        synonyms: [hour of day, time hour, hour]
        role: MeasureCandidate
      - id: time_of_day_band
        type: derived
        logic: "CASE WHEN HOUR(Time) BETWEEN 0 AND 5 THEN 'Overnight' WHEN HOUR(Time) BETWEEN 6 AND 11 THEN 'Morning' WHEN HOUR(Time) BETWEEN 12 AND 17 THEN 'Afternoon' ELSE 'Evening' END"
        synonyms: [daypart, time period, part of day, time bucket]
        role: SliceKey
      - id: price_band
        type: derived
        logic: "CASE WHEN Price < 20 THEN 'Low' WHEN Price < 50 THEN 'Medium' WHEN Price < 100 THEN 'High' ELSE 'Very High' END"
        synonyms: [spend tier, ticket size band, transaction size category, price tier]
        role: SliceKey
      - id: quantity_band
        type: derived
        logic: "CASE WHEN Amount = 1 THEN 'Single Unit' WHEN Amount BETWEEN 2 AND 5 THEN 'Small' WHEN Amount BETWEEN 6 AND 10 THEN 'Medium' ELSE 'Large' END"
        synonyms: [volume band, purchase size, quantity tier, basket size category]
        role: SliceKey
      - id: product_id
        type: derived
        logic: "ProductID"
        synonyms: [product code, sku, item id, product key]
        role: MeasureCandidate
      - id: gas_station_id
        type: derived
        logic: "GasStationID"
        synonyms: [station id, location id, store id, site id]
        role: MeasureCandidate
      - id: card_id
        type: derived
        logic: "CardID"
        synonyms: [card token, payment card id, instrument id]
        role: MeasureCandidate
      - id: customer_id
        type: derived
        logic: "CustomerID"
        synonyms: [client id, account id, buyer id, customer key]
        role: MeasureCandidate
      - id: transaction_id
        type: derived
        logic: "TransactionID"
        synonyms: [transaction key, receipt id, txn id, order id]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Amount (bigint): The quantity of the product purchased in a single transaction.
      - CardID (bigint): The unique identifier for the payment card used in a transaction.
      - CustomerID (bigint): The unique identifier for the customer who made the transaction.
      - Date (longtext): The calendar date on which the transaction occurred.
      - GasStationID (bigint): The unique identifier for the gas station location where the transaction occurred.
      - Price (double) [unit: USD]: The unit or total price charged for the product in a transaction.
      - ProductID (bigint): The unique identifier for the product sold in a transaction.
      - Time (longtext): The time of day when the transaction occurred.
      - TransactionID (bigint): The unique identifier for a single fuel or product transaction.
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
        synonyms: [total usage, total volume, overall consumption, consumption volume]
        desc: "Sum of consumption volume across all customers and periods."
      - id: average_consumption_per_record
        expr: "AVG(Consumption)"
        synonyms: [avg consumption, mean usage per record, average usage]
        desc: "Mean consumption value per row (customer-period record)."
      - id: average_consumption_per_customer
        expr: "CAST(SUM(Consumption) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [spend per customer, consumption per account, average customer spend, ARPU proxy]
        desc: "Total consumption divided by the number of distinct customers, showing average spend per customer."
      - id: active_customers
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [unique customers, customer count, distinct customers, active accounts]
        desc: "Count of distinct customers with recorded consumption activity in the selected period."
      - id: consumption_record_count
        expr: "COUNT(*)"
        synonyms: [record count, number of records, activity count, transaction rows]
        desc: "Number of customer-period consumption records."
      - id: max_consumption
        expr: "MAX(Consumption)"
        synonyms: [peak consumption, highest usage, max usage]
        desc: "Highest single consumption value recorded in the selected scope."
      - id: min_consumption
        expr: "MIN(Consumption)"
        synonyms: [lowest consumption, minimum usage, min usage]
        desc: "Lowest single consumption value recorded in the selected scope."
    dimensions:
      - id: customer_id
        type: derived
        logic: "CustomerID"
        synonyms: [customer, account ID, client ID]
        role: MeasureCandidate
      - id: year
        type: derived
        logic: "CAST(LEFT(Date, 4) AS UBIGINT)"
        synonyms: [consumption year, calendar year, fiscal year]
        role: MeasureCandidate
      - id: month_number
        type: derived
        logic: "CAST(SUBSTRING(Date, 5, 2) AS UBIGINT)"
        synonyms: [month index, month of year, calendar month number]
        role: MeasureCandidate
      - id: year_month
        type: derived
        logic: "LEFT(Date, 4) || '-' || SUBSTRING(Date, 5, 2)"
        synonyms: [period, month, year-month, monthly period]
        role: SliceKey
      - id: month_name
        type: derived
        logic: "STRFTIME('%B', STR_TO_DATE(LEFT(Date, 6) || '01', '%Y%m%d'))"
        synonyms: [month, calendar month, month label]
        role: SliceKey
      - id: quarter
        type: derived
        logic: "LEFT(Date, 4) || '-Q' || CEIL(CAST(CAST(SUBSTRING(Date, 5, 2) AS UBIGINT) AS REAL) / 3)"
        synonyms: [quarter, calendar quarter, fiscal quarter]
        role: SliceKey
      - id: season
        type: derived
        logic: "CASE WHEN CAST(SUBSTRING(Date, 5, 2) AS UBIGINT) IN (12, 1, 2) THEN 'Winter' WHEN CAST(SUBSTRING(Date, 5, 2) AS UBIGINT) IN (3, 4, 5) THEN 'Spring' WHEN CAST(SUBSTRING(Date, 5, 2) AS UBIGINT) IN (6, 7, 8) THEN 'Summer' ELSE 'Autumn' END"
        synonyms: [seasonality group, season of year, seasonal period]
        role: SliceKey
      - id: consumption_band
        type: derived
        logic: "CASE WHEN Consumption IS NULL THEN 'Unknown' WHEN Consumption < 1000 THEN 'Low' WHEN Consumption < 10000 THEN 'Medium' ELSE 'High' END"
        synonyms: [usage tier, spend band, consumption level, usage segment]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - Consumption (double): The quantity of a resource or service used by a customer during a given period.
      - CustomerID (bigint): The unique identifier assigned to a customer account.
      - Date (longtext): The calendar date on which the consumption activity was recorded.
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.yearmonth.CustomerID = debit_card_specializing.transactions_1k.CustomerID"
        cardinality: many_to_one
      - target_table: customers
        condition: "LEFT JOIN debit_card_specializing.customers ON debit_card_specializing.yearmonth.CustomerID = debit_card_specializing.customers.CustomerID"
        cardinality: many_to_one
