semantic_models:
  - table_name: publisher
    name: "Comic Publisher Reference List"
    type: Physical Table
    measures:
      - id: publisher_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [number of publishers, total publishers, publisher total]
        desc: "Count of distinct publisher records in the reference list."
      - id: distinct_publisher_name_count
        expr: "COUNT(DISTINCT publisher_name)"
        synonyms: [unique publisher names, distinct publishers]
        desc: "Count of unique publisher names, useful for confirming that ..."
    dimensions:
      - id: publisher_name
        type: physical
        column: "publisher_name"
        column_in_sql: "publisher_name"
        synonyms: [publisher, publishing company, publisher org]
        role: SliceKey
      - id: publisher_id
        type: derived
        logic: "CAST(id AS TEXT)"
        synonyms: [publisher key, publisher identifier, publisher surrogate key]
        role: SliceKey
      - id: publisher_name_initial
        type: derived
        logic: "UPPER(SUBSTRING(publisher_name, 1, 1))"
        synonyms: [publisher letter, alphabetical publisher group, name first letter]
        role: SliceKey
      - id: publisher_alpha_group
        type: derived
        logic: "CASE WHEN UPPER(SUBSTRING(publisher_name, 1, 1)) BETWEEN 'A' AND 'M' THEN 'A-M' WHEN UPPER(SUBSTRING(publisher_name, 1, 1)) BETWEEN 'N' AND 'Z' THEN 'N-Z' ELSE 'Other' END"
        synonyms: [publisher letter range, alpha bucket, name range group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - id (bigint)
      - publisher_name (longtext)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.publisher.id = publisher_id"
        cardinality: many_to_one
  - table_name: race
    name: "Superhero Race Reference Catalog"
    type: Physical Table
    measures:
      - id: race_record_count
        expr: "COUNT(id)"
        synonyms: [total races, race count, number of race records]
        desc: "Total number of superhero race records in the table."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT race)"
        synonyms: [unique races, distinct race types, number of distinct races]
        desc: "Number of unique race categories present in the table."
      - id: human_race_count
        expr: "SUM(CASE WHEN race = 'Human' THEN 1 ELSE 0 END)"
        synonyms: [human count, human species count]
        desc: "Number of race records classified as Human."
      - id: non_human_race_count
        expr: "SUM(CASE WHEN race <> 'Human' THEN 1 ELSE 0 END)"
        synonyms: [non-human count, alien and other species count]
        desc: "Number of race records not classified as Human."
      - id: human_race_share_pct
        expr: "CAST(100.0 * SUM(CASE WHEN race = 'Human' THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(id), 0)"
        synonyms: [human percentage, human share, percent human]
        desc: "Percentage of race records classified as Human out of all ra..."
    dimensions:
      - id: race
        type: physical
        column: "race"
        column_in_sql: "race"
        synonyms: [racial category, race classification, ethnic group]
        role: SliceKey
      - id: race_human_flag
        type: derived
        logic: "CASE WHEN race = 'Human' THEN 'Human' ELSE 'Non-Human' END"
        synonyms: [human vs non-human, human category, species group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - id (bigint)
      - race (longtext)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.race.id = race_id"
        cardinality: many_to_one
  - table_name: superhero
    name: "Superhero Profile Reference Data"
    type: Physical Table
    measures:
      - id: weight_kg
        expr: "AVG(weight_kg)"
        synonyms: [body weight, mass, weight in kilograms]
        desc: "The weight of the character in kilograms."
      - id: height_cm
        expr: "AVG(height_cm)"
        synonyms: [stature, body height, height in centimeters]
        desc: "The height of the character in centimeters."
      - id: total_characters
        expr: "COUNT(DISTINCT id)"
        synonyms: [character count, superhero count, profile count]
        desc: "Count of distinct superhero profiles in the catalog."
      - id: avg_height_cm
        expr: "AVG(CASE WHEN height_cm > 0 THEN height_cm END)"
        synonyms: [mean height, average character height]
        desc: "Average height in centimeters, excluding non-positive placeh..."
      - id: avg_weight_kg
        expr: "AVG(CASE WHEN weight_kg > 0 THEN weight_kg END)"
        synonyms: [mean weight, average character weight]
        desc: "Average weight in kilograms, excluding non-positive placehol..."
      - id: max_height_cm
        expr: "MAX(CASE WHEN height_cm > 0 THEN height_cm END)"
        synonyms: [tallest character, peak height]
        desc: "Tallest recorded character height in centimeters, excluding ..."
      - id: min_height_cm
        expr: "MIN(CASE WHEN height_cm > 0 THEN height_cm END)"
        synonyms: [shortest character, lowest height]
        desc: "Shortest recorded character height in centimeters, excluding..."
      - id: max_weight_kg
        expr: "MAX(CASE WHEN weight_kg > 0 THEN weight_kg END)"
        synonyms: [heaviest character, peak weight]
        desc: "Heaviest recorded character weight in kilograms, excluding n..."
      - id: min_weight_kg
        expr: "MIN(CASE WHEN weight_kg > 0 THEN weight_kg END)"
        synonyms: [lightest character, lowest weight]
        desc: "Lightest recorded character weight in kilograms, excluding n..."
      - id: avg_bmi
        expr: "AVG(CASE WHEN weight_kg > 0 AND height_cm > 0 THEN CAST(weight_kg AS REAL) / POWER(CAST(height_cm AS REAL) / 100.0, 2) END)"
        synonyms: [mean BMI, body mass index average]
        desc: "Average body mass index (kg/m2) computed where both weight a..."
      - id: heavy_character_count
        expr: "SUM(CASE WHEN weight_kg > 120 THEN 1 ELSE 0 END)"
        synonyms: [characters over 120 kg, heavyweight count]
        desc: "Number of characters weighing over 120 kg."
      - id: tall_character_count
        expr: "SUM(CASE WHEN height_cm > 200 THEN 1 ELSE 0 END)"
        synonyms: [characters over 200 cm, giant count]
        desc: "Number of characters taller than 200 cm."
    dimensions:
      - id: alignment_id
        type: physical
        column: "alignment_id"
        column_in_sql: "alignment_id"
        synonyms: [moral alignment code, alignment key, character alignment]
        role: MeasureCandidate
      - id: publisher_id
        type: physical
        column: "publisher_id"
        column_in_sql: "publisher_id"
        synonyms: [publisher code, publisher key, comic publisher reference]
        role: MeasureCandidate
      - id: race_id
        type: physical
        column: "race_id"
        column_in_sql: "race_id"
        synonyms: [species ID, race code, character species]
        role: MeasureCandidate
      - id: skin_colour_id
        type: physical
        column: "skin_colour_id"
        column_in_sql: "skin_colour_id"
        synonyms: [skin color code, skin tone ID, complexion reference]
        role: MeasureCandidate
      - id: hair_colour_id
        type: physical
        column: "hair_colour_id"
        column_in_sql: "hair_colour_id"
        synonyms: [hair color code, hair shade ID, hair colour reference]
        role: MeasureCandidate
      - id: eye_colour_id
        type: physical
        column: "eye_colour_id"
        column_in_sql: "eye_colour_id"
        synonyms: [eye color code, eye shade ID, eye colour reference]
        role: MeasureCandidate
      - id: gender_id
        type: physical
        column: "gender_id"
        column_in_sql: "gender_id"
        synonyms: [gender code, sex ID, gender reference]
        role: MeasureCandidate
      - id: height_band
        type: derived
        logic: "CASE WHEN height_cm <= 0 THEN 'Unknown' WHEN height_cm < 150 THEN 'Under 150 cm' WHEN height_cm < 180 THEN '150-179 cm' WHEN height_cm < 200 THEN '180-199 cm' ELSE '200+ cm' END"
        synonyms: [height group, height category, height range]
        role: SliceKey
      - id: weight_band
        type: derived
        logic: "CASE WHEN weight_kg <= 0 THEN 'Unknown' WHEN weight_kg < 60 THEN 'Under 60 kg' WHEN weight_kg < 90 THEN '60-89 kg' WHEN weight_kg < 120 THEN '90-119 kg' ELSE '120+ kg' END"
        synonyms: [weight group, weight category, weight range]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - alignment_id (bigint)
      - eye_colour_id (bigint)
      - full_name (longtext)
      - gender_id (bigint)
      - hair_colour_id (bigint)
      - height_cm (bigint)
      - id (bigint)
      - publisher_id (bigint)
      - race_id (bigint)
      - skin_colour_id (bigint)
      - superhero_name (longtext)
      - weight_kg (bigint)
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
  - table_name: alignment
    name: "Character Alignment Reference Categories"
    type: Physical Table
    measures:
      - id: alignment_count
        expr: "COUNT(id)"
        synonyms: [number of alignments, alignment total, total alignments]
        desc: "Counts the number of alignment records in the lookup table."
      - id: distinct_alignment_count
        expr: "COUNT(DISTINCT alignment)"
        synonyms: [unique alignments, alignment variety, distinct alignment values]
        desc: "Counts the number of unique alignment values."
    dimensions:
      - id: alignment
        type: physical
        column: "alignment"
        column_in_sql: "alignment"
        synonyms: [character alignment, moral alignment, orientation, alignment type]
        role: SliceKey
      - id: alignment_id
        type: derived
        logic: "id"
        synonyms: [alignment key, alignment identifier, alignment code]
        role: MeasureCandidate
      - id: alignment_group
        type: derived
        logic: "CASE WHEN LOWER(alignment) LIKE '%good%' THEN 'Good' WHEN LOWER(alignment) LIKE '%bad%' OR LOWER(alignment) LIKE '%evil%' THEN 'Bad' WHEN LOWER(alignment) LIKE '%neutral%' THEN 'Neutral' ELSE 'Other' END"
        synonyms: [alignment category, moral category, alignment class, good bad neutral]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - alignment (longtext)
      - id (bigint)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.alignment.id = alignment_id"
        cardinality: many_to_one
  - table_name: attribute
    name: "Character Attribute Reference List"
    type: Physical Table
    measures:
      - id: attribute_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [number of attributes, attribute total, attribute records]
        desc: "Count of distinct attribute records in the reference table."
      - id: distinct_attribute_name_count
        expr: "COUNT(DISTINCT attribute_name)"
        synonyms: [unique attribute names, distinct attribute labels, attribute name count]
        desc: "Count of unique attribute names, which should match the attr..."
    dimensions:
      - id: attribute_name
        type: physical
        column: "attribute_name"
        column_in_sql: "attribute_name"
        synonyms: [attribute, trait, ability, characteristic, attribute category]
        role: SliceKey
      - id: attribute_id
        type: derived
        logic: "id"
        synonyms: [attribute key, attribute identifier, attribute surrogate key]
        role: MeasureCandidate
      - id: attribute_name_length
        type: derived
        logic: "LENGTH(attribute_name)"
        synonyms: [name length, label length, attribute text length]
        role: MeasureCandidate
      - id: attribute_name_initial
        type: derived
        logic: "UPPER(SUBSTRING(attribute_name, 1, 1))"
        synonyms: [starting letter, alphabetical group, attribute initial]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - attribute_name (longtext)
      - id (bigint)
    joins:
      - target_table: hero_attribute
        condition: "LEFT JOIN superhero.hero_attribute ON superhero.attribute.id = superhero.hero_attribute.attribute_id"
        cardinality: many_to_one
  - table_name: colour
    name: "Superhero Colour Reference List"
    type: Physical Table
    measures:
      - id: colour_count
        expr: "COUNT(id)"
        synonyms: [number of colours, colour records, total colours]
        desc: "Counts the number of colour reference records."
      - id: distinct_colour_count
        expr: "COUNT(DISTINCT colour)"
        synonyms: [unique colours, distinct colour names, number of unique colour values]
        desc: "Counts the number of unique colour names in the reference ta..."
    dimensions:
      - id: colour_name
        type: derived
        logic: "colour"
        synonyms: [colour, colour label, colour category]
        role: SliceKey
      - id: colour_id
        type: derived
        logic: "id"
        synonyms: [colour key, colour identifier, colour surrogate key]
        role: MeasureCandidate
      - id: colour_initial
        type: derived
        logic: "UPPER(SUBSTRING(colour, 1, 1))"
        synonyms: [colour first letter, colour alphabetical group]
        role: SliceKey
      - id: colour_name_length
        type: derived
        logic: "LENGTH(colour)"
        synonyms: [colour name character count, colour text length]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - colour (longtext)
      - id (bigint)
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
  - table_name: gender
    name: "Superhero Gender Category Reference"
    type: Physical Table
    measures:
      - id: gender_record_count
        expr: "COUNT(id)"
        synonyms: [gender count, number of gender categories, gender lookup rows]
        desc: "Total number of gender reference records in the table."
      - id: distinct_gender_count
        expr: "COUNT(DISTINCT gender)"
        synonyms: [unique gender categories, gender category count, distinct gender labels]
        desc: "Number of unique gender category labels in the table."
    dimensions:
      - id: gender
        type: physical
        column: "gender"
        column_in_sql: "gender"
        synonyms: [gender category, gender label, gender identity]
        role: SliceKey
      - id: gender_id
        type: derived
        logic: "id"
        synonyms: [gender key, gender surrogate key, gender reference ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - gender (longtext)
      - id (bigint)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.gender.id = gender_id"
        cardinality: many_to_one
  - table_name: hero_attribute
    name: "Superhero Attribute Ratings"
    type: Physical Table
    measures:
      - id: attribute_value
        expr: "AVG(attribute_value)"
        synonyms: [attribute score, stat value, attribute amount]
        desc: "The numeric value recorded for a specific attribute of a her..."
      - id: total_attribute_value
        expr: "SUM(attribute_value)"
        synonyms: [total stat points, aggregate rating, sum of attribute scores]
        desc: "Sum of all recorded attribute values across heroes and attri..."
      - id: average_attribute_value
        expr: "AVG(attribute_value)"
        synonyms: [average rating, mean stat value, avg power level]
        desc: "Mean attribute value across all recorded hero attribute rati..."
      - id: min_attribute_value
        expr: "MIN(attribute_value)"
        synonyms: [lowest rating, minimum stat, weakest score]
        desc: "Lowest recorded attribute value."
      - id: max_attribute_value
        expr: "MAX(attribute_value)"
        synonyms: [highest rating, peak stat, top score]
        desc: "Highest recorded attribute value."
      - id: attribute_value_std_dev
        expr: "STDDEV_POP(attribute_value)"
        synonyms: [rating spread, power variability, stat volatility]
        desc: "Standard deviation of attribute values, indicating how widel..."
      - id: attribute_record_count
        expr: "COUNT(*)"
        synonyms: [number of ratings, record total, attribute entries]
        desc: "Number of hero attribute rating records."
      - id: distinct_hero_count
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [hero count, unique heroes, number of characters]
        desc: "Number of unique heroes that have at least one attribute rat..."
      - id: distinct_attribute_type_count
        expr: "COUNT(DISTINCT attribute_id)"
        synonyms: [attribute type count, number of stat types, unique attributes]
        desc: "Number of unique attribute types recorded in the dataset."
    dimensions:
      - id: hero_id
        type: physical
        column: "hero_id"
        column_in_sql: "hero_id"
        synonyms: [character ID, superhero ID, hero key]
        role: MeasureCandidate
      - id: attribute_id
        type: physical
        column: "attribute_id"
        column_in_sql: "attribute_id"
        synonyms: [stat type ID, attribute key, trait ID]
        role: MeasureCandidate
      - id: attribute_value_tier
        type: derived
        logic: "CASE WHEN attribute_value >= 80 THEN 'Elite' WHEN attribute_value >= 50 THEN 'Strong' WHEN attribute_value >= 20 THEN 'Average' ELSE 'Weak' END"
        synonyms: [power tier, rating band, power level category, stat tier]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - attribute_id (bigint)
      - attribute_value (bigint)
      - hero_id (bigint)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.hero_attribute.hero_id = id"
        cardinality: many_to_one
      - target_table: attribute
        condition: "LEFT JOIN superhero.attribute ON superhero.hero_attribute.attribute_id = superhero.attribute.id"
        cardinality: many_to_one
  - table_name: hero_power
    name: "Superhero Power Assignments Reference"
    type: Physical Table
    measures:
      - id: total_hero_power_links
        expr: "COUNT(*)"
        synonyms: [total power assignments, hero power count, power link count]
        desc: "Count of hero-to-power assignment records, representing the ..."
      - id: distinct_powers
        expr: "COUNT(DISTINCT power_id)"
        synonyms: [unique powers, power count, number of powers]
        desc: "Count of unique powers that are assigned to at least one her..."
      - id: distinct_heroes
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [unique heroes, hero count, number of heroes with powers]
        desc: "Count of unique heroes that have at least one power assigned..."
      - id: avg_powers_per_hero
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT hero_id), 0)"
        synonyms: [powers per hero, mean powers per hero, average power count per hero]
        desc: "Average number of powers assigned per hero, calculated as to..."
      - id: avg_heroes_per_power
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT power_id), 0)"
        synonyms: [heroes per power, power popularity, average power adoption]
        desc: "Average number of heroes sharing each power, calculated as t..."
    dimensions:
      - id: power_id
        type: physical
        column: "power_id"
        column_in_sql: "power_id"
        synonyms: [power key, power identifier, ability ID]
        role: MeasureCandidate
      - id: hero_id
        type: physical
        column: "hero_id"
        column_in_sql: "hero_id"
        synonyms: [hero key, character ID, superhero identifier]
        role: MeasureCandidate
      - id: power_id_band
        type: derived
        logic: "CAST(FLOOR(CAST(power_id AS REAL) / 10) * 10 AS TEXT) || '-' || CAST(FLOOR(CAST(power_id AS REAL) / 10) * 10 + 9 AS TEXT)"
        synonyms: [power ID range, power catalog segment, power ID group]
        role: SliceKey
      - id: hero_id_band
        type: derived
        logic: "CAST(FLOOR(CAST(hero_id AS REAL) / 10) * 10 AS TEXT) || '-' || CAST(FLOOR(CAST(hero_id AS REAL) / 10) * 10 + 9 AS TEXT)"
        synonyms: [hero ID range, roster segment, hero ID group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - hero_id (bigint)
      - power_id (bigint)
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.hero_power.hero_id = id"
        cardinality: many_to_one
      - target_table: superpower
        condition: "LEFT JOIN superhero.superpower ON superhero.hero_power.power_id = superhero.superpower.id"
        cardinality: many_to_one
  - table_name: superpower
    name: "Superpower Reference Catalog"
    type: Physical Table
    measures:
      - id: total_powers
        expr: "COUNT(id)"
        synonyms: [power count, number of powers, total abilities]
        desc: "Count of superpower records in the table."
      - id: distinct_power_names
        expr: "COUNT(DISTINCT power_name)"
        synonyms: [unique powers, unique ability names, distinct abilities]
        desc: "Count of unique power names, excluding duplicate entries of ..."
      - id: avg_power_name_length
        expr: "AVG(LENGTH(power_name))"
        synonyms: [average name length, mean power name characters]
        desc: "Average number of characters in power names."
      - id: max_power_name_length
        expr: "MAX(LENGTH(power_name))"
        synonyms: [longest power name, max name length]
        desc: "Longest power name measured in characters."
      - id: multi_word_power_count
        expr: "SUM(CASE WHEN power_name LIKE '% %' THEN 1 ELSE 0 END)"
        synonyms: [compound power count, multi-word abilities]
        desc: "Number of powers whose names contain more than one word (at ..."
    dimensions:
      - id: power_name
        type: physical
        column: "power_name"
        column_in_sql: "power_name"
        synonyms: [ability name, power label, superpower name]
        role: SliceKey
      - id: power_id
        type: derived
        logic: "id"
        synonyms: [power key, superpower ID, power identifier]
        role: MeasureCandidate
      - id: power_name_initial
        type: derived
        logic: "UPPER(LEFT(power_name, 1))"
        synonyms: [starting letter, alphabetical group, first letter]
        role: SliceKey
      - id: power_name_length_band
        type: derived
        logic: "CASE WHEN LENGTH(power_name) <= 8 THEN 'Short' WHEN LENGTH(power_name) <= 15 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length category, name size group]
        role: SliceKey
      - id: power_name_word_count
        type: derived
        logic: "LENGTH(TRIM(power_name)) - LENGTH(REPLACE(TRIM(power_name), ' ', '')) + 1"
        synonyms: [word count, number of words in power name]
        role: MeasureCandidate
      - id: power_name_format
        type: derived
        logic: "CASE WHEN TRIM(power_name) LIKE '% %' THEN 'Multi-Word' ELSE 'Single Word' END"
        synonyms: [name structure, single or compound name]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - id (bigint)
      - power_name (longtext)
    joins:
      - target_table: hero_power
        condition: "LEFT JOIN superhero.hero_power ON superhero.superpower.id = superhero.hero_power.power_id"
        cardinality: many_to_one
