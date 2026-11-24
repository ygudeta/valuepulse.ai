semantic_models:
  - table_name: Country
    name: "European Football Country Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ID (NUMBER) · unique country identifier
        observed: 11 rows, 0% empty, 11 distinct, range 1 .. 24558
        rule: Observed values range 1 to 24558 across 11 rows; values appear non-contiguous, so do not assume sequential gaps are meaningful.
        points to: many rows here → one MATCH row (join MATCH.COUNTRY_ID); many rows here → one LEAGUE row (join LEAGUE.COUNTRY_ID)
      - NAME (CLOB) · country display name
        observed: 11 rows, 0% empty, 11 distinct
    joins:
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.COUNTRY.ID = EUROPEAN_FOOTBALL_2.MATCH.COUNTRY_ID"
        cardinality: many_to_one
      - target_table: League
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.LEAGUE ON EUROPEAN_FOOTBALL_2.COUNTRY.ID = EUROPEAN_FOOTBALL_2.LEAGUE.COUNTRY_ID"
        cardinality: many_to_one
    measures:
      - id: country_count
        expr: "COUNT(*)"
        synonyms: [number of countries, country records, total countries]
        desc: "Total number of country records in the reference table."
      - id: distinct_country_id_count
        expr: "COUNT(DISTINCT ID)"
        synonyms: [unique country IDs, distinct country keys]
        desc: "Number of unique country identifiers in the table."
      - id: min_country_id
        expr: "MIN(ID)"
        synonyms: [lowest country ID, first country ID]
        desc: "Lowest country identifier value in the table."
      - id: max_country_id
        expr: "MAX(ID)"
        synonyms: [highest country ID, last country ID]
        desc: "Highest country identifier value in the table."
      - id: country_id_span
        expr: "MAX(ID) - MIN(ID)"
        synonyms: [ID range, identifier spread]
        desc: "Difference between the highest and lowest country identifier values, indicating how widely the ID values are spread."
      - id: avg_country_name_length
        expr: "AVG(LENGTH(NAME))"
        synonyms: [mean name length, average label length]
        desc: "Average number of characters in the country name."
  - table_name: League
    name: "European Football League Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - COUNTRY_ID (NUMBER) · associated country identifier
        observed: 11 rows, 0% empty, 11 distinct, range 1 .. 24558
        rule: Appears to be a foreign key to a country table; values are unique across the 11 rows.
        points to: many rows here → one COUNTRY row (join COUNTRY.ID)
      - ID (NUMBER) · unique league identifier
        observed: 11 rows, 0% empty, 11 distinct, range 1 .. 24558
        rule: Primary key; each row has a distinct value.
        points to: many rows here → one MATCH row (join MATCH.LEAGUE_ID)
      - NAME (CLOB) · league display name
        observed: 11 rows, 0% empty, 11 distinct, range Belgium Jupiler League .. Switzerland Super League
        rule: Format is country followed by league name; values are unique across rows.
    joins:
      - target_table: Match
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.MATCH ON EUROPEAN_FOOTBALL_2.LEAGUE.ID = EUROPEAN_FOOTBALL_2.MATCH.LEAGUE_ID"
        cardinality: many_to_one
      - target_table: Country
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.COUNTRY ON EUROPEAN_FOOTBALL_2.LEAGUE.COUNTRY_ID = EUROPEAN_FOOTBALL_2.COUNTRY.ID"
        cardinality: many_to_one
    measures:
      - id: league_count
        expr: "COUNT(ID)"
        synonyms: [number of leagues, total leagues, league total]
        desc: "Number of league records in the table."
      - id: distinct_country_count
        expr: "COUNT(DISTINCT COUNTRY_ID)"
        synonyms: [country count, number of countries, countries covered]
        desc: "Number of distinct countries represented by the leagues."
      - id: max_league_id
        expr: "MAX(ID)"
        synonyms: [highest league ID, latest league key]
        desc: "Highest surrogate ID value among the league records."
  - table_name: Match
    name: "European Football Match Results"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - AWAY_PLAYER_1 (NUMBER) · Away player 1 API ID
        observed: 25,979 rows, 4.7% empty, 926 distinct, range 2796 .. 698273
        rule: Player identifier; slot 1 appears to be the goalkeeper.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_10 (NUMBER) · Away player 10 API ID
        observed: 25,979 rows, 5.5% empty, 3,891 distinct, range 2770 .. 722766
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_11 (NUMBER) · Away player 11 API ID
        observed: 25,979 rows, 6% empty, 3,040 distinct, range 2802 .. 726956
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_2 (NUMBER) · Away player 2 API ID
        observed: 25,979 rows, 4.9% empty, 2,504 distinct, range 2790 .. 748432
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_3 (NUMBER) · Away player 3 API ID
        observed: 25,979 rows, 5% empty, 2,470 distinct, range 2752 .. 705484
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_4 (NUMBER) · Away player 4 API ID
        observed: 25,979 rows, 5.1% empty, 2,657 distinct, range 2752 .. 728414
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_5 (NUMBER) · Away player 5 API ID
        observed: 25,979 rows, 5.1% empty, 2,884 distinct, range 2790 .. 746419
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_6 (NUMBER) · Away player 6 API ID
        observed: 25,979 rows, 5.1% empty, 3,930 distinct, range 2625 .. 722766
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_7 (NUMBER) · Away player 7 API ID
        observed: 25,979 rows, 4.8% empty, 3,620 distinct, range 2625 .. 750435
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_8 (NUMBER) · Away player 8 API ID
        observed: 25,979 rows, 5.2% empty, 4,249 distinct, range 2625 .. 717248
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_9 (NUMBER) · Away player 9 API ID
        observed: 25,979 rows, 5.1% empty, 4,319 distinct, range 2625 .. 722766
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - AWAY_PLAYER_X1 (NUMBER) · Away player 1 grid slot
        observed: 25,979 rows, 7.1% empty, 3 distinct, range 1 .. 6
        values: '1' (24,144) = Goalkeeper's lateral grid slot; '2' (2) = Lateral grid slot within player's row; '6' (1) = Lateral grid slot within player's row
        rule: Goalkeeper's lateral grid slot is 1 for almost all rows.
      - AWAY_PLAYER_X10 (NUMBER) · Away player 10 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - AWAY_PLAYER_X11 (NUMBER) · Away player 11 grid slot
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 3 .. 8
        values: '5' (10,043) = Lateral grid slot within player's row; '6' (9,322) = Lateral grid slot within player's row; '7' (4,664) = Lateral grid slot within player's row; '4' (61) = Lateral grid slot within player's row; '3' (49) = Lateral grid slot within player's row; '8' (1) = Lateral grid slot within player's row
        rule: Lateral grid slot within the player's row; values 3 to 8.
      - AWAY_PLAYER_X2 (NUMBER) · Away player 2 grid slot
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 1 .. 8
        rule: Lateral grid slot within the player's row; values 1 to 8.
      - AWAY_PLAYER_X3 (NUMBER) · Away player 3 grid slot
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 2 .. 9
        rule: Lateral grid slot within the player's row; values 2 to 9.
      - AWAY_PLAYER_X4 (NUMBER) · Away player 4 grid slot
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 1 .. 8
        rule: Lateral grid slot within the player's row; values 1 to 8.
      - AWAY_PLAYER_X5 (NUMBER) · Away player 5 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - AWAY_PLAYER_X6 (NUMBER) · Away player 6 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - AWAY_PLAYER_X7 (NUMBER) · Away player 7 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - AWAY_PLAYER_X8 (NUMBER) · Away player 8 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - AWAY_PLAYER_X9 (NUMBER) · Away player 9 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - AWAY_PLAYER_Y1 (NUMBER) · Away player 1 depth row
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 1 .. 3
        values: '1' (24,144) = Goalkeeper depth row; '3' (3) = Defensive line depth row
        rule: Code 1 denotes goalkeeper row; 3 is rare.
      - AWAY_PLAYER_Y10 (NUMBER) · Away player 10 depth row
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 6 .. 11
        values: '10' (13,145) = Attacking line depth row, close to opponent goal; '8' (7,173) = Advanced midfield depth row; '7' (1,575) = Midfield depth row; '9' (1,518) = Attacking-midfield depth row; '11' (655) = Front-most attacking depth row; '6' (80) = Midfield depth row, deeper
        rule: Depth row code; 6 to 11 range, 10 is the most common attacking row.
      - AWAY_PLAYER_Y11 (NUMBER) · Away player 11 depth row
        observed: 25,979 rows, 7.1% empty, 4 distinct, range 7 .. 11
        values: '10' (13,145) = Attacking line depth row, close to opponent goal; '11' (10,993) = Front-most attacking depth row; '8' (1) = Advanced midfield depth row; '7' (1) = Midfield depth row
        rule: Depth row code; 10 and 11 are attacking rows, higher numbers are further forward.
      - AWAY_PLAYER_Y2 (NUMBER) · Away player 2 depth row
        observed: 25,979 rows, 7.1% empty, 1 distinct, range 3 .. 3
        values: '3' (24,147) = Common depth row for away player slot
        rule: Constant code 3 in every populated row; empty means no player.
      - AWAY_PLAYER_Y3 (NUMBER) · Away player 3 depth row
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 3 .. 7
        values: '3' (24,146) = Defensive line depth row; '7' (1) = Midfield depth row
        rule: Depth row code; 3 is defensive line for almost all rows.
      - AWAY_PLAYER_Y4 (NUMBER) · Away player 4 depth row
        observed: 25,979 rows, 7.1% empty, 3 distinct, range 3 .. 7
        values: '3' (24,145) = Defensive line depth row; '5' (1) = Deep midfield depth row; '7' (1) = Midfield depth row
        rule: Depth row code; 3 is defensive line for almost all rows.
      - AWAY_PLAYER_Y5 (NUMBER) · Away player 5 depth row
        observed: 25,979 rows, 7.1% empty, 5 distinct, range 3 .. 9
        values: '3' (22,645) = Defensive line depth row; '7' (1,448) = Midfield depth row; '5' (38) = Deep midfield depth row; '6' (15) = Midfield depth row, deeper; '9' (1) = Attacking-midfield depth row
        rule: Depth row code; 3 is defensive line, 7 is midfield, most rows are 3.
      - AWAY_PLAYER_Y6 (NUMBER) · Away player 6 depth row
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        rule: Depth row code; 3 to 10 range, higher values are further forward.
      - AWAY_PLAYER_Y7 (NUMBER) · Away player 7 depth row
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        rule: Depth row code; 3 to 10 range, higher values are further forward.
      - AWAY_PLAYER_Y8 (NUMBER) · Away player 8 depth row
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        rule: Depth row code; 3 to 10 range, higher values are further forward.
      - AWAY_PLAYER_Y9 (NUMBER) · Away player 9 depth row
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 5 .. 11
        rule: Depth row code; 5 to 11 range, higher values are further forward.
      - AWAY_TEAM_API_ID (NUMBER) · Away team API ID
        observed: 25,979 rows, 0% empty, 299 distinct, range 1601 .. 274581
        rule: Team identifier; joins to team reference data.
        points to: many rows here → one TEAM row (join TEAM.TEAM_API_ID)
      - AWAY_TEAM_GOAL (NUMBER) · Away team goals scored
        observed: 25,979 rows, 0% empty, 10 distinct, range 0 .. 9
        rule: Final goal count; 0 means no goals scored, not missing.
      - B365A (BINARY_DOUBLE) · Bet365 away win odds
        observed: 25,979 rows, 13% empty, 115 distinct, range 1.08 .. 51
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - B365D (BINARY_DOUBLE) · Bet365 draw odds
        observed: 25,979 rows, 13% empty, 72 distinct, range 1.4 .. 17
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - B365H (BINARY_DOUBLE) · Bet365 home win odds
        observed: 25,979 rows, 13% empty, 121 distinct, range 1.04 .. 26
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - BSA (BINARY_DOUBLE) · Blue Square away win odds
        observed: 25,979 rows, 45.5% empty, 96 distinct, range 1.12 .. 34
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - BSD (BINARY_DOUBLE) · Blue Square draw odds
        observed: 25,979 rows, 45.5% empty, 59 distinct, range 1.33 .. 13
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - BSH (BINARY_DOUBLE) · Blue Square home win odds
        observed: 25,979 rows, 45.5% empty, 101 distinct, range 1.04 .. 17
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - BWA (BINARY_DOUBLE) · Bwin away win odds
        observed: 25,979 rows, 13.1% empty, 261 distinct, range 1.1 .. 51
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - BWD (BINARY_DOUBLE) · Bwin draw odds
        observed: 25,979 rows, 13.1% empty, 133 distinct, range 1.65 .. 19.5
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - BWH (BINARY_DOUBLE) · Bwin home win odds
        observed: 25,979 rows, 13.1% empty, 237 distinct, range 1.03 .. 34
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - CARD (CLOB) · Card event XML
        observed: 25,979 rows, 45.3% empty, 13,777 distinct, range <card /> .. <card><value><comment>y</comment><stats><ycards>1</ycards></...
        rule: XML fragment of card events; parse with XML functions, not plain text matching.
      - CORNER (CLOB) · Corner event XML
        observed: 25,979 rows, 45.3% empty, 8,465 distinct, range <corner /> .. <corner><value><stats><corners>1</corners></stats><event_inc...
        rule: XML fragment of corner stats; parse with XML functions, not plain text matching.
      - COUNTRY_ID (NUMBER) · Country identifier
        observed: 25,979 rows, 0% empty, 11 distinct, range 1 .. 24558
        rule: Same range and 11 distinct values as LEAGUE_ID; appears to duplicate it.
        points to: many rows here → one COUNTRY row (join COUNTRY.ID)
      - cross (CLOB) · Cross event XML
        observed: 25,979 rows, 45.3% empty, 8,466 distinct, range <cross /> .. <cross><value><stats><crosses>1</crosses></stats><event_inci...
        rule: XML fragment of cross stats; parse with XML functions, not plain text matching.
      - date (CLOB) · Match date and time
        observed: 25,979 rows, 0% empty, 1,694 distinct, range 2008-07-18 00:00:00 .. 2016-05-25 00:00:00, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text in YYYY-MM-DD hh:mm:ss; convert before date arithmetic.
      - FOULCOMMIT (CLOB) · Foul commit event XML
        observed: 25,979 rows, 45.3% empty, 8,466 distinct, range <foulcommit /> .. <foulcommit><value><stats><foulscommitted>1</foulscommitted>...
        rule: XML fragment of foul stats; parse with XML functions, not plain text matching.
      - GBA (BINARY_DOUBLE) · Gamebookers away win odds
        observed: 25,979 rows, 45.5% empty, 172 distinct, range 1.12 .. 34
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - GBD (BINARY_DOUBLE) · Gamebookers draw odds
        observed: 25,979 rows, 45.5% empty, 84 distinct, range 1.45 .. 11
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - GBH (BINARY_DOUBLE) · Gamebookers home win odds
        observed: 25,979 rows, 45.5% empty, 159 distinct, range 1.05 .. 21
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - GOAL (CLOB) · Goal event XML
        observed: 25,979 rows, 45.3% empty, 13,225 distinct, range <goal /> .. <goal><value><comment>rp</comment><event_incident_typefk>486...
        rule: XML fragment of goal events; parse with XML functions, not plain text matching.
      - HOME_PLAYER_1 (NUMBER) · Home player 1 API ID
        observed: 25,979 rows, 4.7% empty, 906 distinct, range 2984 .. 698273
        rule: Player identifier; slot 1 appears to be the goalkeeper.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_10 (NUMBER) · Home player 10 API ID
        observed: 25,979 rows, 5.5% empty, 3,642 distinct, range 2625 .. 742405
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_11 (NUMBER) · Home player 11 API ID
        observed: 25,979 rows, 6% empty, 2,890 distinct, range 2802 .. 726956
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_2 (NUMBER) · Home player 2 API ID
        observed: 25,979 rows, 5.1% empty, 2,414 distinct, range 2802 .. 748432
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_3 (NUMBER) · Home player 3 API ID
        observed: 25,979 rows, 4.9% empty, 2,375 distinct, range 2752 .. 705484
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_4 (NUMBER) · Home player 4 API ID
        observed: 25,979 rows, 5.1% empty, 2,606 distinct, range 2752 .. 723037
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_5 (NUMBER) · Home player 5 API ID
        observed: 25,979 rows, 5.1% empty, 2,769 distinct, range 2752 .. 733787
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_6 (NUMBER) · Home player 6 API ID
        observed: 25,979 rows, 5.1% empty, 3,798 distinct, range 2625 .. 750584
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_7 (NUMBER) · Home player 7 API ID
        observed: 25,979 rows, 4.7% empty, 3,422 distinct, range 2625 .. 692984
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_8 (NUMBER) · Home player 8 API ID
        observed: 25,979 rows, 5% empty, 4,076 distinct, range 2625 .. 693171
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_9 (NUMBER) · Home player 9 API ID
        observed: 25,979 rows, 4.9% empty, 4,114 distinct, range 2625 .. 730065
        rule: Player identifier; empty means no player in this slot.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - HOME_PLAYER_X1 (NUMBER) · Home player 1 forward-back line
        observed: 25,979 rows, 7% empty, 3 distinct, range 0 .. 2
        values: '1' (24,146) = Forward-back grid line for home player 1, likely goalkeeper; '0' (11) = No forward-back position recorded for this player; '2' (1) = Unusual forward-back grid line for home player 1
        rule: Forward-back grid line; 1 appears to be goalkeeper, 0 means no position recorded.
      - HOME_PLAYER_X10 (NUMBER) · Home player 10 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - HOME_PLAYER_X11 (NUMBER) · Home player 11 grid slot
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 1 .. 7
        values: '6' (9,796) = Lateral grid slot within player's row; '5' (9,571) = Lateral grid slot within player's row; '7' (4,654) = Lateral grid slot within player's row; '4' (65) = Lateral grid slot within player's row; '3' (59) = Lateral grid slot within player's row; '1' (2) = Lateral grid slot within player's row
        rule: Lateral grid slot within the player's row; values 1 to 7.
      - HOME_PLAYER_X2 (NUMBER) · Home player 2 grid slot
        observed: 25,979 rows, 7% empty, 9 distinct, range 0 .. 8
        rule: Lateral grid slot within the player's row; 0 means no position recorded.
      - HOME_PLAYER_X3 (NUMBER) · Home player 3 grid slot
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 1 .. 8
        rule: Lateral grid slot within the player's row; values 1 to 8.
      - HOME_PLAYER_X4 (NUMBER) · Home player 4 grid slot
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 2 .. 8
        rule: Lateral grid slot within the player's row; values 2 to 8.
      - HOME_PLAYER_X5 (NUMBER) · Home player 5 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - HOME_PLAYER_X6 (NUMBER) · Home player 6 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - HOME_PLAYER_X7 (NUMBER) · Home player 7 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - HOME_PLAYER_X8 (NUMBER) · Home player 8 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - HOME_PLAYER_X9 (NUMBER) · Home player 9 grid slot
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        rule: Lateral grid slot within the player's row; values 1 to 9.
      - HOME_PLAYER_Y1 (NUMBER) · Home player 1 lane position
        observed: 25,979 rows, 7% empty, 3 distinct, range 0 .. 3
        values: '1' (24,146) = Sideways lane position for home player 1, likely goalkeeper; '0' (11) = No lane position recorded for this player; '3' (1) = Unusual sideways lane position for home player 1
        rule: Sideways lane code; 1 appears to be goalkeeper; 0 means no position recorded.
      - HOME_PLAYER_Y10 (NUMBER) · Home player 10 depth row
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 11
        rule: Depth row code; 3 to 11 range, higher values are further forward.
      - HOME_PLAYER_Y11 (NUMBER) · Home player 11 depth row
        observed: 25,979 rows, 7.1% empty, 4 distinct, range 1 .. 11
        values: '10' (13,567) = Attacking line depth row, close to opponent goal; '11' (10,577) = Front-most attacking depth row; '1' (2) = Goalkeeper depth row; '3' (1) = Defensive line depth row
        rule: Depth row code; 10 and 11 are attacking rows, 1 appears to be goalkeeper.
      - HOME_PLAYER_Y2 (NUMBER) · Home player 2 lane position
        observed: 25,979 rows, 7% empty, 2 distinct, range 0 .. 3
        values: '3' (24,147) = Sideways lane position for home player 2 (most entries); '0' (11) = No lane position recorded for this player
        rule: Sideways lane code; 0 means no lane position recorded, not a real lane.
      - HOME_PLAYER_Y3 (NUMBER) · Home player 3 depth row
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 3 .. 5
        values: '3' (24,146) = Defensive line depth row; '5' (1) = Deep midfield depth row
        rule: Depth row code; 3 is defensive line for almost all rows.
      - HOME_PLAYER_Y4 (NUMBER) · Home player 4 depth row
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 3 .. 5
        values: '3' (24,142) = Defensive line depth row; '5' (5) = Deep midfield depth row
        rule: Depth row code; 3 is defensive line for most rows.
      - HOME_PLAYER_Y5 (NUMBER) · Home player 5 depth row
        observed: 25,979 rows, 7.1% empty, 5 distinct, range 3 .. 8
        values: '3' (22,691) = Defensive line depth row; '7' (1,403) = Midfield depth row; '5' (45) = Deep midfield depth row; '6' (7) = Midfield depth row, deeper; '8' (1) = Advanced midfield depth row
        rule: Depth row code; 3 is defensive line for most rows.
      - HOME_PLAYER_Y6 (NUMBER) · Home player 6 depth row
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 3 .. 9
        values: '7' (14,027) = Midfield depth row; '6' (7,967) = Midfield depth row, deeper; '5' (1,793) = Deep midfield depth row; '3' (288) = Defensive line depth row; '8' (69) = Advanced midfield depth row; '9' (3) = Attacking-midfield depth row
        rule: Depth row code; 7 is midfield, 6 is deeper midfield, 3 is defensive line.
      - HOME_PLAYER_Y7 (NUMBER) · Home player 7 depth row
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 3 .. 9
        values: '7' (15,634) = Midfield depth row; '6' (7,016) = Midfield depth row, deeper; '5' (795) = Deep midfield depth row; '8' (694) = Advanced midfield depth row; '9' (5) = Attacking-midfield depth row; '3' (3) = Defensive line depth row
        rule: Depth row code; 7 is midfield, 6 is deeper midfield, 3 is defensive line.
      - HOME_PLAYER_Y8 (NUMBER) · Home player 8 depth row
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        rule: Depth row code; 3 to 10 range, higher values are further forward.
      - HOME_PLAYER_Y9 (NUMBER) · Home player 9 depth row
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 1 .. 10
        values: '7' (10,024) = Midfield depth row; '8' (8,041) = Advanced midfield depth row; '10' (4,772) = Attacking line depth row, close to opponent goal; '9' (1,247) = Attacking-midfield depth row; '6' (62) = Midfield depth row, deeper; '1' (1) = Goalkeeper depth row
        rule: Depth row code; 7 and 8 are midfield rows, 10 is attacking, 1 appears to be goalkeeper.
      - HOME_TEAM_API_ID (NUMBER) · Home team API ID
        observed: 25,979 rows, 0% empty, 299 distinct, range 1601 .. 274581
        rule: Team identifier; joins to team reference data.
        points to: many rows here → one TEAM row (join TEAM.TEAM_API_ID)
      - HOME_TEAM_GOAL (NUMBER) · Home team goals scored
        observed: 25,979 rows, 0% empty, 11 distinct, range 0 .. 10
        rule: Final goal count; 0 means no goals scored, not missing.
      - ID (NUMBER) · Row identifier
        observed: 25,979 rows, 0% empty, 25,979 distinct, range 1 .. 25979
      - IWA (BINARY_DOUBLE) · Interwetten away win odds
        observed: 25,979 rows, 13.3% empty, 159 distinct, range 1.1 .. 25
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - IWD (BINARY_DOUBLE) · Interwetten draw odds
        observed: 25,979 rows, 13.3% empty, 73 distinct, range 1.5 .. 11
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - IWH (BINARY_DOUBLE) · Interwetten home win odds
        observed: 25,979 rows, 13.3% empty, 147 distinct, range 1.03 .. 20
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - LBA (BINARY_DOUBLE) · Ladbrokes away win odds
        observed: 25,979 rows, 13.2% empty, 128 distinct, range 1.1 .. 51
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - LBD (BINARY_DOUBLE) · Ladbrokes draw odds
        observed: 25,979 rows, 13.2% empty, 72 distinct, range 1.4 .. 19
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - LBH (BINARY_DOUBLE) · Ladbrokes home win odds
        observed: 25,979 rows, 13.2% empty, 129 distinct, range 1.04 .. 26
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - LEAGUE_ID (NUMBER) · League identifier
        observed: 25,979 rows, 0% empty, 11 distinct, range 1 .. 24558
        rule: Same range and 11 distinct values as COUNTRY_ID; appears to duplicate it.
        points to: many rows here → one LEAGUE row (join LEAGUE.ID)
      - MATCH_API_ID (NUMBER) · Match API identifier
        observed: 25,979 rows, 0% empty, 25,979 distinct, range 483129 .. 2216672
      - POSSESSION (CLOB) · Possession event XML [unit: %]
        observed: 25,979 rows, 45.3% empty, 8,420 distinct, range <possession /> .. <possession><value><comment>92</comment><stats><homepos>92</..., unit %
        rule: XML fragment of possession stats; parse with XML functions, not plain text matching.
      - PSA (BINARY_DOUBLE) · Pinnacle away win odds
        observed: 25,979 rows, 57% empty, 1,475 distinct, range 1.09 .. 47.5
        rule: Decimal odds; higher value means less likely outcome. Empty for over half of matches.
      - PSD (BINARY_DOUBLE) · Pinnacle draw odds
        observed: 25,979 rows, 57% empty, 665 distinct, range 2.2 .. 29
        rule: Decimal odds; higher value means less likely outcome. Empty for over half of matches.
      - PSH (BINARY_DOUBLE) · Pinnacle home win odds
        observed: 25,979 rows, 57% empty, 948 distinct, range 1.04 .. 36
        rule: Decimal odds; higher value means less likely outcome. Empty for over half of matches.
      - SEASON (CLOB) · Season label
        observed: 25,979 rows, 0% empty, 8 distinct, range 2008/2009 .. 2015/2016
        values: '2008/2009' (3,326) = Football season running August 2008 to May 2009; '2015/2016' (3,326) = Football season running August 2015 to May 2016; '2014/2015' (3,325) = Football season running August 2014 to May 2015; '2010/2011' (3,260) = Football season running August 2010 to May 2011; '2012/2013' (3,260) = Football season running August 2012 to May 2013; '2009/2010' (3,230) = Football season running August 2009 to May 2010; '2011/2012' (3,220) = Football season running August 2011 to May 2012; '2013/2014' (3,032) = Football season running August 2013 to May 2014
        rule: Text label formatted YYYY/YYYY; filter with exact string match.
      - SHOTOFF (CLOB) · Shot off target event XML
        observed: 25,979 rows, 45.3% empty, 8,464 distinct, range <shotoff /> .. <shotoff><value><stats><shotoff>1</shotoff></stats><event_in...
        rule: XML fragment of shot-off stats; parse with XML functions, not plain text matching.
      - SHOTON (CLOB) · Shot on target event XML
        observed: 25,979 rows, 45.3% empty, 8,464 distinct, range <shoton /> .. <shoton><value><stats><shoton>1</shoton></stats><event_incid...
        rule: XML fragment of shot-on stats; parse with XML functions, not plain text matching.
      - SJA (BINARY_DOUBLE) · Stan James away win odds
        observed: 25,979 rows, 34.2% empty, 132 distinct, range 1.1 .. 41
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - SJD (BINARY_DOUBLE) · Stan James draw odds
        observed: 25,979 rows, 34.2% empty, 79 distinct, range 1.4 .. 15
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - SJH (BINARY_DOUBLE) · Stan James home win odds
        observed: 25,979 rows, 34.2% empty, 137 distinct, range 1.04 .. 23
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - STAGE (NUMBER) · Round number within season
        observed: 25,979 rows, 0% empty, 38 distinct, range 1 .. 38
        rule: Ranges 1 to 38, matching league round count; not a stage name.
      - VCA (BINARY_DOUBLE) · VC Bet away win odds
        observed: 25,979 rows, 13.1% empty, 151 distinct, range 1.08 .. 67
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - VCD (BINARY_DOUBLE) · VC Bet draw odds
        observed: 25,979 rows, 13.1% empty, 82 distinct, range 1.62 .. 26
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - VCH (BINARY_DOUBLE) · VC Bet home win odds
        observed: 25,979 rows, 13.1% empty, 160 distinct, range 1.03 .. 36
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - WHA (BINARY_DOUBLE) · William Hill away win odds
        observed: 25,979 rows, 13.1% empty, 136 distinct, range 1.08 .. 51
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - WHD (BINARY_DOUBLE) · William Hill draw odds
        observed: 25,979 rows, 13.1% empty, 78 distinct, range 1.02 .. 17
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
      - WHH (BINARY_DOUBLE) · William Hill home win odds
        observed: 25,979 rows, 13.1% empty, 125 distinct, range 1.02 .. 26
        rule: Decimal odds; higher value means less likely outcome. Empty means no quote from this bookmaker.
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
    measures:
      - id: total_matches
        expr: "COUNT(ID)"
        synonyms: [match count, number of matches, games played]
        desc: "Count of individual matches recorded in the dataset."
      - id: total_goals
        expr: "SUM(HOME_TEAM_GOAL + AWAY_TEAM_GOAL)"
        synonyms: [goals scored, total goals scored, combined goals]
        desc: "Sum of goals scored by both home and away teams across all matches."
      - id: home_goals
        expr: "SUM(HOME_TEAM_GOAL)"
        synonyms: [home team goals, goals scored at home]
        desc: "Sum of goals scored by home teams."
      - id: away_goals
        expr: "SUM(AWAY_TEAM_GOAL)"
        synonyms: [away team goals, goals scored away]
        desc: "Sum of goals scored by away teams."
      - id: avg_home_goals
        expr: "AVG(HOME_TEAM_GOAL)"
        synonyms: [home goals per match, average home team goals]
        desc: "Mean goals scored by the home team per match."
      - id: avg_away_goals
        expr: "AVG(AWAY_TEAM_GOAL)"
        synonyms: [away goals per match, average away team goals]
        desc: "Mean goals scored by the away team per match."
      - id: avg_goals_per_match
        expr: "CAST(SUM(HOME_TEAM_GOAL + AWAY_TEAM_GOAL) AS REAL) / NULLIF(COUNT(ID), 0)"
        synonyms: [goals per game, average total goals, scoring rate]
        desc: "Combined goals divided by number of matches."
      - id: home_win_count
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [home victories, home team wins]
        desc: "Number of matches where the home team scored more goals than the away team."
      - id: away_win_count
        expr: "SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [away victories, away team wins]
        desc: "Number of matches where the away team scored more goals than the home team."
      - id: draw_count
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [tied matches, level games]
        desc: "Number of matches ending with equal goals for both teams."
      - id: home_win_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(ID), 0)"
        synonyms: [home win percentage, home winning share, home advantage rate]
        desc: "Share of matches won by the home team."
      - id: away_win_rate
        expr: "CAST(SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(ID), 0)"
        synonyms: [away win percentage, away winning share]
        desc: "Share of matches won by the away team."
      - id: draw_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(ID), 0)"
        synonyms: [draw percentage, tie rate]
        desc: "Share of matches ending in a draw."
      - id: avg_home_goal_difference
        expr: "AVG(HOME_TEAM_GOAL - AWAY_TEAM_GOAL)"
        synonyms: [home goal differential, average goal margin home, net home goals]
        desc: "Mean of home goals minus away goals per match; positive values indicate home-side scoring advantage."
      - id: avg_absolute_goal_margin
        expr: "AVG(ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL))"
        synonyms: [average winning margin, competitiveness margin, mean goal gap]
        desc: "Mean absolute difference in goals between the two teams, regardless of winner."
      - id: home_clean_sheet_rate
        expr: "CAST(SUM(CASE WHEN AWAY_TEAM_GOAL = 0 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(ID), 0)"
        synonyms: [home shutout rate, home defensive record]
        desc: "Share of matches in which the home team conceded no goals."
      - id: away_clean_sheet_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL = 0 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(ID), 0)"
        synonyms: [away shutout rate, away defensive record]
        desc: "Share of matches in which the away team conceded no goals."
      - id: over_2_5_goals_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL > 2 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(ID), 0)"
        synonyms: [over 2.5 rate, high scoring match rate]
        desc: "Share of matches with more than 2.5 total goals (three or more)."
      - id: both_teams_scored_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL > 0 AND AWAY_TEAM_GOAL > 0 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(ID), 0)"
        synonyms: [BTTS rate, goal both ways rate]
        desc: "Share of matches in which both teams scored at least one goal."
      - id: avg_b365_home_odds
        expr: "AVG(B365H)"
        synonyms: [average home decimal odds, Bet365 home price]
        desc: "Mean Bet365 decimal odds for a home win."
      - id: avg_implied_home_win_probability
        expr: "AVG(CAST(1 AS REAL) / NULLIF(B365H, 0))"
        synonyms: [market home probability, implied home chance]
        desc: "Mean market-implied probability of a home win derived from Bet365 home decimal odds (before overround removal)."
      - id: matches_with_betting_odds
        expr: "COUNT(B365H)"
        synonyms: [priced matches, matches with Bet365 odds]
        desc: "Count of matches that have a Bet365 home odds value recorded."
      - id: matches_with_lineups
        expr: "SUM(CASE WHEN NOT HOME_PLAYER_1 IS NULL AND NOT AWAY_PLAYER_1 IS NULL THEN 1 ELSE 0 END)"
        synonyms: [matches with team sheets, lineup coverage count]
        desc: "Count of matches with both home and away starting player identifiers recorded."
      - id: matches_with_event_data
        expr: "SUM(CASE WHEN NOT POSSESSION IS NULL THEN 1 ELSE 0 END)"
        synonyms: [event coverage, matches with match stats]
        desc: "Count of matches that have in-match event statistics (possession XML) recorded."
      - id: distinct_home_teams
        expr: "COUNT(DISTINCT HOME_TEAM_API_ID)"
        synonyms: [home club count, unique home clubs]
        desc: "Number of unique teams appearing as the home side."
      - id: distinct_away_teams
        expr: "COUNT(DISTINCT AWAY_TEAM_API_ID)"
        synonyms: [away club count, unique away clubs]
        desc: "Number of unique teams appearing as the away side."
  - table_name: Player
    name: "European Football Player Profiles"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - BIRTHDAY (CLOB) · player date of birth
        observed: 11,060 rows, 0% empty, 5,762 distinct
        rule: Stored as CLOB, so parse or cast to a date before deriving age or sorting by date.
      - HEIGHT (NUMBER) · player standing height [unit: cm]
        observed: 11,060 rows, 0% empty, 20 distinct, range 157.48 .. 208.28, unit cm
        values: '182.88' (1,954) = Player height of 182.88 cm, i.e. 72 inches; '177.8' (1,489) = Player height of 177.8 cm, i.e. 70 inches; '180.34' (1,388) = Player height of 180.34 cm, i.e. 71 inches; '187.96' (1,305) = Player height of 187.96 cm, i.e. 74 inches; '185.42' (1,278) = Player height of 185.42 cm, i.e. 73 inches; '175.26' (1,188) = Player height of 175.26 cm, i.e. 69 inches; '190.5' (652) = Player height of 190.5 cm, i.e. 75 inches; '172.72' (530) = Player height of 172.72 cm, i.e. 68 inches; '193.04' (470) = Player height of 193.04 cm, i.e. 76 inches; '170.18' (403) = Player height of 170.18 cm, i.e. 67 inches; '195.58' (129) = Player height of 195.58 cm, i.e. 77 inches; '167.64' (118) = Player height of 167.64 cm, i.e. 66 inches; '165.1' (62) = Player height of 165.1 cm, i.e. 65 inches; '198.12' (60) = Player height of 198.12 cm, i.e. 78 inches; '203.2' (12) = Player height of 203.2 cm, i.e. 80 inches; '200.66' (9) = Player height of 200.66 cm, i.e. 79 inches; '162.56' (9) = Player height of 162.56 cm, i.e. 64 inches; '160.02' (2) = Player height of 160.02 cm, i.e. 63 inches; '157.48' (1) = Player height of 157.48 cm, i.e. 62 inches; '208.28' (1) = Player height of 208.28 cm, i.e. 82 inches
        rule: Stored in centimeters; values match whole-inch conversions (182.88 cm = 72 in).
      - ID (NUMBER) · internal table row identifier
        observed: 11,060 rows, 0% empty, 11,060 distinct, range 1 .. 11075
        rule: Maximum 11075 exceeds 11,060 rows, so the sequence has gaps.
      - PLAYER_API_ID (NUMBER) · primary API player identifier
        observed: 11,060 rows, 0% empty, 11,060 distinct, range 2625 .. 750584
        rule: Separate ID space from PLAYER_FIFA_API_ID; the two values should not be treated as equal.
        points to: many rows here → one PLAYER_ATTRIBUTES row (join PLAYER_ATTRIBUTES.PLAYER_API_ID); many rows here → one MATCH row (join MATCH.HOME_PLAYER_1); many rows here → one MATCH row (join MATCH.HOME_PLAYER_2); many rows here → one MATCH row (join MATCH.HOME_PLAYER_3); many rows here → one MATCH row (join MATCH.HOME_PLAYER_4); many rows here → one MATCH row (join MATCH.HOME_PLAYER_5); many rows here → one MATCH row (join MATCH.HOME_PLAYER_6); many rows here → one MATCH row (join MATCH.HOME_PLAYER_7); many rows here → one MATCH row (join MATCH.HOME_PLAYER_8); many rows here → one MATCH row (join MATCH.HOME_PLAYER_9); many rows here → one MATCH row (join MATCH.HOME_PLAYER_10); many rows here → one MATCH row (join MATCH.HOME_PLAYER_11); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_1); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_2); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_3); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_4); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_5); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_6); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_7); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_8); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_9); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_10); many rows here → one MATCH row (join MATCH.AWAY_PLAYER_11)
      - PLAYER_FIFA_API_ID (NUMBER) · FIFA API player identifier
        observed: 11,060 rows, 0% empty, 11,060 distinct, range 2 .. 234141
        points to: many rows here → one PLAYER_ATTRIBUTES row (join PLAYER_ATTRIBUTES.PLAYER_FIFA_API_ID)
      - PLAYER_NAME (CLOB) · player full name
        observed: 11,060 rows, 0% empty, 10,848 distinct
        rule: Not unique: 10,848 distinct names across 11,060 rows, so do not key or join on name.
      - WEIGHT (NUMBER) · player body weight [unit: lbs]
        observed: 11,060 rows, 0% empty, 50 distinct, range 117 .. 243, unit lbs
        rule: Values are in pounds (lbs), not kilograms; compare only against other lbs values.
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
    measures:
      - id: WEIGHT
        expr: "AVG(WEIGHT)"
        synonyms: [body weight, player weight, mass]
        desc: "The player's body weight, typically recorded in pounds in the source data."
      - id: HEIGHT
        expr: "AVG(HEIGHT)"
        synonyms: [player height, stature, body height]
        desc: "The player's standing height, typically recorded in centimeters in the source data."
      - id: total_players
        expr: "COUNT(*)"
        synonyms: [player count, number of players, squad size]
        desc: "Count of player profile records."
      - id: distinct_players
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [unique players, unique player count]
        desc: "Count of unique players based on the primary API identifier."
      - id: average_weight_lbs
        expr: "AVG(WEIGHT)"
        synonyms: [mean weight, avg weight lbs, average body weight]
        desc: "Mean body weight of players in pounds."
      - id: average_weight_kg
        expr: "AVG(WEIGHT * 0.45359237)"
        synonyms: [mean weight kg, avg weight kilograms]
        desc: "Mean body weight of players converted from pounds to kilograms."
      - id: min_weight_lbs
        expr: "MIN(WEIGHT)"
        synonyms: [lightest player weight, lowest weight]
        desc: "Lowest recorded player body weight in pounds."
      - id: max_weight_lbs
        expr: "MAX(WEIGHT)"
        synonyms: [heaviest player weight, highest weight]
        desc: "Highest recorded player body weight in pounds."
      - id: average_height_cm
        expr: "AVG(HEIGHT)"
        synonyms: [mean height, avg height cm, average stature]
        desc: "Mean standing height of players in centimeters."
      - id: average_height_inches
        expr: "AVG(CAST(HEIGHT AS REAL) / 2.54)"
        synonyms: [mean height inches, avg height in]
        desc: "Mean standing height of players converted from centimeters to inches."
      - id: min_height_cm
        expr: "MIN(HEIGHT)"
        synonyms: [shortest player height, lowest height]
        desc: "Shortest recorded player height in centimeters."
      - id: max_height_cm
        expr: "MAX(HEIGHT)"
        synonyms: [tallest player height, highest height]
        desc: "Tallest recorded player height in centimeters."
      - id: share_players_190cm_plus
        expr: "CAST(SUM(CASE WHEN HEIGHT >= 190.5 THEN 1 ELSE 0 END) * 1.0 AS REAL) / COUNT(*)"
        synonyms: [tall player share, percent of tall players, tall player ratio]
        desc: "Proportion of player records with height of 190.5 cm (75 inches) or more."
      - id: average_bmi
        expr: "AVG(CAST((WEIGHT * 0.45359237) AS REAL) / ((CAST(HEIGHT AS REAL) / 100) * (CAST(HEIGHT AS REAL) / 100)))"
        synonyms: [mean BMI, avg body mass index]
        desc: "Mean body mass index computed as weight in kg divided by height in meters squared."
  - table_name: Player_Attributes
    name: "Football Player Performance Attributes"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ACCELERATION (NUMBER) · acceleration rating
        observed: 183,978 rows, 0.5% empty, 86 distinct, range 10 .. 97
        rule: Observed range 10-97; higher = better.
      - AGGRESSION (NUMBER) · aggression rating
        observed: 183,978 rows, 0.5% empty, 91 distinct, range 6 .. 97
        rule: Observed range 6-97; higher = better.
      - AGILITY (NUMBER) · agility rating
        observed: 183,978 rows, 1.5% empty, 81 distinct, range 11 .. 96
        rule: Observed range 11-96; higher = better.
      - ATTACKING_WORK_RATE (CLOB) · attacking work rate category
        observed: 183,978 rows, 1.8% empty, 8 distinct, range None .. y
        values: 'medium' (125,070) = Moderate effort on attacking duties; 'high' (42,823) = Intense effort on attacking duties; 'low' (8,569) = Minimal effort on attacking duties; 'None' (3,639) = No attacking work rate recorded; 'norm' (348) = Truncated 'normal' label; likely moderate effort; 'y' (106); 'le' (104); 'stoc' (89)
        rule: 'None' is a recorded text label, not a null; 'norm', 'y', 'le' and 'stoc' look corrupted or truncated.
      - BALANCE (NUMBER) · balance rating
        observed: 183,978 rows, 1.5% empty, 81 distinct, range 12 .. 96
        rule: Observed range 12-96; higher = better.
      - BALL_CONTROL (NUMBER) · ball control rating
        observed: 183,978 rows, 0.5% empty, 93 distinct, range 5 .. 97
        rule: Observed range 5-97; higher = better.
      - CROSSING (NUMBER) · crossing rating
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 1 .. 95
        rule: Observed range 1-95; higher = better.
      - CURVE (NUMBER) · curve rating
        observed: 183,978 rows, 1.5% empty, 92 distinct, range 2 .. 94
        rule: Observed range 2-94; higher = better.
      - date (CLOB) · attribute record capture date
        observed: 183,978 rows, 0% empty, 197 distinct, range 2007-02-22 00:00:00 .. 2016-07-07 00:00:00, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text in YYYY-MM-DD hh:mm:ss; earlier date = older record.
      - DEFENSIVE_WORK_RATE (CLOB) · defensive work rate category
        observed: 183,978 rows, 0.5% empty, 19 distinct, range 0 .. tocky
        values: 'medium' (130,846) = Moderate effort on defensive duties; 'high' (27,041) = Intense effort on defensive duties; 'low' (18,432) = Minimal effort on defensive duties; '_0' (2,394); 'o' (1,550); '1' (441); 'ormal' (348) = Truncated 'normal' label; likely moderate effort; '2' (342); '3' (258); '5' (234); '7' (217); '0' (197); '6' (197); '9' (152); '4' (116); 'es' (106); 'ean' (104); 'tocky' (89); '8' (78)
        rule: Contains corrupted values such as digits, 'o' and '_0'; 'ormal' is a truncated 'normal'.
      - DRIBBLING (NUMBER) · dribbling rating
        observed: 183,978 rows, 0.5% empty, 97 distinct, range 1 .. 97
        rule: Observed range 1-97; higher = better.
      - FINISHING (NUMBER) · finishing rating
        observed: 183,978 rows, 0.5% empty, 97 distinct, range 1 .. 97
        rule: Observed range 1-97; higher = better.
      - FREE_KICK_ACCURACY (NUMBER) · free kick accuracy rating
        observed: 183,978 rows, 0.5% empty, 97 distinct, range 1 .. 97
        rule: Observed range 1-97; higher = better.
      - GK_DIVING (NUMBER) · goalkeeper diving rating
        observed: 183,978 rows, 0.5% empty, 93 distinct, range 1 .. 94
        rule: Observed range 1-94; higher = better.
      - GK_HANDLING (NUMBER) · goalkeeper handling rating
        observed: 183,978 rows, 0.5% empty, 90 distinct, range 1 .. 93
        rule: Observed range 1-93; higher = better.
      - GK_KICKING (NUMBER) · goalkeeper kicking rating
        observed: 183,978 rows, 0.5% empty, 97 distinct, range 1 .. 97
        rule: Observed range 1-97; higher = better.
      - GK_POSITIONING (NUMBER) · goalkeeper positioning rating
        observed: 183,978 rows, 0.5% empty, 94 distinct, range 1 .. 96
        rule: Observed range 1-96; higher = better.
      - GK_REFLEXES (NUMBER) · goalkeeper reflexes rating
        observed: 183,978 rows, 0.5% empty, 92 distinct, range 1 .. 96
        rule: Observed range 1-96; higher = better.
      - HEADING_ACCURACY (NUMBER) · heading accuracy rating
        observed: 183,978 rows, 0.5% empty, 96 distinct, range 1 .. 98
        rule: Observed range 1-98; higher = better.
      - ID (NUMBER) · attribute record primary key
        observed: 183,978 rows, 0% empty, 183,978 distinct, range 1 .. 183978
        rule: Unique per row (183,978 distinct); usable as row key.
      - INTERCEPTIONS (NUMBER) · interceptions rating
        observed: 183,978 rows, 0.5% empty, 96 distinct, range 1 .. 96
        rule: Observed range 1-96; higher = better.
      - JUMPING (NUMBER) · jumping rating
        observed: 183,978 rows, 1.5% empty, 79 distinct, range 14 .. 96
        rule: Observed range 14-96; higher = better.
      - LONG_PASSING (NUMBER) · long passing rating
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 3 .. 97
        rule: Observed range 3-97; higher = better.
      - LONG_SHOTS (NUMBER) · long shots rating
        observed: 183,978 rows, 0.5% empty, 96 distinct, range 1 .. 96
        rule: Observed range 1-96; higher = better.
      - MARKING (NUMBER) · marking rating
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 1 .. 96
        rule: Observed range 1-96; higher = better.
      - OVERALL_RATING (NUMBER) · current composite overall rating
        observed: 183,978 rows, 0.5% empty, 61 distinct, range 33 .. 94
        rule: Observed range 33-94; higher = better.
      - PENALTIES (NUMBER) · penalty taking rating
        observed: 183,978 rows, 0.5% empty, 94 distinct, range 2 .. 96
        rule: Observed range 2-96; higher = better.
      - PLAYER_API_ID (NUMBER) · source system player identifier
        observed: 183,978 rows, 0% empty, 11,060 distinct, range 2625 .. 750584
        rule: Repeats across a player's dated records; 11,060 distinct players.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_API_ID)
      - PLAYER_FIFA_API_ID (NUMBER) · FIFA dataset player identifier
        observed: 183,978 rows, 0% empty, 11,062 distinct, range 2 .. 234141
        rule: Distinct count (11,062) differs slightly from PLAYER_API_ID (11,060); mapping may not be one-to-one.
        points to: many rows here → one PLAYER row (join PLAYER.PLAYER_FIFA_API_ID)
      - POSITIONING (NUMBER) · positioning rating
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 2 .. 96
        rule: Observed range 2-96; higher = better.
      - POTENTIAL (NUMBER) · projected maximum career rating
        observed: 183,978 rows, 0.5% empty, 56 distinct, range 39 .. 97
        rule: Observed range 39-97; higher = greater expected ceiling.
      - PREFERRED_FOOT (CLOB) · preferred kicking foot
        observed: 183,978 rows, 0.5% empty, 2 distinct, range left .. right
        values: 'right' (138,409) = Player favors kicking with right foot; 'left' (44,733) = Player favors kicking with left foot
      - REACTIONS (NUMBER) · reactions rating
        observed: 183,978 rows, 0.5% empty, 78 distinct, range 17 .. 96
        rule: Observed range 17-96; higher = better.
      - SHORT_PASSING (NUMBER) · short passing rating
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 3 .. 97
        rule: Observed range 3-97; higher = better.
      - SHOT_POWER (NUMBER) · shot power rating
        observed: 183,978 rows, 0.5% empty, 96 distinct, range 2 .. 97
        rule: Observed range 2-97; higher = better.
      - SLIDING_TACKLE (NUMBER) · sliding tackle rating
        observed: 183,978 rows, 1.5% empty, 94 distinct, range 2 .. 95
        rule: Observed range 2-95; higher = better.
      - SPRINT_SPEED (NUMBER) · sprint speed rating
        observed: 183,978 rows, 0.5% empty, 85 distinct, range 12 .. 97
        rule: Observed range 12-97; higher = better.
      - STAMINA (NUMBER) · stamina rating
        observed: 183,978 rows, 0.5% empty, 84 distinct, range 10 .. 96
        rule: Observed range 10-96; higher = better.
      - STANDING_TACKLE (NUMBER) · standing tackle rating
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 1 .. 95
        rule: Observed range 1-95; higher = better.
      - STRENGTH (NUMBER) · strength rating
        observed: 183,978 rows, 0.5% empty, 82 distinct, range 10 .. 96
        rule: Observed range 10-96; higher = better.
      - VISION (NUMBER) · vision rating
        observed: 183,978 rows, 1.5% empty, 97 distinct, range 1 .. 97
        rule: Observed range 1-97; higher = better.
      - VOLLEYS (NUMBER) · volleys rating
        observed: 183,978 rows, 1.5% empty, 93 distinct, range 1 .. 93
        rule: Observed range 1-93; higher = better.
    joins:
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.PLAYER_ATTRIBUTES.PLAYER_API_ID = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_API_ID"
        cardinality: many_to_one
      - target_table: Player
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.PLAYER ON EUROPEAN_FOOTBALL_2.PLAYER_ATTRIBUTES.PLAYER_FIFA_API_ID = EUROPEAN_FOOTBALL_2.PLAYER.PLAYER_FIFA_API_ID"
        cardinality: many_to_one
    measures:
      - id: GK_REFLEXES
        expr: "AVG(GK_REFLEXES)"
        synonyms: [goalkeeper reflexes, keeper reaction score, reflex rating]
        desc: "Rating of a goalkeeper's ability to react quickly to close-range shots and saves."
      - id: GK_POSITIONING
        expr: "AVG(GK_POSITIONING)"
        synonyms: [goalkeeper positioning, keeper positioning score, goal coverage rating]
        desc: "Rating of a goalkeeper's ability to position themselves correctly to cover the goal."
      - id: GK_KICKING
        expr: "AVG(GK_KICKING)"
        synonyms: [goalkeeper kicking, goal kick rating, keeper distribution score]
        desc: "Rating of a goalkeeper's accuracy and power when kicking or distributing the ball."
      - id: GK_HANDLING
        expr: "AVG(GK_HANDLING)"
        synonyms: [goalkeeper handling, ball catching rating, keeper ball control]
        desc: "Rating of a goalkeeper's ability to catch and control the ball securely."
      - id: GK_DIVING
        expr: "AVG(GK_DIVING)"
        synonyms: [goalkeeper diving, keeper dive score, side save rating]
        desc: "Rating of a goalkeeper's ability to dive and save shots directed to the sides of the goal."
      - id: SLIDING_TACKLE
        expr: "AVG(SLIDING_TACKLE)"
        synonyms: [slide tackling, sliding tackle score, defensive slide rating]
        desc: "Rating of a player's effectiveness at winning the ball using sliding tackles."
      - id: STANDING_TACKLE
        expr: "AVG(STANDING_TACKLE)"
        synonyms: [standing tackling, standing tackle score, defensive tackle rating]
        desc: "Rating of a player's effectiveness at winning the ball by tackling without sliding."
      - id: MARKING
        expr: "AVG(MARKING)"
        synonyms: [man-marking score, defensive marking, opponent marking rating]
        desc: "Rating of a player's ability to track and stay close to an opponent to prevent their play."
      - id: PENALTIES
        expr: "AVG(PENALTIES)"
        synonyms: [penalty kick rating, penalty taking score, spot kick ability]
        desc: "Rating of a player's composure and accuracy when taking penalty kicks."
      - id: VISION
        expr: "AVG(VISION)"
        synonyms: [play awareness, passing vision, field awareness score]
        desc: "Rating of a player's awareness of teammates and open space to make effective passes."
      - id: POSITIONING
        expr: "AVG(POSITIONING)"
        synonyms: [field positioning, off-ball positioning, tactical positioning score]
        desc: "Rating of a player's ability to find optimal on-field positions for attacking or defending."
      - id: INTERCEPTIONS
        expr: "AVG(INTERCEPTIONS)"
        synonyms: [pass interception, interception score, defensive reading rating]
        desc: "Rating of a player's ability to anticipate and cut out passes from opponents."
      - id: AGGRESSION
        expr: "AVG(AGGRESSION)"
        synonyms: [physical aggression, challenge intensity, competitive aggression score]
        desc: "Rating of a player's willingness and intensity in challenging for the ball."
      - id: LONG_SHOTS
        expr: "AVG(LONG_SHOTS)"
        synonyms: [long-range shooting, distance shooting score, outside-the-box shooting]
        desc: "Rating of a player's ability to score or threaten from distance outside the penalty area."
      - id: STRENGTH
        expr: "AVG(STRENGTH)"
        synonyms: [physical strength, physicality score, power rating]
        desc: "Rating of a player's physical power for shielding the ball and winning physical duels."
      - id: STAMINA
        expr: "AVG(STAMINA)"
        synonyms: [endurance, fitness level, match endurance score]
        desc: "Rating of a player's ability to sustain physical effort throughout a full match."
      - id: JUMPING
        expr: "AVG(JUMPING)"
        synonyms: [vertical leap, jump height score, aerial ability]
        desc: "Rating of a player's vertical leap ability for aerial contests and headers."
      - id: SHOT_POWER
        expr: "AVG(SHOT_POWER)"
        synonyms: [shooting power, strike force, shot strength]
        desc: "Rating of the force a player can generate when striking the ball on goal."
      - id: BALANCE
        expr: "AVG(BALANCE)"
        synonyms: [body balance, stability score, centre of gravity control]
        desc: "Rating of a player's ability to stay upright and steady when challenged or changing direction."
      - id: REACTIONS
        expr: "AVG(REACTIONS)"
        synonyms: [reaction speed, response time score, reflex rating]
        desc: "Rating of a player's speed of response to changes in play and the ball's movement."
      - id: AGILITY
        expr: "AVG(AGILITY)"
        synonyms: [nimbleness, quickness score, change of direction ability]
        desc: "Rating of a player's ability to change direction quickly and move with control."
      - id: SPRINT_SPEED
        expr: "AVG(SPRINT_SPEED)"
        synonyms: [running speed, top speed, pace rating]
        desc: "Rating of a player's maximum running speed over short distances."
      - id: ACCELERATION
        expr: "AVG(ACCELERATION)"
        synonyms: [burst speed, explosiveness, initial speed score]
        desc: "Rating of how quickly a player reaches top speed from a standing or slow start."
      - id: BALL_CONTROL
        expr: "AVG(BALL_CONTROL)"
        synonyms: [first touch, ball handling, possession control]
        desc: "Rating of a player's ability to receive, trap, and keep possession of the ball under pressure."
      - id: LONG_PASSING
        expr: "AVG(LONG_PASSING)"
        synonyms: [long ball accuracy, long-range passing, distance passing score]
        desc: "Rating of a player's accuracy when delivering passes over long distances."
      - id: FREE_KICK_ACCURACY
        expr: "AVG(FREE_KICK_ACCURACY)"
        synonyms: [set piece accuracy, free kick precision, dead ball accuracy]
        desc: "Rating of a player's precision when taking direct free kicks."
      - id: CURVE
        expr: "AVG(CURVE)"
        synonyms: [ball curl, swerve ability, bending ability]
        desc: "Rating of a player's ability to bend the ball around obstacles when shooting or passing."
      - id: DRIBBLING
        expr: "AVG(DRIBBLING)"
        synonyms: [ball carrying, dribble skill, take-on ability]
        desc: "Rating of a player's ability to carry the ball past opponents while maintaining control."
      - id: VOLLEYS
        expr: "AVG(VOLLEYS)"
        synonyms: [volley accuracy, half-volley ability, aerial striking score]
        desc: "Rating of a player's ability to strike the ball cleanly in mid-air before it touches the ground."
      - id: SHORT_PASSING
        expr: "AVG(SHORT_PASSING)"
        synonyms: [short pass accuracy, ground passing, build-up passing score]
        desc: "Rating of a player's accuracy and efficiency when delivering short passes."
      - id: HEADING_ACCURACY
        expr: "AVG(HEADING_ACCURACY)"
        synonyms: [header accuracy, aerial accuracy, heading precision]
        desc: "Rating of a player's precision when directing the ball with their head."
      - id: FINISHING
        expr: "AVG(FINISHING)"
        synonyms: [goal scoring ability, shooting accuracy, finishing score]
        desc: "Rating of a player's composure and accuracy when converting chances into goals."
      - id: CROSSING
        expr: "AVG(CROSSING)"
        synonyms: [cross accuracy, wing delivery, wide delivery score]
        desc: "Rating of a player's accuracy when delivering crosses from wide areas into the penalty box."
      - id: POTENTIAL
        expr: "AVG(POTENTIAL)"
        synonyms: [peak rating, future ability, growth potential score]
        desc: "Projected maximum overall rating a player is expected to reach in their career."
      - id: OVERALL_RATING
        expr: "AVG(OVERALL_RATING)"
        synonyms: [overall score, player rating, composite ability score]
        desc: "Composite score summarizing a player's current overall ability across all attributes."
      - id: total_assessments
        expr: "COUNT(ID)"
        synonyms: [assessment count, record count, number of ratings]
        desc: "Count of player attribute assessment records."
      - id: distinct_players
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [unique players, player count, number of players]
        desc: "Count of unique players with at least one attribute assessment."
      - id: avg_overall_rating
        expr: "AVG(OVERALL_RATING)"
        synonyms: [avg overall, mean overall rating, average ability score]
        desc: "Average composite overall ability rating across assessments."
      - id: max_overall_rating
        expr: "MAX(OVERALL_RATING)"
        synonyms: [highest overall rating, best overall rating, max ability]
        desc: "Highest overall rating recorded in the selected population."
      - id: avg_potential
        expr: "AVG(POTENTIAL)"
        synonyms: [mean potential, avg projected ceiling, potential rating]
        desc: "Average projected maximum career rating across assessments."
      - id: avg_growth_headroom
        expr: "AVG(POTENTIAL - OVERALL_RATING)"
        synonyms: [development gap, upside gap, average growth potential]
        desc: "Average gap between projected potential and current overall rating."
      - id: high_potential_share
        expr: "CAST(SUM(CASE WHEN POTENTIAL >= 80 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(POTENTIAL), 0)"
        synonyms: [elite potential rate, share of high-ceiling players, high potential percentage]
        desc: "Share of assessments where projected potential is 80 or higher."
      - id: avg_finishing
        expr: "AVG(FINISHING)"
        synonyms: [avg finishing score, shooting accuracy rating]
        desc: "Average rating for converting chances into goals."
      - id: avg_short_passing
        expr: "AVG(SHORT_PASSING)"
        synonyms: [avg short pass, passing accuracy rating]
        desc: "Average rating for short pass accuracy and efficiency."
      - id: avg_long_passing
        expr: "AVG(LONG_PASSING)"
        synonyms: [avg long pass, long ball rating]
        desc: "Average rating for long-distance pass accuracy."
      - id: avg_vision
        expr: "AVG(VISION)"
        synonyms: [avg vision score, playmaking awareness]
        desc: "Average rating for awareness of teammates and open space."
      - id: avg_dribbling
        expr: "AVG(DRIBBLING)"
        synonyms: [avg dribbling score, ball carrying rating]
        desc: "Average rating for carrying the ball past opponents."
      - id: avg_ball_control
        expr: "AVG(BALL_CONTROL)"
        synonyms: [avg first touch, possession control rating]
        desc: "Average rating for receiving and keeping possession under pressure."
      - id: avg_sprint_speed
        expr: "AVG(SPRINT_SPEED)"
        synonyms: [avg pace, top speed rating]
        desc: "Average maximum running speed rating over short distances."
      - id: avg_acceleration
        expr: "AVG(ACCELERATION)"
        synonyms: [avg burst speed, explosiveness rating]
        desc: "Average rating for how quickly a player reaches top speed."
      - id: avg_stamina
        expr: "AVG(STAMINA)"
        synonyms: [avg endurance, fitness rating]
        desc: "Average rating for sustaining physical effort over a full match."
      - id: avg_strength
        expr: "AVG(STRENGTH)"
        synonyms: [avg physicality, physical power rating]
        desc: "Average rating for physical power in shielding and duels."
      - id: avg_defensive_composite
        expr: "AVG(CAST((MARKING + STANDING_TACKLE + SLIDING_TACKLE + INTERCEPTIONS) AS REAL) / 4)"
        synonyms: [defensive score, defending index]
        desc: "Average of marking, standing tackle, sliding tackle, and interceptions ratings per assessment."
      - id: avg_goalkeeping_composite
        expr: "AVG(CAST((GK_REFLEXES + GK_POSITIONING + GK_KICKING + GK_HANDLING + GK_DIVING) AS REAL) / 5)"
        synonyms: [keeper score, goalkeeper index]
        desc: "Average of goalkeeper-specific ratings (reflexes, positioning, kicking, handling, diving) per assessment."
  - table_name: Team
    name: "European Football Team Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ID (NUMBER) · system primary key
        observed: 299 rows, 0% empty, 299 distinct, range 1 .. 51606
        rule: All 299 values are distinct, so it identifies each row uniquely.
      - TEAM_API_ID (NUMBER) · source API team identifier
        observed: 299 rows, 0% empty, 299 distinct, range 1601 .. 274581
        rule: All 299 values are distinct, so it identifies each row uniquely.
        points to: many rows here → one TEAM_ATTRIBUTES row (join TEAM_ATTRIBUTES.TEAM_API_ID); many rows here → one MATCH row (join MATCH.HOME_TEAM_API_ID); many rows here → one MATCH row (join MATCH.AWAY_TEAM_API_ID)
      - TEAM_FIFA_API_ID (NUMBER) · FIFA API team identifier
        observed: 299 rows, 3.7% empty, 285 distinct, range 1 .. 112513
        rule: About 3.7% of rows are empty; handle nulls before joining or filtering on it.
        points to: many rows here → one TEAM_ATTRIBUTES row (join TEAM_ATTRIBUTES.TEAM_FIFA_API_ID)
      - TEAM_LONG_NAME (CLOB) · full official team name
        observed: 299 rows, 0% empty, 296 distinct, range 1. FC Kaiserslautern .. Śląsk Wrocław
        rule: Nearly unique: 296 distinct values across 299 rows, so duplicates exist; use an ID column as the key.
      - TEAM_SHORT_NAME (CLOB) · abbreviated team name
        observed: 299 rows, 0% empty, 259 distinct, range AAR .. ZWO
        rule: Not unique: 259 distinct values across 299 rows, so do not use it as a join or lookup key.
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
    measures:
      - id: team_count
        expr: "COUNT(*)"
        synonyms: [number of teams, team total, club count]
        desc: "Counts all team records in the table."
      - id: distinct_team_api_id_count
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [unique team API IDs, distinct source team count]
        desc: "Counts unique source-API team identifiers, which should match the row count if each team is listed once."
      - id: distinct_fifa_api_id_count
        expr: "COUNT(DISTINCT TEAM_FIFA_API_ID)"
        synonyms: [unique FIFA team IDs, distinct FIFA club count]
        desc: "Counts unique FIFA API team identifiers, excluding null values."
      - id: teams_with_fifa_id
        expr: "COUNT(TEAM_FIFA_API_ID)"
        synonyms: [teams linked to FIFA, FIFA-mapped teams]
        desc: "Counts teams that have a non-null FIFA API identifier available for cross-referencing."
      - id: teams_missing_fifa_id
        expr: "COUNT(*) - COUNT(TEAM_FIFA_API_ID)"
        synonyms: [unmapped FIFA teams, teams without FIFA link]
        desc: "Counts teams with no FIFA API identifier, which cannot be linked to FIFA data sources."
      - id: fifa_id_coverage_pct
        expr: "CAST(100.0 * COUNT(TEAM_FIFA_API_ID) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [FIFA mapping rate, FIFA ID completeness]
        desc: "Percentage of team records that carry a FIFA API identifier."
      - id: distinct_short_name_count
        expr: "COUNT(DISTINCT TEAM_SHORT_NAME)"
        synonyms: [unique short names, distinct team abbreviations]
        desc: "Counts unique abbreviated team names; fewer than the total team count indicates repeated short names."
      - id: distinct_long_name_count
        expr: "COUNT(DISTINCT TEAM_LONG_NAME)"
        synonyms: [unique full team names, distinct official club names]
        desc: "Counts unique full official team names."
  - table_name: Team_Attributes
    name: "Football Team Attribute Ratings"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - BUILDUPPLAYDRIBBLING (NUMBER) · build-up dribbling rating
        observed: 1,458 rows, 66.5% empty, 49 distinct, range 24 .. 77
        rule: About 66.5% of rows are null; null means unrated, not zero. Handle nulls explicitly. Scale 0-100.
      - BUILDUPPLAYDRIBBLINGCLASS (CLOB) · build-up dribbling reliance category
        observed: 1,458 rows, 0% empty, 3 distinct, range Little .. Normal
        values: 'Little' (1,004) = Team rarely relies on dribbling during build-up play.; 'Normal' (433) = Team uses dribbling at a standard level during build-up.; 'Lots' (21) = Team relies heavily on dribbling during build-up play.
      - BUILDUPPLAYPASSING (NUMBER) · build-up passing rating
        observed: 1,458 rows, 0% empty, 58 distinct, range 20 .. 80
        rule: 0-100 scale; higher = more effective passing in build-up.
      - BUILDUPPLAYPASSINGCLASS (CLOB) · build-up passing style category
        observed: 1,458 rows, 0% empty, 3 distinct, range Long .. Short
        values: 'Mixed' (1,236) = Team combines short and long passing during build-up.; 'Short' (128) = Team builds attacks mainly through short passes.; 'Long' (94) = Team builds attacks mainly through long passes.
      - BUILDUPPLAYPOSITIONINGCLASS (CLOB) · build-up positioning style
        observed: 1,458 rows, 0% empty, 2 distinct, range Free Form .. Organised
        values: 'Organised' (1,386) = Players hold structured, set positions during build-up play.; 'Free Form' (72) = Players move freely and rotate positions during build-up play.
      - BUILDUPPLAYSPEED (NUMBER) · build-up tempo rating
        observed: 1,458 rows, 0% empty, 57 distinct, range 20 .. 80
        rule: 0-100 scale; higher = faster ball progression in build-up.
      - BUILDUPPLAYSPEEDCLASS (CLOB) · build-up tempo category
        observed: 1,458 rows, 0% empty, 3 distinct, range Balanced .. Slow
        values: 'Balanced' (1,184) = Build-up tempo is moderate, neither rushed nor patient.; 'Fast' (172) = Team moves the ball quickly during build-up play.; 'Slow' (102) = Team builds up patiently at a slower tempo.
      - CHANCECREATIONCROSSING (NUMBER) · crossing chance creation rating
        observed: 1,458 rows, 0% empty, 56 distinct, range 20 .. 80
        rule: 0-100 scale; higher = more effective chance creation via crosses.
      - CHANCECREATIONCROSSINGCLASS (CLOB) · crossing frequency category
        observed: 1,458 rows, 0% empty, 3 distinct, range Little .. Normal
        values: 'Normal' (1,195) = Standard tendency to cross the ball into the box.; 'Lots' (211) = Team crosses the ball into the box frequently.; 'Little' (52) = Team rarely crosses the ball into the box.
      - CHANCECREATIONPASSING (NUMBER) · passing chance creation rating
        observed: 1,458 rows, 0% empty, 50 distinct, range 21 .. 80
        rule: 0-100 scale; higher = more effective chance creation via passing.
      - CHANCECREATIONPASSINGCLASS (CLOB) · chance creation passing style
        observed: 1,458 rows, 0% empty, 3 distinct, range Normal .. Safe
        values: 'Normal' (1,231) = Standard passing style when creating chances.; 'Risky' (171) = Team attempts higher-risk, more ambitious passes to create chances.; 'Safe' (56) = Team favours low-risk, secure passes when creating chances.
      - CHANCECREATIONPOSITIONINGCLASS (CLOB) · chance creation positioning style
        observed: 1,458 rows, 0% empty, 2 distinct, range Free Form .. Organised
        values: 'Organised' (1,309) = Players hold structured, set positions when creating chances.; 'Free Form' (149) = Players move freely and rotate positions when creating chances.
      - CHANCECREATIONSHOOTING (NUMBER) · shooting chance creation rating
        observed: 1,458 rows, 0% empty, 57 distinct, range 22 .. 80
        rule: 0-100 scale; higher = stronger shooting-based chance creation.
      - CHANCECREATIONSHOOTINGCLASS (CLOB) · chance creation shooting frequency
        observed: 1,458 rows, 0% empty, 3 distinct, range Little .. Normal
        values: 'Normal' (1,224) = Standard tendency to shoot when creating chances.; 'Lots' (197) = Team takes many shots when creating chances.; 'Little' (37) = Team takes few shots when creating chances.
      - date (CLOB) · attribute recording date
        observed: 1,458 rows, 0% empty, 6 distinct, range 2010-02-22 00:00:00 .. 2015-09-10 00:00:00, format YYYY-MM-DD hh:mm:ss
        rule: Stored as text in YYYY-MM-DD hh:mm:ss format; cast before date arithmetic. Earlier date = older record.
      - DEFENCEAGGRESSION (NUMBER) · defensive aggression rating
        observed: 1,458 rows, 0% empty, 47 distinct, range 24 .. 72
        rule: 0-100 scale; higher = more aggressive in winning the ball back.
      - DEFENCEAGGRESSIONCLASS (CLOB) · defensive pressing style category
        observed: 1,458 rows, 0% empty, 3 distinct, range Contain .. Press
        values: 'Press' (1,274) = Team actively pressures opponents to win the ball back.; 'Double' (99) = Two defenders team up to challenge the same opponent.; 'Contain' (85) = Team delays and holds shape rather than challenging directly.
      - DEFENCEDEFENDERLINECLASS (CLOB) · defensive line height strategy
        observed: 1,458 rows, 0% empty, 2 distinct, range Cover .. Offside Trap
        values: 'Cover' (1,362) = Defensive line sits deeper, covering space behind for protection.; 'Offside Trap' (96) = Defensive line pushed high to catch attackers offside.
      - DEFENCEPRESSURE (NUMBER) · defensive pressure rating
        observed: 1,458 rows, 0% empty, 48 distinct, range 23 .. 72
        rule: 0-100 scale; higher = more pressure applied to opponents.
      - DEFENCEPRESSURECLASS (CLOB) · defensive pressure level category
        observed: 1,458 rows, 0% empty, 3 distinct, range Deep .. Medium
        values: 'Medium' (1,243) = Moderate level of pressure applied in defensive phase.; 'Deep' (154) = Team defends closer to its own goal, applying less pressure.; 'High' (61) = Team applies intense pressure high up the pitch.
      - DEFENCETEAMWIDTH (NUMBER) · defensive width rating
        observed: 1,458 rows, 0% empty, 43 distinct, range 29 .. 73
        rule: 0-100 scale; higher = wider spread when defending.
      - DEFENCETEAMWIDTHCLASS (CLOB) · defensive team width category
        observed: 1,458 rows, 0% empty, 3 distinct, range Narrow .. Wide
        values: 'Normal' (1,286) = Standard team width when defending, neither compact nor stretched.; 'Wide' (111) = Team spreads across the full width of the pitch when defending.; 'Narrow' (61) = Team stays compact through the centre when defending.
      - ID (NUMBER) · attribute record primary key
        observed: 1,458 rows, 0% empty, 1,458 distinct, range 1 .. 1458
      - TEAM_API_ID (NUMBER) · external team API identifier
        observed: 1,458 rows, 0% empty, 288 distinct, range 1601 .. 274581
        rule: Not unique per row; a team appears in multiple dated records.
        points to: many rows here → one TEAM row (join TEAM.TEAM_API_ID)
      - TEAM_FIFA_API_ID (NUMBER) · FIFA game API team identifier
        observed: 1,458 rows, 0% empty, 285 distinct, range 1 .. 112513
        rule: Links to the FIFA video game dataset; not unique per row.
        points to: many rows here → one TEAM row (join TEAM.TEAM_FIFA_API_ID)
    joins:
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_API_ID"
        cardinality: many_to_one
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_FIFA_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_FIFA_API_ID"
        cardinality: many_to_one
    measures:
      - id: DEFENCETEAMWIDTH
        expr: "AVG(DEFENCETEAMWIDTH)"
        synonyms: [defensive width score, defensive spread rating, defence width value]
        desc: "Numeric rating (typically 0-100) of how widely the team spreads across the pitch when defending."
      - id: DEFENCEAGGRESSION
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [defensive aggression score, tackling aggressiveness, defence aggression rating]
        desc: "Numeric rating (typically 0-100) of the team's defensive aggressiveness in winning the ball back."
      - id: DEFENCEPRESSURE
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [pressing score, defensive pressure rating, press intensity value]
        desc: "Numeric rating (typically 0-100) of how much pressure the team exerts on opponents when defending."
      - id: CHANCECREATIONSHOOTING
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [shooting rating, shot creation score, shooting threat value]
        desc: "Numeric rating (typically 0-100) of the team's tendency and ability to create chances through shooting."
      - id: CHANCECREATIONCROSSING
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [crossing rating, cross creation score, wide delivery value]
        desc: "Numeric rating (typically 0-100) of the team's effectiveness at creating chances through crosses."
      - id: CHANCECREATIONPASSING
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [passing rating, pass creation score, passing threat value]
        desc: "Numeric rating (typically 0-100) of the team's effectiveness at creating chances through passing."
      - id: BUILDUPPLAYPASSING
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [build-up passing score, possession passing rating, buildup pass value]
        desc: "Numeric rating (typically 0-100) of the team's passing effectiveness during build-up play."
      - id: BUILDUPPLAYDRIBBLING
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [dribbling rating, carrying score, build-up dribble value]
        desc: "Numeric rating (typically 0-100) of the team's dribbling tendency and effectiveness during build-up play."
      - id: BUILDUPPLAYSPEED
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [build-up tempo score, play speed rating, possession pace value]
        desc: "Numeric rating (typically 0-100) of the tempo at which the team progresses the ball during build-up play."
      - id: team_count
        expr: "COUNT(ID)"
        synonyms: [record count, attribute records, number of observations]
        desc: "Count of team tactical attribute records."
      - id: distinct_teams
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [team count, unique teams, number of teams]
        desc: "Count of distinct teams with tactical attribute records."
      - id: avg_defence_team_width
        expr: "AVG(DEFENCETEAMWIDTH)"
        synonyms: [average defensive width, avg defensive width score, defensive spread rating]
        desc: "Average numeric rating (0-100) of how widely the team spreads across the pitch when defending."
      - id: avg_defence_aggression
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [average aggression score, avg defensive aggression, ball-winning aggression]
        desc: "Average numeric rating (0-100) of the team's defensive aggressiveness in winning the ball back."
      - id: avg_defence_pressure
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [average pressure score, avg pressing intensity, defensive pressure rating]
        desc: "Average numeric rating (0-100) of the pressure the team exerts on opponents in possession when defending."
      - id: avg_chance_creation_shooting
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [average shooting score, avg shooting rating, shooting chance creation]
        desc: "Average numeric rating (0-100) of the team's tendency and ability to create chances through shooting."
      - id: avg_chance_creation_crossing
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [average crossing score, avg crossing rating, crossing effectiveness]
        desc: "Average numeric rating (0-100) of the team's effectiveness at creating chances through crosses."
      - id: avg_chance_creation_passing
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [average chance passing score, avg passing chance rating, passing chance creation]
        desc: "Average numeric rating (0-100) of the team's effectiveness at creating chances through passing."
      - id: avg_buildup_passing
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [average build-up passing score, avg passing effectiveness, build-up pass rating]
        desc: "Average numeric rating (0-100) of the team's passing effectiveness during build-up play."
      - id: avg_buildup_dribbling
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [average dribbling score, avg dribbling rating, build-up dribbling]
        desc: "Average numeric rating (0-100) of dribbling tendency and effectiveness during build-up play. About 66.5 percent of rows are empty, so averages reflect only populated rows."
      - id: avg_buildup_speed
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [average tempo rating, avg build-up tempo, build-up pace score]
        desc: "Average numeric rating (0-100) of the tempo at which the team progresses the ball during build-up play."
      - id: avg_defensive_intensity_index
        expr: "AVG(CAST((DEFENCEAGGRESSION + DEFENCEPRESSURE) AS REAL) / 2)"
        synonyms: [defensive intensity, combined defensive score, pressing intensity index]
        desc: "Average of defensive aggression and defensive pressure ratings, a composite measure of overall defensive intensity."
      - id: avg_chance_creation_index
        expr: "AVG(CAST((CHANCECREATIONSHOOTING + CHANCECREATIONCROSSING + CHANCECREATIONPASSING) AS REAL) / 3)"
        synonyms: [attacking index, chance creation composite, overall chance creation score]
        desc: "Average of shooting, crossing, and passing chance creation ratings, a composite measure of overall attacking chance creation."
