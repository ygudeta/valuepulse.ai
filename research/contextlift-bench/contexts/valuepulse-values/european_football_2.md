semantic_models:
  - table_name: Country
    name: "European Football Country Reference"
    type: Physical Table
    measures:
      - id: country_count
        expr: "COUNT(ID)"
        synonyms: [number of countries, total countries, country total]
        desc: "Total number of country records in the table."
      - id: distinct_country_count
        expr: "COUNT(DISTINCT ID)"
        synonyms: [unique countries, distinct countries, country id count]
        desc: "Number of unique country identifiers in the table."
      - id: countries_missing_name
        expr: "SUM(CASE WHEN NAME IS NULL THEN 1 ELSE 0 END)"
        synonyms: [unnamed countries, blank country names, missing country names]
        desc: "Number of country records with no name value."
      - id: avg_country_name_length
        expr: "AVG(DBMS_LOB.GETLENGTH(NAME))"
        synonyms: [average name length, mean country name length]
        desc: "Average number of characters in country names."
    dimensions:
      - id: country_id
        type: derived
        logic: "ID"
        synonyms: [country key, country identifier, country code number]
        role: MeasureCandidate
      - id: country_name
        type: derived
        logic: "DBMS_LOB.SUBSTR(NAME, 4000, 1)"
        synonyms: [country, nation, nation name, country label]
        role: SliceKey
      - id: country_name_initial
        type: derived
        logic: "UPPER(DBMS_LOB.SUBSTR(NAME, 1, 1))"
        synonyms: [name first letter, alphabetical group, starting letter]
        role: SliceKey
      - id: country_name_length_group
        type: derived
        logic: "CASE WHEN DBMS_LOB.GETLENGTH(NAME) <= 10 THEN 'Short' WHEN DBMS_LOB.GETLENGTH(NAME) <= 20 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length band, name size category]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - ID (NUMBER): The unique numeric identifier for the record.
      - NAME (CLOB): The free-text name assigned to the record or entity.
    joins:
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.COUNTRY.ID = EUROPEAN_FOOTBALL_2.MATCH.COUNTRY_ID"
        cardinality: many_to_one
      - target_table: League
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.LEAGUE ON EUROPEAN_FOOTBALL_2.COUNTRY.ID = EUROPEAN_FOOTBALL_2.LEAGUE.COUNTRY_ID"
        cardinality: many_to_one
  - table_name: League
    name: "European Football League Directory"
    type: Physical Table
    measures:
      - id: league_count
        expr: "COUNT(ID)"
        synonyms: [number of leagues, total leagues, league total]
        desc: "Counts the number of league records (rows) in the table."
      - id: distinct_league_count
        expr: "COUNT(DISTINCT ID)"
        synonyms: [unique leagues, distinct leagues, league id count]
        desc: "Counts the number of unique league identifiers."
      - id: country_count
        expr: "COUNT(DISTINCT COUNTRY_ID)"
        synonyms: [number of countries, distinct countries, countries with leagues]
        desc: "Counts the number of distinct countries that have at least one league."
      - id: leagues_per_country
        expr: "CAST(COUNT(ID) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT COUNTRY_ID), 0)"
        synonyms: [average leagues per country, league density, leagues by country ratio]
        desc: "Average number of leagues per country, calculated as league count divided by distinct country count."
      - id: named_league_count
        expr: "COUNT(NAME)"
        synonyms: [leagues with names, labeled leagues, non-missing league names]
        desc: "Counts leagues that have a non-null name."
      - id: avg_league_name_length
        expr: "AVG(LENGTH(NAME))"
        synonyms: [average name length, mean league name length]
        desc: "Average number of characters in league names."
    dimensions:
      - id: league_id
        type: derived
        logic: "ID"
        synonyms: [league key, league identifier, league code]
        role: Dimension
      - id: league_name
        type: derived
        logic: "NAME"
        synonyms: [league, competition name, league title]
        role: SliceKey
      - id: country_id
        type: physical
        column: "country_id"
        column_in_sql: "COUNTRY_ID"
        synonyms: [country key, nation id, country code]
        role: Dimension
      - id: league_name_first_letter
        type: derived
        logic: "SUBSTRING(NAME, 1, 1)"
        synonyms: [name initial, alphabetical group, league initial]
        role: SliceKey
      - id: league_name_length_band
        type: derived
        logic: "CASE WHEN NAME IS NULL THEN 'Unknown' WHEN LENGTH(NAME) <= 10 THEN 'Short' WHEN LENGTH(NAME) <= 20 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length category, league name size group]
        role: SliceKey
      - id: name_completeness_status
        type: derived
        logic: "CASE WHEN NAME IS NULL THEN 'Missing Name' ELSE 'Has Name' END"
        synonyms: [data completeness, name status, missing name flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - COUNTRY_ID (NUMBER): The identifier linking the record to its associated country in a reference table.
      - ID (NUMBER): The unique system-generated identifier for the record.
      - NAME (CLOB): The descriptive name text assigned to the record, stored as a large text value.
    joins:
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.LEAGUE.ID = EUROPEAN_FOOTBALL_2.MATCH.LEAGUE_ID"
        cardinality: many_to_one
      - target_table: Country
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.COUNTRY ON EUROPEAN_FOOTBALL_2.LEAGUE.COUNTRY_ID = EUROPEAN_FOOTBALL_2.COUNTRY.ID"
        cardinality: many_to_one
  - table_name: Match
    name: "European Football Match Results"
    type: Physical Table
    measures:
      - id: match_count
        expr: "COUNT(MATCH_API_ID)"
        synonyms: [number of matches, games played, total matches]
        desc: "Number of matches in the current filter context."
      - id: total_home_goals
        expr: "SUM(HOME_TEAM_GOAL)"
        synonyms: [home goals, goals scored at home]
        desc: "Sum of goals scored by home teams."
      - id: total_away_goals
        expr: "SUM(AWAY_TEAM_GOAL)"
        synonyms: [away goals, goals scored away]
        desc: "Sum of goals scored by away teams."
      - id: total_goals
        expr: "SUM(HOME_TEAM_GOAL + AWAY_TEAM_GOAL)"
        synonyms: [combined goals, goals scored, goal total]
        desc: "Sum of all goals scored by both teams across matches."
      - id: avg_goals_per_match
        expr: "AVG(HOME_TEAM_GOAL + AWAY_TEAM_GOAL)"
        synonyms: [goals per game, average total goals, scoring rate]
        desc: "Average combined goals (home plus away) per match."
      - id: avg_home_goals
        expr: "AVG(HOME_TEAM_GOAL)"
        synonyms: [home goals per match, home scoring average]
        desc: "Average goals scored by the home team per match."
      - id: avg_away_goals
        expr: "AVG(AWAY_TEAM_GOAL)"
        synonyms: [away goals per match, away scoring average]
        desc: "Average goals scored by the away team per match."
      - id: home_goal_differential
        expr: "SUM(HOME_TEAM_GOAL - AWAY_TEAM_GOAL)"
        synonyms: [goal difference, net goals home, goal margin total]
        desc: "Sum of home goals minus away goals across matches. Positive values indicate net home scoring advantage."
      - id: avg_goal_margin
        expr: "AVG(ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL))"
        synonyms: [average winning margin, match margin, score gap]
        desc: "Average absolute difference in goals between teams per match, measuring how decisive results are."
      - id: home_wins
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [home victories, home team wins]
        desc: "Count of matches where the home team scored more goals than the away team."
      - id: away_wins
        expr: "SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [away victories, away team wins, road wins]
        desc: "Count of matches where the away team scored more goals than the home team."
      - id: draws
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [tied matches, stalemates]
        desc: "Count of matches ending with equal goals for both teams."
      - id: home_win_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [home win percentage, home winning ratio]
        desc: "Proportion of matches won by the home team."
      - id: away_win_rate
        expr: "CAST(SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [away win percentage, road win rate]
        desc: "Proportion of matches won by the away team."
      - id: draw_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [draw percentage, tie rate]
        desc: "Proportion of matches ending in a draw."
      - id: home_advantage_index
        expr: "CAST((SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 ELSE 0 END) - SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 ELSE 0 END)) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [home edge, home advantage percentage points]
        desc: "Home win rate minus away win rate. Positive values indicate a home advantage."
      - id: home_points
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 3 WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [home team points, home standings points]
        desc: "League points earned by home teams (3 for a win, 1 for a draw, 0 for a loss)."
      - id: away_points
        expr: "SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 3 WHEN AWAY_TEAM_GOAL = HOME_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [away team points, road points]
        desc: "League points earned by away teams (3 for a win, 1 for a draw, 0 for a loss)."
      - id: home_clean_sheet_rate
        expr: "CAST(SUM(CASE WHEN AWAY_TEAM_GOAL = 0 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [home shutout rate, home defensive clean sheets]
        desc: "Proportion of matches in which the home team conceded no goals."
      - id: avg_home_win_odds_b365
        expr: "AVG(B365H)"
        synonyms: [bet365 home odds, average home decimal odds]
        desc: "Average Bet365 decimal odds for a home win."
      - id: avg_implied_home_win_prob_b365
        expr: "AVG(CAST(1 AS REAL) / NULLIF(B365H, 0))"
        synonyms: [bookmaker implied home probability, market home win probability]
        desc: "Average implied home win probability derived from Bet365 decimal odds, before bookmaker margin removal."
    dimensions:
      - id: season
        type: physical
        column: "season"
        column_in_sql: "SEASON"
        synonyms: [campaign, season name, year season]
        role: SliceKey
      - id: season_start_year
        type: derived
        logic: "SUBSTRING(SEASON, 1, 4)"
        synonyms: [season year, start year]
        role: SliceKey
      - id: league_id
        type: physical
        column: "league_id"
        column_in_sql: "LEAGUE_ID"
        synonyms: [competition, league code]
        role: MeasureCandidate
      - id: country_id
        type: physical
        column: "country_id"
        column_in_sql: "COUNTRY_ID"
        synonyms: [nation, country code]
        role: MeasureCandidate
      - id: stage
        type: physical
        column: "stage"
        column_in_sql: "STAGE"
        synonyms: [matchday, round, gameweek]
        role: MeasureCandidate
      - id: match_date
        type: derived
        logic: "STR_TO_DATE(SUBSTRING(CAST(\"date\" AS TEXT), 1, 10), '%Y-%m-%d')"
        synonyms: [game date, kickoff date, played on]
        role: TimeIndex
      - id: match_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(SUBSTRING(CAST(\"date\" AS TEXT), 1, 10), '%Y-%m-%d'))"
        synonyms: [year played]
        role: MeasureCandidate
      - id: match_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(SUBSTRING(CAST(\"date\" AS TEXT), 1, 10), '%Y-%m-%d'))"
        synonyms: [month played, year month]
        role: SliceKey
      - id: day_of_week
        type: derived
        logic: "STRFTIME('%uay', STR_TO_DATE(SUBSTRING(CAST(\"date\" AS TEXT), 1, 10), '%Y-%m-%d'))"
        synonyms: [weekday, match weekday]
        role: SliceKey
      - id: match_result
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 'Home Win' WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 'Draw' WHEN HOME_TEAM_GOAL < AWAY_TEAM_GOAL THEN 'Away Win' ELSE 'Unknown' END"
        synonyms: [outcome, result, full time result, W/D/L]
        role: SliceKey
      - id: goal_margin_band
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 'Draw' WHEN ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL) = 1 THEN 'One Goal' WHEN ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL) = 2 THEN 'Two Goals' ELSE 'Three Plus Goals' END"
        synonyms: [winning margin band, margin category, blowout category]
        role: SliceKey
      - id: total_goals_band
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL <= 1 THEN 'Low (0-1)' WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL <= 3 THEN 'Medium (2-3)' ELSE 'High (4+)' END"
        synonyms: [goal volume category, high scoring flag, scoring band]
        role: SliceKey
      - id: odds_favourite
        type: derived
        logic: "CASE WHEN B365H IS NULL OR B365D IS NULL OR B365A IS NULL THEN 'Unknown' WHEN B365H <= MIN(COALESCE(B365D, B365A), COALESCE(B365A, B365D)) THEN 'Home' WHEN B365A <= MIN(COALESCE(B365D, B365H), COALESCE(B365H, B365D)) THEN 'Away' ELSE 'Draw' END"
        synonyms: [market favourite, favorite outcome, favoured side]
        role: SliceKey
      - id: home_team_api_id
        type: physical
        column: "home_team_api_id"
        column_in_sql: "HOME_TEAM_API_ID"
        synonyms: [home club, host team]
        role: MeasureCandidate
      - id: away_team_api_id
        type: physical
        column: "away_team_api_id"
        column_in_sql: "AWAY_TEAM_API_ID"
        synonyms: [visiting team, away club]
        role: MeasureCandidate
      - id: match_api_id
        type: physical
        column: "match_api_id"
        column_in_sql: "MATCH_API_ID"
        synonyms: [match id, fixture id, game id]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - AWAY_PLAYER_1 (NUMBER)
      - AWAY_PLAYER_10 (NUMBER)
      - AWAY_PLAYER_11 (NUMBER)
      - AWAY_PLAYER_2 (NUMBER)
      - AWAY_PLAYER_3 (NUMBER)
      - AWAY_PLAYER_4 (NUMBER)
      - AWAY_PLAYER_5 (NUMBER)
      - AWAY_PLAYER_6 (NUMBER)
      - AWAY_PLAYER_7 (NUMBER)
      - AWAY_PLAYER_8 (NUMBER)
      - AWAY_PLAYER_9 (NUMBER)
      - AWAY_PLAYER_X1 (NUMBER)
        values: '1' (24,144) = Goalkeeper horizontal position; '2' (2); '6' (1)
      - AWAY_PLAYER_X10 (NUMBER)
        values: '4' (9,193); '7' (6,332); '5' (5,544); '9' (1,206); '6' (921); '8' (840); '3' (97); '2' (8); '1' (5)
      - AWAY_PLAYER_X11 (NUMBER)
        values: '5' (10,043); '6' (9,322); '7' (4,664); '4' (61); '3' (49); '8' (1)
      - AWAY_PLAYER_X2 (NUMBER)
        values: '2' (22,109); '3' (1,469); '1' (329); '4' (175); '6' (28); '8' (28); '5' (7); '7' (2)
      - AWAY_PLAYER_X3 (NUMBER)
        values: '4' (22,465); '5' (967); '3' (331); '6' (271); '8' (65); '2' (34); '7' (13); '9' (1)
      - AWAY_PLAYER_X4 (NUMBER)
        values: '6' (21,856); '7' (1,468); '5' (331); '8' (325); '2' (88); '4' (69); '3' (7); '1' (3)
      - AWAY_PLAYER_X5 (NUMBER)
        values: '8' (21,915); '1' (837); '2' (695); '7' (321); '6' (175); '4' (152); '3' (21); '5' (19); '9' (12)
      - AWAY_PLAYER_X6 (NUMBER)
        values: '4' (7,564); '2' (6,865); '3' (6,038); '5' (1,978); '1' (1,214); '9' (322); '6' (117); '7' (37); '8' (12)
      - AWAY_PLAYER_X7 (NUMBER)
        values: '4' (7,637); '6' (7,530); '5' (6,022); '3' (1,868); '2' (914); '7' (137); '8' (35); '1' (3); '9' (1)
      - AWAY_PLAYER_X8 (NUMBER)
        values: '6' (7,621); '3' (6,268); '7' (6,007); '5' (1,894); '4' (905); '8' (858); '2' (574); '9' (17); '1' (3)
      - AWAY_PLAYER_X9 (NUMBER)
        values: '5' (7,525); '8' (7,350); '3' (4,749); '7' (1,823); '6' (929); '4' (879); '9' (847); '2' (39); '1' (5)
      - AWAY_PLAYER_Y1 (NUMBER)
        values: '1' (24,144) = Goalkeeper vertical position; '3' (3)
      - AWAY_PLAYER_Y10 (NUMBER)
        values: '10' (13,145); '8' (7,173); '7' (1,575); '9' (1,518); '11' (655); '6' (80)
      - AWAY_PLAYER_Y11 (NUMBER)
        values: '10' (13,145); '11' (10,993); '8' (1); '7' (1)
      - AWAY_PLAYER_Y2 (NUMBER)
        values: '3' (24,147)
      - AWAY_PLAYER_Y3 (NUMBER)
        values: '3' (24,146); '7' (1)
      - AWAY_PLAYER_Y4 (NUMBER)
        values: '3' (24,145); '5' (1); '7' (1)
      - AWAY_PLAYER_Y5 (NUMBER)
        values: '3' (22,645); '7' (1,448); '5' (38); '6' (15); '9' (1)
      - AWAY_PLAYER_Y6 (NUMBER)
        values: '7' (13,954); '6' (8,054); '5' (1,715); '3' (350); '8' (70); '9' (3); '10' (1)
      - AWAY_PLAYER_Y7 (NUMBER)
        values: '7' (15,607); '6' (7,037); '8' (772); '5' (725); '3' (3); '9' (2); '10' (1)
      - AWAY_PLAYER_Y8 (NUMBER)
        values: '7' (15,903); '8' (7,265); '6' (541); '5' (412); '9' (22); '10' (3); '3' (1)
      - AWAY_PLAYER_Y9 (NUMBER)
        values: '7' (10,043); '8' (8,057); '10' (4,767); '9' (1,199); '6' (78); '11' (1); '5' (1)
      - AWAY_TEAM_API_ID (NUMBER)
      - AWAY_TEAM_GOAL (NUMBER)
        values: '1' (8,989) = Away team scored one goal; '0' (8,687) = Away team scored no goals; '2' (5,146) = Away team scored two goals; '3' (2,145) = Away team scored three goals; '4' (718) = Away team scored four goals; '5' (215) = Away team scored five goals; '6' (63) = Away team scored six goals; '7' (10) = Away team scored seven goals; '8' (5) = Away team scored eight goals; '9' (1) = Away team scored nine goals
      - B365A (BINARY_DOUBLE)
      - B365D (BINARY_DOUBLE)
      - B365H (BINARY_DOUBLE)
      - BSA (BINARY_DOUBLE)
      - BSD (BINARY_DOUBLE)
      - BSH (BINARY_DOUBLE)
      - BWA (BINARY_DOUBLE)
      - BWD (BINARY_DOUBLE)
      - BWH (BINARY_DOUBLE)
      - CARD (CLOB)
      - CORNER (CLOB)
      - COUNTRY_ID (NUMBER)
      - cross (CLOB)
      - date (CLOB)
      - FOULCOMMIT (CLOB)
      - GBA (BINARY_DOUBLE)
      - GBD (BINARY_DOUBLE)
      - GBH (BINARY_DOUBLE)
      - GOAL (CLOB)
      - HOME_PLAYER_1 (NUMBER)
      - HOME_PLAYER_10 (NUMBER)
      - HOME_PLAYER_11 (NUMBER)
      - HOME_PLAYER_2 (NUMBER)
      - HOME_PLAYER_3 (NUMBER)
      - HOME_PLAYER_4 (NUMBER)
      - HOME_PLAYER_5 (NUMBER)
      - HOME_PLAYER_6 (NUMBER)
      - HOME_PLAYER_7 (NUMBER)
      - HOME_PLAYER_8 (NUMBER)
      - HOME_PLAYER_9 (NUMBER)
      - HOME_PLAYER_X1 (NUMBER)
        values: '1' (24,146) = Goalkeeper horizontal position; '0' (11); '2' (1)
      - HOME_PLAYER_X10 (NUMBER)
        values: '4' (9,696); '7' (6,357); '5' (5,522); '9' (921); '6' (874); '8' (682); '3' (76); '1' (10); '2' (9)
      - HOME_PLAYER_X11 (NUMBER)
        values: '6' (9,796); '5' (9,571); '7' (4,654); '4' (65); '3' (59); '1' (2)
      - HOME_PLAYER_X2 (NUMBER)
        values: '2' (22,229); '3' (1,414); '1' (258); '4' (188); '6' (31); '8' (19); '0' (11); '5' (6); '7' (2)
      - HOME_PLAYER_X3 (NUMBER)
        values: '4' (22,575); '5' (920); '6' (274); '3' (257); '8' (70); '2' (33); '7' (17); '1' (1)
      - HOME_PLAYER_X4 (NUMBER)
        values: '6' (21,967); '7' (1,409); '8' (313); '5' (264); '2' (93); '4' (92); '3' (9)
      - HOME_PLAYER_X5 (NUMBER)
        values: '8' (22,056); '1' (796); '2' (690); '7' (253); '6' (175); '4' (120); '5' (27); '3' (24); '9' (6)
      - HOME_PLAYER_X6 (NUMBER)
        values: '4' (7,549); '2' (7,245); '3' (6,034); '5' (1,960); '1' (932); '9' (255); '6' (121); '7' (37); '8' (14)
      - HOME_PLAYER_X7 (NUMBER)
        values: '4' (8,073); '6' (7,526); '5' (5,998); '3' (1,543); '2' (796); '7' (161); '8' (41); '9' (7); '1' (2)
      - HOME_PLAYER_X8 (NUMBER)
        values: '6' (8,069); '3' (6,302); '7' (5,991); '5' (1,603); '8' (828); '4' (747); '2' (584); '9' (17); '1' (6)
      - HOME_PLAYER_X9 (NUMBER)
        values: '8' (7,757); '5' (7,686); '3' (4,738); '7' (1,524); '4' (826); '9' (809); '6' (756); '2' (45); '1' (6)
      - HOME_PLAYER_Y1 (NUMBER)
        values: '1' (24,146) = Goalkeeper vertical position; '0' (11); '3' (1)
      - HOME_PLAYER_Y10 (NUMBER)
        values: '10' (13,568); '8' (7,083); '9' (1,516); '7' (1,188); '11' (711); '6' (80); '3' (1)
      - HOME_PLAYER_Y11 (NUMBER)
        values: '10' (13,567); '11' (10,577); '1' (2); '3' (1)
      - HOME_PLAYER_Y2 (NUMBER)
        values: '3' (24,147); '0' (11)
      - HOME_PLAYER_Y3 (NUMBER)
        values: '3' (24,146); '5' (1)
      - HOME_PLAYER_Y4 (NUMBER)
        values: '3' (24,142); '5' (5)
      - HOME_PLAYER_Y5 (NUMBER)
        values: '3' (22,691); '7' (1,403); '5' (45); '6' (7); '8' (1)
      - HOME_PLAYER_Y6 (NUMBER)
        values: '7' (14,027); '6' (7,967); '5' (1,793); '3' (288); '8' (69); '9' (3)
      - HOME_PLAYER_Y7 (NUMBER)
        values: '7' (15,634); '6' (7,016); '5' (795); '8' (694); '9' (5); '3' (3)
      - HOME_PLAYER_Y8 (NUMBER)
        values: '7' (15,943); '8' (7,194); '6' (519); '5' (463); '9' (21); '3' (6); '10' (1)
      - HOME_PLAYER_Y9 (NUMBER)
        values: '7' (10,024); '8' (8,041); '10' (4,772); '9' (1,247); '6' (62); '1' (1)
      - HOME_TEAM_API_ID (NUMBER)
      - HOME_TEAM_GOAL (NUMBER)
        values: '1' (8,400) = Home team scored one goal; '2' (6,339) = Home team scored two goals; '0' (5,896) = Home team scored no goals; '3' (3,288) = Home team scored three goals; '4' (1,385) = Home team scored four goals; '5' (457) = Home team scored five goals; '6' (161) = Home team scored six goals; '7' (38) = Home team scored seven goals; '8' (9) = Home team scored eight goals; '9' (4) = Home team scored nine goals; '10' (2) = Home team scored ten goals
      - ID (NUMBER)
      - IWA (BINARY_DOUBLE)
      - IWD (BINARY_DOUBLE)
      - IWH (BINARY_DOUBLE)
      - LBA (BINARY_DOUBLE)
      - LBD (BINARY_DOUBLE)
      - LBH (BINARY_DOUBLE)
      - LEAGUE_ID (NUMBER)
      - MATCH_API_ID (NUMBER)
      - POSSESSION (CLOB)
      - PSA (BINARY_DOUBLE)
      - PSD (BINARY_DOUBLE)
      - PSH (BINARY_DOUBLE)
      - SEASON (CLOB)
      - SHOTOFF (CLOB)
      - SHOTON (CLOB)
      - SJA (BINARY_DOUBLE)
      - SJD (BINARY_DOUBLE)
      - SJH (BINARY_DOUBLE)
      - STAGE (NUMBER)
      - VCA (BINARY_DOUBLE)
      - VCD (BINARY_DOUBLE)
      - VCH (BINARY_DOUBLE)
      - WHA (BINARY_DOUBLE)
      - WHD (BINARY_DOUBLE)
      - WHH (BINARY_DOUBLE)
    joins:
      - target_table: League
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.LEAGUE ON EUROPEAN_FOOTBALL_2.MATCH.LEAGUE_ID = EUROPEAN_FOOTBALL_2.LEAGUE.ID"
        cardinality: many_to_one
      - target_table: Country
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.COUNTRY ON EUROPEAN_FOOTBALL_2.MATCH.COUNTRY_ID = EUROPEAN_FOOTBALL_2.COUNTRY.ID"
        cardinality: many_to_one
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.MATCH.HOME_TEAM_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_API_ID"
        cardinality: many_to_one
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_TEAM_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_1 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_2 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_3 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_4 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_5 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_6 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_7 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_8 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_9 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_10 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_11 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_1 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_2 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_3 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_4 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_5 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_6 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_7 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_8 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_9 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_10 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_11 = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
  - table_name: Player
    name: "European Football Player Profiles"
    type: Physical Table
    measures:
      - id: WEIGHT
        expr: "AVG(WEIGHT)"
        synonyms: [body weight, player weight, mass]
        desc: "The player's body weight, recorded as a numeric value."
      - id: HEIGHT
        expr: "AVG(HEIGHT)"
        synonyms: [player height, stature, body height]
        desc: "The player's standing height, recorded as a numeric value."
      - id: distinct_player_count
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [unique players, player count, number of players]
        desc: "Number of unique players, counted by the source API identifier."
      - id: player_record_count
        expr: "COUNT(ID)"
        synonyms: [record count, profile count, total player records]
        desc: "Number of player profile records in the table."
      - id: avg_height_cm
        expr: "AVG(HEIGHT)"
        synonyms: [mean height, average player height, avg height]
        desc: "Average standing height of players. Assumes HEIGHT is stored in centimetres."
      - id: min_height_cm
        expr: "MIN(HEIGHT)"
        synonyms: [shortest player, lowest height]
        desc: "Shortest recorded player height. Assumes HEIGHT is stored in centimetres."
      - id: max_height_cm
        expr: "MAX(HEIGHT)"
        synonyms: [tallest player, highest height]
        desc: "Tallest recorded player height. Assumes HEIGHT is stored in centimetres."
      - id: height_std_dev
        expr: "STDDEV(HEIGHT)"
        synonyms: [height variability, height spread]
        desc: "Standard deviation of player heights, indicating spread in squad sizes."
      - id: avg_weight_lbs
        expr: "AVG(WEIGHT)"
        synonyms: [mean weight, average player weight, avg weight]
        desc: "Average body weight of players. Assumes WEIGHT is stored in pounds."
      - id: min_weight_lbs
        expr: "MIN(WEIGHT)"
        synonyms: [lightest player, lowest weight]
        desc: "Lightest recorded player weight. Assumes WEIGHT is stored in pounds."
      - id: max_weight_lbs
        expr: "MAX(WEIGHT)"
        synonyms: [heaviest player, highest weight]
        desc: "Heaviest recorded player weight. Assumes WEIGHT is stored in pounds."
      - id: avg_bmi
        expr: "AVG(CAST((WEIGHT * 0.453592) AS REAL) / POWER(CAST(NULLIF(HEIGHT, 0) AS REAL) / 100, 2))"
        synonyms: [mean BMI, body mass index, average body mass index]
        desc: "Average body mass index, computed from weight in pounds and height in centimetres."
      - id: avg_player_age_years
        expr: "AVG(FLOOR(CAST(MONTHS_BETWEEN(CURRENT_TIMESTAMP, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12))"
        synonyms: [mean age, average age, squad average age]
        desc: "Average completed age in years of players as of the current date, derived from the BIRTHDAY text value formatted as YYYY-MM-DD."
    dimensions:
      - id: height_band
        type: derived
        logic: "CASE WHEN HEIGHT IS NULL THEN 'Unknown' WHEN HEIGHT < 170 THEN 'Under 170 cm' WHEN HEIGHT < 180 THEN '170-179 cm' WHEN HEIGHT < 190 THEN '180-189 cm' ELSE '190 cm and over' END"
        synonyms: [height group, height category, player height range]
        role: SliceKey
      - id: weight_band
        type: derived
        logic: "CASE WHEN WEIGHT IS NULL THEN 'Unknown' WHEN WEIGHT < 165 THEN 'Under 165 lbs' WHEN WEIGHT < 180 THEN '165-179 lbs' WHEN WEIGHT < 195 THEN '180-194 lbs' ELSE '195 lbs and over' END"
        synonyms: [weight group, weight category, player weight range]
        role: SliceKey
      - id: birth_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d'))"
        synonyms: [year of birth, birth yr, born year]
        role: Dimension
      - id: age_band
        type: derived
        logic: "CASE WHEN BIRTHDAY IS NULL THEN 'Unknown' WHEN FLOOR(CAST(MONTHS_BETWEEN(CURRENT_TIMESTAMP, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12) < 20 THEN 'Under 20' WHEN FLOOR(CAST(MONTHS_BETWEEN(CURRENT_TIMESTAMP, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12) < 25 THEN '20-24' WHEN FLOOR(CAST(MONTHS_BETWEEN(CURRENT_TIMESTAMP, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12) < 30 THEN '25-29' WHEN FLOOR(CAST(MONTHS_BETWEEN(CURRENT_TIMESTAMP, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12) < 35 THEN '30-34' ELSE '35 and over' END"
        synonyms: [age group, age category, player age range]
        role: SliceKey
      - id: measurement_completeness
        type: derived
        logic: "CASE WHEN NOT HEIGHT IS NULL AND NOT WEIGHT IS NULL THEN 'Complete' ELSE 'Incomplete' END"
        synonyms: [data completeness, physical data status, measurement status]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - BIRTHDAY (CLOB): The date of birth of the player, stored as text.
      - HEIGHT (NUMBER) [unit: cm]: The standing height of the player, typically recorded in centimeters.
      - ID (NUMBER): The unique system-generated identifier for each player record.
      - PLAYER_API_ID (NUMBER): The unique identifier assigned to the player within the internal API data source.
      - PLAYER_FIFA_API_ID (NUMBER): The unique identifier assigned to the player by the FIFA API data source.
      - PLAYER_NAME (CLOB): The full name of the player.
      - WEIGHT (NUMBER) [unit: kg]: The body weight of the player, typically recorded in kilograms.
    joins:
      - target_table: Player_Attributes
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER_ATTRIBUTES ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.PLAYER_ATTRIBUTES.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player_Attributes
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER_ATTRIBUTES ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_FIFA_API_ID = EUROPEAN_FOOTBALL_2.PLAYER_ATTRIBUTES.PLAYER_FIFA_API_ID"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_1"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_2"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_3"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_4"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_5"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_6"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_7"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_8"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_9"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_10"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_PLAYER_11"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_1"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_2"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_3"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_4"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_5"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_6"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_7"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_8"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_9"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_10"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_PLAYER_11"
        cardinality: many_to_one
  - table_name: Player_Attributes
    name: "Football Player Performance Attributes"
    type: Physical Table
    measures:
      - id: GK_REFLEXES
        expr: "AVG(GK_REFLEXES)"
        synonyms: [goalkeeper reaction score, keeper reflex rating, GK reflex skill]
        desc: "Numeric rating (typically 0-100) of a goalkeeper's ability to react quickly to close-range shots."
      - id: GK_POSITIONING
        expr: "AVG(GK_POSITIONING)"
        synonyms: [goalkeeper positioning score, keeper positioning rating, GK positioning skill]
        desc: "Numeric rating (typically 0-100) of how well a goalkeeper places themselves to narrow the shooting angle."
      - id: GK_KICKING
        expr: "AVG(GK_KICKING)"
        synonyms: [goalkeeper kicking score, keeper distribution rating, GK kick skill]
        desc: "Numeric rating (typically 0-100) of a goalkeeper's accuracy and power when distributing the ball by foot or kick."
      - id: GK_HANDLING
        expr: "AVG(GK_HANDLING)"
        synonyms: [goalkeeper catching score, keeper handling rating, GK ball-holding skill]
        desc: "Numeric rating (typically 0-100) of a goalkeeper's ability to catch and hold the ball securely."
      - id: GK_DIVING
        expr: "AVG(GK_DIVING)"
        synonyms: [goalkeeper diving score, keeper dive rating, GK diving skill]
        desc: "Numeric rating (typically 0-100) of a goalkeeper's ability to dive laterally to save shots."
      - id: SLIDING_TACKLE
        expr: "AVG(SLIDING_TACKLE)"
        synonyms: [slide tackle score, sliding challenge rating, tackling skill]
        desc: "Numeric rating (typically 0-100) of a player's effectiveness at winning the ball with a sliding challenge."
      - id: STANDING_TACKLE
        expr: "AVG(STANDING_TACKLE)"
        synonyms: [standing challenge score, tackling rating, defensive tackle skill]
        desc: "Numeric rating (typically 0-100) of a player's effectiveness at winning the ball without sliding."
      - id: MARKING
        expr: "AVG(MARKING)"
        synonyms: [man-marking score, defensive marking rating, opponent marking skill]
        desc: "Numeric rating (typically 0-100) of a player's ability to track and stay close to an opponent to prevent passes or shots."
      - id: PENALTIES
        expr: "AVG(PENALTIES)"
        synonyms: [penalty kick score, spot kick rating, penalty taking skill]
        desc: "Numeric rating (typically 0-100) of a player's skill in scoring penalty kicks."
      - id: VISION
        expr: "AVG(VISION)"
        synonyms: [field awareness score, playmaking vision rating, spatial awareness skill]
        desc: "Numeric rating (typically 0-100) of a player's awareness of teammates' positions and passing options."
      - id: POSITIONING
        expr: "AVG(POSITIONING)"
        synonyms: [field positioning score, tactical positioning rating, off-ball positioning skill]
        desc: "Numeric rating (typically 0-100) of an outfield player's ability to place themselves advantageously during attack or defense."
      - id: INTERCEPTIONS
        expr: "AVG(INTERCEPTIONS)"
        synonyms: [pass interception score, interception rating, defensive reading skill]
        desc: "Numeric rating (typically 0-100) of a player's ability to cut out passes meant for opponents."
      - id: AGGRESSION
        expr: "AVG(AGGRESSION)"
        synonyms: [competitiveness score, physical commitment rating, combative mentality]
        desc: "Numeric rating (typically 0-100) of a player's willingness to commit to challenges and compete physically for the ball."
      - id: LONG_SHOTS
        expr: "AVG(LONG_SHOTS)"
        synonyms: [long range shooting score, distance shooting rating, outside-the-box shot skill]
        desc: "Numeric rating (typically 0-100) of a player's ability to score or threaten from outside the penalty area."
      - id: STRENGTH
        expr: "AVG(STRENGTH)"
        synonyms: [physical power score, body strength rating, physicality skill]
        desc: "Numeric rating (typically 0-100) of a player's physical power for shielding the ball and winning physical duels."
      - id: STAMINA
        expr: "AVG(STAMINA)"
        synonyms: [endurance score, fitness rating, match endurance skill]
        desc: "Numeric rating (typically 0-100) of a player's ability to sustain effort and output throughout a match."
      - id: JUMPING
        expr: "AVG(JUMPING)"
        synonyms: [vertical leap score, aerial ability rating, jump height skill]
        desc: "Numeric rating (typically 0-100) of a player's vertical leap for aerial contests."
      - id: SHOT_POWER
        expr: "AVG(SHOT_POWER)"
        synonyms: [shooting power score, striking force rating, shot strength skill]
        desc: "Numeric rating (typically 0-100) of how hard a player can strike the ball when shooting."
      - id: BALANCE
        expr: "AVG(BALANCE)"
        synonyms: [stability score, body control rating, physical stability skill]
        desc: "Numeric rating (typically 0-100) of a player's ability to stay upright and controlled under physical pressure."
      - id: REACTIONS
        expr: "AVG(REACTIONS)"
        synonyms: [reaction speed score, response time rating, reflex skill]
        desc: "Numeric rating (typically 0-100) of how quickly a player responds to changes in play."
      - id: AGILITY
        expr: "AVG(AGILITY)"
        synonyms: [nimbleness score, quickness rating, change of direction skill]
        desc: "Numeric rating (typically 0-100) of a player's ability to change direction quickly and move nimbly."
      - id: SPRINT_SPEED
        expr: "AVG(SPRINT_SPEED)"
        synonyms: [running speed score, top speed rating, pace]
        desc: "Numeric rating (typically 0-100) of a player's top running speed over short distances."
      - id: ACCELERATION
        expr: "AVG(ACCELERATION)"
        synonyms: [burst speed score, explosiveness rating, initial pace skill]
        desc: "Numeric rating (typically 0-100) of how quickly a player reaches top speed from a standstill or slow pace."
      - id: BALL_CONTROL
        expr: "AVG(BALL_CONTROL)"
        synonyms: [first touch score, ball handling rating, technical control skill]
        desc: "Numeric rating (typically 0-100) of a player's first touch and ability to keep the ball close under pressure."
      - id: LONG_PASSING
        expr: "AVG(LONG_PASSING)"
        synonyms: [long ball score, distance passing rating, switch-of-play skill]
        desc: "Numeric rating (typically 0-100) of a player's accuracy when attempting passes over long distances."
      - id: FREE_KICK_ACCURACY
        expr: "AVG(FREE_KICK_ACCURACY)"
        synonyms: [set piece accuracy score, free kick rating, direct kick skill]
        desc: "Numeric rating (typically 0-100) of a player's precision when taking direct free kicks."
      - id: CURVE
        expr: "AVG(CURVE)"
        synonyms: [ball bending score, swerve rating, curling skill]
        desc: "Numeric rating (typically 0-100) of a player's ability to bend the ball around obstacles on shots and passes."
      - id: DRIBBLING
        expr: "AVG(DRIBBLING)"
        synonyms: [ball carrying score, take-on rating, dribble skill]
        desc: "Numeric rating (typically 0-100) of a player's ability to carry the ball past opponents."
      - id: VOLLEYS
        expr: "AVG(VOLLEYS)"
        synonyms: [volley score, mid-air striking rating, volleying skill]
        desc: "Numeric rating (typically 0-100) of a player's ability to strike the ball cleanly before it touches the ground."
      - id: SHORT_PASSING
        expr: "AVG(SHORT_PASSING)"
        synonyms: [short pass score, close passing rating, ground passing skill]
        desc: "Numeric rating (typically 0-100) of a player's accuracy on short-range passes."
      - id: HEADING_ACCURACY
        expr: "AVG(HEADING_ACCURACY)"
        synonyms: [header accuracy score, aerial accuracy rating, heading skill]
        desc: "Numeric rating (typically 0-100) of how accurately a player can direct headers on goal or to teammates."
      - id: FINISHING
        expr: "AVG(FINISHING)"
        synonyms: [goal scoring score, shooting accuracy rating, finishing skill]
        desc: "Numeric rating (typically 0-100) of a player's composure and accuracy when shooting at goal in close range."
      - id: CROSSING
        expr: "AVG(CROSSING)"
        synonyms: [cross delivery score, wing delivery rating, cross accuracy skill]
        desc: "Numeric rating (typically 0-100) of a player's accuracy when delivering crosses into the penalty area."
      - id: POTENTIAL
        expr: "AVG(POTENTIAL)"
        synonyms: [ceiling rating, peak ability score, growth potential]
        desc: "Numeric rating (typically 0-100) estimating the maximum overall rating a player may reach in their career."
      - id: OVERALL_RATING
        expr: "AVG(OVERALL_RATING)"
        synonyms: [overall score, composite rating, player quality rating]
        desc: "Numeric rating (typically 0-100) summarizing a player's overall ability across all attributes at a point in time."
      - id: attribute_record_count
        expr: "COUNT(ID)"
        synonyms: [record count, number of ratings, rating snapshots]
        desc: "Count of player attribute records (one per player per recorded or updated date)."
      - id: distinct_player_count
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [unique players, player count, number of players]
        desc: "Number of unique players with at least one attribute record."
      - id: avg_overall_rating
        expr: "AVG(OVERALL_RATING)"
        synonyms: [mean overall rating, avg overall, average player rating]
        desc: "Average overall rating across player attribute records."
      - id: max_overall_rating
        expr: "MAX(OVERALL_RATING)"
        synonyms: [peak overall rating, top overall rating]
        desc: "Highest overall rating recorded in the selected data."
      - id: avg_potential
        expr: "AVG(POTENTIAL)"
        synonyms: [mean potential, avg potential rating, career ceiling]
        desc: "Average estimated maximum career rating across player records."
      - id: avg_potential_gap
        expr: "AVG(POTENTIAL - OVERALL_RATING)"
        synonyms: [development headroom, growth gap, potential minus overall]
        desc: "Average difference between potential and current overall rating, indicating room for development."
      - id: high_potential_player_count
        expr: "COUNT(DISTINCT CASE WHEN POTENTIAL >= 80 THEN PLAYER_API_ID END)"
        synonyms: [elite prospects, high ceiling players, top potential count]
        desc: "Number of distinct players with potential of 80 or higher."
      - id: avg_finishing
        expr: "AVG(FINISHING)"
        synonyms: [mean finishing, shooting accuracy rating]
        desc: "Average finishing rating across records."
      - id: avg_short_passing
        expr: "AVG(SHORT_PASSING)"
        synonyms: [mean short passing, short pass rating]
        desc: "Average short passing accuracy rating across records."
      - id: avg_long_passing
        expr: "AVG(LONG_PASSING)"
        synonyms: [mean long passing, long pass rating]
        desc: "Average long passing accuracy rating across records."
      - id: avg_dribbling
        expr: "AVG(DRIBBLING)"
        synonyms: [mean dribbling, ball carrying rating]
        desc: "Average dribbling rating across records."
      - id: avg_ball_control
        expr: "AVG(BALL_CONTROL)"
        synonyms: [mean ball control, first touch rating]
        desc: "Average ball control rating across records."
      - id: avg_vision
        expr: "AVG(VISION)"
        synonyms: [mean vision, playmaking awareness]
        desc: "Average vision rating across records."
      - id: avg_pace_index
        expr: "AVG(CAST((SPRINT_SPEED + ACCELERATION) AS REAL) / 2)"
        synonyms: [speed index, pace score, average speed rating]
        desc: "Average of sprint speed and acceleration per record, a combined pace score."
      - id: avg_physical_index
        expr: "AVG(CAST((STRENGTH + STAMINA + JUMPING) AS REAL) / 3)"
        synonyms: [fitness index, physicality score, athleticism rating]
        desc: "Average of strength, stamina, and jumping per record, a combined physical score."
      - id: avg_defensive_index
        expr: "AVG(CAST((MARKING + INTERCEPTIONS + STANDING_TACKLE + SLIDING_TACKLE) AS REAL) / 4)"
        synonyms: [defending score, defensive rating, defensive composite]
        desc: "Average of marking, interceptions, standing tackle, and sliding tackle per record, a combined defensive score."
      - id: avg_standing_tackle
        expr: "AVG(STANDING_TACKLE)"
        synonyms: [mean standing tackle, tackling rating]
        desc: "Average standing tackle rating across records."
      - id: avg_gk_composite
        expr: "AVG(CAST((GK_DIVING + GK_HANDLING + GK_KICKING + GK_POSITIONING + GK_REFLEXES) AS REAL) / 5)"
        synonyms: [goalkeeper score, keeper rating, GK index]
        desc: "Average of the five goalkeeper attributes per record, computed only for records where all are present."
      - id: goalkeeper_record_share
        expr: "CAST(SUM(CASE WHEN NOT GK_DIVING IS NULL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(ID), 0)"
        synonyms: [goalkeeper percentage, keeper share, GK record ratio]
        desc: "Share of attribute records that contain goalkeeper-specific ratings."
    dimensions:
      - id: DEFENSIVE_WORK_RATE
        type: physical
        column: "DEFENSIVE_WORK_RATE"
        column_in_sql: "DEFENSIVE_WORK_RATE"
        synonyms: [defensive effort level, defensive intensity, defensive workload tier]
        role: Dimension
      - id: ATTACKING_WORK_RATE
        type: physical
        column: "ATTACKING_WORK_RATE"
        column_in_sql: "ATTACKING_WORK_RATE"
        synonyms: [attacking effort level, offensive intensity, attacking workload tier]
        role: Dimension
      - id: PREFERRED_FOOT
        type: physical
        column: "PREFERRED_FOOT"
        column_in_sql: "PREFERRED_FOOT"
        synonyms: [dominant foot, strong foot, kicking foot]
        role: Dimension
      - id: work_rate_profile
        type: derived
        logic: "ATTACKING_WORK_RATE || ' / ' || DEFENSIVE_WORK_RATE"
        synonyms: [work rate combination, effort profile, role work rate]
        role: SliceKey
      - id: player_position_type
        type: derived
        logic: "CASE WHEN NOT GK_DIVING IS NULL THEN 'Goalkeeper' ELSE 'Outfield' END"
        synonyms: [position group, goalkeeper vs outfield, player role type]
        role: SliceKey
      - id: overall_rating_band
        type: derived
        logic: "CASE WHEN OVERALL_RATING >= 85 THEN '85+' WHEN OVERALL_RATING >= 75 THEN '75-84' WHEN OVERALL_RATING >= 65 THEN '65-74' WHEN OVERALL_RATING >= 55 THEN '55-64' WHEN NOT OVERALL_RATING IS NULL THEN 'Below 55' ELSE 'Unknown' END"
        synonyms: [rating tier, ability band, overall tier]
        role: SliceKey
      - id: potential_tier
        type: derived
        logic: "CASE WHEN POTENTIAL >= 85 THEN 'Elite' WHEN POTENTIAL >= 75 THEN 'High' WHEN POTENTIAL >= 65 THEN 'Developing' WHEN NOT POTENTIAL IS NULL THEN 'Limited' ELSE 'Unknown' END"
        synonyms: [potential band, ceiling tier, prospect level]
        role: SliceKey
      - id: development_status
        type: derived
        logic: "CASE WHEN POTENTIAL - OVERALL_RATING < 3 THEN 'Peaked' WHEN POTENTIAL - OVERALL_RATING < 10 THEN 'Near Potential' WHEN NOT POTENTIAL IS NULL THEN 'Significant Upside' ELSE 'Unknown' END"
        synonyms: [growth stage, upside category, career stage]
        role: SliceKey
      - id: rating_year
        type: derived
        logic: "SUBSTRING(\"date\", 1, 4)"
        synonyms: [year, rating season year, update year]
        role: SliceKey
      - id: rating_date
        type: derived
        logic: "STR_TO_DATE(SUBSTRING(\"date\", 1, 10), '%Y-%m-%d')"
        synonyms: [recorded date, snapshot date, update date]
        role: TimeIndex
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - ACCELERATION (NUMBER): Numeric rating of how quickly a player reaches top speed from a standing or slow start.
      - AGGRESSION (NUMBER): Numeric rating of a player's willingness to commit to challenges and compete physically for the ball.
      - AGILITY (NUMBER): Numeric rating of a player's ability to change direction quickly and move nimbly.
      - ATTACKING_WORK_RATE (CLOB): Categorical level describing how much effort a player is expected to put into attacking actions.
      - BALANCE (NUMBER): Numeric rating of a player's ability to remain stable while under physical pressure or changing direction.
      - BALL_CONTROL (NUMBER): Numeric rating of a player's ability to receive, trap, and keep possession of the ball under pressure.
      - CROSSING (NUMBER): Numeric rating of a player's accuracy when delivering the ball from wide areas into the penalty box.
      - CURVE (NUMBER): Numeric rating of a player's ability to bend the ball on shots and passes.
      - date (CLOB): The date on which the player's attribute ratings were recorded or last updated.
      - DEFENSIVE_WORK_RATE (CLOB): Categorical level describing how much effort a player is expected to put into defensive actions.
      - DRIBBLING (NUMBER): Numeric rating of a player's ability to carry the ball past opponents while maintaining control.
      - FINISHING (NUMBER): Numeric rating of a player's composure and accuracy when shooting at goal in scoring positions.
      - FREE_KICK_ACCURACY (NUMBER): Numeric rating of a player's precision when taking free kicks.
      - GK_DIVING (NUMBER): Numeric rating of a goalkeeper's ability to dive to save shots aimed at the goal corners.
      - GK_HANDLING (NUMBER): Numeric rating of a goalkeeper's ability to catch and hold the ball securely.
      - GK_KICKING (NUMBER): Numeric rating of a goalkeeper's kicking power and accuracy for distributing the ball.
      - GK_POSITIONING (NUMBER): Numeric rating of how well a goalkeeper positions themselves to block shots.
      - GK_REFLEXES (NUMBER): Numeric rating of a goalkeeper's ability to react quickly to close-range shots.
      - HEADING_ACCURACY (NUMBER): Numeric rating of a player's precision when directing the ball with their head.
      - ID (NUMBER): The unique surrogate identifier for each player attribute record.
      - INTERCEPTIONS (NUMBER): Numeric rating of a player's ability to anticipate and cut out opponents' passes.
      - JUMPING (NUMBER): Numeric rating of a player's vertical leap ability for aerial contests.
      - LONG_PASSING (NUMBER): Numeric rating of a player's accuracy when passing the ball over long distances.
      - LONG_SHOTS (NUMBER): Numeric rating of a player's ability to score or shoot accurately from outside the penalty area.
      - MARKING (NUMBER): Numeric rating of a player's ability to track and stay close to an opponent to deny them possession or space.
      - OVERALL_RATING (NUMBER): Composite numeric score summarizing a player's current overall skill level across all attributes.
      - PENALTIES (NUMBER): Numeric rating of a player's accuracy and composure when taking penalty kicks.
      - PLAYER_API_ID (NUMBER): The unique identifier assigned to a player within the source database's API.
      - PLAYER_FIFA_API_ID (NUMBER): The unique identifier assigned to a player within the FIFA video game API dataset.
      - POSITIONING (NUMBER): Numeric rating of an outfield player's ability to place themselves advantageously during play.
      - POTENTIAL (NUMBER): Numeric rating estimating the maximum overall skill level a player may reach in their career.
      - PREFERRED_FOOT (CLOB): Categorical indicator of the foot (left or right) a player favors when kicking the ball.
      - REACTIONS (NUMBER): Numeric rating of how quickly a player responds to changes in play and the ball's movement.
      - SHORT_PASSING (NUMBER): Numeric rating of a player's accuracy when passing the ball over short distances.
      - SHOT_POWER (NUMBER): Numeric rating of the force a player can generate when striking the ball toward goal.
      - SLIDING_TACKLE (NUMBER): Numeric rating of a player's effectiveness at winning the ball with a sliding tackle.
      - SPRINT_SPEED (NUMBER): Numeric rating of a player's maximum running speed over short distances.
      - STAMINA (NUMBER): Numeric rating of a player's ability to sustain high physical output throughout a match.
      - STANDING_TACKLE (NUMBER): Numeric rating of a player's effectiveness at winning the ball with a non-sliding tackle.
      - STRENGTH (NUMBER): Numeric rating of a player's physical power for shielding the ball and winning physical duels.
      - VISION (NUMBER): Numeric rating of a player's awareness of teammates' positions and passing opportunities.
      - VOLLEYS (NUMBER): Numeric rating of a player's ability to strike the ball cleanly in the air before it touches the ground.
    joins:
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.PLAYER_ATTRIBUTES.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.PLAYER_ATTRIBUTES.PLAYER_FIFA_API_ID = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_FIFA_API_ID"
        cardinality: many_to_one
  - table_name: Team
    name: "European Football Team Directory"
    type: Physical Table
    measures:
      - id: team_count
        expr: "COUNT(*)"
        synonyms: [number of teams, total teams, team records]
        desc: "Total number of team records in the directory."
      - id: distinct_team_id_count
        expr: "COUNT(DISTINCT ID)"
        synonyms: [unique team ids, distinct internal ids]
        desc: "Number of unique internal team record identifiers."
      - id: distinct_team_api_id_count
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [unique API team ids, distinct source API ids]
        desc: "Number of unique source API team identifiers."
      - id: distinct_team_fifa_api_id_count
        expr: "COUNT(DISTINCT TEAM_FIFA_API_ID)"
        synonyms: [unique FIFA ids, distinct FIFA team ids]
        desc: "Number of unique FIFA API team identifiers."
      - id: teams_with_fifa_api_id
        expr: "COUNT(TEAM_FIFA_API_ID)"
        synonyms: [FIFA-mapped teams, teams with FIFA id]
        desc: "Count of teams that have a non-null FIFA API identifier."
      - id: teams_with_api_id
        expr: "COUNT(TEAM_API_ID)"
        synonyms: [API-mapped teams, teams with source id]
        desc: "Count of teams that have a non-null source API identifier."
      - id: teams_missing_long_name
        expr: "SUM(CASE WHEN TEAM_LONG_NAME IS NULL THEN 1 ELSE 0 END)"
        synonyms: [unnamed teams, null long name count]
        desc: "Count of team records with no full official name."
      - id: teams_missing_short_name
        expr: "SUM(CASE WHEN TEAM_SHORT_NAME IS NULL THEN 1 ELSE 0 END)"
        synonyms: [missing abbreviations, null short name count]
        desc: "Count of team records with no short-form name."
      - id: avg_team_long_name_length
        expr: "AVG(LENGTH(TEAM_LONG_NAME))"
        synonyms: [average name length, mean team name length]
        desc: "Average number of characters in the full official team name."
    dimensions:
      - id: team_short_name
        type: physical
        column: "team_short_name"
        column_in_sql: "TEAM_SHORT_NAME"
        synonyms: [team abbreviation, short team name, club short name]
        role: SliceKey
      - id: team_long_name
        type: physical
        column: "team_long_name"
        column_in_sql: "TEAM_LONG_NAME"
        synonyms: [team full name, official club name, club name]
        role: SliceKey
      - id: team_id
        type: derived
        logic: "ID"
        synonyms: [internal team id, team record id]
        role: Dimension
      - id: team_api_id
        type: physical
        column: "team_api_id"
        column_in_sql: "TEAM_API_ID"
        synonyms: [source team id, API team key]
        role: Dimension
      - id: team_fifa_api_id
        type: physical
        column: "team_fifa_api_id"
        column_in_sql: "TEAM_FIFA_API_ID"
        synonyms: [FIFA team id, FIFA club id]
        role: Dimension
      - id: has_fifa_api_id
        type: derived
        logic: "CASE WHEN NOT TEAM_FIFA_API_ID IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [FIFA mapped flag, has FIFA id]
        role: SliceKey
      - id: name_completeness_status
        type: derived
        logic: "CASE WHEN TEAM_SHORT_NAME IS NULL OR TEAM_LONG_NAME IS NULL THEN 'Incomplete' ELSE 'Complete' END"
        synonyms: [name quality status, data completeness]
        role: SliceKey
      - id: team_name_initial
        type: derived
        logic: "UPPER(SUBSTRING(TEAM_LONG_NAME, 1, 1))"
        synonyms: [alphabetical group, name first letter]
        role: SliceKey
      - id: team_name_length_group
        type: derived
        logic: "CASE WHEN LENGTH(TEAM_LONG_NAME) IS NULL THEN 'Unknown' WHEN LENGTH(TEAM_LONG_NAME) <= 10 THEN 'Short (1-10)' WHEN LENGTH(TEAM_LONG_NAME) <= 20 THEN 'Medium (11-20)' ELSE 'Long (21+)' END"
        synonyms: [name length band, team name size]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - ID (NUMBER): The unique system-generated identifier for a team record.
      - TEAM_API_ID (NUMBER): The identifier assigned to a team in the source API system.
      - TEAM_FIFA_API_ID (NUMBER): The identifier assigned to a team in the FIFA API data source.
      - TEAM_LONG_NAME (CLOB): The full official name of a football team.
      - TEAM_SHORT_NAME (CLOB): The abbreviated or short-form name of a football team.
    joins:
      - target_table: Team_Attributes
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES ON EUROPEAN_FOOTBALL_2.TEAM.TEAM_API_ID = EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_API_ID"
        cardinality: many_to_one
      - target_table: Team_Attributes
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES ON EUROPEAN_FOOTBALL_2.TEAM.TEAM_FIFA_API_ID = EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_FIFA_API_ID"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.TEAM.TEAM_API_ID = EUROPEAN_FOOTBALL_2.MATCH.HOME_TEAM_API_ID"
        cardinality: many_to_one
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.TEAM.TEAM_API_ID = EUROPEAN_FOOTBALL_2.MATCH.AWAY_TEAM_API_ID"
        cardinality: many_to_one
  - table_name: Team_Attributes
    name: "Football Team Attribute Ratings"
    type: Physical Table
    measures:
      - id: DEFENCETEAMWIDTH
        expr: "AVG(DEFENCETEAMWIDTH)"
        synonyms: [defensive width score, defensive width rating, defensive spread]
        desc: "Numeric rating of how much horizontal space a team occupies when defending."
      - id: DEFENCEAGGRESSION
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [defensive aggression score, pressing aggression, tackling aggression rating]
        desc: "Numeric rating of how aggressively a team contests possession when defending."
      - id: DEFENCEPRESSURE
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [defensive pressure score, pressing rating, press intensity]
        desc: "Numeric rating of the pressure a team exerts on opponents when defending."
      - id: CHANCECREATIONSHOOTING
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [shooting score, shooting rating, attacking shot tendency]
        desc: "Numeric rating of a team's propensity and quality in shooting to create scoring chances."
      - id: CHANCECREATIONCROSSING
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [crossing score, crossing rating, wing play score]
        desc: "Numeric rating of a team's use of and effectiveness in crossing to create scoring chances."
      - id: CHANCECREATIONPASSING
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [passing score, passing rating, chance creation pass quality]
        desc: "Numeric rating of a team's passing quality and tendency when creating scoring chances."
      - id: BUILDUPPLAYPASSING
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [build-up passing score, possession passing rating, buildup pass quality]
        desc: "Numeric rating of a team's passing quality and tempo during build-up play."
      - id: BUILDUPPLAYDRIBBLING
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [dribbling score, dribbling rating, ball carrying score]
        desc: "Numeric rating of a team's dribbling tendency and effectiveness during build-up play."
      - id: BUILDUPPLAYSPEED
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [build-up tempo score, possession speed rating, buildup pace]
        desc: "Numeric rating of the tempo at which a team advances the ball during build-up play."
      - id: record_count
        expr: "COUNT(*)"
        synonyms: [number of records, row count, profile count]
        desc: "Number of team tactical attribute records."
      - id: distinct_team_count
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [team count, unique teams, number of teams profiled]
        desc: "Number of distinct teams with at least one tactical attribute record."
      - id: avg_defence_team_width
        expr: "AVG(DEFENCETEAMWIDTH)"
        synonyms: [avg defensive width, mean defence width rating]
        desc: "Average numeric rating of horizontal space occupied when defending."
      - id: avg_defence_aggression
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [avg aggression, mean defensive aggression, average pressing aggression]
        desc: "Average numeric rating of how aggressively teams contest possession when defending."
      - id: avg_defence_pressure
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [avg pressure rating, mean defensive pressure]
        desc: "Average numeric rating of the pressure teams exert on opponents when defending."
      - id: avg_defensive_index
        expr: "AVG(CAST((DEFENCETEAMWIDTH + DEFENCEAGGRESSION + DEFENCEPRESSURE) AS REAL) / 3)"
        synonyms: [defensive composite score, average defensive rating]
        desc: "Average of the composite defensive score formed by width, aggression and pressure ratings."
      - id: avg_chance_creation_shooting
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [avg shooting rating, mean shooting score]
        desc: "Average numeric rating of shooting propensity and quality when creating scoring chances."
      - id: avg_chance_creation_crossing
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [avg crossing rating, mean crossing score]
        desc: "Average numeric rating of crossing usage and effectiveness when creating scoring chances."
      - id: avg_chance_creation_passing
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [avg chance passing rating, mean chance creation passing score]
        desc: "Average numeric rating of passing quality and tendency when creating scoring chances."
      - id: avg_attacking_index
        expr: "AVG(CAST((CHANCECREATIONSHOOTING + CHANCECREATIONCROSSING + CHANCECREATIONPASSING) AS REAL) / 3)"
        synonyms: [attacking composite score, average chance creation index]
        desc: "Average of the composite chance creation score formed by shooting, crossing and passing ratings."
      - id: avg_buildup_passing
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [avg build-up passing rating, mean buildup passing score]
        desc: "Average numeric rating of passing quality and tempo during build-up play."
      - id: avg_buildup_dribbling
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [avg dribbling rating, mean buildup dribbling score]
        desc: "Average numeric rating of dribbling tendency and effectiveness during build-up play."
      - id: avg_buildup_speed
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [avg tempo rating, mean build-up speed score, average progression speed]
        desc: "Average numeric rating of the tempo at which teams advance the ball during build-up play."
      - id: stddev_defence_pressure
        expr: "STDDEV(DEFENCEPRESSURE)"
        synonyms: [pressure variability, defence pressure volatility]
        desc: "Standard deviation of defensive pressure ratings, indicating variability in pressing intensity."
      - id: max_defence_aggression
        expr: "MAX(DEFENCEAGGRESSION)"
        synonyms: [peak aggression, highest aggression rating]
        desc: "Highest defensive aggression rating recorded."
    dimensions:
      - id: defence_defender_line_class
        type: derived
        logic: "DEFENCEDEFENDERLINECLASS"
        synonyms: [defensive line height, defensive line class, line position]
        role: SliceKey
      - id: defence_team_width_class
        type: derived
        logic: "DEFENCETEAMWIDTHCLASS"
        synonyms: [defensive width class, defensive shape width]
        role: SliceKey
      - id: defence_aggression_class
        type: derived
        logic: "DEFENCEAGGRESSIONCLASS"
        synonyms: [pressing aggression class, defensive aggression category]
        role: SliceKey
      - id: defence_pressure_class
        type: derived
        logic: "DEFENCEPRESSURECLASS"
        synonyms: [pressing class, defensive pressure category]
        role: SliceKey
      - id: chance_creation_positioning_class
        type: derived
        logic: "CHANCECREATIONPOSITIONINGCLASS"
        synonyms: [attacking positioning class, chance positioning]
        role: SliceKey
      - id: chance_creation_shooting_class
        type: derived
        logic: "CHANCECREATIONSHOOTINGCLASS"
        synonyms: [shooting tendency, shot frequency class]
        role: SliceKey
      - id: chance_creation_crossing_class
        type: derived
        logic: "CHANCECREATIONCROSSINGCLASS"
        synonyms: [crossing frequency, crossing class]
        role: SliceKey
      - id: chance_creation_passing_class
        type: derived
        logic: "CHANCECREATIONPASSINGCLASS"
        synonyms: [chance passing style, attacking passing class]
        role: SliceKey
      - id: buildup_positioning_class
        type: derived
        logic: "BUILDUPPLAYPOSITIONINGCLASS"
        synonyms: [build-up positioning, buildup shape class]
        role: SliceKey
      - id: buildup_passing_class
        type: derived
        logic: "BUILDUPPLAYPASSINGCLASS"
        synonyms: [build-up passing style, buildup passing category]
        role: SliceKey
      - id: buildup_dribbling_class
        type: derived
        logic: "BUILDUPPLAYDRIBBLINGCLASS"
        synonyms: [dribbling reliance, build-up dribbling category]
        role: SliceKey
      - id: buildup_speed_class
        type: derived
        logic: "BUILDUPPLAYSPEEDCLASS"
        synonyms: [build-up tempo class, progression speed class]
        role: SliceKey
      - id: defence_pressure_band
        type: derived
        logic: "CASE WHEN DEFENCEPRESSURE >= 70 THEN 'High' WHEN DEFENCEPRESSURE >= 40 THEN 'Medium' WHEN NOT DEFENCEPRESSURE IS NULL THEN 'Low' ELSE 'Unknown' END"
        synonyms: [pressure tier, pressure level group]
        role: SliceKey
      - id: defensive_style_group
        type: derived
        logic: "CASE WHEN DEFENCEDEFENDERLINECLASS = 'Offside Trap' THEN 'High Line' WHEN DEFENCEDEFENDERLINECLASS = 'Cover' THEN 'Deep Line' WHEN NOT DEFENCEDEFENDERLINECLASS IS NULL THEN 'Medium Line' ELSE 'Unknown' END"
        synonyms: [defensive approach group, line style category]
        role: SliceKey
      - id: record_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(SUBSTRING(\"date\", 1, 10), '%Y-%m-%d'))"
        synonyms: [year, rating year, profile year]
        role: MeasureCandidate
      - id: record_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(SUBSTRING(\"date\", 1, 10), '%Y-%m-%d'))"
        synonyms: [year month, monthly period, rating month]
        role: SliceKey
      - id: team_api_id
        type: physical
        column: "team_api_id"
        column_in_sql: "TEAM_API_ID"
        synonyms: [team id, team key]
        role: MeasureCandidate
      - id: team_fifa_api_id
        type: physical
        column: "team_fifa_api_id"
        column_in_sql: "TEAM_FIFA_API_ID"
        synonyms: [FIFA team id, FIFA team key]
        role: MeasureCandidate
      - id: attribute_record_id
        type: derived
        logic: "ID"
        synonyms: [record id, profile id]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - BUILDUPPLAYDRIBBLING (NUMBER): Numeric rating (typically 1 to 100) of the team's tendency to dribble when building up play.
      - BUILDUPPLAYDRIBBLINGCLASS (CLOB): Categorical label classifying how much the team relies on dribbling during build-up play, such as Little or Lots.
      - BUILDUPPLAYPASSING (NUMBER): Numeric rating (typically 1 to 100) of the team's passing emphasis and effectiveness during build-up play.
      - BUILDUPPLAYPASSINGCLASS (CLOB): Categorical label classifying the team's passing style during build-up play, such as Short, Mixed, or Long.
      - BUILDUPPLAYPOSITIONINGCLASS (CLOB): Categorical label describing the team's positioning approach during build-up play, such as Organised or Free Form.
      - BUILDUPPLAYSPEED (NUMBER): Numeric rating (typically 1 to 100) of the tempo at which the team progresses the ball during build-up.
      - BUILDUPPLAYSPEEDCLASS (CLOB): Categorical label describing the tempo of the team's build-up play, such as Slow, Balanced, or Fast.
      - CHANCECREATIONCROSSING (NUMBER): Numeric rating (typically 1 to 100) of how frequently the team uses crosses to create scoring opportunities.
      - CHANCECREATIONCROSSINGCLASS (CLOB): Categorical label classifying the team's crossing tendency when creating chances, such as Normal or Lots.
      - CHANCECREATIONPASSING (NUMBER): Numeric rating (typically 1 to 100) of the team's passing quality and tendency to create chances through passes.
      - CHANCECREATIONPASSINGCLASS (CLOB): Categorical label describing the team's passing style when creating chances, such as Safe, Normal, or Risky.
      - CHANCECREATIONPOSITIONINGCLASS (CLOB): Categorical label describing the team's attacking positioning approach when creating scoring chances, such as Organised or Free Form.
      - CHANCECREATIONSHOOTING (NUMBER): Numeric rating (typically 1 to 100) of the team's propensity to create and take shots on goal.
      - CHANCECREATIONSHOOTINGCLASS (CLOB): Categorical label classifying the team's tendency to take shots when creating chances, such as Little or Lots.
      - date (CLOB): The date on which the team's tactical attribute ratings were recorded or last updated.
      - DEFENCEAGGRESSION (NUMBER): Numeric rating (typically 1 to 100) of the team's defensive aggression and willingness to press or tackle.
      - DEFENCEAGGRESSIONCLASS (CLOB): Categorical label describing how aggressively the team pressures or challenges opponents defensively, such as Double Team or Contain.
      - DEFENCEDEFENDERLINECLASS (CLOB): Categorical label describing the team's defensive line height or positioning strategy, such as Cover or Offside Trap.
      - DEFENCEPRESSURE (NUMBER): Numeric rating (typically 1 to 100) of the intensity of pressure the team applies to opponents in possession.
      - DEFENCEPRESSURECLASS (CLOB): Categorical label indicating the level of pressure the team applies in its defensive phase, such as Medium or High.
      - DEFENCETEAMWIDTH (NUMBER): Numeric rating (typically 1 to 100) of how wide the team spreads out when defending.
      - DEFENCETEAMWIDTHCLASS (CLOB): Categorical label classifying how wide the team defends on the pitch, such as Narrow, Normal, or Wide.
      - ID (NUMBER): The unique primary key identifying each team attribute record in the table.
      - TEAM_API_ID (NUMBER): The unique identifier for a team in the source football data API, used to link attribute records to team entities.
      - TEAM_FIFA_API_ID (NUMBER): The unique identifier for a team in the FIFA video game database, used to cross-reference team records with FIFA data.
    joins:
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_API_ID"
        cardinality: many_to_one
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_FIFA_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_FIFA_API_ID"
        cardinality: many_to_one
