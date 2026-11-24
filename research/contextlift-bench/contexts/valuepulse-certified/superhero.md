semantic_models:
  - table_name: publisher
    name: "Comic Publisher Reference List"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint): the unique identifier of the publisher (confirmed by a person)
        observed: 25 rows, 0% empty, 25 distinct, range 1 .. 25
      - publisher_name (longtext): the name of the publisher (confirmed by a person)
        observed: 25 rows, 0% empty, 25 distinct, range  .. Wildstorm
    dimensions:
      - id: publisher_name
        type: physical
        column: "publisher_name"
        column_in_sql: "publisher_name"
        synonyms: [publisher, publishing house, imprint]
        role: SliceKey
      - id: publisher_id
        type: derived
        logic: "id"
        synonyms: [publisher key, publisher identifier, surrogate key]
        role: MeasureCandidate
    measures:
      - id: publisher_count
        expr: "COUNT(id)"
        synonyms: [number of publishers, publisher total, count of publishers]
        desc: "Total number of publisher records in the table."
      - id: distinct_publisher_name_count
        expr: "COUNT(DISTINCT publisher_name)"
        synonyms: [unique publishers, distinct publishers, publisher name count]
        desc: "Number of unique publisher names across the table."
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.publisher.id = publisher_id"
        cardinality: many_to_one
  - table_name: race
    name: "Superhero Race Reference Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint): the unique identifier of the race (confirmed by a person)
        observed: 61 rows, 0% empty, 61 distinct, range 1 .. 61
      - race (longtext): the race of the superhero. Values: commonsense evidence: In the context of superheroes, a superhero's race would refer to the particular group of people that the superhero belongs to base on these physical characteristics (confirmed by a person)
        observed: 61 rows, 0% empty, 61 distinct
    dimensions:
      - id: race
        type: physical
        column: "race"
        column_in_sql: "race"
        synonyms: [ethnicity, racial group, race category]
        role: SliceKey
      - id: race_id
        type: derived
        logic: "id"
        synonyms: [race key, race identifier, race number]
        role: MeasureCandidate
      - id: race_id_band
        type: derived
        logic: "CASE WHEN id BETWEEN 1 AND 20 THEN '1-20' WHEN id BETWEEN 21 AND 40 THEN '21-40' ELSE '41-61' END"
        synonyms: [race ID range, race ID group, id band]
        role: SliceKey
      - id: race_initial
        type: derived
        logic: "LEFT(race, 1)"
        synonyms: [race first letter, race alphabetical group, race starting letter]
        role: SliceKey
    measures:
      - id: race_record_count
        expr: "COUNT(id)"
        synonyms: [number of races, race count, total race records]
        desc: "Counts the number of race classification records in the table."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT race)"
        synonyms: [unique races, race categories count, distinct race categories]
        desc: "Counts the number of unique race labels in the table."
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.race.id = race_id"
        cardinality: many_to_one
  - table_name: superhero
    name: "Superhero Profile Reference Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alignment_id (bigint): alignment id; the id of the superhero's alignment (confirmed by a person)
        observed: 750 rows, 0.8% empty, 3 distinct, range 1 .. 3
      - eye_colour_id (bigint): eye colour id; the id of the superhero's eye color (confirmed by a person)
        observed: 750 rows, 0% empty, 21 distinct, range 1 .. 35
      - full_name (longtext): full name; the full name of the superhero. Values: commonsense evidence: The full name of a person typically consists of their given name, also known as their first name or personal name, and their surname, also known as their last name or family name. For example, if someone's given name is "John" and their surname is "Smith," their full name would be "John Smith." (confirmed by a person)
        observed: 750 rows, 16.3% empty, 483 distinct
      - gender_id (bigint): gender id; the id of the superhero's gender (confirmed by a person)
        observed: 750 rows, 0% empty, 3 distinct
        values: '1' (519); '2' (203); '3' (28)
      - hair_colour_id (bigint): hair colour id; the id of the superhero's hair color (confirmed by a person)
        observed: 750 rows, 0% empty, 26 distinct, range 1 .. 33
      - height_cm (bigint) [unit: cm]: height cm; the height of the superhero. Values: commonsense evidence: The unit of height is centimeter. If the height_cm is NULL or 0, it means the height of the superhero is missing. (confirmed by a person)
        observed: 750 rows, 7.7% empty, 55 distinct, range 0 .. 30480, unit cm
      - id (bigint): the unique identifier of the superhero (confirmed by a person)
        observed: 750 rows, 0% empty, 750 distinct, range 1 .. 756
      - publisher_id (bigint): publisher id; the id of the publisher (confirmed by a person)
        observed: 750 rows, 0.4% empty, 25 distinct, range 1 .. 25
      - race_id (bigint): race id; the id of the superhero's race (confirmed by a person)
        observed: 750 rows, 0.5% empty, 61 distinct, range 1 .. 61
      - skin_colour_id (bigint): skin colour id; the id of the superhero's skin color (confirmed by a person)
        observed: 750 rows, 0% empty, 16 distinct, range 1 .. 33
      - superhero_name (longtext): superhero name; the name of the superhero (confirmed by a person)
        observed: 750 rows, 0% empty, 743 distinct, range 3-D Man .. Zoom
      - weight_kg (bigint) [unit: kg]: weight kg; the weight of the superhero. Values: commonsense evidence: The unit of weight is kilogram. If the weight_kg is NULL or 0, it means the weight of the superhero is missing. (confirmed by a person)
        observed: 750 rows, 8.5% empty, 140 distinct, range 0 .. 90000000, unit kg
    dimensions:
      - id: alignment_id
        type: physical
        column: "alignment_id"
        column_in_sql: "alignment_id"
        synonyms: [moral alignment, alignment code, character alignment]
        role: MeasureCandidate
      - id: publisher_id
        type: physical
        column: "publisher_id"
        column_in_sql: "publisher_id"
        synonyms: [publisher, comic publisher, studio id]
        role: MeasureCandidate
      - id: race_id
        type: physical
        column: "race_id"
        column_in_sql: "race_id"
        synonyms: [race, species, species id]
        role: MeasureCandidate
      - id: skin_colour_id
        type: physical
        column: "skin_colour_id"
        column_in_sql: "skin_colour_id"
        synonyms: [skin color, skin tone id]
        role: MeasureCandidate
      - id: hair_colour_id
        type: physical
        column: "hair_colour_id"
        column_in_sql: "hair_colour_id"
        synonyms: [hair color, hair colour code]
        role: MeasureCandidate
      - id: eye_colour_id
        type: physical
        column: "eye_colour_id"
        column_in_sql: "eye_colour_id"
        synonyms: [eye color, eye colour code]
        role: MeasureCandidate
      - id: gender_id
        type: physical
        column: "gender_id"
        column_in_sql: "gender_id"
        synonyms: [gender, gender code, gender category]
        role: MeasureCandidate
      - id: superhero_name_initial
        type: derived
        logic: "LEFT(superhero_name, 1)"
        synonyms: [alias initial, name first letter, alphabet group]
        role: SliceKey
      - id: has_full_name
        type: derived
        logic: "CASE WHEN full_name IS NULL OR TRIM(full_name) = '' THEN 'Missing' ELSE 'Provided' END"
        synonyms: [full name status, alter ego recorded, identity disclosed]
        role: SliceKey
      - id: weight_band_kg
        type: derived
        logic: "CASE WHEN weight_kg IS NULL THEN 'Not Recorded' WHEN weight_kg < 50 THEN 'Under 50 kg' WHEN weight_kg < 100 THEN '50 to 99 kg' WHEN weight_kg < 200 THEN '100 to 199 kg' ELSE '200 kg or more' END"
        synonyms: [weight group, weight category, body weight band]
        role: SliceKey
      - id: height_band_cm
        type: derived
        logic: "CASE WHEN height_cm IS NULL THEN 'Not Recorded' WHEN height_cm < 150 THEN 'Under 150 cm' WHEN height_cm < 200 THEN '150 to 199 cm' WHEN height_cm < 250 THEN '200 to 249 cm' ELSE '250 cm or more' END"
        synonyms: [height group, height category, stature band]
        role: SliceKey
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alignment (longtext): the alignment of the superhero. Values: commonsense evidence: Alignment refers to a character's moral and ethical stance and can be used to describe the overall attitude or behavior of a superhero. Some common alignments for superheroes include: Good: These superheroes are typically kind, selfless, and dedicated to protecting others and upholding justice. Examples of good alignments include Superman, Wonder Woman, and Spider-Man. Neutral: These superheroes may not always prioritize the greater g... (confirmed by a person)
        observed: 4 rows, 0% empty, 4 distinct, range Bad .. Neutral
        values: 'Good' (1) = Character with heroic, morally benevolent disposition; 'Bad' (1) = Character with villainous, morally harmful disposition; 'Neutral' (1) = Character with neither clearly good nor bad disposition; 'N/A' (1) = Alignment not applicable or not recorded
      - id (bigint): the unique identifier of the alignment (confirmed by a person)
        observed: 4 rows, 0% empty, 4 distinct, range 1 .. 4
    dimensions:
      - id: alignment
        type: physical
        column: "alignment"
        column_in_sql: "alignment"
        synonyms: [alignment category, character alignment, morality, alignment type]
        role: SliceKey
      - id: alignment_disposition_group
        type: derived
        logic: "CASE WHEN alignment = 'Good' THEN 'Heroic' WHEN alignment = 'Bad' THEN 'Villainous' WHEN alignment = 'Neutral' THEN 'Neutral' WHEN alignment = 'N/A' THEN 'Not Recorded' ELSE 'Unknown' END"
        synonyms: [moral disposition, hero villain group, character disposition]
        role: SliceKey
      - id: alignment_assignment_status
        type: derived
        logic: "CASE WHEN alignment IN ('Good', 'Bad', 'Neutral') THEN 'Assigned' WHEN alignment = 'N/A' THEN 'Not Assigned' ELSE 'Unknown' END"
        synonyms: [alignment status, recorded status, alignment coverage]
        role: SliceKey
    measures:
      - id: alignment_record_count
        expr: "COUNT(id)"
        synonyms: [record count, number of alignment records, total alignments]
        desc: "Counts all alignment records by their unique system-generated id."
      - id: distinct_alignment_count
        expr: "COUNT(DISTINCT alignment)"
        synonyms: [alignment categories, unique alignments, number of alignment types]
        desc: "Counts the number of distinct alignment values present in the table."
      - id: assigned_alignment_count
        expr: "COUNT(CASE WHEN alignment IN ('Good', 'Bad', 'Neutral') THEN id END)"
        synonyms: [recorded alignments, alignments with a disposition, valid alignment count]
        desc: "Counts records whose alignment is Good, Bad, or Neutral. Excludes records marked N/A (not applicable or not recorded)."
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.alignment.id = alignment_id"
        cardinality: many_to_one
  - table_name: attribute
    name: "Character Attribute Reference List"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - attribute_name (longtext): attribute name; the attribute. Values: commonsense evidence: A superhero's attribute is a characteristic or quality that defines who they are and what they are capable of. This could be a physical trait, such as superhuman strength or the ability to fly, or a personal trait, such as extraordinary intelligence or exceptional bravery. (confirmed by a person)
        observed: 6 rows, 0% empty, 6 distinct, range Combat .. Strength
        values: 'Intelligence' (1) = Hero's mental capability or reasoning ability rating; 'Strength' (1) = Hero's physical force or lifting capacity rating; 'Speed' (1) = Hero's movement velocity or reaction speed rating; 'Durability' (1) = Hero's ability to withstand damage and injury; 'Power' (1) = Hero's innate energy or superpower output rating; 'Combat' (1) = Hero's fighting skill or hand-to-hand proficiency rating
      - id (bigint): the unique identifier of the attribute (confirmed by a person)
        observed: 6 rows, 0% empty, 6 distinct, range 1 .. 6
    dimensions:
      - id: attribute_name
        type: physical
        column: "attribute_name"
        column_in_sql: "attribute_name"
        synonyms: [attribute, attribute category, capability, trait]
        role: SliceKey
      - id: attribute_id
        type: derived
        logic: "id"
        synonyms: [attribute key, attribute identifier]
        role: MeasureCandidate
      - id: attribute_group
        type: derived
        logic: "CASE WHEN attribute_name = 'Intelligence' THEN 'Mental' WHEN attribute_name IN ('Strength', 'Speed', 'Durability', 'Combat') THEN 'Physical' WHEN attribute_name = 'Power' THEN 'Power' END"
        synonyms: [capability group, strength area, attribute type]
        role: SliceKey
    measures:
      - id: attribute_count
        expr: "COUNT(id)"
        synonyms: [number of attributes, total attributes, attribute total]
        desc: "Number of attribute records in the attribute reference table."
      - id: distinct_attribute_name_count
        expr: "COUNT(DISTINCT attribute_name)"
        synonyms: [unique attribute names, distinct attributes, attribute name count]
        desc: "Number of distinct attribute names defined in the attribute reference table."
    joins:
      - target_table: hero_attribute
        condition: "LEFT JOIN superhero.hero_attribute ON superhero.attribute.id = superhero.hero_attribute.attribute_id"
        cardinality: many_to_one
  - table_name: colour
    name: "Superhero Colour Reference List"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - colour (longtext): the color of the superhero's skin/eye/hair/etc (confirmed by a person)
        observed: 35 rows, 0% empty, 35 distinct, range Amber .. Yellow/Red
      - id (bigint): the unique identifier of the color (confirmed by a person)
        observed: 35 rows, 0% empty, 35 distinct, range 1 .. 35
    dimensions:
      - id: colour
        type: physical
        column: "colour"
        column_in_sql: "colour"
        synonyms: [colour name, colour label, colour value, approved colour]
        role: SliceKey
      - id: colour_first_letter
        type: derived
        logic: "UPPER(LEFT(colour, 1))"
        synonyms: [colour initial, alphabetical group, colour letter]
        role: SliceKey
      - id: is_multi_colour
        type: derived
        logic: "CASE WHEN colour LIKE '%/%' THEN 'Multi-Colour' ELSE 'Single Colour' END"
        synonyms: [multi colour flag, combined colour, colour type]
        role: SliceKey
      - id: colour_id
        type: derived
        logic: "id"
        synonyms: [colour key, colour record id]
        role: MeasureCandidate
    measures:
      - id: colour_count
        expr: "COUNT(*)"
        synonyms: [number of colours, colour total, row count]
        desc: "Total number of colour records in the reference list."
      - id: distinct_colour_count
        expr: "COUNT(DISTINCT colour)"
        synonyms: [unique colours, distinct colour labels, approved colour count]
        desc: "Number of unique colour labels in the reference list."
      - id: max_colour_id
        expr: "MAX(id)"
        synonyms: [maximum colour id, latest colour id]
        desc: "Largest system-generated identifier assigned to a colour record."
      - id: min_colour_id
        expr: "MIN(id)"
        synonyms: [minimum colour id, first colour id]
        desc: "Smallest system-generated identifier assigned to a colour record."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - gender (longtext): the gender of the superhero (confirmed by a person)
        observed: 3 rows, 0% empty, 3 distinct
        values: 'Male' (1) = Individual recorded as male gender identity.; 'Female' (1) = Individual recorded as female gender identity.; 'N/A' (1) = Gender not applicable or not recorded.
      - id (bigint): the unique identifier of the gender (confirmed by a person)
        observed: 3 rows, 0% empty, 3 distinct, range 1 .. 3
    dimensions:
      - id: gender
        type: physical
        column: "gender"
        column_in_sql: "gender"
        synonyms: [sex, gender identity, gender category]
        role: SliceKey
      - id: gender_specification_status
        type: derived
        logic: "CASE WHEN gender IN ('Male', 'Female') THEN 'Specified' WHEN gender = 'N/A' THEN 'Not Applicable or Not Recorded' ELSE 'Unknown' END"
        synonyms: [gender recorded status, gender completeness, gender specification group]
        role: SliceKey
    measures:
      - id: gender_record_count
        expr: "COUNT(id)"
        synonyms: [gender count, number of gender records, gender lookup count]
        desc: "Count of gender lookup records by primary key."
      - id: distinct_gender_count
        expr: "COUNT(DISTINCT gender)"
        synonyms: [unique gender values, distinct gender labels]
        desc: "Number of distinct gender label values in the lookup table."
      - id: specified_gender_count
        expr: "COUNT(CASE WHEN gender IN ('Male', 'Female') THEN id END)"
        synonyms: [male or female count, specified gender records]
        desc: "Count of gender records labeled Male or Female."
      - id: not_applicable_gender_count
        expr: "COUNT(CASE WHEN gender = 'N/A' THEN id END)"
        synonyms: [N/A gender count, unrecorded gender count, not recorded count]
        desc: "Count of gender records labeled N/A, meaning gender not applicable or not recorded."
    joins:
      - target_table: superhero
        condition: "LEFT JOIN superhero.superhero ON superhero.gender.id = gender_id"
        cardinality: many_to_one
  - table_name: hero_attribute
    name: "Superhero Attribute Ratings"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - attribute_id (bigint): attribute id; the id of the attribute Maps to attribute(id) (confirmed by a person)
        observed: 3,738 rows, 0% empty, 6 distinct, range 1 .. 6
      - attribute_value (bigint): attribute value; the attribute value. Values: commonsense evidence: If a superhero has a higher attribute value on a particular attribute, it means that they are more skilled or powerful in that area compared to other superheroes. For example, if a superhero has a higher attribute value for strength, they may be able to lift heavier objects or deliver more powerful punches than other superheroes. (confirmed by a person)
        observed: 3,738 rows, 0% empty, 20 distinct, range 5 .. 100
        values: '35' (406) = Numeric attribute score of 35 for a hero; '25' (400) = Numeric attribute score of 25 for a hero; '85' (280) = Numeric attribute score of 85 for a hero; '100' (279) = Numeric attribute score of 100 for a hero; '50' (243) = Numeric attribute score of 50 for a hero; '15' (222) = Numeric attribute score of 15 for a hero; '10' (222) = Numeric attribute score of 10 for a hero; '80' (216) = Numeric attribute score of 80 for a hero; '30' (172) = Numeric attribute score of 30 for a hero; '45' (160) = Numeric attribute score of 45 for a hero; '75' (150) = Numeric attribute score of 75 for a hero; '95' (141) = Numeric attribute score of 95 for a hero; '60' (140) = Numeric attribute score of 60 for a hero; '90' (135) = Numeric attribute score of 90 for a hero; '20' (135) = Numeric attribute score of 20 for a hero; '55' (125) = Numeric attribute score of 55 for a hero; '70' (109) = Numeric attribute score of 70 for a hero; '65' (102) = Numeric attribute score of 65 for a hero; '40' (91) = Numeric attribute score of 40 for a hero; '5' (10) = Numeric attribute score of 5 for a hero
      - hero_id (bigint): hero id; the id of the hero Maps to superhero(id) (confirmed by a person)
        observed: 3,738 rows, 0% empty, 623 distinct, range 1 .. 756
    dimensions:
      - id: attribute_type_id
        type: derived
        logic: "attribute_id"
        synonyms: [attribute ID, attribute type, attribute category ID]
        role: MeasureCandidate
      - id: hero_id
        type: physical
        column: "hero_id"
        column_in_sql: "hero_id"
        synonyms: [character ID, superhero ID, hero key]
        role: MeasureCandidate
      - id: attribute_score_band
        type: derived
        logic: "CASE WHEN attribute_value <= 30 THEN 'Low' WHEN attribute_value <= 60 THEN 'Moderate' WHEN attribute_value <= 85 THEN 'High' ELSE 'Elite' END"
        synonyms: [score tier, rating band, attribute level group, performance tier]
        role: SliceKey
      - id: is_max_rating
        type: derived
        logic: "CASE WHEN attribute_value = 100 THEN 'Max Rating' ELSE 'Below Max' END"
        synonyms: [perfect score flag, max score indicator, 100 rating flag]
        role: SliceKey
    measures:
      - id: attribute_value
        expr: "AVG(attribute_value)"
        synonyms: [attribute score, stat value, trait level]
        desc: "The numeric value assigned to a specific attribute for a given hero."
      - id: total_attribute_points
        expr: "SUM(attribute_value)"
        synonyms: [total attribute score, sum of attribute ratings, total rating points]
        desc: "Sum of all attribute_value scores across hero attribute records."
      - id: average_attribute_value
        expr: "AVG(attribute_value)"
        synonyms: [average attribute score, mean attribute rating, avg attribute rating]
        desc: "Mean attribute score across all hero attribute records."
      - id: attribute_record_count
        expr: "COUNT(*)"
        synonyms: [number of attribute ratings, attribute count, rating count]
        desc: "Number of hero attribute records (each hero-attribute score pairing)."
      - id: distinct_hero_count
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [number of heroes, unique heroes, hero count]
        desc: "Number of unique heroes that have at least one attribute rating."
      - id: distinct_attribute_type_count
        expr: "COUNT(DISTINCT attribute_id)"
        synonyms: [number of attribute types, unique attribute types, attribute type count]
        desc: "Number of unique attribute types that are assigned to heroes."
      - id: max_attribute_value
        expr: "MAX(attribute_value)"
        synonyms: [peak attribute score, highest rating, maximum attribute score]
        desc: "Highest attribute score recorded in the dataset."
      - id: min_attribute_value
        expr: "MIN(attribute_value)"
        synonyms: [lowest attribute score, minimum rating, floor attribute score]
        desc: "Lowest attribute score recorded in the dataset."
      - id: high_rating_count
        expr: "SUM(CASE WHEN attribute_value >= 80 THEN 1 ELSE 0 END)"
        synonyms: [high score count, strong attribute count, elite rating count]
        desc: "Number of attribute records with a score of 80 or higher."
      - id: avg_attribute_points_per_hero
        expr: "CAST(SUM(attribute_value) AS REAL) / COUNT(DISTINCT hero_id)"
        synonyms: [average profile score per hero, points per hero, hero profile strength]
        desc: "Total attribute points divided by the number of distinct heroes, representing overall profile strength per hero."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - hero_id (bigint): hero id; the id of the hero Maps to superhero(id) (confirmed by a person)
        observed: 5,825 rows, 0% empty, 652 distinct, range 1 .. 756
      - power_id (bigint): power id; the id of the power Maps to superpower(id). Values: commonsense evidence: In general, a superhero's attributes provide the foundation for their abilities and help to define who they are, while their powers are the specific abilities that they use to fight crime and protect others. (confirmed by a person)
        observed: 5,825 rows, 0% empty, 167 distinct, range 1 .. 167
    dimensions:
      - id: power_id
        type: physical
        column: "power_id"
        column_in_sql: "power_id"
        synonyms: [ability ID, superpower ID, power key]
        role: MeasureCandidate
      - id: hero_id
        type: physical
        column: "hero_id"
        column_in_sql: "hero_id"
        synonyms: [character ID, superhero ID, hero key]
        role: MeasureCandidate
    measures:
      - id: power_assignment_count
        expr: "COUNT(*)"
        synonyms: [total powers assigned, hero power links, power assignments]
        desc: "Number of hero-to-power assignment rows in the table."
      - id: distinct_heroes
        expr: "COUNT(DISTINCT hero_id)"
        synonyms: [heroes with powers, unique heroes, hero count]
        desc: "Number of unique heroes that have at least one associated power."
      - id: distinct_powers
        expr: "COUNT(DISTINCT power_id)"
        synonyms: [unique powers, power count, distinct abilities]
        desc: "Number of unique powers that are assigned to at least one hero."
      - id: avg_powers_per_hero
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT hero_id), 0)"
        synonyms: [average powers per hero, mean power count per hero, powers per character]
        desc: "Average number of powers assigned per hero that has at least one power."
      - id: avg_heroes_per_power
        expr: "CAST(COUNT(DISTINCT hero_id) AS REAL) / NULLIF(COUNT(DISTINCT power_id), 0)"
        synonyms: [power popularity, heroes per ability, average power reach]
        desc: "Average number of heroes sharing each power, computed across powers that are assigned to at least one hero."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint): the unique identifier of the superpower (confirmed by a person)
        observed: 167 rows, 0% empty, 167 distinct, range 1 .. 167
      - power_name (longtext): power name; the superpower name (confirmed by a person)
        observed: 167 rows, 0% empty, 167 distinct, range Accelerated Healing .. Wind Control
    dimensions:
      - id: power_name
        type: physical
        column: "power_name"
        column_in_sql: "power_name"
        synonyms: [power, ability, superpower name]
        role: SliceKey
      - id: power_initial
        type: derived
        logic: "UPPER(SUBSTRING(power_name, 1, 1))"
        synonyms: [first letter, alphabetical group, name initial]
        role: SliceKey
      - id: power_word_count
        type: derived
        logic: "LENGTH(TRIM(power_name)) - LENGTH(REPLACE(TRIM(power_name), ' ', '')) + 1"
        synonyms: [name word count, number of words, multi-word indicator]
        role: MeasureCandidate
      - id: power_control_flag
        type: derived
        logic: "CASE WHEN power_name LIKE '%Control%' THEN 'Control Power' ELSE 'Other Power' END"
        synonyms: [control category, control vs other, power family]
        role: SliceKey
      - id: id_band
        type: derived
        logic: "CASE WHEN id BETWEEN 1 AND 50 THEN '001-050' WHEN id BETWEEN 51 AND 100 THEN '051-100' ELSE '101-167' END"
        synonyms: [id range, record batch, id group]
        role: SliceKey
    measures:
      - id: power_count
        expr: "COUNT(id)"
        synonyms: [number of powers, total powers, power total]
        desc: "Number of superpower records in the table."
      - id: distinct_power_name_count
        expr: "COUNT(DISTINCT power_name)"
        synonyms: [unique powers, distinct powers, unique power names]
        desc: "Number of unique power names across the table."
      - id: avg_power_name_length
        expr: "AVG(LENGTH(power_name))"
        synonyms: [average name length, mean power name length, avg name characters]
        desc: "Average number of characters in a power name, including spaces."
    joins:
      - target_table: hero_power
        condition: "LEFT JOIN superhero.hero_power ON superhero.superpower.id = superhero.hero_power.power_id"
        cardinality: many_to_one
