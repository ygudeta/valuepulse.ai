semantic_models:
  - table_name: publisher
    name: "Comic Publisher Reference List"
    type: Physical Table
    measures:
      - id: total_publishers
        expr: "COUNT(id)"
        synonyms: [publisher count, number of publishers, publisher total]
        desc: "Count of publisher records in the table."
      - id: distinct_publisher_names
        expr: "COUNT(DISTINCT publisher_name)"
        synonyms: [unique publishers, distinct publishers, publisher name count]
        desc: "Count of unique publisher names."
      - id: avg_publisher_name_length
        expr: "AVG(LENGTH(publisher_name))"
        synonyms: [average name length, mean publisher name length]
        desc: "Average number of characters in publisher names."
      - id: max_publisher_id
        expr: "MAX(id)"
        synonyms: [highest publisher id, latest publisher id]
        desc: "Highest surrogate identifier assigned to a publisher record."
    dimensions:
      - id: publisher_name
        type: physical
        column: "publisher_name"
        column_in_sql: "publisher_name"
        synonyms: [publisher, company, publishing house, comic publisher]
        role: SliceKey
      - id: publisher_id
        type: derived
        logic: "id"
        synonyms: [publisher key, publisher surrogate key]
        role: MeasureCandidate
      - id: publisher_name_initial
        type: derived
        logic: "UPPER(LEFT(publisher_name, 1))"
        synonyms: [publisher letter, alphabetical group, name first letter]
        role: SliceKey
      - id: publisher_name_length_band
        type: derived
        logic: "CASE WHEN LENGTH(publisher_name) <= 8 THEN 'Short' WHEN LENGTH(publisher_name) <= 15 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length group, publisher name size]
        role: SliceKey
      - id: major_publisher_group
        type: derived
        logic: "CASE WHEN UPPER(publisher_name) LIKE '%MARVEL%' THEN 'Marvel' WHEN UPPER(publisher_name) LIKE 'DC %' OR UPPER(publisher_name) LIKE '%DC COMICS%' THEN 'DC' ELSE 'Other Publishers' END"
        synonyms: [big two publisher, major publisher, publisher tier]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - id (bigint): The unique system-generated identifier for each record.
      - publisher_name (longtext): The name of the organization or entity that published the record.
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
        synonyms: [number of races, race entries, total race records, race count]
        desc: "Counts the number of race classification records in the table."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT race)"
        synonyms: [unique races, distinct species count, number of distinct races, race variety]
        desc: "Counts the number of unique race or species classification labels."
    dimensions:
      - id: race
        type: physical
        column: "race"
        column_in_sql: "race"
        synonyms: [species, race name, racial classification, ethnicity, origin]
        role: SliceKey
      - id: race_id
        type: derived
        logic: "id"
        synonyms: [race key, race identifier, race surrogate key]
        role: MeasureCandidate
      - id: race_initial
        type: derived
        logic: "UPPER(LEFT(race, 1))"
        synonyms: [race first letter, alphabetical group, race letter]
        role: SliceKey
      - id: race_group
        type: derived
        logic: "CASE WHEN LOWER(race) LIKE '%human%' THEN 'Human-Based' ELSE 'Non-Human or Other' END"
        synonyms: [race category, species group, human vs non-human, classification group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - id (bigint): The unique system-generated identifier for the record.
      - race (longtext): The self-reported racial or ethnic category of the individual.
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
        desc: "The body weight of the character measured in kilograms."
      - id: height_cm
        expr: "AVG(height_cm)"
        synonyms: [stature, body height, height in centimeters]
        desc: "The height of the character measured in centimeters."
      - id: character_count
        expr: "COUNT(id)"
        synonyms: [number of characters, roster size, total heroes]
        desc: "Number of superhero character records in the dataset."
      - id: distinct_publisher_count
        expr: "COUNT(DISTINCT publisher_id)"
        synonyms: [publisher count, number of publishers]
        desc: "Number of unique publishers represented in the roster."
      - id: average_height_cm
        expr: "AVG(CASE WHEN height_cm > 0 THEN height_cm END)"
        synonyms: [mean height, avg height, typical height]
        desc: "Mean height of characters in centimeters, excluding records with non-positive height values that typically represent unknown data."
      - id: average_weight_kg
        expr: "AVG(CASE WHEN weight_kg > 0 THEN weight_kg END)"
        synonyms: [mean weight, avg weight, typical weight]
        desc: "Mean body weight of characters in kilograms, excluding records with non-positive weight values that typically represent unknown data."
      - id: max_height_cm
        expr: "MAX(CASE WHEN height_cm > 0 THEN height_cm END)"
        synonyms: [tallest height, peak height]
        desc: "Tallest recorded character height in centimeters, excluding unknown values."
      - id: min_height_cm
        expr: "MIN(CASE WHEN height_cm > 0 THEN height_cm END)"
        synonyms: [shortest height, lowest height]
        desc: "Shortest recorded character height in centimeters, excluding unknown values."
      - id: max_weight_kg
        expr: "MAX(CASE WHEN weight_kg > 0 THEN weight_kg END)"
        synonyms: [heaviest weight, peak weight]
        desc: "Heaviest recorded character weight in kilograms, excluding unknown values."
      - id: min_weight_kg
        expr: "MIN(CASE WHEN weight_kg > 0 THEN weight_kg END)"
        synonyms: [lightest weight, lowest weight]
        desc: "Lightest recorded character weight in kilograms, excluding unknown values."
    dimensions:
      - id: superhero_name
        type: physical
        column: "superhero_name"
        column_in_sql: "superhero_name"
        synonyms: [hero name, alias, character name]
        role: SliceKey
      - id: alignment_id
        type: physical
        column: "alignment_id"
        column_in_sql: "alignment_id"
        synonyms: [alignment key, moral alignment code]
        role: MeasureCandidate
      - id: publisher_id
        type: physical
        column: "publisher_id"
        column_in_sql: "publisher_id"
        synonyms: [publisher key, studio id, comic publisher code]
        role: MeasureCandidate
      - id: race_id
        type: physical
        column: "race_id"
        column_in_sql: "race_id"
        synonyms: [species id, race key]
        role: MeasureCandidate
      - id: skin_colour_id
        type: physical
        column: "skin_colour_id"
        column_in_sql: "skin_colour_id"
        synonyms: [skin color id, skin tone code]
        role: MeasureCandidate
      - id: hair_colour_id
        type: physical
        column: "hair_colour_id"
        column_in_sql: "hair_colour_id"
        synonyms: [hair color id, hair color code]
        role: MeasureCandidate
      - id: eye_colour_id
        type: physical
        column: "eye_colour_id"
        column_in_sql: "eye_colour_id"
        synonyms: [eye color id, eye color code]
        role: MeasureCandidate
      - id: gender_id
        type: physical
        column: "gender_id"
        column_in_sql: "gender_id"
        synonyms: [gender code, sex id]
        role: MeasureCandidate
      - id: height_band
        type: derived
        logic: "CASE WHEN height_cm IS NULL OR height_cm <= 0 THEN 'Unknown' WHEN height_cm < 150 THEN 'Under 150 cm' WHEN height_cm < 180 THEN '150-179 cm' WHEN height_cm < 210 THEN '180-209 cm' ELSE '210 cm and above' END"
        synonyms: [height range, height category, height group]
        role: SliceKey
      - id: weight_band
        type: derived
        logic: "CASE WHEN weight_kg IS NULL OR weight_kg <= 0 THEN 'Unknown' WHEN weight_kg < 60 THEN 'Under 60 kg' WHEN weight_kg < 90 THEN '60-89 kg' WHEN weight_kg < 120 THEN '90-119 kg' ELSE '120 kg and above' END"
        synonyms: [weight range, weight category, weight group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - alignment_id (bigint): The foreign key referencing the character's moral alignment (e.g., good, bad, neutral) in the alignment lookup table.
      - eye_colour_id (bigint): The foreign key referencing the character's eye colour in the colour lookup table.
      - full_name (longtext): The legal or given full name of the character's alter ego or real-world identity.
      - gender_id (bigint): The foreign key referencing the character's gender in the gender lookup table.
        values: '1' (519); '2' (203); '3' (28)
      - hair_colour_id (bigint): The foreign key referencing the character's hair colour in the colour lookup table.
      - height_cm (bigint) [unit: cm]: The height of the character measured in centimeters.
      - id (bigint): The unique system-generated identifier for each superhero record.
      - publisher_id (bigint): The foreign key identifying the comic book or media publisher associated with the character.
      - race_id (bigint): The foreign key referencing the character's race or species in the race lookup table.
      - skin_colour_id (bigint): The foreign key referencing the character's skin colour in the colour lookup table.
      - superhero_name (longtext): The public-facing superhero or character alias used for the character.
      - weight_kg (bigint) [unit: kg]: The body weight of the character measured in kilograms.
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
      - id: alignment_record_count
        expr: "COUNT(id)"
        synonyms: [alignment count, number of alignments, record count]
        desc: "Counts the number of alignment records in the table."
      - id: distinct_alignment_count
        expr: "COUNT(DISTINCT alignment)"
        synonyms: [unique alignments, distinct alignment values, alignment variety]
        desc: "Counts the number of unique alignment text values."
    dimensions:
      - id: alignment
        type: physical
        column: "alignment"
        column_in_sql: "alignment"
        synonyms: [moral alignment, character alignment, orientation, alignment type]
        role: SliceKey
      - id: alignment_group
        type: derived
        logic: "CASE WHEN LOWER(alignment) LIKE '%neutral%' THEN 'Neutral' WHEN LOWER(alignment) LIKE '%good%' THEN 'Good' WHEN LOWER(alignment) LIKE '%bad%' THEN 'Bad' ELSE 'Other' END"
        synonyms: [alignment category, moral category, alignment segment]
        role: SliceKey
      - id: alignment_id
        type: derived
        logic: "id"
        synonyms: [alignment key, record ID, surrogate key]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - alignment (longtext): Free-text field describing the alignment or orientation associated with the record.
        values: 'Good' (1) = Character with heroic, morally benevolent disposition; 'Bad' (1) = Character with villainous, morally harmful disposition; 'Neutral' (1) = Character with neither clearly good nor bad disposition; 'N/A' (1) = Alignment not applicable or not recorded
      - id (bigint): The unique system-generated numeric identifier for the record.
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.alignment.id = alignment_id"
        cardinality: many_to_one
  - table_name: attribute
    name: "Character Attribute Reference List"
    type: Physical Table
    measures:
      - id: attribute_count
        expr: "COUNT(id)"
        synonyms: [number of attributes, attribute total, attribute records]
        desc: "Counts the number of attribute records."
      - id: distinct_attribute_name_count
        expr: "COUNT(DISTINCT attribute_name)"
        synonyms: [unique attributes, distinct attributes, number of attribute types]
        desc: "Counts the number of unique attribute names defined in the catalog."
    dimensions:
      - id: attribute_name
        type: physical
        column: "attribute_name"
        column_in_sql: "attribute_name"
        synonyms: [attribute, attribute label, capability name, trait name]
        role: SliceKey
      - id: attribute_id
        type: derived
        logic: "id"
        synonyms: [attribute key, attribute number, attribute identifier]
        role: MeasureCandidate
      - id: attribute_category
        type: derived
        logic: "CASE WHEN LOWER(attribute_name) IN ('strength', 'speed', 'durability', 'stamina', 'agility') THEN 'Physical' WHEN LOWER(attribute_name) IN ('intelligence', 'strategy', 'combat skills', 'combat') THEN 'Mental and Tactical' WHEN LOWER(attribute_name) IN ('power', 'energy projection', 'energy') THEN 'Power' ELSE 'Other' END"
        synonyms: [attribute group, attribute type, capability category, attribute class]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - attribute_name (longtext): The name or label of a specific attribute or property being recorded for an entity.
        values: 'Intelligence' (1) = Hero's mental capability or reasoning ability rating; 'Strength' (1) = Hero's physical force or lifting capacity rating; 'Speed' (1) = Hero's movement velocity or reaction speed rating; 'Durability' (1) = Hero's ability to withstand damage and injury; 'Power' (1) = Hero's innate energy or superpower output rating; 'Combat' (1) = Hero's fighting skill or hand-to-hand proficiency rating
      - id (bigint): The unique system-generated numeric identifier for a record.
    joins:
      - target_table: hero_attribute
        condition: "LEFT JOIN superhero.hero_attribute ON superhero.attribute.id = superhero.hero_attribute.attribute_id"
        cardinality: many_to_one
  - table_name: colour
    name: "Superhero Colour Reference List"
    type: Physical Table
    measures:
      - id: colour_entry_count
        expr: "COUNT(id)"
        synonyms: [number of colours, colour records, total colour entries]
        desc: "Counts the number of colour reference entries in the table."
      - id: distinct_colour_count
        expr: "COUNT(DISTINCT colour)"
        synonyms: [unique colours, distinct colour labels, colour label count]
        desc: "Counts the number of unique colour labels."
      - id: avg_colour_name_length
        expr: "AVG(LENGTH(colour))"
        synonyms: [mean colour label length, average label length]
        desc: "Average number of characters in colour labels."
    dimensions:
      - id: colour_label
        type: derived
        logic: "colour"
        synonyms: [colour, colour name, colour value, attribute colour]
        role: SliceKey
      - id: colour_initial_letter
        type: derived
        logic: "UPPER(LEFT(colour, 1))"
        synonyms: [colour first letter, colour alphabetical group, colour starting letter]
        role: SliceKey
      - id: colour_name_length_group
        type: derived
        logic: "CASE WHEN LENGTH(colour) <= 5 THEN 'Short' WHEN LENGTH(colour) <= 10 THEN 'Medium' ELSE 'Long' END"
        synonyms: [colour length category, label length band, colour name size]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - colour (longtext): The colour associated with the record, stored as free-text description.
      - id (bigint): The unique system-generated identifier for the record.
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
      - id: total_gender_records
        expr: "COUNT(id)"
        synonyms: [gender count, number of gender entries, total gender entries]
        desc: "Count of all gender reference records in the table."
      - id: distinct_gender_count
        expr: "COUNT(DISTINCT gender)"
        synonyms: [unique gender categories, number of gender categories, gender category count]
        desc: "Count of unique gender category values in the table."
    dimensions:
      - id: gender
        type: physical
        column: "gender"
        column_in_sql: "gender"
        synonyms: [gender identity, gender category, gender label]
        role: SliceKey
      - id: gender_id
        type: derived
        logic: "id"
        synonyms: [gender key, gender identifier, gender surrogate key]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - gender (longtext): The gender identity of the individual as recorded in the source system.
        values: 'Male' (1) = Individual recorded as male gender identity.; 'Female' (1) = Individual recorded as female gender identity.; 'N/A' (1) = Gender not applicable or not recorded.
      - id (bigint): The unique system-generated identifier for each record in the table.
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
        synonyms: [attribute score, stat value, attribute level]
        desc: "The numeric value assigned to a specific attribute for a given hero."
      - id: total_attribute_value
        expr: "SUM(attribute_value)"
        synonyms: [total attribute score, sum of attribute values, aggregate attribute points]
        desc: "Sum of all attribute_value scores across the selected hero attribute records."
      - id: average_attribute_value
        expr: "AVG(attribute_value)"
        synonyms: [average attribute score, mean attribute value, avg attribute rating]
        desc: "Mean attribute_value across the selected hero attribute records."
      - id: min_attribute_value
        expr: "MIN(attribute_value)"
        synonyms: [lowest attribute score, minimum attribute rating, floor attribute value]
        desc: "Lowest attribute_value recorded across the selected hero attribute records."
      - id: max_attribute_value
        expr: "MAX(attribute_value)"
        synonyms: [peak attribute score, maximum attribute rating, top attribute value]
        desc: "Highest attribute_value recorded across the selected hero attribute records."
      - id: attribute_value_stddev
        expr: "STDDEV_SAMP(attribute_value)"
        synonyms: [attribute score spread, attribute variability, score standard deviation]
        desc: "Sample standard deviation of attribute_value, indicating how widely attribute scores vary across records."
      - id: attribute_record_count
        expr: "COUNT(*)"
        synonyms: [number of attribute records, attribute row count, total attribute entries]
        desc: "Number of hero attribute records (hero-attribute-value rows) in the selection."
      - id: distinct_hero_count
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [unique heroes, number of characters, hero count]
        desc: "Number of unique heroes that have at least one attribute record in the selection."
      - id: distinct_attribute_type_count
        expr: "COUNT(DISTINCT attribute_id)"
        synonyms: [number of attribute types, unique attributes, attribute type count]
        desc: "Number of unique attribute types (attribute_id values) present in the selection."
    dimensions:
      - id: attribute_id
        type: physical
        column: "attribute_id"
        column_in_sql: "attribute_id"
        synonyms: [attribute type id, attribute key, attribute code]
        role: MeasureCandidate
      - id: hero_id
        type: physical
        column: "hero_id"
        column_in_sql: "hero_id"
        synonyms: [character id, superhero id, hero key]
        role: MeasureCandidate
      - id: attribute_value_tier
        type: derived
        logic: "CASE WHEN attribute_value < 25 THEN 'Low' WHEN attribute_value < 50 THEN 'Medium' WHEN attribute_value < 75 THEN 'High' ELSE 'Elite' END"
        synonyms: [performance tier, score band, attribute rating tier, score tier]
        role: SliceKey
      - id: attribute_value_is_zero
        type: derived
        logic: "CASE WHEN attribute_value = 0 THEN 'Zero' ELSE 'Non-Zero' END"
        synonyms: [zero score flag, null-like attribute flag, absent trait flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - attribute_id (bigint): The unique identifier for a hero attribute type, such as strength, agility, or intelligence.
      - attribute_value (bigint): The numeric value assigned to a specific attribute for a given hero.
        values: '35' (406) = Numeric attribute score of 35 for a hero; '25' (400) = Numeric attribute score of 25 for a hero; '85' (280) = Numeric attribute score of 85 for a hero; '100' (279) = Numeric attribute score of 100 for a hero; '50' (243) = Numeric attribute score of 50 for a hero; '15' (222) = Numeric attribute score of 15 for a hero; '10' (222) = Numeric attribute score of 10 for a hero; '80' (216) = Numeric attribute score of 80 for a hero; '30' (172) = Numeric attribute score of 30 for a hero; '45' (160) = Numeric attribute score of 45 for a hero; '75' (150) = Numeric attribute score of 75 for a hero; '95' (141) = Numeric attribute score of 95 for a hero; '60' (140) = Numeric attribute score of 60 for a hero; '90' (135) = Numeric attribute score of 90 for a hero; '20' (135) = Numeric attribute score of 20 for a hero; '55' (125) = Numeric attribute score of 55 for a hero; '70' (109) = Numeric attribute score of 70 for a hero; '65' (102) = Numeric attribute score of 65 for a hero; '40' (91) = Numeric attribute score of 40 for a hero; '5' (10) = Numeric attribute score of 5 for a hero
      - hero_id (bigint): The unique identifier for a hero character in the game.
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
        synonyms: [total powers assigned, power assignments, hero power count, ability links]
        desc: "Count of all hero-power assignment records, representing the total number of power links across the roster."
      - id: distinct_heroes
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [unique heroes, heroes with powers, hero count]
        desc: "Count of unique heroes that have at least one power assigned."
      - id: distinct_powers
        expr: "COUNT(DISTINCT power_id)"
        synonyms: [unique powers, ability count, distinct abilities, power types in use]
        desc: "Count of unique powers or abilities assigned to at least one hero."
      - id: avg_powers_per_hero
        expr: "CAST(COUNT(*) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT hero_id), 0)"
        synonyms: [avg powers per hero, mean power count, powers per character, power density per hero]
        desc: "Average number of powers assigned per hero that has at least one power."
      - id: avg_heroes_per_power
        expr: "CAST(COUNT(*) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT power_id), 0)"
        synonyms: [avg heroes per ability, power popularity, average power frequency, power coverage]
        desc: "Average number of heroes sharing each power, indicating how common powers are across the roster."
    dimensions:
      - id: hero_id
        type: physical
        column: "hero_id"
        column_in_sql: "hero_id"
        synonyms: [character ID, hero key, superhero ID]
        role: MeasureCandidate
      - id: power_id
        type: physical
        column: "power_id"
        column_in_sql: "power_id"
        synonyms: [ability ID, power key, superpower ID]
        role: MeasureCandidate
      - id: power_id_band
        type: derived
        logic: "CASE WHEN power_id <= 25 THEN 'Power 1-25' WHEN power_id <= 50 THEN 'Power 26-50' WHEN power_id <= 100 THEN 'Power 51-100' ELSE 'Power 101+' END"
        synonyms: [power range, power group, ability band]
        role: SliceKey
      - id: hero_id_band
        type: derived
        logic: "CASE WHEN hero_id <= 100 THEN 'Hero 1-100' WHEN hero_id <= 300 THEN 'Hero 101-300' WHEN hero_id <= 600 THEN 'Hero 301-600' ELSE 'Hero 601+' END"
        synonyms: [hero range, roster segment, character ID band]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - hero_id (bigint): The unique identifier for a hero record in the system.
      - power_id (bigint): The unique identifier for a power or ability in the system.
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
      - id: power_count
        expr: "COUNT(id)"
        synonyms: [number of powers, total powers, power records]
        desc: "Total number of superpower records in the catalog."
      - id: distinct_power_count
        expr: "COUNT(DISTINCT power_name)"
        synonyms: [unique powers, distinct abilities, unique power names]
        desc: "Number of unique superpower names in the catalog."
      - id: avg_power_name_length
        expr: "AVG(LENGTH(power_name))"
        synonyms: [mean power name length, average name length]
        desc: "Average number of characters in superpower names."
      - id: max_power_name_length
        expr: "MAX(LENGTH(power_name))"
        synonyms: [longest power name, max name length]
        desc: "Longest superpower name measured in characters."
    dimensions:
      - id: power_name
        type: physical
        column: "power_name"
        column_in_sql: "power_name"
        synonyms: [ability name, power label, superpower]
        role: SliceKey
      - id: power_id
        type: derived
        logic: "id"
        synonyms: [power key, power identifier, surrogate key]
        role: MeasureCandidate
      - id: power_name_initial
        type: derived
        logic: "UPPER(LEFT(power_name, 1))"
        synonyms: [first letter, alphabet group, name initial]
        role: SliceKey
      - id: power_name_length_group
        type: derived
        logic: "CASE WHEN LENGTH(power_name) <= 8 THEN 'Short' WHEN LENGTH(power_name) <= 15 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length band, power name size]
        role: SliceKey
      - id: power_theme
        type: derived
        logic: "CASE WHEN power_name LIKE '%fly%' OR power_name LIKE '%flight%' OR power_name LIKE '%speed%' OR power_name LIKE '%teleport%' THEN 'Flight and Movement' WHEN power_name LIKE '%strength%' OR power_name LIKE '%durab%' OR power_name LIKE '%invulnerab%' THEN 'Physical Strength' WHEN power_name LIKE '%mind%' OR power_name LIKE '%telepath%' OR power_name LIKE '%psychic%' OR power_name LIKE '%mental%' THEN 'Mental and Psychic' WHEN power_name LIKE '%energy%' OR power_name LIKE '%fire%' OR power_name LIKE '%ice%' OR power_name LIKE '%electric%' OR power_name LIKE '%water%' THEN 'Energy and Elemental' WHEN power_name LIKE '%vision%' OR power_name LIKE '%sense%' OR power_name LIKE '%hearing%' THEN 'Sensory' ELSE 'Other' END"
        synonyms: [power category, ability type, power group, power family]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - id (bigint): The unique system-generated identifier for each power record.
      - power_name (longtext): The name of a superpower or ability associated with a record.
    joins:
      - target_table: hero_power
        condition: "LEFT JOIN superhero.hero_power ON superhero.superpower.id = superhero.hero_power.power_id"
        cardinality: many_to_one
