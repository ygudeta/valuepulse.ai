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
        synonyms: [total constructor points, points scored, championship points total, sum of points]
        desc: "Sum of constructor points awarded across all race results."
      - id: average_points_per_result
        expr: "AVG(points)"
        synonyms: [avg points, mean points per race result, average constructor score]
        desc: "Mean points awarded per constructor race result record."
      - id: result_count
        expr: "COUNT(constructorresultsid)"
        synonyms: [number of team race entries, constructor result entries, count of results]
        desc: "Number of constructor result records (team-race entries)."
      - id: scoring_result_count
        expr: "COUNT(CASE WHEN points > 0 THEN constructorresultsid END)"
        synonyms: [points-scoring entries, scored results, number of scoring team races]
        desc: "Number of constructor result records where the team earned at least one point."
      - id: scoring_rate
        expr: "COUNT(CASE WHEN points > 0 THEN constructorresultsid END) * 1.0 / NULLIF(COUNT(constructorresultsid), 0)"
        synonyms: [points scoring percentage, scoring frequency, percent of races scored]
        desc: "Share of constructor result records in which the team scored points."
      - id: max_points
        expr: "MAX(points)"
        synonyms: [best race points, peak points in a race, highest single-race score]
        desc: "Highest number of points a constructor earned in a single race result."
      - id: min_points
        expr: "MIN(points)"
        synonyms: [lowest race points, minimum race score]
        desc: "Lowest number of points a constructor earned in a single race result."
      - id: distinct_constructor_count
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [number of teams, unique teams, constructor count]
        desc: "Number of unique constructors (teams) with results in the selected scope."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [number of races, unique races, race count]
        desc: "Number of unique races covered by the constructor results in the selected scope."
      - id: points_per_race
        expr: "SUM(points) * 1.0 / NULLIF(COUNT(DISTINCT raceid), 0)"
        synonyms: [points per Grand Prix, average points per event, race points average]
        desc: "Total points divided by the number of distinct races, indicating average points scored per Grand Prix across all teams in scope."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, condition, outcome]
        role: SliceKey
      - id: status_group
        type: derived
        logic: "CASE WHEN LOWER(status) IN ('completed', 'finished', 'active') THEN 'Completed' ELSE 'Other' END"
        synonyms: [status category, status bucket, completion group]
        role: SliceKey
      - id: points_band
        type: derived
        logic: "CASE WHEN points IS NULL THEN 'Unknown' WHEN points = 0 THEN 'No Points' WHEN points <= 10 THEN 'Low (1-10)' WHEN points <= 25 THEN 'Mid (11-25)' ELSE 'High (26+)' END"
        synonyms: [points range, points tier, score bracket, points category]
        role: SliceKey
      - id: scored_points_flag
        type: derived
        logic: "CASE WHEN points > 0 THEN 'Scored' ELSE 'Did Not Score' END"
        synonyms: [scoring indicator, points scored flag, scored vs not scored]
        role: SliceKey
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team ID, constructor key, team identifier]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [Grand Prix ID, event ID, race identifier]
        role: MeasureCandidate
      - id: constructor_result_id
        type: derived
        logic: "constructorresultsid"
        synonyms: [result ID, constructor result key, record ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): The unique identifier for the constructor (team) associated with the record.
      - constructorresultsid (bigint): The unique identifier for an individual constructor result record.
      - points (double precision): The number of points awarded to a participant for performance in a race or event.
      - raceid (bigint): The unique identifier for the race event to which the record belongs.
      - status (text): The current state or outcome label of the record, such as an active, completed, or failed condition.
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
      - id: constructor_count
        expr: "COUNT(constructorid)"
        synonyms: [number of constructors, team count, total teams, constructor total]
        desc: "Total number of constructor records in the directory."
      - id: distinct_nationality_count
        expr: "COUNT(DISTINCT nationality)"
        synonyms: [nationality count, number of countries, distinct countries represented]
        desc: "Number of distinct countries or nations under which constructors are registered."
      - id: distinct_constructor_name_count
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique team names, distinct team count, number of team names]
        desc: "Number of unique official constructor team names."
      - id: distinct_constructor_ref_count
        expr: "COUNT(DISTINCT constructorref)"
        synonyms: [unique reference codes, distinct constructor codes, constructor ref count]
        desc: "Number of unique constructor reference codes, used to verify identifier uniqueness."
      - id: constructors_with_wikipedia_link_count
        expr: "COUNT(CASE WHEN url LIKE '%wikipedia.org%' THEN constructorid END)"
        synonyms: [wikipedia linked teams, teams with wiki page, constructors with wiki reference]
        desc: "Number of constructor records whose external reference URL points to a Wikipedia page."
    dimensions:
      - id: nationality
        type: physical
        column: "nationality"
        column_in_sql: "nationality"
        synonyms: [country, home nation, country of origin]
        role: SliceKey
      - id: constructor_name
        type: derived
        logic: "name"
        synonyms: [team name, constructor, team, manufacturer name]
        role: SliceKey
      - id: constructor_ref
        type: derived
        logic: "constructorref"
        synonyms: [constructor code, team ref, external constructor key]
        role: SliceKey
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, constructor key, constructor number]
        role: MeasureCandidate
      - id: constructor_name_initial
        type: derived
        logic: "UPPER(LEFT(name, 1))"
        synonyms: [name letter, alphabetical group, team initial]
        role: SliceKey
      - id: reference_source_type
        type: derived
        logic: "CASE WHEN url LIKE '%wikipedia.org%' THEN 'Wikipedia' ELSE 'Other' END"
        synonyms: [reference type, source category, link type]
        role: SliceKey
      - id: nationality_group
        type: derived
        logic: "CASE WHEN nationality = 'British' THEN 'British' ELSE 'Non-British' END"
        synonyms: [british vs international, country group, home nation group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): The unique numeric identifier for each constructor record in the database.
      - constructorref (text): A unique text-based reference code that identifies the constructor in external systems or data sources.
      - name (text): The official name of the constructor team.
      - nationality (text): The country or nation under which the constructor is registered or identified.
        values: 'British' (85) = Constructor registered in the United Kingdom; 'American' (39) = Constructor registered in the United States; 'Italian' (29) = Constructor registered in Italy; 'French' (12) = Constructor registered in France; 'German' (10) = Constructor registered in Germany; 'Japanese' (5) = Constructor registered in Japan; 'Swiss' (4) = Constructor registered in Switzerland; 'Dutch' (3) = Constructor registered in the Netherlands; 'South African' (3) = Constructor registered in South Africa; 'Russian' (2) = Constructor registered in Russia; 'Canadian' (2) = Constructor registered in Canada; 'Malaysian' (2) = Constructor registered in Malaysia; 'Brazilian' (1) = Constructor registered in Brazil; 'Belgium' (1) = Constructor registered in Belgium (label lacks '-n'); 'Irish' (1) = Constructor registered in Ireland; 'Spanish' (1) = Constructor registered in Spain; 'Mexican' (1) = Constructor registered in Mexico; 'Rhodesian' (1) = Constructor from former Rhodesia, now Zimbabwe; 'Hong Kong' (1) = Constructor registered in Hong Kong; 'Austrian' (1) = Constructor registered in Austria; 'East German' (1) = Constructor from former East Germany (GDR); 'New Zealand' (1) = Constructor registered in New Zealand; 'Australian' (1) = Constructor registered in Australia; 'Indian' (1) = Constructor registered in India
      - url (text): The web address of the constructor's external reference page, typically its Wikipedia article.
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
      - id: standings_record_count
        expr: "COUNT(constructorstandingsid)"
        synonyms: [record count, standings entries, number of standings rows]
        desc: "Count of constructor standings records (one per constructor per race)."
      - id: distinct_constructor_count
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, number of teams, constructor count]
        desc: "Number of distinct constructors (teams) appearing in the standings."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of races, events covered]
        desc: "Number of distinct races covered by the standings records."
      - id: max_cumulative_points
        expr: "MAX(points)"
        synonyms: [peak points, latest points total, season points]
        desc: "Highest cumulative championship points recorded in the selected scope, typically the season-end or latest total for a constructor."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [mean points, avg points, typical points]
        desc: "Average cumulative championship points across the selected standings records."
      - id: max_cumulative_wins
        expr: "MAX(wins)"
        synonyms: [peak wins, latest win total, season wins]
        desc: "Highest cumulative race wins recorded in the selected scope, typically the season-end or latest total for a constructor."
      - id: average_position
        expr: "AVG(position)"
        synonyms: [mean position, avg rank, average standing]
        desc: "Average numeric championship position across the selected standings records; lower is better."
      - id: leader_record_count
        expr: "COUNT(CASE WHEN position = 1 THEN constructorstandingsid END)"
        synonyms: [first place count, leader count, times leading]
        desc: "Number of standings records where the constructor was in first place."
      - id: podium_position_record_count
        expr: "COUNT(CASE WHEN position <= 3 THEN constructorstandingsid END)"
        synonyms: [podium standings count, top three count, top 3 finishes in standings]
        desc: "Number of standings records where the constructor was in the top three positions."
      - id: retired_status_record_count
        expr: "COUNT(CASE WHEN positiontext = 'R' THEN constructorstandingsid END)"
        synonyms: [retirement count, retired records, R status count]
        desc: "Number of standings records with a non-numeric 'R' (retired) position code."
      - id: win_bearing_record_share
        expr: "CAST(COUNT(CASE WHEN wins > 0 THEN constructorstandingsid END) AS REAL) / NULLIF(COUNT(constructorstandingsid), 0)"
        synonyms: [win rate in standings, percent of records with wins, win record ratio]
        desc: "Proportion of standings records where the constructor had at least one race win to date."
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
        synonyms: [team id, constructor key, team identifier]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [event id, grand prix id, race key]
        role: MeasureCandidate
      - id: championship_position
        type: derived
        logic: "position"
        synonyms: [standing, rank, league position]
        role: MeasureCandidate
      - id: position_text
        type: derived
        logic: "positiontext"
        synonyms: [position code, standing label, rank text]
        role: SliceKey
      - id: position_group
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Leader' WHEN position <= 3 THEN 'Podium Zone' WHEN position <= 5 THEN 'Top 5' WHEN position <= 10 THEN 'Points Midfield' ELSE 'Lower Table' END"
        synonyms: [standing tier, position band, table zone]
        role: SliceKey
      - id: is_championship_leader
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Leader' ELSE 'Not Leader' END"
        synonyms: [leader flag, first place flag, top of table]
        role: SliceKey
      - id: retirement_status
        type: derived
        logic: "CASE WHEN positiontext = 'R' THEN 'Retired' ELSE 'Classified' END"
        synonyms: [status flag, retired flag, classification status]
        role: SliceKey
      - id: has_race_wins
        type: derived
        logic: "CASE WHEN wins > 0 THEN 'Has Wins' ELSE 'No Wins' END"
        synonyms: [winner flag, has won, win status]
        role: SliceKey
      - id: cumulative_wins_band
        type: derived
        logic: "CASE WHEN wins = 0 THEN '0' WHEN wins BETWEEN 1 AND 5 THEN '1-5' WHEN wins BETWEEN 6 AND 20 THEN '6-20' WHEN wins BETWEEN 21 AND 50 THEN '21-50' ELSE '51+' END"
        synonyms: [win band, win tier, wins range]
        role: SliceKey
      - id: cumulative_points_band
        type: derived
        logic: "CASE WHEN points = 0 THEN '0' WHEN points < 100 THEN '1-99' WHEN points < 300 THEN '100-299' WHEN points < 600 THEN '300-599' ELSE '600+' END"
        synonyms: [points band, points tier, points range]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): The unique identifier of the constructor (team) associated with the standings record.
      - constructorstandingsid (bigint): The unique identifier of an individual constructor standings record.
      - points (double precision): The cumulative championship points earned by a constructor in the standings at a given point.
      - position (bigint): The numeric rank of a constructor in the championship standings at a given point.
        values: '1' (906) = Championship rank: first place; '2' (906) = Championship rank: second place; '3' (906) = Championship rank: third place; '4' (905) = Championship rank: fourth place; '5' (905) = Championship rank: fifth place; '6' (905) = Championship rank: sixth place; '7' (901) = Championship rank: seventh place; '8' (889) = Championship rank: eighth place; '9' (875) = Championship rank: ninth place; '10' (839) = Championship rank: tenth place; '11' (723) = Championship rank: eleventh place; '12' (497) = Championship rank: twelfth place; '13' (389) = Championship rank: thirteenth place; '14' (333) = Championship rank: fourteenth place; '15' (300) = Championship rank: fifteenth place; '16' (227) = Championship rank: sixteenth place; '17' (179) = Championship rank: seventeenth place; '18' (124) = Championship rank: eighteenth place; '19' (94) = Championship rank: nineteenth place; '20' (29) = Championship rank: twentieth place; '21' (3) = Championship rank: twenty-first place; '22' (1) = Championship rank: twenty-second place
      - positiontext (text): The textual representation of a constructor's championship standing position, including non-numeric codes such as 'R' for retired.
        values: '3' (906) = Championship standing: third place; '1' (906) = Championship standing: first place; '2' (906) = Championship standing: second place; '5' (905) = Championship standing: fifth place; '4' (905) = Championship standing: fourth place; '6' (905) = Championship standing: sixth place; '7' (901) = Championship standing: seventh place; '8' (889) = Championship standing: eighth place; '9' (875) = Championship standing: ninth place; '10' (839) = Championship standing: tenth place; '11' (706) = Championship standing: eleventh place; '12' (497) = Championship standing: twelfth place; '13' (389) = Championship standing: thirteenth place; '14' (333) = Championship standing: fourteenth place; '15' (300) = Championship standing: fifteenth place; '16' (227) = Championship standing: sixteenth place; '17' (179) = Championship standing: seventeenth place; '18' (124) = Championship standing: eighteenth place; '19' (94) = Championship standing: nineteenth place; '20' (29) = Championship standing: twentieth place; 'E' (17) = Excluded from championship standings; '21' (3) = Championship standing: twenty-first place; '22' (1) = Championship standing: twenty-second place
      - raceid (bigint): The unique identifier of the race event to which the standings record applies.
      - wins (bigint): The cumulative number of race victories recorded for a constructor in the championship standings at a given point.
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
      - id: driver_count
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [number of drivers, total drivers, driver total, roster size]
        desc: "Count of distinct driver records in the registry."
      - id: distinct_nationality_count
        expr: "COUNT(DISTINCT nationality)"
        synonyms: [nationality count, countries represented, national diversity]
        desc: "Number of distinct nationalities represented among the drivers."
      - id: distinct_driver_code_count
        expr: "COUNT(DISTINCT code)"
        synonyms: [driver code count, unique driver codes, abbreviation count]
        desc: "Number of distinct three-letter driver codes assigned."
      - id: distinct_permanent_number_count
        expr: "COUNT(DISTINCT number)"
        synonyms: [unique racing numbers, driver number count, permanent number count]
        desc: "Number of distinct permanent racing numbers assigned to drivers."
      - id: average_driver_age
        expr: "AVG(EXTRACT(YEAR FROM AGE(CURRENT_DATE, DATE(dob))))"
        synonyms: [mean driver age, avg age, average age of drivers]
        desc: "Average current age in whole years of drivers, computed from date of birth against the current date."
      - id: median_driver_age
        expr: "PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY EXTRACT(YEAR FROM AGE(CURRENT_DATE, DATE(dob))) NULLS LAST)"
        synonyms: [median age, middle driver age]
        desc: "Median current age in whole years of drivers."
      - id: oldest_driver_age
        expr: "MAX(EXTRACT(YEAR FROM AGE(CURRENT_DATE, DATE(dob))))"
        synonyms: [max driver age, maximum age, eldest driver age]
        desc: "Maximum current age in whole years among drivers in scope."
      - id: youngest_driver_age
        expr: "MIN(EXTRACT(YEAR FROM AGE(CURRENT_DATE, DATE(dob))))"
        synonyms: [min driver age, minimum age, youngest age]
        desc: "Minimum current age in whole years among drivers in scope."
      - id: average_birth_year
        expr: "AVG(EXTRACT(YEAR FROM DATE(dob)))"
        synonyms: [mean birth year, avg birth year, typical birth year]
        desc: "Average calendar year of birth of drivers in scope, useful for cohort comparisons."
      - id: earliest_birth_date
        expr: "MIN(DATE(dob))"
        synonyms: [oldest birth date, first birth date]
        desc: "Earliest date of birth among drivers in scope."
      - id: latest_birth_date
        expr: "MAX(DATE(dob))"
        synonyms: [most recent birth date, youngest birth date]
        desc: "Latest date of birth among drivers in scope."
    dimensions:
      - id: nationality
        type: physical
        column: "nationality"
        column_in_sql: "nationality"
        synonyms: [country, citizenship, driver nationality]
        role: SliceKey
      - id: driver_code
        type: derived
        logic: "code"
        synonyms: [driver abbreviation, three letter code, driver short code]
        role: SliceKey
      - id: driver_reference
        type: derived
        logic: "driverref"
        synonyms: [driver ref, driver key, external driver id]
        role: SliceKey
      - id: permanent_number
        type: derived
        logic: "number"
        synonyms: [racing number, driver number, car number]
        role: MeasureCandidate
      - id: birth_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(dob))"
        synonyms: [year of birth, birth yr, born year]
        role: MeasureCandidate
      - id: birth_decade
        type: derived
        logic: "FLOOR(EXTRACT(YEAR FROM DATE(dob)) / 10) * 10"
        synonyms: [birth generation, decade born, cohort decade]
        role: MeasureCandidate
      - id: birth_month
        type: derived
        logic: "EXTRACT(MONTH FROM DATE(dob))"
        synonyms: [month of birth, birth month number]
        role: MeasureCandidate
      - id: age_group
        type: derived
        logic: "CASE WHEN EXTRACT(YEAR FROM AGE(CURRENT_DATE, DATE(dob))) < 25 THEN 'Under 25' WHEN EXTRACT(YEAR FROM AGE(CURRENT_DATE, DATE(dob))) BETWEEN 25 AND 34 THEN '25-34' WHEN EXTRACT(YEAR FROM AGE(CURRENT_DATE, DATE(dob))) BETWEEN 35 AND 44 THEN '35-44' ELSE '45 and Over' END"
        synonyms: [age band, age bracket, driver age range]
        role: SliceKey
      - id: surname_initial
        type: derived
        logic: "UPPER(LEFT(surname, 1))"
        synonyms: [last name initial, alphabet group, surname letter]
        role: SliceKey
      - id: driver_full_name
        type: derived
        logic: "forename || ' ' || surname"
        synonyms: [driver name, full name, name of driver]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - code (text): The short three-letter abbreviation used to identify the driver (e.g., HAM).
      - dob (text): The date on which the driver was born.
      - driverid (bigint): The unique system-generated identifier for each driver record.
      - driverref (text): A unique text reference key used to identify the driver in external systems and URLs.
      - forename (text): The given first name of the driver.
      - nationality (text): The country of citizenship or national affiliation of the driver.
      - number (bigint): The permanent numeric identifier assigned to the driver for racing.
      - surname (text): The family name of the driver.
      - url (text): The web link to the driver's external biography page.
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
      - id: total_wins
        expr: "SUM(wins)"
        synonyms: [race wins, victories, wins count]
        desc: "Sum of cumulative race wins across the selected standings snapshots. Use with a single snapshot per driver and season (for example, the final race of a season) to avoid overcounting."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [points sum, championship points total, season points]
        desc: "Sum of championship points across the selected standings snapshots. Because points are cumulative, summing across multiple races for the same driver double-counts; use MAX or a final-snapshot filter f..."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [mean points, avg points per standing]
        desc: "Average championship points per standings snapshot, showing typical points accumulation level within the selected scope."
      - id: max_points
        expr: "MAX(points)"
        synonyms: [maximum points, highest points, season high points]
        desc: "Highest cumulative championship points recorded in the selected scope. For a driver and season, this equals the final season points total."
      - id: average_position
        expr: "AVG(position)"
        synonyms: [mean position, average rank, average standing]
        desc: "Average numeric championship position across standings snapshots. Lower values indicate stronger consistent performance."
      - id: best_position
        expr: "MIN(position)"
        synonyms: [top position, highest rank achieved, best standing]
        desc: "Best (lowest numeric) championship position achieved in the selected scope."
      - id: standings_record_count
        expr: "COUNT(driverstandingsid)"
        synonyms: [snapshot count, standings entries, record count]
        desc: "Number of driver standings snapshot records in the selected scope, typically equal to the number of race entries tracked."
      - id: distinct_driver_count
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, unique drivers, number of drivers]
        desc: "Number of unique drivers appearing in the selected standings scope."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, unique races, number of races]
        desc: "Number of unique races represented in the selected standings scope."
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
        synonyms: [standing position, rank, championship rank]
        role: MeasureCandidate
      - id: position_band
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Champion' WHEN position BETWEEN 2 AND 3 THEN 'Podium Contender' WHEN position BETWEEN 4 AND 10 THEN 'Top 10' WHEN position BETWEEN 11 AND 15 THEN 'Midfield' ELSE 'Lower Order' END"
        synonyms: [standing tier, position group, rank bracket]
        role: SliceKey
      - id: is_championship_leader
        type: derived
        logic: "CASE WHEN position = 1 THEN TRUE ELSE FALSE END"
        synonyms: [leader flag, is leading, first place flag]
        role: Dimension
      - id: position_text_category
        type: derived
        logic: "CASE WHEN positiontext REGEXP '^[0-9]+$' THEN 'Classified' ELSE 'Non-Classified' END"
        synonyms: [finish status, classification status, position status]
        role: SliceKey
      - id: position_text_code
        type: derived
        logic: "positiontext"
        synonyms: [finish code, result code, position label]
        role: SliceKey
      - id: has_race_win
        type: derived
        logic: "CASE WHEN wins > 0 THEN TRUE ELSE FALSE END"
        synonyms: [has won, winner flag, has victories]
        role: Dimension
      - id: win_count_band
        type: derived
        logic: "CASE WHEN wins = 0 THEN 'None' WHEN wins BETWEEN 1 AND 4 THEN 'Occasional' WHEN wins BETWEEN 5 AND 19 THEN 'Frequent' ELSE 'Dominant' END"
        synonyms: [win tier, victory band, win group]
        role: SliceKey
      - id: points_band
        type: derived
        logic: "CASE WHEN points = 0 THEN '0' WHEN points < 50 THEN '1-49' WHEN points < 150 THEN '50-149' WHEN points < 300 THEN '150-299' ELSE '300+' END"
        synonyms: [points tier, points group, points range]
        role: SliceKey
      - id: has_scored_points
        type: derived
        logic: "CASE WHEN points > 0 THEN TRUE ELSE FALSE END"
        synonyms: [has points, points scorer flag, scoring flag]
        role: Dimension
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, driver identifier]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race key, event identifier, grand prix id]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - driverid (bigint): The unique system identifier for a driver referenced in the standings record.
      - driverstandingsid (bigint): The unique system identifier for an individual driver standings record.
      - points (double precision): The total championship points accumulated by a driver in a given standings snapshot.
      - position (bigint): The numeric rank of a driver in the championship standings at the time of the record.
      - positiontext (text): The textual representation of a driver's standings position, including special codes for non-classified results.
      - raceid (bigint): The unique system identifier for the race event associated with the standings record.
      - wins (bigint): The cumulative number of race victories recorded for a driver in a given standings snapshot.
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
        synonyms: [number of circuits, total circuits, track count, venue count]
        desc: "Number of circuit records in the catalog."
      - id: distinct_country_count
        expr: "COUNT(DISTINCT country)"
        synonyms: [country count, number of countries, countries with circuits]
        desc: "Number of distinct countries that host at least one circuit."
      - id: distinct_location_count
        expr: "COUNT(DISTINCT location)"
        synonyms: [city count, number of locations, distinct cities]
        desc: "Number of distinct cities or local areas that host at least one circuit."
      - id: avg_elevation_meters
        expr: "AVG(alt)"
        synonyms: [mean altitude, average altitude, avg elevation, average height above sea level]
        desc: "Average elevation above sea level of circuits, in meters."
      - id: max_elevation_meters
        expr: "MAX(alt)"
        synonyms: [highest altitude, peak elevation, max altitude]
        desc: "Highest circuit elevation above sea level, in meters."
      - id: min_elevation_meters
        expr: "MIN(alt)"
        synonyms: [lowest altitude, min altitude, sea-level proximity]
        desc: "Lowest circuit elevation above sea level, in meters."
      - id: elevation_range_meters
        expr: "MAX(alt) - MIN(alt)"
        synonyms: [altitude spread, elevation span, altitude range]
        desc: "Difference between the highest and lowest circuit elevations, in meters."
      - id: avg_latitude
        expr: "AVG(lat)"
        synonyms: [mean latitude, centroid latitude]
        desc: "Mean north-south coordinate of circuits in decimal degrees, useful as a rough geographic centroid."
      - id: avg_longitude
        expr: "AVG(lng)"
        synonyms: [mean longitude, centroid longitude]
        desc: "Mean east-west coordinate of circuits in decimal degrees, useful as a rough geographic centroid."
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
        synonyms: [track name, venue name, circuit title]
        role: SliceKey
      - id: circuit_reference
        type: derived
        logic: "circuitref"
        synonyms: [circuit code, track code, circuit ref]
        role: SliceKey
      - id: elevation_band
        type: derived
        logic: "CASE WHEN alt < 100 THEN '0-99 m' WHEN alt < 500 THEN '100-499 m' WHEN alt < 1000 THEN '500-999 m' ELSE '1000+ m' END"
        synonyms: [altitude band, elevation group, altitude category]
        role: SliceKey
      - id: northern_southern_hemisphere
        type: derived
        logic: "CASE WHEN lat >= 0 THEN 'Northern Hemisphere' ELSE 'Southern Hemisphere' END"
        synonyms: [hemisphere ns, north south hemisphere, latitude hemisphere]
        role: SliceKey
      - id: eastern_western_hemisphere
        type: derived
        logic: "CASE WHEN lng >= 0 THEN 'Eastern Hemisphere' ELSE 'Western Hemisphere' END"
        synonyms: [hemisphere ew, east west hemisphere, longitude hemisphere]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - alt (bigint) [unit: m]: The elevation of the circuit above sea level, typically measured in meters.
      - circuitid (bigint): The unique numeric identifier for a circuit record.
      - circuitref (text): A short, unique text code that references the circuit in source systems and data feeds.
      - country (text): The country in which the circuit is situated.
      - lat (double precision): The north-south geographic coordinate of the circuit's location in decimal degrees.
      - lng (double precision): The east-west geographic coordinate of the circuit's location in decimal degrees.
      - location (text): The city or local area where the circuit is located.
      - name (text): The official name of the circuit.
      - url (text): The web address of the external page with further information about the circuit.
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
      - id: total_laps
        expr: "COUNT(*)"
        synonyms: [lap count, number of laps, lap records, lap entries]
        desc: "Count of lap timing records."
      - id: total_lap_time_ms
        expr: "SUM(milliseconds)"
        synonyms: [cumulative lap time, total race time ms, sum of lap times]
        desc: "Sum of elapsed lap time in milliseconds across all selected laps."
      - id: avg_lap_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [mean lap time, average pace ms, avg lap duration]
        desc: "Mean lap duration in milliseconds. Use for pace comparisons across drivers, races, or periods."
      - id: avg_lap_time_seconds
        expr: "AVG(milliseconds) / 1000.0"
        synonyms: [average lap time sec, mean lap seconds, avg pace seconds]
        desc: "Mean lap duration converted to seconds."
      - id: median_lap_time_ms
        expr: "PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY milliseconds NULLS LAST)"
        synonyms: [median pace, typical lap time, p50 lap time]
        desc: "Middle lap duration in milliseconds, less sensitive to outliers such as safety car or pit laps."
      - id: fastest_lap_time_ms
        expr: "MIN(milliseconds)"
        synonyms: [best lap time, quickest lap, minimum lap time, fastest lap]
        desc: "Minimum lap duration in milliseconds within the selected scope."
      - id: slowest_lap_time_ms
        expr: "MAX(milliseconds)"
        synonyms: [worst lap time, longest lap, maximum lap time]
        desc: "Maximum lap duration in milliseconds within the selected scope, often a pit or safety car lap."
      - id: lap_time_std_dev_ms
        expr: "STDDEV_SAMP(milliseconds)"
        synonyms: [lap time consistency, pace variability, lap time volatility]
        desc: "Sample standard deviation of lap times in milliseconds. Lower values indicate more consistent pace."
      - id: avg_running_position
        expr: "AVG(position)"
        synonyms: [average position, mean race position, avg rank]
        desc: "Mean running race position across the selected laps. Lower values indicate stronger race performance."
      - id: best_running_position
        expr: "MIN(position)"
        synonyms: [best position, peak position, highest rank reached]
        desc: "Highest (numerically lowest) running position reached within the selected laps."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, number of drivers, unique drivers]
        desc: "Count of unique drivers with lap records in the selected scope."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of races, unique races]
        desc: "Count of unique races with lap records in the selected scope."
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
        synonyms: [lap, lap index, lap sequence]
        role: MeasureCandidate
      - id: running_position
        type: derived
        logic: "position"
        synonyms: [race position, lap position, rank at lap]
        role: MeasureCandidate
      - id: position_group
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Winner (P1)' WHEN position BETWEEN 2 AND 3 THEN 'Podium (P2-P3)' WHEN position BETWEEN 4 AND 10 THEN 'Points (P4-P10)' WHEN position BETWEEN 11 AND 15 THEN 'Midfield (P11-P15)' ELSE 'Back Markers (P16+)' END"
        synonyms: [position band, finishing tier, rank group]
        role: SliceKey
      - id: race_phase
        type: derived
        logic: "CASE WHEN lap = 1 THEN 'Race Start (Lap 1)' WHEN lap BETWEEN 2 AND 10 THEN 'Early (Laps 2-10)' WHEN lap BETWEEN 11 AND 25 THEN 'Middle (Laps 11-25)' ELSE 'Late (Laps 26+)' END"
        synonyms: [lap phase, race stage, race segment]
        role: SliceKey
      - id: lap_time_band
        type: derived
        logic: "CASE WHEN milliseconds < 80000 THEN 'Under 80s' WHEN milliseconds < 90000 THEN '80s to 90s' WHEN milliseconds < 100000 THEN '90s to 100s' WHEN milliseconds < 120000 THEN '100s to 120s' ELSE '120s and above' END"
        synonyms: [lap duration band, lap time range, pace bucket]
        role: SliceKey
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, driver code, driver reference id]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race key, grand prix id, event id]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - driverid (bigint): The unique identifier of the driver associated with the lap record.
      - lap (bigint): The sequential lap number within a race for a given driver's timing record.
      - milliseconds (bigint) [unit: ms]: The elapsed duration of a lap or race event expressed in milliseconds.
      - position (bigint): The driver's running rank in the race at the time the lap was completed.
        values: '1' (23,911) = Leading the race when lap completed; '2' (23,911) = Second place when lap completed; '3' (23,904) = Third place when lap completed; '4' (23,891) = Fourth place when lap completed; '5' (23,865) = Fifth place when lap completed; '6' (23,825) = Sixth place when lap completed; '7' (23,678) = Seventh place when lap completed; '8' (23,610) = Eighth place when lap completed; '9' (23,474) = Ninth place when lap completed; '10' (23,249) = Tenth place when lap completed; '11' (22,883) = Eleventh place when lap completed; '12' (22,355) = Twelfth place when lap completed; '13' (21,610) = Thirteenth place when lap completed; '14' (20,739) = Fourteenth place when lap completed; '15' (19,707) = Fifteenth place when lap completed; '16' (18,134) = Sixteenth place when lap completed; '17' (16,264) = Seventeenth place when lap completed; '18' (13,673) = Eighteenth place when lap completed; '19' (10,942) = Nineteenth place when lap completed; '20' (7,709) = Twentieth place when lap completed; '21' (4,655) = Twenty-first place when lap completed; '22' (2,701) = Twenty-second place when lap completed; '23' (1,116) = Twenty-third place when lap completed; '24' (563) = Twenty-fourth place when lap completed
      - raceid (bigint): The unique identifier of the race event to which the lap record belongs.
      - time (text) [unit: mm:ss.SSS]: The formatted elapsed time of a lap or race event as recorded in text form.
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
        synonyms: [number of races, total races, Grand Prix count, event count]
        desc: "Total number of race events in the selected scope."
      - id: distinct_circuit_count
        expr: "COUNT(DISTINCT circuitid)"
        synonyms: [unique circuits, number of venues, distinct venues, circuit count]
        desc: "Number of unique circuits that hosted at least one race in the selected scope."
      - id: season_count
        expr: "COUNT(DISTINCT year)"
        synonyms: [number of seasons, distinct seasons, championship years]
        desc: "Number of distinct championship seasons represented in the selected scope."
      - id: avg_races_per_season
        expr: "COUNT(raceid) * 1.0 / NULLIF(COUNT(DISTINCT year), 0)"
        synonyms: [avg calendar size, races per season, average season length]
        desc: "Average number of races held per championship season in the selected scope."
      - id: avg_round_number
        expr: "AVG(round)"
        synonyms: [mean round, average round position, average race round]
        desc: "Average sequential round number of races within their seasons."
      - id: max_round_number
        expr: "MAX(round)"
        synonyms: [final round, longest calendar round, max round]
        desc: "Highest round number reached within the selected scope, indicating the longest season calendar."
      - id: first_season_year
        expr: "MIN(year)"
        synonyms: [start year, earliest season, first championship year]
        desc: "Earliest championship season year in the selected scope."
      - id: last_season_year
        expr: "MAX(year)"
        synonyms: [end year, latest season, most recent championship year]
        desc: "Latest championship season year in the selected scope."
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
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race key, event id, race identifier]
        role: MeasureCandidate
      - id: season_year
        type: derived
        logic: "year"
        synonyms: [season, championship year, year]
        role: MeasureCandidate
      - id: season_decade
        type: derived
        logic: "CAST(FLOOR(year / 10) * 10 AS TEXT) || 's'"
        synonyms: [decade, season decade group, era decade]
        role: SliceKey
      - id: season_era
        type: derived
        logic: "CASE WHEN year < 1960 THEN 'Early Era (pre-1960)' WHEN year < 1980 THEN 'Classic Era (1960-1979)' WHEN year < 2000 THEN 'Modern Era (1980-1999)' WHEN year < 2015 THEN 'Turbo Hybrid Transition (2000-2014)' ELSE 'Hybrid Era (2015+)' END"
        synonyms: [era, historical period, regulation era]
        role: SliceKey
      - id: race_name
        type: derived
        logic: "name"
        synonyms: [Grand Prix name, event name, race title, GP name]
        role: SliceKey
      - id: circuit_id
        type: derived
        logic: "circuitid"
        synonyms: [venue id, track id, circuit key]
        role: MeasureCandidate
      - id: round_number
        type: derived
        logic: "round"
        synonyms: [round, race number, calendar position, season round]
        role: MeasureCandidate
      - id: race_date
        type: derived
        logic: "DATE(date)"
        synonyms: [event date, date of race, race day]
        role: TimeIndex
      - id: race_month
        type: derived
        logic: "EXTRACT(MONTH FROM DATE(date))"
        synonyms: [month, race month number, scheduling month]
        role: MeasureCandidate
      - id: race_start_hour
        type: derived
        logic: "EXTRACT(HOUR FROM TIME(SUBSTRING(time, 1, 8)))"
        synonyms: [start hour, local start hour, race time hour]
        role: MeasureCandidate
      - id: race_start_time_band
        type: derived
        logic: "CASE WHEN EXTRACT(HOUR FROM TIME(SUBSTRING(time, 1, 8))) < 12 THEN 'Morning' WHEN EXTRACT(HOUR FROM TIME(SUBSTRING(time, 1, 8))) < 17 THEN 'Afternoon' ELSE 'Evening' END"
        synonyms: [start time band, time of day, daypart]
        role: SliceKey
      - id: race_wiki_url
        type: derived
        logic: "url"
        synonyms: [reference link, race page URL, source link]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - circuitid (bigint): The unique identifier for the circuit where the race is held.
      - date (text): The calendar date on which the race took place.
      - name (text): The official name of the race event or Grand Prix.
      - raceid (bigint): The unique identifier for a single race event.
      - round (bigint): The sequential round number of the race within its championship season.
        values: '1' (68) = Season's first race of the year; '7' (68) = Season's seventh race of the year; '6' (68) = Season's sixth race of the year; '4' (68) = Season's fourth race of the year; '2' (68) = Season's second race of the year; '5' (68) = Season's fifth race of the year; '3' (68) = Season's third race of the year; '8' (66) = Season's eighth race of the year; '9' (61) = Season's ninth race of the year; '10' (56) = Season's tenth race of the year; '11' (52) = Season's eleventh race of the year; '12' (48) = Season's twelfth race of the year; '13' (46) = Season's thirteenth race of the year; '14' (45) = Season's fourteenth race of the year; '15' (43) = Season's fifteenth race of the year; '16' (38) = Season's sixteenth race of the year; '17' (20) = Season's seventeenth race of the year; '18' (12) = Season's eighteenth race of the year; '19' (9) = Season's nineteenth race of the year; '20' (3) = Season's twentieth race of the year; '21' (1) = Season's twenty-first race of the year
      - time (text): The scheduled local start time of the race on the event date.
      - url (text): The web link to the external reference page for the race event.
      - year (bigint): The championship season year in which the race was held.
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
      - id: total_points
        expr: "SUM(points)"
        synonyms: [points total, championship points, season points]
        desc: "Sum of championship points earned across all selected race results."
      - id: average_points_per_result
        expr: "AVG(points)"
        synonyms: [mean points, points per start, avg points]
        desc: "Average championship points earned per race result."
      - id: total_laps
        expr: "SUM(laps)"
        synonyms: [laps total, laps driven, lap count]
        desc: "Sum of laps completed across all selected race results."
      - id: average_laps_per_result
        expr: "AVG(laps)"
        synonyms: [avg laps, mean laps completed]
        desc: "Average number of laps completed per race result."
      - id: total_race_time_ms
        expr: "SUM(milliseconds)"
        synonyms: [total race duration, cumulative race time]
        desc: "Sum of elapsed race time in milliseconds across all selected results where time is recorded."
      - id: average_race_time_seconds
        expr: "AVG(milliseconds) / 1000.0"
        synonyms: [avg race duration, mean race time seconds]
        desc: "Average elapsed race time in seconds for results where milliseconds is recorded."
      - id: average_fastest_lap_speed
        expr: "AVG(CAST(NULLIF(fastestlapspeed, '') AS REAL))"
        synonyms: [avg fastest lap speed, mean top lap speed, average lap speed]
        desc: "Average speed of the fastest lap, converted from text to a numeric value (km/h or mph depending on source)."
      - id: average_fastest_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(fastestlaptime, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(fastestlaptime, ''), ':', 2) AS REAL))"
        synonyms: [avg fastest lap, mean best lap seconds, average quickest lap]
        desc: "Average fastest lap time in seconds, parsed from text formatted as M:SS.sss."
      - id: result_count
        expr: "COUNT(resultid)"
        synonyms: [starts, number of entries, race starts]
        desc: "Number of race result records (starts) in the selection."
      - id: distinct_driver_count
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, unique drivers, number of drivers]
        desc: "Number of unique drivers appearing in the selected results."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of grands prix, events count]
        desc: "Number of unique race events represented in the selected results."
      - id: win_count
        expr: "COUNT(CASE WHEN position = 1 THEN resultid END)"
        synonyms: [wins, race wins, victories]
        desc: "Number of results where the official finishing position is 1."
      - id: win_rate
        expr: "COUNT(CASE WHEN position = 1 THEN resultid END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [win percentage, win ratio, victory rate]
        desc: "Share of race results that ended in a win."
      - id: podium_count
        expr: "COUNT(CASE WHEN position <= 3 THEN resultid END)"
        synonyms: [podiums, top three finishes, podium finishes]
        desc: "Number of results where the official finishing position is 1, 2, or 3."
      - id: podium_rate
        expr: "COUNT(CASE WHEN position <= 3 THEN resultid END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [podium percentage, podium ratio, top three rate]
        desc: "Share of race results that finished in the top three."
      - id: points_scoring_count
        expr: "COUNT(CASE WHEN points > 0 THEN resultid END)"
        synonyms: [points finishes, scoring finishes, points scoring races]
        desc: "Number of results that earned at least one championship point."
      - id: points_scoring_rate
        expr: "COUNT(CASE WHEN points > 0 THEN resultid END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [points finish rate, scoring percentage]
        desc: "Share of race results that earned at least one championship point."
      - id: not_classified_count
        expr: "COUNT(CASE WHEN position IS NULL THEN resultid END)"
        synonyms: [DNF count, retirements, did not finish count]
        desc: "Number of results with no official finishing position (retired, disqualified, or not classified)."
      - id: not_classified_rate
        expr: "COUNT(CASE WHEN position IS NULL THEN resultid END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [DNF rate, retirement rate, attrition rate]
        desc: "Share of race results with no official finishing position."
      - id: average_finish_position
        expr: "AVG(position)"
        synonyms: [mean finish, avg finishing position, average finish]
        desc: "Average official finishing position across classified results only."
      - id: average_grid_position
        expr: "AVG(grid)"
        synonyms: [avg starting position, mean grid slot, average qualifying position]
        desc: "Average starting grid position across all results."
      - id: average_positions_gained
        expr: "AVG(CASE WHEN grid > 0 THEN grid - positionorder END)"
        synonyms: [average places gained, avg positions gained, grid to finish change]
        desc: "Average places gained from grid to finish, using only results with a valid grid position and finishing order."
      - id: fastest_lap_count
        expr: "COUNT(CASE WHEN rank = 1 THEN resultid END)"
        synonyms: [fastest laps, best lap count, quickest lap count]
        desc: "Number of results where the driver recorded the fastest lap of the race (rank 1)."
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
      - id: finish_position
        type: derived
        logic: "position"
        synonyms: [final position, official position, race position]
        role: MeasureCandidate
      - id: finish_position_text
        type: derived
        logic: "positiontext"
        synonyms: [position label, finish code, position text]
        role: SliceKey
      - id: finishing_order
        type: derived
        logic: "positionorder"
        synonyms: [sort order, result order, running order]
        role: MeasureCandidate
      - id: position_group
        type: derived
        logic: "CASE WHEN position IS NULL THEN 'Not Classified' WHEN position = 1 THEN 'Winner' WHEN position <= 3 THEN 'Podium' WHEN position <= 10 THEN 'Points Zone' ELSE 'Outside Points' END"
        synonyms: [result band, finish bracket, position category]
        role: SliceKey
      - id: is_podium
        type: derived
        logic: "CASE WHEN position <= 3 THEN 'Yes' ELSE 'No' END"
        synonyms: [podium flag, top three flag]
        role: SliceKey
      - id: classification_status
        type: derived
        logic: "CASE WHEN position IS NOT NULL THEN 'Classified' ELSE 'Not Classified' END"
        synonyms: [finish classification, finished flag, DNF flag]
        role: SliceKey
      - id: points_scored_flag
        type: derived
        logic: "CASE WHEN points > 0 THEN 'Scored' ELSE 'No Points' END"
        synonyms: [scoring flag, points earned flag]
        role: SliceKey
      - id: grid_position
        type: derived
        logic: "grid"
        synonyms: [starting position, qualifying position, start position]
        role: MeasureCandidate
      - id: grid_band
        type: derived
        logic: "CASE WHEN grid = 0 THEN 'Pit Lane' WHEN grid <= 2 THEN 'Front Row' WHEN grid <= 5 THEN 'Top Five' WHEN grid <= 10 THEN 'Top Ten' ELSE 'Back of Grid' END"
        synonyms: [start band, grid bracket, starting bracket]
        role: SliceKey
      - id: car_number
        type: derived
        logic: "number"
        synonyms: [race number, driver number, car no]
        role: MeasureCandidate
      - id: fastest_lap_rank
        type: derived
        logic: "rank"
        synonyms: [fastest lap position, lap time rank]
        role: MeasureCandidate
      - id: fastest_lap_number
        type: derived
        logic: "fastestlap"
        synonyms: [fastest lap lap, best lap number]
        role: MeasureCandidate
      - id: race_time_text
        type: derived
        logic: "time"
        synonyms: [finish time, gap to winner, time gap]
        role: SliceKey
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, driver reference id]
        role: MeasureCandidate
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, team key, manufacturer id]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [event id, grand prix id, race key]
        role: MeasureCandidate
      - id: status_id
        type: derived
        logic: "statusid"
        synonyms: [result status key, finish status id, retirement status id]
        role: MeasureCandidate
      - id: result_id
        type: derived
        logic: "resultid"
        synonyms: [result key, record id]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): Foreign key referencing the constructor (team) that entered the car in this race result.
      - driverid (bigint): Foreign key referencing the driver who competed in this race result.
      - fastestlap (bigint): The lap number on which the driver recorded their fastest lap time during the race.
      - fastestlapspeed (text) [unit: km/h]: The average speed, typically in km/h or mph, recorded during the driver's fastest lap, stored as text.
      - fastestlaptime (text) [unit: m:ss.SSS]: The duration of the driver's quickest lap in the race, formatted as text (for example, 1:32.456).
      - grid (bigint): The grid position from which the driver started the race, based on qualifying performance.
      - laps (bigint): The total number of laps the driver completed during the race.
      - milliseconds (bigint) [unit: ms]: The total elapsed race time for the driver in milliseconds, where available.
      - number (bigint): The race car number displayed by the driver during this race event.
      - points (double precision): The number of championship points the driver earned from this race result.
      - position (bigint): The driver's official finishing position in the race, where null indicates the driver did not finish or was not classified.
      - positionorder (bigint): The numeric finishing order of the driver, used for sorting results including non-finishers.
      - positiontext (text): The textual representation of the driver's finishing position, including codes for non-finishing outcomes such as R, D, or W.
      - raceid (bigint): Foreign key referencing the race event to which this result belongs.
      - rank (bigint): The driver's ranking by fastest lap time relative to all other drivers in the same race.
        values: '5' (256) = Fifth-quickest fastest lap in the race; '4' (256) = Fourth-quickest fastest lap in the race; '6' (256) = Sixth-quickest fastest lap in the race; '3' (256) = Third-quickest fastest lap in the race; '2' (256) = Second-quickest fastest lap in the race; '1' (256) = Quickest fastest lap in the race; '9' (255) = Ninth-quickest fastest lap in the race; '7' (255) = Seventh-quickest fastest lap in the race; '10' (255) = Tenth-quickest fastest lap in the race; '12' (255) = Twelfth-quickest fastest lap in the race; '11' (255) = Eleventh-quickest fastest lap in the race; '13' (255) = Thirteenth-quickest fastest lap in the race; '14' (254) = Fourteenth-quickest fastest lap in the race; '8' (254) = Eighth-quickest fastest lap in the race; '15' (254) = Fifteenth-quickest fastest lap in the race; '16' (253) = Sixteenth-quickest fastest lap in the race; '17' (247) = Seventeenth-quickest fastest lap in the race; '18' (242) = Eighteenth-quickest fastest lap in the race; '19' (223) = Nineteenth-quickest fastest lap in the race; '20' (195) = Twentieth-quickest fastest lap in the race; '0' (143) = No fastest-lap ranking recorded, likely no lap time set; '21' (121) = Twenty-first-quickest fastest lap in the race; '22' (90) = Twenty-second-quickest fastest lap in the race; '23' (42) = Twenty-third-quickest fastest lap in the race; '24' (27) = Twenty-fourth-quickest fastest lap in the race
      - resultid (bigint): The unique primary key identifying an individual driver's result record for a single race.
      - statusid (bigint): Foreign key referencing the status lookup that records how a race result ended, such as finished, retired, or lapped.
      - time (text) [unit: s]: The finishing time or time gap to the winner for the driver, stored as formatted text.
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
        synonyms: [number of pit stops, stop count, pit stop events]
        desc: "Count of recorded pit stop events."
      - id: avg_pit_stop_milliseconds
        expr: "AVG(milliseconds)"
        synonyms: [average pit stop time, mean stop duration, avg stop time ms]
        desc: "Average elapsed pit stop time in milliseconds."
      - id: median_pit_stop_milliseconds
        expr: "PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY milliseconds NULLS LAST)"
        synonyms: [median stop time, typical pit stop time, p50 stop duration]
        desc: "Median elapsed pit stop time in milliseconds, less sensitive to outlier stops such as penalties or problems."
      - id: fastest_pit_stop_milliseconds
        expr: "MIN(milliseconds)"
        synonyms: [best pit stop time, minimum stop duration, quickest stop]
        desc: "Minimum recorded pit stop duration in milliseconds."
      - id: slowest_pit_stop_milliseconds
        expr: "MAX(milliseconds)"
        synonyms: [worst pit stop time, maximum stop duration, longest stop]
        desc: "Maximum recorded pit stop duration in milliseconds."
      - id: avg_pit_stop_seconds
        expr: "AVG(CAST(duration AS REAL(10, 3)))"
        synonyms: [average stop seconds, mean pit time in seconds, avg duration s]
        desc: "Average pit stop duration in seconds, computed by casting the text duration column to a numeric type. Assumes duration is stored as a plain seconds value such as 23.227."
      - id: total_pit_lane_time_seconds
        expr: "SUM(CAST(duration AS REAL(10, 3)))"
        synonyms: [total stop time, cumulative pit time, sum of stop durations]
        desc: "Sum of all pit stop durations in seconds, cast from the text duration column."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of races, races with stops]
        desc: "Number of distinct races that have at least one recorded pit stop."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, number of drivers, drivers who pitted]
        desc: "Number of distinct drivers with at least one recorded pit stop."
      - id: avg_stops_per_driver_race
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT CONCAT(raceid, '-', driverid)), 0)"
        synonyms: [stops per race, average number of pit stops, pit frequency]
        desc: "Average number of pit stops per driver-race combination."
      - id: max_stop_number
        expr: "MAX(stop)"
        synonyms: [highest stop number, max stops in a race]
        desc: "Highest sequential stop number recorded for any driver in any race."
      - id: avg_lap_of_pit_stop
        expr: "AVG(lap)"
        synonyms: [mean pit lap, average stop lap, typical pit window lap]
        desc: "Average lap number on which pit stops occurred."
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
      - id: raceid
        type: physical
        column: "raceid"
        column_in_sql: "raceid"
        synonyms: [race identifier, grand prix id]
        role: MeasureCandidate
      - id: driverid
        type: physical
        column: "driverid"
        column_in_sql: "driverid"
        synonyms: [driver identifier, driver key]
        role: MeasureCandidate
      - id: stop_number
        type: derived
        logic: "stop"
        synonyms: [pit stop sequence, stop sequence, nth stop]
        role: MeasureCandidate
      - id: stop_number_group
        type: derived
        logic: "CASE WHEN stop = 1 THEN 'First Stop' WHEN stop = 2 THEN 'Second Stop' ELSE 'Third or Later Stop' END"
        synonyms: [stop category, strategy stop group]
        role: SliceKey
      - id: race_lap_phase
        type: derived
        logic: "CASE WHEN lap <= 10 THEN 'Early (Laps 1-10)' WHEN lap <= 30 THEN 'Mid (Laps 11-30)' ELSE 'Late (Lap 31+)' END"
        synonyms: [pit window phase, race stage, lap range]
        role: SliceKey
      - id: stop_duration_band
        type: derived
        logic: "CASE WHEN milliseconds < 20000 THEN 'Under 20 Seconds' WHEN milliseconds < 25000 THEN '20 to 25 Seconds' WHEN milliseconds < 30000 THEN '25 to 30 Seconds' ELSE '30 Seconds or More' END"
        synonyms: [stop speed band, pit time category, stop performance tier]
        role: SliceKey
      - id: pit_stop_clock_time
        type: derived
        logic: "time"
        synonyms: [event time, timestamp of stop, clock time]
        role: SliceKey
      - id: pit_stop_hour_of_day
        type: derived
        logic: "SUBSTRING(time, 1, 2)"
        synonyms: [stop hour, hour of stop, time of day bucket]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - driverid (bigint): The unique system identifier for the driver associated with the record.
      - duration (text) [unit: seconds]: The length of the event expressed as a text value, such as a formatted lap or pit stop time (stored as text, so it must be cast before numeric aggregation).
      - lap (bigint): The sequential lap number within a race in which the event occurred.
      - milliseconds (bigint) [unit: ms]: The elapsed duration of the event, recorded in milliseconds.
      - raceid (bigint): The unique system identifier for the race in which the event occurred.
      - stop (bigint): The sequential number of the pit stop for a driver during a given race.
        values: '1' (2,680) = First pit stop made by the driver in the race; '2' (2,097) = Second pit stop made by the driver in the race; '3' (966) = Third pit stop made by the driver in the race; '4' (251) = Fourth pit stop made by the driver in the race; '5' (63) = Fifth pit stop made by the driver in the race; '6' (13) = Sixth pit stop made by the driver in the race
      - time (text): The time-of-day or clock timestamp at which the event was recorded, stored as text.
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
      - id: season_count
        expr: "COUNT(*)"
        synonyms: [number of seasons, total seasons, championship count]
        desc: "Total number of season records in the table."
      - id: distinct_season_years
        expr: "COUNT(DISTINCT year)"
        synonyms: [unique years, distinct years covered, years with seasons]
        desc: "Number of unique calendar years that have a season record."
      - id: first_season_year
        expr: "MIN(year)"
        synonyms: [start year, earliest season, first year]
        desc: "Earliest calendar year in the seasons table."
      - id: latest_season_year
        expr: "MAX(year)"
        synonyms: [end year, most recent season, last year]
        desc: "Most recent calendar year in the seasons table."
      - id: season_span_years
        expr: "MAX(year) - MIN(year) + 1"
        synonyms: [years covered, history length, era length]
        desc: "Number of calendar years from the first to the latest season, inclusive."
      - id: distinct_season_urls
        expr: "COUNT(DISTINCT url)"
        synonyms: [unique links, distinct reference urls, unique season urls]
        desc: "Number of unique URLs referenced by season records; useful for checking whether each season has its own reference link."
    dimensions:
      - id: season_year
        type: derived
        logic: "year"
        synonyms: [year, season, championship year]
        role: MeasureCandidate
      - id: season_decade
        type: derived
        logic: "FLOOR(year / 10) * 10"
        synonyms: [decade, season decade start, decade bucket]
        role: MeasureCandidate
      - id: season_era
        type: derived
        logic: "CASE WHEN year < 1960 THEN 'Pre-1960' WHEN year < 1980 THEN '1960-1979' WHEN year < 2000 THEN '1980-1999' WHEN year < 2020 THEN '2000-2019' ELSE '2020 onward' END"
        synonyms: [era, historical era, season period]
        role: SliceKey
      - id: season_year_label
        type: derived
        logic: "CAST(year AS TEXT)"
        synonyms: [season label, year text, season name]
        role: SliceKey
      - id: season_reference_host
        type: derived
        logic: "SPLIT_PART(url, '/', 3)"
        synonyms: [source website, url domain, reference domain]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - url (text): The web address (Uniform Resource Locator) associated with the record.
      - year (bigint): The calendar year to which the record belongs.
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
      - id: total_qualifying_results
        expr: "COUNT(qualifyid)"
        synonyms: [qualifying entries, number of qualifying results, grid entries]
        desc: "Count of qualifying result records (one per driver per race)."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, unique drivers, number of drivers]
        desc: "Number of unique drivers who took part in qualifying."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of races, unique races]
        desc: "Number of unique race events with qualifying data."
      - id: distinct_constructors
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, unique teams, number of constructors]
        desc: "Number of unique constructors (teams) entering qualifying cars."
      - id: pole_position_count
        expr: "COUNT(CASE WHEN position = 1 THEN qualifyid END)"
        synonyms: [poles, pole count, pole positions]
        desc: "Number of qualifying results where the driver finished in position 1 (pole position)."
      - id: top_10_count
        expr: "COUNT(CASE WHEN position <= 10 THEN qualifyid END)"
        synonyms: [top ten qualifiers, Q3 starters, top 10 grid count]
        desc: "Number of qualifying results with a grid position of 10 or better."
      - id: average_grid_position
        expr: "AVG(position)"
        synonyms: [average qualifying position, avg grid position, mean qualifying rank]
        desc: "Average qualifying finishing position; lower values indicate stronger qualifying performance."
      - id: best_grid_position
        expr: "MIN(position)"
        synonyms: [best qualifying position, highest grid spot, top grid position]
        desc: "Best (lowest) qualifying position achieved in the selected scope."
      - id: q1_participation_count
        expr: "COUNT(CASE WHEN NULLIF(q1, '') IS NOT NULL THEN qualifyid END)"
        synonyms: [Q1 entries, Q1 starters, first session participants]
        desc: "Number of results where a valid Q1 lap time was recorded."
      - id: q2_participation_count
        expr: "COUNT(CASE WHEN NULLIF(q2, '') IS NOT NULL THEN qualifyid END)"
        synonyms: [Q2 entries, Q2 starters, second session participants]
        desc: "Number of results where a valid Q2 lap time was recorded (driver advanced past Q1)."
      - id: q3_participation_count
        expr: "COUNT(CASE WHEN NULLIF(q3, '') IS NOT NULL THEN qualifyid END)"
        synonyms: [Q3 entries, Q3 starters, final session participants]
        desc: "Number of results where a valid Q3 lap time was recorded (driver advanced to the final session)."
      - id: q2_progression_rate
        expr: "COUNT(CASE WHEN NULLIF(q2, '') IS NOT NULL THEN qualifyid END) * 1.0 / NULLIF(COUNT(CASE WHEN NULLIF(q1, '') IS NOT NULL THEN qualifyid END), 0)"
        synonyms: [Q1 to Q2 advancement rate, Q2 pass rate, Q2 progression percentage]
        desc: "Share of qualifying entries that progressed from Q1 to Q2."
      - id: q3_progression_rate
        expr: "COUNT(CASE WHEN NULLIF(q3, '') IS NOT NULL THEN qualifyid END) * 1.0 / NULLIF(COUNT(CASE WHEN NULLIF(q2, '') IS NOT NULL THEN qualifyid END), 0)"
        synonyms: [Q2 to Q3 advancement rate, Q3 pass rate, Q3 progression percentage]
        desc: "Share of Q2 participants who advanced to Q3."
      - id: best_q1_lap_seconds
        expr: "MIN(CAST(SPLIT_PART(NULLIF(q1, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(q1, ''), ':', 2) AS REAL))"
        synonyms: [fastest Q1 time, best first session lap, Q1 pole time]
        desc: "Fastest Q1 lap time in seconds across the selected results, converted from the minutes:seconds.milliseconds text format."
      - id: best_q2_lap_seconds
        expr: "MIN(CAST(SPLIT_PART(NULLIF(q2, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(q2, ''), ':', 2) AS REAL))"
        synonyms: [fastest Q2 time, best second session lap, Q2 best lap]
        desc: "Fastest Q2 lap time in seconds across the selected results, converted from the minutes:seconds.milliseconds text format."
      - id: best_q3_lap_seconds
        expr: "MIN(CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL))"
        synonyms: [fastest Q3 time, best final session lap, pole lap time]
        desc: "Fastest Q3 lap time in seconds across the selected results, converted from the minutes:seconds.milliseconds text format. Represents pole-level pace when the scope is a single race."
      - id: average_q1_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q1, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(q1, ''), ':', 2) AS REAL))"
        synonyms: [avg Q1 time, mean Q1 lap, average first session lap]
        desc: "Mean Q1 lap time in seconds for results with a recorded Q1 time."
      - id: average_q2_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q2, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(q2, ''), ':', 2) AS REAL))"
        synonyms: [avg Q2 time, mean Q2 lap, average second session lap]
        desc: "Mean Q2 lap time in seconds for results with a recorded Q2 time."
      - id: average_q3_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL))"
        synonyms: [avg Q3 time, mean Q3 lap, average final session lap]
        desc: "Mean Q3 lap time in seconds for results with a recorded Q3 time."
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [grid position, qualifying rank, placing]
        role: MeasureCandidate
      - id: qualifying_position_group
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Pole' WHEN position BETWEEN 2 AND 3 THEN 'Front Row' WHEN position BETWEEN 4 AND 10 THEN 'Top 10' WHEN position BETWEEN 11 AND 15 THEN 'Q2 Exit (11-15)' ELSE 'Q1 Exit (16+)' END"
        synonyms: [grid position band, qualifying tier, grid group]
        role: SliceKey
      - id: last_session_reached
        type: derived
        logic: "CASE WHEN NULLIF(q3, '') IS NOT NULL THEN 'Q3' WHEN NULLIF(q2, '') IS NOT NULL THEN 'Q2' WHEN NULLIF(q1, '') IS NOT NULL THEN 'Q1' ELSE 'None' END"
        synonyms: [furthest qualifying session, session reached, qualifying stage reached]
        role: SliceKey
      - id: reached_q3_flag
        type: derived
        logic: "CASE WHEN NULLIF(q3, '') IS NOT NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [Q3 flag, made Q3, Q3 qualifier]
        role: SliceKey
      - id: pole_position_flag
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Pole' ELSE 'Not Pole' END"
        synonyms: [is pole, pole indicator, pole status]
        role: SliceKey
      - id: qualifying_position
        type: derived
        logic: "position"
        synonyms: [grid position, qualifying rank, starting position]
        role: MeasureCandidate
      - id: race_number
        type: derived
        logic: "number"
        synonyms: [car number, driver number, car race number]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [event ID, grand prix ID]
        role: MeasureCandidate
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, pilot ID]
        role: MeasureCandidate
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team ID, constructor key, team key]
        role: MeasureCandidate
      - id: qualify_id
        type: derived
        logic: "qualifyid"
        synonyms: [qualifying result ID, record ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - constructorid (bigint): The unique identifier of the constructor (team) that entered the car in the qualifying session.
      - driverid (bigint): The unique internal identifier of the driver who participated in the qualifying session.
      - number (bigint): The race number assigned to the car used by the driver during the qualifying session.
      - position (bigint): The finishing position of the driver in the qualifying session, where 1 is the fastest.
        values: '8' (339) = Eighth-fastest qualifier in the session; '10' (339) = Tenth-fastest qualifier in the session; '9' (339) = Ninth-fastest qualifier in the session; '7' (339) = Seventh-fastest qualifier in the session; '15' (339) = Fifteenth-fastest qualifier in the session; '6' (339) = Sixth-fastest qualifier in the session; '3' (339) = Third-fastest qualifier in the session; '17' (339) = Seventeenth-fastest qualifier in the session; '13' (339) = Thirteenth-fastest qualifier in the session; '1' (339) = Fastest qualifier, pole position on the starting grid; '5' (339) = Fifth-fastest qualifier in the session; '18' (339) = Eighteenth-fastest qualifier in the session; '2' (339) = Second-fastest qualifier in the session; '16' (339) = Sixteenth-fastest qualifier in the session; '11' (339) = Eleventh-fastest qualifier in the session; '4' (339) = Fourth-fastest qualifier in the session; '12' (339) = Twelfth-fastest qualifier in the session; '14' (339) = Fourteenth-fastest qualifier in the session; '19' (333) = Nineteenth-fastest qualifier in the session; '20' (328) = Twentieth-fastest qualifier in the session; '21' (214) = Twenty-first-fastest qualifier in the session; '22' (206) = Twenty-second-fastest qualifier in the session; '23' (90) = Twenty-third-fastest qualifier in the session; '24' (82) = Twenty-fourth-fastest qualifier in the session; '26' (20) = Twenty-sixth-fastest qualifier in the session; '25' (20) = Twenty-fifth-fastest qualifier in the session; '27' (1) = Twenty-seventh-fastest qualifier in the session; '28' (1) = Twenty-eighth-fastest qualifier in the session
      - q1 (text) [unit: s]: The driver's fastest lap time in the first qualifying session (Q1), stored as text in minutes:seconds.milliseconds format.
      - q2 (text) [unit: s]: The driver's fastest lap time in the second qualifying session (Q2), stored as text in minutes:seconds.milliseconds format.
      - q3 (text) [unit: s]: The driver's fastest lap time in the third and final qualifying session (Q3), stored as text in minutes:seconds.milliseconds format.
      - qualifyid (bigint): The unique identifier for a single qualifying result record.
      - raceid (bigint): The unique identifier of the race event to which the qualifying session belongs.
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
      - id: status_count
        expr: "COUNT(statusid)"
        synonyms: [number of statuses, outcome code count, status total]
        desc: "Count of status records (race finishing outcome codes)."
      - id: distinct_status_label_count
        expr: "COUNT(DISTINCT status)"
        synonyms: [unique status labels, distinct outcomes]
        desc: "Count of distinct status text labels."
      - id: finished_status_count
        expr: "COUNT(CASE WHEN status = 'Finished' OR status LIKE '+%Lap%' THEN statusid END)"
        synonyms: [finish outcome count, completed race count, classified finish count]
        desc: "Count of status records classified as a completed race finish, including lapped finishes."
      - id: retirement_status_count
        expr: "COUNT(CASE WHEN status <> 'Finished' AND status NOT LIKE '+%Lap%' THEN statusid END)"
        synonyms: [DNF status count, non-finish count, retirement codes]
        desc: "Count of status records classified as a retirement (did not finish and not lapped)."
      - id: mechanical_retirement_status_count
        expr: "COUNT(CASE WHEN LOWER(status) LIKE ANY(ARRAY('%engine%', '%gearbox%', '%transmission%', '%clutch%', '%hydraulic%', '%electrical%', '%electronics%', '%brake%', '%suspension%', '%exhaust%', '%oil%', '%water%', '%fuel%', '%power unit%', '%turbo%', '%wheel%', '%tyre%')) AND status NOT LIKE '+%Lap%' THEN statusid END)"
        synonyms: [mechanical DNF count, technical failure count, reliability failure statuses]
        desc: "Count of retirement status records caused by mechanical or technical failure."
      - id: lapped_status_count
        expr: "COUNT(CASE WHEN status LIKE '+%Lap%' THEN statusid END)"
        synonyms: [lapped finish count, laps down count]
        desc: "Count of status records representing a lapped finish (for example, +1 Lap, +2 Laps)."
      - id: avg_laps_behind
        expr: "AVG(CASE WHEN status LIKE '+%Lap%' THEN CAST(SUBSTRING(status, '\\+(\\d+)') AS INTEGER) END)"
        synonyms: [mean laps down, average lap deficit]
        desc: "Average number of laps behind the winner across lapped finish statuses."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, current status, record status]
        role: SliceKey
      - id: status_label
        type: derived
        logic: "status"
        synonyms: [outcome, finish status, race status, result status]
        role: SliceKey
      - id: status_id
        type: derived
        logic: "statusid"
        synonyms: [status key, outcome code id]
        role: MeasureCandidate
      - id: finish_outcome_group
        type: derived
        logic: "CASE WHEN status = 'Finished' OR status LIKE '+%Lap%' THEN 'Finished' WHEN status <> 'Finished' AND status NOT LIKE '+%Lap%' THEN 'Retired' ELSE 'Other' END"
        synonyms: [finish category, result group, finish vs retirement]
        role: SliceKey
      - id: is_lapped_finish
        type: derived
        logic: "CASE WHEN status LIKE '+%Lap%' THEN 'Yes' ELSE 'No' END"
        synonyms: [lapped flag, laps down flag]
        role: SliceKey
      - id: is_retirement
        type: derived
        logic: "CASE WHEN status <> 'Finished' AND status NOT LIKE '+%Lap%' THEN 'Yes' ELSE 'No' END"
        synonyms: [DNF flag, did not finish flag]
        role: SliceKey
      - id: retirement_cause_category
        type: derived
        logic: "CASE WHEN status = 'Finished' OR status LIKE '+%Lap%' THEN 'Not Applicable' WHEN LOWER(status) LIKE ANY(ARRAY('%engine%', '%gearbox%', '%transmission%', '%clutch%', '%hydraulic%', '%electrical%', '%electronics%', '%brake%', '%suspension%', '%exhaust%', '%oil%', '%water%', '%fuel%', '%power unit%', '%turbo%', '%wheel%', '%tyre%')) THEN 'Mechanical' WHEN LOWER(status) LIKE ANY(ARRAY('%accident%', '%collision%', '%spun off%', '%debris%')) THEN 'Accident' ELSE 'Other Retirement' END"
        synonyms: [DNF cause, failure category, reliability category]
        role: SliceKey
      - id: laps_behind
        type: derived
        logic: "CASE WHEN status LIKE '+%Lap%' THEN CAST(SUBSTRING(status, '\\+(\\d+)') AS INTEGER) END"
        synonyms: [lap deficit, laps down, lapped count]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - status (text): The current lifecycle or processing state of the record, such as active, pending, or closed.
      - statusid (bigint): The unique numeric identifier that references a specific status value.
    joins:
      - target_table: results
        condition: "LEFT JOIN results ON status.statusid = results.statusid"
        cardinality: many_to_one
