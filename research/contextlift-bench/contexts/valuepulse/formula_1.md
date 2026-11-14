semantic_models:
  - table_name: constructorResults
    name: "Constructor Race Points Results"
    type: Physical Table
    measures:
      - id: points
        expr: "SUM(points)"
        synonyms: [score, championship points, points awarded]
        desc: "The number of championship or scoring points awarded for the..."
      - id: total_constructor_points
        expr: "SUM(points)"
        synonyms: [total points, championship points, season points total, constructor points sum]
        desc: "Sum of all championship points awarded to constructors acros..."
      - id: average_points_per_result
        expr: "AVG(points)"
        synonyms: [mean points, avg points per race, points per result]
        desc: "Average points awarded per constructor race result entry."
      - id: max_points_in_single_result
        expr: "MAX(points)"
        synonyms: [peak points, highest race points, best single race points]
        desc: "Highest number of points a constructor earned in a single ra..."
      - id: constructor_result_count
        expr: "COUNT(constructorresultsid)"
        synonyms: [number of results, result entries, race result records]
        desc: "Count of constructor result entries (one per constructor per..."
      - id: scoring_result_count
        expr: "COUNT(CASE WHEN points > 0 THEN constructorresultsid END)"
        synonyms: [points scoring entries, scoring finishes, point-scoring results]
        desc: "Number of constructor result entries where the constructor e..."
      - id: scoring_rate
        expr: "COUNT(CASE WHEN points > 0 THEN constructorresultsid END) * 1.0 / NULLIF(COUNT(constructorresultsid), 0)"
        synonyms: [points scoring rate, scoring percentage, point-scoring percentage]
        desc: "Share of constructor result entries that earned at least one..."
      - id: zero_point_result_count
        expr: "COUNT(CASE WHEN points = 0 THEN constructorresultsid END)"
        synonyms: [no point results, non-scoring results, zero scoring entries]
        desc: "Number of constructor result entries where zero points were ..."
      - id: distinct_constructor_count
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [number of teams, unique constructors, team count]
        desc: "Number of unique constructors (teams) represented in the sel..."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [number of races, unique races, events count, grand prix count]
        desc: "Number of unique race events represented in the selected res..."
      - id: points_per_race
        expr: "SUM(points) * 1.0 / NULLIF(COUNT(DISTINCT raceid), 0)"
        synonyms: [points per event, average race points, points per grand prix]
        desc: "Average total constructor points per race event, calculated ..."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, result status, outcome]
        role: SliceKey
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
      - id: constructor_result_id
        type: derived
        logic: "constructorresultsid"
        synonyms: [result id, result entry key]
        role: MeasureCandidate
      - id: result_status
        type: derived
        logic: "status"
        synonyms: [outcome, record status, result state]
        role: SliceKey
      - id: result_status_group
        type: derived
        logic: "CASE WHEN status IS NULL THEN 'Unknown' WHEN points > 0 THEN 'Scored' ELSE 'Not Scored' END"
        synonyms: [status category, outcome group]
        role: SliceKey
      - id: points_band
        type: derived
        logic: "CASE WHEN points = 0 THEN 'No Points' WHEN points <= 5 THEN 'Low (1-5)' WHEN points <= 10 THEN 'Medium (6-10)' WHEN points < 25 THEN 'High (11-24)' ELSE 'Maximum (25+)' END"
        synonyms: [points range, points bucket, points tier]
        role: SliceKey
      - id: is_scoring_result
        type: derived
        logic: "CASE WHEN points > 0 THEN 'Yes' ELSE 'No' END"
        synonyms: [points scored flag, scoring flag, point-scoring indicator]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - constructorid (bigint)
      - constructorresultsid (bigint)
      - points (double precision)
      - raceid (bigint)
      - status (text)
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
        synonyms: [number of constructors, team count, total teams]
        desc: "Total number of constructor records in the catalog."
      - id: distinct_constructor_name_count
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique team names, distinct team count]
        desc: "Number of unique official constructor names."
      - id: distinct_constructor_ref_count
        expr: "COUNT(DISTINCT constructorref)"
        synonyms: [unique constructor slugs, distinct team refs]
        desc: "Number of unique constructor reference slugs used in externa..."
      - id: distinct_nationality_count
        expr: "COUNT(DISTINCT nationality)"
        synonyms: [country count, distinct countries, number of nations represented]
        desc: "Number of unique countries associated with the constructors."
    dimensions:
      - id: name
        type: physical
        column: "name"
        column_in_sql: "name"
        synonyms: [team name, constructor name, manufacturer name]
        role: SliceKey
      - id: constructor_id
        type: derived
        logic: "constructorid"
        synonyms: [team id, constructor key]
        role: MeasureCandidate
      - id: constructor_ref
        type: derived
        logic: "constructorref"
        synonyms: [constructor slug, team code, team reference]
        role: SliceKey
      - id: constructor_name
        type: derived
        logic: "name"
        synonyms: [team name, constructor, manufacturer name]
        role: SliceKey
      - id: nationality
        type: physical
        column: "nationality"
        column_in_sql: "nationality"
        synonyms: [country, constructor country, base country, origin]
        role: SliceKey
      - id: constructor_url
        type: derived
        logic: "url"
        synonyms: [reference link, wiki page, constructor page]
        role: SliceKey
      - id: nationality_group
        type: derived
        logic: "CASE WHEN nationality = 'British' THEN 'British' WHEN nationality = 'Italian' THEN 'Italian' WHEN nationality = 'German' THEN 'German' WHEN nationality = 'French' THEN 'French' WHEN nationality = 'American' THEN 'American' WHEN nationality = 'Japanese' THEN 'Japanese' ELSE 'Other' END"
        synonyms: [country group, major nation, nation bucket]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - constructorid (bigint)
      - constructorref (text)
      - name (text)
      - nationality (text)
      - url (text)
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
        synonyms: [race wins, victories, first-place finishes]
        desc: "The cumulative number of race victories achieved by a constr..."
      - id: points
        expr: "SUM(points)"
        synonyms: [score, championship points, total points]
        desc: "The total championship points earned by a constructor in the..."
      - id: total_wins
        expr: "SUM(wins)"
        synonyms: [wins total, victories, race wins, team wins]
        desc: "Sum of cumulative race victories across all constructor stan..."
      - id: average_wins
        expr: "AVG(wins)"
        synonyms: [mean wins, avg victories]
        desc: "Average cumulative race victories per constructor standings ..."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [points total, constructor points, championship points, season points]
        desc: "Sum of cumulative championship points across all constructor..."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [mean points, avg points, average constructor points]
        desc: "Average cumulative championship points per constructor stand..."
      - id: max_points
        expr: "MAX(points)"
        synonyms: [peak points, highest points, max constructor points]
        desc: "Highest cumulative championship points value recorded in the..."
      - id: points_range
        expr: "MAX(points) - MIN(points)"
        synonyms: [points spread, points gap, points difference]
        desc: "Difference between the highest and lowest cumulative points ..."
      - id: standings_record_count
        expr: "COUNT(constructorstandingsid)"
        synonyms: [record count, standings entries, number of standings]
        desc: "Count of constructor standings records, roughly equal to con..."
      - id: constructors_with_wins
        expr: "COUNT(DISTINCT CASE WHEN wins > 0 THEN constructorid END)"
        synonyms: [winning teams, teams with victories, distinct winning constructors]
        desc: "Count of distinct constructors that have at least one race w..."
    dimensions:
      - id: positiontext
        type: physical
        column: "positiontext"
        column_in_sql: "positiontext"
        synonyms: [position label, rank text, standing label]
        role: SliceKey
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [rank, standing, championship position]
        role: MeasureCandidate
      - id: position_text
        type: derived
        logic: "positiontext"
        synonyms: [position label, position status, standings text]
        role: SliceKey
      - id: position_group
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Champion' WHEN position <= 3 THEN 'Top 3' WHEN position <= 5 THEN 'Top 5' WHEN position <= 10 THEN 'Top 10' ELSE 'Other Positions' END"
        synonyms: [position tier, standings band, rank group]
        role: SliceKey
      - id: position_type
        type: derived
        logic: "CASE WHEN positiontext REGEXP '^[0-9]+$' THEN 'Numeric Rank' ELSE 'Status Label' END"
        synonyms: [position category, rank vs status, position classification]
        role: SliceKey
      - id: has_race_wins
        type: derived
        logic: "CASE WHEN wins > 0 THEN 'Yes' ELSE 'No' END"
        synonyms: [winner flag, has victories, win indicator]
        role: SliceKey
      - id: is_championship_leader
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Leader' ELSE 'Not Leader' END"
        synonyms: [leader flag, first place indicator, top spot]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - constructorid (bigint)
      - constructorstandingsid (bigint)
      - points (double precision)
      - position (bigint)
      - positiontext (text)
      - raceid (bigint)
      - wins (bigint)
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
        synonyms: [number of drivers, total drivers, driver total]
        desc: "Number of distinct drivers in the registry."
      - id: nationality_count
        expr: "COUNT(DISTINCT nationality)"
        synonyms: [distinct nationalities, countries represented, nationality total]
        desc: "Number of distinct driver nationalities represented in the r..."
      - id: drivers_with_code
        expr: "COUNT(CASE WHEN code IS NOT NULL AND code <> '' THEN driverid END)"
        synonyms: [coded drivers, drivers with timing code]
        desc: "Number of drivers that have a three-letter timing code assig..."
      - id: drivers_with_permanent_number
        expr: "COUNT(CASE WHEN number IS NOT NULL THEN driverid END)"
        synonyms: [numbered drivers, drivers with car number]
        desc: "Number of drivers that have a permanent numeric identifier a..."
      - id: average_driver_number
        expr: "AVG(number)"
        synonyms: [mean driver number, average car number]
        desc: "Average permanent numeric identifier across drivers."
      - id: average_driver_age
        expr: "AVG(CAST((JULIANDAY('year') - JULIANDAY(DATE(dob))) AS INTEGER))"
        synonyms: [mean driver age, average age, avg age]
        desc: "Average current age of drivers in years, derived from date o..."
      - id: average_birth_year
        expr: "AVG(CAST(SUBSTRING(dob, 1, 4) AS INTEGER))"
        synonyms: [mean birth year, average year of birth]
        desc: "Average birth year of drivers, derived from the leading four..."
    dimensions:
      - id: nationality
        type: physical
        column: "nationality"
        column_in_sql: "nationality"
        synonyms: [citizenship, country of origin, national origin]
        role: SliceKey
      - id: driver_code
        type: derived
        logic: "code"
        synonyms: [timing code, driver abbreviation, three letter code]
        role: SliceKey
      - id: driver_number
        type: derived
        logic: "CAST(number AS TEXT)"
        synonyms: [car number, race number, permanent number]
        role: SliceKey
      - id: driver_ref
        type: derived
        logic: "driverref"
        synonyms: [driver slug, driver key, driver reference key]
        role: SliceKey
      - id: driver_id
        type: derived
        logic: "CAST(driverid AS TEXT)"
        synonyms: [driver key, driver record id]
        role: SliceKey
      - id: birth_year
        type: derived
        logic: "CAST(SUBSTRING(dob, 1, 4) AS INTEGER)"
        synonyms: [year of birth, birth yr]
        role: MeasureCandidate
      - id: birth_decade
        type: derived
        logic: "CONCAT(SUBSTRING(dob, 1, 3), '0s')"
        synonyms: [generation decade, decade of birth]
        role: SliceKey
      - id: age_group
        type: derived
        logic: "CASE WHEN CAST((JULIANDAY('year') - JULIANDAY(DATE(dob))) AS INTEGER) < 25 THEN 'Under 25' WHEN CAST((JULIANDAY('year') - JULIANDAY(DATE(dob))) AS INTEGER) BETWEEN 25 AND 34 THEN '25-34' WHEN CAST((JULIANDAY('year') - JULIANDAY(DATE(dob))) AS INTEGER) BETWEEN 35 AND 44 THEN '35-44' WHEN CAST((JULIANDAY('year') - JULIANDAY(DATE(dob))) AS INTEGER) BETWEEN 45 AND 54 THEN '45-54' ELSE '55 and Over' END"
        synonyms: [age band, driver age bracket, age range]
        role: SliceKey
      - id: number_assigned_flag
        type: derived
        logic: "CASE WHEN number IS NOT NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [has car number, numbered driver flag]
        role: SliceKey
      - id: code_assigned_flag
        type: derived
        logic: "CASE WHEN code IS NOT NULL AND code <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [has timing code, coded driver flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - code (text)
      - dob (text)
      - driverid (bigint)
      - driverref (text)
      - forename (text)
      - nationality (text)
      - number (bigint)
      - surname (text)
      - url (text)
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
        synonyms: [race wins, victories, first-place finishes]
        desc: "The total number of race victories a driver has accumulated ..."
      - id: points
        expr: "SUM(points)"
        synonyms: [championship points, total points, score]
        desc: "The cumulative championship points a driver has earned acros..."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [sum of points, points total, cumulative points]
        desc: "Sum of cumulative championship points across the standings r..."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [mean points, avg points per standing]
        desc: "Average cumulative championship points per driver standings ..."
      - id: max_points
        expr: "MAX(points)"
        synonyms: [highest points, season points high, peak points]
        desc: "Highest cumulative championship points value recorded in the..."
      - id: max_wins
        expr: "MAX(wins)"
        synonyms: [race wins, total wins, victories, cumulative wins]
        desc: "Highest cumulative race win count recorded in the current fi..."
      - id: average_position
        expr: "AVG(position)"
        synonyms: [mean position, average rank, avg standing]
        desc: "Average numeric championship rank across standings records i..."
      - id: best_position
        expr: "MIN(position)"
        synonyms: [top rank, best standing, highest finish in standings]
        desc: "Best (lowest) numeric championship rank achieved in the curr..."
      - id: championship_leader_count
        expr: "COUNT(CASE WHEN position = 1 THEN driverstandingsid END)"
        synonyms: [leader count, times leading standings, P1 standings count]
        desc: "Number of standings records where the driver held championsh..."
      - id: standings_record_count
        expr: "COUNT(driverstandingsid)"
        synonyms: [record count, snapshot count, number of standings]
        desc: "Number of driver standings records (driver and race snapshot..."
      - id: distinct_driver_count
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [number of drivers, unique drivers, driver count]
        desc: "Count of unique drivers appearing in the standings in the cu..."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [number of races, unique races, race count]
        desc: "Count of unique races covered by the standings in the curren..."
    dimensions:
      - id: positiontext
        type: physical
        column: "positiontext"
        column_in_sql: "positiontext"
        synonyms: [standing label, position display, rank text]
        role: SliceKey
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [rank, standing, championship place]
        role: MeasureCandidate
      - id: position_text
        type: derived
        logic: "positiontext"
        synonyms: [standing text, position label, finish status]
        role: SliceKey
      - id: championship_position
        type: derived
        logic: "position"
        synonyms: [standing rank, driver rank, championship rank]
        role: MeasureCandidate
      - id: position_group
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Champion' WHEN position BETWEEN 2 AND 3 THEN 'Podium' WHEN position BETWEEN 4 AND 10 THEN 'Top 10' WHEN position BETWEEN 11 AND 15 THEN 'Midfield' WHEN position >= 16 THEN 'Lower Field' ELSE 'Unclassified' END"
        synonyms: [standing tier, position band, rank bracket]
        role: SliceKey
      - id: is_championship_leader
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Yes' ELSE 'No' END"
        synonyms: [leader flag, leading standings, is P1]
        role: SliceKey
      - id: has_race_wins
        type: derived
        logic: "CASE WHEN wins > 0 THEN 'Yes' ELSE 'No' END"
        synonyms: [has won, winner flag, any wins]
        role: SliceKey
      - id: win_band
        type: derived
        logic: "CASE WHEN wins = 0 THEN 'None' WHEN wins BETWEEN 1 AND 4 THEN '1-4' WHEN wins BETWEEN 5 AND 9 THEN '5-9' WHEN wins BETWEEN 10 AND 24 THEN '10-24' ELSE '25+' END"
        synonyms: [win tier, wins bracket, victory band]
        role: SliceKey
      - id: points_band
        type: derived
        logic: "CASE WHEN points = 0 THEN '0' WHEN points < 50 THEN '1-49' WHEN points < 100 THEN '50-99' WHEN points < 200 THEN '100-199' WHEN points < 300 THEN '200-299' ELSE '300+' END"
        synonyms: [points tier, points bracket, points range]
        role: SliceKey
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, driver reference]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race key, event reference]
        role: MeasureCandidate
      - id: driver_standings_id
        type: derived
        logic: "driverstandingsid"
        synonyms: [standings key, record id]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - driverid (bigint)
      - driverstandingsid (bigint)
      - points (double precision)
      - position (bigint)
      - positiontext (text)
      - raceid (bigint)
      - wins (bigint)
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
        desc: "The elevation of the circuit above sea level, typically meas..."
      - id: circuit_count
        expr: "COUNT(DISTINCT circuitid)"
        synonyms: [number of circuits, venue count, track count]
        desc: "Number of distinct racing circuits in the catalog."
      - id: distinct_country_count
        expr: "COUNT(DISTINCT country)"
        synonyms: [countries with circuits, country coverage, nations hosting circuits]
        desc: "Number of distinct countries hosting at least one circuit."
      - id: distinct_location_count
        expr: "COUNT(DISTINCT location)"
        synonyms: [distinct cities, city count, distinct local areas]
        desc: "Number of distinct cities or local areas where circuits are ..."
      - id: avg_elevation_meters
        expr: "AVG(alt)"
        synonyms: [mean altitude, average altitude, avg elevation]
        desc: "Average elevation above sea level of circuits, in meters."
      - id: max_elevation_meters
        expr: "MAX(alt)"
        synonyms: [highest circuit altitude, peak elevation, max altitude]
        desc: "Highest circuit elevation above sea level, in meters."
      - id: min_elevation_meters
        expr: "MIN(alt)"
        synonyms: [lowest circuit altitude, minimum altitude, sea-level proximity]
        desc: "Lowest circuit elevation above sea level, in meters."
      - id: high_altitude_circuit_count
        expr: "COUNT(DISTINCT CASE WHEN alt >= 1000 THEN circuitid END)"
        synonyms: [circuits above 1000m, mountain circuits, high elevation venues]
        desc: "Number of circuits located at or above 1,000 meters elevatio..."
      - id: avg_latitude
        expr: "AVG(lat)"
        synonyms: [mean latitude, center latitude, average north-south position]
        desc: "Average north-south coordinate of circuits, useful as a geog..."
      - id: avg_longitude
        expr: "AVG(lng)"
        synonyms: [mean longitude, center longitude, average east-west position]
        desc: "Average east-west coordinate of circuits, useful as a geogra..."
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
        synonyms: [city, place, host city]
        role: SliceKey
      - id: circuit_name
        type: derived
        logic: "name"
        synonyms: [track name, venue name, official circuit name]
        role: SliceKey
      - id: circuit_reference
        type: derived
        logic: "circuitref"
        synonyms: [circuit code, circuit ref, circuit short code]
        role: SliceKey
      - id: circuit_id
        type: derived
        logic: "circuitid"
        synonyms: [circuit key, venue id, track id]
        role: MeasureCandidate
      - id: continent
        type: derived
        logic: "CASE WHEN country IN ('Australia') THEN 'Oceania' WHEN country IN ('Malaysia', 'China', 'Bahrain', 'Singapore', 'Japan', 'India', 'UAE', 'Saudi Arabia', 'Azerbaijan', 'Turkey', 'Korea', 'Vietnam', 'Qatar') THEN 'Asia' WHEN country IN ('Spain', 'Monaco', 'France', 'UK', 'Germany', 'Hungary', 'Belgium', 'Italy', 'Austria', 'Portugal', 'Netherlands', 'Sweden', 'Switzerland', 'Russia') THEN 'Europe' WHEN country IN ('Canada', 'USA', 'Mexico', 'Brazil', 'Argentina') THEN 'Americas' WHEN country IN ('South Africa', 'Morocco', 'Egypt') THEN 'Africa' ELSE 'Other' END"
        synonyms: [world region, continental region, continent group]
        role: SliceKey
      - id: elevation_band
        type: derived
        logic: "CASE WHEN alt < 100 THEN '0-99 m' WHEN alt < 500 THEN '100-499 m' WHEN alt < 1000 THEN '500-999 m' ELSE '1000 m and above' END"
        synonyms: [altitude band, elevation range, altitude category]
        role: SliceKey
      - id: hemisphere_ns
        type: derived
        logic: "CASE WHEN lat >= 0 THEN 'Northern' ELSE 'Southern' END"
        synonyms: [north south hemisphere, latitude hemisphere, NS hemisphere]
        role: SliceKey
      - id: hemisphere_ew
        type: derived
        logic: "CASE WHEN lng >= 0 THEN 'Eastern' ELSE 'Western' END"
        synonyms: [east west hemisphere, longitude hemisphere, EW hemisphere]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - alt (bigint)
      - circuitid (bigint)
      - circuitref (text)
      - country (text)
      - lat (double precision)
      - lng (double precision)
      - location (text)
      - name (text)
      - url (text)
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
        synonyms: [lap duration (ms), lap time in milliseconds, elapsed time]
        desc: "The duration of a single lap in milliseconds."
      - id: total_laps_recorded
        expr: "COUNT(*)"
        synonyms: [lap count, number of laps, lap records]
        desc: "Count of all lap records in the table, one row per driver pe..."
      - id: average_lap_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [avg lap time, mean lap time, average pace]
        desc: "Mean duration of laps in milliseconds across the selected sc..."
      - id: fastest_lap_time_ms
        expr: "MIN(milliseconds)"
        synonyms: [best lap time, minimum lap time, quickest lap]
        desc: "Shortest lap duration in milliseconds in the selected scope."
      - id: slowest_lap_time_ms
        expr: "MAX(milliseconds)"
        synonyms: [worst lap time, maximum lap time, longest lap]
        desc: "Longest lap duration in milliseconds in the selected scope, ..."
      - id: total_race_time_ms
        expr: "SUM(milliseconds)"
        synonyms: [cumulative lap time, total track time, sum of lap times]
        desc: "Sum of all lap durations in milliseconds, representing cumul..."
      - id: lap_time_std_dev_ms
        expr: "STDDEV(milliseconds)"
        synonyms: [lap time variability, consistency score, pace volatility]
        desc: "Standard deviation of lap times in milliseconds, used as a m..."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, number of drivers, unique drivers]
        desc: "Count of unique drivers with lap records in the selected sco..."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of races, unique races]
        desc: "Count of unique races with lap records in the selected scope..."
      - id: average_running_position
        expr: "AVG(position)"
        synonyms: [avg position, mean position, average race position]
        desc: "Average race position held at the end of laps. Lower values ..."
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [race position, running rank, standing]
        role: MeasureCandidate
      - id: lap
        type: physical
        column: "lap"
        column_in_sql: "lap"
        synonyms: [lap number, lap count, lap index]
        role: MeasureCandidate
      - id: lap_number
        type: derived
        logic: "lap"
        synonyms: [lap, lap index, race lap]
        role: MeasureCandidate
      - id: race_phase
        type: derived
        logic: "CASE WHEN lap <= 10 THEN 'Opening' WHEN lap <= 40 THEN 'Middle' ELSE 'Closing' END"
        synonyms: [race stage, lap phase, race segment]
        role: SliceKey
      - id: running_position
        type: derived
        logic: "position"
        synonyms: [race position, current position, track position]
        role: MeasureCandidate
      - id: position_group
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Winner' WHEN position <= 3 THEN 'Podium' WHEN position <= 10 THEN 'Points Zone' ELSE 'Outside Points' END"
        synonyms: [position band, finishing zone, position category]
        role: SliceKey
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, driver identifier, driver code]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race key, race identifier, grand prix id]
        role: MeasureCandidate
      - id: lap_time_text
        type: derived
        logic: "time"
        synonyms: [formatted lap time, lap time display, lap time label]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - driverid (bigint)
      - lap (bigint)
      - milliseconds (bigint)
      - position (bigint)
      - raceid (bigint)
      - time (text)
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
      - id: total_races
        expr: "COUNT(raceid)"
        synonyms: [race count, number of races, grand prix count, events held]
        desc: "Count of Grand Prix race events in the table."
      - id: distinct_circuits
        expr: "COUNT(DISTINCT circuitid)"
        synonyms: [unique venues, number of circuits, distinct venues]
        desc: "Count of unique circuits or venues that hosted at least one ..."
      - id: distinct_seasons
        expr: "COUNT(DISTINCT year)"
        synonyms: [season count, number of seasons, years covered]
        desc: "Count of unique calendar years with at least one race."
      - id: distinct_race_names
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique event names, distinct grand prix names]
        desc: "Count of unique race or event names."
      - id: average_round_number
        expr: "AVG(round)"
        synonyms: [average round, mean round, avg round position]
        desc: "Average sequential round number of races within their season..."
      - id: max_round_number
        expr: "MAX(round)"
        synonyms: [max round, final round number, longest calendar round]
        desc: "Highest round number recorded, indicating the longest season..."
      - id: races_per_season
        expr: "COUNT(raceid) * 1.0 / NULLIF(COUNT(DISTINCT year), 0)"
        synonyms: [average races per year, season race density, calendar size per season]
        desc: "Average number of races held per season across the covered y..."
      - id: races_per_circuit
        expr: "COUNT(raceid) * 1.0 / NULLIF(COUNT(DISTINCT circuitid), 0)"
        synonyms: [venue reuse rate, average hosting count per circuit, races per venue]
        desc: "Average number of races hosted per circuit, indicating venue..."
      - id: first_season_year
        expr: "MIN(year)"
        synonyms: [earliest year, start year, first year covered]
        desc: "Earliest calendar year present in the data."
      - id: last_season_year
        expr: "MAX(year)"
        synonyms: [latest year, end year, most recent season]
        desc: "Latest calendar year present in the data."
    dimensions:
      - id: name
        type: physical
        column: "name"
        column_in_sql: "name"
        synonyms: [title, label, event name]
        role: SliceKey
      - id: round
        type: physical
        column: "round"
        column_in_sql: "round"
        synonyms: [event number, round number, sequence number]
        role: MeasureCandidate
      - id: race_year
        type: derived
        logic: "year"
        synonyms: [season year, season, calendar year]
        role: MeasureCandidate
      - id: race_decade
        type: derived
        logic: "FLOOR(year / 10) * 10"
        synonyms: [decade, season decade]
        role: MeasureCandidate
      - id: era_group
        type: derived
        logic: "CASE WHEN year < 1980 THEN 'Pre-1980' WHEN year < 2000 THEN '1980-1999' WHEN year < 2010 THEN '2000-2009' WHEN year < 2020 THEN '2010-2019' ELSE '2020 and later' END"
        synonyms: [historical era, period group, season era]
        role: SliceKey
      - id: race_date
        type: derived
        logic: "DATE(date)"
        synonyms: [event date, grand prix date, date held]
        role: TimeIndex
      - id: race_month
        type: derived
        logic: "EXTRACT(MONTH FROM DATE(date))"
        synonyms: [month of race, event month, calendar month]
        role: MeasureCandidate
      - id: race_quarter
        type: derived
        logic: "CONCAT('Q', CAST(EXTRACT(QUARTER FROM DATE(date)) AS TEXT))"
        synonyms: [race quarter, quarter of year, calendar quarter]
        role: SliceKey
      - id: race_day_of_week
        type: derived
        logic: "EXTRACT(DOW FROM DATE(date))"
        synonyms: [weekday, race weekday, day of week]
        role: MeasureCandidate
      - id: race_name
        type: derived
        logic: "name"
        synonyms: [grand prix name, event name, race title]
        role: SliceKey
      - id: circuit_id
        type: derived
        logic: "circuitid"
        synonyms: [venue id, track id, circuit key]
        role: MeasureCandidate
      - id: round_number
        type: derived
        logic: "round"
        synonyms: [round, race number in season, season round]
        role: MeasureCandidate
      - id: season_phase
        type: derived
        logic: "CASE WHEN round <= 5 THEN 'Early Season' WHEN round <= 12 THEN 'Mid Season' ELSE 'Late Season' END"
        synonyms: [season segment, calendar phase, season stage]
        role: SliceKey
      - id: season_round_label
        type: derived
        logic: "CONCAT(CAST(year AS TEXT), ' - Round ', CAST(round AS TEXT))"
        synonyms: [season round, event label, year round label]
        role: SliceKey
      - id: race_start_time
        type: derived
        logic: "TIME(time)"
        synonyms: [start time, scheduled start, local start time]
        role: Dimension
      - id: start_time_of_day
        type: derived
        logic: "CASE WHEN EXTRACT(HOUR FROM TIME(time)) < 12 THEN 'Morning' WHEN EXTRACT(HOUR FROM TIME(time)) < 17 THEN 'Afternoon' WHEN EXTRACT(HOUR FROM TIME(time)) < 21 THEN 'Evening' ELSE 'Night' END"
        synonyms: [race time band, start period, time of day bucket]
        role: SliceKey
      - id: race_reference_url
        type: derived
        logic: "url"
        synonyms: [reference link, source url, race webpage]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - circuitid (bigint)
      - date (text)
      - name (text)
      - raceid (bigint)
      - round (bigint)
      - time (text)
      - url (text)
      - year (bigint)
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
        expr: "MAX(fastestlapspeed)"
        synonyms: [top lap speed, best lap speed, peak lap velocity]
        desc: "The average speed, stored as text, of the driver's fastest l..."
      - id: fastestlaptime
        expr: "MIN(fastestlaptime)"
        synonyms: [best lap time, quickest lap, personal best lap]
        desc: "The duration, stored as formatted text, of the driver's quic..."
      - id: milliseconds
        expr: "SUM(milliseconds)"
        synonyms: [total race time ms, elapsed time in milliseconds, race duration]
        desc: "The total race time of the driver in milliseconds, recorded ..."
      - id: laps
        expr: "SUM(laps)"
        synonyms: [lap count, laps run, total laps]
        desc: "The number of laps the driver completed during the race."
      - id: points
        expr: "SUM(points)"
        synonyms: [race points, score, season points]
        desc: "The championship points awarded to the driver for their fini..."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [championship points, points scored, season points]
        desc: "Sum of championship points awarded across all race results."
      - id: average_points_per_result
        expr: "AVG(points)"
        synonyms: [avg points, points per race]
        desc: "Average championship points awarded per race result."
      - id: result_count
        expr: "COUNT(resultid)"
        synonyms: [race starts, entries, number of results, starts]
        desc: "Number of individual driver race result records."
      - id: win_count
        expr: "COUNT(CASE WHEN position = 1 THEN resultid END)"
        synonyms: [wins, race wins, victories]
        desc: "Number of results where the driver finished in first place."
      - id: win_rate
        expr: "COUNT(CASE WHEN position = 1 THEN resultid END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [win percentage, win ratio]
        desc: "Share of race results that ended in a win."
      - id: podium_count
        expr: "COUNT(CASE WHEN position <= 3 THEN resultid END)"
        synonyms: [podiums, top three finishes, podium finishes]
        desc: "Number of results where the driver finished in the top three..."
      - id: podium_rate
        expr: "COUNT(CASE WHEN position <= 3 THEN resultid END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [podium percentage, podium ratio]
        desc: "Share of race results that ended on the podium (top three)."
      - id: points_finish_count
        expr: "COUNT(CASE WHEN points > 0 THEN resultid END)"
        synonyms: [points finishes, scoring finishes, point scoring races]
        desc: "Number of results that earned at least one championship poin..."
      - id: points_finish_rate
        expr: "COUNT(CASE WHEN points > 0 THEN resultid END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [points percentage, scoring rate]
        desc: "Share of race results that earned at least one championship ..."
      - id: unclassified_result_count
        expr: "COUNT(CASE WHEN position IS NULL THEN resultid END)"
        synonyms: [DNF count, retirements, non-finishes, not classified count]
        desc: "Number of results with no official classified finishing posi..."
      - id: unclassified_rate
        expr: "COUNT(CASE WHEN position IS NULL THEN resultid END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [DNF rate, retirement rate, attrition rate]
        desc: "Share of race results without an official classified finishi..."
      - id: average_finish_position
        expr: "AVG(positionorder)"
        synonyms: [avg finish, mean finishing position, average finishing order]
        desc: "Average finishing order across all results, including non-cl..."
      - id: pole_position_count
        expr: "COUNT(CASE WHEN grid = 1 THEN resultid END)"
        synonyms: [poles, pole positions, pole count]
        desc: "Number of results that started from grid position 1."
      - id: average_grid_position
        expr: "AVG(grid)"
        synonyms: [avg grid, average starting position, mean qualifying position]
        desc: "Average starting grid position across all results. A value o..."
      - id: total_positions_gained
        expr: "SUM(grid - positionorder)"
        synonyms: [net positions gained, places gained, grid to finish gain]
        desc: "Sum of positions gained or lost from grid to finish. Positiv..."
      - id: average_positions_gained
        expr: "AVG(grid - positionorder)"
        synonyms: [avg places gained, average grid gain, average overtaking]
        desc: "Average positions gained or lost from grid to finish per res..."
      - id: total_laps_completed
        expr: "SUM(laps)"
        synonyms: [laps driven, total laps, laps total]
        desc: "Sum of laps completed across all race results."
      - id: average_laps_completed
        expr: "AVG(laps)"
        synonyms: [avg laps, mean laps]
        desc: "Average number of laps completed per race result."
      - id: total_race_time_ms
        expr: "SUM(milliseconds)"
        synonyms: [race duration total, total race milliseconds]
        desc: "Sum of total race times in milliseconds across all results."
      - id: average_race_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [avg race duration, mean race time]
        desc: "Average total race time in milliseconds per result."
      - id: fastest_lap_count
        expr: "COUNT(CASE WHEN rank = 1 THEN resultid END)"
        synonyms: [fastest laps, quickest lap count, best lap count]
        desc: "Number of results where the driver recorded the quickest lap..."
      - id: average_fastest_lap_rank
        expr: "AVG(rank)"
        synonyms: [avg lap rank, mean fastest lap position]
        desc: "Average rank of the driver's fastest lap within each race, w..."
      - id: average_fastest_lap_speed
        expr: "AVG(CAST(fastestlapspeed AS REAL))"
        synonyms: [avg lap speed, average top lap speed, fastest lap speed average]
        desc: "Average speed of the fastest lap, converted from text to a n..."
      - id: max_fastest_lap_speed
        expr: "MAX(CAST(fastestlapspeed AS REAL))"
        synonyms: [top lap speed, peak lap speed, highest lap speed]
        desc: "Highest fastest-lap speed recorded, converted from text to a..."
    dimensions:
      - id: rank
        type: physical
        column: "rank"
        column_in_sql: "rank"
        synonyms: [lap ranking, fastest lap position, lap time rank]
        role: MeasureCandidate
      - id: fastestlap
        type: physical
        column: "fastestlap"
        column_in_sql: "fastestlap"
        synonyms: [fastest lap number, best lap number, quickest lap index]
        role: MeasureCandidate
      - id: positionorder
        type: physical
        column: "positionorder"
        column_in_sql: "positionorder"
        synonyms: [finishing order, sort position, result order]
        role: MeasureCandidate
      - id: positiontext
        type: physical
        column: "positiontext"
        column_in_sql: "positiontext"
        synonyms: [position label, finish code, display position]
        role: SliceKey
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [final position, classified position, race finish place]
        role: MeasureCandidate
      - id: grid
        type: physical
        column: "grid"
        column_in_sql: "grid"
        synonyms: [grid slot, qualifying position, start position]
        role: MeasureCandidate
      - id: result_id
        type: derived
        logic: "resultid"
        synonyms: [result key, result identifier]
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
        synonyms: [team id, team key, manufacturer id]
        role: MeasureCandidate
      - id: status_id
        type: derived
        logic: "statusid"
        synonyms: [race status id, finish status id]
        role: MeasureCandidate
      - id: race_number
        type: derived
        logic: "number"
        synonyms: [car number, driver number]
        role: MeasureCandidate
      - id: official_finish_position
        type: derived
        logic: "position"
        synonyms: [classified position, final position, finishing place]
        role: MeasureCandidate
      - id: finish_position_order
        type: derived
        logic: "positionorder"
        synonyms: [sort position, finishing order]
        role: MeasureCandidate
      - id: finish_position_text
        type: derived
        logic: "positiontext"
        synonyms: [position code, position label]
        role: SliceKey
      - id: finish_outcome_group
        type: derived
        logic: "CASE WHEN position IS NULL THEN 'Not Classified' WHEN position = 1 THEN 'Win' WHEN position <= 3 THEN 'Podium' WHEN points > 0 THEN 'Points' ELSE 'Classified Outside Points' END"
        synonyms: [result category, finish bucket, outcome group]
        role: SliceKey
      - id: is_win
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Win' ELSE 'Non-Win' END"
        synonyms: [win flag, won race]
        role: SliceKey
      - id: is_podium
        type: derived
        logic: "CASE WHEN position <= 3 THEN 'Podium' ELSE 'Non-Podium' END"
        synonyms: [podium flag, top three flag]
        role: SliceKey
      - id: is_points_scoring
        type: derived
        logic: "CASE WHEN points > 0 THEN 'Scored Points' ELSE 'No Points' END"
        synonyms: [scoring flag, points flag]
        role: SliceKey
      - id: is_classified
        type: derived
        logic: "CASE WHEN position IS NULL THEN 'Not Classified' ELSE 'Classified' END"
        synonyms: [finished flag, classification status]
        role: SliceKey
      - id: grid_position
        type: derived
        logic: "grid"
        synonyms: [starting position, qualifying position, start position]
        role: MeasureCandidate
      - id: grid_group
        type: derived
        logic: "CASE WHEN grid = 0 THEN 'Pit Lane' WHEN grid = 1 THEN 'Pole' WHEN grid <= 2 THEN 'Front Row' WHEN grid <= 10 THEN 'Top 10' WHEN grid <= 15 THEN 'Midfield' ELSE 'Back of Grid' END"
        synonyms: [grid bucket, starting position group, grid band]
        role: SliceKey
      - id: finish_position_group
        type: derived
        logic: "CASE WHEN position IS NULL THEN 'Unclassified' WHEN position = 1 THEN 'P1' WHEN position <= 3 THEN 'P2-P3' WHEN position <= 10 THEN 'P4-P10' WHEN position <= 20 THEN 'P11-P20' ELSE 'P21+' END"
        synonyms: [finish band, position band, result tier]
        role: SliceKey
      - id: positions_gained_group
        type: derived
        logic: "CASE WHEN grid = 0 THEN 'Pit Lane Start' WHEN grid - positionorder > 0 THEN 'Gained' WHEN grid - positionorder = 0 THEN 'Held' ELSE 'Lost' END"
        synonyms: [grid movement, gain loss group, overtaking category]
        role: SliceKey
      - id: laps_completed
        type: derived
        logic: "laps"
        synonyms: [lap count, race laps]
        role: MeasureCandidate
      - id: race_time_text
        type: derived
        logic: "time"
        synonyms: [finish time, time gap, race time]
        role: SliceKey
      - id: fastest_lap_number
        type: derived
        logic: "fastestlap"
        synonyms: [best lap number, quickest lap number]
        role: MeasureCandidate
      - id: fastest_lap_rank
        type: derived
        logic: "rank"
        synonyms: [lap rank, best lap rank, fastest lap position]
        role: MeasureCandidate
      - id: fastest_lap_time_text
        type: derived
        logic: "fastestlaptime"
        synonyms: [best lap time, quickest lap time, lap time]
        role: SliceKey
      - id: fastest_lap_speed_text
        type: derived
        logic: "fastestlapspeed"
        synonyms: [best lap speed, lap speed text]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - constructorid (bigint)
      - driverid (bigint)
      - fastestlap (bigint)
      - fastestlapspeed (text)
      - fastestlaptime (text)
      - grid (bigint)
      - laps (bigint)
      - milliseconds (bigint)
      - number (bigint)
      - points (double precision)
      - position (bigint)
      - positionorder (bigint)
      - positiontext (text)
      - raceid (bigint)
      - rank (bigint)
      - resultid (bigint)
      - statusid (bigint)
      - time (text)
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
        synonyms: [elapsed time in ms, duration in milliseconds, time elapsed]
        desc: "The duration of the event in milliseconds, providing a numer..."
      - id: duration
        expr: "AVG(duration)"
        synonyms: [elapsed time, event length, time taken]
        desc: "The formatted elapsed time of the event, stored as text, rep..."
      - id: pit_stop_count
        expr: "COUNT(*)"
        synonyms: [number of pit stops, total stops, stop count]
        desc: "Total number of pit stop events recorded."
      - id: total_pit_stop_milliseconds
        expr: "SUM(milliseconds)"
        synonyms: [total pit lane time, cumulative stop time]
        desc: "Sum of all pit stop durations in milliseconds."
      - id: avg_pit_stop_milliseconds
        expr: "AVG(milliseconds)"
        synonyms: [mean pit stop duration, average stop time]
        desc: "Average pit stop duration in milliseconds."
      - id: avg_pit_stop_seconds
        expr: "AVG(milliseconds) / 1000.0"
        synonyms: [average pit time in seconds, mean stop seconds]
        desc: "Average pit stop duration converted to seconds."
      - id: fastest_pit_stop_milliseconds
        expr: "MIN(milliseconds)"
        synonyms: [minimum pit stop time, best pit stop time]
        desc: "Shortest recorded pit stop duration in milliseconds."
      - id: slowest_pit_stop_milliseconds
        expr: "MAX(milliseconds)"
        synonyms: [maximum pit stop time, worst pit stop time]
        desc: "Longest recorded pit stop duration in milliseconds."
      - id: distinct_drivers_with_stops
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [unique drivers stopping, active drivers in pit stops]
        desc: "Count of distinct drivers who made at least one pit stop."
      - id: distinct_races_with_stops
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [unique races, race count]
        desc: "Count of distinct races that have pit stop records."
      - id: avg_stops_per_driver_race
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT CONCAT(CAST(raceid AS TEXT), '-', CAST(driverid AS TEXT))), 0)"
        synonyms: [pit stop frequency, stops per race entry, strategy intensity]
        desc: "Average number of pit stops per driver per race entry."
    dimensions:
      - id: lap
        type: physical
        column: "lap"
        column_in_sql: "lap"
        synonyms: [lap number, race lap, lap count]
        role: MeasureCandidate
      - id: stop
        type: physical
        column: "stop"
        column_in_sql: "stop"
        synonyms: [stop number, pit stop sequence, pit stop count]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [race key, grand prix id]
        role: MeasureCandidate
      - id: driver_id
        type: derived
        logic: "driverid"
        synonyms: [driver key, driver identifier]
        role: MeasureCandidate
      - id: lap_number
        type: derived
        logic: "lap"
        synonyms: [lap, race lap, pit lap]
        role: MeasureCandidate
      - id: stop_number
        type: derived
        logic: "stop"
        synonyms: [pit stop sequence, stop sequence, nth stop]
        role: MeasureCandidate
      - id: stop_sequence_group
        type: derived
        logic: "CASE WHEN stop = 1 THEN 'First Stop' WHEN stop = 2 THEN 'Second Stop' WHEN stop >= 3 THEN 'Third Stop or Later' ELSE 'Unknown' END"
        synonyms: [stop category, stop order group]
        role: SliceKey
      - id: race_phase
        type: derived
        logic: "CASE WHEN lap <= 15 THEN 'Early Race' WHEN lap <= 35 THEN 'Mid Race' WHEN lap > 35 THEN 'Late Race' ELSE 'Unknown' END"
        synonyms: [race stage, lap window]
        role: SliceKey
      - id: pit_stop_duration_band
        type: derived
        logic: "CASE WHEN milliseconds < 20000 THEN 'Under 20s' WHEN milliseconds < 25000 THEN '20-25s' WHEN milliseconds < 30000 THEN '25-30s' WHEN milliseconds >= 30000 THEN '30s and Over' ELSE 'Unknown' END"
        synonyms: [stop speed band, pit speed category, duration bucket]
        role: SliceKey
      - id: pit_stop_hour
        type: derived
        logic: "CAST(SUBSTRING(time, 1, 2) AS INTEGER)"
        synonyms: [hour of stop, time of day hour]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - driverid (bigint)
      - duration (text)
      - lap (bigint)
      - milliseconds (bigint)
      - raceid (bigint)
      - stop (bigint)
      - time (text)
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
        synonyms: [number of seasons, total seasons, season total]
        desc: "Total number of championship season records in the table."
      - id: distinct_season_year_count
        expr: "COUNT(DISTINCT year)"
        synonyms: [unique years, distinct years with seasons, year count]
        desc: "Number of unique calendar years that have a season record."
      - id: distinct_season_url_count
        expr: "COUNT(DISTINCT url)"
        synonyms: [unique season pages, distinct season links]
        desc: "Number of unique season page URLs in the table."
      - id: first_season_year
        expr: "MIN(year)"
        synonyms: [earliest season, start year, inaugural year]
        desc: "Earliest calendar year present in the seasons history."
      - id: latest_season_year
        expr: "MAX(year)"
        synonyms: [most recent season, end year, last season year]
        desc: "Most recent calendar year present in the seasons history."
      - id: championship_span_years
        expr: "MAX(year) - MIN(year) + 1"
        synonyms: [history length, years of history, span of seasons]
        desc: "Number of years between the first and latest season in the t..."
      - id: average_season_year
        expr: "AVG(year)"
        synonyms: [mean season year, median-like season year, average year]
        desc: "Average calendar year across all season records, useful as a..."
    dimensions:
      - id: season_year
        type: derived
        logic: "year"
        synonyms: [year, championship year, season]
        role: MeasureCandidate
      - id: season_decade
        type: derived
        logic: "FLOOR(year / 10) * 10"
        synonyms: [decade, season decade group]
        role: MeasureCandidate
      - id: season_era
        type: derived
        logic: "CASE WHEN year < 1960 THEN 'Early Era (Before 1960)' WHEN year < 1980 THEN 'Classic Era (1960-1979)' WHEN year < 2000 THEN 'Modern Era (1980-1999)' WHEN year < 2020 THEN 'Hybrid Era (2000-2019)' ELSE 'Current Era (2020 Onward)' END"
        synonyms: [era, historical period, season period]
        role: SliceKey
      - id: is_pre_world_championship_season
        type: derived
        logic: "CASE WHEN year < 1950 THEN 'Yes' ELSE 'No' END"
        synonyms: [pre-championship flag, non-championship season flag]
        role: SliceKey
      - id: seasons_since_inception
        type: derived
        logic: "year - 1950"
        synonyms: [years since 1950, championship age, season index]
        role: MeasureCandidate
      - id: season_label
        type: derived
        logic: "'Season ' || CAST(year AS TEXT)"
        synonyms: [season name, season display name]
        role: SliceKey
      - id: season_url
        type: derived
        logic: "url"
        synonyms: [season link, season page, reference URL]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - url (text)
      - year (bigint)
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
        synonyms: [final qualifying time, Q3 time, pole lap time]
        desc: "The best lap time set by the driver in the final qualifying ..."
      - id: q2
        expr: "MIN(q2)"
        synonyms: [second qualifying time, Q2 time, intermediate qualifying lap]
        desc: "The best lap time set by the driver in the second qualifying..."
      - id: q1
        expr: "MIN(q1)"
        synonyms: [first qualifying time, Q1 time, opening qualifying lap]
        desc: "The best lap time set by the driver in the first qualifying ..."
      - id: qualifying_entries
        expr: "COUNT(qualifyid)"
        synonyms: [qualifying count, entries, number of qualifying results]
        desc: "Count of driver qualifying entries (one row per driver per r..."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, unique drivers, number of drivers]
        desc: "Number of unique drivers who took part in qualifying."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of grands prix, events]
        desc: "Number of unique race events covered by qualifying sessions."
      - id: distinct_constructors
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, number of teams, unique constructors]
        desc: "Number of unique constructors (teams) fielding drivers in qu..."
      - id: q1_participants
        expr: "COUNT(NULLIF(q1, ''))"
        synonyms: [Q1 entries, Q1 starters]
        desc: "Number of entries that recorded a lap time in Q1."
      - id: q2_participants
        expr: "COUNT(NULLIF(q2, ''))"
        synonyms: [Q2 entries, Q2 starters]
        desc: "Number of entries that recorded a lap time in Q2."
      - id: q3_participants
        expr: "COUNT(NULLIF(q3, ''))"
        synonyms: [Q3 entries, top ten qualifiers, Q3 starters]
        desc: "Number of entries that recorded a lap time in Q3."
      - id: q3_qualification_rate
        expr: "COUNT(NULLIF(q3, '')) * 1.0 / NULLIF(COUNT(qualifyid), 0)"
        synonyms: [Q3 advancement rate, Q3 percentage, top ten rate]
        desc: "Share of qualifying entries that progressed to Q3."
      - id: pole_count
        expr: "COUNT(CASE WHEN position = 1 THEN qualifyid END)"
        synonyms: [poles, pole positions, pole sitter count]
        desc: "Number of qualifying entries that finished in grid position ..."
      - id: pole_rate
        expr: "COUNT(CASE WHEN position = 1 THEN qualifyid END) * 1.0 / NULLIF(COUNT(qualifyid), 0)"
        synonyms: [pole percentage, pole conversion rate]
        desc: "Share of qualifying entries that secured pole position."
      - id: average_grid_position
        expr: "AVG(position)"
        synonyms: [average qualifying position, mean grid slot, avg grid]
        desc: "Average qualifying finishing position; lower values indicate..."
      - id: best_grid_position
        expr: "MIN(position)"
        synonyms: [best qualifying position, highest grid slot, top grid position]
        desc: "Best (lowest) qualifying position achieved."
      - id: worst_grid_position
        expr: "MAX(position)"
        synonyms: [lowest qualifying position, last grid slot]
        desc: "Worst (highest) qualifying position recorded."
      - id: average_q1_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q1, ''), ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(NULLIF(q1, ''), ':', 2) AS REAL(10, 3)))"
        synonyms: [average Q1 time, mean Q1 lap, Q1 pace]
        desc: "Average Q1 best lap time converted from M:SS.mmm text to sec..."
      - id: average_q2_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q2, ''), ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(NULLIF(q2, ''), ':', 2) AS REAL(10, 3)))"
        synonyms: [average Q2 time, mean Q2 lap, Q2 pace]
        desc: "Average Q2 best lap time converted from M:SS.mmm text to sec..."
      - id: average_q3_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL(10, 3)))"
        synonyms: [average Q3 time, mean Q3 lap, Q3 pace]
        desc: "Average Q3 best lap time converted from M:SS.mmm text to sec..."
      - id: fastest_q3_lap_seconds
        expr: "MIN(CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL(10, 3)))"
        synonyms: [best Q3 time, quickest Q3 lap, fastest pole lap]
        desc: "Fastest Q3 best lap time in the selected scope, converted to..."
      - id: average_q1_to_q3_gain_seconds
        expr: "AVG(CASE WHEN NULLIF(q1, '') IS NOT NULL AND NULLIF(q3, '') IS NOT NULL THEN (CAST(SPLIT_PART(q1, ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(q1, ':', 2) AS REAL(10, 3))) - (CAST(SPLIT_PART(q3, ':', 1) AS REAL(10, 3)) * 60 + CAST(SPLIT_PART(q3, ':', 2) AS REAL(10, 3))) END)"
        synonyms: [Q1 to Q3 improvement, session improvement, qualifying gain]
        desc: "Average time improvement from Q1 to Q3 best laps for entries..."
    dimensions:
      - id: position
        type: physical
        column: "position"
        column_in_sql: "position"
        synonyms: [grid position, qualifying rank, starting order]
        role: MeasureCandidate
      - id: qualifying_position
        type: derived
        logic: "position"
        synonyms: [grid position, qualifying rank, starting position, grid slot]
        role: MeasureCandidate
      - id: position_group
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Pole' WHEN position <= 2 THEN 'Front Row' WHEN position <= 10 THEN 'Top 10' ELSE 'Outside Top 10' END"
        synonyms: [grid band, qualifying tier, position bucket]
        role: SliceKey
      - id: is_pole_position
        type: derived
        logic: "CASE WHEN position = 1 THEN 'Pole' ELSE 'Not Pole' END"
        synonyms: [pole flag, pole sitter indicator]
        role: SliceKey
      - id: qualifying_segment_reached
        type: derived
        logic: "CASE WHEN NULLIF(q3, '') IS NOT NULL THEN 'Q3' WHEN NULLIF(q2, '') IS NOT NULL THEN 'Q2' WHEN NULLIF(q1, '') IS NOT NULL THEN 'Q1' ELSE 'None' END"
        synonyms: [session reached, knockout stage reached, highest segment, elimination round]
        role: SliceKey
      - id: eliminated_in_segment
        type: derived
        logic: "CASE WHEN NULLIF(q2, '') IS NULL THEN 'Q1' WHEN NULLIF(q3, '') IS NULL THEN 'Q2' ELSE 'Q3' END"
        synonyms: [knockout round, elimination stage, dropped out in]
        role: SliceKey
      - id: has_q3_time
        type: derived
        logic: "CASE WHEN NULLIF(q3, '') IS NOT NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [Q3 qualifier, made Q3]
        role: SliceKey
      - id: car_number
        type: derived
        logic: "number"
        synonyms: [race number, car number, driver number]
        role: MeasureCandidate
      - id: race_id
        type: derived
        logic: "raceid"
        synonyms: [event ID, grand prix ID, race key]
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
        synonyms: [qualifying entry ID, result key, qualifying key]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - constructorid (bigint)
      - driverid (bigint)
      - number (bigint)
      - position (bigint)
      - q1 (text)
      - q2 (text)
      - q3 (text)
      - qualifyid (bigint)
      - raceid (bigint)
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
        synonyms: [number of statuses, status records, total status codes]
        desc: "Counts the number of status records (one per statusid) in th..."
      - id: distinct_status_label_count
        expr: "COUNT(DISTINCT status)"
        synonyms: [unique status labels, distinct finish reasons]
        desc: "Counts the number of distinct status text labels."
      - id: classified_finish_status_count
        expr: "SUM(CASE WHEN status = 'Finished' OR status LIKE '%Lap%' THEN 1 ELSE 0 END)"
        synonyms: [finished count, classified finishes, finishers status count]
        desc: "Counts status values that represent a classified finish, eit..."
      - id: lapped_finish_status_count
        expr: "SUM(CASE WHEN status LIKE '%Lap%' THEN 1 ELSE 0 END)"
        synonyms: [lapped finishes, laps down count, lapped status count]
        desc: "Counts status values indicating the driver finished but was ..."
      - id: dnf_status_count
        expr: "SUM(CASE WHEN status <> 'Finished' AND status NOT LIKE '%Lap%' THEN 1 ELSE 0 END)"
        synonyms: [did not finish count, retirement count, non-finish status count]
        desc: "Counts status values representing a did-not-finish outcome, ..."
      - id: mechanical_failure_status_count
        expr: "SUM(CASE WHEN status IN ('Engine', 'Gearbox', 'Hydraulics', 'Brakes', 'Suspension', 'Electrical', 'Power Unit', 'Transmission', 'Oil leak', 'Water leak') THEN 1 ELSE 0 END)"
        synonyms: [mechanical DNF count, technical failure count, reliability failure status count]
        desc: "Counts status values tied to mechanical or technical failure..."
      - id: accident_status_count
        expr: "SUM(CASE WHEN status IN ('Accident', 'Collision', 'Collision damage', 'Spun off') THEN 1 ELSE 0 END)"
        synonyms: [crash count, incident DNF count, collision status count]
        desc: "Counts status values tied to accidents or collisions, includ..."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, current stage, record status]
        role: SliceKey
      - id: status_id
        type: derived
        logic: "statusid"
        synonyms: [status key, status code, finish status id]
        role: MeasureCandidate
      - id: status_category
        type: derived
        logic: "CASE WHEN status = 'Finished' THEN 'Finished' WHEN status LIKE '%Lap%' THEN 'Lapped Finish' WHEN status IN ('Engine', 'Gearbox', 'Hydraulics', 'Brakes', 'Suspension', 'Electrical', 'Power Unit', 'Transmission', 'Oil leak', 'Water leak') THEN 'Mechanical Failure' WHEN status IN ('Accident', 'Collision', 'Collision damage', 'Spun off') THEN 'Accident' WHEN status IN ('Retired', 'Withdrew', 'Did not qualify', 'Did not prequalify', 'Excluded', 'Disqualified') THEN 'Other DNF' ELSE 'Other' END"
        synonyms: [status group, finish category, DNF category, outcome category]
        role: SliceKey
      - id: finish_outcome
        type: derived
        logic: "CASE WHEN status = 'Finished' OR status LIKE '%Lap%' THEN 'Classified Finish' ELSE 'Did Not Finish' END"
        synonyms: [finished flag, classified status, DNF flag]
        role: SliceKey
      - id: is_dnf
        type: derived
        logic: "CASE WHEN status <> 'Finished' AND status NOT LIKE '%Lap%' THEN TRUE ELSE FALSE END"
        synonyms: [DNF indicator, did not finish flag, retired flag]
        role: Dimension
      - id: is_lapped_finish
        type: derived
        logic: "CASE WHEN status LIKE '%Lap%' THEN TRUE ELSE FALSE END"
        synonyms: [lapped flag, laps down indicator]
        role: Dimension
      - id: laps_down
        type: derived
        logic: "CASE WHEN status LIKE '%Lap%' THEN CAST(REGEXP_EXTRACT(status, '([0-9]+)', 1) AS INTEGER) ELSE 0 END"
        synonyms: [laps behind, lap deficit, lapped margin]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - status (text)
      - statusid (bigint)
    joins:
      - target_table: results
        condition: "LEFT JOIN results ON status.statusid = results.statusid"
        cardinality: many_to_one
