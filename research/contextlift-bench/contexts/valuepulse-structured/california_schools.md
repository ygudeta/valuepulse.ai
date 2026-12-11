semantic_models:
  - table_name: frpm
    name: "California School Meal Program Eligibility"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - 2013-14 CALPADS Fall 1 Certification Status (bigint) · CALPADS Fall 1 certification code
        observed: 9,986 rows, 0% empty, 1 distinct, range 1 .. 1
        values: '1' (9,986) = Fall 1 student data submission certified
        rule: All rows share value 1 (certified), so the column does not distinguish schools.
      - Academic Year (text) · School year of record
        observed: 9,986 rows, 0% empty, 1 distinct, range 2014-2015 .. 2014-2015
        rule: All rows show 2014-2015; the 2013-14 in the description is only an example.
      - cdscode (text) · 14-digit CDE school identifier
        observed: 9,986 rows, 0% empty, 9,986 distinct, range 01100170109835 .. 58727695838305
        rule: Unique per row; combines county, district, and school codes; keep as text to preserve leading zeros.
        points to: many rows here → one schools row (join schools.cdscode); many rows here → one satscores row (join satscores.cds)
      - Charter Funding Type (text) · Charter funding category
        observed: 9,986 rows, 88.3% empty, 3 distinct, range Directly funded .. Not in CS funding model
        values: 'Directly funded' (838) = Charter receives state funding directly, not through district; 'Locally funded' (328) = Charter receives funding through its local district; 'Not in CS funding model' (1) = Not part of the charter school funding model
        rule: Mostly empty; appears to be populated only for charter schools.
      - Charter School (Y/N) (bigint) · Charter school flag
        observed: 9,986 rows, 0.5% empty, 2 distinct, range 0 .. 1
        values: '0' (8,774) = Not a charter school; '1' (1,167) = Charter school
        rule: 1 = charter, 0 = not charter; 0.5% empty, so handle nulls explicitly.
      - Charter School Number (text) · State charter school number
        observed: 9,986 rows, 88.3% empty, 1,152 distinct, range 0001 .. 1700
        rule: Text with leading zeros (e.g., 0001); keep as text when joining or filtering.
      - County Code (text) · Two-digit county code
        observed: 9,986 rows, 0% empty, 58 distinct, range 01 .. 58
        rule: Text with leading zeros (e.g., 01); compare as text.
      - County Name (text) · California county name
        observed: 9,986 rows, 0% empty, 58 distinct, range Alameda .. Yuba
      - District Code (bigint) · District numeric code
        observed: 9,986 rows, 0% empty, 1,012 distinct, range 10017 .. 76901
      - District Name (text) · Official district name
        observed: 9,986 rows, 0% empty, 1,000 distinct, range ABC Unified .. Yucaipa-Calimesa Joint Unified
      - District Type (text) · School district category
        observed: 9,986 rows, 0% empty, 8 distinct, range County Office of Education (COE) .. Unified School District
        values: 'Unified School District' (6,744) = District serving kindergarten through grade 12; 'Elementary School District' (2,356) = District serving elementary grades only; 'High School District' (529) = District serving high school grades only; 'County Office of Education (COE)' (334) = County-level education agency overseeing schools; 'State Board of Education' (10) = State-level board overseeing schools directly; 'Statewide Benefit Charter' (6) = Charter operating under statewide benefit status; 'Non-School Locations' (4) = Non-school sites such as offices or facilities; 'State Special Schools' (3) = State-operated schools for specialized student needs
      - Educational Option Type (text) · Educational program model
        observed: 9,986 rows, 0.5% empty, 12 distinct, range Alternative School of Choice .. Youth Authority School
        values: 'Traditional' (8,696) = Regular mainstream school program; 'Continuation School' (459) = Alternative school for students needing credit recovery; 'Alternative School of Choice' (259) = Specialized school students choose to attend; 'Community Day School' (203) = Program for expelled or probation-referred students; 'Special Education School' (128) = School serving students with disabilities; 'County Community School' (84) = County-run school for expelled or probation students; 'Juvenile Court School' (74) = School located in juvenile detention facilities; 'Opportunity School' (24) = Alternative school for students not succeeding traditionally; 'District Special Education Consortia School' (4) = Special education school run by a district consortium; 'Youth Authority School' (4) = School in state youth correctional facility; 'State Special School' (3) = State-operated school for specialized student needs; 'Home and Hospital' (3) = Instruction for students at home or in hospital
      - Enrollment (Ages 5-17) (double precision) · Enrolled students, ages 5-17
        observed: 9,986 rows, 0.1% empty, 1,845 distinct, range 1 .. 5271
      - Enrollment (K-12) (double precision) · Enrolled students, grades K-12
        observed: 9,986 rows, 0% empty, 1,882 distinct, range 1 .. 5333
      - Free Meal Count (Ages 5-17) (double precision) · Free-meal students, ages 5-17
        observed: 9,986 rows, 0.8% empty, 1,205 distinct, range 1 .. 3864
      - Free Meal Count (K-12) (double precision) · Free-meal students, grades K-12
        observed: 9,986 rows, 0.6% empty, 1,216 distinct, range 1 .. 3927
      - FRPM Count (Ages 5-17) (double precision) · FRPM-eligible students, ages 5-17
        observed: 9,986 rows, 0.7% empty, 1,330 distinct, range 1 .. 4347
      - FRPM Count (K-12) (double precision) · FRPM-eligible students, grades K-12
        observed: 9,986 rows, 0.5% empty, 1,361 distinct, range 1 .. 4419
      - High Grade (text) · Highest grade offered
        observed: 9,986 rows, 0% empty, 17 distinct, range 1 .. Post Secondary
        values: '12' (2,641) = Grade 12 is highest grade offered; '5' (2,534) = Grade 5 is highest grade offered; '8' (2,401) = Grade 8 is highest grade offered; '6' (2,091) = Grade 6 is highest grade offered; '3' (68) = Grade 3 is highest grade offered; '4' (65) = Grade 4 is highest grade offered; '2' (40) = Grade 2 is highest grade offered; 'Adult' (35) = Highest level is adult education; '7' (30) = Grade 7 is highest grade offered; '1' (22) = Grade 1 is highest grade offered; '9' (19) = Grade 9 is highest grade offered; 'K' (18) = Kindergarten is highest grade offered; '10' (13) = Grade 10 is highest grade offered; '11' (5) = Grade 11 is highest grade offered; 'P' (2) = Preschool is highest level offered; '13' (1) = Grade 13 (post-12) is highest level offered; 'Post Secondary' (1) = Highest level is postsecondary education
        rule: Stored as text; includes 'Adult' and 'Post Secondary', so numeric comparisons need casting with care.
      - irc (bigint) · Income reporting code flag
        observed: 9,986 rows, 0.5% empty, 2 distinct, range 0 .. 1
        values: '0' (9,212) = Income Reporting Code flag not set; '1' (729) = Income Reporting Code flag set
        rule: Definition is not specified in the input; confirm with the data source before interpreting.
      - Low Grade (text) · Lowest grade offered
        observed: 9,986 rows, 0% empty, 15 distinct, range 1 .. P
        values: 'K' (6,057) = Kindergarten is lowest grade offered; '9' (1,733) = Grade 9 is lowest grade offered; '6' (1,024) = Grade 6 is lowest grade offered; '7' (651) = Grade 7 is lowest grade offered; 'P' (181) = Preschool is lowest level offered; '5' (99) = Grade 5 is lowest grade offered; '4' (68) = Grade 4 is lowest grade offered; '10' (44) = Grade 10 is lowest grade offered; '1' (42) = Grade 1 is lowest grade offered; '3' (38) = Grade 3 is lowest grade offered; '2' (19) = Grade 2 is lowest grade offered; '11' (14) = Grade 11 is lowest grade offered; '8' (10) = Grade 8 is lowest grade offered; '12' (3) = Grade 12 is lowest grade offered; 'Adult' (3) = Lowest level is adult education
        rule: Stored as text; 'K' and 'P' (preschool) are non-numeric codes, so cast carefully when comparing.
      - NSLP Provision Status (text) · National School Lunch provision type
        observed: 9,986 rows, 81.5% empty, 7 distinct, range Breakfast Provision 2 .. Provision 3
        values: 'Provision 2' (1,365) = Lunch program Provision 2 option; eligibility determined less often; 'Breakfast Provision 2' (285) = Breakfast-only Provision 2 option for free meal eligibility; 'CEP' (172) = Community Eligibility Provision; free meals for all students; 'Multiple Provision Types' (11) = Uses more than one NSLP provision type; 'Provision 1' (7) = Lunch program Provision 1 option; annual eligibility applications; 'Lunch Provision 2' (5) = Lunch-only Provision 2 option for free meal eligibility; 'Provision 3' (2) = Lunch program Provision 3 option; eligibility set once
        rule: 81.5% empty; blank likely means no provision status reported, not a separate category.
      - Percent (%) Eligible Free (Ages 5-17) (double precision) · Free-meal share, ages 5-17 [unit: %]
        observed: 9,986 rows, 0.8% empty, 8,552 distinct, range 0.00179856115107914 .. 1, unit %
        rule: Values range 0 to 1 as fractions despite the % unit; check scale before multiplying by 100.
      - Percent (%) Eligible Free (K-12) (double precision) · Free-meal share, grades K-12 [unit: %]
        observed: 9,986 rows, 0.6% empty, 8,658 distinct, range 0.00176056338028169 .. 1, unit %
        rule: Values range 0 to 1 as fractions despite the % unit; check scale before multiplying by 100.
      - Percent (%) Eligible FRPM (Ages 5-17) (double precision) · FRPM share, ages 5-17 [unit: %]
        observed: 9,986 rows, 0.7% empty, 8,557 distinct, range 0.00220507166482911 .. 1, unit %
        rule: Values range 0 to 1 as fractions despite the % unit; check scale before multiplying by 100.
      - Percent (%) Eligible FRPM (K-12) (double precision) · FRPM share, grades K-12 [unit: %]
        observed: 9,986 rows, 0.5% empty, 8,623 distinct, range 0.00220507166482911 .. 1, unit %
        rule: Values range 0 to 1 as fractions despite the % unit; check scale before multiplying by 100.
      - School Code (text) · School code within district
        observed: 9,986 rows, 0% empty, 9,942 distinct, range 0000000 .. 9010745
        rule: Text with leading zeros; keep as text when joining or matching.
      - School Name (text) · Official school name
        observed: 9,986 rows, 0% empty, 8,652 distinct, range 21st Century Learning Institute .. one.Charter
      - School Type (text) · Instructional level category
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
        synonyms: [FRPM eligibility rate (5-17), free or reduced-price meal percentage, FRPM percent]
        desc: "The percentage of students aged 5-17 who are eligible for free or reduced-price meals."
      - id: FRPM Count (Ages 5-17)
        expr: "SUM(\"FRPM Count (Ages 5-17)\")"
        synonyms: [FRPM students (5-17), free or reduced-price meal count, FRPM enrollment]
        desc: "The number of students aged 5-17 who are eligible for free or reduced-price meals."
      - id: Percent (%) Eligible Free (Ages 5-17)
        expr: "AVG(\"Percent (%) Eligible Free (Ages 5-17)\")"
        synonyms: [free meal eligibility rate (5-17), free meal percentage, free-meal percent]
        desc: "The percentage of students aged 5-17 who are eligible for free meals."
      - id: Free Meal Count (Ages 5-17)
        expr: "SUM(\"Free Meal Count (Ages 5-17)\")"
        synonyms: [free meal students (5-17), free-meal eligible count, free lunch count]
        desc: "The number of students aged 5-17 who are eligible for free meals."
      - id: Enrollment (Ages 5-17)
        expr: "SUM(\"Enrollment (Ages 5-17)\")"
        synonyms: [student count (5-17), school enrollment (ages 5-17), student headcount]
        desc: "The total number of students aged 5-17 enrolled at the school."
      - id: Percent (%) Eligible FRPM (K-12)
        expr: "AVG(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [FRPM eligibility rate (K-12), free or reduced-price meal percentage (K-12), K-12 FRPM percent]
        desc: "The percentage of students in grades K-12 who are eligible for free or reduced-price meals."
      - id: FRPM Count (K-12)
        expr: "SUM(\"FRPM Count (K-12)\")"
        synonyms: [FRPM students (K-12), free or reduced-price meal count (K-12), K-12 FRPM enrollment]
        desc: "The number of students in grades K-12 who are eligible for free or reduced-price meals."
      - id: Percent (%) Eligible Free (K-12)
        expr: "AVG(\"Percent (%) Eligible Free (K-12)\")"
        synonyms: [free meal eligibility rate (K-12), K-12 free meal percentage, free-meal percent (K-12)]
        desc: "The percentage of students in grades K-12 who are eligible for free meals."
      - id: Free Meal Count (K-12)
        expr: "SUM(\"Free Meal Count (K-12)\")"
        synonyms: [free meal students (K-12), K-12 free-meal eligible count, free lunch count (K-12)]
        desc: "The number of students in grades K-12 who are eligible for free meals."
      - id: Enrollment (K-12)
        expr: "SUM(\"Enrollment (K-12)\")"
        synonyms: [K-12 student count, total school enrollment, student headcount (K-12)]
        desc: "The total number of students enrolled in grades K-12 at the school."
      - id: school_count
        expr: "COUNT(cdscode)"
        synonyms: [number of schools, school records, total schools]
        desc: "Number of school records in the dataset, counted by the unique CDS code."
      - id: district_count
        expr: "COUNT(DISTINCT \"District Code\")"
        synonyms: [number of districts, distinct districts]
        desc: "Number of distinct school districts represented in the data."
      - id: county_count
        expr: "COUNT(DISTINCT \"County Code\")"
        synonyms: [number of counties, distinct counties]
        desc: "Number of distinct California counties represented in the data."
      - id: charter_school_count
        expr: "SUM(\"Charter School (Y/N)\")"
        synonyms: [charter schools, number of charter schools]
        desc: "Number of schools flagged as charter schools (Charter School (Y/N) = 1)."
      - id: total_enrollment_k12
        expr: "SUM(\"Enrollment (K-12)\")"
        synonyms: [K-12 enrollment, student enrollment K-12, enrolled students K-12]
        desc: "Total number of students enrolled in grades K-12 across the selected schools."
      - id: total_enrollment_ages_5_17
        expr: "SUM(\"Enrollment (Ages 5-17)\")"
        synonyms: [enrollment ages 5-17, student enrollment 5-17]
        desc: "Total number of students aged 5-17 enrolled across the selected schools."
      - id: total_frpm_count_k12
        expr: "SUM(\"FRPM Count (K-12)\")"
        synonyms: [FRPM students K-12, free or reduced-price meal students K-12, K-12 meal eligible students]
        desc: "Total number of K-12 students eligible for free or reduced-price meals."
      - id: total_frpm_count_ages_5_17
        expr: "SUM(\"FRPM Count (Ages 5-17)\")"
        synonyms: [FRPM students ages 5-17, meal eligible students 5-17]
        desc: "Total number of students aged 5-17 eligible for free or reduced-price meals."
      - id: total_free_meal_count_k12
        expr: "SUM(\"Free Meal Count (K-12)\")"
        synonyms: [free meal students K-12, free meal eligible K-12]
        desc: "Total number of K-12 students eligible for free meals."
      - id: total_free_meal_count_ages_5_17
        expr: "SUM(\"Free Meal Count (Ages 5-17)\")"
        synonyms: [free meal students ages 5-17, free meal eligible 5-17]
        desc: "Total number of students aged 5-17 eligible for free meals."
      - id: total_reduced_price_count_k12
        expr: "SUM(\"FRPM Count (K-12)\") - SUM(\"Free Meal Count (K-12)\")"
        synonyms: [reduced price students K-12, reduced-price eligible K-12]
        desc: "Number of K-12 students eligible for reduced-price meals, derived as FRPM count minus free meal count."
      - id: non_frpm_enrollment_k12
        expr: "SUM(\"Enrollment (K-12)\") - SUM(\"FRPM Count (K-12)\")"
        synonyms: [not meal eligible K-12, non-eligible students K-12]
        desc: "Number of K-12 enrolled students not eligible for free or reduced-price meals, derived as enrollment minus FRPM count."
      - id: frpm_rate_k12
        expr: "SUM(\"FRPM Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [FRPM share K-12, meal eligibility rate K-12, percent FRPM K-12]
        desc: "Share of K-12 enrolled students eligible for free or reduced-price meals, calculated as total FRPM count divided by total enrollment."
      - id: free_meal_rate_k12
        expr: "SUM(\"Free Meal Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [free meal share K-12, percent free meals K-12]
        desc: "Share of K-12 enrolled students eligible for free meals, calculated as total free meal count divided by total enrollment."
      - id: frpm_rate_ages_5_17
        expr: "SUM(\"FRPM Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [FRPM share ages 5-17, meal eligibility rate 5-17]
        desc: "Share of students aged 5-17 eligible for free or reduced-price meals, calculated as total FRPM count divided by total enrollment for ages 5-17."
      - id: free_meal_rate_ages_5_17
        expr: "SUM(\"Free Meal Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [free meal share ages 5-17, percent free meals 5-17]
        desc: "Share of students aged 5-17 eligible for free meals, calculated as total free meal count divided by total enrollment for ages 5-17."
      - id: avg_frpm_percent_k12
        expr: "AVG(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [average school FRPM percent K-12, mean FRPM share K-12]
        desc: "Simple average of school-level FRPM percentages for K-12, giving each school equal weight regardless of size."
      - id: avg_frpm_percent_ages_5_17
        expr: "AVG(\"Percent (%) Eligible FRPM (Ages 5-17)\")"
        synonyms: [average school FRPM percent 5-17, mean FRPM share 5-17]
        desc: "Simple average of school-level FRPM percentages for students aged 5-17, giving each school equal weight."
      - id: avg_enrollment_k12_per_school
        expr: "AVG(\"Enrollment (K-12)\")"
        synonyms: [average school size, mean enrollment per school]
        desc: "Average number of K-12 enrolled students per school."
  - table_name: satscores
    name: "California School SAT Performance"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - avgscrmath (bigint) · Average SAT Math score
        observed: 2,269 rows, 26.3% empty, 295 distinct, range 289 .. 699
        rule: Empty in 26.3% of rows, the same rows missing other SAT score fields; exclude nulls from averages.
      - avgscrread (bigint) · Average SAT Critical Reading score
        observed: 2,269 rows, 26.3% empty, 269 distinct, range 308 .. 653
        rule: Empty in 26.3% of rows, the same rows missing other SAT score fields; exclude nulls from averages.
      - avgscrwrite (bigint) · Average SAT Writing score
        observed: 2,269 rows, 26.3% empty, 267 distinct, range 312 .. 671
        rule: Empty in 26.3% of rows, the same rows missing other SAT score fields; exclude nulls from averages.
      - cds (text) · County-district-school identifier code
        observed: 2,269 rows, 0% empty, 2,269 distinct, range 10101080000000 .. 9737830930073
        rule: Unique per row, so it works as the record key.
        points to: many rows here → one schools row (join schools.cdscode); many rows here → one frpm row (join frpm.cdscode)
      - cname (text) · County name
        observed: 2,269 rows, 0% empty, 57 distinct, range Alameda .. Yuba
      - dname (text) · School district name
        observed: 2,269 rows, 0% empty, 520 distinct, range ABC Unified .. Yucaipa-Calimesa Joint Unified
        rule: Repeats across all schools in a district and on its district-level record.
      - enroll12 (bigint) · 12th grade enrollment count
        observed: 2,269 rows, 0% empty, 835 distinct, range 0 .. 43324
      - numge1500 (bigint) · Students scoring 1500 or higher
        observed: 2,269 rows, 26.3% empty, 368 distinct, range 0 .. 5837
        rule: Empty in the same 26.3% of rows as the section averages, so empty likely means no SAT results reported.
      - numtsttakr (bigint) · Students who took the SAT
        observed: 2,269 rows, 0% empty, 547 distinct, range 0 .. 24305
      - rtype (text) · Record aggregation level code
        observed: 2,269 rows, 0% empty, 2 distinct, range D .. S
        values: 'S' (1,749) = School-level record for an individual school; 'D' (520) = District-level aggregate record for a school district
        rule: Filter to 'S' for school-level results; 'D' rows are district totals and may double-count schools.
      - sname (text) · Official school name
        observed: 2,269 rows, 22.9% empty, 1,665 distinct, range 21st Century Learning Institute .. one.Charter
        rule: Empty in 22.9% of rows, which appears to match the 520 district-level ('D') records.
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
        synonyms: [students scoring 1500+, high SAT scorers, SAT 1500+ count]
        desc: "The count of students whose combined SAT score was 1500 or higher."
      - id: avgscrwrite
        expr: "AVG(avgscrwrite)"
        synonyms: [average writing score, SAT writing mean, writing section average]
        desc: "The mean SAT Writing section score across the test takers at the school or district."
      - id: avgscrmath
        expr: "AVG(avgscrmath)"
        synonyms: [average math score, SAT math mean, math section average]
        desc: "The mean SAT Math section score across the test takers at the school or district."
      - id: avgscrread
        expr: "AVG(avgscrread)"
        synonyms: [average reading score, SAT critical reading mean, reading section average]
        desc: "The mean SAT Critical Reading section score across the test takers at the school or district."
      - id: numtsttakr
        expr: "SUM(numtsttakr)"
        synonyms: [SAT test takers, number of examinees, test participants]
        desc: "The number of students who took the SAT at the school or district."
      - id: enroll12
        expr: "SUM(enroll12)"
        synonyms: [senior enrollment, grade 12 students, twelfth-grade enrollment]
        desc: "The number of students enrolled in 12th grade at the school or district."
      - id: schools_count
        expr: "COUNT(DISTINCT cds)"
        synonyms: [number of schools, school count, record count]
        desc: "Count of distinct CDS codes (school or district records) in the selection. Each record is one unique County-District-School code, so this counts rows at the record level, including district aggregate ..."
      - id: total_sat_test_takers
        expr: "SUM(numtsttakr)"
        synonyms: [SAT takers, number of SAT test takers, SAT test volume, students tested]
        desc: "Total number of students who took the SAT across the selected schools or districts. Summing across both school ('S') and district ('D') records double counts students, so filter by rtype when needed."
      - id: total_12th_grade_enrollment
        expr: "SUM(enroll12)"
        synonyms: [senior enrollment, grade 12 enrollment, 12th grade students]
        desc: "Total number of students enrolled in 12th grade across the selected schools or districts. Summing across both school and district records double counts students."
      - id: sat_participation_rate
        expr: "SUM(numtsttakr) * 1.0 / NULLIF(SUM(enroll12), 0)"
        synonyms: [test participation rate, SAT take rate, participation percentage, percent of seniors tested]
        desc: "Share of 12th grade enrolled students who took the SAT: total SAT test takers divided by total 12th grade enrollment. Returns NULL when enrollment is zero."
      - id: total_students_scoring_1500_plus
        expr: "SUM(numge1500)"
        synonyms: [high scorers, students with 1500+, count of 1500+ scorers, high composite scorers]
        desc: "Total count of students whose combined SAT score was 1500 or higher across the selected schools or districts."
      - id: share_scoring_1500_plus
        expr: "SUM(numge1500) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [percent scoring 1500+, high achievement rate, 1500+ rate, share of high composite scorers]
        desc: "Percentage of SAT test takers whose combined score was 1500 or higher: students scoring 1500+ divided by total SAT test takers. Returns NULL when there are no test takers."
      - id: weighted_avg_writing_score
        expr: "SUM(CASE WHEN avgscrwrite IS NOT NULL THEN avgscrwrite * numtsttakr END) / NULLIF(SUM(CASE WHEN avgscrwrite IS NOT NULL THEN numtsttakr END), 0)"
        synonyms: [average writing score, SAT writing average, mean writing score, writing score]
        desc: "Average SAT Writing score weighted by the number of test takers at each school or district. Rows with a NULL writing average are excluded from both numerator and denominator, so the result is not bias..."
      - id: weighted_avg_math_score
        expr: "SUM(CASE WHEN avgscrmath IS NOT NULL THEN avgscrmath * numtsttakr END) / NULLIF(SUM(CASE WHEN avgscrmath IS NOT NULL THEN numtsttakr END), 0)"
        synonyms: [average math score, SAT math average, mean math score, math score]
        desc: "Average SAT Math score weighted by the number of test takers at each school or district. Rows with a NULL math average are excluded from both numerator and denominator."
      - id: weighted_avg_reading_score
        expr: "SUM(CASE WHEN avgscrread IS NOT NULL THEN avgscrread * numtsttakr END) / NULLIF(SUM(CASE WHEN avgscrread IS NOT NULL THEN numtsttakr END), 0)"
        synonyms: [average reading score, SAT critical reading average, mean reading score, verbal score]
        desc: "Average SAT Critical Reading score weighted by the number of test takers at each school or district. Rows with a NULL reading average are excluded from both numerator and denominator."
  - table_name: schools
    name: "California Schools Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - admemail1 (text) · primary admin contact email
        observed: 17,686 rows, 34% empty, 10,492 distinct
      - admemail2 (text) · second admin contact email
        observed: 17,686 rows, 97.6% empty, 382 distinct
      - admemail3 (text) · third admin contact email
        observed: 17,686 rows, 99.8% empty, 42 distinct
      - admfname1 (text) · primary admin contact first name
        observed: 17,686 rows, 33.8% empty, 2,327 distinct
      - admfname2 (text) · second admin contact first name
        observed: 17,686 rows, 97.6% empty, 285 distinct
      - admfname3 (text) · third admin contact first name
        observed: 17,686 rows, 99.8% empty, 40 distinct
      - admlname1 (text) · primary admin contact last name
        observed: 17,686 rows, 33.8% empty, 6,394 distinct
      - admlname2 (text) · second admin contact last name
        observed: 17,686 rows, 97.6% empty, 363 distinct
      - admlname3 (text) · third admin contact last name
        observed: 17,686 rows, 99.8% empty, 42 distinct
      - cdscode (text) · 14-digit state school code
        observed: 17,686 rows, 0% empty, 17,686 distinct, range 01100170000000 .. 58727695838305
        rule: Unique per row, so usable as a primary key; name indicates county, district, and school digits.
        points to: many rows here → one satscores row (join satscores.cds); many rows here → one frpm row (join frpm.cdscode)
      - charter (bigint) · charter school flag
        observed: 17,686 rows, 7.7% empty, 2 distinct, range 0 .. 1
        values: '0' (14,588) = Not a charter school; '1' (1,729) = Charter school
        rule: 1 = charter school, 0 = not a charter; 7.7% of rows are blank.
      - charternum (text) · charter school identifier
        observed: 17,686 rows, 89.8% empty, 1,763 distinct, range 0000 .. 1838
        rule: Text code with leading zeros; blank for 89.8% of rows, mostly non-charter schools.
        points to: many rows here → one frpm row (join frpm.Charter)
      - city (text) · physical location city
        observed: 17,686 rows, 1.7% empty, 1,165 distinct, range Acampo .. Zenia
      - closeddate (text) · date school closed
        observed: 17,686 rows, 67.8% empty, 899 distinct, range 1980-07-01 .. 2016-09-01, format YYYY-MM-DD
        rule: Text in YYYY-MM-DD format; blank for 67.8% of rows.
      - county (text) · county name
        observed: 17,686 rows, 0% empty, 58 distinct, range Alameda .. Yuba
      - district (text) · school district name
        observed: 17,686 rows, 0% empty, 1,411 distinct, range ABC Unified .. Yucaipa-Calimesa Joint Unified
      - doc (text) · district ownership category code
        observed: 17,686 rows, 0% empty, 12 distinct, range 00 .. 99
        values: '54' (10,190) = Unified school district; '52' (4,378) = Elementary school district; '00' (1,703) = County office of education; '56' (1,079) = High school district; '98' (156) = Regional occupation center or program; '02' (69) = State board of education; '34' (49) = Non-school location; '58' (33) = Community college district; '03' (11) = Statewide benefit charter; '99' (10) = Administration only; '31' (6) = State special schools; '42' (2) = Joint powers authority
        rule: Appears to be the code form of doctype, with matching categories.
      - doctype (text) · district ownership category name
        observed: 17,686 rows, 0% empty, 12 distinct, range Administration Only .. Unified School District
        values: 'Unified School District' (10,190) = District serving both elementary and high grades; 'Elementary School District' (4,378) = District serving elementary grades only; 'County Office of Education (COE)' (1,703) = County-level education office; 'High School District' (1,079) = District serving high school grades only; 'Regional Occupation Center/Program (ROC/P)' (156) = Regional vocational training center or program; 'State Board of Education' (69) = State-level education board oversight; 'Non-School Locations' (49) = Sites not classified as schools; 'Community College District' (33) = Community college district office; 'Statewide Benefit Charter' (11) = Charter operating statewide under benefit model; 'Administration Only' (10) = Administrative office without instruction; 'State Special Schools' (6) = State-operated special schools office; 'Joint Powers Authority (JPA)' (2) = Multi-agency joint governing authority
      - edopscode (text) · education option type code
        observed: 17,686 rows, 32.3% empty, 13 distinct, range ALTSOC .. YTH
        values: 'TRAD' (10,103) = Traditional; 'CON' (539) = Continuation school; 'COMMDAY' (486) = Community day school; 'ALTSOC' (320) = Alternative school of choice; 'SPEC' (228) = Special education school; 'COMM' (133) = County community school; 'JUV' (94) = Juvenile court school; 'OPP' (47) = Opportunity school; 'YTH' (6) = Youth authority school; 'ROP' (6) = Regional occupational program; 'HOMHOS' (5) = Home and hospital instruction; 'SPECON' (5) = District special education consortia school; 'SSS' (3) = State special school
        rule: Appears to be the code form of edopsname, with matching categories.
      - edopsname (text) · education option type name
        observed: 17,686 rows, 32.3% empty, 13 distinct, range Alternative School of Choice .. Youth Authority School
        values: 'Traditional' (10,103) = Standard traditional school operation; 'Continuation School' (539) = Serves students needing credit recovery or alternative completion; 'Community Day School' (486) = Short-term program for expelled or at-risk students; 'Alternative School of Choice' (320) = Alternative school students select voluntarily; 'Special Education School' (228) = Serves students with special education needs; 'County Community School' (133) = County-run school for expelled or at-risk students; 'Juvenile Court School' (94) = Education for youth in juvenile court facilities; 'Opportunity School' (47) = Serves students needing a flexible alternative setting; 'Youth Authority School' (6) = Operated under state youth correctional authority; 'ROP' (6) = Regional occupational program vocational training; 'District Special Education Consortia School' (5) = Special education school run by a district consortium; 'Home and Hospital' (5) = Instruction for students confined at home or hospital; 'State Special School' (3) = State-operated school for specialized student populations
      - eilcode (text) · instructional level code
        observed: 17,686 rows, 7.7% empty, 7 distinct, range A .. UG
        values: 'ELEM' (7,298) = Elementary; 'HS' (3,367) = High school; 'UG' (2,525) = Ungraded; 'INTMIDJR' (1,845) = Intermediate, middle, or junior high; 'ELEMHIGH' (774) = Combined elementary and high school; 'A' (352) = Adult; 'PS' (156) = Preschool
        rule: Appears to be the code form of eilname, with the same seven levels.
      - eilname (text) · instructional level name
        observed: 17,686 rows, 7.7% empty, 7 distinct, range Adult .. Ungraded
        values: 'Elementary' (7,298) = Elementary grades instruction level; 'High School' (3,367) = High school grades instruction level; 'Ungraded' (2,525) = Ungraded instruction with no fixed grade levels; 'Intermediate/Middle/Junior High' (1,845) = Intermediate, middle, or junior high grades; 'Elementary-High Combination' (774) = Combined elementary through high school grades; 'Adult' (352) = Adult education instruction level; 'Preschool' (156) = Preschool instruction level
      - ext (text) · phone extension number
        observed: 17,686 rows, 96.9% empty, 379 distinct
        rule: Blank for 96.9% of rows.
      - fundingtype (text) · school funding category
        observed: 17,686 rows, 90.7% empty, 3 distinct, range Directly funded .. Not in CS funding model
        values: 'Directly funded' (1,176) = Receives state funds directly; 'Locally funded' (460) = Funded through local district or sponsor; 'Not in CS funding model' (6) = Not part of charter school funding model
        rule: Blank for 90.7% of rows; most schools have no funding category recorded.
      - gsoffered (text) · grade levels authorized to offer
        observed: 17,686 rows, 21.9% empty, 94 distinct, range 1 .. P-Post Secondary
        rule: Text grade range that can differ from served grades; may include P for preschool.
      - gsserved (text) · grade levels actually served
        observed: 17,686 rows, 32.5% empty, 81 distinct, range 1 .. K-9
        rule: Text grade range such as K-5 or 9-12; treat as text, not a number.
      - lastupdate (text) · last directory modification date
        observed: 17,686 rows, 0% empty, 757 distinct, range 1999-06-24 .. 2016-10-12, format YYYY-MM-DD
        rule: Text in YYYY-MM-DD format; compare as text, and a later date means a more recent update.
      - latitude (double precision) · school location latitude
        observed: 17,686 rows, 27.3% empty, 11,436 distinct, range 32.547737 .. 44.219305
        rule: Blank for 27.3% of rows; exclude them when mapping or computing distances.
      - longitude (double precision) · school location longitude
        observed: 17,686 rows, 27.3% empty, 11,278 distinct, range -124.28481 .. -83.781133
        rule: Negative values, west of Greenwich; blank for 27.3% of rows, so exclude them when mapping.
      - magnet (bigint) · magnet school flag
        observed: 17,686 rows, 40% empty, 2 distinct, range 0 .. 1
        values: '0' (10,091) = Not designated as a magnet school; '1' (519) = Designated as a magnet school
        rule: 1 = magnet, 0 = not magnet; 40% of rows are blank, which is not the same as 0.
      - mailcity (text) · mailing address city
        observed: 17,686 rows, 1.7% empty, 1,132 distinct, range Acampo .. Yucca Valley
      - mailstate (text) · mailing address state code
        observed: 17,686 rows, 1.7% empty, 1 distinct, range CA .. CA
        values: 'CA' (17,394) = California
        rule: Only CA appears in non-blank rows.
      - mailstrabr (text) · abbreviated mailing street
        observed: 17,686 rows, 1.7% empty, 12,429 distinct, range (Never Opened Per Cbeds Dir.) .. c/o Arvin High PO Box 518
        rule: Some values hold placeholder text such as '(Never Opened Per Cbeds Dir.)' rather than addresses.
      - mailstreet (text) · full mailing street line
        observed: 17,686 rows, 1.7% empty, 12,395 distinct, range (Never Opened Per Cbeds Dir.) .. c/o Arvin High PO Box 518
        rule: Some values hold placeholder text such as '(Never Opened Per Cbeds Dir.)' rather than addresses.
      - mailzip (text) · mailing ZIP code
        observed: 17,686 rows, 1.7% empty, 10,298 distinct, range 65546 .. 97635-0084
        rule: Text that may include a +4 suffix such as 97635-0084.
      - ncesdist (text) · NCES district identifier
        observed: 17,686 rows, 5.8% empty, 1,193 distinct, range 0600001 .. 0691137
        rule: Text with leading zeros; blank for 5.8% of rows.
      - ncesschool (text) · NCES school identifier
        observed: 17,686 rows, 28.5% empty, 12,321 distinct, range 00001 .. 14003
        rule: Text with leading zeros; blank for 28.5% of rows.
      - opendate (text) · date school began operations
        observed: 17,686 rows, 7.7% empty, 1,406 distinct, range 1850-07-01 .. 2017-09-22, format YYYY-MM-DD
        rule: Text in YYYY-MM-DD format; earliest value is 1850, so older dates are possible.
      - phone (text) · main contact phone number
        observed: 17,686 rows, 33.7% empty, 10,632 distinct
      - school (text) · official school name
        observed: 17,686 rows, 7.7% empty, 13,875 distinct, range '3R' Middle .. one.Charter
      - soc (text) · ownership category code
        observed: 17,686 rows, 7.7% empty, 20 distinct, range 08 .. 98
        values: '60' (7,591) = Elementary schools; '66' (1,776) = High schools; '62' (1,652) = Intermediate or middle schools; '68' (754) = Continuation high schools; '09' (750) = Special education schools; '69' (615) = District community day schools; '70' (551) = Adult education centers; '10' (500) = Alternative schools of choice; '63' (500) = County community schools; '65' (438) = K-12 schools; '61' (273) = Elementary schools in single-school districts; '08' (272) = Preschool programs; '14' (254) = Juvenile court schools; '64' (122) = Junior high schools; '13' (120) = Opportunity schools; '98' (86) = Regional occupational center or program; '11' (43) = Youth authority facilities; '15' (11) = Other county or district programs; '67' (6) = High schools in single-school districts; '31' (3) = State special schools
        rule: Appears to be the code form of soctype, with matching categories.
      - soctype (text) · ownership category name
        observed: 17,686 rows, 7.7% empty, 20 distinct, range Adult Education Centers .. Youth Authority Facilities
        values: 'Elementary Schools (Public)' (7,591) = Public elementary schools; 'High Schools (Public)' (1,776) = Public high schools; 'Intermediate/Middle Schools (Public)' (1,652) = Public intermediate or middle schools; 'Continuation High Schools' (754) = Continuation high schools for credit recovery; 'Special Education Schools (Public)' (750) = Public special education schools; 'District Community Day Schools' (615) = District-run community day schools; 'Adult Education Centers' (551) = Adult education centers; 'Alternative Schools of Choice' (500) = Alternative schools students choose voluntarily; 'County Community' (500) = County community schools; 'K-12 Schools (Public)' (438) = Public schools spanning kindergarten through grade 12; 'Elemen Schools In 1 School Dist. (Public)' (273) = Elementary schools in single-school districts; 'Preschool' (272) = Preschool programs; 'Juvenile Court Schools' (254) = Schools within juvenile court facilities; 'Junior High Schools (Public)' (122) = Public junior high schools; 'Opportunity Schools' (120) = Flexible alternative schools for at-risk students; 'ROC/ROP' (86) = Regional occupational center or program; 'Youth Authority Facilities' (43) = Schools within youth correctional facilities; 'Other County Or District Programs' (11) = Other county or district-run programs; 'High Schools In 1 School Dist. (Public)' (6) = High schools in single-school districts; 'State Special Schools' (3) = State-operated special schools
      - state (text) · physical location state code
        observed: 17,686 rows, 1.7% empty, 1 distinct, range CA .. CA
        values: 'CA' (17,393) = California
        rule: Only CA appears in non-blank rows.
      - statustype (text) · operational status
        observed: 17,686 rows, 0% empty, 4 distinct, range Active .. Pending
        values: 'Active' (11,708) = Currently operating; 'Closed' (4,518) = No longer operating; 'Merged' (1,448) = Combined into another school; 'Pending' (12) = Status not yet finalized
        rule: Closed and Merged schools remain in the table; filter on Active for currently operating schools.
      - street (text) · full physical street line
        observed: 17,686 rows, 1.7% empty, 13,593 distinct, range 1 Carnes Road .. Zenia Lake Mountain Road & Burgess Ranch Road HC 62 Box 54
      - streetabr (text) · abbreviated physical street
        observed: 17,686 rows, 1.7% empty, 13,633 distinct, range 1 Carnes Rd. .. Zenia Lake Mountain Rd. & Burgess Ranch Rd. HC 62 Box 54
      - virtual (text) · virtual instruction status code
        observed: 17,686 rows, 38.8% empty, 3 distinct, range F .. P
        values: 'N' (9,703) = Not virtual; in-person instruction; 'P' (1,046) = Partially virtual instruction; 'F' (69) = Fully virtual instruction
        rule: N = in-person, P = partially virtual, F = fully virtual; blank for 38.8% of rows.
      - website (text) · official school web address
        observed: 17,686 rows, 60.6% empty, 4,082 distinct, range acornstooakscharter.org .. www.yumingschool.org
        rule: Blank for 60.6% of rows; values appear without a protocol prefix such as http.
      - zip (text) · physical location ZIP code
        observed: 17,686 rows, 1.7% empty, 11,184 distinct, range 82025-1703 .. 97635-0084
        rule: Text that may include a +4 suffix such as 97635-0084.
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
      - id: school_count
        expr: "COUNT(DISTINCT cdscode)"
        synonyms: [number of schools, school total, campus count, unique schools]
        desc: "Number of unique schools, counted by the 14-digit CDS code."
      - id: district_count
        expr: "COUNT(DISTINCT district)"
        synonyms: [district total, number of districts, distinct districts]
        desc: "Number of distinct school districts with at least one school in the result set."
      - id: county_count
        expr: "COUNT(DISTINCT county)"
        synonyms: [county coverage, number of counties, geographic coverage]
        desc: "Number of distinct counties with at least one school in the result set."
      - id: active_school_count
        expr: "SUM(CASE WHEN statustype = 'Active' THEN 1 ELSE 0 END)"
        synonyms: [operating schools, open schools, currently operating schools]
        desc: "Number of schools whose operational status is Active (currently operating)."
      - id: closed_school_count
        expr: "SUM(CASE WHEN statustype = 'Closed' THEN 1 ELSE 0 END)"
        synonyms: [shuttered schools, discontinued schools, no longer operating schools]
        desc: "Number of schools whose operational status is Closed (no longer operating)."
      - id: merged_school_count
        expr: "SUM(CASE WHEN statustype = 'Merged' THEN 1 ELSE 0 END)"
        synonyms: [combined schools, consolidated schools]
        desc: "Number of schools whose operational status is Merged (combined into another school)."
      - id: active_school_share
        expr: "SUM(CASE WHEN statustype = 'Active' THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [active rate, percent active, operating share]
        desc: "Share of schools with Active status out of all schools in the result set."
      - id: charter_school_count
        expr: "SUM(CASE WHEN charter = 1 THEN 1 ELSE 0 END)"
        synonyms: [charter schools, number of charters, charter total]
        desc: "Number of schools flagged as charter schools (charter = 1)."
      - id: charter_school_share
        expr: "SUM(CASE WHEN charter = 1 THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(charter), 0)"
        synonyms: [charter percentage, charter penetration, percent charter]
        desc: "Share of schools flagged as charter schools, computed over schools with a non-empty charter flag."
      - id: magnet_school_count
        expr: "SUM(CASE WHEN magnet = 1 THEN 1 ELSE 0 END)"
        synonyms: [magnet schools, magnet total]
        desc: "Number of schools designated as magnet schools (magnet = 1)."
      - id: virtual_school_count
        expr: "SUM(CASE WHEN virtual IN ('P', 'F') THEN 1 ELSE 0 END)"
        synonyms: [online schools, virtual instruction schools, remote schools]
        desc: "Number of schools offering any virtual instruction, including partially virtual (P) and fully virtual (F)."
      - id: fully_virtual_school_count
        expr: "SUM(CASE WHEN virtual = 'F' THEN 1 ELSE 0 END)"
        synonyms: [fully online schools, 100% virtual schools, full virtual count]
        desc: "Number of schools with fully virtual instruction (virtual = 'F')."
      - id: geocoded_school_count
        expr: "SUM(CASE WHEN latitude IS NOT NULL AND longitude IS NOT NULL THEN 1 ELSE 0 END)"
        synonyms: [mapped schools, schools with coordinates, located schools]
        desc: "Number of schools that have both latitude and longitude coordinates."
      - id: geocoding_coverage_share
        expr: "SUM(CASE WHEN latitude IS NOT NULL AND longitude IS NOT NULL THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [coordinate coverage, map coverage, percent geocoded]
        desc: "Share of schools in the result set that have both latitude and longitude coordinates."
      - id: avg_latitude
        expr: "AVG(latitude)"
        synonyms: [centroid latitude, mean latitude]
        desc: "Mean latitude of school locations, useful as an approximate geographic centroid."
      - id: avg_longitude
        expr: "AVG(longitude)"
        synonyms: [centroid longitude, mean longitude]
        desc: "Mean longitude of school locations, useful as an approximate geographic centroid."
      - id: schools_with_website_count
        expr: "COUNT(NULLIF(website, ''))"
        synonyms: [web presence count, schools with website]
        desc: "Number of schools with a non-empty official website address."
      - id: latest_directory_update
        expr: "MAX(DATE(lastupdate))"
        synonyms: [last refresh date, most recent update, data freshness date]
        desc: "Most recent date on which any school directory record was modified."
