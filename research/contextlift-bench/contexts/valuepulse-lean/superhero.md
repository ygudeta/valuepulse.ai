semantic_models:
  - table_name: publisher
    name: "Comic Publisher Reference List"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint): The unique system-generated identifier for each record.
        observed: 25 rows, 0% empty, 25 distinct, range 1 .. 25
      - publisher_name (longtext): The name of the organization or entity that published the record.
        observed: 25 rows, 0% empty, 25 distinct, range  .. Wildstorm
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.publisher.id = publisher_id"
        cardinality: many_to_one
    measures:
      - id: publisher_count
        expr: "COUNT(id)"
        synonyms: [number of publishers, total publishers, publisher total]
        desc: "Counts the publisher records in the table, one per publisher."
      - id: distinct_publisher_name_count
        expr: "COUNT(DISTINCT publisher_name)"
        synonyms: [unique publishers, distinct publishers, unique publisher names]
        desc: "Counts unique publisher names in the table."
  - table_name: race
    name: "Superhero Race Reference Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint): The unique system-generated identifier for the record.
        observed: 61 rows, 0% empty, 61 distinct, range 1 .. 61
      - race (longtext): The self-reported racial or ethnic category of the individual.
        observed: 61 rows, 0% empty, 61 distinct
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.race.id = race_id"
        cardinality: many_to_one
    measures:
      - id: race_record_count
        expr: "COUNT(id)"
        synonyms: [total races, number of race entries, race count]
        desc: "Counts the number of race classification records in the table."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT race)"
        synonyms: [unique races, distinct species count, number of distinct races]
        desc: "Counts the number of unique race or species labels."
      - id: average_race_label_length
        expr: "AVG(LENGTH(race))"
        synonyms: [avg race name length, mean label length]
        desc: "Average number of characters in race or species label text, useful for data quality and naming consistency checks."
  - table_name: superhero
    name: "Superhero Profile Reference Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alignment_id (bigint): The foreign key referencing the character's moral alignment (e.g., good, bad, neutral) in the alignment lookup table.
        observed: 750 rows, 0.8% empty, 3 distinct, range 1 .. 3
      - eye_colour_id (bigint): The foreign key referencing the character's eye colour in the colour lookup table.
        observed: 750 rows, 0% empty, 21 distinct, range 1 .. 35
      - full_name (longtext): The legal or given full name of the character's alter ego or real-world identity.
        observed: 750 rows, 16.3% empty, 483 distinct
      - gender_id (bigint): The foreign key referencing the character's gender in the gender lookup table.
        observed: 750 rows, 0% empty, 3 distinct
        values: '1' (519); '2' (203); '3' (28)
      - hair_colour_id (bigint): The foreign key referencing the character's hair colour in the colour lookup table.
        observed: 750 rows, 0% empty, 26 distinct, range 1 .. 33
      - height_cm (bigint) [unit: cm]: The height of the character measured in centimeters.
        observed: 750 rows, 7.7% empty, 55 distinct, range 0 .. 30480, unit cm
      - id (bigint): The unique system-generated identifier for each superhero record.
        observed: 750 rows, 0% empty, 750 distinct, range 1 .. 756
      - publisher_id (bigint): The foreign key identifying the comic book or media publisher associated with the character.
        observed: 750 rows, 0.4% empty, 25 distinct, range 1 .. 25
      - race_id (bigint): The foreign key referencing the character's race or species in the race lookup table.
        observed: 750 rows, 0.5% empty, 61 distinct, range 1 .. 61
      - skin_colour_id (bigint): The foreign key referencing the character's skin colour in the colour lookup table.
        observed: 750 rows, 0% empty, 16 distinct, range 1 .. 33
      - superhero_name (longtext): The public-facing superhero or character alias used for the character.
        observed: 750 rows, 0% empty, 743 distinct, range 3-D Man .. Zoom
      - weight_kg (bigint) [unit: kg]: The body weight of the character measured in kilograms.
        observed: 750 rows, 8.5% empty, 140 distinct, range 0 .. 90000000, unit kg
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
        desc: "The body weight of the character measured in kilograms."
      - id: height_cm
        expr: "AVG(height_cm)"
        synonyms: [stature, body height, height in centimeters]
        desc: "The height of the character measured in centimeters."
      - id: total_characters
        expr: "COUNT(id)"
        synonyms: [character count, number of superheroes, roster size, total heroes]
        desc: "Count of superhero character records in the table."
      - id: characters_with_weight
        expr: "COUNT(weight_kg)"
        synonyms: [weight records, characters with weight data]
        desc: "Count of character records that have a non-null weight value in kilograms."
      - id: characters_with_height
        expr: "COUNT(height_cm)"
        synonyms: [height records, characters with height data]
        desc: "Count of character records that have a non-null height value in centimeters."
      - id: average_weight_kg
        expr: "AVG(weight_kg)"
        synonyms: [mean weight, avg weight kg, typical body weight]
        desc: "Mean body weight in kilograms across all records with a weight value. Includes zero values and extreme outliers (max observed 90,000,000 kg), so confirm data quality before use."
      - id: average_weight_kg_excl_zero
        expr: "AVG(NULLIF(weight_kg, 0))"
        synonyms: [mean weight without zeros, adjusted average weight]
        desc: "Mean body weight in kilograms, excluding records where weight is recorded as zero, which may be placeholder values."
      - id: average_height_cm
        expr: "AVG(height_cm)"
        synonyms: [mean height, avg height cm, typical height]
        desc: "Mean height in centimeters across all records with a height value. Includes zero values and extreme outliers (max observed 30,480 cm), so confirm data quality before use."
      - id: average_height_cm_excl_zero
        expr: "AVG(NULLIF(height_cm, 0))"
        synonyms: [mean height without zeros, adjusted average height]
        desc: "Mean height in centimeters, excluding records where height is recorded as zero, which may be placeholder values."
      - id: max_height_cm
        expr: "MAX(height_cm)"
        synonyms: [tallest character height, peak height]
        desc: "Tallest recorded height in centimeters. Reflects the observed maximum of 30,480 cm, which may be an outlier."
  - table_name: alignment
    name: "Character Alignment Reference Categories"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alignment (longtext): Free-text field describing the alignment or orientation associated with the record.
        observed: 4 rows, 0% empty, 4 distinct, range Bad .. Neutral
        values: 'Good' (1) = Character with heroic, morally benevolent disposition; 'Bad' (1) = Character with villainous, morally harmful disposition; 'Neutral' (1) = Character with neither clearly good nor bad disposition; 'N/A' (1) = Alignment not applicable or not recorded
      - id (bigint): The unique system-generated numeric identifier for the record.
        observed: 4 rows, 0% empty, 4 distinct, range 1 .. 4
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.alignment.id = alignment_id"
        cardinality: many_to_one
    measures:
      - id: alignment_record_count
        expr: "COUNT(id)"
        synonyms: [record count, alignment count, number of alignments, total alignment records]
        desc: "Counts alignment reference records (one per distinct alignment category in this table)."
      - id: distinct_alignment_count
        expr: "COUNT(DISTINCT alignment)"
        synonyms: [unique alignments, alignment categories, number of distinct alignments]
        desc: "Counts the distinct alignment values present in the alignment column."
      - id: unrecorded_alignment_count
        expr: "SUM(CASE WHEN alignment = 'N/A' THEN 1 ELSE 0 END)"
        synonyms: [not applicable alignment count, missing alignment count, N/A alignment count, unknown alignment count]
        desc: "Counts records where alignment is 'N/A', meaning alignment is not applicable or not recorded."
  - table_name: attribute
    name: "Character Attribute Reference List"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - attribute_name (longtext): The name or label of a specific attribute or property being recorded for an entity.
        observed: 6 rows, 0% empty, 6 distinct, range Combat .. Strength
        values: 'Intelligence' (1) = Hero's mental capability or reasoning ability rating; 'Strength' (1) = Hero's physical force or lifting capacity rating; 'Speed' (1) = Hero's movement velocity or reaction speed rating; 'Durability' (1) = Hero's ability to withstand damage and injury; 'Power' (1) = Hero's innate energy or superpower output rating; 'Combat' (1) = Hero's fighting skill or hand-to-hand proficiency rating
      - id (bigint): The unique system-generated numeric identifier for a record.
        observed: 6 rows, 0% empty, 6 distinct, range 1 .. 6
    joins:
      - target_table: hero_attribute
        condition: "LEFT JOIN superhero.hero_attribute ON superhero.attribute.id = superhero.hero_attribute.attribute_id"
        cardinality: many_to_one
    measures:
      - id: attribute_count
        expr: "COUNT(id)"
        synonyms: [number of attributes, attribute total, attribute records]
        desc: "Counts the number of attribute records (attribute definitions) in the table."
      - id: distinct_attribute_count
        expr: "COUNT(DISTINCT attribute_name)"
        synonyms: [unique attributes, attribute types, number of distinct attributes]
        desc: "Counts the number of unique attribute names, such as Strength, Speed, or Combat."
  - table_name: colour
    name: "Superhero Colour Reference List"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - colour (longtext): The colour associated with the record, stored as free-text description.
        observed: 35 rows, 0% empty, 35 distinct, range Amber .. Yellow/Red
      - id (bigint): The unique system-generated identifier for the record.
        observed: 35 rows, 0% empty, 35 distinct, range 1 .. 35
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
      - id: colour_count
        expr: "COUNT(id)"
        synonyms: [number of colours, colour entries, colour total]
        desc: "Number of colour records in the reference table."
      - id: distinct_colour_count
        expr: "COUNT(DISTINCT colour)"
        synonyms: [unique colours, distinct colour labels, number of unique colour values]
        desc: "Number of unique colour label values in the reference table."
  - table_name: gender
    name: "Superhero Gender Category Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - gender (longtext): The gender identity of the individual as recorded in the source system.
        observed: 3 rows, 0% empty, 3 distinct
        values: 'Male' (1) = Individual recorded as male gender identity.; 'Female' (1) = Individual recorded as female gender identity.; 'N/A' (1) = Gender not applicable or not recorded.
      - id (bigint): The unique system-generated identifier for each record in the table.
        observed: 3 rows, 0% empty, 3 distinct, range 1 .. 3
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.gender.id = gender_id"
        cardinality: many_to_one
    measures:
      - id: total_gender_records
        expr: "COUNT(id)"
        synonyms: [record count, number of gender entries, gender category count]
        desc: "Counts all rows in the gender reference table."
      - id: distinct_gender_categories
        expr: "COUNT(DISTINCT gender)"
        synonyms: [unique gender values, number of gender labels]
        desc: "Counts the number of unique gender category labels."
      - id: male_gender_count
        expr: "SUM(CASE WHEN gender = 'Male' THEN 1 ELSE 0 END)"
        synonyms: [male count, male records]
        desc: "Counts records whose gender is recorded as Male."
      - id: female_gender_count
        expr: "SUM(CASE WHEN gender = 'Female' THEN 1 ELSE 0 END)"
        synonyms: [female count, female records]
        desc: "Counts records whose gender is recorded as Female."
      - id: not_applicable_gender_count
        expr: "SUM(CASE WHEN gender = 'N/A' THEN 1 ELSE 0 END)"
        synonyms: [N/A gender count, unrecorded gender count, gender not applicable count]
        desc: "Counts records whose gender is N/A, meaning not applicable or not recorded."
  - table_name: hero_attribute
    name: "Superhero Attribute Ratings"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - attribute_id (bigint): The unique identifier for a hero attribute type, such as strength, agility, or intelligence.
        observed: 3,738 rows, 0% empty, 6 distinct, range 1 .. 6
      - attribute_value (bigint): The numeric value assigned to a specific attribute for a given hero.
        observed: 3,738 rows, 0% empty, 20 distinct, range 5 .. 100
        values: '35' (406) = Numeric attribute score of 35 for a hero; '25' (400) = Numeric attribute score of 25 for a hero; '85' (280) = Numeric attribute score of 85 for a hero; '100' (279) = Numeric attribute score of 100 for a hero; '50' (243) = Numeric attribute score of 50 for a hero; '15' (222) = Numeric attribute score of 15 for a hero; '10' (222) = Numeric attribute score of 10 for a hero; '80' (216) = Numeric attribute score of 80 for a hero; '30' (172) = Numeric attribute score of 30 for a hero; '45' (160) = Numeric attribute score of 45 for a hero; '75' (150) = Numeric attribute score of 75 for a hero; '95' (141) = Numeric attribute score of 95 for a hero; '60' (140) = Numeric attribute score of 60 for a hero; '90' (135) = Numeric attribute score of 90 for a hero; '20' (135) = Numeric attribute score of 20 for a hero; '55' (125) = Numeric attribute score of 55 for a hero; '70' (109) = Numeric attribute score of 70 for a hero; '65' (102) = Numeric attribute score of 65 for a hero; '40' (91) = Numeric attribute score of 40 for a hero; '5' (10) = Numeric attribute score of 5 for a hero
      - hero_id (bigint): The unique identifier for a hero character in the game.
        observed: 3,738 rows, 0% empty, 623 distinct, range 1 .. 756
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
        synonyms: [attribute score, stat value, attribute level]
        desc: "The numeric value assigned to a specific attribute for a given hero."
      - id: total_attribute_score
        expr: "SUM(attribute_value)"
        synonyms: [total attribute points, sum of attribute scores, aggregate attribute value]
        desc: "Sum of all attribute_value scores across the catalog."
      - id: average_attribute_score
        expr: "AVG(attribute_value)"
        synonyms: [mean attribute score, average attribute value, avg attribute rating]
        desc: "Mean attribute_value across all hero attribute records."
      - id: max_attribute_score
        expr: "MAX(attribute_value)"
        synonyms: [peak attribute score, highest attribute value, top attribute score]
        desc: "Highest attribute_value recorded in the table."
      - id: min_attribute_score
        expr: "MIN(attribute_value)"
        synonyms: [lowest attribute score, floor attribute value, bottom attribute score]
        desc: "Lowest attribute_value recorded in the table."
      - id: attribute_record_count
        expr: "COUNT(*)"
        synonyms: [number of attribute records, attribute row count, total attribute entries]
        desc: "Number of hero attribute records (one row per hero per attribute)."
      - id: distinct_hero_count
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [hero count, unique characters, number of heroes profiled]
        desc: "Number of unique heroes that have at least one attribute record."
      - id: distinct_attribute_type_count
        expr: "COUNT(DISTINCT attribute_id)"
        synonyms: [attribute type count, number of attribute types, distinct attributes measured]
        desc: "Number of unique attribute types present in the data."
      - id: average_score_per_hero
        expr: "CAST(SUM(attribute_value) AS REAL) / COUNT(DISTINCT hero_id)"
        synonyms: [average hero attribute total, mean combined score per character, per-hero attribute average]
        desc: "Total attribute score divided by the number of distinct heroes, giving the average combined attribute score per character."
      - id: high_score_record_count
        expr: "SUM(CASE WHEN attribute_value >= 80 THEN 1 ELSE 0 END)"
        synonyms: [elite attribute count, records scoring 80 plus, high attribute entries]
        desc: "Number of attribute records with a score of 80 or higher."
      - id: high_score_share_pct
        expr: "CAST(100.0 * SUM(CASE WHEN attribute_value >= 80 THEN 1 ELSE 0 END) AS REAL) / COUNT(*)"
        synonyms: [percent of high attribute scores, elite score rate, share of 80-plus attributes]
        desc: "Percentage of attribute records scoring 80 or higher out of all attribute records."
  - table_name: hero_power
    name: "Superhero Power Assignments Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - hero_id (bigint): The unique identifier for a hero record in the system.
        observed: 5,825 rows, 0% empty, 652 distinct, range 1 .. 756
      - power_id (bigint): The unique identifier for a power or ability in the system.
        observed: 5,825 rows, 0% empty, 167 distinct, range 1 .. 167
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.hero_power.hero_id = id"
        cardinality: many_to_one
      - target_table: superpower
        condition: "LEFT JOIN superhero.superpower ON superhero.hero_power.power_id = superhero.superpower.id"
        cardinality: many_to_one
    measures:
      - id: total_hero_power_assignments
        expr: "COUNT(*)"
        synonyms: [total powers assigned, hero power links, ability assignments, power count]
        desc: "Count of hero-power link records, where each row represents one power possessed by one hero."
      - id: distinct_heroes_with_powers
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [unique heroes, heroes with abilities, hero count]
        desc: "Number of unique heroes that have at least one power in the table."
      - id: distinct_powers_assigned
        expr: "COUNT(DISTINCT power_id)"
        synonyms: [unique powers, ability count, distinct abilities]
        desc: "Number of unique powers that are assigned to at least one hero."
      - id: avg_powers_per_hero
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT hero_id), 0)"
        synonyms: [powers per hero, mean powers per hero, average abilities per hero]
        desc: "Average number of powers per hero, calculated as total power assignments divided by distinct heroes."
      - id: avg_heroes_per_power
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT power_id), 0)"
        synonyms: [heroes per power, power popularity, average power adoption]
        desc: "Average number of heroes holding each power, calculated as total power assignments divided by distinct powers."
  - table_name: superpower
    name: "Superpower Reference Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint): The unique system-generated identifier for each power record.
        observed: 167 rows, 0% empty, 167 distinct, range 1 .. 167
      - power_name (longtext): The name of a superpower or ability associated with a record.
        observed: 167 rows, 0% empty, 167 distinct, range Accelerated Healing .. Wind Control
    joins:
      - target_table: hero_power
        condition: "LEFT JOIN superhero.hero_power ON superhero.superpower.id = superhero.hero_power.power_id"
        cardinality: many_to_one
    measures:
      - id: power_count
        expr: "COUNT(id)"
        synonyms: [number of powers, total powers, power records]
        desc: "Counts the number of superpower records in the catalog."
      - id: distinct_power_name_count
        expr: "COUNT(DISTINCT power_name)"
        synonyms: [unique powers, distinct abilities, unique power names]
        desc: "Counts the number of unique superpower names in the catalog."
      - id: avg_power_name_length
        expr: "AVG(LENGTH(power_name))"
        synonyms: [average name length, mean power name length]
        desc: "Average number of characters in superpower names."
      - id: multi_word_power_count
        expr: "SUM(CASE WHEN power_name LIKE '% %' THEN 1 ELSE 0 END)"
        synonyms: [compound power count, multi-word abilities]
        desc: "Counts superpowers whose names contain more than one word, identified by a space character."
