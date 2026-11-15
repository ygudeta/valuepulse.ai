semantic_models:
  - table_name: customers
    name: "Debit Card Customer Base"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Currency (longtext): Currency (confirmed by a person)
        observed: 32,461 rows, 0% empty, 2 distinct, range CZK .. EUR
        values: 'CZK' (30,459) = Czech koruna, the national currency of the Czech Republic.; 'EUR' (2,002) = Euro, the shared currency of eurozone countries.
      - CustomerID (bigint): identification of the customer (confirmed by a person)
        observed: 32,461 rows, 0% empty, 32,461 distinct
      - Segment (longtext): client segment (confirmed by a person)
        observed: 32,461 rows, 0% empty, 3 distinct
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.customers.CustomerID = debit_card_specializing.transactions_1k.CustomerID"
        cardinality: many_to_one
      - target_table: yearmonth
        condition: "LEFT JOIN debit_card_specializing.yearmonth ON debit_card_specializing.customers.CustomerID = debit_card_specializing.yearmonth.CustomerID"
        cardinality: many_to_one
    measures:
      - id: total_customers
        expr: "COUNT(CustomerID)"
        synonyms: [customer base size, number of customers, customer count, total accounts holders]
        desc: "Count of customer records in the register, representing the overall customer base size."
      - id: czk_customers
        expr: "COUNT(CASE WHEN Currency = 'CZK' THEN CustomerID END)"
        synonyms: [Czech koruna customers, CZK customer count, koruna account holders]
        desc: "Count of customers whose monetary transactions are denominated in Czech koruna (CZK)."
      - id: eur_customers
        expr: "COUNT(CASE WHEN Currency = 'EUR' THEN CustomerID END)"
        synonyms: [euro customers, EUR customer count, euro account holders]
        desc: "Count of customers whose monetary transactions are denominated in euro (EUR)."
      - id: eur_customer_share_pct
        expr: "ROUND(CAST(100.0 * COUNT(CASE WHEN Currency = 'EUR' THEN CustomerID END) AS REAL) / NULLIF(COUNT(CustomerID), 0), 2)"
        synonyms: [euro share, percent EUR customers, EUR mix]
        desc: "Percentage of all customers whose transactions are denominated in euro (EUR)."
      - id: distinct_segments
        expr: "COUNT(DISTINCT Segment)"
        synonyms: [segment count, number of segments, customer groupings]
        desc: "Number of distinct customer segments present in the register."
      - id: distinct_currencies
        expr: "COUNT(DISTINCT Currency)"
        synonyms: [currency count, number of currencies, currency variety]
        desc: "Number of distinct currency codes used by customers in the register."
  - table_name: gasstations
    name: "Gas Station Network Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ChainID (bigint): Chain ID (confirmed by a person)
        observed: 5,716 rows, 0% empty, 233 distinct, range 1 .. 290
      - Country (longtext): The country in which the gas station is located.
        observed: 5,716 rows, 0% empty, 2 distinct, range CZE .. SVK
        values: 'CZE' (4,836) = Czech Republic (ISO code); 'SVK' (880) = Slovakia (ISO code)
      - GasStationID (bigint): Gas Station ID (confirmed by a person)
        observed: 5,716 rows, 0% empty, 5,716 distinct, range 44 .. 5772
      - Segment (longtext): chain segment (confirmed by a person)
        observed: 5,716 rows, 0% empty, 5 distinct, range Discount .. Value for money
        values: 'Other' (2,392) = Miscellaneous segment not fitting other categories; 'Premium' (1,428) = High-end positioning with premium fuel and services; 'Noname' (1,005) = Unbranded station without a recognized brand name; 'Value for money' (597) = Budget-conscious positioning emphasizing affordable pricing and value; 'Discount' (294) = Lowest-price positioning focused on discounted fuel
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.gasstations.GasStationID = debit_card_specializing.transactions_1k.GasStationID"
        cardinality: many_to_one
    measures:
      - id: station_count
        expr: "COUNT(GasStationID)"
        synonyms: [number of stations, total stations, station total, location count]
        desc: "Number of gas station locations in the directory."
      - id: chain_count
        expr: "COUNT(DISTINCT ChainID)"
        synonyms: [distinct chains, brand count, franchise count, number of chains]
        desc: "Number of distinct gas station chains or brands represented in the directory."
      - id: avg_stations_per_chain
        expr: "CAST(COUNT(GasStationID) AS REAL) / NULLIF(COUNT(DISTINCT ChainID), 0)"
        synonyms: [stations per brand, average network size per chain, chain density]
        desc: "Average number of gas station locations per chain or brand."
      - id: czech_station_count
        expr: "SUM(CASE WHEN Country = 'CZE' THEN 1 ELSE 0 END)"
        synonyms: [CZE stations, Czech stations, stations in Czech Republic]
        desc: "Number of gas station locations located in the Czech Republic (CZE)."
      - id: slovak_station_count
        expr: "SUM(CASE WHEN Country = 'SVK' THEN 1 ELSE 0 END)"
        synonyms: [SVK stations, Slovak stations, stations in Slovakia]
        desc: "Number of gas station locations located in Slovakia (SVK)."
      - id: premium_station_count
        expr: "SUM(CASE WHEN Segment = 'Premium' THEN 1 ELSE 0 END)"
        synonyms: [premium stations, high-end stations, premium segment count]
        desc: "Number of gas stations assigned to the Premium segment, with high-end positioning and premium fuel and services."
      - id: discount_station_count
        expr: "SUM(CASE WHEN Segment = 'Discount' THEN 1 ELSE 0 END)"
        synonyms: [discount stations, lowest-price stations, discount segment count]
        desc: "Number of gas stations assigned to the Discount segment, with lowest-price positioning focused on discounted fuel."
      - id: value_for_money_station_count
        expr: "SUM(CASE WHEN Segment = 'Value for money' THEN 1 ELSE 0 END)"
        synonyms: [budget stations, value stations, affordable stations]
        desc: "Number of gas stations assigned to the Value for money segment, emphasizing affordable pricing and value."
      - id: noname_station_count
        expr: "SUM(CASE WHEN Segment = 'Noname' THEN 1 ELSE 0 END)"
        synonyms: [noname stations, no-brand stations, unbranded count]
        desc: "Number of gas stations assigned to the Noname segment, meaning unbranded stations without a recognized brand name."
      - id: premium_station_share
        expr: "CAST(SUM(CASE WHEN Segment = 'Premium' THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(GasStationID), 0)"
        synonyms: [premium percentage, premium mix, premium penetration]
        desc: "Share of all gas station locations that are in the Premium segment."
  - table_name: products
    name: "Product Catalog Reference Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Description (longtext): Description (confirmed by a person)
        observed: 591 rows, 0% empty, 523 distinct, range **Acquirer Event Fee** .. Zprostredk.p
      - ProductID (bigint): Product ID (confirmed by a person)
        observed: 591 rows, 0% empty, 591 distinct, range 1 .. 630
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.products.ProductID = debit_card_specializing.transactions_1k.ProductID"
        cardinality: many_to_one
    measures:
      - id: product_count
        expr: "COUNT(*)"
        synonyms: [number of products, catalog size, total products, product records]
        desc: "Total number of product records in the catalog."
      - id: distinct_product_description_count
        expr: "COUNT(DISTINCT Description)"
        synonyms: [unique descriptions, distinct descriptions, unique product narratives]
        desc: "Number of unique product description texts in the catalog."
      - id: duplicate_description_count
        expr: "COUNT(*) - COUNT(DISTINCT Description)"
        synonyms: [repeated descriptions, shared description count, description overlap]
        desc: "Number of product records beyond the first occurrence of each description text, indicating descriptions shared by multiple products."
      - id: average_description_length
        expr: "AVG(LENGTH(Description))"
        synonyms: [average description size, mean description characters, avg text length]
        desc: "Average number of characters in the product description text."
      - id: min_product_id
        expr: "MIN(ProductID)"
        synonyms: [first product id, lowest product number]
        desc: "Lowest product identifier in the catalog."
      - id: max_product_id
        expr: "MAX(ProductID)"
        synonyms: [last product id, highest product number]
        desc: "Highest product identifier in the catalog."
  - table_name: transactions_1k
    name: "Debit Card Transactions Sample"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Amount (bigint): Amount (confirmed by a person)
        observed: 1,000 rows, 0% empty, 83 distinct, range 0 .. 264
      - CardID (bigint): Card ID (confirmed by a person)
        observed: 1,000 rows, 0% empty, 902 distinct
      - CustomerID (bigint): Customer ID (confirmed by a person)
        observed: 1,000 rows, 0% empty, 517 distinct
      - Date (longtext): Date (confirmed by a person)
        observed: 1,000 rows, 0% empty, 4 distinct, range 2012-08-23 .. 2012-08-26, format YYYY-MM-DD
      - GasStationID (bigint): Gas Station ID (confirmed by a person)
        observed: 1,000 rows, 0% empty, 437 distinct, range 48 .. 5481
      - Price (double): Price. Values: commonsense evidence: total price = Amount x Price (confirmed by a person)
        observed: 1,000 rows, 0% empty, 930 distinct, range 1.76 .. 5762.49
      - ProductID (bigint): Product ID (confirmed by a person)
        observed: 1,000 rows, 0% empty, 28 distinct, range 2 .. 352
      - Time (longtext): Time (confirmed by a person)
        observed: 1,000 rows, 0% empty, 599 distinct
      - TransactionID (bigint): Transaction ID (confirmed by a person)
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
    measures:
      - id: Price
        expr: "SUM(Price)"
        synonyms: [unit price, item cost, sale price]
        desc: "The unit or line-item price charged for the product in the transaction."
      - id: Amount
        expr: "SUM(Amount)"
        synonyms: [quantity, transaction amount, volume]
        desc: "The quantity or monetary amount associated with the transaction line item."
      - id: total_price
        expr: "SUM(Price)"
        synonyms: [total charged, gross sales, sales total]
        desc: "Sum of the Price values across all transaction line items."
      - id: average_price
        expr: "AVG(Price)"
        synonyms: [avg price, mean price, average charge]
        desc: "Mean Price per transaction line item."
      - id: max_price
        expr: "MAX(Price)"
        synonyms: [highest price, peak price]
        desc: "Highest Price recorded in the selected transactions."
      - id: total_amount
        expr: "SUM(Amount)"
        synonyms: [total quantity, amount volume]
        desc: "Sum of the Amount values across all transaction line items."
      - id: average_amount
        expr: "AVG(Amount)"
        synonyms: [avg amount, mean quantity]
        desc: "Mean Amount per transaction line item."
      - id: transaction_count
        expr: "COUNT(DISTINCT TransactionID)"
        synonyms: [number of transactions, transaction volume, order count]
        desc: "Number of distinct transaction records."
      - id: distinct_customers
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [unique customers, customer count, active customers]
        desc: "Number of unique customers who made transactions."
      - id: distinct_cards
        expr: "COUNT(DISTINCT CardID)"
        synonyms: [unique cards, card count, cards used]
        desc: "Number of unique payment cards used in transactions."
      - id: distinct_gas_stations
        expr: "COUNT(DISTINCT GasStationID)"
        synonyms: [unique stations, station count, active stations]
        desc: "Number of unique gas stations where transactions occurred."
      - id: distinct_products
        expr: "COUNT(DISTINCT ProductID)"
        synonyms: [unique products, product count, product variety]
        desc: "Number of unique products sold in the selected transactions."
  - table_name: yearmonth
    name: "Monthly Debit Card Spending Summary"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Consumption (double): consumption (confirmed by a person)
        observed: 383,282 rows, 0% empty, 279,091 distinct, range -582092.86 .. 2052187.11
      - CustomerID (bigint): Customer ID (confirmed by a person)
        observed: 383,282 rows, 0% empty, 30,566 distinct, range 5 .. 52353
      - Date (longtext): Date (confirmed by a person)
        observed: 383,282 rows, 0% empty, 21 distinct, range 201112 .. 201311, format YYYYMM
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.yearmonth.CustomerID = debit_card_specializing.transactions_1k.CustomerID"
        cardinality: many_to_one
      - target_table: customers
        condition: "LEFT JOIN debit_card_specializing.customers ON debit_card_specializing.yearmonth.CustomerID = debit_card_specializing.customers.CustomerID"
        cardinality: many_to_one
    measures:
      - id: Consumption
        expr: "SUM(Consumption)"
        synonyms: [usage, volume consumed, utilization amount]
        desc: "The quantity of a resource, such as energy, water, or product, used by a customer over a measurement period."
      - id: total_consumption
        expr: "SUM(Consumption)"
        synonyms: [total usage, total consumption volume, overall consumption]
        desc: "Sum of all Consumption values across all customers and months."
      - id: average_consumption_per_record
        expr: "AVG(Consumption)"
        synonyms: [average usage per record, mean consumption, avg consumption]
        desc: "Mean Consumption value per customer-month record."
      - id: total_positive_consumption
        expr: "SUM(CASE WHEN Consumption > 0 THEN Consumption ELSE 0 END)"
        synonyms: [gross consumption, positive usage volume, consumption excluding credits]
        desc: "Sum of only the positive Consumption values, excluding negative adjustments and zero readings."
      - id: distinct_customer_count
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [active customers, unique customers, customer count]
        desc: "Number of unique customers with at least one consumption record in the selected period."
      - id: average_consumption_per_customer
        expr: "CAST(SUM(Consumption) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [consumption per customer, average spend per customer, usage per account]
        desc: "Total Consumption divided by the number of distinct customers, giving average spend or usage per customer."
      - id: customer_month_record_count
        expr: "COUNT(*)"
        synonyms: [record count, row count, number of consumption records]
        desc: "Number of consumption rows (customer by month records)."
