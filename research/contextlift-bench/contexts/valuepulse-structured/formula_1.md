semantic_models:
  - table_name: constructorResults
    name: "Constructor Race Points Results"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint) · constructor identifier
        observed: 11,082 rows, 0% empty, 172 distinct, range 1 .. 210
        points to: many rows here → one constructors row (join constructors.constructorid)
      - constructorresultsid (bigint) · constructor result record identifier
        observed: 11,082 rows, 0% empty, 11,082 distinct, range 1 .. 15579
        rule: Unique per row; serves as the primary key of this table.
      - points (double precision) · championship points awarded
        observed: 11,082 rows, 0% empty, 45 distinct, range 0 .. 66
        rule: Constructor points for one race; 0 means no points scored, not missing.
      - raceid (bigint) · race event identifier
        observed: 11,082 rows, 0% empty, 907 distinct, range 1 .. 982
        points to: many rows here → one races row (join races.raceid)
      - status (text) · race entry outcome
        observed: 11,082 rows, 99.8% empty, 1 distinct, range D .. D
        values: 'D' (17) = Disqualified from the race
        rule: Almost always empty; 'D' marks a disqualified entry. Empty does not mean missing data.
    joins:
      - target_table: constructors
        condition: "LEFT JOIN constructors ON constructorresults.constructorid = constructors.constructorid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON constructorresults.raceid = races.raceid"
        cardinality: many_to_one
    measures:
      - id: points
        expr: "SUM(points)"
        synonyms: [championship points, race points, score]
        desc: "The championship points awarded to a constructor for a race result."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [championship points, total points scored, constructor points total]
        desc: "Sum of championship points awarded to constructors across all race results."
      - id: average_points_per_result
        expr: "AVG(points)"
        synonyms: [average points, mean points per race entry, points per result]
        desc: "Mean championship points awarded per constructor race result, including zero-point results."
      - id: max_points_single_result
        expr: "MAX(points)"
        synonyms: [peak race points, best single-race points, highest points score]
        desc: "Highest number of points awarded to a constructor in one race result."
      - id: result_count
        expr: "COUNT(constructorresultsid)"
        synonyms: [number of results, race entries, constructor race count]
        desc: "Number of constructor race result records."
      - id: scoring_result_count
        expr: "COUNT(CASE WHEN points > 0 THEN 1 END)"
        synonyms: [points-scoring results, scoring entries, results with points]
        desc: "Number of constructor race results that earned at least one championship point."
      - id: zero_point_result_count
        expr: "COUNT(CASE WHEN points = 0 THEN 1 END)"
        synonyms: [non-scoring results, no-point results, zero-point entries]
        desc: "Number of constructor race results that earned no championship points."
      - id: scoring_rate
        expr: "COUNT(CASE WHEN points > 0 THEN 1 END) * 1.0 / NULLIF(COUNT(constructorresultsid), 0)"
        synonyms: [points conversion rate, scoring percentage, points finish rate]
        desc: "Share of constructor race results that earned at least one championship point."
      - id: disqualified_result_count
        expr: "COUNT(CASE WHEN status = 'D' THEN 1 END)"
        synonyms: [disqualifications, DSQ count, disqualified entries]
        desc: "Number of constructor race results with status D, meaning disqualified from the race."
      - id: distinct_constructor_count
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [number of teams, unique teams, constructor count]
        desc: "Number of unique constructors (teams) with at least one result in the selection."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [number of races, unique races, race count]
        desc: "Number of unique races represented in the selection."
  - table_name: constructors
    name: "Formula 1 Constructor Reference Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint) · numeric constructor identifier
        observed: 208 rows, 0% empty, 208 distinct, range 1 .. 210
        rule: Values range 1 to 210 across 208 rows, so IDs are not contiguous; do not assume gaps-free sequence.
        points to: many rows here → one results row (join results.constructorid); many rows here → one constructorstandings row (join constructorstandings.constructorid); many rows here → one constructorresults row (join constructorresults.constructorid); many rows here → one qualifying row (join qualifying.constructorid)
      - constructorref (text) · human-readable constructor reference code
        observed: 208 rows, 0% empty, 208 distinct, range adams .. zakspeed
        rule: Unique per row across all 208 rows, so usable as an alternate key.
      - name (text) · official constructor team name
        observed: 208 rows, 0% empty, 208 distinct, range AFM .. Zakspeed
      - nationality (text) · country of registration
        observed: 208 rows, 0% empty, 24 distinct, range American .. Swiss
        values: 'British' (85) = Constructor registered in the United Kingdom; 'American' (39) = Constructor registered in the United States; 'Italian' (29) = Constructor registered in Italy; 'French' (12) = Constructor registered in France; 'German' (10) = Constructor registered in Germany; 'Japanese' (5) = Constructor registered in Japan; 'Swiss' (4) = Constructor registered in Switzerland; 'Dutch' (3) = Constructor registered in the Netherlands; 'South African' (3) = Constructor registered in South Africa; 'Russian' (2) = Constructor registered in Russia; 'Canadian' (2) = Constructor registered in Canada; 'Malaysian' (2) = Constructor registered in Malaysia; 'Brazilian' (1) = Constructor registered in Brazil; 'Belgium' (1) = Constructor registered in Belgium (label lacks '-n'); 'Irish' (1) = Constructor registered in Ireland; 'Spanish' (1) = Constructor registered in Spain; 'Mexican' (1) = Constructor registered in Mexico; 'Rhodesian' (1) = Constructor from former Rhodesia, now Zimbabwe; 'Hong Kong' (1) = Constructor registered in Hong Kong; 'Austrian' (1) = Constructor registered in Austria; 'East German' (1) = Constructor from former East Germany (GDR); 'New Zealand' (1) = Constructor registered in New Zealand; 'Australian' (1) = Constructor registered in Australia; 'Indian' (1) = Constructor registered in India
      - url (text) · external reference page address
        observed: 208 rows, 0% empty, 171 distinct, range http://en.wikipedia.org/wiki/A.J._Watson .. http://en.wikipedia.org/wiki/Zakspeed
        rule: Not unique per row: 171 distinct URLs across 208 rows, so 37 rows share a URL with another.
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
    measures:
      - id: constructor_count
        expr: "COUNT(constructorid)"
        synonyms: [number of constructors, team count, total teams, constructor total]
        desc: "Number of constructor records in the table."
      - id: distinct_constructor_refs
        expr: "COUNT(DISTINCT constructorref)"
        synonyms: [unique constructor refs, distinct team codes]
        desc: "Number of unique constructor reference codes."
      - id: distinct_nationalities
        expr: "COUNT(DISTINCT nationality)"
        synonyms: [nationality count, number of countries represented]
        desc: "Number of unique nationality values across constructors."
      - id: distinct_wikipedia_urls
        expr: "COUNT(DISTINCT url)"
        synonyms: [unique reference links, distinct wiki links]
        desc: "Number of unique external reference page URLs assigned to constructors."
      - id: british_constructor_count
        expr: "COUNT(CASE WHEN nationality = 'British' THEN constructorid END)"
        synonyms: [UK constructors, British teams]
        desc: "Number of constructors registered in the United Kingdom."
      - id: american_constructor_count
        expr: "COUNT(CASE WHEN nationality = 'American' THEN constructorid END)"
        synonyms: [US constructors, American teams]
        desc: "Number of constructors registered in the United States."
      - id: british_constructor_share
        expr: "COUNT(CASE WHEN nationality = 'British' THEN constructorid END) * 1.0 / NULLIF(COUNT(constructorid), 0)"
        synonyms: [UK constructor percentage, British team share]
        desc: "Proportion of all constructors that are registered in the United Kingdom."
  - table_name: constructorStandings
    name: "Formula 1 Constructor Championship Standings History"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint) · constructor team identifier
        observed: 11,836 rows, 0% empty, 156 distinct, range 1 .. 210
        rule: Join key to constructor reference data.
        points to: many rows here → one constructors row (join constructors.constructorid)
      - constructorstandingsid (bigint) · standings record identifier
        observed: 11,836 rows, 0% empty, 11,836 distinct, range 1 .. 26872
        rule: Primary key; one row per constructor per race.
      - points (double precision) · cumulative championship points [unit: points]
        observed: 11,836 rows, 0% empty, 436 distinct, range 0 .. 765, unit points
        rule: Cumulative within a season; higher values mean a better standing.
      - position (bigint) · numeric championship rank
        observed: 11,836 rows, 0% empty, 22 distinct, range 1 .. 22
        rule: Numeric counterpart of positiontext; use for ordering and comparisons.
      - positiontext (text) · standing position as text
        observed: 11,836 rows, 0% empty, 23 distinct, range 1 .. E
        values: '3' (906) = Championship standing: third place; '1' (906) = Championship standing: first place; '2' (906) = Championship standing: second place; '5' (905) = Championship standing: fifth place; '4' (905) = Championship standing: fourth place; '6' (905) = Championship standing: sixth place; '7' (901) = Championship standing: seventh place; '8' (889) = Championship standing: eighth place; '9' (875) = Championship standing: ninth place; '10' (839) = Championship standing: tenth place; '11' (706) = Championship standing: eleventh place; '12' (497) = Championship standing: twelfth place; '13' (389) = Championship standing: thirteenth place; '14' (333) = Championship standing: fourteenth place; '15' (300) = Championship standing: fifteenth place; '16' (227) = Championship standing: sixteenth place; '17' (179) = Championship standing: seventeenth place; '18' (124) = Championship standing: eighteenth place; '19' (94) = Championship standing: nineteenth place; '20' (29) = Championship standing: twentieth place; 'E' (17) = Excluded from championship standings; '21' (3) = Championship standing: twenty-first place; '22' (1) = Championship standing: twenty-second place
        rule: Text type, so lexical order puts '10' before '2'; use position for numeric comparisons.
      - raceid (bigint) · race event identifier
        observed: 11,836 rows, 0% empty, 906 distinct, range 1 .. 982
        rule: Many rows share one race, one per constructor.
        points to: many rows here → one races row (join races.raceid)
      - wins (bigint) · cumulative race victories
        observed: 11,836 rows, 0% empty, 20 distinct, range 0 .. 19
        rule: Cumulative within a season; summing across rows double-counts wins.
    joins:
      - target_table: constructors
        condition: "LEFT JOIN constructors ON constructorstandings.constructorid = constructors.constructorid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON constructorstandings.raceid = races.raceid"
        cardinality: many_to_one
    measures:
      - id: wins
        expr: "SUM(wins)"
        synonyms: [race victories, first-place finishes, total wins]
        desc: "The cumulative number of race victories recorded for a constructor in the standings."
      - id: points
        expr: "SUM(points)"
        synonyms: [championship points, score, total points]
        desc: "The cumulative championship points earned by a constructor in the standings."
      - id: standings_record_count
        expr: "COUNT(constructorstandingsid)"
        synonyms: [record count, standings entries, constructor-race entries]
        desc: "Number of constructor standings records (one per constructor per race event)."
      - id: distinct_constructors
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, unique teams, number of constructors]
        desc: "Number of unique constructors (teams) appearing in the standings."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, events covered, number of grands prix]
        desc: "Number of unique race events covered by the standings."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [points sum, championship points total, cumulative points]
        desc: "Sum of cumulative championship points across standings records. Points are cumulative per race, so this is most meaningful when filtered to a single race or constructor-race snapshot."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [mean points, avg points, typical points]
        desc: "Average cumulative championship points per standings record."
      - id: max_points
        expr: "MAX(points)"
        synonyms: [highest points, maximum points, points high]
        desc: "Highest cumulative championship points value recorded in the selected standings."
      - id: average_wins
        expr: "AVG(wins)"
        synonyms: [avg wins, mean wins, average victories]
        desc: "Average cumulative race victories per standings record. Wins are cumulative, so do not sum them across races."
      - id: max_wins
        expr: "MAX(wins)"
        synonyms: [maximum wins, most wins, win high]
        desc: "Highest cumulative race victory count recorded in the selected standings, typically a constructor's season total at the final race."
      - id: average_championship_position
        expr: "AVG(position)"
        synonyms: [avg rank, mean position, average standing]
        desc: "Average numeric championship rank across standings records. Lower values indicate stronger standings."
      - id: best_championship_position
        expr: "MIN(position)"
        synonyms: [best rank, top position, highest standing]
        desc: "Best (lowest) numeric championship rank achieved in the selected standings."
      - id: leader_record_count
        expr: "COUNT(CASE WHEN position = 1 THEN constructorstandingsid END)"
        synonyms: [first place count, leading records, pole standings count]
        desc: "Number of standings records where the constructor held first place in the championship."
      - id: records_with_wins
        expr: "COUNT(CASE WHEN wins > 0 THEN constructorstandingsid END)"
        synonyms: [winning records, records with victories, win snapshots]
        desc: "Number of standings records where the constructor had at least one race victory recorded."
      - id: excluded_record_count
        expr: "COUNT(CASE WHEN positiontext = 'E' THEN constructorstandingsid END)"
        synonyms: [excluded entries, disqualified standings, E status count]
        desc: "Number of standings records where the constructor was excluded from championship standings (positiontext = 'E')."
  - table_name: drivers
    name: "Formula 1 Driver Reference Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - code (text) · three-letter timing abbreviation
        observed: 840 rows, 90.1% empty, 80 distinct, range ALB .. ZON
        rule: Mostly empty; filter out nulls before using it to identify drivers.
      - dob (text) · date of birth
        observed: 840 rows, 0.1% empty, 821 distinct
        rule: Nearly complete; a few blanks need null handling in age calculations.
      - driverid (bigint) · system driver identifier
        observed: 840 rows, 0% empty, 840 distinct, range 1 .. 841
        rule: Unique per row; use as the primary key for joins.
        points to: many rows here → one pitstops row (join pitstops.driverid); many rows here → one driverstandings row (join driverstandings.driverid); many rows here → one results row (join results.driverid); many rows here → one laptimes row (join laptimes.driverid); many rows here → one qualifying row (join qualifying.driverid)
      - driverref (text) · unique driver text slug
        observed: 840 rows, 0% empty, 840 distinct, range Cannoc .. zunino
        rule: Unique per row; appears to derive from surname, so it can serve as a join key.
      - forename (text) · given first name
        observed: 840 rows, 0% empty, 465 distinct
      - nationality (text) · driver's represented country
        observed: 840 rows, 0% empty, 41 distinct
      - number (bigint) · permanent race number
        observed: 840 rows, 95.7% empty, 36 distinct, range 2 .. 99
        rule: Mostly empty; many drivers have no race number, so do not assume coverage.
      - surname (text) · family name
        observed: 840 rows, 0% empty, 784 distinct
      - url (text) · driver profile page URL
        observed: 840 rows, 0% empty, 840 distinct, range  .. http://en.wikipedia.org/wiki/Zsolt_Baumgartner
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
    measures:
      - id: driver_count
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [number of drivers, total drivers, roster size, driver total]
        desc: "Number of distinct drivers in the roster."
      - id: nationality_count
        expr: "COUNT(DISTINCT nationality)"
        synonyms: [countries represented, distinct nationalities, number of nationalities]
        desc: "Number of distinct countries of citizenship represented in the driver roster."
      - id: drivers_with_code
        expr: "COUNT(CASE WHEN code IS NOT NULL AND TRIM(code) <> '' THEN driverid END)"
        synonyms: [drivers with code, coded drivers, drivers with timing code]
        desc: "Number of drivers that have a populated three-letter timing and broadcast code."
      - id: drivers_with_race_number
        expr: "COUNT(CASE WHEN number IS NOT NULL THEN driverid END)"
        synonyms: [numbered drivers, drivers with car number, drivers with permanent number]
        desc: "Number of drivers that have a permanent race number assigned."
      - id: avg_race_number
        expr: "AVG(number)"
        synonyms: [mean race number, average car number, avg driver number]
        desc: "Average permanent race number across drivers that have one assigned."
      - id: drivers_missing_dob
        expr: "COUNT(CASE WHEN dob IS NULL OR TRIM(dob) = '' THEN driverid END)"
        synonyms: [missing birth dates, no dob count, incomplete birth records]
        desc: "Number of driver records with a null or blank date of birth."
  - table_name: driverStandings
    name: "Formula 1 Driver Championship Standings"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - driverid (bigint) · driver system identifier
        observed: 31,578 rows, 0% empty, 833 distinct, range 1 .. 841
        points to: many rows here → one drivers row (join drivers.driverid)
      - driverstandingsid (bigint) · standings record identifier
        observed: 31,578 rows, 0% empty, 31,578 distinct, range 1 .. 68460
      - points (double precision) · accumulated championship points total
        observed: 31,578 rows, 0% empty, 337 distinct, range 0 .. 397
        rule: Cumulative total at snapshot; 0 is a valid value, not missing.
      - position (bigint) · numeric championship rank
        observed: 31,578 rows, 0% empty, 108 distinct, range 1 .. 108
        rule: Lower value = higher championship rank; 1 is the leader at that snapshot.
      - positiontext (text) · standings position as text
        observed: 31,578 rows, 0% empty, 109 distinct, range 1 .. D
        rule: Text form of position; non-numeric codes such as 'D' mark special outcomes, so cast carefully before numeric comparison.
      - raceid (bigint) · race event system identifier
        observed: 31,578 rows, 0% empty, 970 distinct, range 1 .. 982
        points to: many rows here → one races row (join races.raceid)
      - wins (bigint) · cumulative race victories count
        observed: 31,578 rows, 0% empty, 14 distinct, range 0 .. 13
        rule: Cumulative within a season snapshot; 0 means no wins yet, not missing.
    joins:
      - target_table: drivers
        condition: "LEFT JOIN drivers ON driverstandings.driverid = drivers.driverid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON driverstandings.raceid = races.raceid"
        cardinality: many_to_one
    measures:
      - id: wins
        expr: "SUM(wins)"
        synonyms: [race wins, victories, first-place finishes]
        desc: "The cumulative number of race victories recorded for a driver in a standings snapshot."
      - id: points
        expr: "SUM(points)"
        synonyms: [championship points, score, total points]
        desc: "The total championship points accumulated by a driver in a standings snapshot."
      - id: total_standings_records
        expr: "COUNT(driverstandingsid)"
        synonyms: [standings snapshots, standings rows, snapshot count]
        desc: "Count of driver standings snapshot records (one row per driver per race snapshot)."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [number of drivers, unique drivers, driver count]
        desc: "Count of unique drivers appearing in the driver standings."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [number of races, unique races, race count]
        desc: "Count of unique races that have driver standings snapshots."
      - id: average_points
        expr: "AVG(points)"
        synonyms: [avg points, mean points, average championship points]
        desc: "Average cumulative championship points across standings snapshots."
      - id: max_points
        expr: "MAX(points)"
        synonyms: [peak points, highest points, max championship points]
        desc: "Highest cumulative championship points recorded in any standings snapshot."
      - id: max_wins
        expr: "MAX(wins)"
        synonyms: [peak wins, highest win count, max race wins]
        desc: "Highest cumulative race victory count recorded in any standings snapshot."
      - id: average_wins
        expr: "AVG(wins)"
        synonyms: [avg wins, mean wins, average race wins]
        desc: "Average cumulative race victory count across standings snapshots."
      - id: snapshots_with_wins
        expr: "COUNT(CASE WHEN wins > 0 THEN 1 END)"
        synonyms: [winning snapshots, snapshots with victories]
        desc: "Count of standings snapshots where the driver has at least one cumulative race victory."
      - id: win_snapshot_rate
        expr: "COUNT(CASE WHEN wins > 0 THEN 1 END) * 1.0 / NULLIF(COUNT(driverstandingsid), 0)"
        synonyms: [win rate, percent of snapshots with wins, winning driver share]
        desc: "Share of standings snapshots in which the driver has at least one cumulative race victory."
  - table_name: circuits
    name: "Formula 1 Circuit Reference Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alt (bigint) · elevation above sea level [unit: m]
        observed: 72 rows, 100% empty, 0 distinct, unit m
        rule: All rows empty; no elevation data is available.
      - circuitid (bigint) · numeric circuit identifier
        observed: 72 rows, 0% empty, 72 distinct, range 2 .. 73
        rule: Unique per row; use as the join key.
        points to: many rows here → one races row (join races.circuitid)
      - circuitref (text) · unique text slug code
        observed: 72 rows, 0% empty, 72 distinct, range BAK .. zolder
        rule: Mixed case; compare case-insensitively.
      - country (text) · country of circuit location
        observed: 72 rows, 0% empty, 32 distinct, range Argentina .. USA
      - lat (double precision) · north-south geographic coordinate
        observed: 72 rows, 0% empty, 71 distinct, range -34.9272 .. 57.2653
        rule: Negative values are south of the equator.
      - lng (double precision) · east-west geographic coordinate
        observed: 72 rows, 0% empty, 71 distinct, range -118.189 .. 138.927
        rule: Negative values are west of the prime meridian.
      - location (text) · city or local area
        observed: 72 rows, 0% empty, 69 distinct, range Abu Dhabi .. Zandvoort
        rule: Not unique: 69 distinct values across 72 rows, so some circuits share a location.
      - name (text) · official circuit name
        observed: 72 rows, 0% empty, 72 distinct, range A1-Ring .. Zolder
      - url (text) · circuit reference web page
        observed: 72 rows, 0% empty, 72 distinct, range http://en.wikipedia.org/wiki/A1-Ring .. http://en.wikipedia.org/wiki/Zolder
        rule: All observed values are en.wikipedia.org pages.
    joins:
      - target_table: races
        condition: "LEFT JOIN races ON circuits.circuitid = races.circuitid"
        cardinality: many_to_one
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
        synonyms: [countries with circuits, country coverage, number of countries]
        desc: "Number of distinct countries that host at least one circuit."
      - id: distinct_location_count
        expr: "COUNT(DISTINCT location)"
        synonyms: [distinct cities, location coverage, number of locations]
        desc: "Number of distinct cities or local areas where circuits are situated."
      - id: avg_circuits_per_country
        expr: "COUNT(circuitid) * 1.0 / NULLIF(COUNT(DISTINCT country), 0)"
        synonyms: [circuits per country, country circuit density]
        desc: "Average number of circuits per distinct country."
      - id: avg_latitude
        expr: "AVG(lat)"
        synonyms: [mean latitude, centroid latitude]
        desc: "Mean north-south coordinate of circuits; a proxy for the centroid of the circuit footprint."
      - id: avg_longitude
        expr: "AVG(lng)"
        synonyms: [mean longitude, centroid longitude]
        desc: "Mean east-west coordinate of circuits; a proxy for the centroid of the circuit footprint."
      - id: min_latitude
        expr: "MIN(lat)"
        synonyms: [min latitude, southernmost circuit latitude]
        desc: "Lowest (most southern) latitude among circuits."
      - id: max_latitude
        expr: "MAX(lat)"
        synonyms: [max latitude, northernmost circuit latitude]
        desc: "Highest (most northern) latitude among circuits."
      - id: min_longitude
        expr: "MIN(lng)"
        synonyms: [min longitude, westernmost circuit longitude]
        desc: "Lowest (most western) longitude among circuits."
      - id: max_longitude
        expr: "MAX(lng)"
        synonyms: [max longitude, easternmost circuit longitude]
        desc: "Highest (most eastern) longitude among circuits."
      - id: southern_hemisphere_circuit_count
        expr: "SUM(CASE WHEN lat < 0 THEN 1 ELSE 0 END)"
        synonyms: [circuits south of equator, southern circuits]
        desc: "Number of circuits with latitude below zero."
      - id: western_hemisphere_circuit_count
        expr: "SUM(CASE WHEN lng < 0 THEN 1 ELSE 0 END)"
        synonyms: [circuits west of prime meridian, western circuits, Americas circuits]
        desc: "Number of circuits with longitude below zero."
  - table_name: lapTimes
    name: "Formula 1 Race Lap Timing History"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - driverid (bigint) · driver identifier
        observed: 420,369 rows, 0% empty, 121 distinct, range 1 .. 841
        rule: IDs are sparse: 121 distinct values within 1 to 841, so do not assume contiguity or use the range as a count.
        points to: many rows here → one drivers row (join drivers.driverid)
      - lap (bigint) · sequential lap number in race
        observed: 420,369 rows, 0% empty, 78 distinct, range 1 .. 78
      - milliseconds (bigint) · lap duration in milliseconds [unit: ms]
        observed: 420,369 rows, 0% empty, 67,578 distinct, range 67411 .. 7507547, unit ms
        rule: Unit is ms. Appears to be the numeric source of the formatted time column, so use it for ordering and arithmetic.
      - position (bigint) · running race position after lap
        observed: 420,369 rows, 0% empty, 24 distinct, range 1 .. 24
        rule: 1 is the leading position at lap completion; lower values mean better running position.
      - raceid (bigint) · race identifier
        observed: 420,369 rows, 0% empty, 389 distinct, range 1 .. 982
        rule: IDs are sparse: 389 distinct values within 1 to 982, so do not assume contiguity or use the range as a count.
        points to: many rows here → one races row (join races.raceid)
      - time (text) · formatted lap time text [unit: mm:ss.SSS]
        observed: 420,369 rows, 0% empty, 67,578 distinct, range 10:32.179 .. 9:45.712, format time (m:ss or h:mm:ss), unit mm:ss.SSS
        rule: Text in m:ss.SSS form, so string order is not chronological. Compare laps using milliseconds instead.
    joins:
      - target_table: drivers
        condition: "LEFT JOIN drivers ON laptimes.driverid = drivers.driverid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON laptimes.raceid = races.raceid"
        cardinality: many_to_one
    measures:
      - id: milliseconds
        expr: "AVG(milliseconds)"
        synonyms: [lap time (ms), elapsed milliseconds, lap duration]
        desc: "The duration of the lap in milliseconds, used for precise lap-time analysis."
      - id: total_laps
        expr: "COUNT(*)"
        synonyms: [lap count, number of laps, laps recorded]
        desc: "Count of recorded lap records."
      - id: average_lap_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [avg lap time, mean lap time, average pace ms]
        desc: "Mean lap duration in milliseconds across the selected laps."
      - id: average_lap_time_seconds
        expr: "AVG(milliseconds) / 1000.0"
        synonyms: [avg lap time seconds, average pace seconds]
        desc: "Mean lap duration converted to seconds."
      - id: fastest_lap_time_ms
        expr: "MIN(milliseconds)"
        synonyms: [best lap time, quickest lap, minimum lap time]
        desc: "Minimum lap duration in milliseconds, i.e. the quickest lap in the selection."
      - id: slowest_lap_time_ms
        expr: "MAX(milliseconds)"
        synonyms: [worst lap time, maximum lap time, longest lap]
        desc: "Maximum lap duration in milliseconds, useful for spotting pit stops, safety car or red flag laps."
      - id: lap_time_std_dev_ms
        expr: "STDDEV(milliseconds)"
        synonyms: [pace consistency, lap time variability, lap time spread]
        desc: "Standard deviation of lap durations in milliseconds, a measure of pace consistency across a race or driver stint."
      - id: total_race_time_ms
        expr: "SUM(milliseconds)"
        synonyms: [cumulative lap time, total time on track, sum of lap times]
        desc: "Sum of lap durations in milliseconds for the selected laps."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, number of drivers, unique drivers]
        desc: "Number of unique drivers with recorded laps."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of races, unique races]
        desc: "Number of unique races with recorded laps."
  - table_name: races
    name: "Formula 1 Race Calendar History"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - circuitid (bigint) · circuit identifier
        observed: 976 rows, 0% empty, 72 distinct, range 1 .. 73
        rule: Foreign key linking to the circuits table; many races share one circuit.
        points to: many rows here → one circuits row (join circuits.circuitid)
      - date (text) · race calendar date
        observed: 976 rows, 0% empty, 976 distinct, range 1950-05-13 .. 2017-11-26, format YYYY-MM-DD
        rule: Format is YYYY-MM-DD; earlier date means earlier race.
      - name (text) · official race event name
        observed: 976 rows, 0% empty, 42 distinct, range Abu Dhabi Grand Prix .. United States Grand Prix West
      - raceid (bigint) · unique race identifier
        observed: 976 rows, 0% empty, 976 distinct, range 1 .. 988
        rule: Primary key; one row per race event.
        points to: many rows here → one pitstops row (join pitstops.raceid); many rows here → one driverstandings row (join driverstandings.raceid); many rows here → one results row (join results.raceid); many rows here → one laptimes row (join laptimes.raceid); many rows here → one constructorstandings row (join constructorstandings.raceid); many rows here → one constructorresults row (join constructorresults.raceid); many rows here → one qualifying row (join qualifying.raceid)
      - round (bigint) · race position within season
        observed: 976 rows, 0% empty, 21 distinct, range 1 .. 21
        rule: Sequential order within a single year; restart at 1 each season, so pair with year for uniqueness.
      - time (text) · scheduled local start time
        observed: 976 rows, 74.9% empty, 20 distinct
        rule: Empty for about three quarters of rows; treat empty as unknown start time, not midnight.
      - url (text) · reference page web address
        observed: 976 rows, 0% empty, 976 distinct, range http://en.wikipedia.org/wiki/1950_Belgian_Grand_Prix .. https://en.wikipedia.org/wiki/2017_United_States_Grand_Prix
      - year (bigint) · championship season year
        observed: 976 rows, 0% empty, 68 distinct, range 1950 .. 2017
        points to: many rows here → one seasons row (join seasons.year)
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
    measures:
      - id: race_count
        expr: "COUNT(raceid)"
        synonyms: [number of races, total races, grand prix count, events held]
        desc: "Number of race events in the table."
      - id: distinct_circuit_count
        expr: "COUNT(DISTINCT circuitid)"
        synonyms: [circuits used, unique tracks, number of venues]
        desc: "Number of unique circuits that hosted at least one race."
      - id: season_count
        expr: "COUNT(DISTINCT year)"
        synonyms: [number of seasons, championship years, years covered]
        desc: "Number of distinct championship seasons (years) represented."
      - id: distinct_race_name_count
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique grand prix names, distinct event names]
        desc: "Number of unique race event names, such as Grand Prix names."
      - id: average_races_per_season
        expr: "COUNT(raceid) * 1.0 / NULLIF(COUNT(DISTINCT year), 0)"
        synonyms: [average calendar size, races per year, season length]
        desc: "Average number of races held per championship season, computed as total races divided by distinct seasons."
      - id: average_round_number
        expr: "AVG(round)"
        synonyms: [mean round, average race position in calendar]
        desc: "Average sequential round position of races within their seasons."
      - id: max_round_number
        expr: "MAX(round)"
        synonyms: [longest season round, final round reached]
        desc: "Highest round number reached in any season, indicating the longest season calendar."
      - id: races_with_scheduled_time
        expr: "COUNT(CASE WHEN time IS NOT NULL AND time <> '' THEN raceid END)"
        synonyms: [races with start time, timed races, races with known start time]
        desc: "Count of races that have a recorded local start time (time is roughly 75 percent empty)."
      - id: first_race_date
        expr: "MIN(DATE(date))"
        synonyms: [earliest race date, start date]
        desc: "Earliest race date in the selected data."
      - id: last_race_date
        expr: "MAX(DATE(date))"
        synonyms: [most recent race date, end date]
        desc: "Latest race date in the selected data."
  - table_name: results
    name: "Formula 1 Race Results History"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint) · team foreign key
        observed: 23,657 rows, 0% empty, 207 distinct, range 1 .. 210
        points to: many rows here → one constructors row (join constructors.constructorid)
      - driverid (bigint) · driver foreign key
        observed: 23,657 rows, 0% empty, 840 distinct, range 1 .. 841
        points to: many rows here → one drivers row (join drivers.driverid)
      - fastestlap (bigint) · lap number of fastest
        observed: 23,657 rows, 77.7% empty, 77 distinct, range 2 .. 78
        rule: Lap number, not a time. Empty for most rows.
      - fastestlapspeed (text) · fastest lap top speed [unit: km/h]
        observed: 23,657 rows, 77.7% empty, 5,045 distinct, range 100.615 .. 91.610, unit km/h
        rule: Stored as text; cast to numeric before comparing or aggregating. Empty for most rows.
      - fastestlaptime (text) · fastest lap time text [unit: min]
        observed: 23,657 rows, 77.7% empty, 4,955 distinct, range 1:07.411 .. 3:22.300, format time (m:ss or h:mm:ss), unit min
        rule: Stored as m:ss.sss text; convert before numeric sorting. Empty for most rows.
      - grid (bigint) · starting grid slot
        observed: 23,657 rows, 0% empty, 35 distinct, range 0 .. 34
        rule: 1 is pole position; 0 appears to mark a pit-lane start.
      - laps (bigint) · laps completed by driver
        observed: 23,657 rows, 0% empty, 172 distinct, range 0 .. 200
      - milliseconds (bigint) · total race time milliseconds [unit: ms]
        observed: 23,657 rows, 74.8% empty, 5,923 distinct, range 1474899 .. 15090540, unit ms
        rule: Empty for about three-quarters of rows; empty does not mean zero.
      - number (bigint) · car number displayed
        observed: 23,657 rows, 0% empty, 128 distinct, range 0 .. 208
      - points (double precision) · championship points awarded
        observed: 23,657 rows, 0% empty, 33 distinct, range 0 .. 50
      - position (bigint) · official classified finishing position
        observed: 23,657 rows, 44.5% empty, 33 distinct, range 1 .. 33
        rule: Null when the driver was not classified; use positionorder for full ordering.
      - positionorder (bigint) · sorting finishing order
        observed: 23,657 rows, 0% empty, 39 distinct, range 1 .. 39
        rule: Includes non-classified finishers; use for ordering, not official standings.
      - positiontext (text) · displayed finishing position text
        observed: 23,657 rows, 0% empty, 39 distinct, range 1 .. W
        rule: Text field; non-numeric codes such as R, D, or W replace numbers for unclassified results.
      - raceid (bigint) · race event foreign key
        observed: 23,657 rows, 0% empty, 970 distinct, range 1 .. 982
        points to: many rows here → one races row (join races.raceid)
      - rank (bigint) · fastest lap rank
        observed: 23,657 rows, 77.1% empty, 25 distinct, range 0 .. 24
        rule: 1 is quickest lap; 0 appears to mark an unranked entry.
      - resultid (bigint) · result row primary key
        observed: 23,657 rows, 0% empty, 23,657 distinct, range 1 .. 23661
        rule: Unique per driver-race row; values are not contiguous.
      - statusid (bigint) · race outcome status key
        observed: 23,657 rows, 0% empty, 132 distinct, range 1 .. 136
        rule: Foreign key to the status lookup table; join it to get outcome labels.
        points to: many rows here → one status row (join status.statusid)
      - time (text) · race time or gap text [unit: s]
        observed: 23,657 rows, 74.8% empty, 5,755 distinct, range + 1:06.7 .. 4:04:39.537, unit s
        rule: Mixes leader totals with '+' gaps in text; parse before numeric use.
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
    measures:
      - id: milliseconds
        expr: "SUM(milliseconds)"
        synonyms: [total race time ms, elapsed time in ms, finish time milliseconds]
        desc: "The total elapsed race time for a driver in milliseconds, used for precise time comparisons."
      - id: laps
        expr: "SUM(laps)"
        synonyms: [lap count, laps run, completed laps]
        desc: "The number of laps a driver completed during the race."
      - id: points
        expr: "SUM(points)"
        synonyms: [score, race points, championship score]
        desc: "The championship points awarded to a driver for their result in a race."
      - id: result_count
        expr: "COUNT(resultid)"
        synonyms: [entries, number of results, starts count]
        desc: "Number of individual driver race results (entries) in the selected scope."
      - id: total_points
        expr: "SUM(points)"
        synonyms: [points total, sum of points, championship points]
        desc: "Sum of championship points awarded across the selected race results."
      - id: average_points_per_result
        expr: "AVG(points)"
        synonyms: [average points, points per start, mean points]
        desc: "Mean championship points earned per race result."
      - id: win_count
        expr: "COUNT(CASE WHEN positionorder = 1 THEN resultid END)"
        synonyms: [wins, race wins, victories]
        desc: "Number of results where the finishing order is 1, meaning the driver finished first."
      - id: win_rate
        expr: "SUM(CASE WHEN positionorder = 1 THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [win percentage, win ratio, percentage of wins]
        desc: "Share of results that finished first (finishing order 1) out of all results."
      - id: podium_count
        expr: "COUNT(CASE WHEN positionorder <= 3 THEN resultid END)"
        synonyms: [podiums, top three finishes, podium finishes]
        desc: "Number of results finishing in the top three by finishing order."
      - id: podium_rate
        expr: "SUM(CASE WHEN positionorder <= 3 THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [podium percentage, podium ratio, top three rate]
        desc: "Share of results finishing in the top three by finishing order out of all results."
      - id: average_finishing_position
        expr: "AVG(positionorder)"
        synonyms: [average finish, mean finishing order, avg position]
        desc: "Mean finishing order across results; lower values indicate better performance."
      - id: average_grid_position
        expr: "AVG(grid)"
        synonyms: [average starting position, avg grid, mean qualifying position]
        desc: "Mean starting grid slot across results; includes grid value 0, which is retained as recorded."
      - id: average_positions_gained
        expr: "AVG(CASE WHEN grid > 0 THEN grid - positionorder END)"
        synonyms: [places gained, grid gain, position change]
        desc: "Mean difference between starting grid slot and finishing order; positive values indicate places gained, computed only for results with a grid slot above 0."
      - id: classified_finish_count
        expr: "COUNT(position)"
        synonyms: [classified finishes, finishers, official finishes]
        desc: "Number of results with an official numeric finishing position (not null)."
      - id: unclassified_finish_rate
        expr: "SUM(CASE WHEN position IS NULL THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(resultid), 0)"
        synonyms: [DNF rate, retirement rate, non-classified rate]
        desc: "Share of results with no official numeric finishing position, used as a proxy for non-finishes such as retirements or disqualifications."
      - id: total_laps_completed
        expr: "SUM(laps)"
        synonyms: [laps total, sum of laps, laps covered]
        desc: "Sum of laps completed across the selected race results."
      - id: average_laps_completed
        expr: "AVG(laps)"
        synonyms: [average laps, mean laps, laps per race]
        desc: "Mean number of laps completed per race result."
      - id: average_race_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [average race time, mean race duration, avg race time ms]
        desc: "Mean total race time in milliseconds for results where a time is recorded; null times are excluded."
      - id: fastest_lap_count
        expr: "COUNT(CASE WHEN rank = 1 THEN resultid END)"
        synonyms: [fastest laps, quickest lap count, fastest lap awards]
        desc: "Number of results where the driver set the quickest fastest lap in the race (fastest-lap rank 1)."
      - id: average_fastest_lap_speed_kmh
        expr: "AVG(CAST(NULLIF(fastestlapspeed, '') AS REAL))"
        synonyms: [average top speed, avg fastest lap speed, mean lap speed]
        desc: "Mean top speed recorded during the fastest lap, converted from text; empty values are excluded."
      - id: distinct_driver_count
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [number of drivers, unique drivers, driver count]
        desc: "Number of unique drivers appearing in the selected results."
      - id: distinct_constructor_count
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [number of teams, unique constructors, team count]
        desc: "Number of unique constructors (teams) appearing in the selected results."
      - id: distinct_race_count
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [number of races, unique races, race count]
        desc: "Number of unique race events represented in the selected results."
  - table_name: pitStops
    name: "Formula 1 Pit Stop Performance Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - driverid (bigint) · driver identifier
        observed: 6,070 rows, 0% empty, 54 distinct, range 1 .. 841
        points to: many rows here → one drivers row (join drivers.driverid)
      - duration (text) · formatted elapsed time text [unit: s]
        observed: 6,070 rows, 0% empty, 4,713 distinct, range 12.897 .. 59.555, unit s
        rule: Text field; values may use minute notation, so sort or compare using milliseconds.
      - lap (bigint) · race lap number of event
        observed: 6,070 rows, 0% empty, 73 distinct, range 1 .. 74
      - milliseconds (bigint) · stop or lap elapsed time [unit: ms]
        observed: 6,070 rows, 0% empty, 4,713 distinct, range 12897 .. 2011266, unit ms
        rule: Numeric elapsed time; use for comparisons and aggregates instead of the text duration column.
      - raceid (bigint) · race identifier
        observed: 6,070 rows, 0% empty, 131 distinct, range 841 .. 982
        points to: many rows here → one races row (join races.raceid)
      - stop (bigint) · driver's pit stop sequence
        observed: 6,070 rows, 0% empty, 6 distinct, range 1 .. 6
        values: '1' (2,680) = First pit stop made by the driver in the race; '2' (2,097) = Second pit stop made by the driver in the race; '3' (966) = Third pit stop made by the driver in the race; '4' (251) = Fourth pit stop made by the driver in the race; '5' (63) = Fifth pit stop made by the driver in the race; '6' (13) = Sixth pit stop made by the driver in the race
        rule: Counts up per driver within a race; 1 is the first stop.
      - time (text) · race clock time of event
        observed: 6,070 rows, 0% empty, 4,872 distinct
        rule: Text clock value; use lap and stop for ordering rather than sorting this string.
    joins:
      - target_table: drivers
        condition: "LEFT JOIN drivers ON pitstops.driverid = drivers.driverid"
        cardinality: many_to_one
      - target_table: races
        condition: "LEFT JOIN races ON pitstops.raceid = races.raceid"
        cardinality: many_to_one
    measures:
      - id: milliseconds
        expr: "SUM(milliseconds)"
        synonyms: [elapsed time in ms, duration in milliseconds, lap time (ms)]
        desc: "The elapsed time of a lap or pit stop, recorded in milliseconds."
      - id: duration
        expr: "MIN(duration)"
        synonyms: [lap time, elapsed time, stop duration]
        desc: "The formatted elapsed time of a lap or pit stop, typically shown as minutes, seconds, and milliseconds."
      - id: total_pit_stops
        expr: "COUNT(*)"
        synonyms: [pit stop count, number of stops, stop count]
        desc: "Count of pit stop records."
      - id: total_pit_stop_time_ms
        expr: "SUM(milliseconds)"
        synonyms: [total stop time, cumulative pit time, sum of pit stop duration]
        desc: "Sum of elapsed pit stop time in milliseconds across all records."
      - id: avg_pit_stop_time_ms
        expr: "AVG(milliseconds)"
        synonyms: [average stop time ms, mean pit time, avg pit duration]
        desc: "Mean elapsed pit stop time in milliseconds."
      - id: avg_pit_stop_time_seconds
        expr: "AVG(milliseconds) / 1000.0"
        synonyms: [average pit stop seconds, avg stop time s, mean pit time in seconds]
        desc: "Mean elapsed pit stop time converted to seconds."
      - id: fastest_pit_stop_ms
        expr: "MIN(milliseconds)"
        synonyms: [best pit stop, minimum stop time, quickest stop]
        desc: "Minimum elapsed pit stop time in milliseconds."
      - id: slowest_pit_stop_ms
        expr: "MAX(milliseconds)"
        synonyms: [worst pit stop, maximum stop time, longest stop]
        desc: "Maximum elapsed pit stop time in milliseconds."
      - id: pit_stop_time_std_dev_ms
        expr: "STDDEV(milliseconds)"
        synonyms: [pit stop variability, stop time consistency, pit time stddev]
        desc: "Standard deviation of pit stop time in milliseconds, indicating consistency."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [drivers who stopped, unique drivers, driver count]
        desc: "Count of unique drivers who made at least one recorded pit stop."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, races with stops, unique races]
        desc: "Count of unique races with at least one recorded pit stop."
      - id: avg_stops_per_driver_race
        expr: "COUNT(*) * 1.0 / COUNT(DISTINCT CONCAT(raceid, '-', driverid))"
        synonyms: [stops per driver race, average number of pit stops, pit stop frequency]
        desc: "Pit stop records divided by unique driver-race combinations."
      - id: avg_lap_of_pit_stop
        expr: "AVG(lap)"
        synonyms: [average stop lap, mean pit lap, typical pit lap]
        desc: "Mean lap number at which pit stops occurred."
  - table_name: seasons
    name: "Formula 1 Season History"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - url (text) · season reference webpage address
        observed: 68 rows, 0% empty, 68 distinct, range http://en.wikipedia.org/wiki/1950_Formula_One_season .. https://en.wikipedia.org/wiki/2017_Formula_One_season
        rule: Wikipedia page for that season; http and https variants both appear, so compare with care.
      - year (bigint) · championship season year
        observed: 68 rows, 0% empty, 68 distinct, range 1950 .. 2017
        rule: Unique per row, so each row is one season; earlier year = older season.
        points to: many rows here → one races row (join races.year)
    joins:
      - target_table: races
        condition: "LEFT JOIN races ON seasons.year = races.year"
        cardinality: many_to_one
    measures:
      - id: season_count
        expr: "COUNT(*)"
        synonyms: [number of seasons, total seasons, season total]
        desc: "Number of championship season records in the table."
      - id: distinct_season_years
        expr: "COUNT(DISTINCT year)"
        synonyms: [unique years, years covered, distinct years]
        desc: "Number of unique calendar years covered by the season records."
      - id: earliest_season_year
        expr: "MIN(year)"
        synonyms: [first season year, start year, minimum year]
        desc: "First calendar year with a championship season in the table."
      - id: latest_season_year
        expr: "MAX(year)"
        synonyms: [last season year, end year, maximum year]
        desc: "Most recent calendar year with a championship season in the table."
      - id: season_span_years
        expr: "MAX(year) - MIN(year)"
        synonyms: [years between first and last season, covered period length, era length]
        desc: "Difference between the latest and earliest season years, measuring how long the covered period runs."
      - id: average_season_year
        expr: "AVG(year)"
        synonyms: [mean year, average year, typical season year]
        desc: "Mean calendar year across the season records, useful for profiling where the records cluster in time."
  - table_name: qualifying
    name: "Formula 1 Qualifying Session Results"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - constructorid (bigint) · Constructor team identifier
        observed: 7,397 rows, 0% empty, 41 distinct, range 1 .. 210
        points to: many rows here → one constructors row (join constructors.constructorid)
      - driverid (bigint) · Driver surrogate identifier
        observed: 7,397 rows, 0% empty, 151 distinct, range 1 .. 841
        points to: many rows here → one drivers row (join drivers.driverid)
      - number (bigint) · Race car number
        observed: 7,397 rows, 0% empty, 48 distinct, range 0 .. 99
      - position (bigint) · Final qualifying rank
        observed: 7,397 rows, 0% empty, 28 distinct, range 1 .. 28
        rule: 1 is the fastest; lower values mean better qualifying results.
      - q1 (text) · Q1 fastest lap time [unit: min:sec]
        observed: 7,397 rows, 1.6% empty, 6,635 distinct, range 16:42.640 .. 2:33.885, format time (m:ss or h:mm:ss), unit min:sec
        rule: Stored as text; parse before comparing, since string order misranks m:ss and h:mm:ss values.
      - q2 (text) · Q2 fastest lap time [unit: min:sec]
        observed: 7,397 rows, 51.5% empty, 3,403 distinct, range  .. 2:12.470, unit min:sec
        rule: Stored as text; parse before comparing times. Empty appears to mean the driver did not reach Q2.
      - q3 (text) · Q3 fastest lap time [unit: min:sec]
        observed: 7,397 rows, 71% empty, 2,066 distinct, range  .. 2:09.776, unit min:sec
        rule: Stored as text; parse before comparing times. Empty appears to mean the driver did not reach Q3.
      - qualifyid (bigint) · Qualifying result record identifier
        observed: 7,397 rows, 0% empty, 7,397 distinct, range 1 .. 7419
        rule: Unique per row, so each row is one driver's entry in one race.
      - raceid (bigint) · Race event identifier
        observed: 7,397 rows, 0% empty, 339 distinct, range 1 .. 982
        points to: many rows here → one races row (join races.raceid)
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
    measures:
      - id: q3
        expr: "MIN(q3)"
        synonyms: [Q3 time, final qualifying lap, Q3 best lap]
        desc: "The fastest lap time a driver set in the final qualifying session (Q3) of a race weekend, stored as text."
      - id: q2
        expr: "MIN(q2)"
        synonyms: [Q2 time, second qualifying lap, Q2 best lap]
        desc: "The fastest lap time a driver set in the second qualifying session (Q2) of a race weekend, stored as text."
      - id: q1
        expr: "MIN(q1)"
        synonyms: [Q1 time, first qualifying lap, Q1 best lap]
        desc: "The fastest lap time a driver set in the first qualifying session (Q1) of a race weekend, stored as text."
      - id: position
        expr: "AVG(position)"
        synonyms: [grid position, qualifying rank, starting position]
        desc: "The final ranked position of a driver in the qualifying session, where 1 is the fastest."
      - id: qualifying_entries
        expr: "COUNT(qualifyid)"
        synonyms: [qualifying results, grid entries, qualifying count, driver qualifying appearances]
        desc: "Count of driver qualifying result records, one per driver per race weekend."
      - id: pole_position_count
        expr: "SUM(CASE WHEN position = 1 THEN 1 ELSE 0 END)"
        synonyms: [poles, pole count, number of poles]
        desc: "Number of qualifying records where the driver ranked 1st and secured pole position."
      - id: pole_position_rate
        expr: "SUM(CASE WHEN position = 1 THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(qualifyid), 0)"
        synonyms: [pole rate, pole percentage, pole conversion rate]
        desc: "Share of qualifying entries that resulted in pole position."
      - id: front_row_count
        expr: "SUM(CASE WHEN position <= 2 THEN 1 ELSE 0 END)"
        synonyms: [front row starts, front row qualifiers]
        desc: "Number of qualifying records finishing in positions 1 or 2 (front row of the grid)."
      - id: top_three_count
        expr: "SUM(CASE WHEN position <= 3 THEN 1 ELSE 0 END)"
        synonyms: [podium qualifiers, top 3 qualifying finishes]
        desc: "Number of qualifying records finishing in the top three positions."
      - id: average_qualifying_position
        expr: "AVG(position)"
        synonyms: [avg grid position, average grid slot, mean qualifying rank, average quali position]
        desc: "Mean final qualifying rank across entries, where lower values indicate faster qualifying performance."
      - id: best_qualifying_position
        expr: "MIN(position)"
        synonyms: [best grid position, best quali result, highest qualifying finish]
        desc: "Highest qualifying rank achieved (lowest position number) in the selected scope."
      - id: q2_reach_rate
        expr: "COUNT(NULLIF(q2, '')) * 1.0 / NULLIF(COUNT(qualifyid), 0)"
        synonyms: [Q2 progression rate, passed Q1 rate, Q2 qualification rate]
        desc: "Share of qualifying entries that set a time in Q2, meaning the driver progressed past Q1."
      - id: q3_reach_rate
        expr: "COUNT(NULLIF(q3, '')) * 1.0 / NULLIF(COUNT(qualifyid), 0)"
        synonyms: [Q3 appearance rate, final session rate, top 10 shootout rate]
        desc: "Share of qualifying entries that set a time in Q3, meaning the driver reached the final shootout."
      - id: average_q1_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q1, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(q1, ''), ':', 2) AS REAL))"
        synonyms: [avg Q1 time, mean Q1 lap, average first session lap]
        desc: "Mean best Q1 lap time converted from m:ss.mmm text to seconds."
      - id: average_q3_lap_seconds
        expr: "AVG(CAST(SPLIT_PART(NULLIF(q3, ''), ':', 1) AS REAL) * 60 + CAST(SPLIT_PART(NULLIF(q3, ''), ':', 2) AS REAL))"
        synonyms: [avg Q3 time, mean pole-shootout lap, average final session lap]
        desc: "Mean best Q3 lap time converted from m:ss.mmm text to seconds, considering only entries that reached Q3."
      - id: distinct_races
        expr: "COUNT(DISTINCT raceid)"
        synonyms: [race count, number of grands prix, events covered]
        desc: "Number of unique race weekends in the selected scope."
      - id: distinct_drivers
        expr: "COUNT(DISTINCT driverid)"
        synonyms: [driver count, unique drivers, number of drivers]
        desc: "Number of unique drivers who took part in qualifying in the selected scope."
      - id: distinct_constructors
        expr: "COUNT(DISTINCT constructorid)"
        synonyms: [team count, unique teams, number of constructors]
        desc: "Number of unique constructors (teams) that entered qualifying in the selected scope."
  - table_name: status
    name: "Race Finish Status Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - status (text) · race finishing outcome text
        observed: 134 rows, 0% empty, 134 distinct, range +1 Lap .. Withdrew
        rule: Each of the 134 values is distinct; values like '+1 Lap' denote lapped finishes rather than retirements.
      - statusid (bigint) · unique status identifier
        observed: 134 rows, 0% empty, 134 distinct, range 1 .. 136
        rule: Values range 1 to 136 with 134 distinct rows, so ids are not contiguous; join on this key rather than assuming gaps mean missing data.
        points to: many rows here → one results row (join results.statusid)
    joins:
      - target_table: results
        condition: "LEFT JOIN results ON status.statusid = results.statusid"
        cardinality: many_to_one
    measures:
      - id: status_count
        expr: "COUNT(*)"
        synonyms: [number of statuses, total status outcomes, status total]
        desc: "Count of status records in the reference table."
      - id: distinct_status_count
        expr: "COUNT(DISTINCT status)"
        synonyms: [unique statuses, distinct finishing outcomes, number of distinct status labels]
        desc: "Count of unique status text values."
      - id: lapped_status_count
        expr: "COUNT(CASE WHEN status LIKE '%Lap%' THEN statusid END)"
        synonyms: [lapped finishes, lapped outcomes, number of lapped statuses]
        desc: "Count of status records whose text contains 'Lap', such as '+1 Lap', indicating a driver finished behind the leader by one or more laps."
