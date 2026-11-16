semantic_models:
  - table_name: publisher
    name: "Comic Publisher Reference List"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint) · unique publisher identifier
        observed: 25 rows, 0% empty, 25 distinct, range 1 .. 25
        rule: Values run 1 to 25 with no empties; appears to be a sequential key, so use it for joins to character records.
        points to: many rows here → one superhero row (join superhero.publisher_id)
      - publisher_name (longtext) · publisher company name
        observed: 25 rows, 0% empty, 25 distinct, range  .. Wildstorm
        rule: Unique per row (25 distinct across 25 rows); usable as a join or grouping label for publisher names.
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.publisher.id = publisher_id"
        cardinality: many_to_one
    measures:
      - id: publisher_count
        expr: "COUNT(id)"
        synonyms: [number of publishers, publisher total, total publishers]
        desc: "Number of publisher records in the directory."
      - id: distinct_publisher_name_count
        expr: "COUNT(DISTINCT publisher_name)"
        synonyms: [unique publishers, distinct publishers, publisher name count]
        desc: "Number of unique publisher names in the directory."
      - id: avg_publisher_name_length
        expr: "AVG(LENGTH(publisher_name))"
        synonyms: [average name length, mean publisher name length]
        desc: "Average number of characters in publisher names."
  - table_name: race
    name: "Superhero Race Reference Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint) · unique system-generated record identifier
        observed: 61 rows, 0% empty, 61 distinct, range 1 .. 61
        rule: Values run sequentially from 1 to 61 with no gaps, matching the 61 rows.
        points to: many rows here → one superhero row (join superhero.race_id)
      - race (longtext) · self-reported racial or ethnic background
        observed: 61 rows, 0% empty, 61 distinct
        rule: Each of the 61 rows holds a distinct value, so the column works as a lookup key rather than a grouping field.
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.race.id = race_id"
        cardinality: many_to_one
    measures:
      - id: race_count
        expr: "COUNT(*)"
        synonyms: [number of races, total races, race records]
        desc: "Total number of race records in the reference table."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT race)"
        synonyms: [unique races, distinct races, race label count]
        desc: "Number of unique race labels in the reference table."
      - id: race_share_pct
        expr: "ROUND(CAST(100.0 * COUNT(*) AS REAL) / (SELECT COUNT(*) FROM superhero.race), 2)"
        synonyms: [race percentage, share of races, race proportion]
        desc: "Percentage of all race records represented by the rows in the current selection, relative to the full table."
  - table_name: superhero
    name: "Superhero Profile Reference Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alignment_id (bigint) · moral alignment reference key
        observed: 750 rows, 0.8% empty, 3 distinct, range 1 .. 3
        rule: Code only; join the alignment lookup table to get labels.
        points to: many rows here → one alignment row (join alignment.id)
      - eye_colour_id (bigint) · eye colour reference key
        observed: 750 rows, 0% empty, 21 distinct, range 1 .. 35
        rule: Code only; join the colour lookup table to get colour names.
        points to: many rows here → one colour row (join colour.id)
      - full_name (longtext) · civilian legal full name
        observed: 750 rows, 16.3% empty, 483 distinct
        rule: Empty values mean the identity name is not recorded; treat them as missing, not as a name.
      - gender_id (bigint) · gender classification reference key
        observed: 750 rows, 0% empty, 3 distinct
        values: '1' (519); '2' (203); '3' (28)
        rule: Codes 1, 2, 3 only; join the gender lookup table for meanings.
        points to: many rows here → one gender row (join gender.id)
      - hair_colour_id (bigint) · hair colour reference key
        observed: 750 rows, 0% empty, 26 distinct, range 1 .. 33
        rule: Code only; join the colour lookup table to get colour names.
        points to: many rows here → one colour row (join colour.id)
      - height_cm (bigint) · body height in centimeters [unit: cm]
        observed: 750 rows, 7.7% empty, 55 distinct, range 0 .. 30480, unit cm
        rule: Maximum 30480 is far above typical values; check for outliers before averaging or comparing.
      - id (bigint) · unique superhero record identifier
        observed: 750 rows, 0% empty, 750 distinct, range 1 .. 756
        rule: Unique per row, but values have gaps up to 756; do not assume contiguous ids.
        points to: many rows here → one hero_attribute row (join hero_attribute.hero_id); many rows here → one hero_power row (join hero_power.hero_id)
      - publisher_id (bigint) · comic publisher reference key
        observed: 750 rows, 0.4% empty, 25 distinct, range 1 .. 25
        rule: Code only; join the publisher lookup table to get names.
        points to: many rows here → one publisher row (join publisher.id)
      - race_id (bigint) · race or species reference key
        observed: 750 rows, 0.5% empty, 61 distinct, range 1 .. 61
        rule: Code only; join the race lookup table to get classifications.
        points to: many rows here → one race row (join race.id)
      - skin_colour_id (bigint) · skin colour reference key
        observed: 750 rows, 0% empty, 16 distinct, range 1 .. 33
        rule: Code only; join the colour lookup table to get colour names.
        points to: many rows here → one colour row (join colour.id)
      - superhero_name (longtext) · public alias or codename
        observed: 750 rows, 0% empty, 743 distinct, range 3-D Man .. Zoom
        rule: Not unique: 743 distinct values across 750 rows.
      - weight_kg (bigint) · body weight in kilograms [unit: kg]
        observed: 750 rows, 8.5% empty, 140 distinct, range 0 .. 90000000, unit kg
        rule: Maximum 90000000 is far above typical values; check for outliers before averaging or comparing.
    joins:
      - target_table: publisher
        condition: "LEFT JOIN superhero.publisher ON publisher_id = superhero.publisher.id"
        cardinality: many_to_one
      - target_table: race
        condition: "LEFT JOIN superhero.race ON race_id = superhero.race.id"
        cardinality: many_to_one
      - target_table: alignment
        condition: "LEFT JOIN superhero.alignment ON alignment_id = superhero.alignment.id"
        cardinality: many_to_one
      - target_table: gender
        condition: "LEFT JOIN superhero.gender ON gender_id = superhero.gender.id"
        cardinality: many_to_one
      - target_table: colour
        condition: "LEFT JOIN superhero.colour ON skin_colour_id = superhero.colour.id"
        cardinality: many_to_one
      - target_table: colour
        condition: "LEFT JOIN superhero.colour ON hair_colour_id = superhero.colour.id"
        cardinality: many_to_one
      - target_table: colour
        condition: "LEFT JOIN superhero.colour ON eye_colour_id = superhero.colour.id"
        cardinality: many_to_one
      - target_table: hero_attribute
        condition: "LEFT JOIN superhero.hero_attribute ON id = superhero.hero_attribute.hero_id"
        cardinality: many_to_one
      - target_table: hero_power
        condition: "LEFT JOIN superhero.hero_power ON id = superhero.hero_power.hero_id"
        cardinality: many_to_one
    measures:
      - id: weight_kg
        expr: "AVG(weight_kg)"
        synonyms: [body weight, mass, weight in kilograms]
        desc: "The weight of the superhero in kilograms."
      - id: height_cm
        expr: "AVG(height_cm)"
        synonyms: [stature, body height, height in centimeters]
        desc: "The height of the superhero in centimeters."
      - id: superhero_count
        expr: "COUNT(id)"
        synonyms: [number of superheroes, character count, roster size, profile count]
        desc: "Number of superhero profile records in the catalog."
      - id: distinct_superhero_name_count
        expr: "COUNT(DISTINCT superhero_name)"
        synonyms: [unique hero names, distinct aliases, unique codenames]
        desc: "Number of unique public-facing superhero aliases in the catalog."
      - id: records_with_height
        expr: "COUNT(height_cm)"
        synonyms: [height coverage, profiles with height, non-missing height count]
        desc: "Number of superhero records that have a recorded height value."
      - id: average_height_cm
        expr: "AVG(NULLIF(height_cm, 0))"
        synonyms: [mean height, avg height, typical height]
        desc: "Mean height in centimeters across superheroes, excluding zero-valued heights."
      - id: max_height_cm
        expr: "MAX(height_cm)"
        synonyms: [tallest hero height, peak height, highest height]
        desc: "Tallest recorded superhero height in centimeters."
      - id: average_weight_kg
        expr: "AVG(NULLIF(weight_kg, 0))"
        synonyms: [mean weight, avg weight, typical weight]
        desc: "Mean weight in kilograms across superheroes, excluding zero-valued weights."
      - id: max_weight_kg
        expr: "MAX(weight_kg)"
        synonyms: [heaviest hero weight, peak weight, highest weight]
        desc: "Heaviest recorded superhero weight in kilograms. Extreme values may require outlier review."
  - table_name: alignment
    name: "Character Alignment Reference Categories"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alignment (longtext) · character moral alignment category
        observed: 4 rows, 0% empty, 4 distinct, range Bad .. Neutral
        values: 'Good' (1) = Character with heroic, morally benevolent disposition; 'Bad' (1) = Character with villainous, morally harmful disposition; 'Neutral' (1) = Character with neither clearly good nor bad disposition; 'N/A' (1) = Alignment not applicable or not recorded
        rule: 'N/A' is a literal value meaning not applicable or not recorded, not a NULL; filter it explicitly if needed.
      - id (bigint) · unique record identifier
        observed: 4 rows, 0% empty, 4 distinct, range 1 .. 4
        points to: many rows here → one superhero row (join superhero.alignment_id)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.alignment.id = alignment_id"
        cardinality: many_to_one
    measures:
      - id: superhero_count
        expr: "COUNT(*)"
        synonyms: [total records, record count, number of alignments]
        desc: "Total number of alignment records in the table."
      - id: distinct_alignment_count
        expr: "COUNT(DISTINCT alignment)"
        synonyms: [alignment types, unique alignments]
        desc: "Number of distinct alignment values present in the table."
      - id: good_alignment_count
        expr: "COUNT(CASE WHEN alignment = 'Good' THEN id END)"
        synonyms: [heroic count, good character count]
        desc: "Number of records with the alignment value 'Good', which denotes a character with a heroic, morally benevolent disposition."
      - id: bad_alignment_count
        expr: "COUNT(CASE WHEN alignment = 'Bad' THEN id END)"
        synonyms: [villain count, bad character count]
        desc: "Number of records with the alignment value 'Bad', which denotes a character with a villainous, morally harmful disposition."
      - id: neutral_alignment_count
        expr: "COUNT(CASE WHEN alignment = 'Neutral' THEN id END)"
        synonyms: [neutral character count, ambiguous alignment count]
        desc: "Number of records with the alignment value 'Neutral', which denotes a character with neither clearly good nor bad disposition."
      - id: not_recorded_alignment_count
        expr: "COUNT(CASE WHEN alignment = 'N/A' THEN id END)"
        synonyms: [unrecorded alignment count, missing alignment count, N/A alignment count]
        desc: "Number of records with the alignment value 'N/A', meaning the alignment is not applicable or not recorded."
      - id: good_alignment_share
        expr: "CAST(COUNT(CASE WHEN alignment = 'Good' THEN id END) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [percent good, heroic share, good ratio]
        desc: "Proportion of all records whose alignment is 'Good'."
  - table_name: attribute
    name: "Character Attribute Reference List"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - attribute_name (longtext) · ability attribute name
        observed: 6 rows, 0% empty, 6 distinct, range Combat .. Strength
        values: 'Intelligence' (1) = Hero's mental capability or reasoning ability rating; 'Strength' (1) = Hero's physical force or lifting capacity rating; 'Speed' (1) = Hero's movement velocity or reaction speed rating; 'Durability' (1) = Hero's ability to withstand damage and injury; 'Power' (1) = Hero's innate energy or superpower output rating; 'Combat' (1) = Hero's fighting skill or hand-to-hand proficiency rating
        rule: Six distinct values, each naming one core hero ability rating; use as the category key for attribute comparisons.
      - id (bigint) · unique attribute identifier
        observed: 6 rows, 0% empty, 6 distinct, range 1 .. 6
        rule: System-generated key with six distinct values from 1 to 6; use for joins, not for ranking attributes.
        points to: many rows here → one hero_attribute row (join hero_attribute.attribute_id)
    joins:
      - target_table: hero_attribute
        condition: "LEFT JOIN superhero.hero_attribute ON superhero.attribute.id = superhero.hero_attribute.attribute_id"
        cardinality: many_to_one
    measures:
      - id: attribute_count
        expr: "COUNT(id)"
        synonyms: [number of attributes, attribute total, total attributes]
        desc: "Number of attribute records in the reference table, one per hero ability attribute."
      - id: distinct_attribute_name_count
        expr: "COUNT(DISTINCT attribute_name)"
        synonyms: [unique attributes, distinct attributes, attribute name count]
        desc: "Number of unique attribute names, used to validate that each ability label appears only once."
  - table_name: colour
    name: "Superhero Colour Reference List"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - colour (longtext) · standardized colour name
        observed: 35 rows, 0% empty, 35 distinct, range Amber .. Yellow/Red
        rule: Values may combine colours with a slash, as in 'Yellow/Red', so match on the full text or split on '/'.
      - id (bigint) · unique record identifier
        observed: 35 rows, 0% empty, 35 distinct, range 1 .. 35
        points to: many rows here → one superhero row (join superhero.skin_colour_id); many rows here → one superhero row (join superhero.hair_colour_id); many rows here → one superhero row (join superhero.eye_colour_id)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.colour.id = skin_colour_id"
        cardinality: many_to_one
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.colour.id = hair_colour_id"
        cardinality: many_to_one
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.colour.id = eye_colour_id"
        cardinality: many_to_one
    measures:
      - id: colour_record_count
        expr: "COUNT(*)"
        synonyms: [colour count, number of colours, total colour records]
        desc: "Total number of colour records in the reference table."
      - id: distinct_colour_count
        expr: "COUNT(DISTINCT colour)"
        synonyms: [unique colours, colour category count, number of distinct colours]
        desc: "Number of unique colour category values in the reference table."
  - table_name: gender
    name: "Superhero Gender Category Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - gender (longtext) · gender category label
        observed: 3 rows, 0% empty, 3 distinct
        values: 'Male' (1) = Individual recorded as male gender identity.; 'Female' (1) = Individual recorded as female gender identity.; 'N/A' (1) = Gender not applicable or not recorded.
        rule: 'N/A' is a recorded category meaning not applicable or not recorded, not a missing value.
      - id (bigint) · unique record identifier
        observed: 3 rows, 0% empty, 3 distinct, range 1 .. 3
        points to: many rows here → one superhero row (join superhero.gender_id)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.gender.id = gender_id"
        cardinality: many_to_one
    measures:
      - id: total_records
        expr: "COUNT(*)"
        synonyms: [record count, number of gender categories, total gender entries]
        desc: "Count of all gender reference records in the table."
      - id: distinct_gender_count
        expr: "COUNT(DISTINCT gender)"
        synonyms: [unique gender categories, distinct gender values]
        desc: "Count of unique gender category values."
      - id: male_count
        expr: "SUM(CASE WHEN gender = 'Male' THEN 1 ELSE 0 END)"
        synonyms: [male records, male characters, number of males]
        desc: "Count of records classified with the gender value 'Male'."
      - id: female_count
        expr: "SUM(CASE WHEN gender = 'Female' THEN 1 ELSE 0 END)"
        synonyms: [female records, female characters, number of females]
        desc: "Count of records classified with the gender value 'Female'."
      - id: not_applicable_count
        expr: "SUM(CASE WHEN gender = 'N/A' THEN 1 ELSE 0 END)"
        synonyms: [unrecorded gender count, N/A gender count, gender not recorded]
        desc: "Count of records where gender is 'N/A', meaning not applicable or not recorded."
  - table_name: hero_attribute
    name: "Superhero Attribute Ratings"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - attribute_id (bigint) · attribute type identifier
        observed: 3,738 rows, 0% empty, 6 distinct, range 1 .. 6
        rule: Six distinct codes ranging 1 to 6; join to the attribute lookup table for names such as strength.
        points to: many rows here → one attribute row (join attribute.id)
      - attribute_value (bigint) · numeric attribute rating
        observed: 3,738 rows, 0% empty, 20 distinct, range 5 .. 100
        rule: Observed range 5 to 100 across 20 distinct values; higher value means stronger rating.
      - hero_id (bigint) · hero identifier
        observed: 3,738 rows, 0% empty, 623 distinct, range 1 .. 756
        rule: Links each rating to a hero; 623 distinct heroes out of 756 possible IDs, so not all IDs appear.
        points to: many rows here → one superhero row (join superhero.id)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.hero_attribute.hero_id = id"
        cardinality: many_to_one
      - target_table: attribute
        condition: "LEFT JOIN superhero.attribute ON superhero.hero_attribute.attribute_id = superhero.attribute.id"
        cardinality: many_to_one
    measures:
      - id: attribute_value
        expr: "AVG(attribute_value)"
        synonyms: [attribute score, stat value, trait level]
        desc: "The numeric value assigned to a specific attribute for a hero."
      - id: total_attribute_value
        expr: "SUM(attribute_value)"
        synonyms: [total attribute score, sum of ratings, total rating points]
        desc: "Sum of all attribute_value scores across heroes and attribute types."
      - id: average_attribute_value
        expr: "AVG(attribute_value)"
        synonyms: [average rating, mean attribute score, avg attribute score]
        desc: "Mean attribute score across all hero attribute ratings."
      - id: max_attribute_value
        expr: "MAX(attribute_value)"
        synonyms: [highest rating, peak attribute score, top score]
        desc: "Highest attribute score observed in the selected rows."
      - id: min_attribute_value
        expr: "MIN(attribute_value)"
        synonyms: [lowest rating, minimum attribute score, bottom score]
        desc: "Lowest attribute score observed in the selected rows."
      - id: attribute_rating_count
        expr: "COUNT(*)"
        synonyms: [number of ratings, rating records, attribute count]
        desc: "Number of hero attribute rating records."
      - id: hero_count
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [distinct heroes, number of heroes, unique characters]
        desc: "Number of distinct heroes that have at least one attribute rating."
      - id: attribute_type_count
        expr: "COUNT(DISTINCT attribute_id)"
        synonyms: [distinct attributes, number of attribute types, attribute types]
        desc: "Number of distinct attribute types represented in the selected rows."
      - id: average_total_score_per_hero
        expr: "CAST(SUM(attribute_value) AS REAL) / COUNT(DISTINCT hero_id)"
        synonyms: [average hero power total, avg combined score per hero, mean hero profile score]
        desc: "Total attribute score divided by the number of distinct heroes, giving the average combined rating per hero profile."
      - id: perfect_score_count
        expr: "SUM(CASE WHEN attribute_value = 100 THEN 1 ELSE 0 END)"
        synonyms: [maxed attributes, 100 score count, top rating count]
        desc: "Number of attribute ratings equal to 100, the maximum observed score."
  - table_name: hero_power
    name: "Superhero Power Assignments Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - hero_id (bigint) · hero record identifier
        observed: 5,825 rows, 0% empty, 652 distinct, range 1 .. 756
        rule: Links to a hero table; 652 distinct heroes observed, ids range 1 to 756, so not every id appears.
        points to: many rows here → one superhero row (join superhero.id)
      - power_id (bigint) · power or ability identifier
        observed: 5,825 rows, 0% empty, 167 distinct, range 1 .. 167
        rule: Links to a power catalog; 167 distinct values observed, range 1 to 167.
        points to: many rows here → one superpower row (join superpower.id)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.hero_power.hero_id = id"
        cardinality: many_to_one
      - target_table: superpower
        condition: "LEFT JOIN superhero.superpower ON superhero.hero_power.power_id = superhero.superpower.id"
        cardinality: many_to_one
    measures:
      - id: hero_power_assignments
        expr: "COUNT(*)"
        synonyms: [power assignments, hero power links, total powers assigned, ability links]
        desc: "Total count of hero-to-power links in the table, where each row links one hero to one power."
      - id: distinct_heroes_with_powers
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [heroes with powers, unique heroes, powered hero count, hero count]
        desc: "Number of unique heroes that have at least one power recorded."
      - id: distinct_powers_assigned
        expr: "COUNT(DISTINCT power_id)"
        synonyms: [unique powers, distinct abilities, power catalog coverage, ability count]
        desc: "Number of unique powers or abilities that are linked to at least one hero."
      - id: avg_powers_per_hero
        expr: "CAST(1.0 * COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT hero_id), 0)"
        synonyms: [powers per hero, mean powers per hero, average abilities per hero, power density]
        desc: "Average number of powers per hero that has at least one power, calculated as total assignments divided by distinct heroes."
      - id: avg_heroes_per_power
        expr: "CAST(1.0 * COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT power_id), 0)"
        synonyms: [heroes per power, power popularity, average power adoption, mean heroes per ability]
        desc: "Average number of heroes that share a given power, calculated as total assignments divided by distinct powers."
  - table_name: superpower
    name: "Superpower Reference Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint) · unique power identifier
        observed: 167 rows, 0% empty, 167 distinct, range 1 .. 167
        rule: Values run 1 to 167 across 167 rows with no duplicates, so it appears to be a gap-free sequence.
        points to: many rows here → one hero_power row (join hero_power.power_id)
      - power_name (longtext) · superpower name
        observed: 167 rows, 0% empty, 167 distinct, range Accelerated Healing .. Wind Control
    joins:
      - target_table: hero_power
        condition: "LEFT JOIN superhero.hero_power ON superhero.superpower.id = superhero.hero_power.power_id"
        cardinality: many_to_one
    measures:
      - id: power_count
        expr: "COUNT(*)"
        synonyms: [number of powers, total powers, catalog size]
        desc: "Counts the number of power records in the catalog."
      - id: distinct_power_name_count
        expr: "COUNT(DISTINCT power_name)"
        synonyms: [unique powers, distinct powers, unique power names]
        desc: "Counts the number of unique power names in the catalog."
      - id: avg_power_name_length
        expr: "AVG(LENGTH(power_name))"
        synonyms: [average name length, mean power name length]
        desc: "Average number of characters in a power name."
