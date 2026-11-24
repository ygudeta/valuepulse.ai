semantic_models:
  - table_name: Country
    name: "European Football Country Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ID (NUMBER): the unique id for countries (confirmed by a person)
        observed: 11 rows, 0% empty, 11 distinct, range 1 .. 24558
      - NAME (CLOB): country name (confirmed by a person)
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
        expr: "COUNT(DISTINCT ID)"
        synonyms: [number of countries, country total, market count]
        desc: "Number of distinct countries, counted by their unique identifier."
      - id: named_country_count
        expr: "COUNT(NAME)"
        synonyms: [countries with names, labeled country count]
        desc: "Number of country records that have a non-null name. NAME is a CLOB, so it cannot be used with DISTINCT in Oracle."
      - id: max_country_id
        expr: "MAX(ID)"
        synonyms: [highest country ID, largest country key]
        desc: "Highest country identifier in the table."
      - id: min_country_id
        expr: "MIN(ID)"
        synonyms: [lowest country ID, smallest country key]
        desc: "Lowest country identifier in the table."
  - table_name: League
    name: "European Football League Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - COUNTRY_ID (NUMBER): country id; the unique id for countries (confirmed by a person)
        observed: 11 rows, 0% empty, 11 distinct, range 1 .. 24558
      - ID (NUMBER): the unique id for leagues (confirmed by a person)
        observed: 11 rows, 0% empty, 11 distinct, range 1 .. 24558
      - NAME (CLOB): league name (confirmed by a person)
        observed: 11 rows, 0% empty, 11 distinct, range Belgium Jupiler League .. Switzerland Super League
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
        desc: "Number of league records in the table, counted by the unique system identifier."
      - id: distinct_country_count
        expr: "COUNT(DISTINCT COUNTRY_ID)"
        synonyms: [countries with leagues, country count, number of countries]
        desc: "Number of distinct countries referenced by the leagues via COUNTRY_ID."
      - id: distinct_league_name_count
        expr: "COUNT(DISTINCT NAME)"
        synonyms: [unique league names, distinct leagues]
        desc: "Number of distinct league name labels in the table."
  - table_name: Match
    name: "European Football Match Results"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - AWAY_PLAYER_1 (NUMBER)
        observed: 25,979 rows, 4.7% empty, 926 distinct, range 2796 .. 698273
      - AWAY_PLAYER_10 (NUMBER)
        observed: 25,979 rows, 5.5% empty, 3,891 distinct, range 2770 .. 722766
      - AWAY_PLAYER_11 (NUMBER)
        observed: 25,979 rows, 6% empty, 3,040 distinct, range 2802 .. 726956
      - AWAY_PLAYER_2 (NUMBER)
        observed: 25,979 rows, 4.9% empty, 2,504 distinct, range 2790 .. 748432
      - AWAY_PLAYER_3 (NUMBER)
        observed: 25,979 rows, 5% empty, 2,470 distinct, range 2752 .. 705484
      - AWAY_PLAYER_4 (NUMBER)
        observed: 25,979 rows, 5.1% empty, 2,657 distinct, range 2752 .. 728414
      - AWAY_PLAYER_5 (NUMBER)
        observed: 25,979 rows, 5.1% empty, 2,884 distinct, range 2790 .. 746419
      - AWAY_PLAYER_6 (NUMBER)
        observed: 25,979 rows, 5.1% empty, 3,930 distinct, range 2625 .. 722766
      - AWAY_PLAYER_7 (NUMBER)
        observed: 25,979 rows, 4.8% empty, 3,620 distinct, range 2625 .. 750435
      - AWAY_PLAYER_8 (NUMBER)
        observed: 25,979 rows, 5.2% empty, 4,249 distinct, range 2625 .. 717248
      - AWAY_PLAYER_9 (NUMBER)
        observed: 25,979 rows, 5.1% empty, 4,319 distinct, range 2625 .. 722766
      - AWAY_PLAYER_X1 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 3 distinct, range 1 .. 6
        values: '1' (24,144) = Goalkeeper's lateral grid slot; '2' (2) = Lateral grid slot within player's row; '6' (1) = Lateral grid slot within player's row
      - AWAY_PLAYER_X10 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (9,193) = Lateral grid slot within player's row; '7' (6,332) = Lateral grid slot within player's row; '5' (5,544) = Lateral grid slot within player's row; '9' (1,206) = Lateral grid slot within player's row; '6' (921) = Lateral grid slot within player's row; '8' (840) = Lateral grid slot within player's row; '3' (97) = Lateral grid slot within player's row; '2' (8) = Lateral grid slot within player's row; '1' (5) = Lateral grid slot within player's row
      - AWAY_PLAYER_X11 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 3 .. 8
        values: '5' (10,043) = Lateral grid slot within player's row; '6' (9,322) = Lateral grid slot within player's row; '7' (4,664) = Lateral grid slot within player's row; '4' (61) = Lateral grid slot within player's row; '3' (49) = Lateral grid slot within player's row; '8' (1) = Lateral grid slot within player's row
      - AWAY_PLAYER_X2 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 1 .. 8
        values: '2' (22,109) = Lateral grid slot within player's row; '3' (1,469) = Lateral grid slot within player's row; '1' (329) = Lateral grid slot within player's row; '4' (175) = Lateral grid slot within player's row; '6' (28) = Lateral grid slot within player's row; '8' (28) = Lateral grid slot within player's row; '5' (7) = Lateral grid slot within player's row; '7' (2) = Lateral grid slot within player's row
      - AWAY_PLAYER_X3 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 2 .. 9
        values: '4' (22,465) = Lateral grid slot within player's row; '5' (967) = Lateral grid slot within player's row; '3' (331) = Lateral grid slot within player's row; '6' (271) = Lateral grid slot within player's row; '8' (65) = Lateral grid slot within player's row; '2' (34) = Lateral grid slot within player's row; '7' (13) = Lateral grid slot within player's row; '9' (1) = Lateral grid slot within player's row
      - AWAY_PLAYER_X4 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 1 .. 8
        values: '6' (21,856) = Lateral grid slot within player's row; '7' (1,468) = Lateral grid slot within player's row; '5' (331) = Lateral grid slot within player's row; '8' (325) = Lateral grid slot within player's row; '2' (88) = Lateral grid slot within player's row; '4' (69) = Lateral grid slot within player's row; '3' (7) = Lateral grid slot within player's row; '1' (3) = Lateral grid slot within player's row
      - AWAY_PLAYER_X5 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '8' (21,915) = Lateral grid slot within player's row; '1' (837) = Lateral grid slot within player's row; '2' (695) = Lateral grid slot within player's row; '7' (321) = Lateral grid slot within player's row; '6' (175) = Lateral grid slot within player's row; '4' (152) = Lateral grid slot within player's row; '3' (21) = Lateral grid slot within player's row; '5' (19) = Lateral grid slot within player's row; '9' (12) = Lateral grid slot within player's row
      - AWAY_PLAYER_X6 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (7,564) = Lateral grid slot within player's row; '2' (6,865) = Lateral grid slot within player's row; '3' (6,038) = Lateral grid slot within player's row; '5' (1,978) = Lateral grid slot within player's row; '1' (1,214) = Lateral grid slot within player's row; '9' (322) = Lateral grid slot within player's row; '6' (117) = Lateral grid slot within player's row; '7' (37) = Lateral grid slot within player's row; '8' (12) = Lateral grid slot within player's row
      - AWAY_PLAYER_X7 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (7,637) = Lateral grid slot within player's row; '6' (7,530) = Lateral grid slot within player's row; '5' (6,022) = Lateral grid slot within player's row; '3' (1,868) = Lateral grid slot within player's row; '2' (914) = Lateral grid slot within player's row; '7' (137) = Lateral grid slot within player's row; '8' (35) = Lateral grid slot within player's row; '1' (3) = Lateral grid slot within player's row; '9' (1) = Lateral grid slot within player's row
      - AWAY_PLAYER_X8 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '6' (7,621) = Lateral grid slot within player's row; '3' (6,268) = Lateral grid slot within player's row; '7' (6,007) = Lateral grid slot within player's row; '5' (1,894) = Lateral grid slot within player's row; '4' (905) = Lateral grid slot within player's row; '8' (858) = Lateral grid slot within player's row; '2' (574) = Lateral grid slot within player's row; '9' (17) = Lateral grid slot within player's row; '1' (3) = Lateral grid slot within player's row
      - AWAY_PLAYER_X9 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '5' (7,525) = Lateral grid slot within player's row; '8' (7,350) = Lateral grid slot within player's row; '3' (4,749) = Lateral grid slot within player's row; '7' (1,823) = Lateral grid slot within player's row; '6' (929) = Lateral grid slot within player's row; '4' (879) = Lateral grid slot within player's row; '9' (847) = Lateral grid slot within player's row; '2' (39) = Lateral grid slot within player's row; '1' (5) = Lateral grid slot within player's row
      - AWAY_PLAYER_Y1 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 1 .. 3
        values: '1' (24,144) = Goalkeeper depth row; '3' (3) = Defensive line depth row
      - AWAY_PLAYER_Y10 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 6 .. 11
        values: '10' (13,145) = Attacking line depth row, close to opponent goal; '8' (7,173) = Advanced midfield depth row; '7' (1,575) = Midfield depth row; '9' (1,518) = Attacking-midfield depth row; '11' (655) = Front-most attacking depth row; '6' (80) = Midfield depth row, deeper
      - AWAY_PLAYER_Y11 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 4 distinct, range 7 .. 11
        values: '10' (13,145) = Attacking line depth row, close to opponent goal; '11' (10,993) = Front-most attacking depth row; '8' (1) = Advanced midfield depth row; '7' (1) = Midfield depth row
      - AWAY_PLAYER_Y2 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 1 distinct, range 3 .. 3
        values: '3' (24,147) = Common depth row for away player slot
      - AWAY_PLAYER_Y3 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 3 .. 7
        values: '3' (24,146) = Defensive line depth row; '7' (1) = Midfield depth row
      - AWAY_PLAYER_Y4 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 3 distinct, range 3 .. 7
        values: '3' (24,145) = Defensive line depth row; '5' (1) = Deep midfield depth row; '7' (1) = Midfield depth row
      - AWAY_PLAYER_Y5 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 5 distinct, range 3 .. 9
        values: '3' (22,645) = Defensive line depth row; '7' (1,448) = Midfield depth row; '5' (38) = Deep midfield depth row; '6' (15) = Midfield depth row, deeper; '9' (1) = Attacking-midfield depth row
      - AWAY_PLAYER_Y6 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        values: '7' (13,954) = Midfield depth row; '6' (8,054) = Midfield depth row, deeper; '5' (1,715) = Deep midfield depth row; '3' (350) = Defensive line depth row; '8' (70) = Advanced midfield depth row; '9' (3) = Attacking-midfield depth row; '10' (1) = Attacking line depth row, close to opponent goal
      - AWAY_PLAYER_Y7 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        values: '7' (15,607) = Midfield depth row; '6' (7,037) = Midfield depth row, deeper; '8' (772) = Advanced midfield depth row; '5' (725) = Deep midfield depth row; '3' (3) = Defensive line depth row; '9' (2) = Attacking-midfield depth row; '10' (1) = Attacking line depth row, close to opponent goal
      - AWAY_PLAYER_Y8 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        values: '7' (15,903) = Midfield depth row; '8' (7,265) = Advanced midfield depth row; '6' (541) = Midfield depth row, deeper; '5' (412) = Deep midfield depth row; '9' (22) = Attacking-midfield depth row; '10' (3) = Attacking line depth row, close to opponent goal; '3' (1) = Defensive line depth row
      - AWAY_PLAYER_Y9 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 5 .. 11
        values: '7' (10,043) = Midfield depth row; '8' (8,057) = Advanced midfield depth row; '10' (4,767) = Attacking line depth row, close to opponent goal; '9' (1,199) = Attacking-midfield depth row; '6' (78) = Midfield depth row, deeper; '11' (1) = Front-most attacking depth row; '5' (1) = Deep midfield depth row
      - AWAY_TEAM_API_ID (NUMBER): away team api id; the id of the away team api (confirmed by a person)
        observed: 25,979 rows, 0% empty, 299 distinct, range 1601 .. 274581
      - AWAY_TEAM_GOAL (NUMBER) [unit: goals]: away team goal; the goal of the away team (confirmed by a person)
        observed: 25,979 rows, 0% empty, 10 distinct, range 0 .. 9, unit goals
        values: '1' (8,989) = Away team scored one goal; '0' (8,687) = Away team scored no goals; '2' (5,146) = Away team scored two goals; '3' (2,145) = Away team scored three goals; '4' (718) = Away team scored four goals; '5' (215) = Away team scored five goals; '6' (63) = Away team scored six goals; '7' (10) = Away team scored seven goals; '8' (5) = Away team scored eight goals; '9' (1) = Away team scored nine goals
      - B365A (BINARY_DOUBLE)
        observed: 25,979 rows, 13% empty, 115 distinct, range 1.08 .. 51
      - B365D (BINARY_DOUBLE)
        observed: 25,979 rows, 13% empty, 72 distinct, range 1.4 .. 17
      - B365H (BINARY_DOUBLE)
        observed: 25,979 rows, 13% empty, 121 distinct, range 1.04 .. 26
      - BSA (BINARY_DOUBLE)
        observed: 25,979 rows, 45.5% empty, 96 distinct, range 1.12 .. 34
      - BSD (BINARY_DOUBLE)
        observed: 25,979 rows, 45.5% empty, 59 distinct, range 1.33 .. 13
      - BSH (BINARY_DOUBLE)
        observed: 25,979 rows, 45.5% empty, 101 distinct, range 1.04 .. 17
      - BWA (BINARY_DOUBLE)
        observed: 25,979 rows, 13.1% empty, 261 distinct, range 1.1 .. 51
      - BWD (BINARY_DOUBLE)
        observed: 25,979 rows, 13.1% empty, 133 distinct, range 1.65 .. 19.5
      - BWH (BINARY_DOUBLE)
        observed: 25,979 rows, 13.1% empty, 237 distinct, range 1.03 .. 34
      - CARD (CLOB): the cards given in the match (confirmed by a person)
        observed: 25,979 rows, 45.3% empty, 13,777 distinct, range <card /> .. <card><value><comment>y</comment><stats><ycards>1</ycards></...
      - CORNER (CLOB): Ball goes out of play for a corner kick in the match (confirmed by a person)
        observed: 25,979 rows, 45.3% empty, 8,465 distinct, range <corner /> .. <corner><value><stats><corners>1</corners></stats><event_inc...
      - COUNTRY_ID (NUMBER): country id (confirmed by a person)
        observed: 25,979 rows, 0% empty, 11 distinct, range 1 .. 24558
      - cross (CLOB): Balls sent into the opposition team's area from a wide position in the match (confirmed by a person)
        observed: 25,979 rows, 45.3% empty, 8,466 distinct, range <cross /> .. <cross><value><stats><crosses>1</crosses></stats><event_inci...
      - date (CLOB): the date of the match. Values: e.g. 2008-08-17 00:00:00 (confirmed by a person)
        observed: 25,979 rows, 0% empty, 1,694 distinct, range 2008-07-18 00:00:00 .. 2016-05-25 00:00:00, format YYYY-MM-DD hh:mm:ss
      - FOULCOMMIT (CLOB): foul commit; the fouls occurred in the match (confirmed by a person)
        observed: 25,979 rows, 45.3% empty, 8,466 distinct, range <foulcommit /> .. <foulcommit><value><stats><foulscommitted>1</foulscommitted>...
      - GBA (BINARY_DOUBLE)
        observed: 25,979 rows, 45.5% empty, 172 distinct, range 1.12 .. 34
      - GBD (BINARY_DOUBLE)
        observed: 25,979 rows, 45.5% empty, 84 distinct, range 1.45 .. 11
      - GBH (BINARY_DOUBLE)
        observed: 25,979 rows, 45.5% empty, 159 distinct, range 1.05 .. 21
      - GOAL (CLOB): the goal of the match (confirmed by a person)
        observed: 25,979 rows, 45.3% empty, 13,225 distinct, range <goal /> .. <goal><value><comment>rp</comment><event_incident_typefk>486...
      - HOME_PLAYER_1 (NUMBER)
        observed: 25,979 rows, 4.7% empty, 906 distinct, range 2984 .. 698273
      - HOME_PLAYER_10 (NUMBER)
        observed: 25,979 rows, 5.5% empty, 3,642 distinct, range 2625 .. 742405
      - HOME_PLAYER_11 (NUMBER)
        observed: 25,979 rows, 6% empty, 2,890 distinct, range 2802 .. 726956
      - HOME_PLAYER_2 (NUMBER)
        observed: 25,979 rows, 5.1% empty, 2,414 distinct, range 2802 .. 748432
      - HOME_PLAYER_3 (NUMBER)
        observed: 25,979 rows, 4.9% empty, 2,375 distinct, range 2752 .. 705484
      - HOME_PLAYER_4 (NUMBER)
        observed: 25,979 rows, 5.1% empty, 2,606 distinct, range 2752 .. 723037
      - HOME_PLAYER_5 (NUMBER)
        observed: 25,979 rows, 5.1% empty, 2,769 distinct, range 2752 .. 733787
      - HOME_PLAYER_6 (NUMBER)
        observed: 25,979 rows, 5.1% empty, 3,798 distinct, range 2625 .. 750584
      - HOME_PLAYER_7 (NUMBER)
        observed: 25,979 rows, 4.7% empty, 3,422 distinct, range 2625 .. 692984
      - HOME_PLAYER_8 (NUMBER)
        observed: 25,979 rows, 5% empty, 4,076 distinct, range 2625 .. 693171
      - HOME_PLAYER_9 (NUMBER)
        observed: 25,979 rows, 4.9% empty, 4,114 distinct, range 2625 .. 730065
      - HOME_PLAYER_X1 (NUMBER)
        observed: 25,979 rows, 7% empty, 3 distinct, range 0 .. 2
        values: '1' (24,146) = Goalkeeper's lateral grid slot; '0' (11); '2' (1) = Lateral grid slot within player's row
      - HOME_PLAYER_X10 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (9,696) = Lateral grid slot within player's row; '7' (6,357) = Lateral grid slot within player's row; '5' (5,522) = Lateral grid slot within player's row; '9' (921) = Lateral grid slot within player's row; '6' (874) = Lateral grid slot within player's row; '8' (682) = Lateral grid slot within player's row; '3' (76) = Lateral grid slot within player's row; '1' (10) = Lateral grid slot within player's row; '2' (9) = Lateral grid slot within player's row
      - HOME_PLAYER_X11 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 1 .. 7
        values: '6' (9,796) = Lateral grid slot within player's row; '5' (9,571) = Lateral grid slot within player's row; '7' (4,654) = Lateral grid slot within player's row; '4' (65) = Lateral grid slot within player's row; '3' (59) = Lateral grid slot within player's row; '1' (2) = Lateral grid slot within player's row
      - HOME_PLAYER_X2 (NUMBER)
        observed: 25,979 rows, 7% empty, 9 distinct, range 0 .. 8
        values: '2' (22,229) = Lateral grid slot within player's row; '3' (1,414) = Lateral grid slot within player's row; '1' (258) = Lateral grid slot within player's row; '4' (188) = Lateral grid slot within player's row; '6' (31) = Lateral grid slot within player's row; '8' (19) = Lateral grid slot within player's row; '0' (11); '5' (6) = Lateral grid slot within player's row; '7' (2) = Lateral grid slot within player's row
      - HOME_PLAYER_X3 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 1 .. 8
        values: '4' (22,575) = Lateral grid slot within player's row; '5' (920) = Lateral grid slot within player's row; '6' (274) = Lateral grid slot within player's row; '3' (257) = Lateral grid slot within player's row; '8' (70) = Lateral grid slot within player's row; '2' (33) = Lateral grid slot within player's row; '7' (17) = Lateral grid slot within player's row; '1' (1) = Lateral grid slot within player's row
      - HOME_PLAYER_X4 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 2 .. 8
        values: '6' (21,967) = Lateral grid slot within player's row; '7' (1,409) = Lateral grid slot within player's row; '8' (313) = Lateral grid slot within player's row; '5' (264) = Lateral grid slot within player's row; '2' (93) = Lateral grid slot within player's row; '4' (92) = Lateral grid slot within player's row; '3' (9) = Lateral grid slot within player's row
      - HOME_PLAYER_X5 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '8' (22,056) = Lateral grid slot within player's row; '1' (796) = Lateral grid slot within player's row; '2' (690) = Lateral grid slot within player's row; '7' (253) = Lateral grid slot within player's row; '6' (175) = Lateral grid slot within player's row; '4' (120) = Lateral grid slot within player's row; '5' (27) = Lateral grid slot within player's row; '3' (24) = Lateral grid slot within player's row; '9' (6) = Lateral grid slot within player's row
      - HOME_PLAYER_X6 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (7,549) = Lateral grid slot within player's row; '2' (7,245) = Lateral grid slot within player's row; '3' (6,034) = Lateral grid slot within player's row; '5' (1,960) = Lateral grid slot within player's row; '1' (932) = Lateral grid slot within player's row; '9' (255) = Lateral grid slot within player's row; '6' (121) = Lateral grid slot within player's row; '7' (37) = Lateral grid slot within player's row; '8' (14) = Lateral grid slot within player's row
      - HOME_PLAYER_X7 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (8,073) = Lateral grid slot within player's row; '6' (7,526) = Lateral grid slot within player's row; '5' (5,998) = Lateral grid slot within player's row; '3' (1,543) = Lateral grid slot within player's row; '2' (796) = Lateral grid slot within player's row; '7' (161) = Lateral grid slot within player's row; '8' (41) = Lateral grid slot within player's row; '9' (7) = Lateral grid slot within player's row; '1' (2) = Lateral grid slot within player's row
      - HOME_PLAYER_X8 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '6' (8,069) = Lateral grid slot within player's row; '3' (6,302) = Lateral grid slot within player's row; '7' (5,991) = Lateral grid slot within player's row; '5' (1,603) = Lateral grid slot within player's row; '8' (828) = Lateral grid slot within player's row; '4' (747) = Lateral grid slot within player's row; '2' (584) = Lateral grid slot within player's row; '9' (17) = Lateral grid slot within player's row; '1' (6) = Lateral grid slot within player's row
      - HOME_PLAYER_X9 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '8' (7,757) = Lateral grid slot within player's row; '5' (7,686) = Lateral grid slot within player's row; '3' (4,738) = Lateral grid slot within player's row; '7' (1,524) = Lateral grid slot within player's row; '4' (826) = Lateral grid slot within player's row; '9' (809) = Lateral grid slot within player's row; '6' (756) = Lateral grid slot within player's row; '2' (45) = Lateral grid slot within player's row; '1' (6) = Lateral grid slot within player's row
      - HOME_PLAYER_Y1 (NUMBER)
        observed: 25,979 rows, 7% empty, 3 distinct, range 0 .. 3
        values: '1' (24,146) = Goalkeeper depth row; '0' (11); '3' (1) = Defensive line depth row
      - HOME_PLAYER_Y10 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 11
        values: '10' (13,568) = Attacking line depth row, close to opponent goal; '8' (7,083) = Advanced midfield depth row; '9' (1,516) = Attacking-midfield depth row; '7' (1,188) = Midfield depth row; '11' (711) = Front-most attacking depth row; '6' (80) = Midfield depth row, deeper; '3' (1) = Defensive line depth row
      - HOME_PLAYER_Y11 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 4 distinct, range 1 .. 11
        values: '10' (13,567) = Attacking line depth row, close to opponent goal; '11' (10,577) = Front-most attacking depth row; '1' (2) = Goalkeeper depth row; '3' (1) = Defensive line depth row
      - HOME_PLAYER_Y2 (NUMBER)
        observed: 25,979 rows, 7% empty, 2 distinct, range 0 .. 3
        values: '3' (24,147) = Defensive line depth row; '0' (11)
      - HOME_PLAYER_Y3 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 3 .. 5
        values: '3' (24,146) = Defensive line depth row; '5' (1) = Deep midfield depth row
      - HOME_PLAYER_Y4 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 3 .. 5
        values: '3' (24,142) = Defensive line depth row; '5' (5) = Deep midfield depth row
      - HOME_PLAYER_Y5 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 5 distinct, range 3 .. 8
        values: '3' (22,691) = Defensive line depth row; '7' (1,403) = Midfield depth row; '5' (45) = Deep midfield depth row; '6' (7) = Midfield depth row, deeper; '8' (1) = Advanced midfield depth row
      - HOME_PLAYER_Y6 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 3 .. 9
        values: '7' (14,027) = Midfield depth row; '6' (7,967) = Midfield depth row, deeper; '5' (1,793) = Deep midfield depth row; '3' (288) = Defensive line depth row; '8' (69) = Advanced midfield depth row; '9' (3) = Attacking-midfield depth row
      - HOME_PLAYER_Y7 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 3 .. 9
        values: '7' (15,634) = Midfield depth row; '6' (7,016) = Midfield depth row, deeper; '5' (795) = Deep midfield depth row; '8' (694) = Advanced midfield depth row; '9' (5) = Attacking-midfield depth row; '3' (3) = Defensive line depth row
      - HOME_PLAYER_Y8 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        values: '7' (15,943) = Midfield depth row; '8' (7,194) = Advanced midfield depth row; '6' (519) = Midfield depth row, deeper; '5' (463) = Deep midfield depth row; '9' (21) = Attacking-midfield depth row; '3' (6) = Defensive line depth row; '10' (1) = Attacking line depth row, close to opponent goal
      - HOME_PLAYER_Y9 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 1 .. 10
        values: '7' (10,024) = Midfield depth row; '8' (8,041) = Advanced midfield depth row; '10' (4,772) = Attacking line depth row, close to opponent goal; '9' (1,247) = Attacking-midfield depth row; '6' (62) = Midfield depth row, deeper; '1' (1) = Goalkeeper depth row
      - HOME_TEAM_API_ID (NUMBER): home team api id; the id of the home team api (confirmed by a person)
        observed: 25,979 rows, 0% empty, 299 distinct, range 1601 .. 274581
      - HOME_TEAM_GOAL (NUMBER) [unit: goals]: home team goal; the goal of the home team (confirmed by a person)
        observed: 25,979 rows, 0% empty, 11 distinct, range 0 .. 10, unit goals
        values: '1' (8,400) = Home team scored one goal; '2' (6,339) = Home team scored two goals; '0' (5,896) = Home team scored no goals; '3' (3,288) = Home team scored three goals; '4' (1,385) = Home team scored four goals; '5' (457) = Home team scored five goals; '6' (161) = Home team scored six goals; '7' (38) = Home team scored seven goals; '8' (9) = Home team scored eight goals; '9' (4) = Home team scored nine goals; '10' (2) = Home team scored ten goals
      - ID (NUMBER): the unique id for matches (confirmed by a person)
        observed: 25,979 rows, 0% empty, 25,979 distinct, range 1 .. 25979
      - IWA (BINARY_DOUBLE)
        observed: 25,979 rows, 13.3% empty, 159 distinct, range 1.1 .. 25
      - IWD (BINARY_DOUBLE)
        observed: 25,979 rows, 13.3% empty, 73 distinct, range 1.5 .. 11
      - IWH (BINARY_DOUBLE)
        observed: 25,979 rows, 13.3% empty, 147 distinct, range 1.03 .. 20
      - LBA (BINARY_DOUBLE)
        observed: 25,979 rows, 13.2% empty, 128 distinct, range 1.1 .. 51
      - LBD (BINARY_DOUBLE)
        observed: 25,979 rows, 13.2% empty, 72 distinct, range 1.4 .. 19
      - LBH (BINARY_DOUBLE)
        observed: 25,979 rows, 13.2% empty, 129 distinct, range 1.04 .. 26
      - LEAGUE_ID (NUMBER): league id (confirmed by a person)
        observed: 25,979 rows, 0% empty, 11 distinct, range 1 .. 24558
      - MATCH_API_ID (NUMBER): match api id; the id of the match api (confirmed by a person)
        observed: 25,979 rows, 0% empty, 25,979 distinct, range 483129 .. 2216672
      - POSSESSION (CLOB): The duration from a player taking over the ball in the match (confirmed by a person)
        observed: 25,979 rows, 45.3% empty, 8,420 distinct, range <possession /> .. <possession><value><comment>92</comment><stats><homepos>92</...
      - PSA (BINARY_DOUBLE)
        observed: 25,979 rows, 57% empty, 1,475 distinct, range 1.09 .. 47.5
      - PSD (BINARY_DOUBLE)
        observed: 25,979 rows, 57% empty, 665 distinct, range 2.2 .. 29
      - PSH (BINARY_DOUBLE)
        observed: 25,979 rows, 57% empty, 948 distinct, range 1.04 .. 36
      - SEASON (CLOB): the season of the match (confirmed by a person)
        observed: 25,979 rows, 0% empty, 8 distinct, range 2008/2009 .. 2015/2016
        values: '2008/2009' (3,326) = Football season running August 2008 to May 2009; '2015/2016' (3,326) = Football season running August 2015 to May 2016; '2014/2015' (3,325) = Football season running August 2014 to May 2015; '2010/2011' (3,260) = Football season running August 2010 to May 2011; '2012/2013' (3,260) = Football season running August 2012 to May 2013; '2009/2010' (3,230) = Football season running August 2009 to May 2010; '2011/2012' (3,220) = Football season running August 2011 to May 2012; '2013/2014' (3,032) = Football season running August 2013 to May 2014
      - SHOTOFF (CLOB): shot off; the shot off goal of the match, which is the opposite of shot on (confirmed by a person)
        observed: 25,979 rows, 45.3% empty, 8,464 distinct, range <shotoff /> .. <shotoff><value><stats><shotoff>1</shotoff></stats><event_in...
      - SHOTON (CLOB): shot on; the shot on goal of the match. Values: commonsense reasoning: A shot on goal is a shot that enters the goal or would have entered the goal if it had not been blocked by the goalkeeper or another defensive player. (confirmed by a person)
        observed: 25,979 rows, 45.3% empty, 8,464 distinct, range <shoton /> .. <shoton><value><stats><shoton>1</shoton></stats><event_incid...
      - SJA (BINARY_DOUBLE)
        observed: 25,979 rows, 34.2% empty, 132 distinct, range 1.1 .. 41
      - SJD (BINARY_DOUBLE)
        observed: 25,979 rows, 34.2% empty, 79 distinct, range 1.4 .. 15
      - SJH (BINARY_DOUBLE)
        observed: 25,979 rows, 34.2% empty, 137 distinct, range 1.04 .. 23
      - STAGE (NUMBER): the stage of the match (confirmed by a person)
        observed: 25,979 rows, 0% empty, 38 distinct, range 1 .. 38
      - VCA (BINARY_DOUBLE)
        observed: 25,979 rows, 13.1% empty, 151 distinct, range 1.08 .. 67
      - VCD (BINARY_DOUBLE)
        observed: 25,979 rows, 13.1% empty, 82 distinct, range 1.62 .. 26
      - VCH (BINARY_DOUBLE)
        observed: 25,979 rows, 13.1% empty, 160 distinct, range 1.03 .. 36
      - WHA (BINARY_DOUBLE)
        observed: 25,979 rows, 13.1% empty, 136 distinct, range 1.08 .. 51
      - WHD (BINARY_DOUBLE)
        observed: 25,979 rows, 13.1% empty, 78 distinct, range 1.02 .. 17
      - WHH (BINARY_DOUBLE)
        observed: 25,979 rows, 13.1% empty, 125 distinct, range 1.02 .. 26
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
        expr: "COUNT(MATCH_API_ID)"
        synonyms: [match count, number of matches, games played]
        desc: "Count of individual matches recorded in the table."
      - id: distinct_teams
        expr: "COUNT(DISTINCT HOME_TEAM_API_ID)"
        synonyms: [team count, number of teams, unique teams]
        desc: "Count of unique home team API IDs appearing in the matches."
      - id: distinct_leagues
        expr: "COUNT(DISTINCT LEAGUE_ID)"
        synonyms: [league count, number of leagues]
        desc: "Count of unique league identifiers covered by the matches."
      - id: total_home_goals
        expr: "SUM(HOME_TEAM_GOAL)"
        synonyms: [home goals, goals scored at home]
        desc: "Sum of goals scored by home teams across all matches."
      - id: total_away_goals
        expr: "SUM(AWAY_TEAM_GOAL)"
        synonyms: [away goals, goals scored away]
        desc: "Sum of goals scored by away teams across all matches."
      - id: total_goals
        expr: "SUM(HOME_TEAM_GOAL + AWAY_TEAM_GOAL)"
        synonyms: [goals scored, combined goals, aggregate goals]
        desc: "Sum of goals scored by both teams across all matches."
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
      - id: home_wins
        expr: "COUNT(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 END)"
        synonyms: [home victories, home team wins]
        desc: "Count of matches where the home team scored more goals than the away team."
      - id: away_wins
        expr: "COUNT(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 END)"
        synonyms: [away victories, away team wins]
        desc: "Count of matches where the away team scored more goals than the home team."
      - id: draws
        expr: "COUNT(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 END)"
        synonyms: [tied matches, level matches]
        desc: "Count of matches where both teams scored the same number of goals."
      - id: home_win_rate
        expr: "CAST(COUNT(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 END) * 1.0 AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [home win percentage, home advantage rate, home victory rate]
        desc: "Share of matches won by the home team."
      - id: away_win_rate
        expr: "CAST(COUNT(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 END) * 1.0 AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [away win percentage, away victory rate]
        desc: "Share of matches won by the away team."
      - id: draw_rate
        expr: "CAST(COUNT(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 END) * 1.0 AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [draw percentage, tie rate]
        desc: "Share of matches ending in a draw."
      - id: home_clean_sheets
        expr: "COUNT(CASE WHEN AWAY_TEAM_GOAL = 0 THEN 1 END)"
        synonyms: [home shutouts, away scoreless matches]
        desc: "Count of matches where the away team failed to score, meaning the home team kept a clean sheet."
      - id: away_clean_sheets
        expr: "COUNT(CASE WHEN HOME_TEAM_GOAL = 0 THEN 1 END)"
        synonyms: [away shutouts, home scoreless matches]
        desc: "Count of matches where the home team failed to score, meaning the away team kept a clean sheet."
      - id: both_teams_scored_matches
        expr: "COUNT(CASE WHEN HOME_TEAM_GOAL > 0 AND AWAY_TEAM_GOAL > 0 THEN 1 END)"
        synonyms: [BTTS matches, matches with both teams scoring]
        desc: "Count of matches in which both the home and away teams scored at least one goal."
      - id: both_teams_scored_rate
        expr: "CAST(COUNT(CASE WHEN HOME_TEAM_GOAL > 0 AND AWAY_TEAM_GOAL > 0 THEN 1 END) * 1.0 AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [BTTS rate, both teams to score percentage]
        desc: "Share of matches in which both teams scored at least one goal."
      - id: avg_goal_margin
        expr: "AVG(HOME_TEAM_GOAL - AWAY_TEAM_GOAL)"
        synonyms: [average goal difference, home goal margin, average score margin]
        desc: "Average goal difference from the home team perspective (home goals minus away goals). Positive values indicate home advantage."
      - id: avg_b365_home_odds
        expr: "AVG(B365H)"
        synonyms: [average home odds, Bet365 home price]
        desc: "Average Bet365 decimal odds for a home win across matches with odds available."
      - id: avg_b365_draw_odds
        expr: "AVG(B365D)"
        synonyms: [average draw odds, Bet365 draw price]
        desc: "Average Bet365 decimal odds for a draw across matches with odds available."
      - id: avg_b365_away_odds
        expr: "AVG(B365A)"
        synonyms: [average away odds, Bet365 away price]
        desc: "Average Bet365 decimal odds for an away win across matches with odds available."
  - table_name: Player
    name: "European Football Player Profiles"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - BIRTHDAY (CLOB): the player's birthday. Values: e.g. 1992-02-29 00:00:00 commonsense reasoning: Player A is older than player B means that A's birthday is earlier than B's (confirmed by a person)
        observed: 11,060 rows, 0% empty, 5,762 distinct
      - HEIGHT (NUMBER) [unit: cm]: the player's height (confirmed by a person)
        observed: 11,060 rows, 0% empty, 20 distinct, range 157.48 .. 208.28, unit cm
        values: '182.88' (1,954) = Player height of 182.88 cm, i.e. 72 inches; '177.8' (1,489) = Player height of 177.8 cm, i.e. 70 inches; '180.34' (1,388) = Player height of 180.34 cm, i.e. 71 inches; '187.96' (1,305) = Player height of 187.96 cm, i.e. 74 inches; '185.42' (1,278) = Player height of 185.42 cm, i.e. 73 inches; '175.26' (1,188) = Player height of 175.26 cm, i.e. 69 inches; '190.5' (652) = Player height of 190.5 cm, i.e. 75 inches; '172.72' (530) = Player height of 172.72 cm, i.e. 68 inches; '193.04' (470) = Player height of 193.04 cm, i.e. 76 inches; '170.18' (403) = Player height of 170.18 cm, i.e. 67 inches; '195.58' (129) = Player height of 195.58 cm, i.e. 77 inches; '167.64' (118) = Player height of 167.64 cm, i.e. 66 inches; '165.1' (62) = Player height of 165.1 cm, i.e. 65 inches; '198.12' (60) = Player height of 198.12 cm, i.e. 78 inches; '203.2' (12) = Player height of 203.2 cm, i.e. 80 inches; '200.66' (9) = Player height of 200.66 cm, i.e. 79 inches; '162.56' (9) = Player height of 162.56 cm, i.e. 64 inches; '160.02' (2) = Player height of 160.02 cm, i.e. 63 inches; '157.48' (1) = Player height of 157.48 cm, i.e. 62 inches; '208.28' (1) = Player height of 208.28 cm, i.e. 82 inches
      - ID (NUMBER): the unique id for players (confirmed by a person)
        observed: 11,060 rows, 0% empty, 11,060 distinct, range 1 .. 11075
      - PLAYER_API_ID (NUMBER): player api id; the id of the player api (confirmed by a person)
        observed: 11,060 rows, 0% empty, 11,060 distinct, range 2625 .. 750584
      - PLAYER_FIFA_API_ID (NUMBER): player federation international football association api id; the id of the player fifa api (confirmed by a person)
        observed: 11,060 rows, 0% empty, 11,060 distinct, range 2 .. 234141
      - PLAYER_NAME (CLOB): player name (confirmed by a person)
        observed: 11,060 rows, 0% empty, 10,848 distinct
      - WEIGHT (NUMBER) [unit: kg]: the player's weight (confirmed by a person)
        observed: 11,060 rows, 0% empty, 50 distinct, range 117 .. 243, unit kg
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
        desc: "The body weight of the player as recorded in the source data."
      - id: HEIGHT
        expr: "AVG(HEIGHT)"
        synonyms: [player height, stature, body height]
        desc: "The standing height of the player as recorded in the source data."
      - id: player_count
        expr: "COUNT(ID)"
        synonyms: [number of players, total players, player records]
        desc: "Total number of player records in the registry."
      - id: distinct_internal_player_count
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [unique players, distinct player api ids]
        desc: "Number of unique players by internal API identifier."
      - id: distinct_fifa_player_count
        expr: "COUNT(DISTINCT PLAYER_FIFA_API_ID)"
        synonyms: [unique fifa players, distinct fifa ids]
        desc: "Number of unique players by FIFA API identifier."
      - id: distinct_player_name_count
        expr: "COUNT(DISTINCT PLAYER_NAME)"
        synonyms: [unique player names, distinct names]
        desc: "Number of unique player full names in the registry. May be lower than the player count when different players share a name."
      - id: avg_weight_kg
        expr: "AVG(WEIGHT)"
        synonyms: [mean weight, average player weight, avg body weight]
        desc: "Average body weight of players in kilograms."
      - id: min_weight_kg
        expr: "MIN(WEIGHT)"
        synonyms: [lightest player, lowest weight]
        desc: "Lightest recorded player weight in kilograms."
      - id: max_weight_kg
        expr: "MAX(WEIGHT)"
        synonyms: [heaviest player, highest weight]
        desc: "Heaviest recorded player weight in kilograms."
      - id: avg_height_cm
        expr: "AVG(HEIGHT)"
        synonyms: [mean height, average player height, avg stature]
        desc: "Average standing height of players in centimeters."
      - id: avg_height_inches
        expr: "AVG(CAST(HEIGHT AS REAL) / 2.54)"
        synonyms: [mean height inches, average height in]
        desc: "Average standing height of players converted from centimeters to inches (1 inch = 2.54 cm)."
      - id: min_height_cm
        expr: "MIN(HEIGHT)"
        synonyms: [shortest player, lowest height]
        desc: "Shortest recorded player height in centimeters."
      - id: max_height_cm
        expr: "MAX(HEIGHT)"
        synonyms: [tallest player, highest height]
        desc: "Tallest recorded player height in centimeters."
  - table_name: Player_Attributes
    name: "Football Player Performance Attributes"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ACCELERATION (NUMBER): the player's acceleration score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 86 distinct, range 10 .. 97
      - AGGRESSION (NUMBER): the player's aggression score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 91 distinct, range 6 .. 97
      - AGILITY (NUMBER): the player's agility. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 1.5% empty, 81 distinct, range 11 .. 96
      - ATTACKING_WORK_RATE (CLOB): attacking work rate; the player's attacking work rate. Values: commonsense reasoning:  high: implies that the player is going to be in all of your attack moves  medium: implies that the player will select the attack actions he will join in  low: remain in his position while the team attacks (confirmed by a person)
        observed: 183,978 rows, 1.8% empty, 8 distinct, range None .. y
        values: 'medium' (125,070) = Moderate effort in attacking duties; 'high' (42,823) = Intense effort in attacking duties; 'low' (8,569) = Minimal effort in attacking duties; 'None' (3,639) = No attacking work rate recorded; 'norm' (348) = Likely truncated 'normal' rating; 'y' (106); 'le' (104); 'stoc' (89)
      - BALANCE (NUMBER): the player's balance score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 1.5% empty, 81 distinct, range 12 .. 96
      - BALL_CONTROL (NUMBER): ball control; the player's ball control score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 93 distinct, range 5 .. 97
      - CROSSING (NUMBER): the player's crossing score. Values: commonsense reasoning: Cross is a long pass into the opponent's goal towards the header of sixth-yard teammate. The crossing score is between 0-100 which measures the tendency/frequency of crosses in the box. Higher potential score means that the player performs better in crossing actions. (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 1 .. 95
      - CURVE (NUMBER): the player's curve score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 1.5% empty, 92 distinct, range 2 .. 94
      - date (CLOB): date. Values: e.g. 2016-02-18 00:00:00 (confirmed by a person)
        observed: 183,978 rows, 0% empty, 197 distinct, range 2007-02-22 00:00:00 .. 2016-07-07 00:00:00, format YYYY-MM-DD hh:mm:ss
      - DEFENSIVE_WORK_RATE (CLOB): the player's defensive work rate. Values: commonsense reasoning:  high: remain in his position and defense while the team attacks  medium: implies that the player will select the defensive actions he will join in  low: implies that the player is going to be in all of your attack moves instead of defensing (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 19 distinct, range 0 .. tocky
        values: 'medium' (130,846) = Moderate effort in defensive duties; 'high' (27,041) = Intense effort in defensive duties; 'low' (18,432) = Minimal effort in defensive duties; '_0' (2,394); 'o' (1,550); '1' (441); 'ormal' (348) = Likely truncated 'normal' rating; '2' (342); '3' (258); '5' (234); '7' (217); '0' (197); '6' (197); '9' (152); '4' (116); 'es' (106); 'ean' (104); 'tocky' (89); '8' (78)
      - DRIBBLING (NUMBER): the player's dribbling score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 97 distinct, range 1 .. 97
      - FINISHING (NUMBER): the player's finishing rate. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 97 distinct, range 1 .. 97
      - FREE_KICK_ACCURACY (NUMBER): free kick accuracy; the player's free kick accuracy. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 97 distinct, range 1 .. 97
      - GK_DIVING (NUMBER): goalkeep diving; the player's goalkeep diving score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 93 distinct, range 1 .. 94
      - GK_HANDLING (NUMBER): goalkeep handling; the player's goalkeep diving score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 90 distinct, range 1 .. 93
      - GK_KICKING (NUMBER): goalkeep kicking; the player's goalkeep kicking score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 97 distinct, range 1 .. 97
      - GK_POSITIONING (NUMBER): goalkeep positioning; the player's goalkeep positioning score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 94 distinct, range 1 .. 96
      - GK_REFLEXES (NUMBER): goalkeep reflexes; the player's goalkeep reflexes score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 92 distinct, range 1 .. 96
      - HEADING_ACCURACY (NUMBER): heading accuracy; the player's heading accuracy. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 96 distinct, range 1 .. 98
      - ID (NUMBER): the unique id for players (confirmed by a person)
        observed: 183,978 rows, 0% empty, 183,978 distinct, range 1 .. 183978
      - INTERCEPTIONS (NUMBER): the player's interceptions score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 96 distinct, range 1 .. 96
      - JUMPING (NUMBER): the player's jumping score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 1.5% empty, 79 distinct, range 14 .. 96
      - LONG_PASSING (NUMBER): long passing; the player's long passing score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 3 .. 97
      - LONG_SHOTS (NUMBER): long shots; the player's long shots score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 96 distinct, range 1 .. 96
      - MARKING (NUMBER): the player's markingscore. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 1 .. 96
      - OVERALL_RATING (NUMBER): the overall rating of the player. Values: commonsense reasoning: The rating is between 0-100 which is calculated by FIFA. Higher overall rating means the player has a stronger overall strength. (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 61 distinct, range 33 .. 94
      - PENALTIES (NUMBER): the player's penalties score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 94 distinct, range 2 .. 96
      - PLAYER_API_ID (NUMBER): player api id; the id of the player api (confirmed by a person)
        observed: 183,978 rows, 0% empty, 11,060 distinct, range 2625 .. 750584
      - PLAYER_FIFA_API_ID (NUMBER): player federation international football association api id; the id of the player fifa api (confirmed by a person)
        observed: 183,978 rows, 0% empty, 11,062 distinct, range 2 .. 234141
      - POSITIONING (NUMBER): the player's positioning score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 2 .. 96
      - POTENTIAL (NUMBER): potential of the player. Values: commonsense reasoning: The potential score is between 0-100 which is calculated by FIFA. Higher potential score means that the player has more potential (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 56 distinct, range 39 .. 97
      - PREFERRED_FOOT (CLOB): preferred foot; the player's preferred foot when attacking. Values: right/ left (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 2 distinct, range left .. right
        values: 'right' (138,409) = Player favors kicking with right foot; 'left' (44,733) = Player favors kicking with left foot
      - REACTIONS (NUMBER): the player's reactions score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 78 distinct, range 17 .. 96
      - SHORT_PASSING (NUMBER): short passing; the player's short passing score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 3 .. 97
      - SHOT_POWER (NUMBER): shot power; the player's shot power. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 96 distinct, range 2 .. 97
      - SLIDING_TACKLE (NUMBER): sliding tackle; the player's sliding tackle score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 1.5% empty, 94 distinct, range 2 .. 95
      - SPRINT_SPEED (NUMBER): sprint speed; the player's sprint speed. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 85 distinct, range 12 .. 97
      - STAMINA (NUMBER): the player's stamina score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 84 distinct, range 10 .. 96
      - STANDING_TACKLE (NUMBER): standing tackle; the player's standing tackle score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 95 distinct, range 1 .. 95
      - STRENGTH (NUMBER): the player's strength score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 82 distinct, range 10 .. 96
      - VISION (NUMBER): the player's vision score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 1.5% empty, 97 distinct, range 1 .. 97
      - VOLLEYS (NUMBER): the player's volley score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 1.5% empty, 93 distinct, range 1 .. 93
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
        synonyms: [goalkeeper reflexes, keeper reaction rating, reflex score]
        desc: "Rating of a goalkeeper's ability to react quickly to close-range shots and saves."
      - id: GK_POSITIONING
        expr: "AVG(GK_POSITIONING)"
        synonyms: [goalkeeper positioning, keeper positioning score, goal positioning rating]
        desc: "Rating of a goalkeeper's ability to place themselves correctly relative to the ball and goal."
      - id: GK_KICKING
        expr: "AVG(GK_KICKING)"
        synonyms: [goalkeeper kicking, keeper distribution rating, goal kick ability]
        desc: "Rating of a goalkeeper's accuracy and power when distributing the ball by kicking."
      - id: GK_HANDLING
        expr: "AVG(GK_HANDLING)"
        synonyms: [goalkeeper handling, keeper catching rating, ball handling score]
        desc: "Rating of a goalkeeper's ability to catch and hold the ball securely."
      - id: GK_DIVING
        expr: "AVG(GK_DIVING)"
        synonyms: [goalkeeper diving, keeper dive rating, diving save ability]
        desc: "Rating of a goalkeeper's ability to dive across the goal to stop shots."
      - id: SLIDING_TACKLE
        expr: "AVG(SLIDING_TACKLE)"
        synonyms: [slide tackling, sliding tackle skill, slide challenge rating]
        desc: "Rating of a player's ability to win the ball by sliding into an opponent."
      - id: STANDING_TACKLE
        expr: "AVG(STANDING_TACKLE)"
        synonyms: [standing tackling, upright tackle rating, tackle skill]
        desc: "Rating of a player's ability to win the ball by tackling without sliding."
      - id: MARKING
        expr: "AVG(MARKING)"
        synonyms: [man marking, defensive marking, opponent marking rating]
        desc: "Rating of a player's ability to track and stay close to an opponent to prevent them receiving the ball."
      - id: PENALTIES
        expr: "AVG(PENALTIES)"
        synonyms: [penalty kick skill, spot kick rating, penalty taking ability]
        desc: "Rating of a player's skill and composure when taking penalty kicks."
      - id: VISION
        expr: "AVG(VISION)"
        synonyms: [field awareness, game vision, passing vision score]
        desc: "Rating of a player's awareness of teammates and space on the pitch to make passes."
      - id: POSITIONING
        expr: "AVG(POSITIONING)"
        synonyms: [field positioning, off-ball positioning, spatial positioning rating]
        desc: "Rating of a player's ability to find advantageous spaces on the pitch during play."
      - id: INTERCEPTIONS
        expr: "AVG(INTERCEPTIONS)"
        synonyms: [pass interception, ball interception skill, reading the game rating]
        desc: "Rating of a player's ability to anticipate and cut out passes from opponents."
      - id: AGGRESSION
        expr: "AVG(AGGRESSION)"
        synonyms: [physical aggression, tackling intensity, combative rating]
        desc: "Rating of a player's willingness and intensity in challenging for the ball."
      - id: LONG_SHOTS
        expr: "AVG(LONG_SHOTS)"
        synonyms: [long range shooting, outside-the-box shooting, distance shooting rating]
        desc: "Rating of a player's ability to score or shoot accurately from outside the penalty area."
      - id: STRENGTH
        expr: "AVG(STRENGTH)"
        synonyms: [physical strength, physicality rating, power rating]
        desc: "Rating of a player's physical power for shielding, holding off opponents, and winning contests."
      - id: STAMINA
        expr: "AVG(STAMINA)"
        synonyms: [endurance, fitness rating, match fitness]
        desc: "Rating of a player's ability to sustain physical effort throughout a match."
      - id: JUMPING
        expr: "AVG(JUMPING)"
        synonyms: [vertical leap, aerial ability, jump height rating]
        desc: "Rating of a player's vertical leap for heading and aerial contests."
      - id: SHOT_POWER
        expr: "AVG(SHOT_POWER)"
        synonyms: [shooting power, striking power, shot strength]
        desc: "Rating of the force a player can generate when striking the ball on goal."
      - id: BALANCE
        expr: "AVG(BALANCE)"
        synonyms: [body balance, stability rating, physical equilibrium]
        desc: "Rating of a player's stability and ability to remain upright when challenged or changing direction."
      - id: REACTIONS
        expr: "AVG(REACTIONS)"
        synonyms: [reaction speed, response time rating, reflex speed]
        desc: "Rating of a player's speed in responding to changes in the game situation."
      - id: AGILITY
        expr: "AVG(AGILITY)"
        synonyms: [quickness, nimbleness, movement agility]
        desc: "Rating of a player's ability to move quickly and change direction with control."
      - id: SPRINT_SPEED
        expr: "AVG(SPRINT_SPEED)"
        synonyms: [running speed, top speed, pace rating]
        desc: "Rating of a player's maximum running speed over a short distance."
      - id: ACCELERATION
        expr: "AVG(ACCELERATION)"
        synonyms: [burst speed, explosiveness, initial speed rating]
        desc: "Rating of how quickly a player can reach top speed from a standing or slow start."
      - id: BALL_CONTROL
        expr: "AVG(BALL_CONTROL)"
        synonyms: [first touch, ball handling, touch rating]
        desc: "Rating of a player's ability to receive, trap, and keep possession of the ball."
      - id: LONG_PASSING
        expr: "AVG(LONG_PASSING)"
        synonyms: [long ball accuracy, distance passing, long pass rating]
        desc: "Rating of a player's accuracy when delivering passes over long distances."
      - id: FREE_KICK_ACCURACY
        expr: "AVG(FREE_KICK_ACCURACY)"
        synonyms: [set piece accuracy, free kick skill, dead ball accuracy]
        desc: "Rating of a player's precision when taking free kicks."
      - id: CURVE
        expr: "AVG(CURVE)"
        synonyms: [ball curl, swerve rating, bending ability]
        desc: "Rating of a player's ability to bend the ball in flight when shooting or passing."
      - id: DRIBBLING
        expr: "AVG(DRIBBLING)"
        synonyms: [ball carrying, running with the ball, dribble skill]
        desc: "Rating of a player's ability to carry the ball past opponents while maintaining control."
      - id: VOLLEYS
        expr: "AVG(VOLLEYS)"
        synonyms: [volley skill, aerial strike rating, half-volley ability]
        desc: "Rating of a player's ability to strike the ball accurately before it touches the ground."
      - id: SHORT_PASSING
        expr: "AVG(SHORT_PASSING)"
        synonyms: [short pass accuracy, ground passing, short passing rating]
        desc: "Rating of a player's accuracy when delivering passes over short distances."
      - id: HEADING_ACCURACY
        expr: "AVG(HEADING_ACCURACY)"
        synonyms: [header accuracy, heading precision, aerial accuracy]
        desc: "Rating of a player's precision when directing the ball with their head."
      - id: FINISHING
        expr: "AVG(FINISHING)"
        synonyms: [goal scoring ability, shooting accuracy, chance conversion]
        desc: "Rating of a player's composure and accuracy when converting chances into goals."
      - id: CROSSING
        expr: "AVG(CROSSING)"
        synonyms: [cross accuracy, wide delivery, wing play rating]
        desc: "Rating of a player's accuracy when delivering crosses from wide areas into the penalty box."
      - id: POTENTIAL
        expr: "AVG(POTENTIAL)"
        synonyms: [ceiling rating, maximum ability, growth potential]
        desc: "Rating estimating the maximum overall ability a player is expected to reach in their career."
      - id: OVERALL_RATING
        expr: "AVG(OVERALL_RATING)"
        synonyms: [overall score, player rating, general ability]
        desc: "Composite score summarizing a player's overall ability at the time of the record."
      - id: player_count
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [unique players, player count, number of players]
        desc: "Number of unique players with at least one attribute rating record."
      - id: attribute_record_count
        expr: "COUNT(ID)"
        synonyms: [rating records, record count, number of evaluations]
        desc: "Number of player attribute rating records (one per player per recorded date)."
      - id: avg_overall_rating
        expr: "AVG(OVERALL_RATING)"
        synonyms: [average overall, mean overall rating, avg overall score]
        desc: "Average composite overall ability score across records."
      - id: max_overall_rating
        expr: "MAX(OVERALL_RATING)"
        synonyms: [max overall, highest overall rating, peak overall]
        desc: "Highest composite overall ability score recorded."
      - id: avg_potential
        expr: "AVG(POTENTIAL)"
        synonyms: [mean potential, avg potential rating, potential score]
        desc: "Average estimated maximum career ability score across records."
      - id: avg_potential_gap
        expr: "AVG(POTENTIAL - OVERALL_RATING)"
        synonyms: [growth potential, development headroom, potential minus overall]
        desc: "Average difference between estimated potential and current overall rating; higher values indicate more room for development."
      - id: pct_elite_records
        expr: "CAST(SUM(CASE WHEN OVERALL_RATING >= 85 THEN 1 ELSE 0 END) * 1.0 AS REAL) / COUNT(OVERALL_RATING)"
        synonyms: [elite percentage, share of top-rated records, elite rate]
        desc: "Share of records with an overall rating of 85 or higher."
      - id: avg_goalkeeper_score
        expr: "AVG(CAST((GK_REFLEXES + GK_POSITIONING + GK_KICKING + GK_HANDLING + GK_DIVING) AS REAL) / 5.0)"
        synonyms: [goalkeeper rating, GK average, keeper skill index]
        desc: "Average of the five goalkeeper skill ratings (reflexes, positioning, kicking, handling, diving) per record."
      - id: avg_pace_score
        expr: "AVG(CAST((SPRINT_SPEED + ACCELERATION) AS REAL) / 2.0)"
        synonyms: [speed score, pace index, average speed rating]
        desc: "Average of sprint speed and acceleration ratings per record."
      - id: avg_physical_score
        expr: "AVG(CAST((STRENGTH + STAMINA + JUMPING) AS REAL) / 3.0)"
        synonyms: [fitness score, physical rating, athleticism index]
        desc: "Average of strength, stamina and jumping ratings per record."
      - id: avg_technical_score
        expr: "AVG(CAST((BALL_CONTROL + SHORT_PASSING + DRIBBLING) AS REAL) / 3.0)"
        synonyms: [technical index, skill score, ball skills rating]
        desc: "Average of ball control, short passing and dribbling ratings per record."
      - id: avg_defensive_score
        expr: "AVG(CAST((MARKING + STANDING_TACKLE + SLIDING_TACKLE + INTERCEPTIONS) AS REAL) / 4.0)"
        synonyms: [defending score, defensive rating, defensive index]
        desc: "Average of marking, standing tackle, sliding tackle and interceptions ratings per record."
      - id: avg_finishing_score
        expr: "AVG(CAST((FINISHING + SHOT_POWER + VOLLEYS + HEADING_ACCURACY) AS REAL) / 4.0)"
        synonyms: [attacking finishing score, shooting index, scoring rating]
        desc: "Average of finishing, shot power, volleys and heading accuracy ratings per record."
  - table_name: Team
    name: "European Football Team Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ID (NUMBER): the unique id for teams (confirmed by a person)
        observed: 299 rows, 0% empty, 299 distinct, range 1 .. 51606
      - TEAM_API_ID (NUMBER): team api id; the id of the team api (confirmed by a person)
        observed: 299 rows, 0% empty, 299 distinct, range 1601 .. 274581
      - TEAM_FIFA_API_ID (NUMBER): team federation international football association api id; the id of the team fifa api (confirmed by a person)
        observed: 299 rows, 3.7% empty, 285 distinct, range 1 .. 112513
      - TEAM_LONG_NAME (CLOB): team long name; the team's long name (confirmed by a person)
        observed: 299 rows, 0% empty, 296 distinct, range 1. FC Kaiserslautern .. Śląsk Wrocław
      - TEAM_SHORT_NAME (CLOB): team short name; the team's short name (confirmed by a person)
        observed: 299 rows, 0% empty, 259 distinct, range AAR .. ZWO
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
        synonyms: [number of teams, total teams, team records]
        desc: "Number of team records in the table."
      - id: distinct_team_api_count
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [unique teams, distinct teams, team API count]
        desc: "Number of unique source-data API team identifiers."
      - id: distinct_fifa_team_count
        expr: "COUNT(DISTINCT TEAM_FIFA_API_ID)"
        synonyms: [unique FIFA teams, distinct FIFA IDs]
        desc: "Number of unique FIFA API team identifiers, excluding empty values."
      - id: teams_missing_fifa_id
        expr: "SUM(CASE WHEN TEAM_FIFA_API_ID IS NULL THEN 1 ELSE 0 END)"
        synonyms: [missing FIFA IDs, teams without FIFA ID]
        desc: "Number of team records without a FIFA API identifier."
      - id: fifa_id_coverage_pct
        expr: "CAST(COUNT(TEAM_FIFA_API_ID) * 100.0 AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [FIFA ID completeness, FIFA ID percent populated]
        desc: "Percentage of team records that have a FIFA API identifier."
      - id: distinct_short_name_count
        expr: "COUNT(DISTINCT TEAM_SHORT_NAME)"
        synonyms: [unique short names, distinct team abbreviations]
        desc: "Number of unique team short names."
  - table_name: Team_Attributes
    name: "Football Team Attribute Ratings"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - BUILDUPPLAYDRIBBLING (NUMBER): build Up Play Dribbling; the tendency/ frequency of dribbling (confirmed by a person)
        observed: 1,458 rows, 66.5% empty, 49 distinct, range 24 .. 77
      - BUILDUPPLAYDRIBBLINGCLASS (CLOB): build Up Play Dribbling Class; the dribbling class. Values: commonsense reasoning:  Little: 1-33  Normal: 34-66  Lots: 66-100 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 3 distinct, range Little .. Normal
        values: 'Little' (1,004) = Team rarely relies on dribbling during build-up play.; 'Normal' (433) = Team uses dribbling at a standard level during build-up.; 'Lots' (21) = Team relies heavily on dribbling during build-up play.
      - BUILDUPPLAYPASSING (NUMBER): build Up Play Passing; affects passing distance and support from teammates (confirmed by a person)
        observed: 1,458 rows, 0% empty, 58 distinct, range 20 .. 80
      - BUILDUPPLAYPASSINGCLASS (CLOB): build Up Play Passing Class; the passing class. Values: commonsense reasoning:  Short: 1-33  Mixed: 34-66  Long: 66-100 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 3 distinct, range Long .. Short
        values: 'Mixed' (1,236) = Team combines short and long passing during build-up.; 'Short' (128) = Team builds attacks mainly through short passes.; 'Long' (94) = Team builds attacks mainly through long passes.
      - BUILDUPPLAYPOSITIONINGCLASS (CLOB): build Up Play Positioning Class; A team's freedom of movement in the 1st two thirds of the pitch. Values: Organised / Free Form (confirmed by a person)
        observed: 1,458 rows, 0% empty, 2 distinct, range Free Form .. Organised
        values: 'Organised' (1,386) = Players hold structured, set positions during build-up play.; 'Free Form' (72) = Players move freely and rotate positions during build-up play.
      - BUILDUPPLAYSPEED (NUMBER): build Up Play Speed; the speed in which attacks are put together. Values: the score which is between 1-00 to measure the team's attack speed (confirmed by a person)
        observed: 1,458 rows, 0% empty, 57 distinct, range 20 .. 80
      - BUILDUPPLAYSPEEDCLASS (CLOB): build Up Play Speed Class; the speed class. Values: commonsense reasoning:  Slow: 1-33  Balanced: 34-66  Fast: 66-100 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 3 distinct, range Balanced .. Slow
        values: 'Balanced' (1,184) = Build-up tempo is moderate, neither rushed nor patient.; 'Fast' (172) = Team moves the ball quickly during build-up play.; 'Slow' (102) = Team builds up patiently at a slower tempo.
      - CHANCECREATIONCROSSING (NUMBER): chance Creation Crossing; The tendency / frequency of crosses into the box (confirmed by a person)
        observed: 1,458 rows, 0% empty, 56 distinct, range 20 .. 80
      - CHANCECREATIONCROSSINGCLASS (CLOB): chance Creation Crossing Class; the chance creation crossing class. Values: commonsense reasoning:  Little: 1-33  Normal: 34-66  Lots: 66-100 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 3 distinct, range Little .. Normal
        values: 'Normal' (1,195) = Standard tendency to cross the ball into the box.; 'Lots' (211) = Team crosses the ball into the box frequently.; 'Little' (52) = Team rarely crosses the ball into the box.
      - CHANCECREATIONPASSING (NUMBER): chance Creation Passing; Amount of risk in pass decision and run support (confirmed by a person)
        observed: 1,458 rows, 0% empty, 50 distinct, range 21 .. 80
      - CHANCECREATIONPASSINGCLASS (CLOB): chance Creation Passing Class; the chance creation passing class. Values: commonsense reasoning:  Safe: 1-33  Normal: 34-66  Risky: 66-100 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 3 distinct, range Normal .. Safe
        values: 'Normal' (1,231) = Standard passing style when creating chances.; 'Risky' (171) = Team attempts higher-risk, more ambitious passes to create chances.; 'Safe' (56) = Team favours low-risk, secure passes when creating chances.
      - CHANCECREATIONPOSITIONINGCLASS (CLOB): chance Creation Positioning Class; A teams freedom of movement in the final third of the pitch. Values: Organised / Free Form (confirmed by a person)
        observed: 1,458 rows, 0% empty, 2 distinct, range Free Form .. Organised
        values: 'Organised' (1,309) = Players hold structured, set positions when creating chances.; 'Free Form' (149) = Players move freely and rotate positions when creating chances.
      - CHANCECREATIONSHOOTING (NUMBER): chance Creation Shooting; The tendency / frequency of shots taken (confirmed by a person)
        observed: 1,458 rows, 0% empty, 57 distinct, range 22 .. 80
      - CHANCECREATIONSHOOTINGCLASS (CLOB): chance Creation Shooting Class; the chance creation shooting class. Values: commonsense reasoning:  Little: 1-33  Normal: 34-66  Lots: 66-100 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 3 distinct, range Little .. Normal
        values: 'Normal' (1,224) = Standard tendency to shoot when creating chances.; 'Lots' (197) = Team takes many shots when creating chances.; 'Little' (37) = Team takes few shots when creating chances.
      - date (CLOB): Date. Values: e.g. 2010-02-22 00:00:00 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 6 distinct, range 2010-02-22 00:00:00 .. 2015-09-10 00:00:00, format YYYY-MM-DD hh:mm:ss
      - DEFENCEAGGRESSION (NUMBER): defence Aggression; Affect the teams approach to tackling the ball possessor (confirmed by a person)
        observed: 1,458 rows, 0% empty, 47 distinct, range 24 .. 72
      - DEFENCEAGGRESSIONCLASS (CLOB): defence Aggression Class; the defence aggression class. Values: commonsense reasoning:  Contain: 1-33  Press: 34-66  Double: 66-100 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 3 distinct, range Contain .. Press
        values: 'Press' (1,274) = Team actively pressures opponents to win the ball back.; 'Double' (99) = Two defenders team up to challenge the same opponent.; 'Contain' (85) = Team delays and holds shape rather than challenging directly.
      - DEFENCEDEFENDERLINECLASS (CLOB): defence Defender Line Class; Affects the shape and strategy of the defence. Values: Cover/ Offside Trap (confirmed by a person)
        observed: 1,458 rows, 0% empty, 2 distinct, range Cover .. Offside Trap
        values: 'Cover' (1,362) = Defensive line sits deeper, covering space behind for protection.; 'Offside Trap' (96) = Defensive line pushed high to catch attackers offside.
      - DEFENCEPRESSURE (NUMBER): defence Pressure; Affects how high up the pitch the team will start pressuring (confirmed by a person)
        observed: 1,458 rows, 0% empty, 48 distinct, range 23 .. 72
      - DEFENCEPRESSURECLASS (CLOB): defence Pressure Class; the defence pressure class. Values: commonsense reasoning:  Deep: 1-33  Medium: 34-66  High: 66-100 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 3 distinct, range Deep .. Medium
        values: 'Medium' (1,243) = Moderate level of pressure applied in defensive phase.; 'Deep' (154) = Team defends closer to its own goal, applying less pressure.; 'High' (61) = Team applies intense pressure high up the pitch.
      - DEFENCETEAMWIDTH (NUMBER): defence Team Width; Affects how much the team will shift to the ball side (confirmed by a person)
        observed: 1,458 rows, 0% empty, 43 distinct, range 29 .. 73
      - DEFENCETEAMWIDTHCLASS (CLOB): defence Team Width Class; the defence team width class. Values: commonsense reasoning:  Narrow: 1-33  Normal: 34-66  Wide: 66-100 (confirmed by a person)
        observed: 1,458 rows, 0% empty, 3 distinct, range Narrow .. Wide
        values: 'Normal' (1,286) = Standard team width when defending, neither compact nor stretched.; 'Wide' (111) = Team spreads across the full width of the pitch when defending.; 'Narrow' (61) = Team stays compact through the centre when defending.
      - ID (NUMBER): the unique id for teams (confirmed by a person)
        observed: 1,458 rows, 0% empty, 1,458 distinct, range 1 .. 1458
      - TEAM_API_ID (NUMBER): team api id; the id of the team api (confirmed by a person)
        observed: 1,458 rows, 0% empty, 288 distinct, range 1601 .. 274581
      - TEAM_FIFA_API_ID (NUMBER): team federation international football association api id; the id of the team fifa api (confirmed by a person)
        observed: 1,458 rows, 0% empty, 285 distinct, range 1 .. 112513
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
        synonyms: [defensive width score, defence width rating, defensive spread]
        desc: "Numeric rating (typically 1-100) of how wide the team spreads across the pitch when defending."
      - id: DEFENCEAGGRESSION
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [defensive aggression score, tackling intensity, defence aggression rating]
        desc: "Numeric rating (typically 1-100) of the team's defensive aggression and willingness to win the ball actively."
      - id: DEFENCEPRESSURE
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [pressing score, defensive pressure rating, press rating]
        desc: "Numeric rating (typically 1-100) of the amount of pressure the team exerts on the opposition when defending."
      - id: CHANCECREATIONSHOOTING
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [shooting score, shot creation rating, shooting attribute]
        desc: "Numeric rating (typically 1-100) of the team's propensity and quality in creating shooting opportunities."
      - id: CHANCECREATIONCROSSING
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [crossing score, crossing rating, cross creation attribute]
        desc: "Numeric rating (typically 1-100) of the team's effectiveness in creating chances through crosses."
      - id: CHANCECREATIONPASSING
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [passing score, pass creation rating, passing attribute]
        desc: "Numeric rating (typically 1-100) of the team's passing quality and effectiveness in creating scoring chances."
      - id: BUILDUPPLAYPASSING
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [build-up passing score, possession passing rating, buildup pass attribute]
        desc: "Numeric rating (typically 1-100) of the team's passing proficiency during build-up play."
      - id: BUILDUPPLAYDRIBBLING
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [dribbling score, buildup dribbling rating, dribble attribute]
        desc: "Numeric rating (typically 1-100) of the team's dribbling ability and frequency during build-up play."
      - id: BUILDUPPLAYSPEED
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [build-up tempo score, buildup pace rating, possession speed attribute]
        desc: "Numeric rating (typically 1-100) of the pace at which the team advances the ball during build-up play."
      - id: avg_defence_team_width
        expr: "AVG(DEFENCETEAMWIDTH)"
        synonyms: [average defensive width, defensive spread score]
        desc: "Average numeric rating of how wide the team spreads across the pitch when defending."
      - id: avg_defence_aggression
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [average defensive aggression, tackling aggression score]
        desc: "Average rating of the team's defensive aggression and willingness to win the ball actively."
      - id: avg_defence_pressure
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [average pressing intensity, defensive pressure score]
        desc: "Average rating of the amount of pressure the team exerts on opponents when defending."
      - id: avg_chance_creation_shooting
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [average shooting score, avg shot creation rating]
        desc: "Average rating of the team's propensity and quality in creating shooting opportunities."
      - id: avg_chance_creation_crossing
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [average crossing score, avg crossing effectiveness]
        desc: "Average rating of the team's effectiveness in creating chances through crosses."
      - id: avg_chance_creation_passing
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [average chance passing score, avg chance creation passing rating]
        desc: "Average rating of the team's passing quality and effectiveness in creating scoring chances."
      - id: avg_buildup_passing
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [average build-up passing score, avg buildup pass rating]
        desc: "Average rating of the team's passing proficiency during build-up play."
      - id: avg_buildup_dribbling
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [average dribbling score, avg build-up dribble rating]
        desc: "Average rating of the team's dribbling ability and frequency during build-up play. Null values (about 66.5% of rows) are excluded."
      - id: avg_buildup_speed
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [average build-up tempo score, avg progression speed]
        desc: "Average rating of the pace at which the team advances the ball during build-up play."
      - id: tactical_record_count
        expr: "COUNT(ID)"
        synonyms: [number of records, attribute record count]
        desc: "Number of team tactical attribute records."
      - id: distinct_team_count
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [team count, number of teams]
        desc: "Number of distinct teams with tactical attribute records."
      - id: pct_press_aggression
        expr: "CAST(SUM(CASE WHEN DEFENCEAGGRESSIONCLASS = 'Press' THEN 1 ELSE 0 END) * 1.0 AS REAL) / COUNT(ID)"
        synonyms: [press share, pressing style rate]
        desc: "Share of records where the defensive aggression class is Press (team actively pressures opponents to win the ball back)."
      - id: pct_offside_trap_line
        expr: "CAST(SUM(CASE WHEN DEFENCEDEFENDERLINECLASS = 'Offside Trap' THEN 1 ELSE 0 END) * 1.0 AS REAL) / COUNT(ID)"
        synonyms: [offside trap share, high defensive line rate]
        desc: "Share of records where the defensive line class is Offside Trap (defensive line pushed high)."
      - id: pct_dribbling_rating_available
        expr: "CAST(COUNT(BUILDUPPLAYDRIBBLING) * 1.0 AS REAL) / COUNT(ID)"
        synonyms: [dribbling data coverage, dribbling completeness]
        desc: "Share of records with a non-null build-up dribbling rating, used as a data completeness check."
