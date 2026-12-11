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
      - FRPM Count (Ages 5-17) (double precision): Number of students aged 5-17 at the school who are eligible for free or reduced-price meals.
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
      - Percent (%) Eligible Free (Ages 5-17) (double precision) [unit: %]: Percentage of students aged 5-17 at the school who are eligible for free meals.
        observed: 9,986 rows, 0.8% empty, 8,552 distinct, range 0.00179856115107914 .. 1, unit %
      - Percent (%) Eligible Free (K-12) (double precision) [unit: %]: Percentage of students in grades K-12 at the school who are eligible for free meals.
        observed: 9,986 rows, 0.6% empty, 8,658 distinct, range 0.00176056338028169 .. 1, unit %
      - Percent (%) Eligible FRPM (Ages 5-17) (double precision) [unit: %]: Percentage of students aged 5-17 at the school who are eligible for free or reduced-price meals.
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
    dimensions:
      - id: High Grade
        type: physical
        column: "High Grade"
        column_in_sql: "High Grade"
        synonyms: [highest grade, upper grade level, end grade]
        role: SliceKey
      - id: Low Grade
        type: physical
        column: "Low Grade"
        column_in_sql: "Low Grade"
        synonyms: [lowest grade, starting grade, entry grade]
        role: SliceKey
      - id: Charter Funding Type
        type: physical
        column: "Charter Funding Type"
        column_in_sql: "Charter Funding Type"
        synonyms: [charter funding category, charter funding model, charter funding source]
        role: SliceKey
      - id: Charter School (Y/N)
        type: physical
        column: "Charter School (Y/N)"
        column_in_sql: "Charter School (Y/N)"
        synonyms: [charter flag, is charter school, charter status]
        role: MeasureCandidate
      - id: NSLP Provision Status
        type: physical
        column: "NSLP Provision Status"
        column_in_sql: "NSLP Provision Status"
        synonyms: [NSLP status, school lunch provision, meal program status]
        role: SliceKey
      - id: Educational Option Type
        type: physical
        column: "Educational Option Type"
        column_in_sql: "Educational Option Type"
        synonyms: [education program type, program type, alternative education type]
        role: SliceKey
      - id: School Type
        type: physical
        column: "School Type"
        column_in_sql: "School Type"
        synonyms: [school category, school level, institution type]
        role: SliceKey
      - id: District Type
        type: physical
        column: "District Type"
        column_in_sql: "District Type"
        synonyms: [district category, district classification, LEA type]
        role: SliceKey
      - id: County Name
        type: physical
        column: "County Name"
        column_in_sql: "County Name"
        synonyms: [county, county location, county of school]
        role: SliceKey
      - id: high_grade
        type: derived
        logic: "\"High Grade\""
        synonyms: [highest grade, top grade offered, grade span top]
        role: SliceKey
      - id: low_grade
        type: derived
        logic: "\"Low Grade\""
        synonyms: [lowest grade, bottom grade offered, grade span bottom]
        role: SliceKey
      - id: grade_span_group
        type: derived
        logic: "CASE WHEN \"High Grade\" IN ('9', '10', '11', '12', '13') THEN 'High School Grades' WHEN \"High Grade\" IN ('P', 'K', '1', '2', '3', '4', '5', '6', '7', '8') THEN 'Elementary and Middle Grades' ELSE 'Adult and Postsecondary' END"
        synonyms: [school level, grade band, grade level group]
        role: SliceKey
      - id: charter_status
        type: derived
        logic: "CASE WHEN \"Charter School (Y/N)\" = 1 THEN 'Charter' WHEN \"Charter School (Y/N)\" = 0 THEN 'Non-Charter' ELSE 'Unknown' END"
        synonyms: [charter flag, charter vs traditional, is charter]
        role: SliceKey
      - id: charter_funding_type
        type: derived
        logic: "COALESCE(\"Charter Funding Type\", 'Not Applicable')"
        synonyms: [charter funding model, charter funding source]
        role: SliceKey
      - id: nslp_provision_status
        type: derived
        logic: "COALESCE(\"NSLP Provision Status\", 'Not Reported')"
        synonyms: [lunch provision, CEP status, community eligibility status]
        role: SliceKey
      - id: educational_option_type
        type: derived
        logic: "\"Educational Option Type\""
        synonyms: [program type, alternative school type, education option]
        role: SliceKey
      - id: school_type
        type: derived
        logic: "\"School Type\""
        synonyms: [school category, instructional level, school level]
        role: SliceKey
      - id: district_type
        type: derived
        logic: "\"District Type\""
        synonyms: [district category, governance type]
        role: SliceKey
      - id: district_name
        type: derived
        logic: "\"District Name\""
        synonyms: [district, LEA name]
        role: SliceKey
      - id: county_name
        type: derived
        logic: "\"County Name\""
        synonyms: [county, region]
        role: SliceKey
      - id: academic_year
        type: derived
        logic: "\"Academic Year\""
        synonyms: [school year, reporting year]
        role: SliceKey
      - id: income_reporting_code_flag
        type: derived
        logic: "CASE WHEN irc = 1 THEN 'Flag Set' WHEN irc = 0 THEN 'Flag Not Set' ELSE 'Unknown' END"
        synonyms: [IRC flag, income reporting flag]
        role: SliceKey
      - id: frpm_rate_band_k12
        type: derived
        logic: "CASE WHEN \"Percent (%) Eligible FRPM (K-12)\" < 0.25 THEN '0-25%' WHEN \"Percent (%) Eligible FRPM (K-12)\" < 0.50 THEN '25-50%' WHEN \"Percent (%) Eligible FRPM (K-12)\" < 0.75 THEN '50-75%' ELSE '75-100%' END"
        synonyms: [poverty band, need level, FRPM quartile]
        role: SliceKey
      - id: school_size_band_k12
        type: derived
        logic: "CASE WHEN \"Enrollment (K-12)\" < 500 THEN 'Under 500' WHEN \"Enrollment (K-12)\" < 1000 THEN '500-999' WHEN \"Enrollment (K-12)\" < 2000 THEN '1000-1999' ELSE '2000 and Above' END"
        synonyms: [enrollment band, school size group]
        role: SliceKey
    measures:
      - id: Percent (%) Eligible FRPM (Ages 5-17)
        expr: "AVG(\"Percent (%) Eligible FRPM (Ages 5-17)\")"
        synonyms: [FRPM eligibility rate (ages 5-17), free or reduced-price meal percentage (5-17), FRPM percent (5-17)]
        desc: "Percentage of students aged 5-17 at the school who are eligible for free or reduced-price meals."
      - id: FRPM Count (Ages 5-17)
        expr: "SUM(\"FRPM Count (Ages 5-17)\")"
        synonyms: [FRPM students (5-17), free or reduced-price meal count (5-17), FRPM eligible students]
        desc: "Number of students aged 5-17 at the school who are eligible for free or reduced-price meals."
      - id: Percent (%) Eligible Free (Ages 5-17)
        expr: "AVG(\"Percent (%) Eligible Free (Ages 5-17)\")"
        synonyms: [free meal eligibility rate (5-17), free meal percent (5-17), free lunch percentage (5-17)]
        desc: "Percentage of students aged 5-17 at the school who are eligible for free meals."
      - id: Free Meal Count (Ages 5-17)
        expr: "SUM(\"Free Meal Count (Ages 5-17)\")"
        synonyms: [free lunch count (5-17), free meal students (5-17), free-eligible students]
        desc: "Number of students aged 5-17 at the school who are eligible for free meals."
      - id: Enrollment (Ages 5-17)
        expr: "SUM(\"Enrollment (Ages 5-17)\")"
        synonyms: [student enrollment (5-17), student count (5-17), school population (5-17)]
        desc: "Total number of students aged 5-17 enrolled at the school."
      - id: Percent (%) Eligible FRPM (K-12)
        expr: "AVG(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [FRPM eligibility rate (K-12), free or reduced-price meal percentage (K-12), FRPM percent (K-12)]
        desc: "Percentage of students in grades K-12 at the school who are eligible for free or reduced-price meals."
      - id: FRPM Count (K-12)
        expr: "SUM(\"FRPM Count (K-12)\")"
        synonyms: [FRPM students (K-12), free or reduced-price meal count (K-12), FRPM eligible students (K-12)]
        desc: "Number of students in grades K-12 at the school who are eligible for free or reduced-price meals."
      - id: Percent (%) Eligible Free (K-12)
        expr: "AVG(\"Percent (%) Eligible Free (K-12)\")"
        synonyms: [free meal eligibility rate (K-12), free meal percent (K-12), free lunch percentage (K-12)]
        desc: "Percentage of students in grades K-12 at the school who are eligible for free meals."
      - id: Free Meal Count (K-12)
        expr: "SUM(\"Free Meal Count (K-12)\")"
        synonyms: [free lunch count (K-12), free meal students (K-12), free-eligible students (K-12)]
        desc: "Number of students in grades K-12 at the school who are eligible for free meals."
      - id: Enrollment (K-12)
        expr: "SUM(\"Enrollment (K-12)\")"
        synonyms: [total student enrollment, K-12 student count, school population]
        desc: "Total number of students enrolled in grades K-12 at the school."
      - id: total_enrollment_k12
        expr: "SUM(\"Enrollment (K-12)\")"
        synonyms: [K-12 enrollment, total K-12 students, student enrollment K-12]
        desc: "Total number of students enrolled in grades K-12 across the selected schools."
      - id: total_frpm_count_k12
        expr: "SUM(\"FRPM Count (K-12)\")"
        synonyms: [K-12 FRPM students, free or reduced-price meal students K-12, K-12 meal-eligible students]
        desc: "Total number of K-12 students eligible for free or reduced-price meals across the selected schools."
      - id: total_free_meal_count_k12
        expr: "SUM(\"Free Meal Count (K-12)\")"
        synonyms: [K-12 free meal students, free meal eligible K-12, K-12 free-meal enrollees]
        desc: "Total number of K-12 students eligible for free meals across the selected schools."
      - id: total_enrollment_ages_5_17
        expr: "SUM(\"Enrollment (Ages 5-17)\")"
        synonyms: [5-17 enrollment, school-age enrollment, ages 5-17 students]
        desc: "Total number of students aged 5-17 enrolled across the selected schools."
      - id: total_frpm_count_ages_5_17
        expr: "SUM(\"FRPM Count (Ages 5-17)\")"
        synonyms: [5-17 FRPM students, school-age meal-eligible students]
        desc: "Total number of students aged 5-17 eligible for free or reduced-price meals across the selected schools."
      - id: total_free_meal_count_ages_5_17
        expr: "SUM(\"Free Meal Count (Ages 5-17)\")"
        synonyms: [5-17 free meal students, school-age free meal eligible]
        desc: "Total number of students aged 5-17 eligible for free meals across the selected schools."
      - id: frpm_eligibility_rate_k12
        expr: "SUM(\"FRPM Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [K-12 poverty rate, K-12 FRPM share, share of K-12 students on subsidized meals]
        desc: "Weighted share of K-12 students eligible for free or reduced-price meals, computed as total FRPM count divided by total K-12 enrollment."
      - id: free_meal_eligibility_rate_k12
        expr: "SUM(\"Free Meal Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [K-12 free meal rate, share of K-12 students with free meals]
        desc: "Weighted share of K-12 students eligible for free meals, computed as total free meal count divided by total K-12 enrollment."
      - id: frpm_eligibility_rate_ages_5_17
        expr: "SUM(\"FRPM Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [5-17 poverty rate, school-age FRPM share]
        desc: "Weighted share of students aged 5-17 eligible for free or reduced-price meals, computed as total FRPM count divided by total enrollment for ages 5-17."
      - id: free_meal_eligibility_rate_ages_5_17
        expr: "SUM(\"Free Meal Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [5-17 free meal rate, school-age free meal share]
        desc: "Weighted share of students aged 5-17 eligible for free meals, computed as total free meal count divided by total enrollment for ages 5-17."
      - id: reduced_price_meal_count_k12
        expr: "SUM(\"FRPM Count (K-12)\") - SUM(\"Free Meal Count (K-12)\")"
        synonyms: [K-12 reduced-price students, reduced price meal count K-12]
        desc: "Number of K-12 students eligible for reduced-price meals, derived as FRPM count minus free meal count."
      - id: avg_pct_frpm_k12_by_school
        expr: "AVG(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [average school poverty rate K-12, mean school FRPM percent]
        desc: "Unweighted average of school-level FRPM eligibility percentages for K-12 students. Each school counts equally regardless of size."
      - id: avg_pct_free_k12_by_school
        expr: "AVG(\"Percent (%) Eligible Free (K-12)\")"
        synonyms: [average school free meal rate K-12, mean school free meal percent]
        desc: "Unweighted average of school-level free meal eligibility percentages for K-12 students. Each school counts equally regardless of size."
      - id: avg_pct_frpm_ages_5_17_by_school
        expr: "AVG(\"Percent (%) Eligible FRPM (Ages 5-17)\")"
        synonyms: [average school poverty rate 5-17, mean school FRPM percent ages 5-17]
        desc: "Unweighted average of school-level FRPM eligibility percentages for students aged 5-17."
      - id: avg_pct_free_ages_5_17_by_school
        expr: "AVG(\"Percent (%) Eligible Free (Ages 5-17)\")"
        synonyms: [average school free meal rate 5-17, mean school free meal percent ages 5-17]
        desc: "Unweighted average of school-level free meal eligibility percentages for students aged 5-17."
      - id: school_count
        expr: "COUNT(DISTINCT cdscode)"
        synonyms: [number of schools, school total, schools reporting]
        desc: "Number of distinct schools, identified by the 14-digit CDS code."
      - id: district_count
        expr: "COUNT(DISTINCT \"District Code\")"
        synonyms: [number of districts, district total]
        desc: "Number of distinct school districts represented in the selected schools."
      - id: charter_school_count
        expr: "SUM(\"Charter School (Y/N)\")"
        synonyms: [charter schools, number of charter schools]
        desc: "Number of schools flagged as charter schools."
      - id: charter_school_share
        expr: "SUM(\"Charter School (Y/N)\") / NULLIF(COUNT(\"Charter School (Y/N)\"), 0)"
        synonyms: [percent charter schools, charter proportion]
        desc: "Share of schools that are charter schools, computed as charter school count divided by all schools with a known charter flag."
      - id: avg_enrollment_k12_per_school
        expr: "AVG(\"Enrollment (K-12)\")"
        synonyms: [average school size, mean K-12 enrollment, average students per school]
        desc: "Average K-12 enrollment per school, unweighted by district."
      - id: income_reporting_code_flag_count
        expr: "SUM(irc)"
        synonyms: [IRC flagged schools, income reporting code count]
        desc: "Number of schools with the Income Reporting Code flag set."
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
  - table_name: satscores
    name: "California School SAT Performance"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - avgscrmath (bigint) [unit: points]: average scores in Math. Values: average scores in Math (confirmed by a person)
        observed: 2,269 rows, 26.3% empty, 295 distinct, range 289 .. 699, unit points
      - avgscrread (bigint) [unit: points]: average scores in Reading. Values: average scores in Reading (confirmed by a person)
        observed: 2,269 rows, 26.3% empty, 269 distinct, range 308 .. 653, unit points
      - avgscrwrite (bigint) [unit: points]: average scores in writing. Values: average scores in writing (confirmed by a person)
        observed: 2,269 rows, 26.3% empty, 267 distinct, range 312 .. 671, unit points
      - cds (text): California Department Schools (confirmed by a person)
        observed: 2,269 rows, 0% empty, 2,269 distinct, range 10101080000000 .. 9737830930073
      - cname (text): county name (confirmed by a person)
        observed: 2,269 rows, 0% empty, 57 distinct, range Alameda .. Yuba
      - dname (text): district name; district segment (confirmed by a person)
        observed: 2,269 rows, 0% empty, 520 distinct, range ABC Unified .. Yucaipa-Calimesa Joint Unified
      - enroll12 (bigint) [unit: students]: enrollment (1st-12nd grade) (confirmed by a person)
        observed: 2,269 rows, 0% empty, 835 distinct, range 0 .. 43324, unit students
      - numge1500 (bigint) [unit: students]: Number of Test Takers Whose Total SAT Scores Are Greater or Equal to 1500. Values: Number of Test Takers Whose Total SAT Scores Are Greater or Equal to 1500 commonsense evidence: Excellence Rate = NumGE1500 / NumTstTakr (confirmed by a person)
        observed: 2,269 rows, 26.3% empty, 368 distinct, range 0 .. 5837, unit students
      - numtsttakr (bigint) [unit: students]: Number of Test Takers; Number of Test Takers in this school. Values: number of test takers in each school (confirmed by a person)
        observed: 2,269 rows, 0% empty, 547 distinct, range 0 .. 24305, unit students
      - rtype (text): rtype. Values: unuseful (confirmed by a person)
        observed: 2,269 rows, 0% empty, 2 distinct, range D .. S
        values: 'S' (1,749) = School-level record for an individual school; 'D' (520) = District-level aggregate record for a school district
      - sname (text): school name (confirmed by a person)
        observed: 2,269 rows, 22.9% empty, 1,665 distinct, range 21st Century Learning Institute .. one.Charter
    dimensions:
      - id: cname
        type: physical
        column: "cname"
        column_in_sql: "cname"
        synonyms: [county, county of location, county region]
        role: SliceKey
      - id: dname
        type: physical
        column: "dname"
        column_in_sql: "dname"
        synonyms: [school district, district, district title]
        role: SliceKey
      - id: sname
        type: physical
        column: "sname"
        column_in_sql: "sname"
        synonyms: [school, institution name, school title]
        role: SliceKey
      - id: rtype
        type: physical
        column: "rtype"
        column_in_sql: "rtype"
        synonyms: [record level, aggregation level, entity type]
        role: SliceKey
      - id: county_name
        type: derived
        logic: "cname"
        synonyms: [county, county name, geographic county]
        role: SliceKey
      - id: district_name
        type: derived
        logic: "dname"
        synonyms: [school district, district name, LEA]
        role: SliceKey
      - id: school_name
        type: derived
        logic: "sname"
        synonyms: [school name, campus, institution]
        role: SliceKey
      - id: record_type_code
        type: derived
        logic: "rtype"
        synonyms: [record type, level code, aggregation level]
        role: SliceKey
      - id: record_type
        type: derived
        logic: "CASE WHEN rtype = 'S' THEN 'School' WHEN rtype = 'D' THEN 'District' END"
        synonyms: [aggregation level, school or district, record level]
        role: SliceKey
    measures:
      - id: numge1500
        expr: "SUM(numge1500)"
        synonyms: [students scoring 1500+, high scorers count, SAT 1500+ count]
        desc: "The count of test takers who achieved a combined SAT score of 1500 or higher."
      - id: avgscrwrite
        expr: "AVG(avgscrwrite)"
        synonyms: [average writing SAT score, mean writing score, SAT writing average]
        desc: "The average SAT Writing section score achieved by test takers at the school or district."
      - id: avgscrmath
        expr: "AVG(avgscrmath)"
        synonyms: [average math SAT score, mean math score, SAT math average]
        desc: "The average SAT Math section score achieved by test takers at the school or district."
      - id: avgscrread
        expr: "AVG(avgscrread)"
        synonyms: [average reading SAT score, mean reading score, SAT reading average]
        desc: "The average SAT Reading section score achieved by test takers at the school or district."
      - id: numtsttakr
        expr: "SUM(numtsttakr)"
        synonyms: [SAT test takers, number of examinees, students tested]
        desc: "The total count of students who took the SAT at the school or district."
      - id: enroll12
        expr: "SUM(enroll12)"
        synonyms: [senior enrollment, 12th grade headcount, grade 12 students]
        desc: "The number of students enrolled in twelfth grade at the school or district."
      - id: total_sat_takers
        expr: "SUM(numtsttakr)"
        synonyms: [SAT test takers, SAT examinees, students who took the SAT, total test takers]
        desc: "Sum of students who took the SAT. Summing across both school (S) and district (D) records double-counts students, so filter by rtype when aggregating."
      - id: total_grade12_enrollment
        expr: "SUM(enroll12)"
        synonyms: [12th grade enrollment, senior enrollment, grade 12 students]
        desc: "Sum of students enrolled in twelfth grade. Filter by rtype to avoid double-counting school and district aggregates."
      - id: total_students_scoring_1500_plus
        expr: "SUM(numge1500)"
        synonyms: [students with 1500+, count of 1500+ scorers, high SAT scorers]
        desc: "Sum of test takers who achieved a combined SAT score of 1500 or higher."
      - id: avg_writing_score
        expr: "AVG(avgscrwrite)"
        synonyms: [average writing score, mean SAT writing, writing avg]
        desc: "Average of school or district SAT Writing section averages. Unweighted across records, and rows with null values are excluded."
      - id: avg_math_score
        expr: "AVG(avgscrmath)"
        synonyms: [average math score, mean SAT math, math avg]
        desc: "Average of school or district SAT Math section averages. Unweighted across records, and rows with null values are excluded."
      - id: avg_reading_score
        expr: "AVG(avgscrread)"
        synonyms: [average reading score, mean SAT reading, reading avg]
        desc: "Average of school or district SAT Reading section averages. Unweighted across records, and rows with null values are excluded."
      - id: avg_total_sat_score
        expr: "AVG(avgscrwrite + avgscrmath + avgscrread)"
        synonyms: [average total SAT, combined SAT average, composite SAT score]
        desc: "Average of the combined Writing, Math, and Reading section averages per record. Records missing any section score are excluded."
      - id: sat_participation_rate
        expr: "CAST(SUM(numtsttakr) AS REAL) / NULLIF(SUM(enroll12), 0)"
        synonyms: [SAT participation, test participation rate, SAT take rate]
        desc: "Share of 12th grade enrollment that took the SAT, calculated as total test takers divided by total 12th grade enrollment."
      - id: share_scoring_1500_plus
        expr: "CAST(SUM(numge1500) AS REAL) / NULLIF(SUM(CASE WHEN numge1500 IS NOT NULL THEN numtsttakr END), 0)"
        synonyms: [1500+ rate, high scorer rate, percent scoring 1500 or higher, 1500+ share]
        desc: "Share of SAT test takers who scored 1500 or higher. The denominator includes only records where the 1500+ count is populated, so missing counts do not depress the rate."
      - id: school_record_count
        expr: "COUNT(CASE WHEN rtype = 'S' THEN cds END)"
        synonyms: [number of schools, school count, schools reporting]
        desc: "Number of individual school-level records (rtype = 'S')."
      - id: district_record_count
        expr: "COUNT(CASE WHEN rtype = 'D' THEN cds END)"
        synonyms: [number of districts, district count, districts reporting]
        desc: "Number of district-level aggregate records (rtype = 'D')."
    joins:
      - target_table: schools
        condition: "LEFT JOIN schools ON satscores.cds = schools.cdscode"
        cardinality: many_to_one
      - target_table: frpm
        condition: "LEFT JOIN frpm ON satscores.cds = frpm.cdscode"
        cardinality: many_to_one
  - table_name: schools
    name: "California Schools Directory"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - admemail1 (text): administrator's email address. Values: The superintendent’s or principal’s email address. commonsense evidence: Only active and pending districts and schools will display administrator information, if applicable. (confirmed by a person)
        observed: 17,686 rows, 34% empty, 10,492 distinct
      - admemail2 (text): The work email address of the second administrator associated with the school.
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
      - cdscode (text): The unique county-district-school code used to identify the school in state education records.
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
    dimensions:
      - id: magnet
        type: physical
        column: "magnet"
        column_in_sql: "magnet"
        synonyms: [magnet school flag, magnet status, magnet program indicator]
        role: MeasureCandidate
      - id: virtual
        type: physical
        column: "virtual"
        column_in_sql: "virtual"
        synonyms: [virtual indicator, online school type, virtual program status]
        role: SliceKey
      - id: eilname
        type: physical
        column: "eilname"
        column_in_sql: "eilname"
        synonyms: [education level name, instructional level, school level description]
        role: SliceKey
      - id: eilcode
        type: physical
        column: "eilcode"
        column_in_sql: "eilcode"
        synonyms: [education level code, instructional level code, school level code]
        role: SliceKey
      - id: edopsname
        type: physical
        column: "edopsname"
        column_in_sql: "edopsname"
        synonyms: [operational type name, education operations category, school operating type]
        role: SliceKey
      - id: edopscode
        type: physical
        column: "edopscode"
        column_in_sql: "edopscode"
        synonyms: [operational type code, education operations code, school operating code]
        role: SliceKey
      - id: soctype
        type: physical
        column: "soctype"
        column_in_sql: "soctype"
        synonyms: [SOC type, occupational category type, program classification type]
        role: SliceKey
      - id: soc
        type: physical
        column: "soc"
        column_in_sql: "soc"
        synonyms: [SOC code, occupational code, program classification code]
        role: SliceKey
      - id: doctype
        type: physical
        column: "doctype"
        column_in_sql: "doctype"
        synonyms: [district category name, DOC type, district type description]
        role: SliceKey
      - id: doc
        type: physical
        column: "doc"
        column_in_sql: "doc"
        synonyms: [DOC code, district type code, governing district code]
        role: SliceKey
      - id: fundingtype
        type: physical
        column: "fundingtype"
        column_in_sql: "fundingtype"
        synonyms: [funding category, funding model, financing type]
        role: SliceKey
      - id: charter
        type: physical
        column: "charter"
        column_in_sql: "charter"
        synonyms: [charter school flag, charter status, is charter]
        role: MeasureCandidate
      - id: mailstate
        type: physical
        column: "mailstate"
        column_in_sql: "mailstate"
        synonyms: [postal state, mail state code, mailing address state]
        role: SliceKey
      - id: mailzip
        type: physical
        column: "mailzip"
        column_in_sql: "mailzip"
        synonyms: [postal code, mail zip, mailing postal code]
        role: SliceKey
      - id: mailcity
        type: physical
        column: "mailcity"
        column_in_sql: "mailcity"
        synonyms: [postal city, mail city, mailing address city]
        role: SliceKey
      - id: state
        type: physical
        column: "state"
        column_in_sql: "state"
        synonyms: [state code, school state, physical state]
        role: SliceKey
      - id: zip
        type: physical
        column: "zip"
        column_in_sql: "zip"
        synonyms: [postal code, physical ZIP, school ZIP]
        role: SliceKey
      - id: city
        type: physical
        column: "city"
        column_in_sql: "city"
        synonyms: [municipality, school city, physical city]
        role: SliceKey
      - id: school
        type: physical
        column: "school"
        column_in_sql: "school"
        synonyms: [school title, institution name, campus name]
        role: SliceKey
      - id: district
        type: physical
        column: "district"
        column_in_sql: "district"
        synonyms: [district, local education agency, school district name]
        role: SliceKey
      - id: county
        type: physical
        column: "county"
        column_in_sql: "county"
        synonyms: [county name, county area, school county]
        role: SliceKey
      - id: statustype
        type: physical
        column: "statustype"
        column_in_sql: "statustype"
        synonyms: [school status, operating status, activity status]
        role: SliceKey
      - id: mailing_zip
        type: derived
        logic: "mailzip"
        synonyms: [mail ZIP, postal code]
        role: SliceKey
      - id: school_name
        type: derived
        logic: "school"
        synonyms: [school, institution name]
        role: SliceKey
      - id: status_type
        type: derived
        logic: "statustype"
        synonyms: [operating status, school status]
        role: SliceKey
      - id: operating_status_group
        type: derived
        logic: "CASE WHEN statustype = 'Active' THEN 'Open' WHEN statustype IN ('Closed', 'Merged') THEN 'Inactive' WHEN statustype = 'Pending' THEN 'Pending' ELSE 'Unknown' END"
        synonyms: [status category, open or closed group]
        role: SliceKey
      - id: instruction_level
        type: derived
        logic: "eilname"
        synonyms: [school level, education level, grade level category]
        role: SliceKey
      - id: operation_type
        type: derived
        logic: "edopsname"
        synonyms: [school operation type, program type]
        role: SliceKey
      - id: program_focus
        type: derived
        logic: "soctype"
        synonyms: [SOC type, school category]
        role: SliceKey
      - id: district_office_type
        type: derived
        logic: "doctype"
        synonyms: [district type, governing district type]
        role: SliceKey
      - id: funding_type
        type: derived
        logic: "fundingtype"
        synonyms: [funding model, funding source]
        role: SliceKey
      - id: charter_status
        type: derived
        logic: "CASE WHEN charter = 1 THEN 'Charter' WHEN charter = 0 THEN 'Non-Charter' ELSE 'Unknown' END"
        synonyms: [charter flag, charter or traditional]
        role: SliceKey
      - id: magnet_status
        type: derived
        logic: "CASE WHEN magnet = 1 THEN 'Magnet' WHEN magnet = 0 THEN 'Non-Magnet' ELSE 'Unknown' END"
        synonyms: [magnet flag, magnet or not]
        role: SliceKey
      - id: instruction_mode
        type: derived
        logic: "CASE WHEN virtual = 'N' THEN 'In-Person' WHEN virtual = 'P' THEN 'Partially Virtual' WHEN virtual = 'F' THEN 'Fully Virtual' ELSE 'Unknown' END"
        synonyms: [delivery mode, virtual status, learning modality]
        role: SliceKey
      - id: opening_period
        type: derived
        logic: "CASE WHEN DATE(NULLIF(opendate, '')) < DATE('1950-01-01') THEN 'Before 1950' WHEN DATE(NULLIF(opendate, '')) < DATE('1980-01-01') THEN '1950-1979' WHEN DATE(NULLIF(opendate, '')) < DATE('2000-01-01') THEN '1980-1999' WHEN DATE(NULLIF(opendate, '')) IS NOT NULL THEN '2000 and Later' ELSE 'Unknown' END"
        synonyms: [opening era, founding period, school vintage]
        role: SliceKey
      - id: closing_period
        type: derived
        logic: "CASE WHEN NULLIF(closeddate, '') IS NULL THEN 'Not Closed' WHEN DATE(NULLIF(closeddate, '')) < DATE('2000-01-01') THEN '1980-1999' WHEN DATE(NULLIF(closeddate, '')) < DATE('2010-01-01') THEN '2000-2009' ELSE '2010-2016' END"
        synonyms: [closure era, closure period]
        role: SliceKey
      - id: last_update_period
        type: derived
        logic: "CASE WHEN DATE(NULLIF(lastupdate, '')) < DATE('2010-01-01') THEN '1999-2009' ELSE '2010-2016' END"
        synonyms: [record freshness period, update era]
        role: SliceKey
      - id: geocoding_status
        type: derived
        logic: "CASE WHEN latitude IS NOT NULL AND longitude IS NOT NULL THEN 'Geocoded' ELSE 'Not Geocoded' END"
        synonyms: [has coordinates, mapped flag]
        role: SliceKey
      - id: has_website
        type: derived
        logic: "CASE WHEN NULLIF(website, '') IS NOT NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [web presence, website available]
        role: SliceKey
    measures:
      - id: school_count
        expr: "COUNT(*)"
        synonyms: [number of schools, school count, directory size]
        desc: "Count of school directory records."
      - id: active_school_count
        expr: "COUNT(*) FILTER(WHERE statustype = 'Active')"
        synonyms: [operating schools, open schools]
        desc: "Count of schools with statustype 'Active' (currently operating)."
      - id: closed_school_count
        expr: "COUNT(*) FILTER(WHERE statustype = 'Closed')"
        synonyms: [discontinued schools, shuttered schools]
        desc: "Count of schools with statustype 'Closed' (no longer operating)."
      - id: merged_school_count
        expr: "COUNT(*) FILTER(WHERE statustype = 'Merged')"
        synonyms: [consolidated schools, combined schools]
        desc: "Count of schools with statustype 'Merged' (combined into another school)."
      - id: pending_school_count
        expr: "COUNT(*) FILTER(WHERE statustype = 'Pending')"
        synonyms: [unfinalized schools, status pending schools]
        desc: "Count of schools with statustype 'Pending' (status not yet finalized)."
      - id: charter_school_count
        expr: "COUNT(*) FILTER(WHERE charter = 1)"
        synonyms: [charters, number of charter schools]
        desc: "Count of schools flagged as charter schools (charter = 1)."
      - id: charter_share_pct
        expr: "100.0 * COUNT(*) FILTER(WHERE charter = 1) / NULLIF(COUNT(*), 0)"
        synonyms: [charter percentage, percent charter]
        desc: "Percentage of school records flagged as charter schools."
      - id: magnet_school_count
        expr: "COUNT(*) FILTER(WHERE magnet = 1)"
        synonyms: [magnet programs, number of magnet schools]
        desc: "Count of schools designated as magnet schools (magnet = 1)."
      - id: magnet_share_pct
        expr: "100.0 * COUNT(*) FILTER(WHERE magnet = 1) / NULLIF(COUNT(*), 0)"
        synonyms: [magnet percentage, percent magnet]
        desc: "Percentage of school records designated as magnet schools."
      - id: partially_virtual_school_count
        expr: "COUNT(*) FILTER(WHERE virtual = 'P')"
        synonyms: [hybrid schools, blended schools]
        desc: "Count of schools with virtual = 'P' (partially virtual instruction)."
      - id: fully_virtual_school_count
        expr: "COUNT(*) FILTER(WHERE virtual = 'F')"
        synonyms: [online schools, virtual academies]
        desc: "Count of schools with virtual = 'F' (fully virtual instruction)."
      - id: any_virtual_school_count
        expr: "COUNT(*) FILTER(WHERE virtual IN ('P', 'F'))"
        synonyms: [remote-enabled schools, non in-person schools]
        desc: "Count of schools with virtual = 'P' or 'F'."
      - id: distinct_district_count
        expr: "COUNT(DISTINCT district)"
        synonyms: [district count, number of districts]
        desc: "Count of distinct district names associated with the schools."
      - id: distinct_county_count
        expr: "COUNT(DISTINCT county)"
        synonyms: [county count, number of counties]
        desc: "Count of distinct counties with at least one school record."
      - id: geocoded_school_count
        expr: "COUNT(latitude)"
        synonyms: [schools with coordinates, mapped schools]
        desc: "Count of schools with a non-null latitude."
      - id: geocoded_coverage_pct
        expr: "100.0 * COUNT(latitude) / NULLIF(COUNT(*), 0)"
        synonyms: [coordinate coverage, location completeness]
        desc: "Percentage of school records with a non-null latitude."
      - id: avg_latitude
        expr: "AVG(latitude)"
        synonyms: [mean latitude, center latitude]
        desc: "Mean latitude of geocoded schools."
      - id: avg_longitude
        expr: "AVG(longitude)"
        synonyms: [mean longitude, center longitude]
        desc: "Mean longitude of geocoded schools."
      - id: schools_with_website
        expr: "COUNT(NULLIF(website, ''))"
        synonyms: [web-present schools, schools with web address]
        desc: "Count of schools with a non-empty website value."
      - id: schools_with_primary_admin_email
        expr: "COUNT(NULLIF(admemail1, ''))"
        synonyms: [schools with principal email, primary contact coverage]
        desc: "Count of schools with a non-empty primary administrator email."
      - id: avg_days_open_closed_schools
        expr: "AVG(DATE(NULLIF(closeddate, '')) - DATE(NULLIF(opendate, ''))) FILTER(WHERE NULLIF(closeddate, '') IS NOT NULL AND NULLIF(opendate, '') IS NOT NULL)"
        synonyms: [average school lifespan, average operating duration]
        desc: "Average number of days between opendate and closeddate for schools that have both dates."
      - id: latest_record_update
        expr: "MAX(DATE(NULLIF(lastupdate, '')))"
        synonyms: [last refreshed date, most recent update]
        desc: "Most recent lastupdate date across the selected schools."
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
