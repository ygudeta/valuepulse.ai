semantic_models:
  - table_name: frpm
    name: "California School Meal Program Eligibility"
    type: Physical Table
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
        synonyms: [K-12 enrollment, total students K-12, student headcount K-12]
        desc: "Sum of students enrolled in grades K-12 across the selected schools."
      - id: total_frpm_count_k12
        expr: "SUM(\"FRPM Count (K-12)\")"
        synonyms: [FRPM students K-12, free and reduced meal eligible K-12, low-income students K-12]
        desc: "Sum of K-12 students eligible for free or reduced-price meals."
      - id: total_free_meal_count_k12
        expr: "SUM(\"Free Meal Count (K-12)\")"
        synonyms: [free meal students K-12, free lunch eligible K-12]
        desc: "Sum of K-12 students eligible for free meals."
      - id: total_reduced_price_count_k12
        expr: "SUM(\"FRPM Count (K-12)\" - \"Free Meal Count (K-12)\")"
        synonyms: [reduced price meal students, reduced lunch eligible K-12]
        desc: "K-12 students eligible for reduced-price meals, derived as FRPM count minus free meal count."
      - id: total_enrollment_5_17
        expr: "SUM(\"Enrollment (Ages 5-17)\")"
        synonyms: [enrollment ages 5-17, school-age enrollment]
        desc: "Sum of students aged 5-17 enrolled across the selected schools."
      - id: total_frpm_count_5_17
        expr: "SUM(\"FRPM Count (Ages 5-17)\")"
        synonyms: [FRPM students ages 5-17, low-income school-age students]
        desc: "Sum of students aged 5-17 eligible for free or reduced-price meals."
      - id: total_free_meal_count_5_17
        expr: "SUM(\"Free Meal Count (Ages 5-17)\")"
        synonyms: [free meal students ages 5-17]
        desc: "Sum of students aged 5-17 eligible for free meals."
      - id: frpm_rate_k12
        expr: "100.0 * SUM(\"FRPM Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [poverty rate K-12, free and reduced meal rate, FRPM percentage K-12, socioeconomic need rate]
        desc: "Weighted share of K-12 students eligible for free or reduced-price meals, calculated as total FRPM count divided by total K-12 enrollment, expressed as a percentage."
      - id: free_meal_rate_k12
        expr: "100.0 * SUM(\"Free Meal Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [free meal rate K-12, free lunch rate, extreme poverty rate K-12]
        desc: "Weighted share of K-12 students eligible for free meals, expressed as a percentage of total K-12 enrollment."
      - id: frpm_rate_5_17
        expr: "100.0 * SUM(\"FRPM Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [poverty rate ages 5-17, FRPM percentage ages 5-17]
        desc: "Weighted share of students aged 5-17 eligible for free or reduced-price meals, expressed as a percentage of school-age enrollment."
      - id: free_meal_rate_5_17
        expr: "100.0 * SUM(\"Free Meal Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [free meal rate ages 5-17]
        desc: "Weighted share of students aged 5-17 eligible for free meals, expressed as a percentage of school-age enrollment."
      - id: avg_pct_frpm_k12
        expr: "AVG(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [mean school poverty rate, average school FRPM rate]
        desc: "Simple average of school-level FRPM eligibility percentages for K-12 students. Unweighted by enrollment."
      - id: avg_pct_free_k12
        expr: "AVG(\"Percent (%) Eligible Free (K-12)\")"
        synonyms: [mean free meal rate, average school free meal share]
        desc: "Simple average of school-level free meal eligibility percentages for K-12 students. Unweighted by enrollment."
      - id: avg_pct_frpm_5_17
        expr: "AVG(\"Percent (%) Eligible FRPM (Ages 5-17)\")"
        synonyms: [mean FRPM percent ages 5-17]
        desc: "Simple average of school-level FRPM eligibility percentages for students aged 5-17. Unweighted by enrollment."
      - id: avg_enrollment_k12_per_school
        expr: "AVG(\"Enrollment (K-12)\")"
        synonyms: [average school size, mean school enrollment]
        desc: "Average number of K-12 students enrolled per school."
      - id: school_count
        expr: "COUNT(DISTINCT cdscode)"
        synonyms: [number of schools, school total]
        desc: "Number of distinct schools identified by CDS code."
      - id: district_count
        expr: "COUNT(DISTINCT \"District Code\")"
        synonyms: [number of districts, district total]
        desc: "Number of distinct school districts."
      - id: charter_school_count
        expr: "SUM(CASE WHEN \"Charter School (Y/N)\" = 1 THEN 1 ELSE 0 END)"
        synonyms: [charter schools, number of charter schools]
        desc: "Number of schools flagged as charter schools."
      - id: charter_school_share
        expr: "100.0 * SUM(CASE WHEN \"Charter School (Y/N)\" = 1 THEN 1 ELSE 0 END) / NULLIF(COUNT(DISTINCT cdscode), 0)"
        synonyms: [percent charter schools, charter penetration]
        desc: "Percentage of schools that are charter schools."
      - id: frpm_students_per_school
        expr: "AVG(\"FRPM Count (K-12)\")"
        synonyms: [average low-income students per school]
        desc: "Average number of K-12 students eligible for FRPM per school."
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
      - id: academic_year
        type: derived
        logic: "\"Academic Year\""
        synonyms: [school year, year, reporting year]
        role: SliceKey
      - id: county_name
        type: derived
        logic: "\"County Name\""
        synonyms: [county, region]
        role: SliceKey
      - id: district_name
        type: derived
        logic: "\"District Name\""
        synonyms: [district, school district]
        role: SliceKey
      - id: school_name
        type: derived
        logic: "\"School Name\""
        synonyms: [school, campus name]
        role: SliceKey
      - id: school_type
        type: derived
        logic: "\"School Type\""
        synonyms: [school level, instructional level]
        role: SliceKey
      - id: district_type
        type: derived
        logic: "\"District Type\""
        synonyms: [district category, district classification]
        role: SliceKey
      - id: educational_option_type
        type: derived
        logic: "\"Educational Option Type\""
        synonyms: [program type, alternative program, education option]
        role: SliceKey
      - id: nslp_provision_status
        type: derived
        logic: "\"NSLP Provision Status\""
        synonyms: [lunch program status, CEP status, meal provision type]
        role: SliceKey
      - id: charter_funding_type
        type: derived
        logic: "\"Charter Funding Type\""
        synonyms: [charter funding model, funding type]
        role: SliceKey
      - id: charter_status
        type: derived
        logic: "CASE WHEN \"Charter School (Y/N)\" = 1 THEN 'Charter' ELSE 'Non-Charter' END"
        synonyms: [charter flag, charter or traditional, school governance type]
        role: SliceKey
      - id: grade_span
        type: derived
        logic: "CONCAT(\"Low Grade\", ' to ', \"High Grade\")"
        synonyms: [grade range, grades served]
        role: SliceKey
      - id: low_grade
        type: derived
        logic: "\"Low Grade\""
        synonyms: [starting grade, lowest grade]
        role: SliceKey
      - id: high_grade
        type: derived
        logic: "\"High Grade\""
        synonyms: [ending grade, highest grade]
        role: SliceKey
      - id: enrollment_size_band
        type: derived
        logic: "CASE WHEN \"Enrollment (K-12)\" < 300 THEN 'Small (<300)' WHEN \"Enrollment (K-12)\" < 800 THEN 'Medium (300-799)' WHEN \"Enrollment (K-12)\" < 1500 THEN 'Large (800-1499)' ELSE 'Very Large (1500+)' END"
        synonyms: [school size band, size category]
        role: SliceKey
      - id: frpm_rate_band
        type: derived
        logic: "CASE WHEN \"Percent (%) Eligible FRPM (K-12)\" < 25 THEN 'Low Need (<25%)' WHEN \"Percent (%) Eligible FRPM (K-12)\" < 50 THEN 'Moderate Need (25-49%)' WHEN \"Percent (%) Eligible FRPM (K-12)\" < 75 THEN 'High Need (50-74%)' ELSE 'Very High Need (75%+)' END"
        synonyms: [poverty band, need level, socioeconomic need tier]
        role: SliceKey
      - id: calpads_certification_status
        type: derived
        logic: "\"2013-14 CALPADS Fall 1 Certification Status\""
        synonyms: [data certification code, CALPADS status]
        role: MeasureCandidate
      - id: irc_flag
        type: derived
        logic: "CASE WHEN irc = 1 THEN 'Yes' ELSE 'No' END"
        synonyms: [income reporting code flag, IRC indicator]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - 2013-14 CALPADS Fall 1 Certification Status (bigint): Numeric code indicating the certification status of the school's 2013-14 CALPADS Fall 1 student data submission.
        values: '1' (9,986) = Fall 1 student data submission certified
      - Academic Year (text): The school year to which the reported data applies, such as 2013-14.
      - cdscode (text): The 14-digit California Department of Education code that uniquely identifies a county, district, and school combination.
      - Charter Funding Type (text): Classification of how a charter school is funded, such as direct or locally funded.
        values: 'Directly funded' (838) = Charter receives state funding directly, not through district; 'Locally funded' (328) = Charter receives funding through its local district; 'Not in CS funding model' (1) = Not part of the charter school funding model
      - Charter School (Y/N) (bigint): Indicator of whether the school is a charter school (1 for yes, 0 for no).
        values: '0' (8,774) = Not a charter school; '1' (1,167) = Charter school
      - Charter School Number (text): The unique number assigned by the state to identify a charter school.
      - County Code (text): The code assigned by the state to identify the California county in which the school is located.
      - County Name (text): The name of the California county in which the school is located.
      - District Code (bigint): The unique numeric code assigned by the state to identify the school district.
      - District Name (text): The official name of the school district to which the school belongs.
      - District Type (text): The category of the school district, such as unified, elementary, or high school district.
        values: 'Unified School District' (6,744) = District serving kindergarten through grade 12; 'Elementary School District' (2,356) = District serving elementary grades only; 'High School District' (529) = District serving high school grades only; 'County Office of Education (COE)' (334) = County-level education agency overseeing schools; 'State Board of Education' (10) = State-level board overseeing schools directly; 'Statewide Benefit Charter' (6) = Charter operating under statewide benefit status; 'Non-School Locations' (4) = Non-school sites such as offices or facilities; 'State Special Schools' (3) = State-operated schools for specialized student needs
      - Educational Option Type (text): The type of alternative or specialized educational program offered by the school.
        values: 'Traditional' (8,696) = Regular mainstream school program; 'Continuation School' (459) = Alternative school for students needing credit recovery; 'Alternative School of Choice' (259) = Specialized school students choose to attend; 'Community Day School' (203) = Program for expelled or probation-referred students; 'Special Education School' (128) = School serving students with disabilities; 'County Community School' (84) = County-run school for expelled or probation students; 'Juvenile Court School' (74) = School located in juvenile detention facilities; 'Opportunity School' (24) = Alternative school for students not succeeding traditionally; 'District Special Education Consortia School' (4) = Special education school run by a district consortium; 'Youth Authority School' (4) = School in state youth correctional facility; 'State Special School' (3) = State-operated school for specialized student needs; 'Home and Hospital' (3) = Instruction for students at home or in hospital
      - Enrollment (Ages 5-17) (double precision): Total number of students aged 5-17 enrolled at the school.
      - Enrollment (K-12) (double precision): Total number of students enrolled in grades K-12 at the school.
      - Free Meal Count (Ages 5-17) (double precision): Number of students aged 5-17 at the school who are eligible for free meals.
      - Free Meal Count (K-12) (double precision): Number of students in grades K-12 at the school who are eligible for free meals.
      - FRPM Count (Ages 5-17) (double precision): Number of students aged 5-17 at the school who are eligible for free or reduced-price meals.
      - FRPM Count (K-12) (double precision): Number of students in grades K-12 at the school who are eligible for free or reduced-price meals.
      - High Grade (text): The highest grade level offered by the school.
        values: '12' (2,641) = Grade 12 is highest grade offered; '5' (2,534) = Grade 5 is highest grade offered; '8' (2,401) = Grade 8 is highest grade offered; '6' (2,091) = Grade 6 is highest grade offered; '3' (68) = Grade 3 is highest grade offered; '4' (65) = Grade 4 is highest grade offered; '2' (40) = Grade 2 is highest grade offered; 'Adult' (35) = Highest level is adult education; '7' (30) = Grade 7 is highest grade offered; '1' (22) = Grade 1 is highest grade offered; '9' (19) = Grade 9 is highest grade offered; 'K' (18) = Kindergarten is highest grade offered; '10' (13) = Grade 10 is highest grade offered; '11' (5) = Grade 11 is highest grade offered; 'P' (2) = Preschool is highest level offered; '13' (1) = Grade 13 (post-12) is highest level offered; 'Post Secondary' (1) = Highest level is postsecondary education
      - irc (bigint): Binary indicator from the California Department of Education's Income Reporting Code (IRC) field used in school classification.
        values: '0' (9,212) = Income Reporting Code flag not set; '1' (729) = Income Reporting Code flag set
      - Low Grade (text): The lowest grade level offered by the school.
        values: 'K' (6,057) = Kindergarten is lowest grade offered; '9' (1,733) = Grade 9 is lowest grade offered; '6' (1,024) = Grade 6 is lowest grade offered; '7' (651) = Grade 7 is lowest grade offered; 'P' (181) = Preschool is lowest level offered; '5' (99) = Grade 5 is lowest grade offered; '4' (68) = Grade 4 is lowest grade offered; '10' (44) = Grade 10 is lowest grade offered; '1' (42) = Grade 1 is lowest grade offered; '3' (38) = Grade 3 is lowest grade offered; '2' (19) = Grade 2 is lowest grade offered; '11' (14) = Grade 11 is lowest grade offered; '8' (10) = Grade 8 is lowest grade offered; '12' (3) = Grade 12 is lowest grade offered; 'Adult' (3) = Lowest level is adult education
      - NSLP Provision Status (text): The school's participation status in the National School Lunch Program's Community Eligibility or other provision options.
        values: 'Provision 2' (1,365) = Lunch program Provision 2 option; eligibility determined less often; 'Breakfast Provision 2' (285) = Breakfast-only Provision 2 option for free meal eligibility; 'CEP' (172) = Community Eligibility Provision; free meals for all students; 'Multiple Provision Types' (11) = Uses more than one NSLP provision type; 'Provision 1' (7) = Lunch program Provision 1 option; annual eligibility applications; 'Lunch Provision 2' (5) = Lunch-only Provision 2 option for free meal eligibility; 'Provision 3' (2) = Lunch program Provision 3 option; eligibility set once
      - Percent (%) Eligible Free (Ages 5-17) (double precision) [unit: %]: Percentage of students aged 5-17 at the school who are eligible for free meals.
      - Percent (%) Eligible Free (K-12) (double precision) [unit: %]: Percentage of students in grades K-12 at the school who are eligible for free meals.
      - Percent (%) Eligible FRPM (Ages 5-17) (double precision) [unit: %]: Percentage of students aged 5-17 at the school who are eligible for free or reduced-price meals.
      - Percent (%) Eligible FRPM (K-12) (double precision) [unit: %]: Percentage of students in grades K-12 at the school who are eligible for free or reduced-price meals.
      - School Code (text): The unique code assigned to the school within its district by the state.
      - School Name (text): The official name of the school.
      - School Type (text): The category of school based on its instructional level or purpose, such as elementary, middle, or high school.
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
  - table_name: satscores
    name: "California School SAT Performance"
    type: Physical Table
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
        synonyms: [SAT test takers, total test takers, SAT participants, students tested]
        desc: "Total number of students who took the SAT across the selected schools or districts."
      - id: total_seniors_enrolled
        expr: "SUM(enroll12)"
        synonyms: [senior enrollment, grade 12 enrollment, twelfth grade students]
        desc: "Total number of twelfth-grade students enrolled across the selected schools or districts."
      - id: total_students_1500_plus
        expr: "SUM(numge1500)"
        synonyms: [1500+ scorers, high scorers count, students with 1500 or above]
        desc: "Total count of test takers who achieved a combined SAT score of 1500 or higher."
      - id: pct_students_1500_plus
        expr: "SUM(numge1500) * 100.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [1500+ rate, high score rate, pct above 1500, share of 1500+ scorers]
        desc: "Share of SAT test takers who scored 1500 or higher, expressed as a percentage."
      - id: sat_participation_rate
        expr: "SUM(numtsttakr) * 100.0 / NULLIF(SUM(enroll12), 0)"
        synonyms: [test participation rate, SAT take rate, percent of seniors tested]
        desc: "Percentage of 12th grade enrollment that took the SAT, calculated as test takers divided by twelfth-grade enrollment."
      - id: avg_math_score_weighted
        expr: "SUM(avgscrmath * numtsttakr) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [math score, weighted math average, SAT math average]
        desc: "Average SAT Math score weighted by the number of test takers at each school or district."
      - id: avg_reading_score_weighted
        expr: "SUM(avgscrread * numtsttakr) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [reading score, weighted reading average, SAT reading average, evidence-based reading score]
        desc: "Average SAT Reading score weighted by the number of test takers at each school or district."
      - id: avg_writing_score_weighted
        expr: "SUM(avgscrwrite * numtsttakr) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [writing score, weighted writing average, SAT writing average]
        desc: "Average SAT Writing score weighted by the number of test takers at each school or district."
      - id: avg_total_sat_score_weighted
        expr: "SUM((avgscrmath + avgscrread + avgscrwrite) * numtsttakr) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [total SAT score, combined SAT average, composite SAT score, average SAT total]
        desc: "Average combined SAT score (Math + Reading + Writing) weighted by the number of test takers. Sum of the three section averages per school, weighted by test takers."
      - id: avg_school_math_score
        expr: "AVG(avgscrmath)"
        synonyms: [unweighted math average, mean school math score]
        desc: "Simple (unweighted) average of the SAT Math section scores across the selected records, giving each school or district equal weight."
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
        synonyms: [county, county region]
        role: SliceKey
      - id: district_name
        type: derived
        logic: "dname"
        synonyms: [district, school district]
        role: SliceKey
      - id: school_name
        type: derived
        logic: "sname"
        synonyms: [school, campus name]
        role: SliceKey
      - id: record_type
        type: derived
        logic: "rtype"
        synonyms: [record level, aggregation level, entity type code]
        role: SliceKey
      - id: record_level_label
        type: derived
        logic: "CASE WHEN rtype = 'S' THEN 'School' WHEN rtype = 'D' THEN 'District' WHEN rtype = 'C' THEN 'County' ELSE 'Other' END"
        synonyms: [level, entity level, school or district]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - avgscrmath (bigint) [unit: points]: The average SAT Math section score achieved by test takers at the school or district.
      - avgscrread (bigint) [unit: points]: The average SAT Reading section score achieved by test takers at the school or district.
      - avgscrwrite (bigint) [unit: points]: The average SAT Writing section score achieved by test takers at the school or district.
      - cds (text): The unique California Department of Education code (County-District-School) that identifies each school and district.
      - cname (text): The name of the county in which the school or district is located.
      - dname (text): The name of the school district that the school belongs to or that the record represents.
      - enroll12 (bigint) [unit: students]: The number of students enrolled in twelfth grade at the school or district.
      - numge1500 (bigint) [unit: students]: The count of test takers who achieved a combined SAT score of 1500 or higher.
      - numtsttakr (bigint) [unit: students]: The total count of students who took the SAT at the school or district.
      - rtype (text): A code indicating whether the record represents a school, district, or county level aggregate.
        values: 'S' (1,749) = School-level record for an individual school; 'D' (520) = District-level aggregate record for a school district
      - sname (text): The official name of the school associated with the record.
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
    measures:
      - id: school_count
        expr: "COUNT(DISTINCT cdscode)"
        synonyms: [number of schools, total schools, school total, school directory count]
        desc: "Number of distinct schools identified by their CDS code."
      - id: district_count
        expr: "COUNT(DISTINCT ncesdist)"
        synonyms: [number of districts, district total, distinct districts]
        desc: "Number of distinct school districts identified by their NCES district identifier."
      - id: county_count
        expr: "COUNT(DISTINCT county)"
        synonyms: [number of counties, distinct counties, county total]
        desc: "Number of distinct counties with at least one school in the directory."
      - id: charter_school_count
        expr: "SUM(CASE WHEN charter = 1 THEN 1 ELSE 0 END)"
        synonyms: [charter schools, number of charter schools, charter total]
        desc: "Number of schools flagged as charter schools (charter = 1)."
      - id: charter_school_share
        expr: "CAST(SUM(CASE WHEN charter = 1 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(DISTINCT cdscode), 0)"
        synonyms: [charter percentage, charter rate, percent charter schools]
        desc: "Proportion of schools that are charter schools, calculated as charter schools divided by all schools."
      - id: magnet_school_count
        expr: "SUM(CASE WHEN magnet = 1 THEN 1 ELSE 0 END)"
        synonyms: [magnet schools, number of magnet schools, magnet total]
        desc: "Number of schools designated as magnet schools (magnet = 1)."
      - id: virtual_school_count
        expr: "SUM(CASE WHEN virtual IN ('F', 'P') THEN 1 ELSE 0 END)"
        synonyms: [online school count, virtual schools, remote schools count]
        desc: "Number of schools operating as fully virtual (F) or partially virtual (P)."
      - id: active_school_count
        expr: "COUNT(DISTINCT CASE WHEN statustype = 'Active' THEN cdscode END)"
        synonyms: [open school count, operating schools, currently active schools]
        desc: "Number of schools whose current status type is Active."
      - id: closed_school_count
        expr: "COUNT(DISTINCT CASE WHEN statustype = 'Closed' THEN cdscode END)"
        synonyms: [shuttered schools, inactive schools, closed schools]
        desc: "Number of schools whose current status type is Closed."
      - id: geocoded_school_count
        expr: "COUNT(DISTINCT CASE WHEN latitude IS NOT NULL AND longitude IS NOT NULL THEN cdscode END)"
        synonyms: [schools with coordinates, mappable schools, located schools]
        desc: "Number of schools that have both latitude and longitude coordinates recorded."
      - id: schools_per_district
        expr: "CAST(COUNT(DISTINCT cdscode) AS REAL) / NULLIF(COUNT(DISTINCT ncesdist), 0)"
        synonyms: [average schools per district, district density, schools per LEA]
        desc: "Average number of schools per district, calculated as distinct schools divided by distinct districts."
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
      - id: school_name
        type: derived
        logic: "school"
        synonyms: [school, institution name, campus name]
        role: SliceKey
      - id: district_name
        type: derived
        logic: "district"
        synonyms: [district, school district, LEA name]
        role: SliceKey
      - id: county_name
        type: derived
        logic: "county"
        synonyms: [county, county area]
        role: SliceKey
      - id: city_name
        type: derived
        logic: "city"
        synonyms: [school city, physical city, location city]
        role: SliceKey
      - id: zip_code
        type: derived
        logic: "zip"
        synonyms: [postal code, physical zip, school zip]
        role: SliceKey
      - id: state_name
        type: derived
        logic: "state"
        synonyms: [school state, physical state]
        role: SliceKey
      - id: instruction_level
        type: derived
        logic: "eilname"
        synonyms: [education level, school level, instruction category, EIL name]
        role: SliceKey
      - id: instruction_level_code
        type: derived
        logic: "eilcode"
        synonyms: [EIL code, level code]
        role: SliceKey
      - id: operation_type
        type: derived
        logic: "edopsname"
        synonyms: [education operation type, school operation category, program type]
        role: SliceKey
      - id: operation_type_code
        type: derived
        logic: "edopscode"
        synonyms: [operation code, EDOPS code]
        role: SliceKey
      - id: program_focus_soc_type
        type: derived
        logic: "soctype"
        synonyms: [SOC type, occupational focus, career program focus]
        role: SliceKey
      - id: program_focus_soc_code
        type: derived
        logic: "soc"
        synonyms: [SOC code, occupational code]
        role: SliceKey
      - id: district_office_type
        type: derived
        logic: "doctype"
        synonyms: [DOC type, district type, office type]
        role: SliceKey
      - id: funding_type
        type: derived
        logic: "fundingtype"
        synonyms: [funding model, funding source, public funding category]
        role: SliceKey
      - id: school_status
        type: derived
        logic: "statustype"
        synonyms: [status, operational status, status type]
        role: SliceKey
      - id: school_type_flag
        type: derived
        logic: "CASE WHEN charter = 1 THEN 'Charter' ELSE 'Non-Charter' END"
        synonyms: [charter status, charter category, charter or not]
        role: SliceKey
      - id: magnet_flag
        type: derived
        logic: "CASE WHEN magnet = 1 THEN 'Magnet' ELSE 'Non-Magnet' END"
        synonyms: [magnet school, magnet category, magnet or not]
        role: SliceKey
      - id: virtual_status
        type: derived
        logic: "CASE WHEN virtual = 'F' THEN 'Fully Virtual' WHEN virtual = 'P' THEN 'Partially Virtual' WHEN virtual = 'N' THEN 'Not Virtual' ELSE 'Unknown' END"
        synonyms: [virtual school type, online status, remote learning status]
        role: SliceKey
      - id: grade_span_served
        type: derived
        logic: "gsserved"
        synonyms: [grades served, served grade range, enrolled grades]
        role: SliceKey
      - id: grade_span_offered
        type: derived
        logic: "gsoffered"
        synonyms: [grades offered, authorized grade range, designed grades]
        role: SliceKey
      - id: open_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(NULLIF(opendate, '')))"
        synonyms: [opening year, start year, year opened]
        role: MeasureCandidate
      - id: open_decade
        type: derived
        logic: "CONCAT(FLOOR(EXTRACT(YEAR FROM DATE(NULLIF(opendate, ''))) / 10) * 10, 's')"
        synonyms: [opening decade, founding decade, establishment decade]
        role: SliceKey
      - id: lifecycle_status
        type: derived
        logic: "CASE WHEN NULLIF(closeddate, '') IS NOT NULL THEN 'Closed' ELSE 'Open' END"
        synonyms: [open or closed, operating lifecycle, closure status]
        role: SliceKey
      - id: close_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(NULLIF(closeddate, '')))"
        synonyms: [closing year, closure year, year closed]
        role: MeasureCandidate
      - id: last_update_date
        type: derived
        logic: "DATE(DATETIME(lastupdate))"
        synonyms: [record update date, modified date, last modified date]
        role: TimeIndex
      - id: mailing_city
        type: derived
        logic: "mailcity"
        synonyms: [mail city, postal city]
        role: SliceKey
      - id: mailing_state
        type: derived
        logic: "mailstate"
        synonyms: [mail state, postal state]
        role: SliceKey
      - id: mailing_zip_code
        type: derived
        logic: "mailzip"
        synonyms: [mail zip, postal zip code]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - admemail1 (text): The work email address of the primary administrator associated with the school.
      - admemail2 (text): The work email address of the second administrator associated with the school.
      - admemail3 (text): The work email address of the third administrator associated with the school.
      - admfname1 (text): The first name of the primary administrator associated with the school.
      - admfname2 (text): The first name of the second administrator associated with the school.
      - admfname3 (text): The first name of the third administrator associated with the school.
      - admlname1 (text): The last name of the primary administrator associated with the school.
      - admlname2 (text): The last name of the second administrator associated with the school.
      - admlname3 (text): The last name of the third administrator associated with the school.
      - cdscode (text): The unique county-district-school code used to identify the school in state education records.
      - charter (bigint): A numeric flag indicating whether the school is a charter school.
        values: '0' (14,588) = Not a charter school; '1' (1,729) = Charter school
      - charternum (text): The unique identifier assigned to a charter school by the authorizing agency.
      - city (text): The city in which the school's physical location is situated.
      - closeddate (text): The date on which the school ceased operations, if applicable.
      - county (text): The county in which the school is located.
      - district (text): The name of the school district to which the school belongs.
      - doc (text): The code identifying the type of district office associated with the school.
        values: '54' (10,190) = Unified school district; '52' (4,378) = Elementary school district; '00' (1,703) = County office of education; '56' (1,079) = High school district; '98' (156) = Regional occupation center or program; '02' (69) = State board of education; '34' (49) = Non-school location; '58' (33) = Community college district; '03' (11) = Statewide benefit charter; '99' (10) = Administration only; '31' (6) = State special schools; '42' (2) = Joint powers authority
      - doctype (text): The descriptive name of the category describing the type of district office associated with the school.
        values: 'Unified School District' (10,190) = District serving both elementary and high grades; 'Elementary School District' (4,378) = District serving elementary grades only; 'County Office of Education (COE)' (1,703) = County-level education office; 'High School District' (1,079) = District serving high school grades only; 'Regional Occupation Center/Program (ROC/P)' (156) = Regional vocational training center or program; 'State Board of Education' (69) = State-level education board oversight; 'Non-School Locations' (49) = Sites not classified as schools; 'Community College District' (33) = Community college district office; 'Statewide Benefit Charter' (11) = Charter operating statewide under benefit model; 'Administration Only' (10) = Administrative office without instruction; 'State Special Schools' (6) = State-operated special schools office; 'Joint Powers Authority (JPA)' (2) = Multi-agency joint governing authority
      - edopscode (text): The coded value representing the education operational category of the school.
        values: 'TRAD' (10,103) = Traditional; 'CON' (539) = Continuation school; 'COMMDAY' (486) = Community day school; 'ALTSOC' (320) = Alternative school of choice; 'SPEC' (228) = Special education school; 'COMM' (133) = County community school; 'JUV' (94) = Juvenile court school; 'OPP' (47) = Opportunity school; 'YTH' (6) = Youth authority school; 'ROP' (6) = Regional occupational program; 'HOMHOS' (5) = Home and hospital instruction; 'SPECON' (5) = District special education consortia school; 'SSS' (3) = State special school
      - edopsname (text): The descriptive name of the education operational category describing the school's type of operation (e.g., Traditional, Community Day).
        values: 'Traditional' (10,103) = Standard traditional school operation; 'Continuation School' (539) = Serves students needing credit recovery or alternative completion; 'Community Day School' (486) = Short-term program for expelled or at-risk students; 'Alternative School of Choice' (320) = Alternative school students select voluntarily; 'Special Education School' (228) = Serves students with special education needs; 'County Community School' (133) = County-run school for expelled or at-risk students; 'Juvenile Court School' (94) = Education for youth in juvenile court facilities; 'Opportunity School' (47) = Serves students needing a flexible alternative setting; 'Youth Authority School' (6) = Operated under state youth correctional authority; 'ROP' (6) = Regional occupational program vocational training; 'District Special Education Consortia School' (5) = Special education school run by a district consortium; 'Home and Hospital' (5) = Instruction for students confined at home or hospital; 'State Special School' (3) = State-operated school for specialized student populations
      - eilcode (text): The coded value representing the educational instruction level category of the school.
        values: 'ELEM' (7,298) = Elementary; 'HS' (3,367) = High school; 'UG' (2,525) = Ungraded; 'INTMIDJR' (1,845) = Intermediate, middle, or junior high; 'ELEMHIGH' (774) = Combined elementary and high school; 'A' (352) = Adult; 'PS' (156) = Preschool
      - eilname (text): The descriptive name of the educational instruction level category assigned to the school (e.g., Elementary, High School).
        values: 'Elementary' (7,298) = Elementary grades instruction level; 'High School' (3,367) = High school grades instruction level; 'Ungraded' (2,525) = Ungraded instruction with no fixed grade levels; 'Intermediate/Middle/Junior High' (1,845) = Intermediate, middle, or junior high grades; 'Elementary-High Combination' (774) = Combined elementary through high school grades; 'Adult' (352) = Adult education instruction level; 'Preschool' (156) = Preschool instruction level
      - ext (text): The telephone extension number associated with the school's primary phone line.
      - fundingtype (text): The category describing the public funding source or model that supports the school's operations.
        values: 'Directly funded' (1,176) = Receives state funds directly; 'Locally funded' (460) = Funded through local district or sponsor; 'Not in CS funding model' (6) = Not part of charter school funding model
      - gsoffered (text): The range of grade levels that the school is authorized or designed to offer.
      - gsserved (text): The range of grade levels that the school actively serves or enrolls.
      - lastupdate (text): The date and time when the school directory record was most recently modified.
      - latitude (double precision): The north-south geographic coordinate of the school's physical location.
      - longitude (double precision): The east-west geographic coordinate of the school's physical location.
      - magnet (bigint): A numeric flag indicating whether the school is designated as a magnet school.
        values: '0' (10,091) = Not designated as a magnet school; '1' (519) = Designated as a magnet school
      - mailcity (text): The city used in the school's mailing address.
      - mailstate (text): The state abbreviation or name used in the school's mailing address.
        values: 'CA' (17,394) = California
      - mailstrabr (text): The abbreviated form of the street name or type used in the school's mailing address.
      - mailstreet (text): The full street name and number used in the school's mailing address.
      - mailzip (text): The postal ZIP code used in the school's mailing address.
      - ncesdist (text): The unique identifier assigned to the school district by the National Center for Education Statistics.
      - ncesschool (text): The unique identifier assigned to the school by the National Center for Education Statistics.
      - opendate (text): The date on which the school began operations.
      - phone (text): The primary public telephone number of the school.
      - school (text): The official name of the school.
      - soc (text): The code identifying the Standard Occupational Classification category for the school's program focus.
        values: '60' (7,591) = Elementary schools; '66' (1,776) = High schools; '62' (1,652) = Intermediate or middle schools; '68' (754) = Continuation high schools; '09' (750) = Special education schools; '69' (615) = District community day schools; '70' (551) = Adult education centers; '10' (500) = Alternative schools of choice; '63' (500) = County community schools; '65' (438) = K-12 schools; '61' (273) = Elementary schools in single-school districts; '08' (272) = Preschool programs; '14' (254) = Juvenile court schools; '64' (122) = Junior high schools; '13' (120) = Opportunity schools; '98' (86) = Regional occupational center or program; '11' (43) = Youth authority facilities; '15' (11) = Other county or district programs; '67' (6) = High schools in single-school districts; '31' (3) = State special schools
      - soctype (text): The descriptive name of the Standard Occupational Classification type category for the school's program focus.
        values: 'Elementary Schools (Public)' (7,591) = Public elementary schools; 'High Schools (Public)' (1,776) = Public high schools; 'Intermediate/Middle Schools (Public)' (1,652) = Public intermediate or middle schools; 'Continuation High Schools' (754) = Continuation high schools for credit recovery; 'Special Education Schools (Public)' (750) = Public special education schools; 'District Community Day Schools' (615) = District-run community day schools; 'Adult Education Centers' (551) = Adult education centers; 'Alternative Schools of Choice' (500) = Alternative schools students choose voluntarily; 'County Community' (500) = County community schools; 'K-12 Schools (Public)' (438) = Public schools spanning kindergarten through grade 12; 'Elemen Schools In 1 School Dist. (Public)' (273) = Elementary schools in single-school districts; 'Preschool' (272) = Preschool programs; 'Juvenile Court Schools' (254) = Schools within juvenile court facilities; 'Junior High Schools (Public)' (122) = Public junior high schools; 'Opportunity Schools' (120) = Flexible alternative schools for at-risk students; 'ROC/ROP' (86) = Regional occupational center or program; 'Youth Authority Facilities' (43) = Schools within youth correctional facilities; 'Other County Or District Programs' (11) = Other county or district-run programs; 'High Schools In 1 School Dist. (Public)' (6) = High schools in single-school districts; 'State Special Schools' (3) = State-operated special schools
      - state (text): The state in which the school's physical location is situated.
        values: 'CA' (17,393) = California
      - statustype (text): The current operational status of the school (e.g., Active, Closed, Pending).
        values: 'Active' (11,708) = Currently operating; 'Closed' (4,518) = No longer operating; 'Merged' (1,448) = Combined into another school; 'Pending' (12) = Status not yet finalized
      - street (text): The full street name and number of the school's physical location.
      - streetabr (text): The abbreviated form of the street name or type for the school's physical address.
      - virtual (text): A code indicating whether the school operates as a fully virtual or partially virtual institution.
        values: 'N' (9,703) = Not virtual; in-person instruction; 'P' (1,046) = Partially virtual instruction; 'F' (69) = Fully virtual instruction
      - website (text): The official public web address of the school.
      - zip (text): The postal ZIP code of the school's physical location.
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
