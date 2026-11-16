semantic_models:
  - table_name: customers
    name: "Debit Card Customer Base"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Currency (longtext) · transaction currency code
        observed: 32,461 rows, 0% empty, 2 distinct, range CZK .. EUR
        values: 'CZK' (30,459) = Czech koruna, the national currency of the Czech Republic.; 'EUR' (2,002) = Euro, the shared currency of eurozone countries.
        rule: Only two codes appear: CZK (about 94% of rows) and EUR. Filter on these exact codes.
      - CustomerID (bigint) · unique customer identifier
        observed: 32,461 rows, 0% empty, 32,461 distinct, range 3 .. 53314
        rule: 32,461 distinct values across 32,461 rows, so it works as a unique key with one row per customer.
        points to: many rows here → one transactions_1k row (join transactions_1k.CustomerID); many rows here → one yearmonth row (join yearmonth.CustomerID)
      - Segment (longtext) · customer market segment
        observed: 32,461 rows, 0% empty, 3 distinct
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.customers.CustomerID = debit_card_specializing.transactions_1k.CustomerID"
        cardinality: many_to_one
      - target_table: yearmonth
        condition: "LEFT JOIN debit_card_specializing.yearmonth ON debit_card_specializing.customers.CustomerID = debit_card_specializing.yearmonth.CustomerID"
        cardinality: many_to_one
    measures:
      - id: customer_count
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [total customers, number of customers, customer total, unique customers]
        desc: "Number of unique customers in the table. CustomerID is unique per row, so this equals the row count."
      - id: czk_customer_count
        expr: "COUNT(DISTINCT CASE WHEN Currency = 'CZK' THEN CustomerID END)"
        synonyms: [Czech koruna customers, CZK customers, domestic currency customers]
        desc: "Number of customers whose recorded currency is CZK (Czech koruna)."
      - id: eur_customer_count
        expr: "COUNT(DISTINCT CASE WHEN Currency = 'EUR' THEN CustomerID END)"
        synonyms: [Euro customers, EUR customers, eurozone currency customers]
        desc: "Number of customers whose recorded currency is EUR (Euro)."
      - id: eur_customer_share
        expr: "CAST(COUNT(DISTINCT CASE WHEN Currency = 'EUR' THEN CustomerID END) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [EUR mix, euro customer percentage, EUR penetration]
        desc: "Share of customers recorded in EUR, as a fraction of all customers."
  - table_name: gasstations
    name: "Gas Station Network Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ChainID (bigint) · owning retail chain identifier
        observed: 5,716 rows, 0% empty, 233 distinct, range 1 .. 290
        rule: Identifier for grouping, not a ranking; 233 distinct chains across stations.
      - Country (longtext) · ISO country code
        observed: 5,716 rows, 0% empty, 2 distinct, range CZE .. SVK
        values: 'CZE' (4,836) = Czech Republic (ISO code); 'SVK' (880) = Slovakia (ISO code)
        rule: Only two values: CZE (Czech Republic) and SVK (Slovakia).
      - GasStationID (bigint) · unique gas station identifier
        observed: 5,716 rows, 0% empty, 5,716 distinct, range 44 .. 5772
        rule: Unique per row; use as the join key to sales or transaction records.
        points to: many rows here → one transactions_1k row (join transactions_1k.GasStationID)
      - Segment (longtext) · market positioning classification group
        observed: 5,716 rows, 0% empty, 5 distinct, range Discount .. Value for money
        values: 'Other' (2,392) = Miscellaneous segment not fitting other categories; 'Premium' (1,428) = High-end positioning with premium fuel and services; 'Noname' (1,005) = Unbranded station without a recognized brand name; 'Value for money' (597) = Budget-conscious positioning emphasizing affordable pricing and value; 'Discount' (294) = Lowest-price positioning focused on discounted fuel
        rule: Five categories; 'Other' is the largest group and 'Noname' means unbranded, not missing.
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.gasstations.GasStationID = debit_card_specializing.transactions_1k.GasStationID"
        cardinality: many_to_one
    measures:
      - id: station_count
        expr: "COUNT(GasStationID)"
        synonyms: [number of stations, station total, location count, network size]
        desc: "Number of gas station locations in the selected scope."
      - id: distinct_chain_count
        expr: "COUNT(DISTINCT ChainID)"
        synonyms: [chain count, number of brands, unique chains, franchise count]
        desc: "Number of unique retail chains or brands operating stations in the selected scope."
      - id: avg_stations_per_chain
        expr: "CAST(COUNT(GasStationID) AS REAL) / NULLIF(COUNT(DISTINCT ChainID), 0)"
        synonyms: [stations per brand, average chain size, network density per chain]
        desc: "Average number of gas station locations per retail chain in the selected scope."
      - id: premium_station_count
        expr: "COUNT(CASE WHEN Segment = 'Premium' THEN GasStationID END)"
        synonyms: [premium stations, high-end station count, premium locations]
        desc: "Number of gas station locations classified under the Premium segment (high-end positioning with premium fuel and services)."
      - id: premium_station_share
        expr: "CAST(COUNT(CASE WHEN Segment = 'Premium' THEN GasStationID END) * 1.0 AS REAL) / NULLIF(COUNT(GasStationID), 0)"
        synonyms: [premium percentage, premium mix, share of premium stations]
        desc: "Share of gas station locations classified under the Premium segment within the selected scope."
      - id: discount_station_count
        expr: "COUNT(CASE WHEN Segment = 'Discount' THEN GasStationID END)"
        synonyms: [discount stations, low-price station count, budget fuel locations]
        desc: "Number of gas station locations classified under the Discount segment (lowest-price positioning focused on discounted fuel)."
      - id: unbranded_station_count
        expr: "COUNT(CASE WHEN Segment = 'Noname' THEN GasStationID END)"
        synonyms: [noname stations, independent station count, unbranded locations]
        desc: "Number of gas station locations classified under the Noname segment (unbranded stations without a recognized brand name)."
      - id: slovakia_station_count
        expr: "COUNT(CASE WHEN Country = 'SVK' THEN GasStationID END)"
        synonyms: [SVK station count, Slovak stations, stations in Slovakia]
        desc: "Number of gas station locations situated in Slovakia (SVK)."
  - table_name: products
    name: "Product Catalog Reference Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Description (longtext) · free-text product narrative
        observed: 591 rows, 0% empty, 523 distinct, range **Acquirer Event Fee** .. Zprostredk.p
        rule: Free text; 523 distinct values across 591 rows, so some descriptions are shared by multiple products.
      - ProductID (bigint) · unique product identifier
        observed: 591 rows, 0% empty, 591 distinct, range 1 .. 630
        rule: Values are unique per row (591 distinct in 591 rows) but range up to 630, so IDs are not contiguous.
        points to: many rows here → one transactions_1k row (join transactions_1k.ProductID)
    joins:
      - target_table: transactions_1k
        condition: "LEFT JOIN debit_card_specializing.transactions_1k ON debit_card_specializing.products.ProductID = debit_card_specializing.transactions_1k.ProductID"
        cardinality: many_to_one
    measures:
      - id: product_count
        expr: "COUNT(*)"
        synonyms: [number of products, catalog size, total products]
        desc: "Total number of product rows in the catalog."
      - id: distinct_product_id_count
        expr: "COUNT(DISTINCT ProductID)"
        synonyms: [unique products, distinct product IDs, catalog coverage count]
        desc: "Number of unique ProductID values in the catalog."
      - id: distinct_description_count
        expr: "COUNT(DISTINCT Description)"
        synonyms: [unique descriptions, distinct product descriptions]
        desc: "Number of unique product description texts in the catalog."
      - id: avg_description_length
        expr: "AVG(LENGTH(Description))"
        synonyms: [average description size, mean description length]
        desc: "Average number of characters in product descriptions."
      - id: max_product_id
        expr: "MAX(ProductID)"
        synonyms: [highest product ID, latest product ID, product ID ceiling]
        desc: "Highest ProductID value assigned in the catalog."
  - table_name: transactions_1k
    name: "Debit Card Transactions Sample"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Amount (bigint) · Sold quantity or monetary value
        observed: 1,000 rows, 0% empty, 83 distinct, range 0 .. 264
        rule: Includes zero values; the observed data does not define what zero means, so confirm before filtering.
      - CardID (bigint) · Payment card identifier
        observed: 1,000 rows, 0% empty, 902 distinct
        rule: Identifier key; 902 distinct cards across 517 customers, so count cards and customers separately.
      - CustomerID (bigint) · Purchasing customer identifier
        observed: 1,000 rows, 0% empty, 517 distinct
        rule: Identifier key; one customer can appear with several cards, so count distinct CustomerID for customers.
        points to: many rows here → one yearmonth row (join yearmonth.CustomerID); many rows here → one customers row (join customers.CustomerID)
      - Date (longtext) · Transaction calendar date
        observed: 1,000 rows, 0% empty, 4 distinct, range 2012-08-23 .. 2012-08-26, format YYYY-MM-DD
        rule: Stored as text in YYYY-MM-DD form, so string order matches date order; cast before date arithmetic.
      - GasStationID (bigint) · Gas station location identifier
        observed: 1,000 rows, 0% empty, 437 distinct, range 48 .. 5481
        rule: Identifier key; treat as categorical, not as a number for sums or averages.
        points to: many rows here → one gasstations row (join gasstations.GasStationID)
      - Price (double) · Charged unit or total amount [unit: USD]
        observed: 1,000 rows, 0% empty, 930 distinct, range 1.76 .. 5762.49, unit USD
        rule: Values are in USD; the observed data does not show whether each value is per unit or a line total, so confirm before aggregating.
      - ProductID (bigint) · Product identifier
        observed: 1,000 rows, 0% empty, 28 distinct, range 2 .. 352
        rule: Identifier key; treat as categorical, not as a number for sums or averages.
        points to: many rows here → one products row (join products.ProductID)
      - Time (longtext) · Time of day
        observed: 1,000 rows, 0% empty, 599 distinct
        rule: Stored as text; cast before time arithmetic or range comparisons.
      - TransactionID (bigint) · Unique sale transaction identifier
        observed: 1,000 rows, 0% empty, 1,000 distinct, range 1 .. 1000
        rule: Unique per row, so it can serve as a row-level key or row count.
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
        synonyms: [sale price, unit price, cost]
        desc: "The unit or total price charged for a product or fuel sale."
      - id: Amount
        expr: "SUM(Amount)"
        synonyms: [transaction amount, quantity, total value]
        desc: "The quantity or monetary value associated with a single transaction."
      - id: total_sales
        expr: "SUM(Price)"
        synonyms: [total revenue, gross sales, sales amount, total spend]
        desc: "Sum of the Price charged across all transactions in USD."
      - id: avg_transaction_value
        expr: "AVG(Price)"
        synonyms: [average ticket size, mean transaction amount, avg price per transaction, ATV]
        desc: "Average Price charged per transaction in USD."
      - id: min_transaction_value
        expr: "MIN(Price)"
        synonyms: [smallest transaction, minimum price]
        desc: "Lowest Price charged in a single transaction in USD."
      - id: max_transaction_value
        expr: "MAX(Price)"
        synonyms: [largest transaction, maximum price, peak transaction value]
        desc: "Highest Price charged in a single transaction in USD."
      - id: transaction_count
        expr: "COUNT(TransactionID)"
        synonyms: [number of transactions, transaction volume, sales count, txn count]
        desc: "Number of transactions (each TransactionID is unique)."
      - id: total_quantity
        expr: "SUM(Amount)"
        synonyms: [total volume, total units, quantity sold]
        desc: "Sum of the Amount field (quantity or monetary value associated with transactions) across all transactions."
      - id: avg_quantity_per_transaction
        expr: "AVG(Amount)"
        synonyms: [average units per transaction, avg quantity, mean volume per sale]
        desc: "Average Amount per transaction."
      - id: distinct_customers
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [unique customers, active customers, customer count]
        desc: "Count of unique customers who made at least one purchase."
      - id: distinct_cards
        expr: "COUNT(DISTINCT CardID)"
        synonyms: [unique cards, card count, distinct payment instruments]
        desc: "Count of unique payment card tokens used in transactions."
      - id: distinct_gas_stations
        expr: "COUNT(DISTINCT GasStationID)"
        synonyms: [active stations, station count, unique locations]
        desc: "Count of unique gas station locations where transactions occurred."
      - id: distinct_products
        expr: "COUNT(DISTINCT ProductID)"
        synonyms: [product count, unique products sold, SKU count]
        desc: "Count of unique products sold."
      - id: transactions_per_customer
        expr: "CAST(COUNT(TransactionID) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [purchase frequency, avg transactions per customer, visit frequency]
        desc: "Average number of transactions per distinct customer."
  - table_name: yearmonth
    name: "Monthly Debit Card Spending Summary"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - Consumption (double) · customer resource usage quantity
        observed: 383,282 rows, 0% empty, 279,091 distinct, range -582092.86 .. 2052187.11
        rule: Range includes negative values; the meaning of negative sign is not shown in the data.
      - CustomerID (bigint) · unique customer account identifier
        observed: 383,282 rows, 0% empty, 30,566 distinct, range 5 .. 52353
        rule: Repeats across rows; count distinct IDs for customers, not rows.
        points to: many rows here → one transactions_1k row (join transactions_1k.CustomerID); many rows here → one customers row (join customers.CustomerID)
      - Date (longtext) · year-month of consumption record
        observed: 383,282 rows, 0% empty, 21 distinct, range 201112 .. 201311, format YYYYMM
        rule: Stored as text in YYYYMM; compare as strings or convert before date arithmetic.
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
        synonyms: [usage, volume consumed, units used]
        desc: "The quantity of a resource or service used by a customer during a given period."
      - id: total_consumption
        expr: "SUM(Consumption)"
        synonyms: [total usage, total volume, sum of consumption]
        desc: "Sum of all consumption values across the selected records, including any negative adjustments."
      - id: average_consumption
        expr: "AVG(Consumption)"
        synonyms: [average usage, mean consumption, avg consumption per record]
        desc: "Mean consumption value per monthly record."
      - id: consumption_record_count
        expr: "COUNT(*)"
        synonyms: [record count, number of records, usage rows]
        desc: "Number of customer-month consumption records."
      - id: active_customer_count
        expr: "COUNT(DISTINCT CustomerID)"
        synonyms: [distinct customers, unique customers, customer count]
        desc: "Number of distinct customers with at least one consumption record in the selected period."
      - id: consumption_per_customer
        expr: "CAST(SUM(Consumption) AS REAL) / NULLIF(COUNT(DISTINCT CustomerID), 0)"
        synonyms: [consumption per account, average usage per customer, per-customer consumption]
        desc: "Total consumption divided by the number of distinct customers, showing average consumption per active customer."
      - id: max_consumption
        expr: "MAX(Consumption)"
        synonyms: [peak consumption, maximum usage, highest consumption]
        desc: "Highest single consumption value in the selected records."
      - id: min_consumption
        expr: "MIN(Consumption)"
        synonyms: [lowest consumption, minimum usage, floor consumption]
        desc: "Lowest single consumption value in the selected records, which may be negative."
      - id: negative_consumption_record_count
        expr: "SUM(CASE WHEN Consumption < 0 THEN 1 ELSE 0 END)"
        synonyms: [negative usage count, reversal count, credit record count]
        desc: "Number of records with a negative consumption value, which may indicate reversals or credits."
