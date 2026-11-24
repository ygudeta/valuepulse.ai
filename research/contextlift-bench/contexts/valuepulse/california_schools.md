semantic_models:
  - table_name: frpm
    name: "California School Meal Program Eligibility"
    type: Physical Table
    measures:
      - id: Percent (%) Eligible FRPM (Ages 5-17)
        expr: "AVG(\"Percent (%) Eligible FRPM (Ages 5-17)\")"
        synonyms: [FRPM rate (ages 5-17), free or reduced-price meal percentage, FRPM eligibility percent]
        desc: "Percentage of students aged 5-17 at the school who are eligi..."
      - id: FRPM Count (Ages 5-17)
        expr: "SUM(\"FRPM Count (Ages 5-17)\")"
        synonyms: [FRPM students (ages 5-17), free or reduced-price meal count, FRPM enrollment]
        desc: "Number of students aged 5-17 at the school who are eligible ..."
      - id: Percent (%) Eligible Free (Ages 5-17)
        expr: "AVG(\"Percent (%) Eligible Free (Ages 5-17)\")"
        synonyms: [free meal rate (ages 5-17), free meal eligibility percent, free-meal percentage]
        desc: "Percentage of students aged 5-17 at the school who are eligi..."
      - id: Free Meal Count (Ages 5-17)
        expr: "SUM(\"Free Meal Count (Ages 5-17)\")"
        synonyms: [free-meal students (ages 5-17), free meal eligible count, free lunch count]
        desc: "Number of students aged 5-17 at the school who are eligible ..."
      - id: Enrollment (Ages 5-17)
        expr: "SUM(\"Enrollment (Ages 5-17)\")"
        synonyms: [student count (ages 5-17), school enrollment, student headcount]
        desc: "Total number of students aged 5-17 enrolled at the school."
      - id: Percent (%) Eligible FRPM (K-12)
        expr: "AVG(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [FRPM rate (K-12), K-12 free or reduced-price meal percentage, K-12 FRPM eligibility percent]
        desc: "Percentage of students in grades K-12 at the school who are ..."
      - id: FRPM Count (K-12)
        expr: "SUM(\"FRPM Count (K-12)\")"
        synonyms: [K-12 FRPM students, K-12 free or reduced-price meal count, K-12 FRPM enrollment]
        desc: "Number of students in grades K-12 at the school who are elig..."
      - id: Percent (%) Eligible Free (K-12)
        expr: "AVG(\"Percent (%) Eligible Free (K-12)\")"
        synonyms: [K-12 free meal rate, K-12 free meal eligibility percent, K-12 free-meal percentage]
        desc: "Percentage of students in grades K-12 at the school who are ..."
      - id: Free Meal Count (K-12)
        expr: "SUM(\"Free Meal Count (K-12)\")"
        synonyms: [K-12 free-meal students, K-12 free meal eligible count, K-12 free lunch count]
        desc: "Number of students in grades K-12 at the school who are elig..."
      - id: Enrollment (K-12)
        expr: "SUM(\"Enrollment (K-12)\")"
        synonyms: [K-12 student count, K-12 school enrollment, K-12 headcount]
        desc: "Total number of students in grades K-12 enrolled at the scho..."
      - id: total_enrollment_k12
        expr: "SUM(\"Enrollment (K-12)\")"
        synonyms: [K-12 enrollment, student count K-12, total students K-12]
        desc: "Total number of K-12 students enrolled across the selected s..."
      - id: total_frpm_count_k12
        expr: "SUM(\"FRPM Count (K-12)\")"
        synonyms: [FRPM students K-12, meal-eligible students K-12, free or reduced meal count K-12]
        desc: "Total number of K-12 students eligible for free or reduced-p..."
      - id: total_free_meal_count_k12
        expr: "SUM(\"Free Meal Count (K-12)\")"
        synonyms: [free meal students K-12, free meal count K-12, free lunch students K-12]
        desc: "Total number of K-12 students eligible for free meals."
      - id: total_reduced_price_count_k12
        expr: "SUM(\"FRPM Count (K-12)\") - SUM(\"Free Meal Count (K-12)\")"
        synonyms: [reduced price students K-12, reduced lunch students K-12]
        desc: "Total K-12 students eligible for reduced-price meals, derive..."
      - id: frpm_eligibility_rate_k12
        expr: "SUM(\"FRPM Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [FRPM rate K-12, meal eligibility share K-12, percent FRPM K-12, economic need rate K-12]
        desc: "Share of K-12 students eligible for free or reduced-price me..."
      - id: free_meal_eligibility_rate_k12
        expr: "SUM(\"Free Meal Count (K-12)\") / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [free meal rate K-12, free lunch rate K-12, percent free K-12]
        desc: "Share of K-12 students eligible for free meals, computed as ..."
      - id: reduced_price_eligibility_rate_k12
        expr: "(SUM(\"FRPM Count (K-12)\") - SUM(\"Free Meal Count (K-12)\")) / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [reduced price rate K-12, reduced lunch rate K-12]
        desc: "Share of K-12 students eligible for reduced-price meals, com..."
      - id: avg_frpm_percent_k12
        expr: "AVG(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [average FRPM percent K-12, mean school FRPM rate]
        desc: "Simple average of the per-school FRPM eligibility percentage..."
      - id: avg_free_percent_k12
        expr: "AVG(\"Percent (%) Eligible Free (K-12)\")"
        synonyms: [average free meal percent K-12, mean school free meal rate]
        desc: "Simple average of the per-school free meal eligibility perce..."
      - id: max_frpm_percent_k12
        expr: "MAX(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [highest FRPM rate, peak FRPM percent]
        desc: "Highest per-school FRPM eligibility percentage among K-12 st..."
      - id: min_frpm_percent_k12
        expr: "MIN(\"Percent (%) Eligible FRPM (K-12)\")"
        synonyms: [lowest FRPM rate, minimum FRPM percent]
        desc: "Lowest per-school FRPM eligibility percentage among K-12 stu..."
      - id: total_enrollment_ages_5_17
        expr: "SUM(\"Enrollment (Ages 5-17)\")"
        synonyms: [enrollment ages 5-17, school-age enrollment]
        desc: "Total number of students aged 5-17 enrolled across the selec..."
      - id: total_frpm_count_ages_5_17
        expr: "SUM(\"FRPM Count (Ages 5-17)\")"
        synonyms: [FRPM students ages 5-17, school-age meal eligible students]
        desc: "Total number of students aged 5-17 eligible for free or redu..."
      - id: total_free_meal_count_ages_5_17
        expr: "SUM(\"Free Meal Count (Ages 5-17)\")"
        synonyms: [free meal students ages 5-17]
        desc: "Total number of students aged 5-17 eligible for free meals."
      - id: frpm_eligibility_rate_ages_5_17
        expr: "SUM(\"FRPM Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [FRPM rate ages 5-17, school-age meal eligibility rate]
        desc: "Share of students aged 5-17 eligible for free or reduced-pri..."
      - id: free_meal_eligibility_rate_ages_5_17
        expr: "SUM(\"Free Meal Count (Ages 5-17)\") / NULLIF(SUM(\"Enrollment (Ages 5-17)\"), 0)"
        synonyms: [free meal rate ages 5-17, free lunch rate ages 5-17]
        desc: "Share of students aged 5-17 eligible for free meals, compute..."
      - id: school_count
        expr: "COUNT(DISTINCT cdscode)"
        synonyms: [number of schools, school total]
        desc: "Number of distinct schools, identified by the 14-digit CDS c..."
      - id: district_count
        expr: "COUNT(DISTINCT \"District Code\")"
        synonyms: [number of districts, district total]
        desc: "Number of distinct school districts represented."
      - id: county_count
        expr: "COUNT(DISTINCT \"County Code\")"
        synonyms: [number of counties]
        desc: "Number of distinct California counties represented."
      - id: charter_school_count
        expr: "COUNT(DISTINCT CASE WHEN \"Charter School (Y/N)\" = 1 THEN cdscode END)"
        synonyms: [charter schools, number of charters]
        desc: "Number of distinct schools flagged as charter schools."
      - id: charter_enrollment_share_k12
        expr: "SUM(CASE WHEN \"Charter School (Y/N)\" = 1 THEN \"Enrollment (K-12)\" ELSE 0 END) / NULLIF(SUM(\"Enrollment (K-12)\"), 0)"
        synonyms: [charter share of enrollment, charter market share K-12]
        desc: "Share of total K-12 enrollment that is in charter schools."
      - id: avg_enrollment_per_school_k12
        expr: "SUM(\"Enrollment (K-12)\") / NULLIF(COUNT(DISTINCT cdscode), 0)"
        synonyms: [average school size, mean school enrollment]
        desc: "Average number of K-12 students per distinct school."
      - id: schools_high_need_count
        expr: "COUNT(DISTINCT CASE WHEN \"Percent (%) Eligible FRPM (K-12)\" > 75 THEN cdscode END)"
        synonyms: [high poverty schools, schools above 75% FRPM]
        desc: "Number of schools where more than 75% of K-12 students are e..."
    dimensions:
      - id: High Grade
        type: physical
        column: "High Grade"
        column_in_sql: "High Grade"
        synonyms: [highest grade, upper grade, grade span high]
        role: SliceKey
      - id: Low Grade
        type: physical
        column: "Low Grade"
        column_in_sql: "Low Grade"
        synonyms: [lowest grade, lower grade, grade span low]
        role: SliceKey
      - id: Charter Funding Type
        type: physical
        column: "Charter Funding Type"
        column_in_sql: "Charter Funding Type"
        synonyms: [charter funding category, charter funding model, charter funding classification]
        role: SliceKey
      - id: Charter School (Y/N)
        type: physical
        column: "Charter School (Y/N)"
        column_in_sql: "Charter School (Y/N)"
        synonyms: [charter flag, is charter, charter status]
        role: MeasureCandidate
      - id: NSLP Provision Status
        type: physical
        column: "NSLP Provision Status"
        column_in_sql: "NSLP Provision Status"
        synonyms: [NSLP status, school lunch provision status, Provision 2 status]
        role: SliceKey
      - id: Educational Option Type
        type: physical
        column: "Educational Option Type"
        column_in_sql: "Educational Option Type"
        synonyms: [education option, program type, instructional model]
        role: SliceKey
      - id: School Type
        type: physical
        column: "School Type"
        column_in_sql: "School Type"
        synonyms: [school category, school level, school classification]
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
        synonyms: [county, county of location, geographic county]
        role: SliceKey
      - id: County Code
        type: physical
        column: "County Code"
        column_in_sql: "County Code"
        synonyms: [county ID, county number, county FIPS-style code]
        role: SliceKey
      - id: academic_year
        type: derived
        logic: "\"Academic Year\""
        synonyms: [school year, year, reporting year]
        role: SliceKey
      - id: county_name
        type: derived
        logic: "\"County Name\""
        synonyms: [county, geography county]
        role: SliceKey
      - id: county_code
        type: derived
        logic: "\"County Code\""
        synonyms: [county id]
        role: SliceKey
      - id: district_name
        type: derived
        logic: "\"District Name\""
        synonyms: [district, school district]
        role: SliceKey
      - id: district_code
        type: derived
        logic: "\"District Code\""
        synonyms: [district id]
        role: MeasureCandidate
      - id: district_type
        type: derived
        logic: "\"District Type\""
        synonyms: [governance type, unified or elementary district]
        role: SliceKey
      - id: school_name
        type: derived
        logic: "\"School Name\""
        synonyms: [school, campus name]
        role: SliceKey
      - id: school_code
        type: derived
        logic: "\"School Code\""
        synonyms: [school id]
        role: SliceKey
      - id: cds_code
        type: derived
        logic: "cdscode"
        synonyms: [CDS code, school key, county-district-school code]
        role: SliceKey
      - id: school_type
        type: derived
        logic: "\"School Type\""
        synonyms: [school level, school category]
        role: SliceKey
      - id: educational_option_type
        type: derived
        logic: "\"Educational Option Type\""
        synonyms: [program type, education model, school program]
        role: SliceKey
      - id: nslp_provision_status
        type: derived
        logic: "\"NSLP Provision Status\""
        synonyms: [lunch program status, NSLP status, CEP provision status]
        role: SliceKey
      - id: charter_school_flag
        type: derived
        logic: "CASE WHEN \"Charter School (Y/N)\" = 1 THEN 'Charter' ELSE 'Non-Charter' END"
        synonyms: [is charter, charter status, school governance]
        role: SliceKey
      - id: charter_funding_type
        type: derived
        logic: "\"Charter Funding Type\""
        synonyms: [charter funding, funding model]
        role: SliceKey
      - id: charter_school_number
        type: derived
        logic: "\"Charter School Number\""
        synonyms: [charter id]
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
      - id: grade_span
        type: derived
        logic: "CONCAT(\"Low Grade\", '-', \"High Grade\")"
        synonyms: [grade range, grade levels]
        role: SliceKey
      - id: frpm_rate_band_k12
        type: derived
        logic: "CASE WHEN \"Percent (%) Eligible FRPM (K-12)\" < 25 THEN '0-24%' WHEN \"Percent (%) Eligible FRPM (K-12)\" < 50 THEN '25-49%' WHEN \"Percent (%) Eligible FRPM (K-12)\" < 75 THEN '50-74%' WHEN \"Percent (%) Eligible FRPM (K-12)\" < 100 THEN '75-99%' ELSE '100%' END"
        synonyms: [economic need band, poverty band, FRPM tier]
        role: SliceKey
      - id: need_level
        type: derived
        logic: "CASE WHEN \"Percent (%) Eligible FRPM (K-12)\" >= 75 THEN 'High Need' WHEN \"Percent (%) Eligible FRPM (K-12)\" >= 40 THEN 'Moderate Need' ELSE 'Low Need' END"
        synonyms: [need category, poverty level, equity tier]
        role: SliceKey
      - id: frpm_certification_status
        type: derived
        logic: "\"2013-14 CALPADS Fall 1 Certification Status\""
        synonyms: [CALPADS status, data certification code]
        role: MeasureCandidate
      - id: irc_flag
        type: derived
        logic: "\"irc\""
        synonyms: [reporting classification, IRC code]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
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
        synonyms: [high scorers count, 1500+ SAT achievers, students scoring 1500+]
        desc: "The number of students who achieved a combined SAT score of ..."
      - id: avgscrwrite
        expr: "AVG(avgscrwrite)"
        synonyms: [mean writing score, SAT writing average, writing section score]
        desc: "The average SAT Writing section score for test takers at the..."
      - id: avgscrmath
        expr: "AVG(avgscrmath)"
        synonyms: [mean math score, SAT math average, math section score]
        desc: "The average SAT Math section score for test takers at the re..."
      - id: avgscrread
        expr: "AVG(avgscrread)"
        synonyms: [mean reading score, SAT reading average, reading section score]
        desc: "The average SAT Reading section score for test takers at the..."
      - id: numtsttakr
        expr: "SUM(numtsttakr)"
        synonyms: [SAT examinee count, test taker count, number of SAT takers]
        desc: "The total number of students who took the SAT at the reporte..."
      - id: enroll12
        expr: "SUM(enroll12)"
        synonyms: [senior enrollment, twelfth grade enrollment, grade 12 headcount]
        desc: "The number of students enrolled in grade 12 at the reported ..."
      - id: total_sat_test_takers
        expr: "SUM(numtsttakr)"
        synonyms: [SAT takers, number of SAT test takers, test taker count, SAT participants]
        desc: "Total number of students who took the SAT across the selecte..."
      - id: total_grade12_enrollment
        expr: "SUM(enroll12)"
        synonyms: [senior enrollment, grade 12 students, 12th grade enrollment]
        desc: "Total number of students enrolled in grade 12 across the sel..."
      - id: total_students_scoring_1500_plus
        expr: "SUM(numge1500)"
        synonyms: [high scorers, students with 1500+ SAT, top SAT scorers count]
        desc: "Total number of students who achieved a combined SAT score o..."
      - id: sat_participation_rate
        expr: "SUM(numtsttakr) * 1.0 / NULLIF(SUM(enroll12), 0)"
        synonyms: [SAT participation, test participation rate, SAT take rate, SAT coverage rate]
        desc: "Share of grade 12 students who took the SAT, calculated as t..."
      - id: pct_test_takers_scoring_1500_plus
        expr: "SUM(numge1500) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [1500+ rate, high achievement rate, percent scoring 1500 or higher, SAT excellence rate]
        desc: "Share of SAT test takers who achieved a combined score of 15..."
      - id: weighted_avg_math_score
        expr: "SUM(avgscrmath * numtsttakr) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [average math score, math SAT average, SAT math mean]
        desc: "Average SAT Math score weighted by the number of test takers..."
      - id: weighted_avg_reading_score
        expr: "SUM(avgscrread * numtsttakr) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [average reading score, evidence-based reading average, SAT reading mean]
        desc: "Average SAT Reading score weighted by the number of test tak..."
      - id: weighted_avg_writing_score
        expr: "SUM(avgscrwrite * numtsttakr) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [average writing score, SAT writing mean, writing section average]
        desc: "Average SAT Writing score weighted by the number of test tak..."
      - id: weighted_avg_total_sat_score
        expr: "SUM((avgscrmath + avgscrread + avgscrwrite) * numtsttakr) * 1.0 / NULLIF(SUM(numtsttakr), 0)"
        synonyms: [average total SAT, composite SAT score, overall SAT average, combined SAT average]
        desc: "Combined average SAT score (Math + Reading + Writing) weight..."
    dimensions:
      - id: cname
        type: physical
        column: "cname"
        column_in_sql: "cname"
        synonyms: [county, county label, county region]
        role: SliceKey
      - id: dname
        type: physical
        column: "dname"
        column_in_sql: "dname"
        synonyms: [school district, district label, district name]
        role: SliceKey
      - id: sname
        type: physical
        column: "sname"
        column_in_sql: "sname"
        synonyms: [school, institution name, school label]
        role: SliceKey
      - id: rtype
        type: physical
        column: "rtype"
        column_in_sql: "rtype"
        synonyms: [record level, reporting level, aggregation level]
        role: SliceKey
      - id: county_name
        type: derived
        logic: "cname"
        synonyms: [county, county region, geographic county]
        role: SliceKey
      - id: district_name
        type: derived
        logic: "dname"
        synonyms: [school district, district, LEA name]
        role: SliceKey
      - id: school_name
        type: derived
        logic: "sname"
        synonyms: [school, campus name, institution name]
        role: SliceKey
      - id: record_type
        type: derived
        logic: "rtype"
        synonyms: [record level code, aggregation level code, reporting level]
        role: SliceKey
      - id: reporting_level
        type: derived
        logic: "CASE WHEN rtype = 'S' THEN 'School' WHEN rtype = 'D' THEN 'District' WHEN rtype = 'C' THEN 'County' ELSE 'Other' END"
        synonyms: [organization level, record level, aggregation level]
        role: SliceKey
      - id: school_code
        type: derived
        logic: "cds"
        synonyms: [CDS code, CDS identifier, school identifier, county district school code]
        role: SliceKey
      - id: sat_performance_band
        type: derived
        logic: "CASE WHEN numtsttakr = 0 THEN 'No Test Takers' WHEN (avgscrmath + avgscrread + avgscrwrite) >= 1500 THEN 'High (1500+)' WHEN (avgscrmath + avgscrread + avgscrwrite) >= 1200 THEN 'Mid (1200-1499)' ELSE 'Low (Below 1200)' END"
        synonyms: [score band, SAT achievement tier, performance tier, score category]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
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
        expr: "COUNT(*)"
        synonyms: [number of schools, total schools, school total]
        desc: "Total number of school directory records."
      - id: active_school_count
        expr: "COUNT(CASE WHEN LOWER(statustype) = 'active' THEN 1 END)"
        synonyms: [open schools, currently operating schools, active schools]
        desc: "Number of schools whose operational status is active."
      - id: closed_school_count
        expr: "COUNT(CASE WHEN LOWER(statustype) = 'closed' OR closeddate IS NOT NULL AND closeddate <> '' THEN 1 END)"
        synonyms: [closures, shuttered schools, ceased operations count]
        desc: "Number of schools whose operational status is closed or that..."
      - id: charter_school_count
        expr: "SUM(CASE WHEN charter = 1 THEN 1 ELSE 0 END)"
        synonyms: [charter schools, number of charters]
        desc: "Number of schools flagged as charter schools."
      - id: charter_school_share
        expr: "SUM(CASE WHEN charter = 1 THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [charter percentage, charter mix, percent charter]
        desc: "Share of schools that are charter schools, expressed as a fr..."
      - id: magnet_school_count
        expr: "SUM(CASE WHEN magnet = 1 THEN 1 ELSE 0 END)"
        synonyms: [magnet schools, number of magnets]
        desc: "Number of schools designated as magnet schools."
      - id: magnet_school_share
        expr: "SUM(CASE WHEN magnet = 1 THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [magnet percentage, percent magnet]
        desc: "Share of schools that are designated magnet schools, as a fr..."
      - id: distinct_district_count
        expr: "COUNT(DISTINCT district)"
        synonyms: [number of districts, district coverage, distinct districts]
        desc: "Number of distinct school districts represented in the schoo..."
      - id: distinct_county_count
        expr: "COUNT(DISTINCT county)"
        synonyms: [number of counties, county coverage]
        desc: "Number of distinct counties with at least one school."
      - id: distinct_city_count
        expr: "COUNT(DISTINCT city)"
        synonyms: [number of cities, city coverage, municipalities served]
        desc: "Number of distinct cities in which schools are physically lo..."
      - id: average_latitude
        expr: "AVG(latitude)"
        synonyms: [mean latitude, centroid latitude]
        desc: "Mean north-south coordinate of school locations, useful as a..."
      - id: average_longitude
        expr: "AVG(longitude)"
        synonyms: [mean longitude, centroid longitude]
        desc: "Mean east-west coordinate of school locations, useful as a g..."
      - id: virtual_school_count
        expr: "COUNT(CASE WHEN virtual IS NOT NULL AND TRIM(virtual) <> '' AND NOT UPPER(TRIM(virtual)) IN ('N', 'NO', 'NOT VIRTUAL') THEN 1 END)"
        synonyms: [online schools, virtual schools, distance learning schools]
        desc: "Number of schools that operate as fully or partially virtual..."
      - id: distinct_school_type_count
        expr: "COUNT(DISTINCT eilname)"
        synonyms: [instructional levels, level coverage]
        desc: "Number of distinct instructional levels (elementary, middle,..."
    dimensions:
      - id: magnet
        type: physical
        column: "magnet"
        column_in_sql: "magnet"
        synonyms: [magnet status, magnet flag, magnet program indicator]
        role: MeasureCandidate
      - id: virtual
        type: physical
        column: "virtual"
        column_in_sql: "virtual"
        synonyms: [virtual school flag, online school status, distance learning indicator]
        role: SliceKey
      - id: gsserved
        type: physical
        column: "gsserved"
        column_in_sql: "gsserved"
        synonyms: [grade span served, enrolled grade range, served grades]
        role: SliceKey
      - id: gsoffered
        type: physical
        column: "gsoffered"
        column_in_sql: "gsoffered"
        synonyms: [grade span offered, offered grade range, grade levels offered]
        role: SliceKey
      - id: eilname
        type: physical
        column: "eilname"
        column_in_sql: "eilname"
        synonyms: [school level, instructional level, education level]
        role: SliceKey
      - id: eilcode
        type: physical
        column: "eilcode"
        column_in_sql: "eilcode"
        synonyms: [school level code, instructional level code, EIL code]
        role: SliceKey
      - id: edopsname
        type: physical
        column: "edopsname"
        column_in_sql: "edopsname"
        synonyms: [education option, program option name, school program type]
        role: SliceKey
      - id: edopscode
        type: physical
        column: "edopscode"
        column_in_sql: "edopscode"
        synonyms: [education option code, program option code, EdOps code]
        role: SliceKey
      - id: soctype
        type: physical
        column: "soctype"
        column_in_sql: "soctype"
        synonyms: [school type, school ownership category, operator type]
        role: SliceKey
      - id: soc
        type: physical
        column: "soc"
        column_in_sql: "soc"
        synonyms: [school type code, ownership code, SOC code]
        role: SliceKey
      - id: doctype
        type: physical
        column: "doctype"
        column_in_sql: "doctype"
        synonyms: [district type, district ownership category, governing district type]
        role: SliceKey
      - id: doc
        type: physical
        column: "doc"
        column_in_sql: "doc"
        synonyms: [district type code, DOC code, district ownership code]
        role: SliceKey
      - id: fundingtype
        type: physical
        column: "fundingtype"
        column_in_sql: "fundingtype"
        synonyms: [funding category, funding model, funding classification]
        role: SliceKey
      - id: charter
        type: physical
        column: "charter"
        column_in_sql: "charter"
        synonyms: [charter flag, charter status, is charter]
        role: MeasureCandidate
      - id: state
        type: physical
        column: "state"
        column_in_sql: "state"
        synonyms: [state name, physical state, location state]
        role: SliceKey
      - id: zip
        type: physical
        column: "zip"
        column_in_sql: "zip"
        synonyms: [postal code, zip, physical zip code]
        role: SliceKey
      - id: city
        type: physical
        column: "city"
        column_in_sql: "city"
        synonyms: [municipality, town, school city]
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
        synonyms: [district, local education agency, school district]
        role: SliceKey
      - id: county
        type: physical
        column: "county"
        column_in_sql: "county"
        synonyms: [county, county of location, county jurisdiction]
        role: SliceKey
      - id: statustype
        type: physical
        column: "statustype"
        column_in_sql: "statustype"
        synonyms: [school status, operational status, active status]
        role: SliceKey
      - id: zip_code
        type: derived
        logic: "zip"
        synonyms: [postal code, zip]
        role: SliceKey
      - id: school_name
        type: derived
        logic: "school"
        synonyms: [school, institution name]
        role: SliceKey
      - id: instructional_level
        type: derived
        logic: "eilname"
        synonyms: [school level, education level, grade band]
        role: SliceKey
      - id: instructional_level_code
        type: derived
        logic: "eilcode"
        synonyms: [level code, EIL code]
        role: SliceKey
      - id: grade_span_offered
        type: derived
        logic: "gsoffered"
        synonyms: [offered grades, authorized grades]
        role: SliceKey
      - id: grade_span_served
        type: derived
        logic: "gsserved"
        synonyms: [enrolled grades, served grades]
        role: SliceKey
      - id: education_program_option
        type: derived
        logic: "edopsname"
        synonyms: [program type, education option, ed ops]
        role: SliceKey
      - id: education_program_option_code
        type: derived
        logic: "edopscode"
        synonyms: [ed ops code]
        role: SliceKey
      - id: ownership_type
        type: derived
        logic: "soctype"
        synonyms: [school ownership, operator type, SOC type]
        role: SliceKey
      - id: ownership_type_code
        type: derived
        logic: "soc"
        synonyms: [SOC code]
        role: SliceKey
      - id: district_type
        type: derived
        logic: "doctype"
        synonyms: [district category, governing district type]
        role: SliceKey
      - id: district_type_code
        type: derived
        logic: "doc"
        synonyms: [DOC code]
        role: SliceKey
      - id: funding_type
        type: derived
        logic: "fundingtype"
        synonyms: [funding category, funding model]
        role: SliceKey
      - id: charter_status
        type: derived
        logic: "CASE WHEN charter = 1 THEN 'Charter' ELSE 'Non-Charter' END"
        synonyms: [charter flag, charter or traditional, school type]
        role: SliceKey
      - id: magnet_status
        type: derived
        logic: "CASE WHEN magnet = 1 THEN 'Magnet' ELSE 'Non-Magnet' END"
        synonyms: [magnet flag, magnet school indicator]
        role: SliceKey
      - id: virtual_status
        type: derived
        logic: "CASE WHEN virtual IS NOT NULL AND TRIM(virtual) <> '' AND NOT UPPER(TRIM(virtual)) IN ('N', 'NO', 'NOT VIRTUAL') THEN 'Virtual' ELSE 'In-Person' END"
        synonyms: [online status, delivery mode, learning modality]
        role: SliceKey
      - id: operating_status
        type: derived
        logic: "statustype"
        synonyms: [school status, status type, workflow stage]
        role: SliceKey
      - id: operating_status_group
        type: derived
        logic: "CASE WHEN LOWER(statustype) = 'closed' OR (closeddate IS NOT NULL AND TRIM(closeddate) <> '') THEN 'Closed' WHEN LOWER(statustype) = 'active' THEN 'Open' ELSE 'Other' END"
        synonyms: [open or closed, status category]
        role: SliceKey
      - id: charter_number
        type: derived
        logic: "charternum"
        synonyms: [charter ID, authorizer number]
        role: SliceKey
      - id: cds_code
        type: derived
        logic: "cdscode"
        synonyms: [school code, CDE code]
        role: SliceKey
      - id: county_code
        type: derived
        logic: "SUBSTRING(cdscode, 1, 2)"
        synonyms: [county ID]
        role: SliceKey
      - id: nces_school_id
        type: derived
        logic: "ncesschool"
        synonyms: [NCES school code]
        role: SliceKey
      - id: nces_district_id
        type: derived
        logic: "ncesdist"
        synonyms: [NCES district code]
        role: SliceKey
      - id: school_website
        type: derived
        logic: "website"
        synonyms: [web address, URL]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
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
