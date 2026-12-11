semantic_models:
  - table_name: constructorResults
    name: "Constructor Race Points Results"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint): constructor Id (confirmed by a person)
        observed: 11,082 rows, 0% empty, 172 distinct, range 1 .. 210
      - constructorresultsid (bigint): constructor Results Id (confirmed by a person)
        observed: 11,082 rows, 0% empty, 11,082 distinct, range 1 .. 15579
      - points (double precision): points (confirmed by a person)
        observed: 11,082 rows, 0% empty, 45 distinct, range 0 .. 66
      - raceid (bigint): race Id (confirmed by a person)
        observed: 11,082 rows, 0% empty, 907 distinct, range 1 .. 982
      - status (text): status (confirmed by a person)
        observed: 11,082 rows, 99.8% empty, 1 distinct, range D .. D
        values: 'D' (17) = Disqualified from the race
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [finish status, race outcome, result status]
        role: SliceKey
      - id: race_status
        type: derived
        logic: "COALESCE(status, 'Unspecified')"
        synonyms: [finishing status, result status, entry status]
        role: SliceKey
      - id: disqualification_flag
        type: derived
        logic: "CASE WHEN status = 'D' THEN 'Disqualified' ELSE 'Not Disqualified' END"
        synonyms: [DSQ flag, disqualified status, was disqualified]
        role: SliceKey
      - id: points_scoring_flag
        type: derived
        logic: "CASE WHEN points > 0 THEN 'Scored Points' ELSE 'No Points' END"
        synonyms: [scored points, points finish flag, points earned indicator]
        role: SliceKey
      - id: points_band
        type: derived
        logic: "CASE WHEN points = 0 THEN '0 Points' WHEN points BETWEEN 1 AND 10 THEN '1-10 Points' WHEN points BETWEEN 11 AND 25 THEN '11-25 Points' WHEN points BETWEEN 26 AND 66 THEN '26-66 Points' ELSE 'Unknown' END"
        synonyms: [points range, points bucket, points tier]
        role: SliceKey
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, constructor key, team identifier]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [grand prix id, event id, race key]
        role: MeasureCandidate
    measures:
      - id: points
        expr: "SUM(points)"
        synonyms: [championship points, score, points earned]
        desc: "The championship points awarded to a constructor or driver for a race result."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [total championship points, points total, sum of points, constructor points]
        desc: "Sum of championship points awarded to constructors across all recorded race results."
      - id: average_points_per_result
        expr: "AVG(points)"
        synonyms: [mean points, avg points per entry, points per race result]
        desc: "Average championship points per constructor race result record."
      - id: max_points_single_result
        expr: "MAX(points)"
        synonyms: [best single race points, peak points, highest points scored]
        desc: "Highest number of points awarded to a constructor in one race result record."
      - id: constructor_result_count
        expr: "COUNT(constructorresultsid)"
        synonyms: [result records, number of constructor results, entry count]
        desc: "Number of constructor race result records."
      - id: points_scoring_result_count
        expr: "COUNT(CASE WHEN points > 0 THEN constructorresultsid END)"
        synonyms: [scoring results, results with points, points finishes]
        desc: "Number of constructor race results that earned at least one point."
      - id: points_scoring_rate
        expr: "COUNT(CASE WHEN points > 0 THEN constructorresultsid END) * 1.0 / NULLIF(COUNT(constructorresultsid), 0)"
        synonyms: [scoring percentage, points finish rate, percent of results scoring]
        desc: "Share of constructor race results that earned at least one point."
      - id: distinct_constructor_count
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [number of teams, unique constructors, team count]
        desc: "Number of unique constructors (teams) with at least one result record."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [races covered, unique races, number of grands prix]
        desc: "Number of unique races represented in the constructor results."
      - id: disqualified_result_count
        expr: "COUNT(CASE WHEN status = 'D' THEN constructorresultsid END)"
        synonyms: [DSQ count, disqualifications, disqualified entries]
        desc: "Number of constructor race results with status 'D', meaning disqualified from the race."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint): constructor Id; the unique identification number identifying constructors (confirmed by a person)
        observed: 208 rows, 0% empty, 208 distinct, range 1 .. 210
      - constructorref (text): Constructor Reference name (confirmed by a person)
        observed: 208 rows, 0% empty, 208 distinct, range adams .. zakspeed
      - name (text): full name of the constructor (confirmed by a person)
        observed: 208 rows, 0% empty, 208 distinct, range AFM .. Zakspeed
      - nationality (text): nationality of the constructor (confirmed by a person)
        observed: 208 rows, 0% empty, 24 distinct, range American .. Swiss
        values: 'British' (85) = Constructor registered in the United Kingdom; 'American' (39) = Constructor registered in the United States; 'Italian' (29) = Constructor registered in Italy; 'French' (12) = Constructor registered in France; 'German' (10) = Constructor registered in Germany; 'Japanese' (5) = Constructor registered in Japan; 'Swiss' (4) = Constructor registered in Switzerland; 'Dutch' (3) = Constructor registered in the Netherlands; 'South African' (3) = Constructor registered in South Africa; 'Russian' (2) = Constructor registered in Russia; 'Canadian' (2) = Constructor registered in Canada; 'Malaysian' (2) = Constructor registered in Malaysia; 'Brazilian' (1) = Constructor registered in Brazil; 'Belgium' (1) = Constructor registered in Belgium (label lacks '-n'); 'Irish' (1) = Constructor registered in Ireland; 'Spanish' (1) = Constructor registered in Spain; 'Mexican' (1) = Constructor registered in Mexico; 'Rhodesian' (1) = Constructor from former Rhodesia, now Zimbabwe; 'Hong Kong' (1) = Constructor registered in Hong Kong; 'Austrian' (1) = Constructor registered in Austria; 'East German' (1) = Constructor from former East Germany (GDR); 'New Zealand' (1) = Constructor registered in New Zealand; 'Australian' (1) = Constructor registered in Australia; 'Indian' (1) = Constructor registered in India
      - url (text): the introduction website of the constructor. Values: commonsense evidence: How to find out the detailed introduction of the constructor: through its url (confirmed by a person)
        observed: 208 rows, 0% empty, 171 distinct, range http://en.wikipedia.org/wiki/A.J._Watson .. http://en.wikipedia.org/wiki/Zakspeed
    dimensions:
      - id: nationality
        type: physical
        column: "nationality"
        column_in_sql: "nationality"
        synonyms: [country of origin, home country, constructor nationality]
        role: SliceKey
      - id: name
        type: physical
        column: "name"
        column_in_sql: "name"
        synonyms: [team name, constructor name, company name]
        role: SliceKey
      - id: nationality_group
        type: derived
        logic: "CASE WHEN nationality = 'British' THEN 'British' WHEN nationality = 'American' THEN 'American' WHEN nationality = 'Italian' THEN 'Italian' ELSE 'Other' END"
        synonyms: [country group, major nationality bucket]
        role: SliceKey
      - id: constructor_name
        type: derived
        logic: "name"
        synonyms: [team name, constructor, team]
        role: SliceKey
      - id: constructor_ref
        type: derived
        logic: "constructorref"
        synonyms: [constructor code, team slug, constructor slug]
        role: SliceKey
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [constructor key, team id]
        role: MeasureCandidate
      - id: name_initial
        type: derived
        logic: "UPPER(LEFT(name, 1))"
        synonyms: [alphabetical group, name letter]
        role: SliceKey
    measures:
      - id: constructor_count
        expr: "COUNT(constructorid)"
        synonyms: [number of constructors, team count, total teams]
        desc: "Number of constructor records in the directory."
      - id: nationality_count
        expr: "COUNT(DISTINCT nationality)"
        synonyms: [distinct nationalities, countries represented]
        desc: "Number of distinct nationalities represented among constructors."
      - id: british_constructor_count
        expr: "COUNT(CASE WHEN nationality = 'British' THEN constructorid END)"
        synonyms: [UK constructors, British teams]
        desc: "Number of constructors whose nationality is British."
      - id: non_british_constructor_share
        expr: "CAST(COUNT(CASE WHEN nationality <> 'British' THEN constructorid END) AS REAL) / NULLIF(COUNT(constructorid), 0)"
        synonyms: [international constructor share, share of non-UK teams]
        desc: "Proportion of constructors whose nationality is not British."
      - id: distinct_reference_page_count
        expr: "COUNT(DISTINCT url)"
        synonyms: [unique Wikipedia pages, distinct URLs]
        desc: "Number of distinct reference page URLs associated with constructors."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint): constructor id; id number identifying which id (confirmed by a person)
        observed: 11,836 rows, 0% empty, 156 distinct, range 1 .. 210
      - constructorstandingsid (bigint): constructor Standings Id; unique identification of the constructor standing records (confirmed by a person)
        observed: 11,836 rows, 0% empty, 11,836 distinct, range 1 .. 26872
      - points (double precision): how many points acquired in each race (confirmed by a person)
        observed: 11,836 rows, 0% empty, 436 distinct, range 0 .. 765
      - position (bigint): position or track of circuits (confirmed by a person)
        observed: 11,836 rows, 0% empty, 22 distinct, range 1 .. 22
        values: '1' (906) = Championship rank: first place; '2' (906) = Championship rank: second place; '3' (906) = Championship rank: third place; '4' (905) = Championship rank: fourth place; '5' (905) = Championship rank: fifth place; '6' (905) = Championship rank: sixth place; '7' (901) = Championship rank: seventh place; '8' (889) = Championship rank: eighth place; '9' (875) = Championship rank: ninth place; '10' (839) = Championship rank: tenth place; '11' (723) = Championship rank: eleventh place; '12' (497) = Championship rank: twelfth place; '13' (389) = Championship rank: thirteenth place; '14' (333) = Championship rank: fourteenth place; '15' (300) = Championship rank: fifteenth place; '16' (227) = Championship rank: sixteenth place; '17' (179) = Championship rank: seventeenth place; '18' (124) = Championship rank: eighteenth place; '19' (94) = Championship rank: nineteenth place; '20' (29) = Championship rank: twentieth place; '21' (3) = Championship rank: twenty-first place; '22' (1) = Championship rank: twenty-second place
      - positiontext (text): position text. Values: same with position, not quite useful (confirmed by a person)
        observed: 11,836 rows, 0% empty, 23 distinct, range 1 .. E
        values: '3' (906) = Championship standing: third place; '1' (906) = Championship standing: first place; '2' (906) = Championship standing: second place; '5' (905) = Championship standing: fifth place; '4' (905) = Championship standing: fourth place; '6' (905) = Championship standing: sixth place; '7' (901) = Championship standing: seventh place; '8' (889) = Championship standing: eighth place; '9' (875) = Championship standing: ninth place; '10' (839) = Championship standing: tenth place; '11' (706) = Championship standing: eleventh place; '12' (497) = Championship standing: twelfth place; '13' (389) = Championship standing: thirteenth place; '14' (333) = Championship standing: fourteenth place; '15' (300) = Championship standing: fifteenth place; '16' (227) = Championship standing: sixteenth place; '17' (179) = Championship standing: seventeenth place; '18' (124) = Championship standing: eighteenth place; '19' (94) = Championship standing: nineteenth place; '20' (29) = Championship standing: twentieth place; 'E' (17) = Excluded from championship standings; '21' (3) = Championship standing: twenty-first place; '22' (1) = Championship standing: twenty-second place
      - raceid (bigint): race id; id number identifying which races (confirmed by a person)
        observed: 11,836 rows, 0% empty, 906 distinct, range 1 .. 982
      - wins (bigint): wins (confirmed by a person)
        observed: 11,836 rows, 0% empty, 20 distinct, range 0 .. 19
        values: '0' (9,272) = No race victories recorded at this point in the season; '1' (1,019) = One cumulative race victory at this point; '2' (484) = Two cumulative race victories at this point; '3' (330) = Three cumulative race victories at this point; '4' (207) = Four cumulative race victories at this point; '5' (153) = Five cumulative race victories at this point; '6' (123) = Six cumulative race victories at this point; '7' (82) = Seven cumulative race victories at this point; '8' (56) = Eight cumulative race victories at this point; '9' (32) = Nine cumulative race victories at this point; '10' (26) = Ten cumulative race victories at this point; '11' (14) = Eleven cumulative race victories at this point; '12' (11) = Twelve cumulative race victories at this point; '13' (7) = Thirteen cumulative race victories at this point; '14' (7) = Fourteen cumulative race victories at this point; '15' (7) = Fifteen cumulative race victories at this point; '16' (3) = Sixteen cumulative race victories at this point; '17' (1) = Seventeen cumulative race victories at this point; '18' (1) = Eighteen cumulative race victories at this point; '19' (1) = Nineteen cumulative race victories at this point
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [rank, standing, championship place]
        role: MeasureCandidate
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, constructor key]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race key, event id, grand prix id]
        role: MeasureCandidate
      - id: championship_position
        type: derived
        logic: "position"
        synonyms: [standing rank, league position, championship rank]
        role: MeasureCandidate
      - id: position_text_status
        type: derived
        logic: "positiontext"
        synonyms: [standing text, position label, position code]
        role: SliceKey
      - id: standing_status_group
        type: derived
        logic: "CASE WHEN positiontext = 'E' THEN 'Excluded' ELSE 'Ranked' END"
        synonyms: [ranked or excluded, standing eligibility]
        role: SliceKey
      - id: position_tier
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Leader' WHEN position <= 3 THEN 'Top 3' WHEN position <= 10 THEN 'Positions 4-10' ELSE 'Positions 11+' END"
        synonyms: [rank tier, standing band, position group]
        role: SliceKey
      - id: wins_band
        type: derived
        logic: "CASE WHEN wins = 0 THEN '0 Wins' WHEN wins <= 2 THEN '1-2 Wins' WHEN wins <= 5 THEN '3-5 Wins' WHEN wins <= 10 THEN '6-10 Wins' ELSE '11+ Wins' END"
        synonyms: [win bucket, win range, wins category]
        role: SliceKey
      - id: has_race_win
        type: derived
        logic: "CASE WHEN wins > 0 THEN 'Yes' ELSE 'No' END"
        synonyms: [has won, winner flag, any wins]
        role: SliceKey
      - id: points_band
        type: derived
        logic: "CASE WHEN points < 100 THEN '0-99 Points' WHEN points < 300 THEN '100-299 Points' WHEN points < 500 THEN '300-499 Points' ELSE '500+ Points' END"
        synonyms: [points bucket, points range, points category]
        role: SliceKey
    measures:
      - id: wins
        expr: "SUM(wins)"
        synonyms: [race wins, victories, first-place finishes]
        desc: "The cumulative number of race wins recorded for a constructor in its standings as of a given race."
      - id: points
        expr: "SUM(points)"
        synonyms: [championship points, score, total points]
        desc: "The cumulative championship points earned by a constructor in its standings as of a given race."
      - id: standings_record_count
        expr: "COUNT(constructorstandingsid)"
        synonyms: [standings rows, constructor standings count, record count]
        desc: "Number of constructor standings records (one team's standing after one race)."
      - id: distinct_constructor_count
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, number of teams, unique constructors]
        desc: "Number of unique constructors (teams) that appear in the standings."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of races, unique races]
        desc: "Number of unique races covered by the standings."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [avg points, mean points, average championship points]
        desc: "Average cumulative championship points across standings records."
      - id: max_points
        expr: "MAX(points)"
        synonyms: [highest points, maximum points, season points total]
        desc: "Highest cumulative championship points value observed; represents the season-end total when filtered to the last race of a season."
      - id: max_wins
        expr: "MAX(wins)"
        synonyms: [highest wins, maximum wins, season wins total]
        desc: "Highest cumulative race win count observed; represents the season-end win total when filtered to the last race of a season."
      - id: average_wins
        expr: "AVG(wins)"
        synonyms: [avg wins, mean wins]
        desc: "Average cumulative race wins across standings records."
      - id: average_championship_position
        expr: "AVG(position)"
        synonyms: [avg position, mean rank, average rank]
        desc: "Average numeric championship rank across standings records; lower values indicate stronger standing."
      - id: leader_standings_count
        expr: "COUNT(CASE WHEN position = 1 THEN constructorstandingsid END)"
        synonyms: [first place count, leader count, times in P1]
        desc: "Number of standings records where the constructor held first place."
      - id: podium_standings_count
        expr: "COUNT(CASE WHEN position <= 3 THEN constructorstandingsid END)"
        synonyms: [top three count, podium count, top 3 standings]
        desc: "Number of standings records where the constructor ranked in the top three."
      - id: excluded_standings_count
        expr: "COUNT(CASE WHEN positiontext = 'E' THEN constructorstandingsid END)"
        synonyms: [excluded count, disqualified standings, E status count]
        desc: "Number of standings records where the constructor was excluded from championship standings (position text code E)."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - code (text): abbreviated code for drivers. Values: if "null" or empty, it means it doesn't have code (confirmed by a person)
        observed: 840 rows, 90.1% empty, 80 distinct, range ALB .. ZON
      - dob (text): date of birth (confirmed by a person)
        observed: 840 rows, 0.1% empty, 821 distinct
      - driverid (bigint): driver ID; the unique identification number identifying each driver (confirmed by a person)
        observed: 840 rows, 0% empty, 840 distinct, range 1 .. 841
      - driverref (text): driver reference name (confirmed by a person)
        observed: 840 rows, 0% empty, 840 distinct, range Cannoc .. zunino
      - forename (text): forename (confirmed by a person)
        observed: 840 rows, 0% empty, 465 distinct
      - nationality (text): nationality of drivers (confirmed by a person)
        observed: 840 rows, 0% empty, 41 distinct
      - number (bigint): number (confirmed by a person)
        observed: 840 rows, 95.7% empty, 36 distinct, range 2 .. 99
      - surname (text): surname (confirmed by a person)
        observed: 840 rows, 0% empty, 784 distinct
      - url (text): the introduction website of the drivers (confirmed by a person)
        observed: 840 rows, 0% empty, 840 distinct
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - driverid (bigint): id number identifying which drivers (confirmed by a person)
        observed: 31,578 rows, 0% empty, 833 distinct, range 1 .. 841
      - driverstandingsid (bigint): driver Standings Id; the unique identification number identifying driver standing records (confirmed by a person)
        observed: 31,578 rows, 0% empty, 31,578 distinct, range 1 .. 68460
      - points (double precision): how many points acquired in each race (confirmed by a person)
        observed: 31,578 rows, 0% empty, 337 distinct, range 0 .. 397
      - position (bigint): position or track of circuits (confirmed by a person)
        observed: 31,578 rows, 0% empty, 108 distinct, range 1 .. 108
      - positiontext (text): position text. Values: same with position, not quite useful (confirmed by a person)
        observed: 31,578 rows, 0% empty, 109 distinct, range 1 .. D
      - raceid (bigint): constructor Reference name; id number identifying which races (confirmed by a person)
        observed: 31,578 rows, 0% empty, 970 distinct, range 1 .. 982
      - wins (bigint): wins (confirmed by a person)
        observed: 31,578 rows, 0% empty, 14 distinct, range 0 .. 13
        values: '0' (27,946) = No race victories recorded up to this standings snapshot.; '1' (1,898) = One cumulative race victory up to this snapshot.; '2' (744) = Two cumulative race victories up to this snapshot.; '3' (382) = Three cumulative race victories up to this snapshot.; '4' (223) = Four cumulative race victories up to this snapshot.; '5' (145) = Five cumulative race victories up to this snapshot.; '6' (116) = Six cumulative race victories up to this snapshot.; '7' (50) = Seven cumulative race victories up to this snapshot.; '8' (25) = Eight cumulative race victories up to this snapshot.; '9' (21) = Nine cumulative race victories up to this snapshot.; '10' (13) = Ten cumulative race victories up to this snapshot.; '11' (7) = Eleven cumulative race victories up to this snapshot.; '12' (5) = Twelve cumulative race victories up to this snapshot.; '13' (3) = Thirteen cumulative race victories up to this snapshot.
    dimensions:
      - id: positiontext
        type: physical
        column: "positiontext"
        column_in_sql: "positiontext"
        synonyms: [position label, standings rank text, display position]
        role: SliceKey
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [standings rank, championship position, place]
        role: MeasureCandidate
      - id: championship_position
        type: derived
        logic: "position"
        synonyms: [standings position, rank, championship rank]
        role: MeasureCandidate
      - id: position_text
        type: derived
        logic: "positiontext"
        synonyms: [position label, rank text, standings status]
        role: SliceKey
      - id: position_type
        type: derived
        logic: "CASE WHEN positiontext REGEXP '^[0-9]+$' THEN 'Ranked' ELSE 'Status Code' END"
        synonyms: [rank type, ranked vs status, position category]
        role: SliceKey
      - id: position_band
        type: derived
        logic: "CASE WHEN position <= 3 THEN 'Podium (1-3)' WHEN position <= 10 THEN 'Points Zone (4-10)' ELSE 'Outside Top 10 (11+)' END"
        synonyms: [rank band, position group, standings tier]
        role: SliceKey
      - id: cumulative_win_band
        type: derived
        logic: "CASE WHEN wins = 0 THEN 'No Wins' WHEN wins <= 2 THEN '1-2 Wins' WHEN wins <= 5 THEN '3-5 Wins' ELSE '6+ Wins' END"
        synonyms: [win tier, win bucket, victory band]
        role: SliceKey
      - id: cumulative_points_band
        type: derived
        logic: "CASE WHEN points = 0 THEN '0 Points' WHEN points < 100 THEN '1-99 Points' WHEN points < 200 THEN '100-199 Points' WHEN points < 300 THEN '200-299 Points' ELSE '300+ Points' END"
        synonyms: [points tier, points bucket, points range]
        role: SliceKey
      - id: has_cumulative_wins
        type: derived
        logic: "CASE WHEN wins > 0 THEN 'Has Wins' ELSE 'No Wins' END"
        synonyms: [winner flag, has won a race, win status]
        role: SliceKey
      - id: is_podium_position
        type: derived
        logic: "CASE WHEN position <= 3 THEN 'Podium' ELSE 'Non-Podium' END"
        synonyms: [podium flag, top three flag, podium status]
        role: SliceKey
    measures:
      - id: wins
        expr: "SUM(wins)"
        synonyms: [race victories, first-place finishes, total wins]
        desc: "The cumulative number of race victories recorded for a driver in the standings."
      - id: points
        expr: "SUM(points)"
        synonyms: [championship points, season points, total score]
        desc: "The cumulative championship points a driver has earned up to and including a given race."
      - id: standings_record_count
        expr: "COUNT(*)"
        synonyms: [snapshot count, standings entries, driver-race standings rows]
        desc: "Number of driver standings snapshots (one row per driver per race)."
      - id: distinct_driver_count
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [number of drivers, driver count, unique drivers]
        desc: "Number of unique drivers appearing in the standings."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [number of races, race count, events covered]
        desc: "Number of unique races covered by the standings records."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [sum of points, points total, championship points]
        desc: "Sum of cumulative championship points across the selected standings snapshots."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [mean points, avg points, typical points total]
        desc: "Average cumulative championship points per standings snapshot."
      - id: peak_points
        expr: "MAX(points)"
        synonyms: [max points, highest points, maximum points total]
        desc: "Highest cumulative championship points value reached in the selected snapshots."
      - id: peak_cumulative_wins
        expr: "MAX(wins)"
        synonyms: [max wins, career wins, total race wins, highest win count]
        desc: "Highest cumulative race victory count reached in the selected snapshots; use with driver-level grouping to get a driver's career or season win total."
      - id: average_cumulative_wins
        expr: "AVG(wins)"
        synonyms: [average wins, mean wins, avg win count]
        desc: "Average cumulative race victory count across the selected standings snapshots."
      - id: podium_snapshot_count
        expr: "SUM(CASE WHEN position <= 3 THEN 1 ELSE 0 END)"
        synonyms: [podium count, top three finishes, podium frequency numerator]
        desc: "Number of standings snapshots where the driver ranked in the top three of the championship."
      - id: leader_snapshot_count
        expr: "SUM(CASE WHEN position = 1 THEN 1 ELSE 0 END)"
        synonyms: [leader count, times leading championship, first place snapshots]
        desc: "Number of standings snapshots where the driver held championship position 1."
      - id: points_scoring_snapshot_count
        expr: "SUM(CASE WHEN points > 0 THEN 1 ELSE 0 END)"
        synonyms: [scoring snapshots, snapshots with points, points-positive count]
        desc: "Number of standings snapshots where the driver had accumulated more than zero championship points."
      - id: podium_rate
        expr: "SUM(CASE WHEN position <= 3 THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [podium frequency, podium percentage, top three rate]
        desc: "Share of standings snapshots in which the driver ranked in the top three."
      - id: win_rate_snapshots
        expr: "SUM(CASE WHEN wins > 0 THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [win frequency, share of snapshots with wins, winning snapshot percentage]
        desc: "Share of standings snapshots in which the driver had at least one cumulative win."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alt (bigint) [unit: m]: Values: not useful (confirmed by a person)
        observed: 72 rows, 100% empty, 0 distinct, unit m
      - circuitid (bigint): circuit Id; unique identification number of the circuit (confirmed by a person)
        observed: 72 rows, 0% empty, 72 distinct, range 2 .. 73
      - circuitref (text): circuit reference name (confirmed by a person)
        observed: 72 rows, 0% empty, 72 distinct, range BAK .. zolder
      - country (text): country of circuit (confirmed by a person)
        observed: 72 rows, 0% empty, 32 distinct, range Argentina .. USA
      - lat (double precision): latitude; latitude of location of circuit (confirmed by a person)
        observed: 72 rows, 0% empty, 71 distinct, range -34.9272 .. 57.2653
      - lng (double precision): longitude; longitude of location of circuit. Values: commonsense evidence: Location coordinates: (lat, lng) (confirmed by a person)
        observed: 72 rows, 0% empty, 71 distinct, range -118.189 .. 138.927
      - location (text): location of circuit (confirmed by a person)
        observed: 72 rows, 0% empty, 69 distinct, range Abu Dhabi .. Zandvoort
      - name (text): full name of circuit (confirmed by a person)
        observed: 72 rows, 0% empty, 72 distinct, range A1-Ring .. Zolder
      - url (text): url (confirmed by a person)
        observed: 72 rows, 0% empty, 72 distinct, range http://en.wikipedia.org/wiki/A1-Ring .. http://en.wikipedia.org/wiki/Zolder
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
        synonyms: [city, locality, venue location]
        role: SliceKey
      - id: name
        type: physical
        column: "name"
        column_in_sql: "name"
        synonyms: [circuit name, venue name, track name]
        role: SliceKey
      - id: circuit_name
        type: derived
        logic: "name"
        synonyms: [venue name, track name, race venue]
        role: SliceKey
      - id: location_city
        type: derived
        logic: "location"
        synonyms: [city, local area, circuit location]
        role: SliceKey
      - id: circuit_reference
        type: derived
        logic: "circuitref"
        synonyms: [circuit code, circuit slug, circuit key]
        role: SliceKey
      - id: north_south_hemisphere
        type: derived
        logic: "CASE WHEN lat >= 0 THEN 'Northern Hemisphere' ELSE 'Southern Hemisphere' END"
        synonyms: [hemisphere, latitude hemisphere, N/S hemisphere]
        role: SliceKey
      - id: east_west_hemisphere
        type: derived
        logic: "CASE WHEN lng >= 0 THEN 'Eastern Hemisphere' ELSE 'Western Hemisphere' END"
        synonyms: [longitude hemisphere, E/W hemisphere, east west region]
        role: SliceKey
    measures:
      - id: alt
        expr: "AVG(alt)"
        synonyms: [elevation, height above sea level, altitude meters]
        desc: "The elevation of the circuit above sea level, typically measured in meters."
      - id: circuit_count
        expr: "COUNT(circuitid)"
        synonyms: [number of circuits, venue count, track count]
        desc: "Number of circuit records in the catalog."
      - id: country_count
        expr: "COUNT(DISTINCT country)"
        synonyms: [distinct countries, number of countries, host countries]
        desc: "Number of distinct countries that host at least one circuit."
      - id: location_count
        expr: "COUNT(DISTINCT location)"
        synonyms: [distinct cities, number of locations, distinct venue locations]
        desc: "Number of distinct cities or local areas where circuits are located."
      - id: average_latitude
        expr: "AVG(lat)"
        synonyms: [mean latitude, avg lat]
        desc: "Mean north-south coordinate across circuits."
      - id: average_longitude
        expr: "AVG(lng)"
        synonyms: [mean longitude, avg lng]
        desc: "Mean east-west coordinate across circuits."
      - id: northernmost_latitude
        expr: "MAX(lat)"
        synonyms: [max latitude, most northern circuit latitude]
        desc: "Highest latitude value among circuits, indicating the most northerly venue."
      - id: southernmost_latitude
        expr: "MIN(lat)"
        synonyms: [min latitude, most southern circuit latitude]
        desc: "Lowest latitude value among circuits, indicating the most southerly venue."
      - id: easternmost_longitude
        expr: "MAX(lng)"
        synonyms: [max longitude, most eastern circuit longitude]
        desc: "Highest longitude value among circuits, indicating the most easterly venue."
      - id: westernmost_longitude
        expr: "MIN(lng)"
        synonyms: [min longitude, most western circuit longitude]
        desc: "Lowest longitude value among circuits, indicating the most westerly venue."
    joins:
      - target_table: races
        condition: "LEFT JOIN races ON circuits.circuitid = races.circuitid"
        cardinality: many_to_one
  - table_name: lapTimes
    name: "Formula 1 Race Lap Timing History"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - driverid (bigint): driver ID; the identification number identifying each driver (confirmed by a person)
        observed: 420,369 rows, 0% empty, 121 distinct, range 1 .. 841
      - lap (bigint): lap number (confirmed by a person)
        observed: 420,369 rows, 0% empty, 78 distinct, range 1 .. 78
      - milliseconds (bigint) [unit: ms]: milliseconds (confirmed by a person)
        observed: 420,369 rows, 0% empty, 67,578 distinct, range 67411 .. 7507547, unit ms
      - position (bigint): position or track of circuits (confirmed by a person)
        observed: 420,369 rows, 0% empty, 24 distinct, range 1 .. 24
        values: '1' (23,911) = Leading the race when lap completed; '2' (23,911) = Second place when lap completed; '3' (23,904) = Third place when lap completed; '4' (23,891) = Fourth place when lap completed; '5' (23,865) = Fifth place when lap completed; '6' (23,825) = Sixth place when lap completed; '7' (23,678) = Seventh place when lap completed; '8' (23,610) = Eighth place when lap completed; '9' (23,474) = Ninth place when lap completed; '10' (23,249) = Tenth place when lap completed; '11' (22,883) = Eleventh place when lap completed; '12' (22,355) = Twelfth place when lap completed; '13' (21,610) = Thirteenth place when lap completed; '14' (20,739) = Fourteenth place when lap completed; '15' (19,707) = Fifteenth place when lap completed; '16' (18,134) = Sixteenth place when lap completed; '17' (16,264) = Seventeenth place when lap completed; '18' (13,673) = Eighteenth place when lap completed; '19' (10,942) = Nineteenth place when lap completed; '20' (7,709) = Twentieth place when lap completed; '21' (4,655) = Twenty-first place when lap completed; '22' (2,701) = Twenty-second place when lap completed; '23' (1,116) = Twenty-third place when lap completed; '24' (563) = Twenty-fourth place when lap completed
      - raceid (bigint): race ID; the identification number identifying race (confirmed by a person)
        observed: 420,369 rows, 0% empty, 389 distinct, range 1 .. 982
      - time (text) [unit: mm:ss.SSS]: lap time. Values: in minutes / seconds / ... (confirmed by a person)
        observed: 420,369 rows, 0% empty, 67,578 distinct, range 10:32.179 .. 9:45.712, format time (m:ss or h:mm:ss), unit mm:ss.SSS
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [race position, rank, placing]
        role: MeasureCandidate
      - id: lap
        type: physical
        column: "lap"
        column_in_sql: "lap"
        synonyms: [lap number, lap count, lap sequence]
        role: MeasureCandidate
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver, driver key, driver identifier]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race, race key, grand prix id]
        role: MeasureCandidate
      - id: lap_number
        type: derived
        logic: "lap"
        synonyms: [lap, lap index, lap sequence]
        role: MeasureCandidate
      - id: race_position_at_lap
        type: derived
        logic: "position"
        synonyms: [running position, position on lap, race position]
        role: MeasureCandidate
      - id: position_group
        type: derived
        logic: "CASE WHEN position BETWEEN 1 AND 3 THEN 'Podium' WHEN position BETWEEN 4 AND 10 THEN 'Top 10' WHEN position BETWEEN 11 AND 15 THEN 'Midfield' ELSE 'Back of Field' END"
        synonyms: [finishing band, position band, race tier]
        role: SliceKey
      - id: race_phase
        type: derived
        logic: "CASE WHEN lap BETWEEN 1 AND 20 THEN 'Early' WHEN lap BETWEEN 21 AND 50 THEN 'Middle' ELSE 'Late' END"
        synonyms: [lap phase, stint phase, race stage]
        role: SliceKey
      - id: lap_time_band
        type: derived
        logic: "CASE WHEN milliseconds < 90000 THEN 'Under 1:30' WHEN milliseconds < 100000 THEN '1:30 to 1:39.999' WHEN milliseconds < 120000 THEN '1:40 to 1:59.999' ELSE '2:00 and above' END"
        synonyms: [pace band, lap time bucket, lap duration group]
        role: SliceKey
    measures:
      - id: milliseconds
        expr: "AVG(milliseconds)"
        synonyms: [lap time in ms, elapsed time, lap duration]
        desc: "The elapsed lap time in milliseconds for a driver's lap in a race."
      - id: lap_count
        expr: "COUNT(*)"
        synonyms: [number of laps, total laps, lap records]
        desc: "Number of lap records in the selected scope."
      - id: avg_lap_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [average lap time, mean lap time, avg pace ms]
        desc: "Mean lap duration in milliseconds across the selected laps."
      - id: avg_lap_time_seconds
        expr: "AVG(milliseconds) / 1000.0"
        synonyms: [average pace seconds, mean lap seconds, avg lap secs]
        desc: "Mean lap duration converted to seconds for easier pace comparison."
      - id: median_lap_time_ms
        expr: "PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY milliseconds NULLS LAST)"
        synonyms: [median pace, typical lap time, p50 lap time]
        desc: "Median lap duration in milliseconds; less sensitive to outliers such as pit or safety-car laps than the average."
      - id: fastest_lap_time_ms
        expr: "MIN(milliseconds)"
        synonyms: [best lap time, minimum lap time, quickest lap]
        desc: "Quickest lap duration in milliseconds within the selected scope."
      - id: slowest_lap_time_ms
        expr: "MAX(milliseconds)"
        synonyms: [worst lap time, maximum lap time, longest lap]
        desc: "Slowest lap duration in milliseconds within the selected scope, often reflecting pit stops or disruptions."
      - id: lap_time_stddev_ms
        expr: "STDDEV(milliseconds)"
        synonyms: [lap time consistency, pace variability, lap time volatility]
        desc: "Standard deviation of lap durations in milliseconds; lower values indicate more consistent pace."
      - id: total_race_time_ms
        expr: "SUM(milliseconds)"
        synonyms: [cumulative lap time, total elapsed lap time, sum of laps]
        desc: "Sum of lap durations in milliseconds across the selected laps."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, number of drivers, unique drivers]
        desc: "Count of unique drivers who recorded laps in the selected scope."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of races, unique races]
        desc: "Count of unique races represented in the selected scope."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - circuitid (bigint): Circuit Id (confirmed by a person)
        observed: 976 rows, 0% empty, 72 distinct, range 1 .. 73
      - date (text): duration time (confirmed by a person)
        observed: 976 rows, 0% empty, 976 distinct, range 1950-05-13 .. 2017-11-26, format YYYY-MM-DD
      - name (text): name of the race (confirmed by a person)
        observed: 976 rows, 0% empty, 42 distinct, range Abu Dhabi Grand Prix .. United States Grand Prix West
      - raceid (bigint): race ID; the unique identification number identifying the race (confirmed by a person)
        observed: 976 rows, 0% empty, 976 distinct, range 1 .. 988
      - round (bigint): round (confirmed by a person)
        observed: 976 rows, 0% empty, 21 distinct, range 1 .. 21
        values: '1' (68) = Season's first race of the year; '7' (68) = Season's seventh race of the year; '6' (68) = Season's sixth race of the year; '4' (68) = Season's fourth race of the year; '2' (68) = Season's second race of the year; '5' (68) = Season's fifth race of the year; '3' (68) = Season's third race of the year; '8' (66) = Season's eighth race of the year; '9' (61) = Season's ninth race of the year; '10' (56) = Season's tenth race of the year; '11' (52) = Season's eleventh race of the year; '12' (48) = Season's twelfth race of the year; '13' (46) = Season's thirteenth race of the year; '14' (45) = Season's fourteenth race of the year; '15' (43) = Season's fifteenth race of the year; '16' (38) = Season's sixteenth race of the year; '17' (20) = Season's seventeenth race of the year; '18' (12) = Season's eighteenth race of the year; '19' (9) = Season's nineteenth race of the year; '20' (3) = Season's twentieth race of the year; '21' (1) = Season's twenty-first race of the year
      - time (text): time of the location (confirmed by a person)
        observed: 976 rows, 74.9% empty, 20 distinct
      - url (text): introduction of races (confirmed by a person)
        observed: 976 rows, 0% empty, 976 distinct, range http://en.wikipedia.org/wiki/1950_Belgian_Grand_Prix .. https://en.wikipedia.org/wiki/2017_United_States_Grand_Prix
      - year (bigint): year (confirmed by a person)
        observed: 976 rows, 0% empty, 68 distinct, range 1950 .. 2017
    dimensions:
      - id: round
        type: physical
        column: "round"
        column_in_sql: "round"
        synonyms: [race number, season round, event number]
        role: MeasureCandidate
      - id: race_date
        type: derived
        logic: "DATE(date)"
        synonyms: [event date, grand prix date, race day]
        role: TimeIndex
      - id: race_month
        type: derived
        logic: "EXTRACT(MONTH FROM DATE(date))"
        synonyms: [month of race, race calendar month]
        role: MeasureCandidate
      - id: race_day_of_week
        type: derived
        logic: "STRFTIME('%uay', DATE(date))"
        synonyms: [weekday, day name of race]
        role: SliceKey
      - id: season_year
        type: derived
        logic: "year"
        synonyms: [season, championship year, year]
        role: MeasureCandidate
      - id: season_era
        type: derived
        logic: "CASE WHEN year BETWEEN 1950 AND 1959 THEN '1950s' WHEN year BETWEEN 1960 AND 1969 THEN '1960s' WHEN year BETWEEN 1970 AND 1979 THEN '1970s' WHEN year BETWEEN 1980 AND 1989 THEN '1980s' WHEN year BETWEEN 1990 AND 1999 THEN '1990s' WHEN year BETWEEN 2000 AND 2009 THEN '2000s' WHEN year BETWEEN 2010 AND 2017 THEN '2010s' ELSE 'Other' END"
        synonyms: [decade, era, season decade]
        role: SliceKey
      - id: season_phase
        type: derived
        logic: "CASE WHEN round = 1 THEN 'Opening Round' WHEN round BETWEEN 2 AND 7 THEN 'Early Season' WHEN round BETWEEN 8 AND 14 THEN 'Mid Season' WHEN round >= 15 THEN 'Late Season' ELSE 'Other' END"
        synonyms: [calendar phase, round group, season stage]
        role: SliceKey
      - id: season_round
        type: derived
        logic: "round"
        synonyms: [round number, race number in season, calendar position]
        role: MeasureCandidate
      - id: race_name
        type: derived
        logic: "name"
        synonyms: [grand prix name, event name, gp name]
        role: SliceKey
      - id: circuit_id
        type: derived
        logic: "circuitid"
        synonyms: [venue id, track id]
        role: MeasureCandidate
      - id: has_start_time
        type: derived
        logic: "CASE WHEN NULLIF(time, '') IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [timed race flag, start time recorded]
        role: SliceKey
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [event id, race key]
        role: MeasureCandidate
    measures:
      - id: race_count
        expr: "COUNT(raceid)"
        synonyms: [number of races, total races, race events]
        desc: "Number of Grand Prix race events in the selection."
      - id: season_count
        expr: "COUNT(DISTINCT year)"
        synonyms: [distinct seasons, years covered, championship years]
        desc: "Number of distinct championship seasons (years) represented."
      - id: avg_races_per_season
        expr: "COUNT(raceid) * 1.0 / NULLIF(COUNT(DISTINCT year), 0)"
        synonyms: [average calendar size, avg season length, races per year]
        desc: "Average number of races held per season, calculated as total races divided by distinct seasons."
      - id: max_season_round
        expr: "MAX(round)"
        synonyms: [longest calendar round, maximum races in a season]
        desc: "Highest round number reached in any season, indicating the longest calendar."
      - id: avg_season_round
        expr: "AVG(round)"
        synonyms: [mean round, average calendar position]
        desc: "Average sequential round position of races within their seasons."
      - id: circuit_count
        expr: "COUNT(DISTINCT circuitid)"
        synonyms: [distinct circuits, venue count, tracks used]
        desc: "Number of distinct circuits that hosted at least one race."
      - id: race_name_count
        expr: "COUNT(DISTINCT name)"
        synonyms: [distinct race names, event name count, grand prix names]
        desc: "Number of distinct Grand Prix event names used across the selection."
      - id: race_day_count
        expr: "COUNT(DISTINCT date)"
        synonyms: [distinct race dates, race days]
        desc: "Number of distinct calendar dates on which a race took place."
      - id: races_with_start_time
        expr: "COUNT(NULLIF(time, ''))"
        synonyms: [timed races, races with recorded start time]
        desc: "Number of races that have a recorded start time (non-empty time value)."
      - id: start_time_coverage_pct
        expr: "COUNT(NULLIF(time, '')) * 100.0 / NULLIF(COUNT(raceid), 0)"
        synonyms: [time completeness, start time fill rate]
        desc: "Share of races with a recorded start time."
      - id: calendar_year_span
        expr: "MAX(year) - MIN(year) + 1"
        synonyms: [years spanned, season range length]
        desc: "Number of calendar years between the first and last season in the selection, inclusive."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint): constructor Id; the identification number identifying which constructors (confirmed by a person)
        observed: 23,657 rows, 0% empty, 207 distinct, range 1 .. 210
      - driverid (bigint): driver ID; the identification number identifying the driver (confirmed by a person)
        observed: 23,657 rows, 0% empty, 840 distinct, range 1 .. 841
      - fastestlap (bigint): fastest lap; fastest lap number (confirmed by a person)
        observed: 23,657 rows, 77.7% empty, 77 distinct, range 2 .. 78
      - fastestlapspeed (text) [unit: km/h]: fastest Lap Speed. Values: (km / h) (confirmed by a person)
        observed: 23,657 rows, 77.7% empty, 5,045 distinct, range 100.615 .. 91.610, unit km/h
      - fastestlaptime (text) [unit: m:ss.SSS]: fastest Lap Time. Values: faster (smaller in the value) "fastestLapTime" leads to higher rank (smaller is higher rank) (confirmed by a person)
        observed: 23,657 rows, 77.7% empty, 4,955 distinct, range 1:07.411 .. 3:22.300, format time (m:ss or h:mm:ss), unit m:ss.SSS
      - grid (bigint): the number identifying the area where cars are set into a grid formation in order to start the race. (confirmed by a person)
        observed: 23,657 rows, 0% empty, 35 distinct, range 0 .. 34
      - laps (bigint): lap number (confirmed by a person)
        observed: 23,657 rows, 0% empty, 172 distinct, range 0 .. 200
      - milliseconds (bigint) [unit: ms]: the actual finishing time of drivers in milliseconds. Values: the actual finishing time of drivers (confirmed by a person)
        observed: 23,657 rows, 74.8% empty, 5,923 distinct, range 1474899 .. 15090540, unit ms
      - number (bigint): number (confirmed by a person)
        observed: 23,657 rows, 0% empty, 128 distinct, range 0 .. 208
      - points (double precision): points (confirmed by a person)
        observed: 23,657 rows, 0% empty, 33 distinct, range 0 .. 50
      - position (bigint): The finishing position or track of circuits (confirmed by a person)
        observed: 23,657 rows, 44.5% empty, 33 distinct, range 1 .. 33
      - positionorder (bigint): position order; the finishing order of positions (confirmed by a person)
        observed: 23,657 rows, 0% empty, 39 distinct, range 1 .. 39
      - positiontext (text): position text. Values: not quite useful (confirmed by a person)
        observed: 23,657 rows, 0% empty, 39 distinct, range 1 .. W
      - raceid (bigint): race ID; the identification number identifying the race (confirmed by a person)
        observed: 23,657 rows, 0% empty, 970 distinct, range 1 .. 982
      - rank (bigint): starting rank positioned by fastest lap speed (confirmed by a person)
        observed: 23,657 rows, 77.1% empty, 25 distinct, range 0 .. 24
        values: '5' (256) = Fifth-quickest fastest lap in the race; '4' (256) = Fourth-quickest fastest lap in the race; '6' (256) = Sixth-quickest fastest lap in the race; '3' (256) = Third-quickest fastest lap in the race; '2' (256) = Second-quickest fastest lap in the race; '1' (256) = Quickest fastest lap in the race; '9' (255) = Ninth-quickest fastest lap in the race; '7' (255) = Seventh-quickest fastest lap in the race; '10' (255) = Tenth-quickest fastest lap in the race; '12' (255) = Twelfth-quickest fastest lap in the race; '11' (255) = Eleventh-quickest fastest lap in the race; '13' (255) = Thirteenth-quickest fastest lap in the race; '14' (254) = Fourteenth-quickest fastest lap in the race; '8' (254) = Eighth-quickest fastest lap in the race; '15' (254) = Fifteenth-quickest fastest lap in the race; '16' (253) = Sixteenth-quickest fastest lap in the race; '17' (247) = Seventeenth-quickest fastest lap in the race; '18' (242) = Eighteenth-quickest fastest lap in the race; '19' (223) = Nineteenth-quickest fastest lap in the race; '20' (195) = Twentieth-quickest fastest lap in the race; '0' (143) = No fastest-lap ranking recorded, likely no lap time set; '21' (121) = Twenty-first-quickest fastest lap in the race; '22' (90) = Twenty-second-quickest fastest lap in the race; '23' (42) = Twenty-third-quickest fastest lap in the race; '24' (27) = Twenty-fourth-quickest fastest lap in the race
      - resultid (bigint): Result ID; the unique identification number identifying race result (confirmed by a person)
        observed: 23,657 rows, 0% empty, 23,657 distinct, range 1 .. 23661
      - statusid (bigint): status Id. Values: its category description appear in the table status (confirmed by a person)
        observed: 23,657 rows, 0% empty, 132 distinct, range 1 .. 136
      - time (text) [unit: s]: finish time. Values: commonsense evidence: 1. if the value exists, it means the driver finished the race. 2. Only the time of the champion shows in the format of "minutes: seconds.millionsecond", the time of the other drivers shows as "seconds.millionsecond" , which means their actual time is the time of the champion adding the value in this cell. (confirmed by a person)
        observed: 23,657 rows, 74.8% empty, 5,755 distinct, range + 1:06.7 .. 4:04:39.537, unit s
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - driverid (bigint): driver ID; the identification number identifying each driver (confirmed by a person)
        observed: 6,070 rows, 0% empty, 54 distinct, range 1 .. 841
      - duration (text) [unit: seconds]: duration time. Values: seconds/ (confirmed by a person)
        observed: 6,070 rows, 0% empty, 4,713 distinct, range 12.897 .. 59.555, unit seconds
      - lap (bigint): lap number (confirmed by a person)
        observed: 6,070 rows, 0% empty, 73 distinct, range 1 .. 74
      - milliseconds (bigint) [unit: ms]: milliseconds (confirmed by a person)
        observed: 6,070 rows, 0% empty, 4,713 distinct, range 12897 .. 2011266, unit ms
      - raceid (bigint): race ID; the identification number identifying race (confirmed by a person)
        observed: 6,070 rows, 0% empty, 131 distinct, range 841 .. 982
      - stop (bigint): stop number (confirmed by a person)
        observed: 6,070 rows, 0% empty, 6 distinct, range 1 .. 6
        values: '1' (2,680) = First pit stop made by the driver in the race; '2' (2,097) = Second pit stop made by the driver in the race; '3' (966) = Third pit stop made by the driver in the race; '4' (251) = Fourth pit stop made by the driver in the race; '5' (63) = Fifth pit stop made by the driver in the race; '6' (13) = Sixth pit stop made by the driver in the race
      - time (text): time. Values: exact time (confirmed by a person)
        observed: 6,070 rows, 0% empty, 4,872 distinct
    dimensions:
      - id: lap
        type: physical
        column: "lap"
        column_in_sql: "lap"
        synonyms: [lap number, race lap, lap sequence]
        role: MeasureCandidate
      - id: stop
        type: physical
        column: "stop"
        column_in_sql: "stop"
        synonyms: [pit stop number, pit sequence, stop count]
        role: MeasureCandidate
      - id: stop_number
        type: derived
        logic: "stop"
        synonyms: [pit stop number, stop sequence, nth stop]
        role: MeasureCandidate
      - id: stop_category
        type: derived
        logic: "CASE WHEN stop = 1 THEN 'First Stop' WHEN stop = 2 THEN 'Second Stop' WHEN stop >= 3 THEN 'Third Stop or Later' END"
        synonyms: [stop group, stop type, stop bucket]
        role: SliceKey
      - id: lap_number
        type: derived
        logic: "lap"
        synonyms: [lap, race lap, stop lap]
        role: MeasureCandidate
      - id: race_phase
        type: derived
        logic: "CASE WHEN lap BETWEEN 1 AND 20 THEN 'Early' WHEN lap BETWEEN 21 AND 40 THEN 'Middle' WHEN lap BETWEEN 41 AND 60 THEN 'Late' WHEN lap BETWEEN 61 AND 74 THEN 'Final' END"
        synonyms: [race stage, lap band, race section]
        role: SliceKey
      - id: pit_stop_duration_band
        type: derived
        logic: "CASE WHEN milliseconds < 20000 THEN 'Under 20s' WHEN milliseconds >= 20000 AND milliseconds < 30000 THEN '20s to 30s' WHEN milliseconds >= 30000 AND milliseconds < 40000 THEN '30s to 40s' WHEN milliseconds >= 40000 THEN '40s and Over' END"
        synonyms: [stop time band, stop duration group, pit time bucket]
        role: SliceKey
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, driver identifier, driver code]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race key, race identifier, event id]
        role: MeasureCandidate
      - id: pit_stop_clock_time
        type: derived
        logic: "time"
        synonyms: [stop time of day, race clock, timestamp text]
        role: SliceKey
    measures:
      - id: milliseconds
        expr: "AVG(milliseconds)"
        synonyms: [lap time in ms, lap duration (milliseconds), elapsed milliseconds]
        desc: "The duration of the lap in milliseconds, providing the precise numeric lap time for performance analysis."
      - id: pit_stop_count
        expr: "COUNT(*)"
        synonyms: [number of pit stops, total stops, stop count]
        desc: "Total number of pit stop records in the table."
      - id: total_pit_stop_time_ms
        expr: "SUM(milliseconds)"
        synonyms: [total stop time, cumulative pit time, total pit time in ms]
        desc: "Sum of stationary pit stop durations in milliseconds."
      - id: average_pit_stop_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [avg pit stop time, mean stop duration, average stop time ms]
        desc: "Mean stationary pit stop duration in milliseconds across the selected stops."
      - id: average_pit_stop_time_seconds
        expr: "AVG(milliseconds) / 1000.0"
        synonyms: [avg pit stop seconds, mean stop time in seconds]
        desc: "Mean pit stop duration converted to seconds."
      - id: fastest_pit_stop_time_ms
        expr: "MIN(milliseconds)"
        synonyms: [best pit stop, quickest stop, minimum stop time]
        desc: "Shortest recorded pit stop duration in milliseconds."
      - id: slowest_pit_stop_time_ms
        expr: "MAX(milliseconds)"
        synonyms: [worst pit stop, longest stop, maximum stop time]
        desc: "Longest recorded pit stop duration in milliseconds."
      - id: pit_stop_time_stddev_ms
        expr: "STDDEV(milliseconds)"
        synonyms: [pit stop consistency, stop time variability, stop time std dev]
        desc: "Standard deviation of pit stop durations in milliseconds, indicating consistency of pit crew performance."
      - id: distinct_drivers_pitted
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [unique drivers, drivers with stops, driver count]
        desc: "Number of unique drivers who made at least one recorded pit stop."
      - id: distinct_races_with_stops
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, races with pit stops, unique races]
        desc: "Number of unique races that have at least one recorded pit stop."
      - id: first_stop_count
        expr: "COUNT(CASE WHEN stop = 1 THEN 1 END)"
        synonyms: [one-stop count, first pit stops, first stops]
        desc: "Number of pit stop records that are a driver's first stop in a race."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - url (text): website link of season race introduction (confirmed by a person)
        observed: 68 rows, 0% empty, 68 distinct, range http://en.wikipedia.org/wiki/1950_Formula_One_season .. https://en.wikipedia.org/wiki/2017_Formula_One_season
      - year (bigint): race ID; the unique identification number identifying the race (confirmed by a person)
        observed: 68 rows, 0% empty, 68 distinct, range 1950 .. 2017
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
    joins:
      - target_table: races
        condition: "LEFT JOIN races ON seasons.year = races.year"
        cardinality: many_to_one
  - table_name: qualifying
    name: "Formula 1 Qualifying Session Results"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint): constructor id (confirmed by a person)
        observed: 7,397 rows, 0% empty, 41 distinct, range 1 .. 210
      - driverid (bigint): driver Id; the identification number identifying each driver (confirmed by a person)
        observed: 7,397 rows, 0% empty, 151 distinct, range 1 .. 841
      - number (bigint): number (confirmed by a person)
        observed: 7,397 rows, 0% empty, 48 distinct, range 0 .. 99
      - position (bigint): position or track of circuit (confirmed by a person)
        observed: 7,397 rows, 0% empty, 28 distinct, range 1 .. 28
        values: '8' (339) = Eighth-fastest qualifier in the session; '10' (339) = Tenth-fastest qualifier in the session; '9' (339) = Ninth-fastest qualifier in the session; '7' (339) = Seventh-fastest qualifier in the session; '15' (339) = Fifteenth-fastest qualifier in the session; '6' (339) = Sixth-fastest qualifier in the session; '3' (339) = Third-fastest qualifier in the session; '17' (339) = Seventeenth-fastest qualifier in the session; '13' (339) = Thirteenth-fastest qualifier in the session; '1' (339) = Fastest qualifier, pole position on the starting grid; '5' (339) = Fifth-fastest qualifier in the session; '18' (339) = Eighteenth-fastest qualifier in the session; '2' (339) = Second-fastest qualifier in the session; '16' (339) = Sixteenth-fastest qualifier in the session; '11' (339) = Eleventh-fastest qualifier in the session; '4' (339) = Fourth-fastest qualifier in the session; '12' (339) = Twelfth-fastest qualifier in the session; '14' (339) = Fourteenth-fastest qualifier in the session; '19' (333) = Nineteenth-fastest qualifier in the session; '20' (328) = Twentieth-fastest qualifier in the session; '21' (214) = Twenty-first-fastest qualifier in the session; '22' (206) = Twenty-second-fastest qualifier in the session; '23' (90) = Twenty-third-fastest qualifier in the session; '24' (82) = Twenty-fourth-fastest qualifier in the session; '26' (20) = Twenty-sixth-fastest qualifier in the session; '25' (20) = Twenty-fifth-fastest qualifier in the session; '27' (1) = Twenty-seventh-fastest qualifier in the session; '28' (1) = Twenty-eighth-fastest qualifier in the session
      - q1 (text) [unit: minutes]: qualifying 1; time in qualifying 1. Values: in minutes / seconds / ... commonsense evidence: Q1 lap times determine pole position and the order of the front 10 positions on the grid. The slowest driver in Q1 starts 10th, the next starts ninth and so on. All 20 F1 drivers participate in the first period, called Q1, with each trying to set the fastest time possible. Those in the top 15 move on to the next period of qualifying, called Q2. The five slowest drivers are eliminated and will start the r... (confirmed by a person)
        observed: 7,397 rows, 1.6% empty, 6,635 distinct, range 16:42.640 .. 2:33.885, format time (m:ss or h:mm:ss), unit minutes
      - q2 (text) [unit: minutes]: qualifying 2; time in qualifying 2. Values: in minutes / seconds / ... commonsense evidence: only top 15 in the q1 has the record of q2 Q2 is slightly shorter but follows the same format. Drivers try to put down their best times to move on to Q1 as one of the 10 fastest cars. The five outside of the top 10 are eliminated and start the race from 11th to 15th based on their best lap time. (confirmed by a person)
        observed: 7,397 rows, 51.5% empty, 3,403 distinct, range  .. 2:12.470, unit minutes
      - q3 (text) [unit: minutes]: qualifying 3; time in qualifying 3. Values: in minutes / seconds / ... commonsense evidence: only top 10 in the q2 has the record of q3 (confirmed by a person)
        observed: 7,397 rows, 71% empty, 2,066 distinct, range  .. 2:09.776, unit minutes
      - qualifyid (bigint): qualify Id; the unique identification number identifying qualifying. Values: How does F1 Sprint qualifying work? Sprint qualifying is essentially a short-form Grand Prix  a race that is one-third the number of laps of the main event on Sunday. However, the drivers are battling for positions on the grid for the start of Sunday's race. (confirmed by a person)
        observed: 7,397 rows, 0% empty, 7,397 distinct, range 1 .. 7419
      - raceid (bigint): race Id; the identification number identifying each race (confirmed by a person)
        observed: 7,397 rows, 0% empty, 339 distinct, range 1 .. 982
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [grid rank, qualifying rank, placement]
        role: MeasureCandidate
      - id: qualifying_position_band
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Pole' WHEN position BETWEEN 2 AND 3 THEN 'Front Row (2-3)' WHEN position BETWEEN 4 AND 10 THEN 'Top 10 (4-10)' WHEN position BETWEEN 11 AND 20 THEN 'Positions 11-20' ELSE 'Positions 21+' END"
        synonyms: [grid position group, qualifying tier, rank band]
        role: SliceKey
      - id: is_pole_position
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Pole' ELSE 'Not Pole' END"
        synonyms: [pole flag, pole indicator, pole or not]
        role: SliceKey
      - id: furthest_session_reached
        type: derived
        logic: "CASE WHEN NULLIF(q3, '') IS NOT NULL THEN 'Q3' WHEN NULLIF(q2, '') IS NOT NULL THEN 'Q2' ELSE 'Q1' END"
        synonyms: [knockout stage, session eliminated in, qualifying stage reached]
        role: SliceKey
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, driver code]
        role: MeasureCandidate
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, constructor key, team key]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [grand prix id, race key, event id]
        role: MeasureCandidate
      - id: car_number
        type: derived
        logic: "number"
        synonyms: [race number, driver number, car no]
        role: MeasureCandidate
      - id: qualifying_position
        type: derived
        logic: "position"
        synonyms: [grid slot, qualifying rank, starting position]
        role: MeasureCandidate
    measures:
      - id: total_qualifying_entries
        expr: "COUNT(qualifyid)"
        synonyms: [qualifying results, total entries, driver qualifying starts]
        desc: "Count of qualifying result records (one per driver per race weekend)."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, unique drivers, number of drivers]
        desc: "Number of unique drivers who appear in qualifying results."
      - id: distinct_constructors
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, unique teams, number of constructors]
        desc: "Number of unique constructors (teams) that entered cars in qualifying."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, grands prix, race weekends]
        desc: "Number of unique race events with qualifying results."
      - id: pole_position_count
        expr: "SUM(CASE WHEN position = 1 THEN 1 ELSE 0 END)"
        synonyms: [poles, pole count, pole positions]
        desc: "Number of times a driverqualified first (position 1)."
      - id: pole_position_rate
        expr: "CAST(SUM(CASE WHEN position = 1 THEN 1 ELSE 0 END) AS REAL(10, 4)) / NULLIF(COUNT(qualifyid), 0)"
        synonyms: [pole percentage, pole rate, pole win share]
        desc: "Share of qualifying entries that secured pole position."
      - id: front_row_count
        expr: "SUM(CASE WHEN position <= 2 THEN 1 ELSE 0 END)"
        synonyms: [front row starts, front row qualifiers, top two qualifying]
        desc: "Number of qualifying entries finishing in positions 1 or 2 (front row of the grid)."
      - id: average_qualifying_position
        expr: "AVG(position)"
        synonyms: [average grid position, avg quali rank, mean qualifying rank]
        desc: "Mean ranked qualifying position, where lower values indicate faster qualifying performance."
      - id: q3_appearance_count
        expr: "COUNT(NULLIF(q3, ''))"
        synonyms: [Q3 entries, final session appearances, top ten qualifiers]
        desc: "Number of qualifying entries that reached the final session (Q3) with a recorded Q3 time."
      - id: q3_participation_rate
        expr: "CAST(COUNT(NULLIF(q3, '')) AS REAL(10, 4)) / NULLIF(COUNT(qualifyid), 0)"
        synonyms: [Q3 rate, Q3 reach percentage, final session rate]
        desc: "Share of qualifying entries that reached Q3."
      - id: q1_elimination_count
        expr: "SUM(CASE WHEN NULLIF(q2, '') IS NULL THEN 1 ELSE 0 END)"
        synonyms: [Q1 knockouts, Q1 exits, eliminated in Q1]
        desc: "Number of qualifying entries that have no Q2 time, meaning they were eliminated in Q1."
      - id: average_q1_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q1, ''), ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(NULLIF(q1, ''), ':', 2) AS REAL(10, 3)))"
        synonyms: [average Q1 time, mean Q1 lap, Q1 pace]
        desc: "Mean best Q1 lap time converted to seconds from the m:ss.mmm text format."
      - id: average_q3_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL(10, 3)))"
        synonyms: [average Q3 time, mean Q3 lap, top ten pace]
        desc: "Mean best Q3 lap time in seconds for entries that reached Q3."
      - id: fastest_q3_lap_seconds
        expr: "MIN(CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL(10, 3)))"
        synonyms: [best Q3 lap, quickest Q3 time, fastest final session lap]
        desc: "Quickest recorded Q3 lap time in seconds across the selected rows."
      - id: average_q1_to_q3_improvement_seconds
        expr: "AVG((CAST(SPLIT_PART(NULLIF(q1, ''), ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(NULLIF(q1, ''), ':', 2) AS REAL(10, 3))) - (CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL(10, 3))))"
        synonyms: [Q1 to Q3 gain, session improvement, lap time improvement]
        desc: "Mean reduction in lap time from Q1 to Q3 for entries that set both times; positive values indicate a faster Q3 lap."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - status (text): full name of status (confirmed by a person)
        observed: 134 rows, 0% empty, 134 distinct, range +1 Lap .. Withdrew
      - statusid (bigint): status ID; the unique identification number identifying status (confirmed by a person)
        observed: 134 rows, 0% empty, 134 distinct, range 1 .. 136
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, condition, lifecycle stage]
        role: SliceKey
      - id: status_label
        type: derived
        logic: "status"
        synonyms: [finish status, race outcome, result status, outcome label]
        role: SliceKey
      - id: status_id
        type: derived
        logic: "statusid"
        synonyms: [status key, outcome ID, status code]
        role: MeasureCandidate
      - id: finish_outcome_group
        type: derived
        logic: "CASE WHEN status = 'Finished' THEN 'Classified Finish' WHEN status LIKE '+%Lap%' THEN 'Lapped Finish' WHEN status = 'Withdrew' THEN 'Withdrawal' ELSE 'Retirement' END"
        synonyms: [outcome group, finish category, race outcome category, status category]
        role: SliceKey
      - id: is_lapped_finish_flag
        type: derived
        logic: "CASE WHEN status LIKE '+%Lap%' THEN 1 ELSE 0 END"
        synonyms: [laps down flag, lapped indicator, is laps down]
        role: MeasureCandidate
      - id: is_retirement_flag
        type: derived
        logic: "CASE WHEN status <> 'Finished' AND status NOT LIKE '+%Lap%' THEN 1 ELSE 0 END"
        synonyms: [DNF flag, did not finish flag, is DNF]
        role: MeasureCandidate
      - id: laps_behind_bucket
        type: derived
        logic: "CASE WHEN status NOT LIKE '+%Lap%' THEN 'Not Lapped' WHEN CAST(SUBSTRING(status, '^\\+([0-9]+)') AS INTEGER) = 1 THEN '1 Lap Behind' WHEN CAST(SUBSTRING(status, '^\\+([0-9]+)') AS INTEGER) = 2 THEN '2 Laps Behind' ELSE '3+ Laps Behind' END"
        synonyms: [lap deficit bucket, laps down band, lap gap group]
        role: SliceKey
      - id: laps_behind_count
        type: derived
        logic: "CASE WHEN status LIKE '+%Lap%' THEN CAST(SUBSTRING(status, '^\\+([0-9]+)') AS INTEGER) END"
        synonyms: [laps down number, lap deficit, laps behind]
        role: MeasureCandidate
    measures:
      - id: distinct_status_count
        expr: "COUNT(DISTINCT statusid)"
        synonyms: [status code count, number of outcome types, distinct outcomes]
        desc: "Number of distinct status records in the reference table."
      - id: lapped_finish_count
        expr: "SUM(CASE WHEN status LIKE '+%Lap%' THEN 1 ELSE 0 END)"
        synonyms: [laps down finishes, lapped finishers, finished laps behind]
        desc: "Number of race entries classified as finishing one or more laps behind the leader. Requires a join from race results to this table on statusid."
      - id: lapped_finish_rate
        expr: "SUM(CASE WHEN status LIKE '+%Lap%' THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [laps down rate, lapped finish percentage, lapped share]
        desc: "Share of race entries that finished one or more laps behind the leader. Requires a join from race results to this table on statusid."
      - id: retirement_count
        expr: "SUM(CASE WHEN status <> 'Finished' AND status NOT LIKE '+%Lap%' THEN 1 ELSE 0 END)"
        synonyms: [DNF count, did not finish count, retired entries]
        desc: "Number of race entries that did not finish and were not lapped (retirements, accidents, withdrawals). Requires a join from race results to this table on statusid."
      - id: retirement_rate
        expr: "SUM(CASE WHEN status <> 'Finished' AND status NOT LIKE '+%Lap%' THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [DNF rate, did not finish rate, retirement percentage, failure rate]
        desc: "Share of race entries that did not finish and were not lapped. Requires a join from race results to this table on statusid."
      - id: total_laps_behind
        expr: "SUM(CAST(SUBSTRING(status, '^\\+([0-9]+)') AS INTEGER))"
        synonyms: [cumulative lap deficit, total laps down, sum of laps behind]
        desc: "Sum of laps-behind deficits parsed from lapped finish statuses such as '+1 Lap'. Requires a join from race results to this table on statusid."
      - id: avg_laps_behind
        expr: "AVG(CAST(SUBSTRING(status, '^\\+([0-9]+)') AS INTEGER))"
        synonyms: [mean laps down, average lap deficit, avg laps down]
        desc: "Average number of laps behind the leader among lapped finishers. Requires a join from race results to this table on statusid."
    joins:
      - target_table: results
        condition: "LEFT JOIN results ON status.statusid = results.statusid"
        cardinality: many_to_one
