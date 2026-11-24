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
      - id (bigint): The unique system-generated identifier for each record.
        observed: 61 rows, 0% empty, 61 distinct, range 1 .. 61
      - race (longtext): The self-reported racial or ethnic background of the individual.
        observed: 61 rows, 0% empty, 61 distinct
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
      - alignment_id (bigint): Foreign key referencing the moral alignment (e.g., good, bad, neutral) assigned to the superhero.
        observed: 750 rows, 0.8% empty, 3 distinct, range 1 .. 3
      - eye_colour_id (bigint): Foreign key referencing the eye colour attribute of the superhero.
        observed: 750 rows, 0% empty, 21 distinct, range 1 .. 35
      - full_name (longtext): The civilian or legal full name of the superhero's secret identity.
        observed: 750 rows, 16.3% empty, 483 distinct
      - gender_id (bigint): Foreign key referencing the gender classification of the superhero.
        observed: 750 rows, 0% empty, 3 distinct
        values: '1' (519); '2' (203); '3' (28)
      - hair_colour_id (bigint): Foreign key referencing the hair colour attribute of the superhero.
        observed: 750 rows, 0% empty, 26 distinct, range 1 .. 33
      - height_cm (bigint) [unit: cm]: The height of the superhero in centimeters.
        observed: 750 rows, 7.7% empty, 55 distinct, range 0 .. 30480, unit cm
      - id (bigint): The unique system identifier for each superhero record.
        observed: 750 rows, 0% empty, 750 distinct, range 1 .. 756
      - publisher_id (bigint): Foreign key referencing the comic book publisher that created the superhero.
        observed: 750 rows, 0.4% empty, 25 distinct, range 1 .. 25
      - race_id (bigint): Foreign key referencing the racial or species classification of the superhero.
        observed: 750 rows, 0.5% empty, 61 distinct, range 1 .. 61
      - skin_colour_id (bigint): Foreign key referencing the skin colour attribute of the superhero.
        observed: 750 rows, 0% empty, 16 distinct, range 1 .. 33
      - superhero_name (longtext): The public-facing alias or codename used by the superhero.
        observed: 750 rows, 0% empty, 743 distinct, range 3-D Man .. Zoom
      - weight_kg (bigint) [unit: kg]: The weight of the superhero in kilograms.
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
      - alignment (longtext): A longform text value describing the alignment or positioning attribute associated with the record.
        observed: 4 rows, 0% empty, 4 distinct, range Bad .. Neutral
        values: 'Good' (1) = Character with heroic, morally benevolent disposition; 'Bad' (1) = Character with villainous, morally harmful disposition; 'Neutral' (1) = Character with neither clearly good nor bad disposition; 'N/A' (1) = Alignment not applicable or not recorded
      - id (bigint): The unique system-generated numeric identifier for the record.
        observed: 4 rows, 0% empty, 4 distinct, range 1 .. 4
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
      - attribute_name (longtext): The descriptive name or label that identifies a specific attribute or property within the dataset.
        observed: 6 rows, 0% empty, 6 distinct, range Combat .. Strength
        values: 'Intelligence' (1) = Hero's mental capability or reasoning ability rating; 'Strength' (1) = Hero's physical force or lifting capacity rating; 'Speed' (1) = Hero's movement velocity or reaction speed rating; 'Durability' (1) = Hero's ability to withstand damage and injury; 'Power' (1) = Hero's innate energy or superpower output rating; 'Combat' (1) = Hero's fighting skill or hand-to-hand proficiency rating
      - id (bigint): The unique system-generated numeric identifier for each record.
        observed: 6 rows, 0% empty, 6 distinct, range 1 .. 6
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
      - colour (longtext): The colour associated with the record, stored as free-form text.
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
      - gender (longtext): The self-reported gender identity or sex category associated with the record.
        observed: 3 rows, 0% empty, 3 distinct
        values: 'Male' (1) = Individual recorded as male gender identity.; 'Female' (1) = Individual recorded as female gender identity.; 'N/A' (1) = Gender not applicable or not recorded.
      - id (bigint): The unique system-generated numeric identifier for the record.
        observed: 3 rows, 0% empty, 3 distinct, range 1 .. 3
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
      - attribute_id (bigint): The unique identifier for a specific attribute type, such as strength or agility.
        observed: 3,738 rows, 0% empty, 6 distinct, range 1 .. 6
      - attribute_value (bigint): The numeric value assigned to a specific attribute for a hero.
        observed: 3,738 rows, 0% empty, 20 distinct, range 5 .. 100
      - hero_id (bigint): The unique identifier for a hero to which the attribute values belong.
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
      - id (bigint): The unique system-generated numeric identifier for each power record.
        observed: 167 rows, 0% empty, 167 distinct, range 1 .. 167
      - power_name (longtext): The name of a special ability or power associated with a record.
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
