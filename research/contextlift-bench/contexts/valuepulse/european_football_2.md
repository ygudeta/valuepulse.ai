semantic_models:
  - table_name: Country
    name: "European Football Country Reference"
    type: Physical Table
    measures:
      - id: country_count
        expr: "COUNT(ID)"
        synonyms: [number of countries, total countries, country total]
        desc: "Counts the number of country records in the table."
      - id: distinct_country_name_count
        expr: "COUNT(DISTINCT NAME)"
        synonyms: [unique countries, distinct countries, unique country names]
        desc: "Counts the number of unique country names."
      - id: min_country_id
        expr: "MIN(ID)"
        synonyms: [lowest country key, first country id]
        desc: "Returns the lowest country identifier in the table."
      - id: max_country_id
        expr: "MAX(ID)"
        synonyms: [highest country key, last country id]
        desc: "Returns the highest country identifier in the table."
      - id: avg_country_name_length
        expr: "AVG(LENGTH(NAME))"
        synonyms: [average name length, mean country name length]
        desc: "Average number of characters in country names."
    dimensions:
      - id: country_id
        type: derived
        logic: "ID"
        synonyms: [country key, country code, country surrogate key]
        role: MeasureCandidate
      - id: country_name
        type: derived
        logic: "NAME"
        synonyms: [country, nation, nation name, market]
        role: SliceKey
      - id: country_name_initial
        type: derived
        logic: "UPPER(SUBSTRING(NAME, 1, 1))"
        synonyms: [alphabetical group, name letter, starting letter]
        role: SliceKey
      - id: country_name_length_band
        type: derived
        logic: "CASE WHEN LENGTH(NAME) <= 6 THEN 'Short' WHEN LENGTH(NAME) <= 12 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length category, name size group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - ID (NUMBER)
      - NAME (CLOB)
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
        desc: "Total number of league records in the directory."
      - id: distinct_league_count
        expr: "COUNT(DISTINCT ID)"
        synonyms: [unique leagues, distinct leagues]
        desc: "Number of unique leagues identified by system ID."
      - id: distinct_country_count
        expr: "COUNT(DISTINCT COUNTRY_ID)"
        synonyms: [countries covered, unique countries, country coverage]
        desc: "Number of unique countries that have at least one associated..."
      - id: leagues_per_country
        expr: "CAST(COUNT(ID) AS REAL) / NULLIF(COUNT(DISTINCT COUNTRY_ID), 0)"
        synonyms: [average leagues per country, league density, leagues per nation]
        desc: "Average number of leagues per country, calculated as total l..."
      - id: unassigned_league_count
        expr: "SUM(CASE WHEN COUNTRY_ID IS NULL THEN 1 ELSE 0 END)"
        synonyms: [leagues missing country, orphan leagues, no-country leagues]
        desc: "Number of leagues with no country assigned (COUNTRY_ID is nu..."
      - id: avg_league_name_length
        expr: "AVG(LENGTH(NAME))"
        synonyms: [average name length, mean league name length]
        desc: "Average number of characters in league names, useful for dat..."
    dimensions:
      - id: league_id
        type: derived
        logic: "ID"
        synonyms: [league key, league identifier]
        role: MeasureCandidate
      - id: league_name
        type: derived
        logic: "NAME"
        synonyms: [competition name, league label, league title]
        role: SliceKey
      - id: country_id
        type: physical
        column: "country_id"
        column_in_sql: "COUNTRY_ID"
        synonyms: [nation ID, country key]
        role: MeasureCandidate
      - id: league_name_initial
        type: derived
        logic: "UPPER(SUBSTRING(NAME, 1, 1))"
        synonyms: [name first letter, alphabetical group]
        role: SliceKey
      - id: league_name_length_band
        type: derived
        logic: "CASE WHEN LENGTH(NAME) <= 10 THEN 'Short' WHEN LENGTH(NAME) <= 20 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length group, name size category]
        role: SliceKey
      - id: country_assignment_status
        type: derived
        logic: "CASE WHEN COUNTRY_ID IS NULL THEN 'Unassigned' ELSE 'Assigned' END"
        synonyms: [country mapping status, country link status]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - COUNTRY_ID (NUMBER)
      - ID (NUMBER)
      - NAME (CLOB)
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
      - id: total_matches
        expr: "COUNT(MATCH_API_ID)"
        synonyms: [match count, games played, number of fixtures]
        desc: "Count of matches played, based on the unique match identifie..."
      - id: total_goals
        expr: "SUM(COALESCE(HOME_TEAM_GOAL, 0) + COALESCE(AWAY_TEAM_GOAL, 0))"
        synonyms: [goals scored, combined goals, total goals in matches]
        desc: "Sum of all goals scored by both teams across matches."
      - id: total_home_goals
        expr: "SUM(HOME_TEAM_GOAL)"
        synonyms: [home goals, goals scored at home]
        desc: "Sum of goals scored by home teams."
      - id: total_away_goals
        expr: "SUM(AWAY_TEAM_GOAL)"
        synonyms: [away goals, goals scored away]
        desc: "Sum of goals scored by away teams."
      - id: avg_goals_per_match
        expr: "AVG(HOME_TEAM_GOAL + AWAY_TEAM_GOAL)"
        synonyms: [goals per game, average match goals, scoring rate]
        desc: "Average combined goals (home plus away) per match."
      - id: avg_home_goals
        expr: "AVG(HOME_TEAM_GOAL)"
        synonyms: [home goals per match, home scoring average]
        desc: "Average goals scored by the home team per match."
      - id: avg_away_goals
        expr: "AVG(AWAY_TEAM_GOAL)"
        synonyms: [away goals per match, away scoring average]
        desc: "Average goals scored by the away team per match."
      - id: home_wins
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [home victories, home team wins]
        desc: "Number of matches where the home team scored more goals than..."
      - id: away_wins
        expr: "SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [away victories, away team wins, road wins]
        desc: "Number of matches where the away team scored more goals than..."
      - id: draws
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [tied matches, drawn games, ties]
        desc: "Number of matches that ended with equal goals for both teams..."
      - id: home_win_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1.0 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [home win percentage, home victory rate]
        desc: "Share of matches won by the home team."
      - id: away_win_rate
        expr: "CAST(SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1.0 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [away win percentage, away victory rate, road win rate]
        desc: "Share of matches won by the away team."
      - id: draw_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1.0 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [draw percentage, tie rate]
        desc: "Share of matches that ended in a draw."
      - id: home_goal_difference
        expr: "SUM(HOME_TEAM_GOAL - AWAY_TEAM_GOAL)"
        synonyms: [home net goals, home goal margin total]
        desc: "Net goals for the home team (home goals minus away goals) su..."
      - id: avg_goal_margin
        expr: "AVG(ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL))"
        synonyms: [average winning margin, avg score difference]
        desc: "Average absolute difference in goals between the two teams p..."
      - id: home_clean_sheet_rate
        expr: "CAST(SUM(CASE WHEN AWAY_TEAM_GOAL = 0 THEN 1.0 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [home shutout rate, home zero-concession rate]
        desc: "Share of matches in which the home team conceded no goals."
      - id: away_clean_sheet_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL = 0 THEN 1.0 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [away shutout rate, away zero-concession rate]
        desc: "Share of matches in which the away team conceded no goals."
      - id: both_teams_scored_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL > 0 AND AWAY_TEAM_GOAL > 0 THEN 1.0 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [BTTS rate, goal both ways rate]
        desc: "Share of matches in which both teams scored at least one goa..."
      - id: over_2_5_goals_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL > 2 THEN 1.0 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [over 2.5 hit rate, high scoring match rate]
        desc: "Share of matches with more than 2.5 total goals (3 or more)."
      - id: avg_home_win_odds_bet365
        expr: "AVG(B365H)"
        synonyms: [average home odds, Bet365 home price]
        desc: "Average Bet365 decimal odds for a home win (B365H)."
      - id: avg_draw_odds_bet365
        expr: "AVG(B365D)"
        synonyms: [average draw odds, Bet365 draw price]
        desc: "Average Bet365 decimal odds for a draw (B365D)."
      - id: avg_away_win_odds_bet365
        expr: "AVG(B365A)"
        synonyms: [average away odds, Bet365 away price]
        desc: "Average Bet365 decimal odds for an away win (B365A)."
      - id: avg_implied_home_probability
        expr: "AVG(CAST(1 AS REAL) / NULLIF(B365H, 0))"
        synonyms: [implied home probability, market home win chance]
        desc: "Average market-implied probability of a home win, calculated..."
      - id: distinct_home_teams
        expr: "COUNT(DISTINCT HOME_TEAM_API_ID)"
        synonyms: [home team count, unique home clubs]
        desc: "Count of unique teams that played as the home side."
      - id: distinct_away_teams
        expr: "COUNT(DISTINCT AWAY_TEAM_API_ID)"
        synonyms: [away team count, unique away clubs]
        desc: "Count of unique teams that played as the away side."
      - id: distinct_leagues
        expr: "COUNT(DISTINCT LEAGUE_ID)"
        synonyms: [league count, number of competitions]
        desc: "Count of unique leagues represented in the matches."
      - id: distinct_seasons
        expr: "COUNT(DISTINCT SEASON)"
        synonyms: [season count, number of seasons]
        desc: "Count of unique seasons represented in the matches."
    dimensions:
      - id: season
        type: physical
        column: "season"
        column_in_sql: "SEASON"
        synonyms: [campaign, season label, year]
        role: SliceKey
      - id: season_start_year
        type: derived
        logic: "CAST(SUBSTRING(SEASON, 1, 4) AS REAL(4))"
        synonyms: [season year, start year]
        role: MeasureCandidate
      - id: league_id
        type: physical
        column: "league_id"
        column_in_sql: "LEAGUE_ID"
        synonyms: [competition ID, league key]
        role: MeasureCandidate
      - id: country_id
        type: physical
        column: "country_id"
        column_in_sql: "COUNTRY_ID"
        synonyms: [nation ID, country key]
        role: MeasureCandidate
      - id: stage
        type: physical
        column: "stage"
        column_in_sql: "STAGE"
        synonyms: [round, matchday, week number]
        role: MeasureCandidate
      - id: match_date
        type: derived
        logic: "STR_TO_DATE(SUBSTRING(CAST(date AS TEXT), 1, 10), '%Y-%m-%d')"
        synonyms: [game date, kickoff date, played on]
        role: TimeIndex
      - id: match_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(SUBSTRING(CAST(date AS TEXT), 1, 10), '%Y-%m-%d'))"
        synonyms: [year played, calendar year]
        role: MeasureCandidate
      - id: match_month
        type: derived
        logic: "EXTRACT(MONTH FROM STR_TO_DATE(SUBSTRING(CAST(date AS TEXT), 1, 10), '%Y-%m-%d'))"
        synonyms: [month played, calendar month]
        role: MeasureCandidate
      - id: match_weekday
        type: derived
        logic: "STRFTIME('%a', STR_TO_DATE(SUBSTRING(CAST(date AS TEXT), 1, 10), '%Y-%m-%d'))"
        synonyms: [day of week, weekday]
        role: SliceKey
      - id: match_result
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 'Home Win' WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 'Away Win' WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 'Draw' ELSE 'Unknown' END"
        synonyms: [final result, outcome, match outcome]
        role: SliceKey
      - id: match_result_code
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 'H' WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 'A' WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 'D' ELSE 'U' END"
        synonyms: [FTR, result flag, H D A code]
        role: SliceKey
      - id: total_goals_band
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL <= 1 THEN '0-1 Goals' WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL <= 3 THEN '2-3 Goals' WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL <= 5 THEN '4-5 Goals' ELSE '6+ Goals' END"
        synonyms: [goal bucket, scoring band, high versus low scoring]
        role: SliceKey
      - id: goal_margin_band
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 'Draw' WHEN ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL) = 1 THEN '1 Goal' WHEN ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL) = 2 THEN '2 Goals' ELSE '3+ Goals' END"
        synonyms: [winning margin, score difference band]
        role: SliceKey
      - id: both_teams_scored
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL > 0 AND AWAY_TEAM_GOAL > 0 THEN 'Yes' ELSE 'No' END"
        synonyms: [BTTS flag, both scored]
        role: SliceKey
      - id: clean_sheet_home
        type: derived
        logic: "CASE WHEN AWAY_TEAM_GOAL = 0 THEN 'Yes' ELSE 'No' END"
        synonyms: [home shutout, home zero conceded]
        role: SliceKey
      - id: betting_favourite
        type: derived
        logic: "CASE WHEN B365H IS NULL OR B365D IS NULL OR B365A IS NULL THEN 'Unknown' WHEN B365H <= B365D AND B365H <= B365A THEN 'Home' WHEN B365A <= B365D AND B365A <= B365H THEN 'Away' ELSE 'Draw' END"
        synonyms: [market favourite, favorite outcome, favoured side]
        role: SliceKey
      - id: upset_flag
        type: derived
        logic: "CASE WHEN B365H IS NULL OR B365A IS NULL THEN 'Unknown' WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL AND B365H > B365A THEN 'Upset' WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL AND B365A > B365H THEN 'Upset' ELSE 'No Upset' END"
        synonyms: [surprise result, underdog win flag]
        role: SliceKey
      - id: home_team_api_id
        type: physical
        column: "home_team_api_id"
        column_in_sql: "HOME_TEAM_API_ID"
        synonyms: [home club ID, home team key]
        role: MeasureCandidate
      - id: away_team_api_id
        type: physical
        column: "away_team_api_id"
        column_in_sql: "AWAY_TEAM_API_ID"
        synonyms: [away club ID, away team key]
        role: MeasureCandidate
      - id: match_id
        type: derived
        logic: "MATCH_API_ID"
        synonyms: [fixture ID, game ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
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
      - AWAY_PLAYER_X10 (NUMBER)
      - AWAY_PLAYER_X11 (NUMBER)
      - AWAY_PLAYER_X2 (NUMBER)
      - AWAY_PLAYER_X3 (NUMBER)
      - AWAY_PLAYER_X4 (NUMBER)
      - AWAY_PLAYER_X5 (NUMBER)
      - AWAY_PLAYER_X6 (NUMBER)
      - AWAY_PLAYER_X7 (NUMBER)
      - AWAY_PLAYER_X8 (NUMBER)
      - AWAY_PLAYER_X9 (NUMBER)
      - AWAY_PLAYER_Y1 (NUMBER)
      - AWAY_PLAYER_Y10 (NUMBER)
      - AWAY_PLAYER_Y11 (NUMBER)
      - AWAY_PLAYER_Y2 (NUMBER)
      - AWAY_PLAYER_Y3 (NUMBER)
      - AWAY_PLAYER_Y4 (NUMBER)
      - AWAY_PLAYER_Y5 (NUMBER)
      - AWAY_PLAYER_Y6 (NUMBER)
      - AWAY_PLAYER_Y7 (NUMBER)
      - AWAY_PLAYER_Y8 (NUMBER)
      - AWAY_PLAYER_Y9 (NUMBER)
      - AWAY_TEAM_API_ID (NUMBER)
      - AWAY_TEAM_GOAL (NUMBER)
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
      - HOME_PLAYER_X10 (NUMBER)
      - HOME_PLAYER_X11 (NUMBER)
      - HOME_PLAYER_X2 (NUMBER)
      - HOME_PLAYER_X3 (NUMBER)
      - HOME_PLAYER_X4 (NUMBER)
      - HOME_PLAYER_X5 (NUMBER)
      - HOME_PLAYER_X6 (NUMBER)
      - HOME_PLAYER_X7 (NUMBER)
      - HOME_PLAYER_X8 (NUMBER)
      - HOME_PLAYER_X9 (NUMBER)
      - HOME_PLAYER_Y1 (NUMBER)
      - HOME_PLAYER_Y10 (NUMBER)
      - HOME_PLAYER_Y11 (NUMBER)
      - HOME_PLAYER_Y2 (NUMBER)
      - HOME_PLAYER_Y3 (NUMBER)
      - HOME_PLAYER_Y4 (NUMBER)
      - HOME_PLAYER_Y5 (NUMBER)
      - HOME_PLAYER_Y6 (NUMBER)
      - HOME_PLAYER_Y7 (NUMBER)
      - HOME_PLAYER_Y8 (NUMBER)
      - HOME_PLAYER_Y9 (NUMBER)
      - HOME_TEAM_API_ID (NUMBER)
      - HOME_TEAM_GOAL (NUMBER)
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
        desc: "The recorded body weight of the player."
      - id: HEIGHT
        expr: "AVG(HEIGHT)"
        synonyms: [body height, player height, stature]
        desc: "The recorded standing height of the player."
      - id: player_count
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [number of players, unique players, player total]
        desc: "Number of distinct players, counted by the source API player..."
      - id: player_record_count
        expr: "COUNT(ID)"
        synonyms: [record count, profile count]
        desc: "Number of player profile records in the table."
      - id: players_with_height_recorded
        expr: "COUNT(HEIGHT)"
        synonyms: [height coverage count, players with height data]
        desc: "Number of player records that have a non-null height value."
      - id: players_with_weight_recorded
        expr: "COUNT(WEIGHT)"
        synonyms: [weight coverage count, players with weight data]
        desc: "Number of player records that have a non-null weight value."
      - id: average_weight
        expr: "AVG(WEIGHT)"
        synonyms: [mean weight, avg player weight, average body weight]
        desc: "Mean recorded body weight of players, in the unit stored in ..."
      - id: min_weight
        expr: "MIN(WEIGHT)"
        synonyms: [lightest player weight, lowest weight]
        desc: "Lightest recorded body weight among players."
      - id: max_weight
        expr: "MAX(WEIGHT)"
        synonyms: [heaviest player weight, highest weight]
        desc: "Heaviest recorded body weight among players."
      - id: average_height
        expr: "AVG(HEIGHT)"
        synonyms: [mean height, avg player height, average standing height]
        desc: "Mean recorded standing height of players, in the unit stored..."
      - id: min_height
        expr: "MIN(HEIGHT)"
        synonyms: [shortest player height, lowest height]
        desc: "Shortest recorded standing height among players."
      - id: max_height
        expr: "MAX(HEIGHT)"
        synonyms: [tallest player height, highest height]
        desc: "Tallest recorded standing height among players."
      - id: average_bmi
        expr: "AVG(CAST(WEIGHT AS REAL) / POWER(CAST(NULLIF(HEIGHT, 0) AS REAL) / 100.0, 2))"
        synonyms: [mean BMI, body mass index average, avg BMI]
        desc: "Mean body mass index across players, computed as weight in k..."
    dimensions:
      - id: player_name
        type: physical
        column: "player_name"
        column_in_sql: "PLAYER_NAME"
        synonyms: [full name, player full name, athlete name]
        role: SliceKey
      - id: player_fifa_api_id
        type: physical
        column: "player_fifa_api_id"
        column_in_sql: "PLAYER_FIFA_API_ID"
        synonyms: [FIFA player ID, FIFA API key]
        role: MeasureCandidate
      - id: player_api_id
        type: physical
        column: "player_api_id"
        column_in_sql: "PLAYER_API_ID"
        synonyms: [source player ID, API player key]
        role: MeasureCandidate
      - id: player_record_id
        type: derived
        logic: "ID"
        synonyms: [internal player ID, record key]
        role: MeasureCandidate
      - id: birth_date
        type: derived
        logic: "STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')"
        synonyms: [date of birth, DOB, birthday]
        role: TimeIndex
      - id: birth_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d'))"
        synonyms: [year of birth, birth cohort year]
        role: MeasureCandidate
      - id: player_age
        type: derived
        logic: "FLOOR(CAST(MONTHS_BETWEEN(CURRENT_DATE, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12)"
        synonyms: [age, current age, years old]
        role: MeasureCandidate
      - id: age_band
        type: derived
        logic: "CASE WHEN FLOOR(CAST(MONTHS_BETWEEN(CURRENT_DATE, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12) < 21 THEN 'Under 21' WHEN FLOOR(CAST(MONTHS_BETWEEN(CURRENT_DATE, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12) BETWEEN 21 AND 25 THEN '21-25' WHEN FLOOR(CAST(MONTHS_BETWEEN(CURRENT_DATE, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12) BETWEEN 26 AND 30 THEN '26-30' WHEN FLOOR(CAST(MONTHS_BETWEEN(CURRENT_DATE, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12) BETWEEN 31 AND 35 THEN '31-35' WHEN FLOOR(CAST(MONTHS_BETWEEN(CURRENT_DATE, STR_TO_DATE(SUBSTRING(BIRTHDAY, 1, 10), '%Y-%m-%d')) AS REAL) / 12) >= 36 THEN '36 and over' ELSE 'Unknown' END"
        synonyms: [age group, age range, age category]
        role: SliceKey
      - id: height_band
        type: derived
        logic: "CASE WHEN HEIGHT IS NULL THEN 'Unknown' WHEN HEIGHT < 170 THEN 'Under 170 cm' WHEN HEIGHT BETWEEN 170 AND 179 THEN '170-179 cm' WHEN HEIGHT BETWEEN 180 AND 189 THEN '180-189 cm' WHEN HEIGHT BETWEEN 190 AND 199 THEN '190-199 cm' ELSE '200 cm and over' END"
        synonyms: [height group, height category, stature band]
        role: SliceKey
      - id: weight_band
        type: derived
        logic: "CASE WHEN WEIGHT IS NULL THEN 'Unknown' WHEN WEIGHT < 150 THEN 'Under 150 lbs' WHEN WEIGHT BETWEEN 150 AND 169 THEN '150-169 lbs' WHEN WEIGHT BETWEEN 170 AND 189 THEN '170-189 lbs' WHEN WEIGHT BETWEEN 190 AND 209 THEN '190-209 lbs' ELSE '210 lbs and over' END"
        synonyms: [weight group, weight category, body weight band]
        role: SliceKey
      - id: has_height_flag
        type: derived
        logic: "CASE WHEN HEIGHT IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [height recorded, height available]
        role: SliceKey
      - id: has_weight_flag
        type: derived
        logic: "CASE WHEN WEIGHT IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [weight recorded, weight available]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - BIRTHDAY (CLOB)
      - HEIGHT (NUMBER)
      - ID (NUMBER)
      - PLAYER_API_ID (NUMBER)
      - PLAYER_FIFA_API_ID (NUMBER)
      - PLAYER_NAME (CLOB)
      - WEIGHT (NUMBER)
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
        synonyms: [goalkeeper reflexes, keeper reaction rating, GK reaction score]
        desc: "Numeric rating of a goalkeeper's ability to react quickly to..."
      - id: GK_POSITIONING
        expr: "AVG(GK_POSITIONING)"
        synonyms: [goalkeeper positioning, keeper positioning score, GK positional rating]
        desc: "Numeric rating of how well a goalkeeper places themselves to..."
      - id: GK_KICKING
        expr: "AVG(GK_KICKING)"
        synonyms: [goalkeeper kicking, keeper distribution rating, GK kick score]
        desc: "Numeric rating of a goalkeeper's power and accuracy when dis..."
      - id: GK_HANDLING
        expr: "AVG(GK_HANDLING)"
        synonyms: [goalkeeper handling, keeper catching rating, GK ball handling score]
        desc: "Numeric rating of a goalkeeper's ability to catch and secure..."
      - id: GK_DIVING
        expr: "AVG(GK_DIVING)"
        synonyms: [goalkeeper diving, keeper dive rating, GK save score]
        desc: "Numeric rating of a goalkeeper's ability to dive and save sh..."
      - id: SLIDING_TACKLE
        expr: "AVG(SLIDING_TACKLE)"
        synonyms: [slide tackle rating, sliding challenge score, defensive tackle skill]
        desc: "Numeric rating of a player's skill in winning the ball with ..."
      - id: STANDING_TACKLE
        expr: "AVG(STANDING_TACKLE)"
        synonyms: [standing tackle rating, upright tackle score, tackling skill]
        desc: "Numeric rating of a player's skill in winning the ball with ..."
      - id: MARKING
        expr: "AVG(MARKING)"
        synonyms: [man-marking skill, defensive marking rating, player marking score]
        desc: "Numeric rating of a player's ability to track and stay close..."
      - id: PENALTIES
        expr: "AVG(PENALTIES)"
        synonyms: [penalty kick skill, penalty taking rating, spot kick score]
        desc: "Numeric rating of a player's skill in scoring from penalty k..."
      - id: VISION
        expr: "AVG(VISION)"
        synonyms: [passing awareness, field vision score, playmaking vision]
        desc: "Numeric rating of a player's awareness of teammates and open..."
      - id: POSITIONING
        expr: "AVG(POSITIONING)"
        synonyms: [field positioning, tactical positioning, positional sense]
        desc: "Numeric rating of a player's ability to place themselves adv..."
      - id: INTERCEPTIONS
        expr: "AVG(INTERCEPTIONS)"
        synonyms: [pass interception skill, interception rating, defensive reading score]
        desc: "Numeric rating of a player's skill in anticipating and cutti..."
      - id: AGGRESSION
        expr: "AVG(AGGRESSION)"
        synonyms: [physical intensity, combative rating, aggressive play score]
        desc: "Numeric rating of a player's willingness to commit physicall..."
      - id: LONG_SHOTS
        expr: "AVG(LONG_SHOTS)"
        synonyms: [shooting from distance, long range shooting, outside-the-box shooting]
        desc: "Numeric rating of a player's ability to score from distance ..."
      - id: STRENGTH
        expr: "AVG(STRENGTH)"
        synonyms: [physical strength, physicality rating, power score]
        desc: "Numeric rating of a player's physical power for shielding th..."
      - id: STAMINA
        expr: "AVG(STAMINA)"
        synonyms: [endurance, fitness rating, work capacity]
        desc: "Numeric rating of a player's ability to sustain high physica..."
      - id: JUMPING
        expr: "AVG(JUMPING)"
        synonyms: [vertical leap, aerial ability, jump height score]
        desc: "Numeric rating of a player's vertical leap for aerial duels ..."
      - id: SHOT_POWER
        expr: "AVG(SHOT_POWER)"
        synonyms: [shooting power, strike force, shot strength]
        desc: "Numeric rating of the force a player can generate when strik..."
      - id: BALANCE
        expr: "AVG(BALANCE)"
        synonyms: [body balance, stability rating, physical balance]
        desc: "Numeric rating of a player's stability when challenged or ch..."
      - id: REACTIONS
        expr: "AVG(REACTIONS)"
        synonyms: [reaction speed, response rating, reflex speed]
        desc: "Numeric rating of how quickly a player responds to changes i..."
      - id: AGILITY
        expr: "AVG(AGILITY)"
        synonyms: [nimbleness, quickness rating, movement agility]
        desc: "Numeric rating of a player's ability to change direction qui..."
      - id: SPRINT_SPEED
        expr: "AVG(SPRINT_SPEED)"
        synonyms: [running speed, top speed, pace rating]
        desc: "Numeric rating of a player's maximum running speed over shor..."
      - id: ACCELERATION
        expr: "AVG(ACCELERATION)"
        synonyms: [burst speed, explosiveness, initial speed]
        desc: "Numeric rating of how quickly a player reaches top speed fro..."
      - id: BALL_CONTROL
        expr: "AVG(BALL_CONTROL)"
        synonyms: [first touch, ball handling skill, touch rating]
        desc: "Numeric rating of a player's ability to receive and manage t..."
      - id: LONG_PASSING
        expr: "AVG(LONG_PASSING)"
        synonyms: [long ball accuracy, distance passing, long distribution]
        desc: "Numeric rating of a player's accuracy and power on passes ov..."
      - id: FREE_KICK_ACCURACY
        expr: "AVG(FREE_KICK_ACCURACY)"
        synonyms: [set piece accuracy, free kick precision, direct free kick skill]
        desc: "Numeric rating of a player's precision when taking direct fr..."
      - id: CURVE
        expr: "AVG(CURVE)"
        synonyms: [ball bending skill, swerve rating, curling ability]
        desc: "Numeric rating of a player's ability to bend the ball around..."
      - id: DRIBBLING
        expr: "AVG(DRIBBLING)"
        synonyms: [ball carrying, dribble skill, take-on ability]
        desc: "Numeric rating of a player's ability to carry the ball past ..."
      - id: VOLLEYS
        expr: "AVG(VOLLEYS)"
        synonyms: [volley skill, mid-air striking, aerial strike rating]
        desc: "Numeric rating of a player's ability to strike the ball clea..."
      - id: SHORT_PASSING
        expr: "AVG(SHORT_PASSING)"
        synonyms: [short pass accuracy, ground passing, short distribution]
        desc: "Numeric rating of a player's accuracy on passes over short d..."
      - id: HEADING_ACCURACY
        expr: "AVG(HEADING_ACCURACY)"
        synonyms: [header accuracy, aerial accuracy, heading precision]
        desc: "Numeric rating of a player's precision when directing the ba..."
      - id: FINISHING
        expr: "AVG(FINISHING)"
        synonyms: [goal scoring ability, shot conversion, finishing skill]
        desc: "Numeric rating of a player's composure and accuracy when con..."
      - id: CROSSING
        expr: "AVG(CROSSING)"
        synonyms: [wing delivery, cross accuracy, wide delivery skill]
        desc: "Numeric rating of a player's accuracy when delivering the ba..."
      - id: POTENTIAL
        expr: "AVG(POTENTIAL)"
        synonyms: [peak rating potential, future ceiling, projected rating]
        desc: "Numeric estimate of the maximum overall rating a player is e..."
      - id: OVERALL_RATING
        expr: "AVG(OVERALL_RATING)"
        synonyms: [overall score, player rating, composite skill score]
        desc: "Composite numeric score summarizing a player's overall skill..."
      - id: attribute_record_count
        expr: "COUNT(ID)"
        synonyms: [number of records, rating snapshots, record count]
        desc: "Count of player attribute records (one row per player per ra..."
      - id: distinct_player_count
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [unique players, player count, number of players]
        desc: "Number of unique players with at least one attribute record."
      - id: avg_overall_rating
        expr: "AVG(OVERALL_RATING)"
        synonyms: [mean overall rating, avg overall, average player rating]
        desc: "Average composite overall rating across player attribute rec..."
      - id: max_overall_rating
        expr: "MAX(OVERALL_RATING)"
        synonyms: [peak overall rating, top overall rating]
        desc: "Highest overall rating recorded in the selected scope."
      - id: min_overall_rating
        expr: "MIN(OVERALL_RATING)"
        synonyms: [lowest overall rating, floor overall rating]
        desc: "Lowest overall rating recorded in the selected scope."
      - id: avg_potential
        expr: "AVG(POTENTIAL)"
        synonyms: [mean potential, avg potential rating, expected ceiling]
        desc: "Average estimated maximum overall rating players are expecte..."
      - id: avg_potential_gap
        expr: "AVG(POTENTIAL - OVERALL_RATING)"
        synonyms: [development headroom, growth potential, upside gap]
        desc: "Average difference between potential and current overall rat..."
      - id: avg_finishing
        expr: "AVG(FINISHING)"
        synonyms: [avg finishing score, shooting conversion rating]
        desc: "Average finishing rating, reflecting goal conversion skill."
      - id: avg_short_passing
        expr: "AVG(SHORT_PASSING)"
        synonyms: [avg short pass rating, short passing score]
        desc: "Average short passing rating across records."
      - id: avg_long_passing
        expr: "AVG(LONG_PASSING)"
        synonyms: [avg long pass rating, long passing score]
        desc: "Average long passing rating across records."
      - id: avg_dribbling
        expr: "AVG(DRIBBLING)"
        synonyms: [avg dribbling score, ball carrying rating]
        desc: "Average dribbling rating across records."
      - id: avg_ball_control
        expr: "AVG(BALL_CONTROL)"
        synonyms: [avg first touch, ball control score]
        desc: "Average ball control rating across records."
      - id: avg_vision
        expr: "AVG(VISION)"
        synonyms: [avg passing awareness, vision score]
        desc: "Average vision rating, reflecting awareness for effective pa..."
      - id: avg_sprint_speed
        expr: "AVG(SPRINT_SPEED)"
        synonyms: [avg pace, avg speed rating]
        desc: "Average maximum short-distance running speed rating."
      - id: avg_stamina
        expr: "AVG(STAMINA)"
        synonyms: [avg endurance, stamina score]
        desc: "Average stamina rating, reflecting sustained physical effort..."
      - id: avg_strength
        expr: "AVG(STRENGTH)"
        synonyms: [avg physicality, strength score]
        desc: "Average physical strength rating for shielding and physical ..."
      - id: avg_defensive_index
        expr: "AVG(CAST((COALESCE(MARKING, 0) + COALESCE(STANDING_TACKLE, 0) + COALESCE(SLIDING_TACKLE, 0) + COALESCE(INTERCEPTIONS, 0)) AS REAL) / NULLIF((CASE WHEN MARKING IS NULL THEN 0 ELSE 1 END) + (CASE WHEN STANDING_TACKLE IS NULL THEN 0 ELSE 1 END) + (CASE WHEN SLIDING_TACKLE IS NULL THEN 0 ELSE 1 END) + (CASE WHEN INTERCEPTIONS IS NULL THEN 0 ELSE 1 END), 0))"
        synonyms: [defensive score, defending rating, avg defensive skill]
        desc: "Average of core defensive ratings (marking, standing tackle,..."
      - id: avg_goalkeeper_index
        expr: "AVG(CAST((COALESCE(GK_REFLEXES, 0) + COALESCE(GK_POSITIONING, 0) + COALESCE(GK_KICKING, 0) + COALESCE(GK_HANDLING, 0) + COALESCE(GK_DIVING, 0)) AS REAL) / NULLIF((CASE WHEN GK_REFLEXES IS NULL THEN 0 ELSE 1 END) + (CASE WHEN GK_POSITIONING IS NULL THEN 0 ELSE 1 END) + (CASE WHEN GK_KICKING IS NULL THEN 0 ELSE 1 END) + (CASE WHEN GK_HANDLING IS NULL THEN 0 ELSE 1 END) + (CASE WHEN GK_DIVING IS NULL THEN 0 ELSE 1 END), 0))"
        synonyms: [avg keeper rating, goalkeeper score, GK composite]
        desc: "Average of goalkeeper-specific ratings (reflexes, positionin..."
    dimensions:
      - id: DEFENSIVE_WORK_RATE
        type: physical
        column: "DEFENSIVE_WORK_RATE"
        column_in_sql: "DEFENSIVE_WORK_RATE"
        synonyms: [defensive effort level, defensive commitment, defensive intensity]
        role: Dimension
      - id: ATTACKING_WORK_RATE
        type: physical
        column: "ATTACKING_WORK_RATE"
        column_in_sql: "ATTACKING_WORK_RATE"
        synonyms: [attacking effort level, offensive commitment, attacking intensity]
        role: Dimension
      - id: PREFERRED_FOOT
        type: physical
        column: "PREFERRED_FOOT"
        column_in_sql: "PREFERRED_FOOT"
        synonyms: [dominant foot, strong foot, kicking foot]
        role: Dimension
      - id: attacking_work_rate_group
        type: derived
        logic: "CASE WHEN LOWER(TRIM(ATTACKING_WORK_RATE)) IN ('low', 'le') THEN 'Low' WHEN LOWER(TRIM(ATTACKING_WORK_RATE)) IN ('medium', 'normal', 'ormal') THEN 'Medium' WHEN LOWER(TRIM(ATTACKING_WORK_RATE)) = 'high' THEN 'High' ELSE 'Unknown' END"
        synonyms: [attacking effort, offensive work rate, attacking commitment]
        role: SliceKey
      - id: defensive_work_rate_group
        type: derived
        logic: "CASE WHEN LOWER(TRIM(DEFENSIVE_WORK_RATE)) IN ('low', 'le') THEN 'Low' WHEN LOWER(TRIM(DEFENSIVE_WORK_RATE)) IN ('medium', 'normal', 'ormal') THEN 'Medium' WHEN LOWER(TRIM(DEFENSIVE_WORK_RATE)) = 'high' THEN 'High' ELSE 'Unknown' END"
        synonyms: [defensive effort, defensive commitment, pressing effort]
        role: SliceKey
      - id: player_position_type
        type: derived
        logic: "CASE WHEN NOT GK_DIVING IS NULL OR NOT GK_HANDLING IS NULL OR NOT GK_KICKING IS NULL OR NOT GK_POSITIONING IS NULL OR NOT GK_REFLEXES IS NULL THEN 'Goalkeeper' ELSE 'Outfield' END"
        synonyms: [position group, keeper vs outfield, player role type]
        role: SliceKey
      - id: overall_rating_band
        type: derived
        logic: "CASE WHEN OVERALL_RATING >= 85 THEN 'Elite (85+)' WHEN OVERALL_RATING >= 75 THEN 'Strong (75-84)' WHEN OVERALL_RATING >= 65 THEN 'Average (65-74)' WHEN NOT OVERALL_RATING IS NULL THEN 'Developing (<65)' ELSE 'Unknown' END"
        synonyms: [rating tier, skill tier, quality band]
        role: SliceKey
      - id: potential_band
        type: derived
        logic: "CASE WHEN POTENTIAL >= 85 THEN 'Elite Ceiling (85+)' WHEN POTENTIAL >= 75 THEN 'High Ceiling (75-84)' WHEN POTENTIAL >= 65 THEN 'Moderate Ceiling (65-74)' WHEN NOT POTENTIAL IS NULL THEN 'Limited Ceiling (<65)' ELSE 'Unknown' END"
        synonyms: [ceiling tier, potential tier, growth tier]
        role: SliceKey
      - id: development_stage
        type: derived
        logic: "CASE WHEN POTENTIAL IS NULL OR OVERALL_RATING IS NULL THEN 'Unknown' WHEN POTENTIAL - OVERALL_RATING < 3 THEN 'Near Peak' WHEN POTENTIAL - OVERALL_RATING < 10 THEN 'Developing' ELSE 'High Upside' END"
        synonyms: [career stage, growth stage, upside category]
        role: SliceKey
      - id: record_date
        type: derived
        logic: "STR_TO_DATE(SUBSTRING(TRIM(date), 1, 10), '%Y-%m-%d')"
        synonyms: [rating date, assessment date, snapshot date]
        role: TimeIndex
      - id: record_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(SUBSTRING(TRIM(date), 1, 10), '%Y-%m-%d'))"
        synonyms: [rating year, season year, year]
        role: MeasureCandidate
      - id: record_month
        type: derived
        logic: "EXTRACT(MONTH FROM STR_TO_DATE(SUBSTRING(TRIM(date), 1, 10), '%Y-%m-%d'))"
        synonyms: [rating month, month of year]
        role: MeasureCandidate
      - id: player_api_id
        type: physical
        column: "player_api_id"
        column_in_sql: "PLAYER_API_ID"
        synonyms: [player key, player code, source player ID]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - ACCELERATION (NUMBER)
      - AGGRESSION (NUMBER)
      - AGILITY (NUMBER)
      - ATTACKING_WORK_RATE (CLOB)
      - BALANCE (NUMBER)
      - BALL_CONTROL (NUMBER)
      - CROSSING (NUMBER)
      - CURVE (NUMBER)
      - date (CLOB)
      - DEFENSIVE_WORK_RATE (CLOB)
      - DRIBBLING (NUMBER)
      - FINISHING (NUMBER)
      - FREE_KICK_ACCURACY (NUMBER)
      - GK_DIVING (NUMBER)
      - GK_HANDLING (NUMBER)
      - GK_KICKING (NUMBER)
      - GK_POSITIONING (NUMBER)
      - GK_REFLEXES (NUMBER)
      - HEADING_ACCURACY (NUMBER)
      - ID (NUMBER)
      - INTERCEPTIONS (NUMBER)
      - JUMPING (NUMBER)
      - LONG_PASSING (NUMBER)
      - LONG_SHOTS (NUMBER)
      - MARKING (NUMBER)
      - OVERALL_RATING (NUMBER)
      - PENALTIES (NUMBER)
      - PLAYER_API_ID (NUMBER)
      - PLAYER_FIFA_API_ID (NUMBER)
      - POSITIONING (NUMBER)
      - POTENTIAL (NUMBER)
      - PREFERRED_FOOT (CLOB)
      - REACTIONS (NUMBER)
      - SHORT_PASSING (NUMBER)
      - SHOT_POWER (NUMBER)
      - SLIDING_TACKLE (NUMBER)
      - SPRINT_SPEED (NUMBER)
      - STAMINA (NUMBER)
      - STANDING_TACKLE (NUMBER)
      - STRENGTH (NUMBER)
      - VISION (NUMBER)
      - VOLLEYS (NUMBER)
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
        synonyms: [total teams, number of teams, team total]
        desc: "Total number of team rows in the table."
      - id: distinct_fifa_team_count
        expr: "COUNT(DISTINCT TEAM_FIFA_API_ID)"
        synonyms: [unique FIFA teams, distinct FIFA IDs]
        desc: "Number of unique FIFA API team identifiers."
      - id: distinct_api_team_count
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [unique API teams, distinct source team IDs]
        desc: "Number of unique source system API team identifiers."
      - id: teams_with_fifa_id
        expr: "COUNT(TEAM_FIFA_API_ID)"
        synonyms: [teams mapped to FIFA, FIFA-linked teams]
        desc: "Number of team rows that have a non-null FIFA API identifier..."
      - id: teams_with_api_id
        expr: "COUNT(TEAM_API_ID)"
        synonyms: [teams mapped to source API, API-linked teams]
        desc: "Number of team rows that have a non-null source system API i..."
      - id: missing_fifa_id_count
        expr: "SUM(CASE WHEN TEAM_FIFA_API_ID IS NULL THEN 1 ELSE 0 END)"
        synonyms: [teams without FIFA ID, unmapped FIFA teams]
        desc: "Number of team rows with no FIFA API identifier."
      - id: fifa_id_coverage_pct
        expr: "CAST(COUNT(TEAM_FIFA_API_ID) * 100.0 AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [FIFA mapping rate, FIFA ID completeness]
        desc: "Percentage of team rows that have a FIFA API identifier."
      - id: duplicate_api_id_count
        expr: "COUNT(TEAM_API_ID) - COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [API ID duplicates, repeated team API IDs]
        desc: "Number of extra rows beyond the first for each source system..."
      - id: avg_team_long_name_length
        expr: "AVG(LENGTH(TEAM_LONG_NAME))"
        synonyms: [average name length, mean team name length]
        desc: "Average number of characters in the full official team name."
    dimensions:
      - id: team_short_name
        type: physical
        column: "team_short_name"
        column_in_sql: "TEAM_SHORT_NAME"
        synonyms: [team code, team abbreviation, short team name]
        role: SliceKey
      - id: team_long_name
        type: physical
        column: "team_long_name"
        column_in_sql: "TEAM_LONG_NAME"
        synonyms: [team name, official team name, full team name]
        role: SliceKey
      - id: team_name_initial
        type: derived
        logic: "UPPER(SUBSTRING(TEAM_LONG_NAME, 1, 1))"
        synonyms: [name letter, alphabetical group, first letter of team]
        role: SliceKey
      - id: team_name_length_band
        type: derived
        logic: "CASE WHEN TEAM_LONG_NAME IS NULL THEN 'Unknown' WHEN LENGTH(TEAM_LONG_NAME) <= 10 THEN 'Short' WHEN LENGTH(TEAM_LONG_NAME) <= 20 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length category, team name size]
        role: SliceKey
      - id: has_fifa_id
        type: derived
        logic: "CASE WHEN NOT TEAM_FIFA_API_ID IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [FIFA mapped, FIFA ID present]
        role: SliceKey
      - id: has_api_id
        type: derived
        logic: "CASE WHEN NOT TEAM_API_ID IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [API mapped, API ID present]
        role: SliceKey
      - id: identifier_completeness_status
        type: derived
        logic: "CASE WHEN NOT TEAM_FIFA_API_ID IS NULL AND NOT TEAM_API_ID IS NULL THEN 'Fully Mapped' WHEN NOT TEAM_FIFA_API_ID IS NULL OR NOT TEAM_API_ID IS NULL THEN 'Partially Mapped' ELSE 'Unmapped' END"
        synonyms: [mapping status, ID coverage status, data completeness group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - ID (NUMBER)
      - TEAM_API_ID (NUMBER)
      - TEAM_FIFA_API_ID (NUMBER)
      - TEAM_LONG_NAME (CLOB)
      - TEAM_SHORT_NAME (CLOB)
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
        synonyms: [defensive width score, defence width rating, team width value]
        desc: "Numeric rating (typically 1-100) of how wide the team defend..."
      - id: DEFENCEAGGRESSION
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [defensive aggression score, tackling intensity rating, pressing aggression]
        desc: "Numeric rating (typically 1-100) of the team's defensive agg..."
      - id: DEFENCEPRESSURE
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [defensive pressure score, pressing rating, press intensity]
        desc: "Numeric rating (typically 1-100) of the intensity of the tea..."
      - id: CHANCECREATIONSHOOTING
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [shooting score, shot creation rating, shooting attribute]
        desc: "Numeric rating (typically 1-100) of the team's tendency and ..."
      - id: CHANCECREATIONCROSSING
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [crossing score, crossing rating, cross creation attribute]
        desc: "Numeric rating (typically 1-100) of the team's use and effec..."
      - id: CHANCECREATIONPASSING
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [passing score, passing rating, pass creation attribute]
        desc: "Numeric rating (typically 1-100) of the team's passing quali..."
      - id: BUILDUPPLAYPASSING
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [build-up passing score, buildup passing rating, possession passing attribute]
        desc: "Numeric rating (typically 1-100) of the team's passing effec..."
      - id: BUILDUPPLAYDRIBBLING
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [dribbling score, dribbling rating, build-up dribbling attribute]
        desc: "Numeric rating (typically 1-100) of the team's dribbling usa..."
      - id: BUILDUPPLAYSPEED
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [build-up tempo score, buildup speed rating, possession pace attribute]
        desc: "Numeric rating (typically 1-100) of the pace at which the te..."
      - id: avg_defence_team_width
        expr: "AVG(DEFENCETEAMWIDTH)"
        synonyms: [average defensive width, mean defence width rating]
        desc: "Average numeric rating of how wide the team defends across t..."
      - id: avg_defence_aggression
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [average tackling intensity, mean defensive aggression]
        desc: "Average numeric rating of defensive aggression and willingne..."
      - id: avg_defence_pressure
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [average pressing intensity, mean defensive pressure]
        desc: "Average intensity of the team's defensive pressure on oppone..."
      - id: avg_chance_creation_shooting
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [average shooting rating, mean shot-based chance creation]
        desc: "Average rating of the team's tendency and quality in creatin..."
      - id: avg_chance_creation_crossing
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [average crossing rating, mean crossing effectiveness]
        desc: "Average rating of the team's use and effectiveness of crosse..."
      - id: avg_chance_creation_passing
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [average chance creation passing, mean creative passing rating]
        desc: "Average rating of passing quality and frequency in creating ..."
      - id: avg_buildup_passing
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [average build-up pass rating, mean build-up passing]
        desc: "Average rating of the team's passing effectiveness during bu..."
      - id: avg_buildup_dribbling
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [average dribbling rating, mean build-up dribbling]
        desc: "Average rating of dribbling usage and effectiveness during b..."
      - id: avg_buildup_speed
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [average build-up tempo, mean build-up pace]
        desc: "Average pace at which the team builds up play."
      - id: avg_overall_tactical_profile
        expr: "AVG(CAST((DEFENCETEAMWIDTH + DEFENCEAGGRESSION + DEFENCEPRESSURE + CHANCECREATIONSHOOTING + CHANCECREATIONCROSSING + CHANCECREATIONPASSING + BUILDUPPLAYPASSING + BUILDUPPLAYDRIBBLING + BUILDUPPLAYSPEED) AS REAL) / 9.0)"
        synonyms: [composite tactical score, overall team attribute score]
        desc: "Average of the nine numeric attribute ratings per record, gi..."
      - id: distinct_teams
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [team count, number of clubs]
        desc: "Count of unique teams with attribute records."
      - id: attribute_record_count
        expr: "COUNT(ID)"
        synonyms: [record count, number of ratings]
        desc: "Number of team attribute records."
    dimensions:
      - id: DEFENCEDEFENDERLINECLASS
        type: physical
        column: "DEFENCEDEFENDERLINECLASS"
        column_in_sql: "DEFENCEDEFENDERLINECLASS"
        synonyms: [defensive line category, defender line style, back line class]
        role: Dimension
      - id: DEFENCETEAMWIDTHCLASS
        type: physical
        column: "DEFENCETEAMWIDTHCLASS"
        column_in_sql: "DEFENCETEAMWIDTHCLASS"
        synonyms: [defensive width category, defence width level, team width band]
        role: Dimension
      - id: DEFENCEAGGRESSIONCLASS
        type: physical
        column: "DEFENCEAGGRESSIONCLASS"
        column_in_sql: "DEFENCEAGGRESSIONCLASS"
        synonyms: [defensive aggression category, tackling intensity class, defence aggression level]
        role: Dimension
      - id: DEFENCEPRESSURECLASS
        type: physical
        column: "DEFENCEPRESSURECLASS"
        column_in_sql: "DEFENCEPRESSURECLASS"
        synonyms: [defensive pressure category, pressing level class, defence pressure band]
        role: Dimension
      - id: CHANCECREATIONPOSITIONINGCLASS
        type: physical
        column: "CHANCECREATIONPOSITIONINGCLASS"
        column_in_sql: "CHANCECREATIONPOSITIONINGCLASS"
        synonyms: [attacking positioning category, chance creation position class, offensive positioning level]
        role: Dimension
      - id: CHANCECREATIONSHOOTINGCLASS
        type: physical
        column: "CHANCECREATIONSHOOTINGCLASS"
        column_in_sql: "CHANCECREATIONSHOOTINGCLASS"
        synonyms: [shooting tendency category, shot frequency class, shooting style level]
        role: Dimension
      - id: CHANCECREATIONCROSSINGCLASS
        type: physical
        column: "CHANCECREATIONCROSSINGCLASS"
        column_in_sql: "CHANCECREATIONCROSSINGCLASS"
        synonyms: [crossing tendency category, crossing frequency class, crossing style level]
        role: Dimension
      - id: CHANCECREATIONPASSINGCLASS
        type: physical
        column: "CHANCECREATIONPASSINGCLASS"
        column_in_sql: "CHANCECREATIONPASSINGCLASS"
        synonyms: [passing style category, chance creation passing level, passing tendency class]
        role: Dimension
      - id: BUILDUPPLAYPOSITIONINGCLASS
        type: physical
        column: "BUILDUPPLAYPOSITIONINGCLASS"
        column_in_sql: "BUILDUPPLAYPOSITIONINGCLASS"
        synonyms: [build-up positioning category, buildup position class, possession positioning level]
        role: Dimension
      - id: BUILDUPPLAYPASSINGCLASS
        type: physical
        column: "BUILDUPPLAYPASSINGCLASS"
        column_in_sql: "BUILDUPPLAYPASSINGCLASS"
        synonyms: [build-up passing category, buildup passing style, possession passing class]
        role: Dimension
      - id: BUILDUPPLAYDRIBBLINGCLASS
        type: physical
        column: "BUILDUPPLAYDRIBBLINGCLASS"
        column_in_sql: "BUILDUPPLAYDRIBBLINGCLASS"
        synonyms: [dribbling tendency category, build-up dribbling level, dribbling style class]
        role: Dimension
      - id: BUILDUPPLAYSPEEDCLASS
        type: physical
        column: "BUILDUPPLAYSPEEDCLASS"
        column_in_sql: "BUILDUPPLAYSPEEDCLASS"
        synonyms: [build-up tempo category, buildup speed level, possession pace class]
        role: Dimension
      - id: defence_defender_line_class
        type: derived
        logic: "DEFENCEDEFENDERLINECLASS"
        synonyms: [defensive line depth, defence line style]
        role: SliceKey
      - id: defence_team_width_class
        type: derived
        logic: "DEFENCETEAMWIDTHCLASS"
        synonyms: [defensive width category, defence width style]
        role: SliceKey
      - id: defence_aggression_class
        type: derived
        logic: "DEFENCEAGGRESSIONCLASS"
        synonyms: [tackling style, defensive aggression category]
        role: SliceKey
      - id: defence_pressure_class
        type: derived
        logic: "DEFENCEPRESSURECLASS"
        synonyms: [pressing level, pressure category]
        role: SliceKey
      - id: chance_creation_positioning_class
        type: derived
        logic: "CHANCECREATIONPOSITIONINGCLASS"
        synonyms: [attacking positioning style, chance positioning category]
        role: SliceKey
      - id: chance_creation_shooting_class
        type: derived
        logic: "CHANCECREATIONSHOOTINGCLASS"
        synonyms: [shooting frequency, shot tendency category]
        role: SliceKey
      - id: chance_creation_crossing_class
        type: derived
        logic: "CHANCECREATIONCROSSINGCLASS"
        synonyms: [crossing frequency, crossing style]
        role: SliceKey
      - id: chance_creation_passing_class
        type: derived
        logic: "CHANCECREATIONPASSINGCLASS"
        synonyms: [creative passing style, chance passing category]
        role: SliceKey
      - id: buildup_positioning_class
        type: derived
        logic: "BUILDUPPLAYPOSITIONINGCLASS"
        synonyms: [build-up organisation, build-up position style]
        role: SliceKey
      - id: buildup_passing_class
        type: derived
        logic: "BUILDUPPLAYPASSINGCLASS"
        synonyms: [build-up passing style, passing approach]
        role: SliceKey
      - id: buildup_dribbling_class
        type: derived
        logic: "BUILDUPPLAYDRIBBLINGCLASS"
        synonyms: [dribbling reliance, dribbling category]
        role: SliceKey
      - id: buildup_speed_class
        type: derived
        logic: "BUILDUPPLAYSPEEDCLASS"
        synonyms: [build-up tempo, build-up speed category]
        role: SliceKey
      - id: attribute_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(SUBSTRING(date, 1, 10), '%Y-%m-%d'))"
        synonyms: [rating year, season year]
        role: MeasureCandidate
      - id: attribute_date
        type: derived
        logic: "STR_TO_DATE(SUBSTRING(date, 1, 10), '%Y-%m-%d')"
        synonyms: [rating date, effective date]
        role: TimeIndex
      - id: team_api_id
        type: physical
        column: "team_api_id"
        column_in_sql: "TEAM_API_ID"
        synonyms: [club ID, team key]
        role: MeasureCandidate
      - id: team_fifa_api_id
        type: physical
        column: "team_fifa_api_id"
        column_in_sql: "TEAM_FIFA_API_ID"
        synonyms: [FIFA club ID, FIFA team key]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - BUILDUPPLAYDRIBBLING (NUMBER)
      - BUILDUPPLAYDRIBBLINGCLASS (CLOB)
      - BUILDUPPLAYPASSING (NUMBER)
      - BUILDUPPLAYPASSINGCLASS (CLOB)
      - BUILDUPPLAYPOSITIONINGCLASS (CLOB)
      - BUILDUPPLAYSPEED (NUMBER)
      - BUILDUPPLAYSPEEDCLASS (CLOB)
      - CHANCECREATIONCROSSING (NUMBER)
      - CHANCECREATIONCROSSINGCLASS (CLOB)
      - CHANCECREATIONPASSING (NUMBER)
      - CHANCECREATIONPASSINGCLASS (CLOB)
      - CHANCECREATIONPOSITIONINGCLASS (CLOB)
      - CHANCECREATIONSHOOTING (NUMBER)
      - CHANCECREATIONSHOOTINGCLASS (CLOB)
      - date (CLOB)
      - DEFENCEAGGRESSION (NUMBER)
      - DEFENCEAGGRESSIONCLASS (CLOB)
      - DEFENCEDEFENDERLINECLASS (CLOB)
      - DEFENCEPRESSURE (NUMBER)
      - DEFENCEPRESSURECLASS (CLOB)
      - DEFENCETEAMWIDTH (NUMBER)
      - DEFENCETEAMWIDTHCLASS (CLOB)
      - ID (NUMBER)
      - TEAM_API_ID (NUMBER)
      - TEAM_FIFA_API_ID (NUMBER)
    joins:
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_API_ID"
        cardinality: many_to_one
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_FIFA_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_FIFA_API_ID"
        cardinality: many_to_one
