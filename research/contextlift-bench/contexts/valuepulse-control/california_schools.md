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
      - 2013-14 CALPADS Fall 1 Certification Status (bigint)
      - Academic Year (text)
      - cdscode (text)
      - Charter Funding Type (text)
      - Charter School (Y/N) (bigint)
      - Charter School Number (text)
      - County Code (text)
      - County Name (text)
      - District Code (bigint)
      - District Name (text)
      - District Type (text)
      - Educational Option Type (text)
      - Enrollment (Ages 5-17) (double precision)
      - Enrollment (K-12) (double precision)
      - Free Meal Count (Ages 5-17) (double precision)
      - Free Meal Count (K-12) (double precision)
      - FRPM Count (Ages 5-17) (double precision)
      - FRPM Count (K-12) (double precision)
      - High Grade (text)
      - irc (bigint)
      - Low Grade (text)
      - NSLP Provision Status (text)
      - Percent (%) Eligible Free (Ages 5-17) (double precision)
      - Percent (%) Eligible Free (K-12) (double precision)
      - Percent (%) Eligible FRPM (Ages 5-17) (double precision)
      - Percent (%) Eligible FRPM (K-12) (double precision)
      - School Code (text)
      - School Name (text)
      - School Type (text)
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
      - avgscrmath (bigint)
      - avgscrread (bigint)
      - avgscrwrite (bigint)
      - cds (text)
      - cname (text)
      - dname (text)
      - enroll12 (bigint)
      - numge1500 (bigint)
      - numtsttakr (bigint)
      - rtype (text)
      - sname (text)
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
      - admemail1 (text)
      - admemail2 (text)
      - admemail3 (text)
      - admfname1 (text)
      - admfname2 (text)
      - admfname3 (text)
      - admlname1 (text)
      - admlname2 (text)
      - admlname3 (text)
      - cdscode (text)
      - charter (bigint)
      - charternum (text)
      - city (text)
      - closeddate (text)
      - county (text)
      - district (text)
      - doc (text)
      - doctype (text)
      - edopscode (text)
      - edopsname (text)
      - eilcode (text)
      - eilname (text)
      - ext (text)
      - fundingtype (text)
      - gsoffered (text)
      - gsserved (text)
      - lastupdate (text)
      - latitude (double precision)
      - longitude (double precision)
      - magnet (bigint)
      - mailcity (text)
      - mailstate (text)
      - mailstrabr (text)
      - mailstreet (text)
      - mailzip (text)
      - ncesdist (text)
      - ncesschool (text)
      - opendate (text)
      - phone (text)
      - school (text)
      - soc (text)
      - soctype (text)
      - state (text)
      - statustype (text)
      - street (text)
      - streetabr (text)
      - virtual (text)
      - website (text)
      - zip (text)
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
