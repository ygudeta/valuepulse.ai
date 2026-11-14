semantic_models:
  - table_name: constructorResults
    name: "Constructor Race Points Results"
    type: Physical Table
    measures:
      - id: points
        expr: "SUM(points)"
        synonyms: [score, points awarded, championship points]
        desc: "The number of points awarded to a participant for performance in a race or event."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [total constructor points, points scored, sum of points]
        desc: "Sum of all constructor points awarded across races."
      - id: average_points_per_result
        expr: "AVG(points)"
        synonyms: [mean points, avg points per entry, average constructor points]
        desc: "Average points awarded per constructor race result record."
      - id: max_points_single_result
        expr: "MAX(points)"
        synonyms: [peak points, highest single-race points, maximum race points]
        desc: "Highest number of points awarded to a constructor in one race result record."
      - id: constructor_result_count
        expr: "COUNT(constructorresultsid)"
        synonyms: [number of results, result record count, entries count]
        desc: "Number of constructor race result records."
      - id: scoring_result_count
        expr: "SUM(CASE WHEN points > 0 THEN 1 ELSE 0 END)"
        synonyms: [points-scoring results, scoring entries, results with points]
        desc: "Number of constructor race result records with more than zero points."
      - id: zero_point_result_count
        expr: "SUM(CASE WHEN points = 0 THEN 1 ELSE 0 END)"
        synonyms: [no-point results, zero-score entries, non-scoring results]
        desc: "Number of constructor race result records with zero points."
      - id: scoring_rate
        expr: "SUM(CASE WHEN points > 0 THEN 1 ELSE 0 END) * 1.0 / COUNT(constructorresultsid)"
        synonyms: [points scoring percentage, scoring percentage, share of scoring results]
        desc: "Share of constructor result records that earned at least one point."
      - id: distinct_constructors
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [number of teams, team count, unique constructors]
        desc: "Count of unique constructors (teams) with result records."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [number of races, race count, unique races]
        desc: "Count of unique races covered by the constructor results."
      - id: points_per_race
        expr: "SUM(points) * 1.0 / COUNT(DISTINCT raceid)"
        synonyms: [points per grand prix, average points per event, race points average]
        desc: "Total constructor points divided by the number of distinct races."
      - id: status_d_record_count
        expr: "SUM(CASE WHEN status = 'D' THEN 1 ELSE 0 END)"
        synonyms: [status D count, D status records]
        desc: "Number of records carrying the status code 'D'."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, condition, outcome]
        role: SliceKey
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team ID, constructor key, team identifier]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [grand prix ID, event ID, race key]
        role: MeasureCandidate
      - id: scoring_flag
        type: derived
        logic: "CASE WHEN points > 0 THEN 'Scored Points' ELSE 'No Points' END"
        synonyms: [points earned flag, scored or not, points indicator]
        role: SliceKey
      - id: points_band
        type: derived
        logic: "CASE WHEN points = 0 THEN '0' WHEN points < 10 THEN '1-9' WHEN points < 20 THEN '10-19' WHEN points < 40 THEN '20-39' ELSE '40-66' END"
        synonyms: [points range, points bucket, points tier]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): The unique identifier for the constructor (team) associated with the record.
        observed: 11,082 rows, 0% empty, 172 distinct, range 1 .. 210
      - constructorresultsid (bigint): The unique identifier for an individual constructor result record.
        observed: 11,082 rows, 0% empty, 11,082 distinct, range 1 .. 15579
      - points (double precision): The number of points awarded to a participant for performance in a race or event.
        observed: 11,082 rows, 0% empty, 45 distinct, range 0 .. 66
      - raceid (bigint): The unique identifier for the race event to which the record belongs.
        observed: 11,082 rows, 0% empty, 907 distinct, range 1 .. 982
      - status (text): The current state or outcome label of the record, such as an active, completed, or failed condition.
        observed: 11,082 rows, 99.8% empty, 1 distinct, range D .. D
        values: 'D' (17)
    joins:
      - target_table: constructors
        condition: "LEFT JOIN constructors ON constructorresults.constructorid = constructors.constructorid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON constructorresults.raceid = races.raceid"
        cardinality: many_to_one
  - table_name: constructors
    name: "Formula 1 Constructor Reference Directory"
    type: Physical Table
    measures:
      - id: total_constructors
        expr: "COUNT(constructorid)"
        synonyms: [constructor count, number of teams, team count, total teams]
        desc: "Count of constructor records in the directory."
      - id: distinct_nationalities
        expr: "COUNT(DISTINCT nationality)"
        synonyms: [nationality count, number of countries, countries represented]
        desc: "Number of distinct registered nationalities across constructors."
      - id: distinct_constructor_urls
        expr: "COUNT(DISTINCT url)"
        synonyms: [unique reference pages, distinct wikipedia links]
        desc: "Number of distinct reference page URLs. Fewer URLs than constructors indicates that some records point to the same reference page."
      - id: british_constructors
        expr: "COUNT(CASE WHEN nationality = 'British' THEN constructorid END)"
        synonyms: [UK constructors, British teams]
        desc: "Count of constructors registered as British."
      - id: british_constructor_share
        expr: "COUNT(CASE WHEN nationality = 'British' THEN constructorid END) * 1.0 / NULLIF(COUNT(constructorid), 0)"
        synonyms: [UK constructor percentage, British team share]
        desc: "Proportion of all constructors that are registered as British."
      - id: american_constructors
        expr: "COUNT(CASE WHEN nationality = 'American' THEN constructorid END)"
        synonyms: [US constructors, American teams]
        desc: "Count of constructors registered in the United States."
      - id: italian_constructors
        expr: "COUNT(CASE WHEN nationality = 'Italian' THEN constructorid END)"
        synonyms: [Italy constructors, Italian teams]
        desc: "Count of constructors registered in Italy."
    dimensions:
      - id: nationality
        type: physical
        column: "nationality"
        column_in_sql: "nationality"
        synonyms: [country, home nation, country of origin]
        role: SliceKey
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, constructor key]
        role: MeasureCandidate
      - id: constructor_ref
        type: derived
        logic: "constructorref"
        synonyms: [constructor code, team reference, external constructor ref]
        role: SliceKey
      - id: constructor_name
        type: derived
        logic: "name"
        synonyms: [team name, constructor, team]
        role: SliceKey
      - id: constructor_name_initial
        type: derived
        logic: "SUBSTRING(name, 1, 1)"
        synonyms: [team initial, name letter]
        role: SliceKey
      - id: nationality_group
        type: derived
        logic: "CASE WHEN nationality IN ('British', 'American', 'Italian', 'French', 'German') THEN nationality ELSE 'Other' END"
        synonyms: [top nationality, country group, nationality bucket]
        role: SliceKey
      - id: is_british_constructor
        type: derived
        logic: "CASE WHEN nationality = 'British' THEN 'British' ELSE 'Non-British' END"
        synonyms: [UK flag, British vs non-British]
        role: SliceKey
      - id: constructor_wikipedia_url
        type: derived
        logic: "url"
        synonyms: [wikipedia link, reference page, constructor url]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): The unique numeric identifier for each constructor record in the database.
        observed: 208 rows, 0% empty, 208 distinct, range 1 .. 210
      - constructorref (text): A unique text-based reference code that identifies the constructor in external systems or data sources.
        observed: 208 rows, 0% empty, 208 distinct, range adams .. zakspeed
      - name (text): The official name of the constructor team.
        observed: 208 rows, 0% empty, 208 distinct, range AFM .. Zakspeed
      - nationality (text): The country or nation under which the constructor is registered or identified.
        observed: 208 rows, 0% empty, 24 distinct, range American .. Swiss
        values: 'British' (85) = Constructor registered in the United Kingdom; 'American' (39) = Constructor registered in the United States; 'Italian' (29) = Constructor registered in Italy; 'French' (12) = Constructor registered in France; 'German' (10) = Constructor registered in Germany; 'Japanese' (5) = Constructor registered in Japan; 'Swiss' (4) = Constructor registered in Switzerland; 'Dutch' (3) = Constructor registered in the Netherlands; 'South African' (3) = Constructor registered in South Africa; 'Russian' (2) = Constructor registered in Russia; 'Canadian' (2) = Constructor registered in Canada; 'Malaysian' (2) = Constructor registered in Malaysia; 'Brazilian' (1) = Constructor registered in Brazil; 'Belgium' (1) = Constructor registered in Belgium (label lacks '-n'); 'Irish' (1) = Constructor registered in Ireland; 'Spanish' (1) = Constructor registered in Spain; 'Mexican' (1) = Constructor registered in Mexico; 'Rhodesian' (1) = Constructor from former Rhodesia, now Zimbabwe; 'Hong Kong' (1) = Constructor registered in Hong Kong; 'Austrian' (1) = Constructor registered in Austria; 'East German' (1) = Constructor from former East Germany (GDR); 'New Zealand' (1) = Constructor registered in New Zealand; 'Australian' (1) = Constructor registered in Australia; 'Indian' (1) = Constructor registered in India
      - url (text): The web address of the constructor's external reference page, typically its Wikipedia article.
        observed: 208 rows, 0% empty, 171 distinct, range http://en.wikipedia.org/wiki/A.J._Watson .. http://en.wikipedia.org/wiki/Zakspeed
    joins:
      - target_table: results
        condition: "LEFT JOIN results ON constructors.constructorid = results.constructorid"
        cardinality: many_to_one
      - target_table: constructorStandings
        condition: "LEFT JOIN constructorstandings ON constructors.constructorid = constructorstandings.constructorid"
        cardinality: many_to_one
      - target_table: constructorResults
        condition: "LEFT JOIN constructorresults ON constructors.constructorid = constructorresults.constructorid"
        cardinality: many_to_one
      - target_table: qualifying
        condition: "LEFT JOIN qualifying ON constructors.constructorid = qualifying.constructorid"
        cardinality: many_to_one
  - table_name: constructorStandings
    name: "Formula 1 Constructor Championship Standings History"
    type: Physical Table
    measures:
      - id: wins
        expr: "SUM(wins)"
        synonyms: [race wins, victories, win count]
        desc: "The cumulative number of race victories recorded for a constructor in the championship standings at a given point."
      - id: points
        expr: "SUM(points)"
        synonyms: [championship points, score, total points]
        desc: "The cumulative championship points earned by a constructor in the standings at a given point."
      - id: total_standings_records
        expr: "COUNT(constructorstandingsid)"
        synonyms: [record count, standings entries, constructor race entries]
        desc: "Count of constructor standings records (one per constructor per race)."
      - id: distinct_constructors
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, unique teams, number of constructors]
        desc: "Number of unique constructors (teams) appearing in the standings."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, events covered, number of races]
        desc: "Number of unique race events covered by the standings."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [avg points, mean points, average championship points]
        desc: "Average cumulative championship points across standings records."
      - id: max_points
        expr: "MAX(points)"
        synonyms: [peak points, highest points, max championship points]
        desc: "Highest cumulative championship points recorded in the selected standings."
      - id: average_wins
        expr: "AVG(wins)"
        synonyms: [avg wins, mean wins, average victories]
        desc: "Average cumulative race wins per standings record."
      - id: max_wins
        expr: "MAX(wins)"
        synonyms: [peak wins, highest win count, max victories]
        desc: "Highest cumulative race win count recorded in the selected standings."
      - id: average_championship_position
        expr: "AVG(position)"
        synonyms: [average rank, mean position, avg standing]
        desc: "Average numeric championship rank across standings records; lower is better."
      - id: championship_leader_records
        expr: "COUNT(CASE WHEN position = 1 THEN constructorstandingsid END)"
        synonyms: [first place count, leader count, times leading standings]
        desc: "Count of standings records where the constructor ranked first in the championship."
      - id: records_with_wins
        expr: "COUNT(CASE WHEN wins > 0 THEN constructorstandingsid END)"
        synonyms: [winning standings count, records with victories]
        desc: "Count of standings records where the constructor has at least one cumulative race win."
      - id: share_of_records_with_wins
        expr: "COUNT(CASE WHEN wins > 0 THEN constructorstandingsid END) * 1.0 / NULLIF(COUNT(constructorstandingsid), 0)"
        synonyms: [win rate, percent of standings with wins, winning record share]
        desc: "Proportion of standings records where the constructor has at least one cumulative race win."
      - id: excluded_standings_records
        expr: "COUNT(CASE WHEN positiontext = 'E' THEN constructorstandingsid END)"
        synonyms: [excluded count, disqualified standings, excluded entries]
        desc: "Count of standings records where the constructor was excluded from the championship (positiontext 'E')."
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [standing, rank, championship position]
        role: MeasureCandidate
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, constructor key, team key]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [event id, grand prix id, race key]
        role: MeasureCandidate
      - id: constructor_standings_id
        type: derived
        logic: "constructorstandingsid"
        synonyms: [standings key, record id, standings record id]
        role: MeasureCandidate
      - id: championship_position
        type: derived
        logic: "position"
        synonyms: [rank, standing, numeric standing]
        role: MeasureCandidate
      - id: position_text
        type: derived
        logic: "positiontext"
        synonyms: [standing label, position code, text position]
        role: SliceKey
      - id: is_excluded
        type: derived
        logic: "CASE WHEN positiontext = 'E' THEN 'Excluded' ELSE 'Classified' END"
        synonyms: [exclusion flag, excluded status, classification status]
        role: SliceKey
      - id: is_championship_leader
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Leader' ELSE 'Not Leader' END"
        synonyms: [leader flag, top ranked, first place flag]
        role: SliceKey
      - id: position_band
        type: derived
        logic: "CASE WHEN position <= 3 THEN 'Podium (1-3)' WHEN position <= 10 THEN 'Top 10 (4-10)' ELSE 'Outside Top 10 (11+)' END"
        synonyms: [rank group, podium tier, standing tier]
        role: SliceKey
      - id: wins_band
        type: derived
        logic: "CASE WHEN wins = 0 THEN '0 Wins' WHEN wins BETWEEN 1 AND 4 THEN '1-4 Wins' WHEN wins BETWEEN 5 AND 9 THEN '5-9 Wins' ELSE '10+ Wins' END"
        synonyms: [win tier, victory band, win count group]
        role: SliceKey
      - id: has_wins
        type: derived
        logic: "CASE WHEN wins > 0 THEN 'Has Wins' ELSE 'No Wins' END"
        synonyms: [winner flag, has victories, win status]
        role: SliceKey
      - id: points_band
        type: derived
        logic: "CASE WHEN points = 0 THEN '0 Points' WHEN points < 100 THEN '1-99 Points' WHEN points < 300 THEN '100-299 Points' WHEN points < 500 THEN '300-499 Points' ELSE '500+ Points' END"
        synonyms: [points tier, point range, points group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): The unique identifier of the constructor (team) associated with the standings record.
        observed: 11,836 rows, 0% empty, 156 distinct, range 1 .. 210
      - constructorstandingsid (bigint): The unique identifier of an individual constructor standings record.
        observed: 11,836 rows, 0% empty, 11,836 distinct, range 1 .. 26872
      - points (double precision): The cumulative championship points earned by a constructor in the standings at a given point.
        observed: 11,836 rows, 0% empty, 436 distinct, range 0 .. 765
      - position (bigint): The numeric rank of a constructor in the championship standings at a given point.
        observed: 11,836 rows, 0% empty, 22 distinct, range 1 .. 22
        values: '1' (906) = Championship rank: first place; '2' (906) = Championship rank: second place; '3' (906) = Championship rank: third place; '4' (905) = Championship rank: fourth place; '5' (905) = Championship rank: fifth place; '6' (905) = Championship rank: sixth place; '7' (901) = Championship rank: seventh place; '8' (889) = Championship rank: eighth place; '9' (875) = Championship rank: ninth place; '10' (839) = Championship rank: tenth place; '11' (723) = Championship rank: eleventh place; '12' (497) = Championship rank: twelfth place; '13' (389) = Championship rank: thirteenth place; '14' (333) = Championship rank: fourteenth place; '15' (300) = Championship rank: fifteenth place; '16' (227) = Championship rank: sixteenth place; '17' (179) = Championship rank: seventeenth place; '18' (124) = Championship rank: eighteenth place; '19' (94) = Championship rank: nineteenth place; '20' (29) = Championship rank: twentieth place; '21' (3) = Championship rank: twenty-first place; '22' (1) = Championship rank: twenty-second place
      - positiontext (text): The textual representation of a constructor's championship standing position, including non-numeric codes such as 'R' for retired.
        observed: 11,836 rows, 0% empty, 23 distinct, range 1 .. E
        values: '3' (906) = Championship standing: third place; '1' (906) = Championship standing: first place; '2' (906) = Championship standing: second place; '5' (905) = Championship standing: fifth place; '4' (905) = Championship standing: fourth place; '6' (905) = Championship standing: sixth place; '7' (901) = Championship standing: seventh place; '8' (889) = Championship standing: eighth place; '9' (875) = Championship standing: ninth place; '10' (839) = Championship standing: tenth place; '11' (706) = Championship standing: eleventh place; '12' (497) = Championship standing: twelfth place; '13' (389) = Championship standing: thirteenth place; '14' (333) = Championship standing: fourteenth place; '15' (300) = Championship standing: fifteenth place; '16' (227) = Championship standing: sixteenth place; '17' (179) = Championship standing: seventeenth place; '18' (124) = Championship standing: eighteenth place; '19' (94) = Championship standing: nineteenth place; '20' (29) = Championship standing: twentieth place; 'E' (17) = Excluded from championship standings; '21' (3) = Championship standing: twenty-first place; '22' (1) = Championship standing: twenty-second place
      - raceid (bigint): The unique identifier of the race event to which the standings record applies.
        observed: 11,836 rows, 0% empty, 906 distinct, range 1 .. 982
      - wins (bigint): The cumulative number of race victories recorded for a constructor in the championship standings at a given point.
        observed: 11,836 rows, 0% empty, 20 distinct, range 0 .. 19
        values: '0' (9,272) = No race victories recorded at this point in the season; '1' (1,019) = One cumulative race victory at this point; '2' (484) = Two cumulative race victories at this point; '3' (330) = Three cumulative race victories at this point; '4' (207) = Four cumulative race victories at this point; '5' (153) = Five cumulative race victories at this point; '6' (123) = Six cumulative race victories at this point; '7' (82) = Seven cumulative race victories at this point; '8' (56) = Eight cumulative race victories at this point; '9' (32) = Nine cumulative race victories at this point; '10' (26) = Ten cumulative race victories at this point; '11' (14) = Eleven cumulative race victories at this point; '12' (11) = Twelve cumulative race victories at this point; '13' (7) = Thirteen cumulative race victories at this point; '14' (7) = Fourteen cumulative race victories at this point; '15' (7) = Fifteen cumulative race victories at this point; '16' (3) = Sixteen cumulative race victories at this point; '17' (1) = Seventeen cumulative race victories at this point; '18' (1) = Eighteen cumulative race victories at this point; '19' (1) = Nineteen cumulative race victories at this point
    joins:
      - target_table: constructors
        condition: "LEFT JOIN constructors ON constructorstandings.constructorid = constructors.constructorid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON constructorstandings.raceid = races.raceid"
        cardinality: many_to_one
  - table_name: drivers
    name: "Formula 1 Driver Reference Directory"
    type: Physical Table
    measures:
      - id: total_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, number of drivers, driver registry size]
        desc: "Count of distinct driver records in the registry."
      - id: distinct_nationalities
        expr: "COUNT(DISTINCT nationality)"
        synonyms: [nationality count, number of countries represented, nationality diversity]
        desc: "Count of distinct nationality values across drivers."
      - id: avg_drivers_per_nationality
        expr: "COUNT(DISTINCT driverid) * 1.0 / NULLIF(COUNT(DISTINCT nationality), 0)"
        synonyms: [drivers per country, average drivers per nation]
        desc: "Average number of drivers per distinct nationality."
      - id: drivers_with_three_letter_code
        expr: "COUNT(NULLIF(code, ''))"
        synonyms: [coded drivers, drivers with driver code, driver code count]
        desc: "Count of drivers that have a non-empty three-letter driver code."
      - id: distinct_driver_codes
        expr: "COUNT(DISTINCT NULLIF(code, ''))"
        synonyms: [unique driver codes, distinct abbreviations]
        desc: "Count of distinct non-empty three-letter driver codes."
      - id: driver_code_coverage_rate
        expr: "COUNT(NULLIF(code, '')) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [code completeness, percent of drivers with code]
        desc: "Share of driver records that have a non-empty three-letter driver code."
      - id: drivers_with_permanent_number
        expr: "COUNT(number)"
        synonyms: [numbered drivers, drivers with race number]
        desc: "Count of drivers that have an assigned permanent racing number."
      - id: permanent_number_coverage_rate
        expr: "COUNT(number) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [number completeness, percent of drivers with number]
        desc: "Share of driver records that have an assigned permanent racing number."
      - id: avg_permanent_number
        expr: "AVG(number)"
        synonyms: [mean driver number, average race number]
        desc: "Average permanent racing number across drivers that have one assigned."
      - id: highest_permanent_number
        expr: "MAX(number)"
        synonyms: [max driver number, highest race number]
        desc: "Maximum permanent racing number assigned to any driver."
    dimensions:
      - id: nationality
        type: physical
        column: "nationality"
        column_in_sql: "nationality"
        synonyms: [country, citizenship, driver nationality]
        role: SliceKey
      - id: driver_code
        type: derived
        logic: "COALESCE(NULLIF(code, ''), 'Unassigned')"
        synonyms: [driver abbreviation, three letter code, driver short code]
        role: SliceKey
      - id: driver_code_initial
        type: derived
        logic: "CASE WHEN NULLIF(code, '') IS NULL THEN 'Unassigned' ELSE SUBSTRING(code, 1, 1) END"
        synonyms: [code letter, alphabetical code group]
        role: SliceKey
      - id: permanent_number_status
        type: derived
        logic: "CASE WHEN number IS NOT NULL THEN 'Assigned' ELSE 'Unassigned' END"
        synonyms: [race number status, has driver number]
        role: SliceKey
      - id: permanent_number_range
        type: derived
        logic: "CASE WHEN number IS NULL THEN 'Unassigned' WHEN number BETWEEN 2 AND 9 THEN '2-9' WHEN number BETWEEN 10 AND 19 THEN '10-19' WHEN number BETWEEN 20 AND 29 THEN '20-29' WHEN number BETWEEN 30 AND 39 THEN '30-39' WHEN number BETWEEN 40 AND 49 THEN '40-49' WHEN number BETWEEN 50 AND 59 THEN '50-59' WHEN number BETWEEN 60 AND 69 THEN '60-69' WHEN number BETWEEN 70 AND 79 THEN '70-79' WHEN number BETWEEN 80 AND 89 THEN '80-89' WHEN number BETWEEN 90 AND 99 THEN '90-99' ELSE 'Other' END"
        synonyms: [driver number band, race number range, number bucket]
        role: SliceKey
      - id: driver_profile_completeness
        type: derived
        logic: "CASE WHEN NULLIF(code, '') IS NOT NULL AND number IS NOT NULL THEN 'Complete ID' WHEN NULLIF(code, '') IS NOT NULL OR number IS NOT NULL THEN 'Partial ID' ELSE 'Missing ID' END"
        synonyms: [identifier completeness, driver id status]
        role: SliceKey
      - id: date_of_birth_status
        type: derived
        logic: "CASE WHEN dob IS NULL OR dob = '' THEN 'Missing' ELSE 'Recorded' END"
        synonyms: [dob availability, birth date recorded]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - code (text): The short three-letter abbreviation used to identify the driver (e.g., HAM).
        observed: 840 rows, 90.1% empty, 80 distinct, range ALB .. ZON
      - dob (text): The date on which the driver was born.
        observed: 840 rows, 0.1% empty, 821 distinct
      - driverid (bigint): The unique system-generated identifier for each driver record.
        observed: 840 rows, 0% empty, 840 distinct, range 1 .. 841
      - driverref (text): A unique text reference key used to identify the driver in external systems and URLs.
        observed: 840 rows, 0% empty, 840 distinct, range Cannoc .. zunino
      - forename (text): The given first name of the driver.
        observed: 840 rows, 0% empty, 465 distinct
      - nationality (text): The country of citizenship or national affiliation of the driver.
        observed: 840 rows, 0% empty, 41 distinct
      - number (bigint): The permanent numeric identifier assigned to the driver for racing.
        observed: 840 rows, 95.7% empty, 36 distinct, range 2 .. 99
      - surname (text): The family name of the driver.
        observed: 840 rows, 0% empty, 784 distinct
      - url (text): The web link to the driver's external biography page.
        observed: 840 rows, 0% empty, 840 distinct
    joins:
      - target_table: pitStops
        condition: "LEFT JOIN pitstops ON drivers.driverid = pitstops.driverid"
        cardinality: many_to_one
      - target_table: driverStandings
        condition: "LEFT JOIN driverstandings ON drivers.driverid = driverstandings.driverid"
        cardinality: many_to_one
      - target_table: results
        condition: "LEFT JOIN results ON drivers.driverid = results.driverid"
        cardinality: many_to_one
      - target_table: lapTimes
        condition: "LEFT JOIN laptimes ON drivers.driverid = laptimes.driverid"
        cardinality: many_to_one
      - target_table: qualifying
        condition: "LEFT JOIN qualifying ON drivers.driverid = qualifying.driverid"
        cardinality: many_to_one
  - table_name: driverStandings
    name: "Formula 1 Driver Championship Standings"
    type: Physical Table
    measures:
      - id: wins
        expr: "SUM(wins)"
        synonyms: [race wins, victories, win count]
        desc: "The cumulative number of race victories recorded for a driver in a given standings snapshot."
      - id: points
        expr: "SUM(points)"
        synonyms: [championship points, score, total points]
        desc: "The total championship points accumulated by a driver in a given standings snapshot."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [points sum, championship points total, season points]
        desc: "Sum of championship points across the selected standings snapshots. Because points are cumulative within a season, use this for per-race or per-driver-season aggregation rather than as a season total ..."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [mean points, avg points per standing]
        desc: "Average championship points per standings record."
      - id: max_points
        expr: "MAX(points)"
        synonyms: [peak points, highest points total]
        desc: "Highest cumulative championship points recorded in the selected standings snapshots."
      - id: max_cumulative_wins
        expr: "MAX(wins)"
        synonyms: [peak wins, most wins to date, career wins]
        desc: "Highest cumulative number of race victories recorded in the selected standings snapshots. Wins are cumulative, so MAX gives the career or season-to-date total for a driver rather than a sum of snapsho..."
      - id: total_wins_recorded
        expr: "SUM(wins)"
        synonyms: [sum of wins, win snapshot total]
        desc: "Sum of the cumulative win counts across standings records. Useful for comparing win intensity across snapshots, not as a count of actual race victories."
      - id: average_position
        expr: "AVG(position)"
        synonyms: [mean position, avg standing, average rank]
        desc: "Average championship position across standings records. Lower values indicate stronger standings."
      - id: best_championship_position
        expr: "MIN(position)"
        synonyms: [best rank, top position, peak standing]
        desc: "Highest standing (lowest position number) achieved in the selected records."
      - id: standings_record_count
        expr: "COUNT(driverstandingsid)"
        synonyms: [record count, snapshot count, number of standings entries]
        desc: "Number of driver standings records (one per driver per race snapshot)."
      - id: distinct_driver_count
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [unique drivers, driver count, number of drivers]
        desc: "Number of unique drivers appearing in the selected standings records."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [unique races, race count, number of races]
        desc: "Number of unique races represented in the selected standings records."
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [standing, rank, championship position]
        role: MeasureCandidate
      - id: championship_position
        type: derived
        logic: "position"
        synonyms: [standing, rank, driver position, championship rank]
        role: MeasureCandidate
      - id: championship_position_text
        type: derived
        logic: "positiontext"
        synonyms: [position label, position code, standing text]
        role: SliceKey
      - id: position_tier
        type: derived
        logic: "CASE WHEN position = 1 THEN 'P1' WHEN position BETWEEN 2 AND 3 THEN 'P2-P3' WHEN position BETWEEN 4 AND 10 THEN 'P4-P10' WHEN position BETWEEN 11 AND 20 THEN 'P11-P20' ELSE 'P21 and below' END"
        synonyms: [standing tier, position group, rank band]
        role: SliceKey
      - id: race_win_status
        type: derived
        logic: "CASE WHEN wins > 0 THEN 'Has Wins' ELSE 'No Wins' END"
        synonyms: [winner flag, has won, win status]
        role: SliceKey
      - id: cumulative_wins_band
        type: derived
        logic: "CASE WHEN wins = 0 THEN '0' WHEN wins BETWEEN 1 AND 2 THEN '1-2' WHEN wins BETWEEN 3 AND 5 THEN '3-5' WHEN wins BETWEEN 6 AND 10 THEN '6-10' ELSE '11+' END"
        synonyms: [win bracket, win count band, wins group]
        role: SliceKey
      - id: points_band
        type: derived
        logic: "CASE WHEN points = 0 THEN 'Zero' WHEN points < 50 THEN '1-49' WHEN points < 100 THEN '50-99' WHEN points < 200 THEN '100-199' ELSE '200+' END"
        synonyms: [points bracket, points group, points range]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - driverid (bigint): The unique system identifier for a driver referenced in the standings record.
        observed: 31,578 rows, 0% empty, 833 distinct, range 1 .. 841
      - driverstandingsid (bigint): The unique system identifier for an individual driver standings record.
        observed: 31,578 rows, 0% empty, 31,578 distinct, range 1 .. 68460
      - points (double precision): The total championship points accumulated by a driver in a given standings snapshot.
        observed: 31,578 rows, 0% empty, 337 distinct, range 0 .. 397
      - position (bigint): The numeric rank of a driver in the championship standings at the time of the record.
        observed: 31,578 rows, 0% empty, 108 distinct, range 1 .. 108
      - positiontext (text): The textual representation of a driver's standings position, including special codes for non-classified results.
        observed: 31,578 rows, 0% empty, 109 distinct, range 1 .. D
      - raceid (bigint): The unique system identifier for the race event associated with the standings record.
        observed: 31,578 rows, 0% empty, 970 distinct, range 1 .. 982
      - wins (bigint): The cumulative number of race victories recorded for a driver in a given standings snapshot.
        observed: 31,578 rows, 0% empty, 14 distinct, range 0 .. 13
        values: '0' (27,946) = No race victories recorded up to this standings snapshot.; '1' (1,898) = One cumulative race victory up to this snapshot.; '2' (744) = Two cumulative race victories up to this snapshot.; '3' (382) = Three cumulative race victories up to this snapshot.; '4' (223) = Four cumulative race victories up to this snapshot.; '5' (145) = Five cumulative race victories up to this snapshot.; '6' (116) = Six cumulative race victories up to this snapshot.; '7' (50) = Seven cumulative race victories up to this snapshot.; '8' (25) = Eight cumulative race victories up to this snapshot.; '9' (21) = Nine cumulative race victories up to this snapshot.; '10' (13) = Ten cumulative race victories up to this snapshot.; '11' (7) = Eleven cumulative race victories up to this snapshot.; '12' (5) = Twelve cumulative race victories up to this snapshot.; '13' (3) = Thirteen cumulative race victories up to this snapshot.
    joins:
      - target_table: drivers
        condition: "LEFT JOIN drivers ON driverstandings.driverid = drivers.driverid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON driverstandings.raceid = races.raceid"
        cardinality: many_to_one
  - table_name: circuits
    name: "Formula 1 Circuit Reference Catalog"
    type: Physical Table
    measures:
      - id: alt
        expr: "AVG(alt)"
        synonyms: [elevation, height above sea level, altitude (m)]
        desc: "The elevation of the circuit above sea level, typically measured in meters."
      - id: circuit_count
        expr: "COUNT(circuitid)"
        synonyms: [number of circuits, total circuits, track count]
        desc: "Number of circuit records in the catalog."
      - id: distinct_country_count
        expr: "COUNT(DISTINCT country)"
        synonyms: [countries with circuits, country count]
        desc: "Number of distinct countries that host at least one circuit."
      - id: distinct_location_count
        expr: "COUNT(DISTINCT location)"
        synonyms: [distinct cities, location count, distinct areas]
        desc: "Number of distinct cities or local areas that host at least one circuit."
      - id: avg_circuits_per_country
        expr: "COUNT(circuitid) * 1.0 / NULLIF(COUNT(DISTINCT country), 0)"
        synonyms: [circuits per country, average tracks per country]
        desc: "Average number of circuits per country, calculated as circuit count divided by distinct country count."
      - id: avg_latitude
        expr: "AVG(lat)"
        synonyms: [mean latitude, average circuit latitude]
        desc: "Mean north-south coordinate (decimal degrees) of the selected circuits."
      - id: avg_longitude
        expr: "AVG(lng)"
        synonyms: [mean longitude, average circuit longitude]
        desc: "Mean east-west coordinate (decimal degrees) of the selected circuits."
      - id: max_latitude
        expr: "MAX(lat)"
        synonyms: [northernmost circuit, highest latitude]
        desc: "Northernmost circuit latitude (decimal degrees) in the selected set."
    dimensions:
      - id: country
        type: physical
        column: "country"
        column_in_sql: "country"
        synonyms: [nation, country name, host country]
        role: SliceKey
      - id: location
        type: physical
        column: "location"
        column_in_sql: "location"
        synonyms: [city, locality, place]
        role: SliceKey
      - id: name
        type: physical
        column: "name"
        column_in_sql: "name"
        synonyms: [circuit name, track name, venue name]
        role: SliceKey
      - id: circuit_name
        type: derived
        logic: "name"
        synonyms: [track name, venue name, race track]
        role: SliceKey
      - id: circuit_ref
        type: derived
        logic: "circuitref"
        synonyms: [circuit code, circuit key, circuit ref]
        role: SliceKey
      - id: circuit_hemisphere
        type: derived
        logic: "CASE WHEN lat < 0 THEN 'Southern Hemisphere' ELSE 'Northern Hemisphere' END"
        synonyms: [north south group, hemisphere]
        role: SliceKey
      - id: circuit_longitude_side
        type: derived
        logic: "CASE WHEN lng < 0 THEN 'Western Hemisphere' ELSE 'Eastern Hemisphere' END"
        synonyms: [east west group, longitude group]
        role: SliceKey
      - id: latitude_band
        type: derived
        logic: "CASE WHEN lat < 0 THEN 'Below 0' WHEN lat < 30 THEN '0 to 30' WHEN lat < 45 THEN '30 to 45' ELSE '45 and above' END"
        synonyms: [latitude group, latitude range, climate band]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - alt (bigint) [unit: m]: The elevation of the circuit above sea level, typically measured in meters.
        observed: 72 rows, 100% empty, 0 distinct, unit m
      - circuitid (bigint): The unique numeric identifier for a circuit record.
        observed: 72 rows, 0% empty, 72 distinct, range 2 .. 73
      - circuitref (text): A short, unique text code that references the circuit in source systems and data feeds.
        observed: 72 rows, 0% empty, 72 distinct, range BAK .. zolder
      - country (text): The country in which the circuit is situated.
        observed: 72 rows, 0% empty, 32 distinct, range Argentina .. USA
      - lat (double precision): The north-south geographic coordinate of the circuit's location in decimal degrees.
        observed: 72 rows, 0% empty, 71 distinct, range -34.9272 .. 57.2653
      - lng (double precision): The east-west geographic coordinate of the circuit's location in decimal degrees.
        observed: 72 rows, 0% empty, 71 distinct, range -118.189 .. 138.927
      - location (text): The city or local area where the circuit is located.
        observed: 72 rows, 0% empty, 69 distinct, range Abu Dhabi .. Zandvoort
      - name (text): The official name of the circuit.
        observed: 72 rows, 0% empty, 72 distinct, range A1-Ring .. Zolder
      - url (text): The web address of the external page with further information about the circuit.
        observed: 72 rows, 0% empty, 72 distinct, range http://en.wikipedia.org/wiki/A1-Ring .. http://en.wikipedia.org/wiki/Zolder
    joins:
      - target_table: races
        condition: "LEFT JOIN races ON circuits.circuitid = races.circuitid"
        cardinality: many_to_one
  - table_name: lapTimes
    name: "Formula 1 Race Lap Timing History"
    type: Physical Table
    measures:
      - id: milliseconds
        expr: "SUM(milliseconds)"
        synonyms: [duration in ms, lap time (ms), elapsed milliseconds]
        desc: "The elapsed duration of a lap or race event expressed in milliseconds."
      - id: lap_record_count
        expr: "COUNT(*)"
        synonyms: [number of laps, lap count, total laps recorded]
        desc: "Number of lap timing records in the selected data."
      - id: total_lap_time_ms
        expr: "SUM(milliseconds)"
        synonyms: [total elapsed time, cumulative lap time, sum of lap milliseconds]
        desc: "Sum of elapsed milliseconds across all selected lap records."
      - id: average_lap_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [mean lap time, avg lap time ms, average pace in milliseconds]
        desc: "Mean elapsed milliseconds per lap record."
      - id: average_lap_time_seconds
        expr: "AVG(milliseconds) / 1000.0"
        synonyms: [average pace seconds, mean lap time sec, avg lap seconds]
        desc: "Mean lap time expressed in seconds per lap record."
      - id: fastest_lap_time_ms
        expr: "MIN(milliseconds)"
        synonyms: [best lap time, quickest lap, minimum lap time]
        desc: "Minimum elapsed milliseconds recorded for any selected lap."
      - id: slowest_lap_time_ms
        expr: "MAX(milliseconds)"
        synonyms: [worst lap time, longest lap, maximum lap time]
        desc: "Maximum elapsed milliseconds recorded for any selected lap."
      - id: lap_time_std_dev_ms
        expr: "STDDEV(milliseconds)"
        synonyms: [lap time variability, consistency metric, pace spread]
        desc: "Standard deviation of lap milliseconds, used to assess lap-to-lap consistency."
      - id: average_race_position
        expr: "AVG(position)"
        synonyms: [mean position, average running position, avg place]
        desc: "Mean running race position across the selected lap records."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, number of drivers, unique drivers]
        desc: "Count of unique drivers appearing in the selected lap records."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of races, unique races]
        desc: "Count of unique race events appearing in the selected lap records."
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [race position, rank, finishing order]
        role: MeasureCandidate
      - id: lap
        type: physical
        column: "lap"
        column_in_sql: "lap"
        synonyms: [lap number, lap count, race lap]
        role: MeasureCandidate
      - id: lap_number
        type: derived
        logic: "lap"
        synonyms: [lap, lap index, race lap]
        role: MeasureCandidate
      - id: race_position
        type: derived
        logic: "position"
        synonyms: [running position, place, rank at lap]
        role: MeasureCandidate
      - id: race_position_group
        type: derived
        logic: "CASE WHEN position <= 3 THEN 'Top 3' WHEN position <= 10 THEN '4-10' WHEN position <= 20 THEN '11-20' ELSE '21-24' END"
        synonyms: [position band, finishing group, position tier]
        role: SliceKey
      - id: race_phase
        type: derived
        logic: "CASE WHEN lap <= 20 THEN 'Early' WHEN lap <= 50 THEN 'Middle' ELSE 'Late' END"
        synonyms: [race stage, lap phase, race segment]
        role: SliceKey
      - id: lap_time_band
        type: derived
        logic: "CASE WHEN milliseconds < 90000 THEN 'Under 1:30' WHEN milliseconds < 120000 THEN '1:30 to 2:00' WHEN milliseconds < 300000 THEN '2:00 to 5:00' ELSE '5:00 and above' END"
        synonyms: [lap time bucket, pace band, lap duration group]
        role: SliceKey
      - id: lap_time_formatted
        type: derived
        logic: "time"
        synonyms: [lap time text, display lap time, formatted time]
        role: SliceKey
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, driver code, driver reference]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race key, race reference, event id]
        role: MeasureCandidate
      - id: is_race_leader_lap
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Leader' ELSE 'Not Leader' END"
        synonyms: [leading flag, lap led indicator, leader status]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - driverid (bigint): The unique identifier of the driver associated with the lap record.
        observed: 420,369 rows, 0% empty, 121 distinct, range 1 .. 841
      - lap (bigint): The sequential lap number within a race for a given driver's timing record.
        observed: 420,369 rows, 0% empty, 78 distinct, range 1 .. 78
      - milliseconds (bigint) [unit: ms]: The elapsed duration of a lap or race event expressed in milliseconds.
        observed: 420,369 rows, 0% empty, 67,578 distinct, range 67411 .. 7507547, unit ms
      - position (bigint): The driver's running rank in the race at the time the lap was completed.
        observed: 420,369 rows, 0% empty, 24 distinct, range 1 .. 24
        values: '1' (23,911) = Leading the race when lap completed; '2' (23,911) = Second place when lap completed; '3' (23,904) = Third place when lap completed; '4' (23,891) = Fourth place when lap completed; '5' (23,865) = Fifth place when lap completed; '6' (23,825) = Sixth place when lap completed; '7' (23,678) = Seventh place when lap completed; '8' (23,610) = Eighth place when lap completed; '9' (23,474) = Ninth place when lap completed; '10' (23,249) = Tenth place when lap completed; '11' (22,883) = Eleventh place when lap completed; '12' (22,355) = Twelfth place when lap completed; '13' (21,610) = Thirteenth place when lap completed; '14' (20,739) = Fourteenth place when lap completed; '15' (19,707) = Fifteenth place when lap completed; '16' (18,134) = Sixteenth place when lap completed; '17' (16,264) = Seventeenth place when lap completed; '18' (13,673) = Eighteenth place when lap completed; '19' (10,942) = Nineteenth place when lap completed; '20' (7,709) = Twentieth place when lap completed; '21' (4,655) = Twenty-first place when lap completed; '22' (2,701) = Twenty-second place when lap completed; '23' (1,116) = Twenty-third place when lap completed; '24' (563) = Twenty-fourth place when lap completed
      - raceid (bigint): The unique identifier of the race event to which the lap record belongs.
        observed: 420,369 rows, 0% empty, 389 distinct, range 1 .. 982
      - time (text) [unit: mm:ss.SSS]: The formatted elapsed time of a lap or race event as recorded in text form.
        observed: 420,369 rows, 0% empty, 67,578 distinct, range 10:32.179 .. 9:45.712, format time (m:ss or h:mm:ss), unit mm:ss.SSS
    joins:
      - target_table: drivers
        condition: "LEFT JOIN drivers ON laptimes.driverid = drivers.driverid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON laptimes.raceid = races.raceid"
        cardinality: many_to_one
  - table_name: races
    name: "Formula 1 Race Calendar History"
    type: Physical Table
    measures:
      - id: race_count
        expr: "COUNT(raceid)"
        synonyms: [number of races, total races, race events, Grand Prix count]
        desc: "Number of Grand Prix race events in the table."
      - id: distinct_circuit_count
        expr: "COUNT(DISTINCT circuitid)"
        synonyms: [circuits used, unique venues, host circuits, number of circuits]
        desc: "Number of unique circuits that hosted at least one race."
      - id: distinct_season_count
        expr: "COUNT(DISTINCT year)"
        synonyms: [seasons covered, number of seasons, championship years]
        desc: "Number of unique championship seasons (years) represented in the data."
      - id: distinct_race_name_count
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique Grand Prix names, distinct event names, number of named Grands Prix]
        desc: "Number of unique Grand Prix names, such as country-based event titles."
      - id: avg_races_per_season
        expr: "COUNT(raceid) * 1.0 / NULLIF(COUNT(DISTINCT year), 0)"
        synonyms: [average calendar size, avg races per year, mean season length]
        desc: "Average number of races held per championship season."
      - id: avg_season_round
        expr: "AVG(round)"
        synonyms: [average round number, mean round, average race position in season]
        desc: "Average sequential round number of races across all seasons."
      - id: max_season_round
        expr: "MAX(round)"
        synonyms: [longest season, final round reached, max calendar round]
        desc: "Highest round number reached in any season, indicating the longest calendar."
      - id: races_with_scheduled_time
        expr: "COUNT(NULLIF(time, ''))"
        synonyms: [races with start time, timed races, races with recorded start]
        desc: "Count of races that have a recorded local start time."
      - id: scheduled_time_coverage_pct
        expr: "COUNT(NULLIF(time, '')) * 1.0 / NULLIF(COUNT(raceid), 0)"
        synonyms: [start time completeness, percent races timed, time data coverage]
        desc: "Share of races that have a recorded local start time."
      - id: first_race_date
        expr: "MIN(date)"
        synonyms: [earliest race date, start date, first race held]
        desc: "Earliest race date in the selected data."
      - id: last_race_date
        expr: "MAX(date)"
        synonyms: [latest race date, end date, most recent race]
        desc: "Latest race date in the selected data."
      - id: season_year_span
        expr: "MAX(year) - MIN(year)"
        synonyms: [years covered, historical span, season range]
        desc: "Number of years between the earliest and latest championship season in the selected data."
    dimensions:
      - id: name
        type: physical
        column: "name"
        column_in_sql: "name"
        synonyms: [race name, event name, Grand Prix name]
        role: SliceKey
      - id: round
        type: physical
        column: "round"
        column_in_sql: "round"
        synonyms: [race round, round number, event number]
        role: MeasureCandidate
      - id: season_year
        type: derived
        logic: "year"
        synonyms: [season, championship year, year]
        role: MeasureCandidate
      - id: race_name
        type: derived
        logic: "name"
        synonyms: [Grand Prix name, event name, race title]
        role: SliceKey
      - id: circuit_id
        type: derived
        logic: "circuitid"
        synonyms: [venue ID, track ID, host circuit ID]
        role: MeasureCandidate
      - id: season_round
        type: derived
        logic: "round"
        synonyms: [round number, race number in season, calendar round]
        role: MeasureCandidate
      - id: season_phase
        type: derived
        logic: "CASE WHEN round <= 5 THEN 'Early Season' WHEN round <= 12 THEN 'Mid Season' ELSE 'Late Season' END"
        synonyms: [season stage, part of season, season segment]
        role: SliceKey
      - id: race_decade
        type: derived
        logic: "CAST(FLOOR(year / 10) * 10 AS INTEGER)"
        synonyms: [decade, season decade, 10-year bucket]
        role: MeasureCandidate
      - id: racing_era
        type: derived
        logic: "CASE WHEN year BETWEEN 1950 AND 1969 THEN '1950-1969' WHEN year BETWEEN 1970 AND 1989 THEN '1970-1989' WHEN year BETWEEN 1990 AND 2009 THEN '1990-2009' ELSE '2010-2017' END"
        synonyms: [era, period, historical era]
        role: SliceKey
      - id: race_month
        type: derived
        logic: "EXTRACT(MONTH FROM date)"
        synonyms: [month of race, race month number, calendar month]
        role: MeasureCandidate
      - id: race_date
        type: derived
        logic: "date"
        synonyms: [event date, date held, race day]
        role: TimeIndex
      - id: has_scheduled_time
        type: derived
        logic: "CASE WHEN NULLIF(time, '') IS NULL THEN 'Not Recorded' ELSE 'Recorded' END"
        synonyms: [start time recorded, time available flag, timed race flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - circuitid (bigint): The unique identifier for the circuit where the race is held.
        observed: 976 rows, 0% empty, 72 distinct, range 1 .. 73
      - date (text): The calendar date on which the race took place.
        observed: 976 rows, 0% empty, 976 distinct, range 1950-05-13 .. 2017-11-26, format YYYY-MM-DD
      - name (text): The official name of the race event or Grand Prix.
        observed: 976 rows, 0% empty, 42 distinct, range Abu Dhabi Grand Prix .. United States Grand Prix West
      - raceid (bigint): The unique identifier for a single race event.
        observed: 976 rows, 0% empty, 976 distinct, range 1 .. 988
      - round (bigint): The sequential round number of the race within its championship season.
        observed: 976 rows, 0% empty, 21 distinct, range 1 .. 21
        values: '1' (68) = Season's first race of the year; '7' (68) = Season's seventh race of the year; '6' (68) = Season's sixth race of the year; '4' (68) = Season's fourth race of the year; '2' (68) = Season's second race of the year; '5' (68) = Season's fifth race of the year; '3' (68) = Season's third race of the year; '8' (66) = Season's eighth race of the year; '9' (61) = Season's ninth race of the year; '10' (56) = Season's tenth race of the year; '11' (52) = Season's eleventh race of the year; '12' (48) = Season's twelfth race of the year; '13' (46) = Season's thirteenth race of the year; '14' (45) = Season's fourteenth race of the year; '15' (43) = Season's fifteenth race of the year; '16' (38) = Season's sixteenth race of the year; '17' (20) = Season's seventeenth race of the year; '18' (12) = Season's eighteenth race of the year; '19' (9) = Season's nineteenth race of the year; '20' (3) = Season's twentieth race of the year; '21' (1) = Season's twenty-first race of the year
      - time (text): The scheduled local start time of the race on the event date.
        observed: 976 rows, 74.9% empty, 20 distinct
      - url (text): The web link to the external reference page for the race event.
        observed: 976 rows, 0% empty, 976 distinct, range http://en.wikipedia.org/wiki/1950_Belgian_Grand_Prix .. https://en.wikipedia.org/wiki/2017_United_States_Grand_Prix
      - year (bigint): The championship season year in which the race was held.
        observed: 976 rows, 0% empty, 68 distinct, range 1950 .. 2017
    joins:
      - target_table: pitStops
        condition: "LEFT JOIN pitstops ON races.raceid = pitstops.raceid"
        cardinality: many_to_one
      - target_table: driverStandings
        condition: "LEFT JOIN driverstandings ON races.raceid = driverstandings.raceid"
        cardinality: many_to_one
      - target_table: results
        condition: "LEFT JOIN results ON races.raceid = results.raceid"
        cardinality: many_to_one
      - target_table: circuits
        condition: "LEFT JOIN circuits ON races.circuitid = circuits.circuitid"
        cardinality: many_to_one
      - target_table: lapTimes
        condition: "LEFT JOIN laptimes ON races.raceid = laptimes.raceid"
        cardinality: many_to_one
      - target_table: constructorStandings
        condition: "LEFT JOIN constructorstandings ON races.raceid = constructorstandings.raceid"
        cardinality: many_to_one
      - target_table: constructorResults
        condition: "LEFT JOIN constructorresults ON races.raceid = constructorresults.raceid"
        cardinality: many_to_one
      - target_table: qualifying
        condition: "LEFT JOIN qualifying ON races.raceid = qualifying.raceid"
        cardinality: many_to_one
      - target_table: seasons
        condition: "LEFT JOIN seasons ON races.year = seasons.year"
        cardinality: many_to_one
  - table_name: results
    name: "Formula 1 Race Results History"
    type: Physical Table
    measures:
      - id: fastestlapspeed
        expr: "AVG(fastestlapspeed)"
        synonyms: [top lap speed, best lap speed, peak lap speed]
        desc: "The average speed, typically in km/h or mph, recorded during the driver's fastest lap, stored as text."
      - id: fastestlaptime
        expr: "MIN(fastestlaptime)"
        synonyms: [best lap time, quickest lap, fastest lap duration]
        desc: "The duration of the driver's quickest lap in the race, formatted as text (for example, 1:32.456)."
      - id: milliseconds
        expr: "SUM(milliseconds)"
        synonyms: [total race time ms, elapsed time in milliseconds, race duration]
        desc: "The total elapsed race time for the driver in milliseconds, where available."
      - id: laps
        expr: "SUM(laps)"
        synonyms: [lap count, laps run, total laps]
        desc: "The total number of laps the driver completed during the race."
      - id: points
        expr: "SUM(points)"
        synonyms: [race points, score, points earned]
        desc: "The number of championship points the driver earned from this race result."
      - id: race_result_count
        expr: "COUNT(resultid)"
        synonyms: [number of results, entries, starts]
        desc: "Number of individual driver race result records."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, unique drivers]
        desc: "Count of unique drivers with at least one race result."
      - id: distinct_constructors
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, unique teams, distinct teams]
        desc: "Count of unique constructors (teams) that appear in race results."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of grands prix, events]
        desc: "Count of unique race events covered by the results."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [championship points, points scored, season points]
        desc: "Sum of championship points earned across all results."
      - id: avg_points_per_result
        expr: "AVG(points)"
        synonyms: [points per start, average points, points per race]
        desc: "Mean championship points earned per race result, including zero-point finishes."
      - id: points_scoring_count
        expr: "SUM(CASE WHEN points > 0 THEN 1 ELSE 0 END)"
        synonyms: [points finishes, scoring finishes, top-ten finishes]
        desc: "Number of results that earned at least one championship point."
      - id: points_scoring_rate
        expr: "SUM(CASE WHEN points > 0 THEN 1.0 ELSE 0 END) / NULLIF(COUNT(resultid), 0)"
        synonyms: [points finish rate, scoring rate]
        desc: "Share of results that earned at least one championship point."
      - id: win_count
        expr: "SUM(CASE WHEN positionorder = 1 THEN 1 ELSE 0 END)"
        synonyms: [race wins, victories, first place finishes]
        desc: "Number of results where the driver finished first in finishing order."
      - id: win_rate
        expr: "SUM(CASE WHEN positionorder = 1 THEN 1.0 ELSE 0 END) / NULLIF(COUNT(resultid), 0)"
        synonyms: [win percentage, winning rate]
        desc: "Share of results that were race wins."
      - id: podium_count
        expr: "SUM(CASE WHEN positionorder <= 3 THEN 1 ELSE 0 END)"
        synonyms: [podiums, top three finishes]
        desc: "Number of results finishing in the top three by finishing order."
      - id: podium_rate
        expr: "SUM(CASE WHEN positionorder <= 3 THEN 1.0 ELSE 0 END) / NULLIF(COUNT(resultid), 0)"
        synonyms: [podium percentage, podium finish rate]
        desc: "Share of results finishing in the top three by finishing order."
      - id: classified_count
        expr: "SUM(CASE WHEN position IS NOT NULL THEN 1 ELSE 0 END)"
        synonyms: [classified results, official finishes]
        desc: "Number of results where an official finishing position was recorded (position is not null)."
      - id: classification_rate
        expr: "SUM(CASE WHEN position IS NOT NULL THEN 1.0 ELSE 0 END) / NULLIF(COUNT(resultid), 0)"
        synonyms: [finish rate, completion rate, reliability rate]
        desc: "Share of results with an official finishing position, the complement of retirements and non-classified outcomes."
      - id: total_laps
        expr: "SUM(laps)"
        synonyms: [laps raced, lap total]
        desc: "Sum of laps completed across all results."
      - id: avg_laps_completed
        expr: "AVG(laps)"
        synonyms: [average laps, laps per start]
        desc: "Mean number of laps completed per result."
      - id: avg_grid_position
        expr: "AVG(grid)"
        synonyms: [average starting position, avg qualifying position, avg grid slot]
        desc: "Mean starting grid position. Zero values are included as recorded in the source."
      - id: avg_finishing_position
        expr: "AVG(position)"
        synonyms: [average finish, mean finishing place]
        desc: "Mean official finishing position for classified results only."
      - id: avg_positions_gained
        expr: "AVG(grid - positionorder)"
        synonyms: [average places gained, net position change, race gain]
        desc: "Mean difference between grid position and finishing order; positive values indicate positions gained over the race."
      - id: avg_race_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [average race duration, average elapsed time]
        desc: "Mean elapsed race time in milliseconds for results where it is recorded."
      - id: avg_fastest_lap_speed_kmh
        expr: "AVG(CAST(NULLIF(fastestlapspeed, '') AS REAL))"
        synonyms: [avg lap speed, average fastest lap speed, mean top lap speed]
        desc: "Mean average speed during the fastest lap, converted from text to numeric, excluding empty values."
      - id: avg_fastest_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(fastestlaptime, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(fastestlaptime, ''), ':', 2) AS REAL))"
        synonyms: [avg best lap, average quickest lap, mean fastest lap]
        desc: "Mean fastest lap time converted from m:ss.SSS text to seconds, excluding empty values."
      - id: avg_fastest_lap_rank
        expr: "AVG(NULLIF(rank, 0))"
        synonyms: [average lap ranking, mean fastest lap position]
        desc: "Mean rank of the driver's fastest lap within the race, excluding results where no ranking was recorded (0)."
    dimensions:
      - id: positionorder
        type: physical
        column: "positionorder"
        column_in_sql: "positionorder"
        synonyms: [finish order, sort position, result order]
        role: MeasureCandidate
      - id: positiontext
        type: physical
        column: "positiontext"
        column_in_sql: "positiontext"
        synonyms: [position label, finish position code, display position]
        role: SliceKey
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [final position, race place, classification]
        role: MeasureCandidate
      - id: grid
        type: physical
        column: "grid"
        column_in_sql: "grid"
        synonyms: [grid slot, starting position, qualifying position]
        role: MeasureCandidate
      - id: position_text
        type: derived
        logic: "positiontext"
        synonyms: [finish code, result text, classification label]
        role: SliceKey
      - id: finishing_order
        type: derived
        logic: "positionorder"
        synonyms: [finish order, sort position, race order]
        role: MeasureCandidate
      - id: official_finishing_position
        type: derived
        logic: "position"
        synonyms: [classified position, final position]
        role: MeasureCandidate
      - id: classification_status
        type: derived
        logic: "CASE WHEN position IS NOT NULL THEN 'Classified' ELSE 'Not Classified' END"
        synonyms: [finish status, DNF flag group]
        role: SliceKey
      - id: podium_flag
        type: derived
        logic: "CASE WHEN positionorder <= 3 THEN 'Podium' ELSE 'Non-Podium' END"
        synonyms: [podium group, podium indicator]
        role: SliceKey
      - id: points_scored_flag
        type: derived
        logic: "CASE WHEN points > 0 THEN 'Points Scored' ELSE 'No Points' END"
        synonyms: [scoring flag, points finish indicator]
        role: SliceKey
      - id: grid_band
        type: derived
        logic: "CASE WHEN grid BETWEEN 1 AND 2 THEN 'Front Row' WHEN grid BETWEEN 3 AND 10 THEN 'Top 10 Start' WHEN grid BETWEEN 11 AND 20 THEN 'Midfield Start' WHEN grid >= 21 THEN 'Back of Grid' ELSE 'Other or Unknown' END"
        synonyms: [starting position band, qualifying band, grid group]
        role: SliceKey
      - id: fastest_lap_rank_band
        type: derived
        logic: "CASE WHEN rank = 0 THEN 'Not Recorded' WHEN rank BETWEEN 1 AND 3 THEN 'Top 3' WHEN rank BETWEEN 4 AND 10 THEN 'Top 10' WHEN rank BETWEEN 11 AND 20 THEN 'Midfield' WHEN rank >= 21 THEN 'Back' END"
        synonyms: [fastest lap group, lap ranking band]
        role: SliceKey
      - id: fastest_lap_number
        type: derived
        logic: "fastestlap"
        synonyms: [best lap number, quickest lap lap]
        role: MeasureCandidate
      - id: status_id
        type: derived
        logic: "statusid"
        synonyms: [result status code, finish status id]
        role: MeasureCandidate
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, pilot id]
        role: MeasureCandidate
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, constructor key]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [grand prix id, event id]
        role: MeasureCandidate
      - id: car_number
        type: derived
        logic: "number"
        synonyms: [race number, car no, driver number]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): Foreign key referencing the constructor (team) that entered the car in this race result.
        observed: 23,657 rows, 0% empty, 207 distinct, range 1 .. 210
      - driverid (bigint): Foreign key referencing the driver who competed in this race result.
        observed: 23,657 rows, 0% empty, 840 distinct, range 1 .. 841
      - fastestlap (bigint): The lap number on which the driver recorded their fastest lap time during the race.
        observed: 23,657 rows, 77.7% empty, 77 distinct, range 2 .. 78
      - fastestlapspeed (text) [unit: km/h]: The average speed, typically in km/h or mph, recorded during the driver's fastest lap, stored as text.
        observed: 23,657 rows, 77.7% empty, 5,045 distinct, range 100.615 .. 91.610, unit km/h
      - fastestlaptime (text) [unit: m:ss.SSS]: The duration of the driver's quickest lap in the race, formatted as text (for example, 1:32.456).
        observed: 23,657 rows, 77.7% empty, 4,955 distinct, range 1:07.411 .. 3:22.300, format time (m:ss or h:mm:ss), unit m:ss.SSS
      - grid (bigint): The grid position from which the driver started the race, based on qualifying performance.
        observed: 23,657 rows, 0% empty, 35 distinct, range 0 .. 34
      - laps (bigint): The total number of laps the driver completed during the race.
        observed: 23,657 rows, 0% empty, 172 distinct, range 0 .. 200
      - milliseconds (bigint) [unit: ms]: The total elapsed race time for the driver in milliseconds, where available.
        observed: 23,657 rows, 74.8% empty, 5,923 distinct, range 1474899 .. 15090540, unit ms
      - number (bigint): The race car number displayed by the driver during this race event.
        observed: 23,657 rows, 0% empty, 128 distinct, range 0 .. 208
      - points (double precision): The number of championship points the driver earned from this race result.
        observed: 23,657 rows, 0% empty, 33 distinct, range 0 .. 50
      - position (bigint): The driver's official finishing position in the race, where null indicates the driver did not finish or was not classified.
        observed: 23,657 rows, 44.5% empty, 33 distinct, range 1 .. 33
      - positionorder (bigint): The numeric finishing order of the driver, used for sorting results including non-finishers.
        observed: 23,657 rows, 0% empty, 39 distinct, range 1 .. 39
      - positiontext (text): The textual representation of the driver's finishing position, including codes for non-finishing outcomes such as R, D, or W.
        observed: 23,657 rows, 0% empty, 39 distinct, range 1 .. W
      - raceid (bigint): Foreign key referencing the race event to which this result belongs.
        observed: 23,657 rows, 0% empty, 970 distinct, range 1 .. 982
      - rank (bigint): The driver's ranking by fastest lap time relative to all other drivers in the same race.
        observed: 23,657 rows, 77.1% empty, 25 distinct, range 0 .. 24
        values: '5' (256) = Fifth-quickest fastest lap in the race; '4' (256) = Fourth-quickest fastest lap in the race; '6' (256) = Sixth-quickest fastest lap in the race; '3' (256) = Third-quickest fastest lap in the race; '2' (256) = Second-quickest fastest lap in the race; '1' (256) = Quickest fastest lap in the race; '9' (255) = Ninth-quickest fastest lap in the race; '7' (255) = Seventh-quickest fastest lap in the race; '10' (255) = Tenth-quickest fastest lap in the race; '12' (255) = Twelfth-quickest fastest lap in the race; '11' (255) = Eleventh-quickest fastest lap in the race; '13' (255) = Thirteenth-quickest fastest lap in the race; '14' (254) = Fourteenth-quickest fastest lap in the race; '8' (254) = Eighth-quickest fastest lap in the race; '15' (254) = Fifteenth-quickest fastest lap in the race; '16' (253) = Sixteenth-quickest fastest lap in the race; '17' (247) = Seventeenth-quickest fastest lap in the race; '18' (242) = Eighteenth-quickest fastest lap in the race; '19' (223) = Nineteenth-quickest fastest lap in the race; '20' (195) = Twentieth-quickest fastest lap in the race; '0' (143) = No fastest-lap ranking recorded, likely no lap time set; '21' (121) = Twenty-first-quickest fastest lap in the race; '22' (90) = Twenty-second-quickest fastest lap in the race; '23' (42) = Twenty-third-quickest fastest lap in the race; '24' (27) = Twenty-fourth-quickest fastest lap in the race
      - resultid (bigint): The unique primary key identifying an individual driver's result record for a single race.
        observed: 23,657 rows, 0% empty, 23,657 distinct, range 1 .. 23661
      - statusid (bigint): Foreign key referencing the status lookup that records how a race result ended, such as finished, retired, or lapped.
        observed: 23,657 rows, 0% empty, 132 distinct, range 1 .. 136
      - time (text) [unit: s]: The finishing time or time gap to the winner for the driver, stored as formatted text.
        observed: 23,657 rows, 74.8% empty, 5,755 distinct, range + 1:06.7 .. 4:04:39.537, unit s
    joins:
      - target_table: constructors
        condition: "LEFT JOIN constructors ON results.constructorid = constructors.constructorid"
        cardinality: many_to_one
      - target_table: status
        condition: "LEFT JOIN status ON results.statusid = status.statusid"
        cardinality: many_to_one
      - target_table: drivers
        condition: "LEFT JOIN drivers ON results.driverid = drivers.driverid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON results.raceid = races.raceid"
        cardinality: many_to_one
  - table_name: pitStops
    name: "Formula 1 Pit Stop Performance Data"
    type: Physical Table
    measures:
      - id: milliseconds
        expr: "SUM(milliseconds)"
        synonyms: [elapsed time in ms, duration in milliseconds, lap time (ms)]
        desc: "The elapsed duration of the event, recorded in milliseconds."
      - id: duration
        expr: "MIN(duration)"
        synonyms: [elapsed time, event length, time taken]
        desc: "The length of the event expressed as a text value, such as a formatted lap or pit stop time (stored as text, so it must be cast before numeric aggregation)."
      - id: total_pit_stops
        expr: "COUNT(*)"
        synonyms: [pit stop count, number of stops, stop events]
        desc: "Count of recorded pit stop events."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, drivers who pitted, unique drivers]
        desc: "Count of unique drivers with at least one recorded pit stop."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, races with stops, unique races]
        desc: "Count of unique races that contain at least one recorded pit stop."
      - id: avg_pit_stop_ms
        expr: "AVG(milliseconds)"
        synonyms: [average stop time ms, mean pit time milliseconds, avg pit duration ms]
        desc: "Mean pit stop duration in milliseconds."
      - id: median_pit_stop_ms
        expr: "PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY milliseconds NULLS LAST)"
        synonyms: [median stop time, typical pit stop time, p50 pit duration]
        desc: "Median pit stop duration in milliseconds, less sensitive to outlier stops than the average."
      - id: avg_pit_stop_seconds
        expr: "AVG(CAST(duration AS REAL))"
        synonyms: [average stop time, mean pit stop seconds, avg pit time]
        desc: "Mean pit stop duration in seconds, computed from the text duration column after casting to numeric."
      - id: fastest_pit_stop_seconds
        expr: "MIN(CAST(duration AS REAL))"
        synonyms: [best pit stop, minimum stop time, quickest stop]
        desc: "Minimum pit stop duration in seconds."
      - id: slowest_pit_stop_seconds
        expr: "MAX(CAST(duration AS REAL))"
        synonyms: [worst pit stop, maximum stop time, longest stop]
        desc: "Maximum pit stop duration in seconds."
      - id: total_pit_stop_seconds
        expr: "SUM(CAST(duration AS REAL))"
        synonyms: [total stationary time, cumulative pit time, sum of stop times]
        desc: "Sum of all pit stop durations in seconds across the selected records."
      - id: avg_stops_per_race
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT raceid), 0)"
        synonyms: [stops per race, pit frequency, average pit stops per race]
        desc: "Average number of recorded pit stops per race."
      - id: avg_pit_stop_lap
        expr: "AVG(lap)"
        synonyms: [average stop lap, mean lap of stop, typical pit lap]
        desc: "Average lap number at which pit stops occur."
    dimensions:
      - id: lap
        type: physical
        column: "lap"
        column_in_sql: "lap"
        synonyms: [lap number, lap count, race lap]
        role: MeasureCandidate
      - id: stop
        type: physical
        column: "stop"
        column_in_sql: "stop"
        synonyms: [stop number, pit stop sequence, pit stop count]
        role: MeasureCandidate
      - id: pit_stop_number
        type: derived
        logic: "stop"
        synonyms: [stop number, stop sequence, nth stop]
        role: MeasureCandidate
      - id: pit_stop_sequence_label
        type: derived
        logic: "CASE stop WHEN 1 THEN 'First Stop' WHEN 2 THEN 'Second Stop' WHEN 3 THEN 'Third Stop' WHEN 4 THEN 'Fourth Stop' WHEN 5 THEN 'Fifth Stop' WHEN 6 THEN 'Sixth Stop' END"
        synonyms: [stop label, ordinal stop, stop name]
        role: SliceKey
      - id: race_lap_phase
        type: derived
        logic: "CASE WHEN lap BETWEEN 1 AND 15 THEN 'Early' WHEN lap BETWEEN 16 AND 45 THEN 'Middle' WHEN lap BETWEEN 46 AND 74 THEN 'Late' END"
        synonyms: [race phase, stop timing window, early middle late stop]
        role: SliceKey
      - id: stop_duration_band
        type: derived
        logic: "CASE WHEN CAST(duration AS REAL) < 20 THEN 'Under 20s' WHEN CAST(duration AS REAL) < 30 THEN '20s to 30s' WHEN CAST(duration AS REAL) < 40 THEN '30s to 40s' WHEN CAST(duration AS REAL) < 50 THEN '40s to 50s' ELSE '50s and over' END"
        synonyms: [stop time band, pit time bracket, duration bucket]
        role: SliceKey
      - id: lap_number
        type: derived
        logic: "lap"
        synonyms: [lap, race lap, stop lap]
        role: MeasureCandidate
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver, driver key, driver identifier]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race, race key, race identifier]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - driverid (bigint): The unique system identifier for the driver associated with the record.
        observed: 6,070 rows, 0% empty, 54 distinct, range 1 .. 841
      - duration (text) [unit: seconds]: The length of the event expressed as a text value, such as a formatted lap or pit stop time (stored as text, so it must be cast before numeric aggregation).
        observed: 6,070 rows, 0% empty, 4,713 distinct, range 12.897 .. 59.555, unit seconds
      - lap (bigint): The sequential lap number within a race in which the event occurred.
        observed: 6,070 rows, 0% empty, 73 distinct, range 1 .. 74
      - milliseconds (bigint) [unit: ms]: The elapsed duration of the event, recorded in milliseconds.
        observed: 6,070 rows, 0% empty, 4,713 distinct, range 12897 .. 2011266, unit ms
      - raceid (bigint): The unique system identifier for the race in which the event occurred.
        observed: 6,070 rows, 0% empty, 131 distinct, range 841 .. 982
      - stop (bigint): The sequential number of the pit stop for a driver during a given race.
        observed: 6,070 rows, 0% empty, 6 distinct, range 1 .. 6
        values: '1' (2,680) = First pit stop made by the driver in the race; '2' (2,097) = Second pit stop made by the driver in the race; '3' (966) = Third pit stop made by the driver in the race; '4' (251) = Fourth pit stop made by the driver in the race; '5' (63) = Fifth pit stop made by the driver in the race; '6' (13) = Sixth pit stop made by the driver in the race
      - time (text): The time-of-day or clock timestamp at which the event was recorded, stored as text.
        observed: 6,070 rows, 0% empty, 4,872 distinct
    joins:
      - target_table: drivers
        condition: "LEFT JOIN drivers ON pitstops.driverid = drivers.driverid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON pitstops.raceid = races.raceid"
        cardinality: many_to_one
  - table_name: seasons
    name: "Formula 1 Season History"
    type: Physical Table
    measures:
      - id: total_seasons
        expr: "COUNT(*)"
        synonyms: [season count, number of seasons, championship years]
        desc: "Count of season records in the table, one per Formula 1 championship year."
      - id: distinct_season_years
        expr: "COUNT(DISTINCT year)"
        synonyms: [unique years, distinct years covered]
        desc: "Count of unique calendar years that have a season record."
      - id: first_season_year
        expr: "MIN(year)"
        synonyms: [earliest season, start year, minimum year]
        desc: "Earliest championship year in the selected data."
      - id: latest_season_year
        expr: "MAX(year)"
        synonyms: [most recent season, end year, maximum year]
        desc: "Most recent championship year in the selected data."
      - id: season_span_years
        expr: "MAX(year) - MIN(year) + 1"
        synonyms: [years covered, time span, era length]
        desc: "Number of calendar years from the first to the latest season, inclusive."
      - id: https_url_seasons
        expr: "SUM(CASE WHEN url LIKE 'https://%' THEN 1 ELSE 0 END)"
        synonyms: [secure URL seasons, HTTPS season count]
        desc: "Count of season records whose URL uses the HTTPS scheme."
      - id: https_url_share
        expr: "SUM(CASE WHEN url LIKE 'https://%' THEN 1 ELSE 0 END) * 1.0 / COUNT(*)"
        synonyms: [HTTPS percentage, secure URL ratio]
        desc: "Proportion of season records whose URL uses HTTPS, between 0 and 1."
    dimensions:
      - id: season_year
        type: derived
        logic: "year"
        synonyms: [year, championship year, season]
        role: MeasureCandidate
      - id: season_decade
        type: derived
        logic: "FLOOR(year / 10) * 10"
        synonyms: [decade, decade start]
        role: MeasureCandidate
      - id: season_era
        type: derived
        logic: "CASE WHEN year BETWEEN 1950 AND 1959 THEN '1950-1959' WHEN year BETWEEN 1960 AND 1969 THEN '1960-1969' WHEN year BETWEEN 1970 AND 1979 THEN '1970-1979' WHEN year BETWEEN 1980 AND 1989 THEN '1980-1989' WHEN year BETWEEN 1990 AND 1999 THEN '1990-1999' WHEN year BETWEEN 2000 AND 2009 THEN '2000-2009' WHEN year BETWEEN 2010 AND 2017 THEN '2010-2017' END"
        synonyms: [era, decade bucket, period]
        role: SliceKey
      - id: url_protocol
        type: derived
        logic: "CASE WHEN url LIKE 'https://%' THEN 'HTTPS' WHEN url LIKE 'http://%' THEN 'HTTP' ELSE 'Other' END"
        synonyms: [URL scheme, web protocol, link type]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - url (text): The web address (Uniform Resource Locator) associated with the record.
        observed: 68 rows, 0% empty, 68 distinct, range http://en.wikipedia.org/wiki/1950_Formula_One_season .. https://en.wikipedia.org/wiki/2017_Formula_One_season
      - year (bigint): The calendar year to which the record belongs.
        observed: 68 rows, 0% empty, 68 distinct, range 1950 .. 2017
    joins:
      - target_table: races
        condition: "LEFT JOIN races ON seasons.year = races.year"
        cardinality: many_to_one
  - table_name: qualifying
    name: "Formula 1 Qualifying Session Results"
    type: Physical Table
    measures:
      - id: q3
        expr: "MIN(q3)"
        synonyms: [Q3 time, third qualifying lap, final qualifying lap time]
        desc: "The driver's fastest lap time in the third and final qualifying session (Q3), stored as text in minutes:seconds.milliseconds format."
      - id: q2
        expr: "MIN(q2)"
        synonyms: [Q2 time, second qualifying lap, mid-qualifying lap time]
        desc: "The driver's fastest lap time in the second qualifying session (Q2), stored as text in minutes:seconds.milliseconds format."
      - id: q1
        expr: "MIN(q1)"
        synonyms: [Q1 time, first qualifying lap, opening qualifying lap time]
        desc: "The driver's fastest lap time in the first qualifying session (Q1), stored as text in minutes:seconds.milliseconds format."
      - id: total_qualifying_entries
        expr: "COUNT(qualifyid)"
        synonyms: [qualifying results, number of qualifying entries, grid entries]
        desc: "Count of qualifying result records (one per driver per race weekend)."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, unique drivers, number of drivers]
        desc: "Number of unique drivers who took part in qualifying."
      - id: distinct_constructors
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, unique teams, number of constructors]
        desc: "Number of unique constructors (teams) that entered qualifying."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of grands prix, events with qualifying]
        desc: "Number of unique race events with qualifying results."
      - id: pole_position_count
        expr: "COUNT(CASE WHEN position = 1 THEN qualifyid END)"
        synonyms: [poles, pole positions, number of poles]
        desc: "Number of qualifying entries that finished in position 1 (pole position)."
      - id: average_grid_position
        expr: "AVG(position)"
        synonyms: [average qualifying position, mean grid position, avg quali position]
        desc: "Average qualifying finishing position, where lower values indicate faster qualifying performance."
      - id: q1_entries
        expr: "COUNT(NULLIF(q1, ''))"
        synonyms: [Q1 participants, drivers setting a Q1 time]
        desc: "Number of entries that recorded a Q1 lap time."
      - id: q2_entries
        expr: "COUNT(NULLIF(q2, ''))"
        synonyms: [Q2 participants, drivers reaching Q2]
        desc: "Number of entries that recorded a Q2 lap time, meaning they progressed past Q1."
      - id: q3_entries
        expr: "COUNT(NULLIF(q3, ''))"
        synonyms: [Q3 participants, drivers reaching Q3, top 10 qualifiers]
        desc: "Number of entries that recorded a Q3 lap time, meaning they progressed to the final qualifying session."
      - id: q2_advancement_rate
        expr: "COUNT(NULLIF(q2, '')) * 1.0 / NULLIF(COUNT(qualifyid), 0)"
        synonyms: [Q1 to Q2 progression rate, Q2 reach rate]
        desc: "Share of qualifying entries that progressed to Q2."
      - id: q3_participation_rate
        expr: "COUNT(NULLIF(q3, '')) * 1.0 / NULLIF(COUNT(qualifyid), 0)"
        synonyms: [Q3 reach rate, top 10 rate, Q3 progression rate]
        desc: "Share of qualifying entries that progressed to Q3."
      - id: average_q1_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q1, ''), ':', 1) AS INTEGER) * 60 + CAST(SPLIT_PART(NULLIF(q1, ''), ':', 2) AS REAL))"
        synonyms: [mean Q1 time, average Q1 seconds]
        desc: "Average Q1 lap time converted from m:ss.mmm text to seconds, excluding empty values."
      - id: average_q2_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q2, ''), ':', 1) AS INTEGER) * 60 + CAST(SPLIT_PART(NULLIF(q2, ''), ':', 2) AS REAL))"
        synonyms: [mean Q2 time, average Q2 seconds]
        desc: "Average Q2 lap time converted from m:ss.mmm text to seconds, excluding empty values."
      - id: average_q3_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS INTEGER) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL))"
        synonyms: [mean Q3 time, average Q3 seconds]
        desc: "Average Q3 lap time converted from m:ss.mmm text to seconds, excluding empty values."
      - id: fastest_q3_seconds
        expr: "MIN(CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS INTEGER) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL))"
        synonyms: [best Q3 time, quickest Q3 lap, fastest final qualifying lap]
        desc: "Quickest Q3 lap time in the selected rows, converted to seconds."
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [grid position, qualifying rank, placing]
        role: MeasureCandidate
      - id: qualifying_round_reached
        type: derived
        logic: "CASE WHEN NULLIF(q3, '') IS NOT NULL THEN 'Q3' WHEN NULLIF(q2, '') IS NOT NULL THEN 'Q2' WHEN NULLIF(q1, '') IS NOT NULL THEN 'Q1' ELSE 'No Time' END"
        synonyms: [session reached, elimination round, qualifying stage, progression stage]
        role: SliceKey
      - id: reached_q3_flag
        type: derived
        logic: "CASE WHEN NULLIF(q3, '') IS NOT NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [Q3 flag, top 10 flag, made Q3]
        role: SliceKey
      - id: grid_position_group
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Pole' WHEN position BETWEEN 2 AND 3 THEN 'Front Row (2-3)' WHEN position BETWEEN 4 AND 10 THEN 'Positions 4-10' WHEN position BETWEEN 11 AND 15 THEN 'Positions 11-15' WHEN position BETWEEN 16 AND 20 THEN 'Positions 16-20' ELSE 'Positions 21-28' END"
        synonyms: [grid band, qualifying position band, starting grid group]
        role: SliceKey
      - id: qualifying_position
        type: derived
        logic: "position"
        synonyms: [grid position, starting position, quali position]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [event id, grand prix id]
        role: MeasureCandidate
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, pilot id]
        role: MeasureCandidate
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, constructor key]
        role: MeasureCandidate
      - id: race_car_number
        type: derived
        logic: "number"
        synonyms: [race number, car number, driver number]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): The unique identifier of the constructor (team) that entered the car in the qualifying session.
        observed: 7,397 rows, 0% empty, 41 distinct, range 1 .. 210
      - driverid (bigint): The unique internal identifier of the driver who participated in the qualifying session.
        observed: 7,397 rows, 0% empty, 151 distinct, range 1 .. 841
      - number (bigint): The race number assigned to the car used by the driver during the qualifying session.
        observed: 7,397 rows, 0% empty, 48 distinct, range 0 .. 99
      - position (bigint): The finishing position of the driver in the qualifying session, where 1 is the fastest.
        observed: 7,397 rows, 0% empty, 28 distinct, range 1 .. 28
        values: '8' (339) = Eighth-fastest qualifier in the session; '10' (339) = Tenth-fastest qualifier in the session; '9' (339) = Ninth-fastest qualifier in the session; '7' (339) = Seventh-fastest qualifier in the session; '15' (339) = Fifteenth-fastest qualifier in the session; '6' (339) = Sixth-fastest qualifier in the session; '3' (339) = Third-fastest qualifier in the session; '17' (339) = Seventeenth-fastest qualifier in the session; '13' (339) = Thirteenth-fastest qualifier in the session; '1' (339) = Fastest qualifier, pole position on the starting grid; '5' (339) = Fifth-fastest qualifier in the session; '18' (339) = Eighteenth-fastest qualifier in the session; '2' (339) = Second-fastest qualifier in the session; '16' (339) = Sixteenth-fastest qualifier in the session; '11' (339) = Eleventh-fastest qualifier in the session; '4' (339) = Fourth-fastest qualifier in the session; '12' (339) = Twelfth-fastest qualifier in the session; '14' (339) = Fourteenth-fastest qualifier in the session; '19' (333) = Nineteenth-fastest qualifier in the session; '20' (328) = Twentieth-fastest qualifier in the session; '21' (214) = Twenty-first-fastest qualifier in the session; '22' (206) = Twenty-second-fastest qualifier in the session; '23' (90) = Twenty-third-fastest qualifier in the session; '24' (82) = Twenty-fourth-fastest qualifier in the session; '26' (20) = Twenty-sixth-fastest qualifier in the session; '25' (20) = Twenty-fifth-fastest qualifier in the session; '27' (1) = Twenty-seventh-fastest qualifier in the session; '28' (1) = Twenty-eighth-fastest qualifier in the session
      - q1 (text) [unit: s]: The driver's fastest lap time in the first qualifying session (Q1), stored as text in minutes:seconds.milliseconds format.
        observed: 7,397 rows, 1.6% empty, 6,635 distinct, range 16:42.640 .. 2:33.885, format time (m:ss or h:mm:ss), unit s
      - q2 (text) [unit: s]: The driver's fastest lap time in the second qualifying session (Q2), stored as text in minutes:seconds.milliseconds format.
        observed: 7,397 rows, 51.5% empty, 3,403 distinct, range  .. 2:12.470, unit s
      - q3 (text) [unit: s]: The driver's fastest lap time in the third and final qualifying session (Q3), stored as text in minutes:seconds.milliseconds format.
        observed: 7,397 rows, 71% empty, 2,066 distinct, range  .. 2:09.776, unit s
      - qualifyid (bigint): The unique identifier for a single qualifying result record.
        observed: 7,397 rows, 0% empty, 7,397 distinct, range 1 .. 7419
      - raceid (bigint): The unique identifier of the race event to which the qualifying session belongs.
        observed: 7,397 rows, 0% empty, 339 distinct, range 1 .. 982
    joins:
      - target_table: constructors
        condition: "LEFT JOIN constructors ON qualifying.constructorid = constructors.constructorid"
        cardinality: many_to_one
      - target_table: drivers
        condition: "LEFT JOIN drivers ON qualifying.driverid = drivers.driverid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON qualifying.raceid = races.raceid"
        cardinality: many_to_one
  - table_name: status
    name: "Race Finish Status Reference"
    type: Physical Table
    measures:
      - id: status_record_count
        expr: "COUNT(statusid)"
        synonyms: [number of statuses, status count, total outcomes]
        desc: "Counts the number of status reference records (one row per status outcome)."
      - id: distinct_status_count
        expr: "COUNT(DISTINCT status)"
        synonyms: [unique statuses, distinct outcome labels, status description count]
        desc: "Counts the number of unique status description values."
      - id: lapped_finish_status_count
        expr: "COUNT(CASE WHEN status LIKE '+%Lap%' THEN statusid END)"
        synonyms: [lapped finishes, laps down count, lapped status count]
        desc: "Counts status records that represent a lapped finish, identified by descriptions beginning with a plus sign and containing 'Lap' (for example, '+1 Lap')."
      - id: lapped_finish_status_share
        expr: "COUNT(CASE WHEN status LIKE '+%Lap%' THEN statusid END) * 1.0 / NULLIF(COUNT(statusid), 0)"
        synonyms: [lapped finish percentage, share of lapped outcomes, laps down rate]
        desc: "Share of status records that are lapped finishes, calculated as lapped finish status records divided by all status records."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, current status, record status]
        role: SliceKey
      - id: status_description
        type: derived
        logic: "status"
        synonyms: [status, finish status, race outcome, result status, finishing outcome]
        role: SliceKey
      - id: status_id
        type: derived
        logic: "statusid"
        synonyms: [status key, status code, outcome ID]
        role: MeasureCandidate
      - id: is_lapped_finish
        type: derived
        logic: "CASE WHEN status LIKE '+%Lap%' THEN 'Lapped Finish' ELSE 'Other Outcome' END"
        synonyms: [lapped flag, laps down indicator, lapped category]
        role: SliceKey
      - id: status_id_range_group
        type: derived
        logic: "CASE WHEN statusid BETWEEN 1 AND 34 THEN '1-34' WHEN statusid BETWEEN 35 AND 68 THEN '35-68' WHEN statusid BETWEEN 69 AND 102 THEN '69-102' WHEN statusid BETWEEN 103 AND 136 THEN '103-136' END"
        synonyms: [status ID band, status code range, ID bucket]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - status (text): The current lifecycle or processing state of the record, such as active, pending, or closed.
        observed: 134 rows, 0% empty, 134 distinct, range +1 Lap .. Withdrew
      - statusid (bigint): The unique numeric identifier that references a specific status value.
        observed: 134 rows, 0% empty, 134 distinct, range 1 .. 136
    joins:
      - target_table: results
        condition: "LEFT JOIN results ON status.statusid = results.statusid"
        cardinality: many_to_one
