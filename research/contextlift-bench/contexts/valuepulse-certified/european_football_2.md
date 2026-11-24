semantic_models:
  - table_name: Country
    name: "European Football Country Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ID (NUMBER): the unique id for countries (confirmed by a person)
        observed: 11 rows, 0% empty, 11 distinct, range 1 .. 24558
      - NAME (CLOB): country name (confirmed by a person)
        observed: 11 rows, 0% empty, 11 distinct
    dimensions:
      - id: country_id
        type: derived
        logic: "ID"
        synonyms: [country key, country code number, country surrogate key]
        role: Dimension
      - id: country_name
        type: derived
        logic: "NAME"
        synonyms: [country, nation, country label]
        role: SliceKey
      - id: country_name_initial
        type: derived
        logic: "SUBSTRING(NAME, 1, 1)"
        synonyms: [name first letter, alphabetical group, country initial]
        role: SliceKey
      - id: country_id_band
        type: derived
        logic: "CASE WHEN ID <= 8000 THEN '1 - 8000' WHEN ID <= 16000 THEN '8001 - 16000' ELSE '16001 - 24558' END"
        synonyms: [ID range, ID group, country ID bucket]
        role: SliceKey
      - id: country_name_length_band
        type: derived
        logic: "CASE WHEN LENGTH(NAME) <= 5 THEN 'Short' WHEN LENGTH(NAME) <= 10 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length category, country name size group]
        role: SliceKey
    measures:
      - id: country_record_count
        expr: "COUNT(*)"
        synonyms: [number of countries, country count, total countries]
        desc: "Total number of rows in the country reference table."
      - id: distinct_country_id_count
        expr: "COUNT(DISTINCT ID)"
        synonyms: [unique country IDs, distinct countries by ID]
        desc: "Number of unique country identifiers in the table."
      - id: named_country_count
        expr: "COUNT(NAME)"
        synonyms: [countries with names, non-empty country names]
        desc: "Number of rows that have a non-null country name."
      - id: min_country_id
        expr: "MIN(ID)"
        synonyms: [lowest country ID, first country ID]
        desc: "Lowest country identifier in the table."
      - id: max_country_id
        expr: "MAX(ID)"
        synonyms: [highest country ID, last country ID]
        desc: "Highest country identifier in the table."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - COUNTRY_ID (NUMBER): country id; the unique id for countries (confirmed by a person)
        observed: 11 rows, 0% empty, 11 distinct, range 1 .. 24558
      - ID (NUMBER): the unique id for leagues (confirmed by a person)
        observed: 11 rows, 0% empty, 11 distinct, range 1 .. 24558
      - NAME (CLOB): league name (confirmed by a person)
        observed: 11 rows, 0% empty, 11 distinct, range Belgium Jupiler League .. Switzerland Super League
    dimensions:
      - id: league_name
        type: derived
        logic: "NAME"
        synonyms: [league, competition name, league title]
        role: SliceKey
      - id: league_id
        type: derived
        logic: "ID"
        synonyms: [league key, competition ID]
        role: Dimension
      - id: country_id
        type: physical
        column: "country_id"
        column_in_sql: "COUNTRY_ID"
        synonyms: [country key, nation ID]
        role: Dimension
    measures:
      - id: league_count
        expr: "COUNT(ID)"
        synonyms: [number of leagues, total leagues, league total]
        desc: "Number of league records in the table."
      - id: distinct_country_count
        expr: "COUNT(DISTINCT COUNTRY_ID)"
        synonyms: [countries with leagues, country count, number of countries]
        desc: "Number of distinct countries that have at least one league linked through COUNTRY_ID."
      - id: distinct_league_name_count
        expr: "COUNT(DISTINCT NAME)"
        synonyms: [unique league names, distinct leagues]
        desc: "Number of distinct league names in the table."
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
        values: '1' (24,144) = Goalkeeper lateral grid column; '2' (2); '6' (1)
      - AWAY_PLAYER_X10 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (9,193) = Left-of-centre lateral column for away player slot; '7' (6,332) = Right-side lateral column for away player slot; '5' (5,544) = Central lateral column for away player slot; '9' (1,206); '6' (921); '8' (840); '3' (97); '2' (8); '1' (5)
      - AWAY_PLAYER_X11 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 3 .. 8
        values: '5' (10,043) = Central lateral column for away attacking slot; '6' (9,322) = Right-of-centre lateral column for away attacking slot; '7' (4,664) = Right-side lateral column for away attacking slot; '4' (61); '3' (49); '8' (1)
      - AWAY_PLAYER_X2 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 1 .. 8
        values: '2' (22,109) = Left-side lateral column for away defender slot; '3' (1,469); '1' (329); '4' (175); '6' (28); '8' (28); '5' (7); '7' (2)
      - AWAY_PLAYER_X3 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 2 .. 9
        values: '4' (22,465) = Left-of-centre lateral column for away player slot; '5' (967) = Central lateral column for away player slot; '3' (331); '6' (271); '8' (65); '2' (34); '7' (13); '9' (1)
      - AWAY_PLAYER_X4 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 1 .. 8
        values: '6' (21,856) = Right-of-centre lateral column for away player slot; '7' (1,468) = Right-side lateral column for away player slot; '5' (331); '8' (325); '2' (88); '4' (69); '3' (7); '1' (3)
      - AWAY_PLAYER_X5 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '8' (21,915) = Right-side lateral column for away player slot; '1' (837); '2' (695); '7' (321); '6' (175); '4' (152); '3' (21); '5' (19); '9' (12)
      - AWAY_PLAYER_X6 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (7,564) = Left-of-centre lateral column for away player slot; '2' (6,865); '3' (6,038); '5' (1,978) = Central lateral column for away player slot; '1' (1,214); '9' (322); '6' (117); '7' (37); '8' (12)
      - AWAY_PLAYER_X7 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (7,637) = Left-of-centre lateral column for away player slot; '6' (7,530) = Right-of-centre lateral column for away player slot; '5' (6,022) = Central lateral column for away player slot; '3' (1,868); '2' (914); '7' (137); '8' (35); '1' (3); '9' (1)
      - AWAY_PLAYER_X8 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '6' (7,621) = Right-of-centre lateral column for away player slot; '3' (6,268); '7' (6,007) = Right-side lateral column for away player slot; '5' (1,894) = Central lateral column for away player slot; '4' (905); '8' (858); '2' (574); '9' (17); '1' (3)
      - AWAY_PLAYER_X9 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '5' (7,525) = Central lateral column for away player slot; '8' (7,350) = Right-side lateral column for away player slot; '3' (4,749); '7' (1,823); '6' (929); '4' (879); '9' (847); '2' (39); '1' (5)
      - AWAY_PLAYER_Y1 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 1 .. 3
        values: '1' (24,144) = Goalkeeper vertical grid row; '3' (3)
      - AWAY_PLAYER_Y10 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 6 .. 11
        values: '10' (13,145) = Attacking-line depth row for away player slot; '8' (7,173) = Midfield-line depth row for away player slot; '7' (1,575) = Midfield-line depth row for away player slot; '9' (1,518) = Attacking-midfield depth row for away player slot; '11' (655) = Attacking-line depth row for away player slot; '6' (80)
      - AWAY_PLAYER_Y11 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 4 distinct, range 7 .. 11
        values: '10' (13,145) = Attacking-line depth row for away striker slot; '11' (10,993) = Attacking-line depth row for away forward slot; '8' (1); '7' (1)
      - AWAY_PLAYER_Y2 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 1 distinct, range 3 .. 3
        values: '3' (24,147) = Common depth row for away player slot
      - AWAY_PLAYER_Y3 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 3 .. 7
        values: '3' (24,146) = Common depth row for away player slot; '7' (1)
      - AWAY_PLAYER_Y4 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 3 distinct, range 3 .. 7
        values: '3' (24,145) = Common depth row for away player slot; '5' (1); '7' (1)
      - AWAY_PLAYER_Y5 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 5 distinct, range 3 .. 9
        values: '3' (22,645) = Common depth row for away player slot; '7' (1,448) = Midfield-line depth row for away player slot; '5' (38); '6' (15); '9' (1)
      - AWAY_PLAYER_Y6 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        values: '7' (13,954) = Midfield-line depth row for away player slot; '6' (8,054) = Defensive-line depth row for away player slot; '5' (1,715) = Defensive-line depth row for away player slot; '3' (350); '8' (70); '9' (3); '10' (1)
      - AWAY_PLAYER_Y7 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        values: '7' (15,607) = Midfield-line depth row for away player slot; '6' (7,037) = Defensive-line depth row for away player slot; '8' (772) = Midfield-line depth row for away player slot; '5' (725) = Defensive-line depth row for away player slot; '3' (3); '9' (2); '10' (1)
      - AWAY_PLAYER_Y8 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        values: '7' (15,903) = Midfield-line depth row for away player slot; '8' (7,265) = Midfield-line depth row for away player slot; '6' (541) = Defensive-midfield depth row for away player slot; '5' (412) = Defensive-line depth row for away player slot; '9' (22); '10' (3); '3' (1)
      - AWAY_PLAYER_Y9 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 5 .. 11
        values: '7' (10,043) = Midfield-line depth row for away player slot; '8' (8,057) = Midfield-line depth row for away player slot; '10' (4,767) = Attacking-midfield depth row for away player slot; '9' (1,199) = Attacking-midfield depth row for away player slot; '6' (78); '11' (1); '5' (1)
      - AWAY_TEAM_API_ID (NUMBER): away team api id; the id of the away team api (confirmed by a person)
        observed: 25,979 rows, 0% empty, 299 distinct, range 1601 .. 274581
      - AWAY_TEAM_GOAL (NUMBER): away team goal; the goal of the away team (confirmed by a person)
        observed: 25,979 rows, 0% empty, 10 distinct, range 0 .. 9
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
        values: '1' (24,146) = Goalkeeper lateral grid column; '0' (11); '2' (1)
      - HOME_PLAYER_X10 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (9,696) = Left-of-centre lateral column for home player slot; '7' (6,357) = Right-side lateral column for home player slot; '5' (5,522) = Central lateral column for home player slot; '9' (921); '6' (874); '8' (682); '3' (76); '1' (10); '2' (9)
      - HOME_PLAYER_X11 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 1 .. 7
        values: '6' (9,796) = Right-of-centre lateral column for home attacking slot; '5' (9,571) = Central lateral column for home attacking slot; '7' (4,654) = Right-side lateral column for home attacking slot; '4' (65); '3' (59); '1' (2)
      - HOME_PLAYER_X2 (NUMBER)
        observed: 25,979 rows, 7% empty, 9 distinct, range 0 .. 8
        values: '2' (22,229) = Left-side lateral column for home defender slot; '3' (1,414); '1' (258); '4' (188); '6' (31); '8' (19); '0' (11); '5' (6); '7' (2)
      - HOME_PLAYER_X3 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 8 distinct, range 1 .. 8
        values: '4' (22,575) = Left-of-centre lateral column for home player slot; '5' (920) = Central lateral column for home player slot; '6' (274); '3' (257); '8' (70); '2' (33); '7' (17); '1' (1)
      - HOME_PLAYER_X4 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 2 .. 8
        values: '6' (21,967) = Right-of-centre lateral column for home player slot; '7' (1,409) = Right-side lateral column for home player slot; '8' (313); '5' (264); '2' (93); '4' (92); '3' (9)
      - HOME_PLAYER_X5 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '8' (22,056) = Right-side lateral column for home player slot; '1' (796); '2' (690); '7' (253); '6' (175); '4' (120); '5' (27); '3' (24); '9' (6)
      - HOME_PLAYER_X6 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (7,549) = Left-of-centre lateral column for home player slot; '2' (7,245); '3' (6,034); '5' (1,960) = Central lateral column for home player slot; '1' (932); '9' (255); '6' (121); '7' (37); '8' (14)
      - HOME_PLAYER_X7 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '4' (8,073) = Left-of-centre lateral column for home player slot; '6' (7,526) = Right-of-centre lateral column for home player slot; '5' (5,998) = Central lateral column for home player slot; '3' (1,543); '2' (796); '7' (161); '8' (41); '9' (7); '1' (2)
      - HOME_PLAYER_X8 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '6' (8,069) = Right-of-centre lateral column for home player slot; '3' (6,302); '7' (5,991) = Right-side lateral column for home player slot; '5' (1,603) = Central lateral column for home player slot; '8' (828); '4' (747); '2' (584); '9' (17); '1' (6)
      - HOME_PLAYER_X9 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 9 distinct, range 1 .. 9
        values: '8' (7,757) = Right-side lateral column for home player slot; '5' (7,686) = Central lateral column for home player slot; '3' (4,738); '7' (1,524); '4' (826); '9' (809); '6' (756); '2' (45); '1' (6)
      - HOME_PLAYER_Y1 (NUMBER)
        observed: 25,979 rows, 7% empty, 3 distinct, range 0 .. 3
        values: '1' (24,146) = Goalkeeper vertical grid row; '0' (11); '3' (1)
      - HOME_PLAYER_Y10 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 11
        values: '10' (13,568) = Attacking-line depth row for home player slot; '8' (7,083) = Midfield-line depth row for home player slot; '9' (1,516) = Attacking-midfield depth row for home player slot; '7' (1,188) = Midfield-line depth row for home player slot; '11' (711) = Attacking-line depth row for home player slot; '6' (80); '3' (1)
      - HOME_PLAYER_Y11 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 4 distinct, range 1 .. 11
        values: '10' (13,567) = Attacking-line depth row for home striker slot; '11' (10,577) = Attacking-line depth row for home forward slot; '1' (2); '3' (1)
      - HOME_PLAYER_Y2 (NUMBER)
        observed: 25,979 rows, 7% empty, 2 distinct, range 0 .. 3
        values: '3' (24,147) = Common depth row for home player slot; '0' (11)
      - HOME_PLAYER_Y3 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 3 .. 5
        values: '3' (24,146) = Common depth row for home player slot; '5' (1)
      - HOME_PLAYER_Y4 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 2 distinct, range 3 .. 5
        values: '3' (24,142) = Common depth row for home player slot; '5' (5)
      - HOME_PLAYER_Y5 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 5 distinct, range 3 .. 8
        values: '3' (22,691) = Common depth row for home player slot; '7' (1,403) = Midfield-line depth row for home player slot; '5' (45); '6' (7); '8' (1)
      - HOME_PLAYER_Y6 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 3 .. 9
        values: '7' (14,027) = Midfield-line depth row for home player slot; '6' (7,967) = Defensive-line depth row for home player slot; '5' (1,793) = Defensive-line depth row for home player slot; '3' (288); '8' (69); '9' (3)
      - HOME_PLAYER_Y7 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 3 .. 9
        values: '7' (15,634) = Midfield-line depth row for home player slot; '6' (7,016) = Defensive-line depth row for home player slot; '5' (795) = Defensive-line depth row for home player slot; '8' (694) = Midfield-line depth row for home player slot; '9' (5); '3' (3)
      - HOME_PLAYER_Y8 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 7 distinct, range 3 .. 10
        values: '7' (15,943) = Midfield-line depth row for home player slot; '8' (7,194) = Midfield-line depth row for home player slot; '6' (519) = Defensive-midfield depth row for home player slot; '5' (463) = Defensive-line depth row for home player slot; '9' (21); '3' (6); '10' (1)
      - HOME_PLAYER_Y9 (NUMBER)
        observed: 25,979 rows, 7.1% empty, 6 distinct, range 1 .. 10
        values: '7' (10,024) = Midfield-line depth row for home player slot; '8' (8,041) = Midfield-line depth row for home player slot; '10' (4,772) = Attacking-midfield depth row for home player slot; '9' (1,247) = Attacking-midfield depth row for home player slot; '6' (62); '1' (1)
      - HOME_TEAM_API_ID (NUMBER): home team api id; the id of the home team api (confirmed by a person)
        observed: 25,979 rows, 0% empty, 299 distinct, range 1601 .. 274581
      - HOME_TEAM_GOAL (NUMBER): home team goal; the goal of the home team (confirmed by a person)
        observed: 25,979 rows, 0% empty, 11 distinct, range 0 .. 10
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
    dimensions:
      - id: match_date
        type: derived
        logic: "STR_TO_DATE(SUBSTRING(\"date\", 1, 10), '%Y-%m-%d')"
        synonyms: [game date, fixture date, played on]
        role: TimeIndex
      - id: match_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(SUBSTRING(\"date\", 1, 10), '%Y-%m-%d'))"
        synonyms: [year played, calendar year]
        role: MeasureCandidate
      - id: match_month
        type: derived
        logic: "EXTRACT(MONTH FROM STR_TO_DATE(SUBSTRING(\"date\", 1, 10), '%Y-%m-%d'))"
        synonyms: [month played, month number]
        role: MeasureCandidate
      - id: season
        type: physical
        column: "season"
        column_in_sql: "SEASON"
        synonyms: [football season, campaign, season label]
        role: SliceKey
      - id: season_start_year
        type: derived
        logic: "CAST(SUBSTRING(SEASON, 1, 4) AS REAL)"
        synonyms: [season year, opening year of season]
        role: MeasureCandidate
      - id: stage
        type: physical
        column: "stage"
        column_in_sql: "STAGE"
        synonyms: [matchweek, round, week number]
        role: MeasureCandidate
      - id: stage_phase
        type: derived
        logic: "CASE WHEN STAGE BETWEEN 1 AND 10 THEN 'Early' WHEN STAGE BETWEEN 11 AND 26 THEN 'Middle' WHEN STAGE BETWEEN 27 AND 38 THEN 'Late' ELSE 'Unknown' END"
        synonyms: [season phase, early middle late season]
        role: SliceKey
      - id: league_id
        type: physical
        column: "league_id"
        column_in_sql: "LEAGUE_ID"
        synonyms: [competition, league code, division]
        role: MeasureCandidate
      - id: country_id
        type: physical
        column: "country_id"
        column_in_sql: "COUNTRY_ID"
        synonyms: [nation, country code]
        role: MeasureCandidate
      - id: home_team_id
        type: derived
        logic: "HOME_TEAM_API_ID"
        synonyms: [home club, host team]
        role: MeasureCandidate
      - id: away_team_id
        type: derived
        logic: "AWAY_TEAM_API_ID"
        synonyms: [away club, visiting team]
        role: MeasureCandidate
      - id: match_result
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 'Home Win' WHEN HOME_TEAM_GOAL < AWAY_TEAM_GOAL THEN 'Away Win' ELSE 'Draw' END"
        synonyms: [result, outcome, W/D/L]
        role: SliceKey
      - id: goal_margin_band
        type: derived
        logic: "CASE WHEN ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL) = 0 THEN 'Draw' WHEN ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL) = 1 THEN 'Close' WHEN ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL) = 2 THEN 'Clear' WHEN ABS(HOME_TEAM_GOAL - AWAY_TEAM_GOAL) = 3 THEN 'Comfortable' ELSE 'Heavy' END"
        synonyms: [margin of victory, winning margin category, score gap band]
        role: SliceKey
      - id: total_goals_band
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL <= 1 THEN 'Low' WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL BETWEEN 2 AND 3 THEN 'Medium' ELSE 'High' END"
        synonyms: [scoring band, match goals category, goal volume]
        role: SliceKey
      - id: home_away_goal_split
        type: derived
        logic: "CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 'Home Dominant' WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 'Away Dominant' ELSE 'Even' END"
        synonyms: [scoring side, goal advantage]
        role: SliceKey
    measures:
      - id: total_matches
        expr: "COUNT(MATCH_API_ID)"
        synonyms: [match count, number of games, games played]
        desc: "Count of individual matches recorded in the table."
      - id: total_home_goals
        expr: "SUM(HOME_TEAM_GOAL)"
        synonyms: [home goals, goals scored at home, home team goals]
        desc: "Sum of goals scored by home teams across all matches."
      - id: total_away_goals
        expr: "SUM(AWAY_TEAM_GOAL)"
        synonyms: [away goals, goals scored away, away team goals]
        desc: "Sum of goals scored by away teams across all matches."
      - id: total_goals
        expr: "SUM(HOME_TEAM_GOAL + AWAY_TEAM_GOAL)"
        synonyms: [combined goals, goals scored, total goals scored]
        desc: "Sum of all goals scored by both teams across all matches."
      - id: avg_goals_per_match
        expr: "AVG(HOME_TEAM_GOAL + AWAY_TEAM_GOAL)"
        synonyms: [goals per game, average total goals, scoring rate]
        desc: "Mean combined goals (home plus away) per match."
      - id: avg_home_goals_per_match
        expr: "AVG(HOME_TEAM_GOAL)"
        synonyms: [home scoring average, home goals per game]
        desc: "Mean goals scored by the home team per match."
      - id: avg_away_goals_per_match
        expr: "AVG(AWAY_TEAM_GOAL)"
        synonyms: [away scoring average, away goals per game]
        desc: "Mean goals scored by the away team per match."
      - id: goal_differential
        expr: "SUM(HOME_TEAM_GOAL - AWAY_TEAM_GOAL)"
        synonyms: [goal difference, net goals, home goal margin]
        desc: "Total home goals minus total away goals across all matches. Positive values indicate home teams scored more overall."
      - id: home_win_count
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [home wins, home victories]
        desc: "Number of matches where the home team scored more goals than the away team."
      - id: away_win_count
        expr: "SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [away wins, away victories, road wins]
        desc: "Number of matches where the away team scored more goals than the home team."
      - id: draw_count
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 ELSE 0 END)"
        synonyms: [draws, tied matches, level games]
        desc: "Number of matches where home and away teams scored the same number of goals."
      - id: home_win_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL > AWAY_TEAM_GOAL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [home win percentage, home win ratio, home advantage rate]
        desc: "Share of matches won by the home team."
      - id: away_win_rate
        expr: "CAST(SUM(CASE WHEN AWAY_TEAM_GOAL > HOME_TEAM_GOAL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [away win percentage, away win ratio, road win rate]
        desc: "Share of matches won by the away team."
      - id: draw_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL = AWAY_TEAM_GOAL THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [draw percentage, tie rate]
        desc: "Share of matches that ended in a draw."
      - id: home_clean_sheets
        expr: "SUM(CASE WHEN AWAY_TEAM_GOAL = 0 THEN 1 ELSE 0 END)"
        synonyms: [home shutouts, away scoreless matches]
        desc: "Number of matches in which the away team failed to score, so the home side kept a clean sheet."
      - id: away_clean_sheets
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL = 0 THEN 1 ELSE 0 END)"
        synonyms: [away shutouts, home scoreless matches]
        desc: "Number of matches in which the home team failed to score, so the away side kept a clean sheet."
      - id: both_teams_scored_count
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL > 0 AND AWAY_TEAM_GOAL > 0 THEN 1 ELSE 0 END)"
        synonyms: [BTTS count, matches with both teams scoring]
        desc: "Number of matches in which both the home and away teams scored at least one goal."
      - id: both_teams_scored_rate
        expr: "CAST(SUM(CASE WHEN HOME_TEAM_GOAL > 0 AND AWAY_TEAM_GOAL > 0 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(MATCH_API_ID), 0)"
        synonyms: [BTTS rate, both teams to score percentage]
        desc: "Share of matches in which both teams scored at least one goal."
      - id: high_scoring_match_count
        expr: "SUM(CASE WHEN HOME_TEAM_GOAL + AWAY_TEAM_GOAL >= 3 THEN 1 ELSE 0 END)"
        synonyms: [over 2.5 goals count, three-plus goal matches]
        desc: "Number of matches with three or more total goals."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - BIRTHDAY (CLOB): the player's birthday. Values: e.g. 1992-02-29 00:00:00 commonsense reasoning: Player A is older than player B means that A's birthday is earlier than B's (confirmed by a person)
        observed: 11,060 rows, 0% empty, 5,762 distinct
      - HEIGHT (NUMBER) [unit: cm]: the player's height (confirmed by a person)
        observed: 11,060 rows, 0% empty, 20 distinct, unit cm
      - ID (NUMBER): the unique id for players (confirmed by a person)
        observed: 11,060 rows, 0% empty, 11,060 distinct, range 1 .. 11075
      - PLAYER_API_ID (NUMBER): player api id; the id of the player api (confirmed by a person)
        observed: 11,060 rows, 0% empty, 11,060 distinct, range 2625 .. 750584
      - PLAYER_FIFA_API_ID (NUMBER): player federation international football association api id; the id of the player fifa api (confirmed by a person)
        observed: 11,060 rows, 0% empty, 11,060 distinct, range 2 .. 234141
      - PLAYER_NAME (CLOB): player name (confirmed by a person)
        observed: 11,060 rows, 0% empty, 10,848 distinct
      - WEIGHT (NUMBER) [unit: kg]: the player's weight (confirmed by a person)
        observed: 11,060 rows, 0% empty, 50 distinct, unit kg
    dimensions:
      - id: measurement_completeness_status
        type: derived
        logic: "CASE WHEN WEIGHT IS NULL OR HEIGHT IS NULL THEN 'Incomplete' ELSE 'Complete' END"
        synonyms: [data completeness, physical data status, measurement status]
        role: SliceKey
      - id: player_record_id
        type: derived
        logic: "ID"
        synonyms: [record ID, player key]
        role: MeasureCandidate
      - id: player_fifa_api_id
        type: physical
        column: "player_fifa_api_id"
        column_in_sql: "PLAYER_FIFA_API_ID"
        synonyms: [FIFA player ID, FIFA ID]
        role: MeasureCandidate
      - id: player_api_id
        type: physical
        column: "player_api_id"
        column_in_sql: "PLAYER_API_ID"
        synonyms: [internal player ID, API player ID]
        role: MeasureCandidate
      - id: player_name
        type: physical
        column: "player_name"
        column_in_sql: "PLAYER_NAME"
        synonyms: [full name, player full name, athlete name]
        role: SliceKey
    measures:
      - id: WEIGHT
        expr: "AVG(WEIGHT)"
        synonyms: [body weight, player weight, mass]
        desc: "The body weight of the player, typically recorded in kilograms."
      - id: HEIGHT
        expr: "AVG(HEIGHT)"
        synonyms: [body height, player height, stature]
        desc: "The standing height of the player, typically recorded in centimeters."
      - id: player_count
        expr: "COUNT(ID)"
        synonyms: [number of players, total players, player records]
        desc: "Number of player records in the registry, counted by the system-generated record identifier."
      - id: distinct_fifa_player_count
        expr: "COUNT(DISTINCT PLAYER_FIFA_API_ID)"
        synonyms: [unique FIFA players, distinct FIFA player IDs]
        desc: "Number of distinct players identified by the FIFA API identifier."
      - id: distinct_internal_player_count
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [unique internal players, distinct API player IDs]
        desc: "Number of distinct players identified by the internal API identifier."
      - id: average_weight_kg
        expr: "AVG(WEIGHT)"
        synonyms: [mean weight, average player weight, avg weight kg]
        desc: "Mean body weight of players in kilograms."
      - id: min_weight_kg
        expr: "MIN(WEIGHT)"
        synonyms: [lightest player weight, minimum player weight]
        desc: "Lowest recorded body weight of players in kilograms."
      - id: max_weight_kg
        expr: "MAX(WEIGHT)"
        synonyms: [heaviest player weight, maximum player weight]
        desc: "Highest recorded body weight of players in kilograms."
      - id: average_height_cm
        expr: "AVG(HEIGHT)"
        synonyms: [mean height, average player height, avg height cm]
        desc: "Mean standing height of players in centimeters."
      - id: min_height_cm
        expr: "MIN(HEIGHT)"
        synonyms: [shortest player height, minimum player height]
        desc: "Shortest recorded standing height of players in centimeters."
      - id: max_height_cm
        expr: "MAX(HEIGHT)"
        synonyms: [tallest player height, maximum player height]
        desc: "Tallest recorded standing height of players in centimeters."
      - id: average_bmi
        expr: "AVG(CAST(WEIGHT AS REAL) / POWER(CAST(HEIGHT AS REAL) / 100, 2))"
        synonyms: [mean BMI, body mass index average, average body mass index]
        desc: "Mean body mass index across players, computed as weight in kilograms divided by height in meters squared."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ACCELERATION (NUMBER): the player's acceleration score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 86 distinct, range 10 .. 97
      - AGGRESSION (NUMBER): the player's aggression score. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 0.5% empty, 91 distinct, range 6 .. 97
      - AGILITY (NUMBER): the player's agility. Values: 0-100 which is calculated by FIFA (confirmed by a person)
        observed: 183,978 rows, 1.5% empty, 81 distinct, range 11 .. 96
      - ATTACKING_WORK_RATE (CLOB): attacking work rate; the player's attacking work rate. Values: commonsense reasoning:  high: implies that the player is going to be in all of your attack moves  medium: implies that the player will select the attack actions he will join in  low: remain in his position while the team attacks (confirmed by a person)
        observed: 183,978 rows, 1.8% empty, 8 distinct, range None .. y
        values: 'medium' (125,070) = Moderate expected effort on attacking actions; 'high' (42,823) = Intense expected effort on attacking actions; 'low' (8,569) = Minimal expected effort on attacking actions; 'None' (3,639) = No attacking work rate recorded; 'norm' (348); 'y' (106); 'le' (104); 'stoc' (89)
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
        values: 'medium' (130,846) = Moderate expected effort on defensive actions; 'high' (27,041) = Intense expected effort on defensive actions; 'low' (18,432) = Minimal expected effort on defensive actions; '_0' (2,394); 'o' (1,550); '1' (441); 'ormal' (348); '2' (342); '3' (258); '5' (234); '7' (217); '0' (197); '6' (197); '9' (152); '4' (116); 'es' (106); 'ean' (104); 'tocky' (89); '8' (78)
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
    dimensions:
      - id: DEFENSIVE_WORK_RATE
        type: physical
        column: "DEFENSIVE_WORK_RATE"
        column_in_sql: "DEFENSIVE_WORK_RATE"
        synonyms: [defensive effort level, defensive intensity, defending work rate]
        role: Dimension
      - id: ATTACKING_WORK_RATE
        type: physical
        column: "ATTACKING_WORK_RATE"
        column_in_sql: "ATTACKING_WORK_RATE"
        synonyms: [attacking effort level, offensive intensity, attacking involvement]
        role: Dimension
      - id: PREFERRED_FOOT
        type: physical
        column: "PREFERRED_FOOT"
        column_in_sql: "PREFERRED_FOOT"
        synonyms: [dominant foot, strong foot, kicking foot]
        role: Dimension
      - id: defensive_work_rate_level
        type: derived
        logic: "CASE WHEN DEFENSIVE_WORK_RATE IN ('low', 'medium', 'high') THEN DEFENSIVE_WORK_RATE ELSE 'Unknown' END"
        synonyms: [defensive effort, defensive intensity]
        role: SliceKey
      - id: attacking_work_rate_level
        type: derived
        logic: "CASE WHEN ATTACKING_WORK_RATE IN ('low', 'medium', 'high') THEN ATTACKING_WORK_RATE WHEN ATTACKING_WORK_RATE = 'None' OR ATTACKING_WORK_RATE IS NULL THEN 'Not Recorded' ELSE 'Unknown' END"
        synonyms: [attacking effort, offensive intensity]
        role: SliceKey
      - id: record_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(SUBSTRING(\"date\", 1, 10), '%Y-%m-%d'))"
        synonyms: [rating year, season year, year recorded]
        role: MeasureCandidate
      - id: record_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(SUBSTRING(\"date\", 1, 10), '%Y-%m-%d'))"
        synonyms: [rating month, monthly period]
        role: SliceKey
      - id: overall_rating_band
        type: derived
        logic: "CASE WHEN OVERALL_RATING < 50 THEN 'Under 50' WHEN OVERALL_RATING BETWEEN 50 AND 59 THEN '50-59' WHEN OVERALL_RATING BETWEEN 60 AND 69 THEN '60-69' WHEN OVERALL_RATING BETWEEN 70 AND 79 THEN '70-79' WHEN OVERALL_RATING BETWEEN 80 AND 89 THEN '80-89' WHEN OVERALL_RATING >= 90 THEN '90 and Above' ELSE 'Unknown' END"
        synonyms: [overall tier, ability band, rating tier]
        role: SliceKey
      - id: potential_rating_band
        type: derived
        logic: "CASE WHEN POTENTIAL < 50 THEN 'Under 50' WHEN POTENTIAL BETWEEN 50 AND 59 THEN '50-59' WHEN POTENTIAL BETWEEN 60 AND 69 THEN '60-69' WHEN POTENTIAL BETWEEN 70 AND 79 THEN '70-79' WHEN POTENTIAL BETWEEN 80 AND 89 THEN '80-89' WHEN POTENTIAL >= 90 THEN '90 and Above' ELSE 'Unknown' END"
        synonyms: [potential tier, ceiling band]
        role: SliceKey
    measures:
      - id: GK_REFLEXES
        expr: "AVG(GK_REFLEXES)"
        synonyms: [goalkeeper reflexes, keeper reaction score, GK reaction rating]
        desc: "Numeric rating of a goalkeeper's ability to react quickly to close-range shots."
      - id: GK_POSITIONING
        expr: "AVG(GK_POSITIONING)"
        synonyms: [goalkeeper positioning, keeper positioning score, GK positional rating]
        desc: "Numeric rating of how well a goalkeeper positions themselves to block shots."
      - id: GK_KICKING
        expr: "AVG(GK_KICKING)"
        synonyms: [goalkeeper kicking, keeper distribution score, GK kick rating]
        desc: "Numeric rating of a goalkeeper's kicking power and accuracy for distributing the ball."
      - id: GK_HANDLING
        expr: "AVG(GK_HANDLING)"
        synonyms: [goalkeeper handling, keeper catching score, GK ball handling rating]
        desc: "Numeric rating of a goalkeeper's ability to catch and hold the ball securely."
      - id: GK_DIVING
        expr: "AVG(GK_DIVING)"
        synonyms: [goalkeeper diving, keeper save ability, GK dive rating]
        desc: "Numeric rating of a goalkeeper's ability to dive to save shots aimed at the goal corners."
      - id: SLIDING_TACKLE
        expr: "AVG(SLIDING_TACKLE)"
        synonyms: [slide tackle score, sliding tackling ability, defensive slide rating]
        desc: "Numeric rating of a player's effectiveness at winning the ball with a sliding tackle."
      - id: STANDING_TACKLE
        expr: "AVG(STANDING_TACKLE)"
        synonyms: [standing tackling ability, upright tackle score, defensive tackle rating]
        desc: "Numeric rating of a player's effectiveness at winning the ball with a non-sliding tackle."
      - id: MARKING
        expr: "AVG(MARKING)"
        synonyms: [man-marking ability, defensive marking score, opponent marking rating]
        desc: "Numeric rating of a player's ability to track and stay close to an opponent to deny them possession or space."
      - id: PENALTIES
        expr: "AVG(PENALTIES)"
        synonyms: [penalty taking, penalty kick score, spot kick rating]
        desc: "Numeric rating of a player's accuracy and composure when taking penalty kicks."
      - id: VISION
        expr: "AVG(VISION)"
        synonyms: [field vision, passing awareness, playmaking vision score]
        desc: "Numeric rating of a player's awareness of teammates' positions and passing opportunities."
      - id: POSITIONING
        expr: "AVG(POSITIONING)"
        synonyms: [field positioning, tactical positioning score, positional sense]
        desc: "Numeric rating of an outfield player's ability to place themselves advantageously during play."
      - id: INTERCEPTIONS
        expr: "AVG(INTERCEPTIONS)"
        synonyms: [pass interception ability, interception score, defensive reading rating]
        desc: "Numeric rating of a player's ability to anticipate and cut out opponents' passes."
      - id: AGGRESSION
        expr: "AVG(AGGRESSION)"
        synonyms: [physical intensity, competitiveness score, challenge intensity]
        desc: "Numeric rating of a player's willingness to commit to challenges and compete physically for the ball."
      - id: LONG_SHOTS
        expr: "AVG(LONG_SHOTS)"
        synonyms: [long range shooting, distance shooting score, outside-the-box shooting]
        desc: "Numeric rating of a player's ability to score or shoot accurately from outside the penalty area."
      - id: STRENGTH
        expr: "AVG(STRENGTH)"
        synonyms: [physical strength, physical power rating, muscularity score]
        desc: "Numeric rating of a player's physical power for shielding the ball and winning physical duels."
      - id: STAMINA
        expr: "AVG(STAMINA)"
        synonyms: [endurance, fitness score, match endurance rating]
        desc: "Numeric rating of a player's ability to sustain high physical output throughout a match."
      - id: JUMPING
        expr: "AVG(JUMPING)"
        synonyms: [vertical leap, aerial jump score, jump height rating]
        desc: "Numeric rating of a player's vertical leap ability for aerial contests."
      - id: SHOT_POWER
        expr: "AVG(SHOT_POWER)"
        synonyms: [shooting power, striking force, kick power score]
        desc: "Numeric rating of the force a player can generate when striking the ball toward goal."
      - id: BALANCE
        expr: "AVG(BALANCE)"
        synonyms: [stability, body balance score, equilibrium rating]
        desc: "Numeric rating of a player's ability to remain stable while under physical pressure or changing direction."
      - id: REACTIONS
        expr: "AVG(REACTIONS)"
        synonyms: [reaction speed, reaction time score, responsiveness rating]
        desc: "Numeric rating of how quickly a player responds to changes in play and the ball's movement."
      - id: AGILITY
        expr: "AVG(AGILITY)"
        synonyms: [nimbleness, quickness score, movement agility rating]
        desc: "Numeric rating of a player's ability to change direction quickly and move nimbly."
      - id: SPRINT_SPEED
        expr: "AVG(SPRINT_SPEED)"
        synonyms: [running speed, top speed rating, pace score]
        desc: "Numeric rating of a player's maximum running speed over short distances."
      - id: ACCELERATION
        expr: "AVG(ACCELERATION)"
        synonyms: [burst speed, explosiveness score, initial speed rating]
        desc: "Numeric rating of how quickly a player reaches top speed from a standing or slow start."
      - id: BALL_CONTROL
        expr: "AVG(BALL_CONTROL)"
        synonyms: [first touch, ball handling skill, possession control score]
        desc: "Numeric rating of a player's ability to receive, trap, and keep possession of the ball under pressure."
      - id: LONG_PASSING
        expr: "AVG(LONG_PASSING)"
        synonyms: [long ball accuracy, distance passing score, long pass rating]
        desc: "Numeric rating of a player's accuracy when passing the ball over long distances."
      - id: FREE_KICK_ACCURACY
        expr: "AVG(FREE_KICK_ACCURACY)"
        synonyms: [set piece accuracy, free kick precision, free kick score]
        desc: "Numeric rating of a player's precision when taking free kicks."
      - id: CURVE
        expr: "AVG(CURVE)"
        synonyms: [ball curl, swerve score, bending ability]
        desc: "Numeric rating of a player's ability to bend the ball on shots and passes."
      - id: DRIBBLING
        expr: "AVG(DRIBBLING)"
        synonyms: [ball carrying, take-on ability, dribble skill score]
        desc: "Numeric rating of a player's ability to carry the ball past opponents while maintaining control."
      - id: VOLLEYS
        expr: "AVG(VOLLEYS)"
        synonyms: [volley accuracy, aerial striking score, volley skill rating]
        desc: "Numeric rating of a player's ability to strike the ball cleanly in the air before it touches the ground."
      - id: SHORT_PASSING
        expr: "AVG(SHORT_PASSING)"
        synonyms: [short pass accuracy, ground passing score, short ball rating]
        desc: "Numeric rating of a player's accuracy when passing the ball over short distances."
      - id: HEADING_ACCURACY
        expr: "AVG(HEADING_ACCURACY)"
        synonyms: [header accuracy, aerial accuracy score, heading precision]
        desc: "Numeric rating of a player's precision when directing the ball with their head."
      - id: FINISHING
        expr: "AVG(FINISHING)"
        synonyms: [goal scoring ability, shooting accuracy, finishing score]
        desc: "Numeric rating of a player's composure and accuracy when shooting at goal in scoring positions."
      - id: CROSSING
        expr: "AVG(CROSSING)"
        synonyms: [cross accuracy, wing delivery score, wide play crossing rating]
        desc: "Numeric rating of a player's accuracy when delivering the ball from wide areas into the penalty box."
      - id: POTENTIAL
        expr: "AVG(POTENTIAL)"
        synonyms: [peak ability, growth potential, ceiling rating]
        desc: "Numeric rating estimating the maximum overall skill level a player may reach in their career."
      - id: OVERALL_RATING
        expr: "AVG(OVERALL_RATING)"
        synonyms: [overall score, player rating, composite skill score]
        desc: "Composite numeric score summarizing a player's current overall skill level across all attributes."
      - id: attribute_record_count
        expr: "COUNT(ID)"
        synonyms: [record count, rating snapshots, number of attribute records]
        desc: "Number of player attribute rating records (one row per recorded or updated rating snapshot)."
      - id: distinct_player_count
        expr: "COUNT(DISTINCT PLAYER_API_ID)"
        synonyms: [unique players, players rated, player count]
        desc: "Number of unique players with at least one attribute rating record."
      - id: avg_overall_rating
        expr: "AVG(OVERALL_RATING)"
        synonyms: [average overall, mean overall rating, avg overall score]
        desc: "Average composite overall skill rating across player attribute records."
      - id: max_overall_rating
        expr: "MAX(OVERALL_RATING)"
        synonyms: [peak overall rating, top overall score]
        desc: "Highest composite overall skill rating recorded."
      - id: avg_potential_rating
        expr: "AVG(POTENTIAL)"
        synonyms: [average potential, mean potential, career ceiling]
        desc: "Average estimated maximum skill level players may reach in their careers."
      - id: avg_potential_gap
        expr: "AVG(POTENTIAL - OVERALL_RATING)"
        synonyms: [development headroom, growth gap, potential minus overall]
        desc: "Average difference between potential and current overall rating, indicating remaining development headroom."
      - id: share_of_records_with_growth_headroom
        expr: "CAST(COUNT(CASE WHEN POTENTIAL > OVERALL_RATING THEN 1 END) AS REAL) / NULLIF(COUNT(POTENTIAL, OVERALL_RATING), 0)"
        synonyms: [growth headroom rate, pct players below potential, development share]
        desc: "Proportion of attribute records where potential exceeds the current overall rating."
      - id: left_footed_share
        expr: "CAST(COUNT(CASE WHEN PREFERRED_FOOT = 'left' THEN 1 END) AS REAL) / NULLIF(COUNT(PREFERRED_FOOT), 0)"
        synonyms: [left foot percentage, left footer rate]
        desc: "Proportion of attribute records where the player's preferred foot is left."
      - id: avg_finishing
        expr: "AVG(FINISHING)"
        synonyms: [mean finishing, finishing score]
        desc: "Average rating for composure and accuracy when shooting at goal in scoring positions."
      - id: avg_short_passing
        expr: "AVG(SHORT_PASSING)"
        synonyms: [mean short passing, short pass accuracy]
        desc: "Average rating for passing accuracy over short distances."
      - id: avg_long_passing
        expr: "AVG(LONG_PASSING)"
        synonyms: [mean long passing, long pass accuracy]
        desc: "Average rating for passing accuracy over long distances."
      - id: avg_dribbling
        expr: "AVG(DRIBBLING)"
        synonyms: [mean dribbling, dribble score]
        desc: "Average rating for carrying the ball past opponents while maintaining control."
      - id: avg_ball_control
        expr: "AVG(BALL_CONTROL)"
        synonyms: [mean ball control, first touch rating]
        desc: "Average rating for receiving, trapping, and keeping possession under pressure."
      - id: avg_vision
        expr: "AVG(VISION)"
        synonyms: [mean vision, passing awareness]
        desc: "Average rating for awareness of teammates' positions and passing opportunities."
      - id: avg_sprint_speed
        expr: "AVG(SPRINT_SPEED)"
        synonyms: [mean sprint speed, top speed rating]
        desc: "Average maximum running speed over short distances."
      - id: avg_stamina
        expr: "AVG(STAMINA)"
        synonyms: [mean stamina, endurance rating]
        desc: "Average ability to sustain high physical output throughout a match."
      - id: avg_strength
        expr: "AVG(STRENGTH)"
        synonyms: [mean strength, physical power rating]
        desc: "Average physical power for shielding the ball and winning physical duels."
      - id: avg_pace_index
        expr: "AVG(CAST((SPRINT_SPEED + ACCELERATION) AS REAL) / 2)"
        synonyms: [pace score, speed composite]
        desc: "Average of sprint speed and acceleration, a combined pace indicator."
      - id: avg_defensive_index
        expr: "AVG(CAST((MARKING + STANDING_TACKLE + SLIDING_TACKLE + INTERCEPTIONS) AS REAL) / 4)"
        synonyms: [defensive composite, defending score]
        desc: "Average of marking, standing tackle, sliding tackle, and interceptions as a composite defensive indicator."
      - id: avg_attacking_index
        expr: "AVG(CAST((FINISHING + SHOT_POWER + LONG_SHOTS + VOLLEYS) AS REAL) / 4)"
        synonyms: [attacking composite, shooting score]
        desc: "Average of finishing, shot power, long shots, and volleys as a composite attacking indicator."
      - id: avg_goalkeeper_index
        expr: "AVG(CAST((GK_DIVING + GK_HANDLING + GK_KICKING + GK_POSITIONING + GK_REFLEXES) AS REAL) / 5)"
        synonyms: [goalkeeper composite, GK score]
        desc: "Average of the five goalkeeper-specific ratings (diving, handling, kicking, positioning, reflexes)."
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
    dimensions:
      - id: team_long_name
        type: derived
        logic: "DBMS_LOB.SUBSTR(TEAM_LONG_NAME, 4000, 1)"
        synonyms: [team name, club name, full team name]
        role: SliceKey
      - id: team_short_name
        type: derived
        logic: "DBMS_LOB.SUBSTR(TEAM_SHORT_NAME, 4000, 1)"
        synonyms: [team abbreviation, short team name, team code]
        role: SliceKey
      - id: has_fifa_id
        type: derived
        logic: "CASE WHEN TEAM_FIFA_API_ID IS NULL THEN 'Missing' ELSE 'Present' END"
        synonyms: [FIFA ID status, FIFA ID presence]
        role: SliceKey
      - id: team_name_initial
        type: derived
        logic: "UPPER(DBMS_LOB.SUBSTR(TEAM_LONG_NAME, 1, 1))"
        synonyms: [name first letter, alphabetical group, initial letter]
        role: SliceKey
    measures:
      - id: team_count
        expr: "COUNT(*)"
        synonyms: [number of teams, total teams, team records]
        desc: "Number of team records in the directory."
      - id: distinct_team_api_id_count
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [unique team API IDs, distinct source team count]
        desc: "Number of unique source API team identifiers, used to confirm each team is represented once."
      - id: distinct_fifa_api_id_count
        expr: "COUNT(DISTINCT TEAM_FIFA_API_ID)"
        synonyms: [unique FIFA team IDs, distinct FIFA teams]
        desc: "Number of unique FIFA API team identifiers, excluding null values."
      - id: fifa_id_coverage_pct
        expr: "CAST(100.0 * COUNT(TEAM_FIFA_API_ID) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [FIFA ID completeness, percent teams with FIFA ID]
        desc: "Percentage of team records that have a non-null FIFA API identifier."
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
    dimensions:
      - id: defence_defender_line
        type: derived
        logic: "DEFENCEDEFENDERLINECLASS"
        synonyms: [defender line, defensive line height, defensive line strategy]
        role: SliceKey
      - id: defence_team_width_class
        type: derived
        logic: "DEFENCETEAMWIDTHCLASS"
        synonyms: [defensive width, defence width class, defensive spread]
        role: SliceKey
      - id: defence_aggression_class
        type: derived
        logic: "DEFENCEAGGRESSIONCLASS"
        synonyms: [pressing style, defensive aggression category, press type]
        role: SliceKey
      - id: defence_pressure_class
        type: derived
        logic: "DEFENCEPRESSURECLASS"
        synonyms: [pressure category, press height, defensive pressure class]
        role: SliceKey
      - id: defence_pressure_band
        type: derived
        logic: "CASE WHEN DEFENCEPRESSURE < 40 THEN 'Low' WHEN DEFENCEPRESSURE < 60 THEN 'Medium' ELSE 'High' END"
        synonyms: [pressure band, pressure tier, press intensity band]
        role: SliceKey
      - id: chance_creation_positioning_class
        type: derived
        logic: "CHANCECREATIONPOSITIONINGCLASS"
        synonyms: [attacking positioning, chance creation structure, attacking movement style]
        role: SliceKey
      - id: chance_creation_shooting_class
        type: derived
        logic: "CHANCECREATIONSHOOTINGCLASS"
        synonyms: [shooting frequency, shot tendency class, shooting style]
        role: SliceKey
      - id: chance_creation_crossing_class
        type: derived
        logic: "CHANCECREATIONCROSSINGCLASS"
        synonyms: [crossing frequency, crossing style, cross tendency class]
        role: SliceKey
      - id: chance_creation_passing_class
        type: derived
        logic: "CHANCECREATIONPASSINGCLASS"
        synonyms: [passing risk level, creative passing style, pass risk class]
        role: SliceKey
      - id: buildup_positioning_class
        type: derived
        logic: "BUILDUPPLAYPOSITIONINGCLASS"
        synonyms: [build-up structure, buildup position style, build-up movement]
        role: SliceKey
      - id: buildup_passing_class
        type: derived
        logic: "BUILDUPPLAYPASSINGCLASS"
        synonyms: [build-up pass length, short or long passing, build-up passing type]
        role: SliceKey
      - id: buildup_dribbling_class
        type: derived
        logic: "BUILDUPPLAYDRIBBLINGCLASS"
        synonyms: [dribbling reliance, dribbling frequency, dribble class]
        role: SliceKey
      - id: buildup_speed_class
        type: derived
        logic: "BUILDUPPLAYSPEEDCLASS"
        synonyms: [build-up pace, tempo class, build-up speed category]
        role: SliceKey
      - id: dribbling_rating_status
        type: derived
        logic: "CASE WHEN BUILDUPPLAYDRIBBLING IS NULL THEN 'Not Recorded' ELSE 'Recorded' END"
        synonyms: [dribbling data status, dribbling coverage flag, missing dribbling flag]
        role: SliceKey
      - id: record_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(\"date\", '%Y-%m-%d %H:%M:%S'))"
        synonyms: [rating year, update year, year recorded]
        role: MeasureCandidate
      - id: record_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(\"date\", '%Y-%m-%d %H:%M:%S'))"
        synonyms: [rating month, year month, recorded period]
        role: SliceKey
    measures:
      - id: DEFENCETEAMWIDTH
        expr: "AVG(DEFENCETEAMWIDTH)"
        synonyms: [defensive width score, defence spread rating, team width rating]
        desc: "Numeric rating (typically 1 to 100) of how wide the team spreads out when defending."
      - id: DEFENCEAGGRESSION
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [defensive aggression score, pressing rating, tackling intensity]
        desc: "Numeric rating (typically 1 to 100) of the team's defensive aggression and willingness to press or tackle."
      - id: DEFENCEPRESSURE
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [pressing score, defensive pressure rating, press intensity]
        desc: "Numeric rating (typically 1 to 100) of the intensity of pressure the team applies to opponents in possession."
      - id: CHANCECREATIONSHOOTING
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [shooting rating, shot creation score, shooting tendency score]
        desc: "Numeric rating (typically 1 to 100) of the team's propensity to create and take shots on goal."
      - id: CHANCECREATIONCROSSING
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [crossing rating, cross creation score, wing play rating]
        desc: "Numeric rating (typically 1 to 100) of how frequently the team uses crosses to create scoring opportunities."
      - id: CHANCECREATIONPASSING
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [passing rating, passing creativity score, pass-based chance creation]
        desc: "Numeric rating (typically 1 to 100) of the team's passing quality and tendency to create chances through passes."
      - id: BUILDUPPLAYPASSING
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [build-up passing rating, possession passing score, passing build-up level]
        desc: "Numeric rating (typically 1 to 100) of the team's passing emphasis and effectiveness during build-up play."
      - id: BUILDUPPLAYDRIBBLING
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [dribbling rating, dribble tendency score, build-up dribbling level]
        desc: "Numeric rating (typically 1 to 100) of the team's tendency to dribble when building up play."
      - id: BUILDUPPLAYSPEED
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [build-up tempo score, play speed rating, possession pace]
        desc: "Numeric rating (typically 1 to 100) of the tempo at which the team progresses the ball during build-up."
      - id: record_count
        expr: "COUNT(ID)"
        synonyms: [number of records, snapshot count, rating count]
        desc: "Number of team tactical attribute records (one per team rating snapshot)."
      - id: distinct_team_count
        expr: "COUNT(DISTINCT TEAM_API_ID)"
        synonyms: [teams profiled, unique teams, team count]
        desc: "Number of unique teams that have at least one tactical attribute record."
      - id: avg_defence_team_width
        expr: "AVG(DEFENCETEAMWIDTH)"
        synonyms: [average defensive width, avg defence width, defensive spread score]
        desc: "Average numeric rating (typically 1 to 100) of how wide teams spread out when defending."
      - id: avg_defence_aggression
        expr: "AVG(DEFENCEAGGRESSION)"
        synonyms: [average pressing aggression, avg defensive aggression, tackling intensity]
        desc: "Average rating (typically 1 to 100) of defensive aggression and willingness to press or tackle."
      - id: avg_defence_pressure
        expr: "AVG(DEFENCEPRESSURE)"
        synonyms: [average press intensity, avg pressure score, defensive pressure index]
        desc: "Average rating (typically 1 to 100) of the intensity of pressure applied to opponents in possession."
      - id: avg_chance_creation_shooting
        expr: "AVG(CHANCECREATIONSHOOTING)"
        synonyms: [average shooting tendency, avg shot propensity, shooting score]
        desc: "Average rating (typically 1 to 100) of a team's propensity to create and take shots on goal."
      - id: avg_chance_creation_crossing
        expr: "AVG(CHANCECREATIONCROSSING)"
        synonyms: [average crossing score, avg crossing tendency, crossing index]
        desc: "Average rating (typically 1 to 100) of how frequently teams use crosses to create scoring opportunities."
      - id: avg_chance_creation_passing
        expr: "AVG(CHANCECREATIONPASSING)"
        synonyms: [average chance creation pass score, avg creative passing, passing creation index]
        desc: "Average rating (typically 1 to 100) of passing quality and tendency to create chances through passes."
      - id: avg_chance_creation_profile
        expr: "AVG(CAST((CHANCECREATIONSHOOTING + CHANCECREATIONCROSSING + CHANCECREATIONPASSING) AS REAL) / 3)"
        synonyms: [attacking creativity index, composite chance creation score, attack profile index]
        desc: "Mean of the shooting, crossing and passing chance creation ratings per record, as a composite attacking-creativity index."
      - id: avg_buildup_passing
        expr: "AVG(BUILDUPPLAYPASSING)"
        synonyms: [average build-up pass score, avg buildup passing, build-up passing index]
        desc: "Average rating (typically 1 to 100) of passing emphasis and effectiveness during build-up play."
      - id: avg_buildup_dribbling
        expr: "AVG(BUILDUPPLAYDRIBBLING)"
        synonyms: [average dribbling tendency, avg build-up dribbling, dribbling score]
        desc: "Average rating (typically 1 to 100) of a team's tendency to dribble when building up play. Null ratings are excluded from the average."
      - id: dribbling_rated_record_count
        expr: "COUNT(BUILDUPPLAYDRIBBLING)"
        synonyms: [dribbling coverage count, non-null dribbling records, dribbling data count]
        desc: "Number of records that have a non-null build-up dribbling rating; excludes the roughly two-thirds of records where it is empty."
      - id: avg_buildup_speed
        expr: "AVG(BUILDUPPLAYSPEED)"
        synonyms: [average build-up tempo, avg tempo score, build-up pace]
        desc: "Average rating (typically 1 to 100) of the tempo at which a team progresses the ball during build-up."
    joins:
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_API_ID"
        cardinality: many_to_one
      - target_table: Team
        condition: "LEFT JOIN EUROPEAN_FOOTBALL_2.TEAM ON EUROPEAN_FOOTBALL_2.TEAM_ATTRIBUTES.TEAM_FIFA_API_ID = EUROPEAN_FOOTBALL_2.TEAM.TEAM_FIFA_API_ID"
        cardinality: many_to_one
