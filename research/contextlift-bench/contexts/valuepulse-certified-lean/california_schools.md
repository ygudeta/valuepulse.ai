semantic_models:
  - table_name: frpm
    name: "California School Meal Program Eligibility"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - 2013-14 CALPADS Fall 1 Certification Status (bigint): 2013-14 CALPADS Fall 1 Certification Status (confirmed by a person)
        observed: 9,986 rows, 0% empty, 1 distinct, range 1 .. 1
        values: '1' (9,986) = Fall 1 student data submission certified
      - Academic Year (text): Academic Year (confirmed by a person)
        observed: 9,986 rows, 0% empty, 1 distinct, range 2014-2015 .. 2014-2015
      - cdscode (text): CDSCode (confirmed by a person)
        observed: 9,986 rows, 0% empty, 9,986 distinct, range 01100170109835 .. 58727695838305
      - Charter Funding Type (text): Charter Funding Type (confirmed by a person)
        observed: 9,986 rows, 88.3% empty, 3 distinct, range Directly funded .. Not in CS funding model
        values: 'Directly funded' (838) = Charter receives state funding directly, not through district; 'Locally funded' (328) = Charter receives funding through its local district; 'Not in CS funding model' (1) = Not part of the charter school funding model
      - Charter School (Y/N) (bigint): Charter School (Y/N). Values: 0: N; 1: Y (confirmed by a person)
        observed: 9,986 rows, 0.5% empty, 2 distinct, range 0 .. 1
        values: '0' (8,774) = Not a charter school; '1' (1,167) = Charter school
      - Charter School Number (text): Charter School Number (confirmed by a person)
        observed: 9,986 rows, 88.3% empty, 1,152 distinct, range 0001 .. 1700
      - County Code (text): County Code (confirmed by a person)
        observed: 9,986 rows, 0% empty, 58 distinct, range 01 .. 58
      - County Name (text): County Code (confirmed by a person)
        observed: 9,986 rows, 0% empty, 58 distinct, range Alameda .. Yuba
      - District Code (bigint): District Code (confirmed by a person)
        observed: 9,986 rows, 0% empty, 1,012 distinct, range 10017 .. 76901
      - District Name (text): District Name (confirmed by a person)
        observed: 9,986 rows, 0% empty, 1,000 distinct, range ABC Unified .. Yucaipa-Calimesa Joint Unified
      - District Type (text): District Type (confirmed by a person)
        observed: 9,986 rows, 0% empty, 8 distinct, range County Office of Education (COE) .. Unified School District
        values: 'Unified School District' (6,744) = District serving kindergarten through grade 12; 'Elementary School District' (2,356) = District serving elementary grades only; 'High School District' (529) = District serving high school grades only; 'County Office of Education (COE)' (334) = County-level education agency overseeing schools; 'State Board of Education' (10) = State-level board overseeing schools directly; 'Statewide Benefit Charter' (6) = Charter operating under statewide benefit status; 'Non-School Locations' (4) = Non-school sites such as offices or facilities; 'State Special Schools' (3) = State-operated schools for specialized student needs
      - Educational Option Type (text): Educational Option Type (confirmed by a person)
        observed: 9,986 rows, 0.5% empty, 12 distinct, range Alternative School of Choice .. Youth Authority School
        values: 'Traditional' (8,696) = Regular mainstream school program; 'Continuation School' (459) = Alternative school for students needing credit recovery; 'Alternative School of Choice' (259) = Specialized school students choose to attend; 'Community Day School' (203) = Program for expelled or probation-referred students; 'Special Education School' (128) = School serving students with disabilities; 'County Community School' (84) = County-run school for expelled or probation students; 'Juvenile Court School' (74) = School located in juvenile detention facilities; 'Opportunity School' (24) = Alternative school for students not succeeding traditionally; 'District Special Education Consortia School' (4) = Special education school run by a district consortium; 'Youth Authority School' (4) = School in state youth correctional facility; 'State Special School' (3) = State-operated school for specialized student needs; 'Home and Hospital' (3) = Instruction for students at home or in hospital
      - Enrollment (Ages 5-17) (double precision): Enrollment (Ages 5-17) (confirmed by a person)
        observed: 9,986 rows, 0.1% empty, 1,845 distinct, range 1 .. 5271
      - Enrollment (K-12) (double precision): Enrollment (K-12). Values: commonsense evidence: K-12: 1st grade - 12nd grade (confirmed by a person)
        observed: 9,986 rows, 0% empty, 1,882 distinct, range 1 .. 5333
      - Free Meal Count (Ages 5-17) (double precision): Free Meal Count (Ages 5-17). Values: commonsense evidence: eligible free rate = Free Meal Count / Enrollment (confirmed by a person)
        observed: 9,986 rows, 0.8% empty, 1,205 distinct, range 1 .. 3864
      - Free Meal Count (K-12) (double precision): Free Meal Count (K-12). Values: commonsense evidence: eligible free rate = Free Meal Count / Enrollment (confirmed by a person)
        observed: 9,986 rows, 0.6% empty, 1,216 distinct, range 1 .. 3927
      - FRPM Count (Ages 5-17) (double precision): Number of students aged 5 to 17 at the school who are eligible for free or reduced-price meals.
        observed: 9,986 rows, 0.7% empty, 1,330 distinct, range 1 .. 4347
      - FRPM Count (K-12) (double precision): Free or Reduced Price Meal Count (K-12). Values: commonsense evidence: eligible FRPM rate = FRPM / Enrollment (confirmed by a person)
        observed: 9,986 rows, 0.5% empty, 1,361 distinct, range 1 .. 4419
      - High Grade (text): High Grade (confirmed by a person)
        observed: 9,986 rows, 0% empty, 17 distinct, range 1 .. Post Secondary
        values: '12' (2,641) = Grade 12 is highest grade offered; '5' (2,534) = Grade 5 is highest grade offered; '8' (2,401) = Grade 8 is highest grade offered; '6' (2,091) = Grade 6 is highest grade offered; '3' (68) = Grade 3 is highest grade offered; '4' (65) = Grade 4 is highest grade offered; '2' (40) = Grade 2 is highest grade offered; 'Adult' (35) = Highest level is adult education; '7' (30) = Grade 7 is highest grade offered; '1' (22) = Grade 1 is highest grade offered; '9' (19) = Grade 9 is highest grade offered; 'K' (18) = Kindergarten is highest grade offered; '10' (13) = Grade 10 is highest grade offered; '11' (5) = Grade 11 is highest grade offered; 'P' (2) = Preschool is highest level offered; '13' (1) = Grade 13 (post-12) is highest level offered; 'Post Secondary' (1) = Highest level is postsecondary education
      - irc (bigint): Values: Not useful (confirmed by a person)
        observed: 9,986 rows, 0.5% empty, 2 distinct, range 0 .. 1
        values: '0' (9,212) = Income Reporting Code flag not set; '1' (729) = Income Reporting Code flag set
      - Low Grade (text): Low Grade (confirmed by a person)
        observed: 9,986 rows, 0% empty, 15 distinct, range 1 .. P
        values: 'K' (6,057) = Kindergarten is lowest grade offered; '9' (1,733) = Grade 9 is lowest grade offered; '6' (1,024) = Grade 6 is lowest grade offered; '7' (651) = Grade 7 is lowest grade offered; 'P' (181) = Preschool is lowest level offered; '5' (99) = Grade 5 is lowest grade offered; '4' (68) = Grade 4 is lowest grade offered; '10' (44) = Grade 10 is lowest grade offered; '1' (42) = Grade 1 is lowest grade offered; '3' (38) = Grade 3 is lowest grade offered; '2' (19) = Grade 2 is lowest grade offered; '11' (14) = Grade 11 is lowest grade offered; '8' (10) = Grade 8 is lowest grade offered; '12' (3) = Grade 12 is lowest grade offered; 'Adult' (3) = Lowest level is adult education
      - NSLP Provision Status (text): NSLP Provision Status (confirmed by a person)
        observed: 9,986 rows, 81.5% empty, 7 distinct, range Breakfast Provision 2 .. Provision 3
        values: 'Provision 2' (1,365) = Lunch program Provision 2 option; eligibility determined less often; 'Breakfast Provision 2' (285) = Breakfast-only Provision 2 option for free meal eligibility; 'CEP' (172) = Community Eligibility Provision; free meals for all students; 'Multiple Provision Types' (11) = Uses more than one NSLP provision type; 'Provision 1' (7) = Lunch program Provision 1 option; annual eligibility applications; 'Lunch Provision 2' (5) = Lunch-only Provision 2 option for free meal eligibility; 'Provision 3' (2) = Lunch program Provision 3 option; eligibility set once
      - Percent (%) Eligible Free (Ages 5-17) (double precision) [unit: %]: Percentage of students aged 5 to 17 at the school who are eligible for free meals.
        observed: 9,986 rows, 0.8% empty, 8,552 distinct, range 0.00179856115107914 .. 1, unit %
      - Percent (%) Eligible Free (K-12) (double precision) [unit: %]: Percentage of students in grades K-12 at the school who are eligible for free meals.
        observed: 9,986 rows, 0.6% empty, 8,658 distinct, range 0.00176056338028169 .. 1, unit %
      - Percent (%) Eligible FRPM (Ages 5-17) (double precision) [unit: %]: Percentage of students aged 5 to 17 at the school who are eligible for free or reduced-price meals.
        observed: 9,986 rows, 0.7% empty, 8,557 distinct, range 0.00220507166482911 .. 1, unit %
      - Percent (%) Eligible FRPM (K-12) (double precision) [unit: %]: Percentage of students in grades K-12 at the school who are eligible for free or reduced-price meals.
        observed: 9,986 rows, 0.5% empty, 8,623 distinct, range 0.00220507166482911 .. 1, unit %
      - School Code (text): School Code (confirmed by a person)
        observed: 9,986 rows, 0% empty, 9,942 distinct, range 0000000 .. 9010745
      - School Name (text): School Name (confirmed by a person)
        observed: 9,986 rows, 0% empty, 8,652 distinct, range 21st Century Learning Institute .. one.Charter
      - School Type (text): School Type (confirmed by a person)
        observed: 9,986 rows, 0.5% empty, 17 distinct, range Alternative Schools of Choice .. Youth Authority Facilities
        values: 'Elementary Schools (Public)' (5,584) = Public school serving elementary grades; 'High Schools (Public)' (1,331) = Public school serving high school grades; 'Intermediate/Middle Schools (Public)' (1,299) = Public school serving middle grades; 'Continuation High Schools' (459) = Alternative high school for credit recovery students; 'Alternative Schools of Choice' (259) = Specialized school students voluntarily choose to attend; 'K-12 Schools (Public)' (240) = Public school serving kindergarten through grade 12; 'Elemen Schools In 1 School Dist. (Public)' (206) = Elementary school in a single-school district; 'District Community Day Schools' (203) = District program for expelled or probation students; 'Special Education Schools (Public)' (132) = Public school serving students with disabilities; 'County Community' (75) = County-run school for expelled or probation students; 'Juvenile Court Schools' (74) = School located in juvenile detention facilities; 'Junior High Schools (Public)' (46) = Public school serving junior high grades; 'Opportunity Schools' (23) = Alternative school for students not succeeding traditionally; 'Youth Authority Facilities' (4) = School in state youth correctional facility; 'State Special Schools' (3) = State-operated school for specialized student needs; 'Preschool' (2) = School providing preschool education; 'High Schools In 1 School Dist. (Public)' (1) = High school in a single-school district
    joins:
      - target_table: schools
        condition: "LEFT JOIN schools ON frpm.cdscode = schools.cdscode"
        cardinality: many_to_one
      - target_table: satscores
        condition: "LEFT JOIN satscores ON frpm.cdscode = satscores.cds"
        cardinality: many_to_one
      - target_table: schools
        condition: "LEFT JOIN schools ON frpm.Charter School Number = schools.charternum"
        cardinality: many_to_one
    measures:
      - id: Percent (%) Eligible FRPM (Ages 5-17)
        expr: "AVG(\"Percent (%) Eligible FRPM (Ages 5-17)\")"
        synonyms: [FRPM rate (ages 5-17), free or reduced-price meal percentage, FRPM eligibility percent]
        desc: "Percentage of students aged 5 to 17 at the school who are eligible for free or reduced-price meals."
      - id: FRPM Count (Ages 5-17)
        expr: "SUM(\"FRPM Count (Ages 5-17)\")"
        synonyms: [FRPM students (ages 5-17), free or reduced-price meal eligible count, FRPM enrollment]
        desc: "Number of students aged 5 to 17 at the school who are eligible for free or reduced-price meals."
      - id: Percent (%) Eligible Free (Ages 5-17)
        expr: "AVG(\"Percent (%) Eligible Free (Ages 5-17)\")"
        synonyms: [free meal rate (ages 5-17), free meal eligibility percent, free lunch percentage]
        desc: "Percentage of students aged 5 to 17 at the school who are eligible for free meals."
      - id: Free Meal Count (Ages 5-17)
        expr: "SUM(\"Free Meal Count (Ages 5-17)\")"
        synonyms: [free meal eligible students (ages 5-17), free lunch count, free meal enrollment]
        desc: "Number of students aged 5 to 17 at the school who are eligible for free meals."
      - id: Enrollment (Ages 5-17)
        expr: "SUM(\"Enrollment (Ages 5-17)\")"
        synonyms: [student count (ages 5-17), school population (ages 5-17), total enrolled students]
        desc: "Total number of students aged 5 to 17 enrolled at the school."
      - id: Percent (%) Eligible FRPM (K-12)
        expr: "AVG(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [FRPM rate (K-12), free or reduced-price meal percentage (K-12), K-12 FRPM eligibility percent]
        desc: "Percentage of students in grades K-12 at the school who are eligible for free or reduced-price meals."
      - id: FRPM Count (K-12)
        expr: "SUM(\"FRPM Count (K-12)\")"
        synonyms: [FRPM students (K-12), free or reduced-price meal eligible count (K-12), K-12 FRPM enrollment]
        desc: "Number of students in grades K-12 at the school who are eligible for free or reduced-price meals."
      - id: Percent (%) Eligible Free (K-12)
        expr: "AVG(\"Percent (%) Eligible Free (K-12)\")"
        synonyms: [free meal rate (K-12), free meal eligibility percent (K-12), K-12 free lunch percentage]
        desc: "Percentage of students in grades K-12 at the school who are eligible for free meals."
      - id: Free Meal Count (K-12)
        expr: "SUM(\"Free Meal Count (K-12)\")"
        synonyms: [free meal eligible students (K-12), K-12 free lunch count, K-12 free meal enrollment]
        desc: "Number of students in grades K-12 at the school who are eligible for free meals."
      - id: Enrollment (K-12)
        expr: "SUM(\"Enrollment (K-12)\")"
        synonyms: [K-12 student count, school population (K-12), total K-12 enrollment]
        desc: "Total number of students in grades K-12 enrolled at the school."
      - id: total_frpm_count_ages_5_17
        expr: "SUM(\"FRPM Count (Ages 5-17)\")"
        synonyms: [FRPM students ages 5-17, total FRPM eligible 5-17, subsidized meal eligible students 5-17]
        desc: "Total number of students aged 5 to 17 eligible for free or reduced-price meals across the selected schools."
      - id: total_free_meal_count_ages_5_17
        expr: "SUM(\"Free Meal Count (Ages 5-17)\")"
        synonyms: [free meal students ages 5-17, free meal eligible 5-17]
        desc: "Total number of students aged 5 to 17 eligible for free meals across the selected schools."
      - id: total_enrollment_ages_5_17
        expr: "SUM(\"Enrollment (Ages 5-17)\")"
        synonyms: [enrolled students ages 5-17, student count 5-17]
        desc: "Total number of students aged 5 to 17 enrolled across the selected schools."
      - id: total_frpm_count_k_12
        expr: "SUM(\"FRPM Count (K-12)\")"
        synonyms: [FRPM students K-12, total FRPM eligible K-12, subsidized meal eligible students]
        desc: "Total number of students in grades K-12 eligible for free or reduced-price meals across the selected schools."
      - id: total_free_meal_count_k_12
        expr: "SUM(\"Free Meal Count (K-12)\")"
        synonyms: [free meal students K-12, free meal eligible K-12]
        desc: "Total number of students in grades K-12 eligible for free meals across the selected schools."
      - id: total_enrollment_k_12
        expr: "SUM(\"Enrollment (K-12)\")"
        synonyms: [enrolled students K-12, K-12 student count, total students]
        desc: "Total number of students in grades K-12 enrolled across the selected schools."
      - id: avg_pct_frpm_ages_5_17
        expr: "AVG(\"Percent (%) Eligible FRPM (Ages 5-17)\")"
        synonyms: [average FRPM rate ages 5-17, mean FRPM percent 5-17]
        desc: "Simple average across schools of the percentage of students aged 5 to 17 eligible for free or reduced-price meals. Unweighted by school size."
      - id: avg_pct_free_ages_5_17
        expr: "AVG(\"Percent (%) Eligible Free (Ages 5-17)\")"
        synonyms: [average free meal rate ages 5-17, mean free meal percent 5-17]
        desc: "Simple average across schools of the percentage of students aged 5 to 17 eligible for free meals. Unweighted by school size."
      - id: avg_pct_frpm_k_12
        expr: "AVG(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [average FRPM rate K-12, mean FRPM percent K-12]
        desc: "Simple average across schools of the percentage of K-12 students eligible for free or reduced-price meals. Unweighted by school size."
      - id: avg_pct_free_k_12
        expr: "AVG(\"Percent (%) Eligible Free (K-12)\")"
        synonyms: [average free meal rate K-12, mean free meal percent K-12]
        desc: "Simple average across schools of the percentage of K-12 students eligible for free meals. Unweighted by school size."
      - id: weighted_frpm_rate_k_12
        expr: "SUM(\"FRPM Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [FRPM rate K-12, overall FRPM share K-12, weighted FRPM percent K-12]
        desc: "Share of K-12 enrolled students eligible for free or reduced-price meals, computed from summed counts so larger schools carry proportional weight."
      - id: weighted_free_meal_rate_k_12
        expr: "SUM(\"Free Meal Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [free meal rate K-12, overall free meal share K-12]
        desc: "Share of K-12 enrolled students eligible for free meals, computed from summed counts so larger schools carry proportional weight."
      - id: weighted_frpm_rate_ages_5_17
        expr: "SUM(\"FRPM Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [FRPM rate ages 5-17, overall FRPM share 5-17]
        desc: "Share of students aged 5 to 17 eligible for free or reduced-price meals, computed from summed counts."
      - id: weighted_free_meal_rate_ages_5_17
        expr: "SUM(\"Free Meal Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [free meal rate ages 5-17, overall free meal share 5-17]
        desc: "Share of students aged 5 to 17 eligible for free meals, computed from summed counts."
      - id: school_count
        expr: "COUNT(DISTINCT cdscode)"
        synonyms: [number of schools, school total]
        desc: "Number of distinct schools, identified by the 14-digit CDS code."
      - id: avg_enrollment_k_12_per_school
        expr: "AVG(\"Enrollment (K-12)\")"
        synonyms: [average school size, mean enrollment K-12]
        desc: "Average number of K-12 enrolled students per school."
  - table_name: satscores
    name: "California School SAT Performance"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - avgscrmath (bigint): average scores in Math. Values: average scores in Math (confirmed by a person)
        observed: 2,269 rows, 26.3% empty, 295 distinct, range 289 .. 699
      - avgscrread (bigint): average scores in Reading. Values: average scores in Reading (confirmed by a person)
        observed: 2,269 rows, 26.3% empty, 269 distinct, range 308 .. 653
      - avgscrwrite (bigint): average scores in writing. Values: average scores in writing (confirmed by a person)
        observed: 2,269 rows, 26.3% empty, 267 distinct, range 312 .. 671
      - cds (text): California Department Schools (confirmed by a person)
        observed: 2,269 rows, 0% empty, 2,269 distinct, range 10101080000000 .. 9737830930073
      - cname (text): county name (confirmed by a person)
        observed: 2,269 rows, 0% empty, 57 distinct, range Alameda .. Yuba
      - dname (text): district name; district segment (confirmed by a person)
        observed: 2,269 rows, 0% empty, 520 distinct, range ABC Unified .. Yucaipa-Calimesa Joint Unified
      - enroll12 (bigint): enrollment (1st-12nd grade) (confirmed by a person)
        observed: 2,269 rows, 0% empty, 835 distinct, range 0 .. 43324
      - numge1500 (bigint): Number of Test Takers Whose Total SAT Scores Are Greater or Equal to 1500. Values: Number of Test Takers Whose Total SAT Scores Are Greater or Equal to 1500 commonsense evidence: Excellence Rate = NumGE1500 / NumTstTakr (confirmed by a person)
        observed: 2,269 rows, 26.3% empty, 368 distinct, range 0 .. 5837
      - numtsttakr (bigint): Number of Test Takers; Number of Test Takers in this school. Values: number of test takers in each school (confirmed by a person)
        observed: 2,269 rows, 0% empty, 547 distinct, range 0 .. 24305
      - rtype (text): rtype. Values: unuseful (confirmed by a person)
        observed: 2,269 rows, 0% empty, 2 distinct, range D .. S
        values: 'S' (1,749) = School-level record for an individual school; 'D' (520) = District-level aggregate record for a school district
      - sname (text): school name (confirmed by a person)
        observed: 2,269 rows, 22.9% empty, 1,665 distinct, range 21st Century Learning Institute .. one.Charter
    joins:
      - target_table: schools
        condition: "LEFT JOIN schools ON satscores.cds = schools.cdscode"
        cardinality: many_to_one
      - target_table: frpm
        condition: "LEFT JOIN frpm ON satscores.cds = frpm.cdscode"
        cardinality: many_to_one
    measures:
      - id: numge1500
        expr: "SUM(numge1500)"
        synonyms: [students scoring 1500 or above, high scorers count, SAT 1500+ count]
        desc: "The count of test takers whose combined SAT score was 1500 or higher."
      - id: avgscrwrite
        expr: "AVG(avgscrwrite)"
        synonyms: [average writing score, SAT writing mean, writing section average]
        desc: "The mean SAT Writing section score for students at the school."
      - id: avgscrmath
        expr: "AVG(avgscrmath)"
        synonyms: [average math score, SAT math mean, math section average]
        desc: "The mean SAT Math section score for students at the school."
      - id: avgscrread
        expr: "AVG(avgscrread)"
        synonyms: [average reading score, SAT critical reading mean, reading section average]
        desc: "The mean SAT Critical Reading section score for students at the school."
      - id: numtsttakr
        expr: "SUM(numtsttakr)"
        synonyms: [SAT test takers, number of examinees, SAT participants]
        desc: "The total count of students at the school who took the SAT."
      - id: enroll12
        expr: "SUM(enroll12)"
        synonyms: [senior enrollment, grade 12 student count, twelfth grade enrollment]
        desc: "The number of students enrolled in grade 12 at the school."
      - id: total_sat_test_takers
        expr: "SUM(CASE WHEN rtype = 'S' THEN numtsttakr END)"
        synonyms: [SAT takers, test takers, number of SAT test takers, SAT participants]
        desc: "Sum of students who took the SAT, counted from school-level records only to avoid double counting district aggregates."
      - id: total_grade12_enrollment
        expr: "SUM(CASE WHEN rtype = 'S' THEN enroll12 END)"
        synonyms: [senior enrollment, grade 12 students, seniors enrolled]
        desc: "Sum of students enrolled in grade 12, counted from school-level records only."
      - id: total_scores_1500_or_higher
        expr: "SUM(CASE WHEN rtype = 'S' THEN numge1500 END)"
        synonyms: [count scoring 1500+, high SAT scorers, students at or above 1500]
        desc: "Sum of test takers whose combined SAT score was 1500 or higher, counted from school-level records only."
      - id: avg_writing_score
        expr: "AVG(CASE WHEN rtype = 'S' THEN avgscrwrite END)"
        synonyms: [mean writing score, SAT writing average, avg writing]
        desc: "Average of school-level mean SAT Writing section scores across schools."
      - id: avg_math_score
        expr: "AVG(CASE WHEN rtype = 'S' THEN avgscrmath END)"
        synonyms: [mean math score, SAT math average, avg math]
        desc: "Average of school-level mean SAT Math section scores across schools."
      - id: avg_critical_reading_score
        expr: "AVG(CASE WHEN rtype = 'S' THEN avgscrread END)"
        synonyms: [mean reading score, SAT reading average, avg critical reading]
        desc: "Average of school-level mean SAT Critical Reading section scores across schools."
      - id: avg_composite_score
        expr: "AVG(CASE WHEN rtype = 'S' THEN avgscrwrite + avgscrmath + avgscrread END)"
        synonyms: [combined SAT score, total SAT average, average total score]
        desc: "Average of the sum of the three school-level mean SAT section scores (Writing, Math, Critical Reading) across schools."
      - id: sat_participation_rate
        expr: "SUM(CASE WHEN rtype = 'S' THEN numtsttakr END) * 1.0 / NULLIF(SUM(CASE WHEN rtype = 'S' THEN enroll12 END), 0)"
        synonyms: [SAT take rate, test participation rate, percent of seniors taking SAT]
        desc: "Share of grade 12 students who took the SAT, calculated as total test takers divided by total grade 12 enrollment, using school-level records only."
      - id: pct_scoring_1500_or_higher
        expr: "SUM(CASE WHEN rtype = 'S' THEN numge1500 END) * 1.0 / NULLIF(SUM(CASE WHEN rtype = 'S' THEN numtsttakr END), 0)"
        synonyms: [share scoring 1500+, high score rate, percent of test takers above 1500]
        desc: "Share of SAT test takers whose combined score was 1500 or higher, calculated as students at or above 1500 divided by total test takers, using school-level records only."
  - table_name: schools
    name: "California Schools Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - admemail1 (text): administrator's email address. Values: The superintendent’s or principal’s email address. commonsense evidence: Only active and pending districts and schools will display administrator information, if applicable. (confirmed by a person)
        observed: 17,686 rows, 34% empty, 10,492 distinct
      - admemail2 (text): The email address of the second administrator associated with the school.
        observed: 17,686 rows, 97.6% empty, 382 distinct
      - admemail3 (text): Values: not useful (confirmed by a person)
        observed: 17,686 rows, 99.8% empty, 42 distinct
      - admfname1 (text): administrator's first name. Values: The superintendent’s or principal’s first name. commonsense evidence: Only active and pending districts and schools will display administrator information, if applicable. (confirmed by a person)
        observed: 17,686 rows, 33.8% empty, 2,327 distinct
      - admfname2 (text): Values: SAME as 1 (confirmed by a person)
        observed: 17,686 rows, 97.6% empty, 285 distinct
      - admfname3 (text): Values: not useful (confirmed by a person)
        observed: 17,686 rows, 99.8% empty, 40 distinct
      - admlname1 (text): administrator's last name. Values: The superintendent’s or principal’s last name. commonsense evidence: Only active and pending districts and schools will display administrator information, if applicable. (confirmed by a person)
        observed: 17,686 rows, 33.8% empty, 6,394 distinct
      - admlname2 (text): The last name of the second administrator associated with the school.
        observed: 17,686 rows, 97.6% empty, 363 distinct
      - admlname3 (text): Values: not useful (confirmed by a person)
        observed: 17,686 rows, 99.8% empty, 42 distinct
      - cdscode (text): The unique California Department of Education County-District-School code that identifies each school.
        observed: 17,686 rows, 0% empty, 17,686 distinct, range 01100170000000 .. 58727695838305
      - charter (bigint): This field identifies a charter school.. Values: The field is coded as follows: · 1 = The school is a charter · 0 = The school is not a charter (confirmed by a person)
        observed: 17,686 rows, 7.7% empty, 2 distinct, range 0 .. 1
        values: '0' (14,588) = Not a charter school; '1' (1,729) = Charter school
      - charternum (text): The charter school number,. Values: 4-digit number assigned to a charter school. (confirmed by a person)
        observed: 17,686 rows, 89.8% empty, 1,763 distinct, range 0000 .. 1838
      - city (text): City (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 1,165 distinct, range Acampo .. Zenia
      - closeddate (text): The date the school closed. (confirmed by a person)
        observed: 17,686 rows, 67.8% empty, 899 distinct, range 1980-07-01 .. 2016-09-01, format YYYY-MM-DD
      - county (text): County name (confirmed by a person)
        observed: 17,686 rows, 0% empty, 58 distinct, range Alameda .. Yuba
      - district (text): District (confirmed by a person)
        observed: 17,686 rows, 0% empty, 1,411 distinct, range ABC Unified .. Yucaipa-Calimesa Joint Unified
      - doc (text): District Ownership Code. Values: The District Ownership Code (DOC) is the numeric code used to identify the category of the Administrative Authority. • 00 - County Office of Education • 02 – State Board of Education • 03 – Statewide Benefit Charter • 31 – State Special Schools • 34 – Non-school Location* • 52 – Elementary School District • 54 – Unified School District • 56 – High School District • 98 – Regional Occupational Center/Program (ROC/P) commonsense evidence: *Only the California Educat... (confirmed by a person)
        observed: 17,686 rows, 0% empty, 12 distinct, range 00 .. 99
        values: '54' (10,190) = Unified school district; '52' (4,378) = Elementary school district; '00' (1,703) = County office of education; '56' (1,079) = High school district; '98' (156) = Regional occupation center or program; '02' (69) = State board of education; '34' (49) = Non-school location; '58' (33) = Community college district; '03' (11) = Statewide benefit charter; '99' (10) = Administration only; '31' (6) = State special schools; '42' (2) = Joint powers authority
      - doctype (text): The District Ownership Code Type; The District Ownership Code Type is the text description of the DOC category.. Values: (See text values in DOC field description above) (confirmed by a person)
        observed: 17,686 rows, 0% empty, 12 distinct, range Administration Only .. Unified School District
        values: 'Unified School District' (10,190) = District serving both elementary and high grades; 'Elementary School District' (4,378) = District serving elementary grades only; 'County Office of Education (COE)' (1,703) = County-level education office; 'High School District' (1,079) = District serving high school grades only; 'Regional Occupation Center/Program (ROC/P)' (156) = Regional vocational training center or program; 'State Board of Education' (69) = State-level education board oversight; 'Non-School Locations' (49) = Sites not classified as schools; 'Community College District' (33) = Community college district office; 'Statewide Benefit Charter' (11) = Charter operating statewide under benefit model; 'Administration Only' (10) = Administrative office without instruction; 'State Special Schools' (6) = State-operated special schools office; 'Joint Powers Authority (JPA)' (2) = Multi-agency joint governing authority
      - edopscode (text): Education Option Code; The Education Option Code is a short text description of the type of education offered.. Values: • ALTSOC – Alternative School of Choice • COMM – County Community School • COMMDAY – Community Day School • CON – Continuation School • JUV – Juvenile Court School • OPP – Opportunity School • YTH – Youth Authority School • SSS – State Special School • SPEC – Special Education School • TRAD – Traditional • ROP – Regional Occupational Program • HOMHOS – Home and Hospital • SPECO... (confirmed by a person)
        observed: 17,686 rows, 32.3% empty, 13 distinct, range ALTSOC .. YTH
        values: 'TRAD' (10,103) = Traditional; 'CON' (539) = Continuation school; 'COMMDAY' (486) = Community day school; 'ALTSOC' (320) = Alternative school of choice; 'SPEC' (228) = Special education school; 'COMM' (133) = County community school; 'JUV' (94) = Juvenile court school; 'OPP' (47) = Opportunity school; 'YTH' (6) = Youth authority school; 'ROP' (6) = Regional occupational program; 'HOMHOS' (5) = Home and hospital instruction; 'SPECON' (5) = District special education consortia school; 'SSS' (3) = State special school
      - edopsname (text): Educational Option Name. Values: The Educational Option Name is the long text description of the type of education being offered. (confirmed by a person)
        observed: 17,686 rows, 32.3% empty, 13 distinct, range Alternative School of Choice .. Youth Authority School
        values: 'Traditional' (10,103) = Standard traditional school operation; 'Continuation School' (539) = Serves students needing credit recovery or alternative completion; 'Community Day School' (486) = Short-term program for expelled or at-risk students; 'Alternative School of Choice' (320) = Alternative school students select voluntarily; 'Special Education School' (228) = Serves students with special education needs; 'County Community School' (133) = County-run school for expelled or at-risk students; 'Juvenile Court School' (94) = Education for youth in juvenile court facilities; 'Opportunity School' (47) = Serves students needing a flexible alternative setting; 'Youth Authority School' (6) = Operated under state youth correctional authority; 'ROP' (6) = Regional occupational program vocational training; 'District Special Education Consortia School' (5) = Special education school run by a district consortium; 'Home and Hospital' (5) = Instruction for students confined at home or hospital; 'State Special School' (3) = State-operated school for specialized student populations
      - eilcode (text): Educational Instruction Level Code; The Educational Instruction Level Code is a short text description of the institution's type relative to the grade range served.. Values: • A – Adult • ELEM – Elementary • ELEMHIGH – Elementary-High Combination • HS – High School • INTMIDJR – Intermediate/Middle/Junior High • PS – Preschool • UG – Ungraded (confirmed by a person)
        observed: 17,686 rows, 7.7% empty, 7 distinct, range A .. UG
        values: 'ELEM' (7,298) = Elementary; 'HS' (3,367) = High school; 'UG' (2,525) = Ungraded; 'INTMIDJR' (1,845) = Intermediate, middle, or junior high; 'ELEMHIGH' (774) = Combined elementary and high school; 'A' (352) = Adult; 'PS' (156) = Preschool
      - eilname (text): Educational Instruction Level Name; The Educational Instruction Level Name is the long text description of the institution’s type relative to the grade range served.. Values: The Educational Instruction Level Name is the long text description of the institution’s type relative to the grade range served. (confirmed by a person)
        observed: 17,686 rows, 7.7% empty, 7 distinct, range Adult .. Ungraded
        values: 'Elementary' (7,298) = Elementary grades instruction level; 'High School' (3,367) = High school grades instruction level; 'Ungraded' (2,525) = Ungraded instruction with no fixed grade levels; 'Intermediate/Middle/Junior High' (1,845) = Intermediate, middle, or junior high grades; 'Elementary-High Combination' (774) = Combined elementary through high school grades; 'Adult' (352) = Adult education instruction level; 'Preschool' (156) = Preschool instruction level
      - ext (text): extension; The phone number extension of the school, district, or administrative authority.. Values: The phone number extension of the school, district, or administrative authority. (confirmed by a person)
        observed: 17,686 rows, 96.9% empty, 379 distinct
      - fundingtype (text): Indicates the charter school funding type. Values: Values are as follows: · Not in CS (California School) funding model · Locally funded · Directly funded (confirmed by a person)
        observed: 17,686 rows, 90.7% empty, 3 distinct, range Directly funded .. Not in CS funding model
        values: 'Directly funded' (1,176) = Receives state funds directly; 'Locally funded' (460) = Funded through local district or sponsor; 'Not in CS funding model' (6) = Not part of charter school funding model
      - gsoffered (text): grade span offered; The grade span offered is the lowest grade and the highest grade offered or supported by the school, district, or administrative authority. This field might differ from the grade span served as reported in the most recent certified California Longitudinal Pupil Achievement (CALPADS) Fall 1 data collection.. Values: For example XYZ School might display the following data: GSoffered = P–Adult GSserved = K–12 (confirmed by a person)
        observed: 17,686 rows, 21.9% empty, 94 distinct, range 1 .. P-Post Secondary
      - gsserved (text): grade span served.; It is the lowest grade and the highest grade of student enrollment as reported in the most recent certified CALPADS Fall 1 data collection. Only K–12 enrollment is reported through CALPADS. This field may differ from the grade span offered.. Values: commonsense evidence: 1. Only K–12 enrollment is reported through CALPADS 2. Note: Special programs at independent study, alternative education, and special education schools will often exceed the typical grade span for schools of... (confirmed by a person)
        observed: 17,686 rows, 32.5% empty, 81 distinct, range 1 .. K-9
      - lastupdate (text): Values: when is this record updated last time (confirmed by a person)
        observed: 17,686 rows, 0% empty, 757 distinct, range 1999-06-24 .. 2016-10-12, format YYYY-MM-DD
      - latitude (double precision): The angular distance (expressed in degrees) between the location of the school, district, or administrative authority and the equator measured north to south.. Values: The angular distance (expressed in degrees) between the location of the school, district, or administrative authority and the equator measured north to south. (confirmed by a person)
        observed: 17,686 rows, 27.3% empty, 11,436 distinct, range 32.547737 .. 44.219305
      - longitude (double precision): The angular distance (expressed in degrees) between the location of the school, district, or administrative authority and the prime meridian (Greenwich, England) measured from west to east.. Values: The angular distance (expressed in degrees) between the location of the school, district, or administrative authority and the prime meridian (Greenwich, England) measured from west to east. (confirmed by a person)
        observed: 17,686 rows, 27.3% empty, 11,278 distinct, range -124.28481 .. -83.781133
      - magnet (bigint): This field identifies whether a school is a magnet school and/or provides a magnet program.. Values: The field is coded as follows: · 1 = Magnet - The school is a magnet school and/or offers a magnet program. · 0 = Not Magnet - The school is not a magnet school and/or does not offer a magnet program. commonsense evidence: Note: Preschools and adult education centers do not contain a magnet school indicator. (confirmed by a person)
        observed: 17,686 rows, 40% empty, 2 distinct, range 0 .. 1
        values: '0' (10,091) = Not designated as a magnet school; '1' (519) = Designated as a magnet school
      - mailcity (text): mailing city. Values: The city associated with the mailing address of the school, district, or administrative authority. Note: Many entities have not provided a mailing address city. For your convenience we have filled the unpopulated MailCity cells with City data. (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 1,132 distinct, range Acampo .. Yucca Valley
      - mailstate (text): mailing state. Values: The state within the mailing address. For your convenience we have filled the unpopulated MailState cells with State data. (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 1 distinct, range CA .. CA
        values: 'CA' (17,394) = California
      - mailstrabr (text): mailing street address. Values: the abbreviated mailing street address of the school, district, or administrative authority.Note: Many active entities have not provided a mailing street address. For your convenience we have filled the unpopulated MailStrAbr cells with StreetAbr data. (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 12,429 distinct, range (Never Opened Per Cbeds Dir.) .. c/o Arvin High PO Box 518
      - mailstreet (text): MailStreet. Values: The unabbreviated mailing address of the school, district, or administrative authority. Note: 1) Some entities (primarily closed or retired schools) may not have data in this field; 2) Many active entities have not provided a mailing street address. For your convenience we have filled the unpopulated MailStreet cells with Street data. (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 12,395 distinct, range (Never Opened Per Cbeds Dir.) .. c/o Arvin High PO Box 518
      - mailzip (text): mailing zip. Values: The zip code associated with the mailing address of the school, district, or administrative authority. Note: Many entities have not provided a mailing address zip code. For your convenience we have filled the unpopulated MailZip cells with Zip data. (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 10,298 distinct, range 65546 .. 97635-0084
      - ncesdist (text): National Center for Educational Statistics school district identification number; This field represents the 7-digit National Center for Educational Statistics (NCES) school district identification number. The first 2 digits identify the state and the last 5 digits identify the school district. Combined, they make a unique 7-digit ID for each school district. (confirmed by a person)
        observed: 17,686 rows, 5.8% empty, 1,193 distinct, range 0600001 .. 0691137
      - ncesschool (text): National Center for Educational Statistics school identification number; This field represents the 5-digit NCES school identification number. The NCESSchool combined with the NCESDist form a unique 12-digit ID for each school. (confirmed by a person)
        observed: 17,686 rows, 28.5% empty, 12,321 distinct, range 00001 .. 14003
      - opendate (text): The date the school opened. (confirmed by a person)
        observed: 17,686 rows, 7.7% empty, 1,406 distinct, range 1850-07-01 .. 2017-09-22, format YYYY-MM-DD
      - phone (text): Phone (confirmed by a person)
        observed: 17,686 rows, 33.7% empty, 10,632 distinct
      - school (text): School (confirmed by a person)
        observed: 17,686 rows, 7.7% empty, 13,875 distinct, range '3R' Middle .. one.Charter
      - soc (text): School Ownership Code; The School Ownership Code is a numeric code used to identify the type of school.. Values: • 08 - Preschool • 09 – Special Education Schools (Public) • 11 – Youth Authority Facilities (CEA) • 13 – Opportunity Schools • 14 – Juvenile Court Schools • 15 – Other County or District Programs • 31 – State Special Schools • 60 – Elementary School (Public) • 61 – Elementary School in 1 School District (Public) • 62 – Intermediate/Middle Schools (Public) • 63 – Alternative Schools o... (confirmed by a person)
        observed: 17,686 rows, 7.7% empty, 20 distinct, range 08 .. 98
        values: '60' (7,591) = Elementary schools; '66' (1,776) = High schools; '62' (1,652) = Intermediate or middle schools; '68' (754) = Continuation high schools; '09' (750) = Special education schools; '69' (615) = District community day schools; '70' (551) = Adult education centers; '10' (500) = Alternative schools of choice; '63' (500) = County community schools; '65' (438) = K-12 schools; '61' (273) = Elementary schools in single-school districts; '08' (272) = Preschool programs; '14' (254) = Juvenile court schools; '64' (122) = Junior high schools; '13' (120) = Opportunity schools; '98' (86) = Regional occupational center or program; '11' (43) = Youth authority facilities; '15' (11) = Other county or district programs; '67' (6) = High schools in single-school districts; '31' (3) = State special schools
      - soctype (text): School Ownership Code Type; The School Ownership Code Type is the text description of the type of school.. Values: The School Ownership Code Type is the text description of the type of school. (confirmed by a person)
        observed: 17,686 rows, 7.7% empty, 20 distinct, range Adult Education Centers .. Youth Authority Facilities
        values: 'Elementary Schools (Public)' (7,591) = Public elementary schools; 'High Schools (Public)' (1,776) = Public high schools; 'Intermediate/Middle Schools (Public)' (1,652) = Public intermediate or middle schools; 'Continuation High Schools' (754) = Continuation high schools for credit recovery; 'Special Education Schools (Public)' (750) = Public special education schools; 'District Community Day Schools' (615) = District-run community day schools; 'Adult Education Centers' (551) = Adult education centers; 'Alternative Schools of Choice' (500) = Alternative schools students choose voluntarily; 'County Community' (500) = County community schools; 'K-12 Schools (Public)' (438) = Public schools spanning kindergarten through grade 12; 'Elemen Schools In 1 School Dist. (Public)' (273) = Elementary schools in single-school districts; 'Preschool' (272) = Preschool programs; 'Juvenile Court Schools' (254) = Schools within juvenile court facilities; 'Junior High Schools (Public)' (122) = Public junior high schools; 'Opportunity Schools' (120) = Flexible alternative schools for at-risk students; 'ROC/ROP' (86) = Regional occupational center or program; 'Youth Authority Facilities' (43) = Schools within youth correctional facilities; 'Other County Or District Programs' (11) = Other county or district-run programs; 'High Schools In 1 School Dist. (Public)' (6) = High schools in single-school districts; 'State Special Schools' (3) = State-operated special schools
      - state (text): State (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 1 distinct, range CA .. CA
        values: 'CA' (17,393) = California
      - statustype (text): This field identifies the status of the district.. Values: Definitions of the valid status types are listed below: · Active: The district is in operation and providing instructional services. · Closed: The district is not in operation and no longer providing instructional services. · Merged: The district has combined with another district or districts. · Pending: The district has not opened for operation and instructional services yet, but plans to open within the next 9–12 months. (confirmed by a person)
        observed: 17,686 rows, 0% empty, 4 distinct, range Active .. Pending
        values: 'Active' (11,708) = Currently operating; 'Closed' (4,518) = No longer operating; 'Merged' (1,448) = Combined into another school; 'Pending' (12) = Status not yet finalized
      - street (text): Street (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 13,593 distinct, range 1 Carnes Road .. Zenia Lake Mountain Road & Burgess Ranch Road HC 62 Box 54
      - streetabr (text): street address; The abbreviated street address of the school, district, or administrative authority’s physical location.. Values: The abbreviated street address of the school, district, or administrative authority’s physical location. Note: Some records (primarily records of closed or retired schools) may not have data in this field. (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 13,633 distinct, range 1 Carnes Rd. .. Zenia Lake Mountain Rd. & Burgess Ranch Rd. HC 62 Box 54
      - virtual (text): This field identifies the type of virtual instruction offered by the school. Virtual instruction is instruction in which students and teachers are separated by time and/or location, and interaction occurs via computers and/or telecommunications technologies.. Values: The field is coded as follows: · F = Exclusively Virtual – The school has no physical building where students meet with each other or with teachers, all instruction is virtual. · V = Primarily Virtual – The school focuses on a syste... (confirmed by a person)
        observed: 17,686 rows, 38.8% empty, 3 distinct, range F .. P
        values: 'N' (9,703) = Not virtual; in-person instruction; 'P' (1,046) = Partially virtual instruction; 'F' (69) = Fully virtual instruction
      - website (text): The website address of the school, district, or administrative authority.. Values: The website address of the school, district, or administrative authority. (confirmed by a person)
        observed: 17,686 rows, 60.6% empty, 4,082 distinct, range acornstooakscharter.org .. www.yumingschool.org
      - zip (text): Zip (confirmed by a person)
        observed: 17,686 rows, 1.7% empty, 11,184 distinct, range 82025-1703 .. 97635-0084
    joins:
      - target_table: satscores
        condition: "LEFT JOIN satscores ON schools.cdscode = satscores.cds"
        cardinality: many_to_one
      - target_table: frpm
        condition: "LEFT JOIN frpm ON schools.cdscode = frpm.cdscode"
        cardinality: many_to_one
      - target_table: frpm
        condition: "LEFT JOIN frpm ON schools.charternum = frpm.Charter School Number"
        cardinality: many_to_one
    measures:
      - id: total_schools
        expr: "COUNT(*)"
        synonyms: [school count, number of schools, total school records]
        desc: "Count of school records in the directory, including active, closed, merged, and pending schools."
      - id: distinct_schools_cds
        expr: "COUNT(DISTINCT cdscode)"
        synonyms: [unique schools, CDS school count]
        desc: "Count of unique schools by California Department of Education County-District-School code."
      - id: distinct_districts
        expr: "COUNT(DISTINCT NULLIF(ncesdist, ''))"
        synonyms: [district count, number of districts, unique districts]
        desc: "Count of unique districts by NCES district identifier, excluding blank identifiers."
      - id: distinct_counties
        expr: "COUNT(DISTINCT county)"
        synonyms: [county count, number of counties]
        desc: "Count of unique counties represented in the school directory."
      - id: active_schools
        expr: "COUNT(*) FILTER(WHERE statustype = 'Active')"
        synonyms: [operating schools, currently open schools]
        desc: "Count of schools whose current status is Active (currently operating)."
      - id: closed_schools
        expr: "COUNT(*) FILTER(WHERE statustype = 'Closed')"
        synonyms: [shuttered schools, discontinued schools, no longer operating schools]
        desc: "Count of schools whose current status is Closed (no longer operating)."
      - id: merged_schools
        expr: "COUNT(*) FILTER(WHERE statustype = 'Merged')"
        synonyms: [consolidated schools, combined schools]
        desc: "Count of schools whose current status is Merged (combined into another school)."
      - id: school_closure_rate
        expr: "COUNT(*) FILTER(WHERE statustype = 'Closed') * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [closure percentage, closed share]
        desc: "Share of all school records whose status is Closed."
      - id: charter_schools
        expr: "SUM(charter)"
        synonyms: [charter count, number of charter schools]
        desc: "Count of schools flagged as charter schools (charter = 1)."
      - id: charter_share
        expr: "SUM(charter) * 1.0 / NULLIF(COUNT(charter), 0)"
        synonyms: [charter percentage, charter penetration]
        desc: "Proportion of schools flagged as charter schools, out of all records with a charter flag."
      - id: magnet_schools
        expr: "SUM(magnet)"
        synonyms: [magnet count, magnet program schools]
        desc: "Count of schools designated as magnet schools (magnet = 1)."
      - id: magnet_share
        expr: "SUM(magnet) * 1.0 / NULLIF(COUNT(magnet), 0)"
        synonyms: [magnet percentage]
        desc: "Proportion of schools designated as magnet, out of all records with a magnet flag."
      - id: partially_virtual_schools
        expr: "COUNT(*) FILTER(WHERE virtual = 'P')"
        synonyms: [hybrid schools, blended learning schools]
        desc: "Count of schools offering partially virtual instruction (virtual = 'P')."
      - id: fully_virtual_schools
        expr: "COUNT(*) FILTER(WHERE virtual = 'F')"
        synonyms: [online schools, fully online schools]
        desc: "Count of schools offering fully virtual instruction (virtual = 'F')."
      - id: geocoded_schools
        expr: "COUNT(latitude)"
        synonyms: [mapped schools, schools with coordinates]
        desc: "Count of schools with a recorded latitude, indicating a mapped physical location."
      - id: geocoding_coverage_rate
        expr: "COUNT(latitude) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [coordinate coverage, location completeness]
        desc: "Share of school records that have a recorded latitude coordinate."
      - id: schools_with_website_rate
        expr: "COUNT(NULLIF(website, '')) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [web presence rate, website availability]
        desc: "Share of school records that have a non-blank official website URL."
      - id: schools_with_nces_id
        expr: "COUNT(NULLIF(ncesschool, ''))"
        synonyms: [NCES-matched schools, federally identified schools]
        desc: "Count of schools that have an NCES school identifier on record."
