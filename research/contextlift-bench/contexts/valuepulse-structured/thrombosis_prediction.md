semantic_models:
  - table_name: Examination
    name: "Patient Clinical Examination Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - aCL IgA (bigint) · anticardiolipin IgA antibody level
        observed: 806 rows, 0% empty, 52 distinct
      - aCL IgG (double precision) · anticardiolipin IgG antibody level
        observed: 806 rows, 0% empty, 115 distinct
      - aCL IgM (double precision) · anticardiolipin IgM antibody level
        observed: 806 rows, 0% empty, 140 distinct
      - ana (bigint) · antinuclear antibody level
        observed: 806 rows, 4.7% empty, 8 distinct
        rule: About 5% empty; 8 distinct integer values.
      - ANA Pattern (text) · antinuclear antibody staining pattern
        observed: 806 rows, 32.4% empty, 15 distinct
        rule: About 32% empty; empty likely means no pattern was recorded rather than a negative result.
      - diagnosis (text) · assigned clinical diagnosis
        observed: 806 rows, 41.1% empty, 181 distinct
        rule: About 41% empty; 181 distinct free-text values, so group with care.
      - Examination Date (text) · examination and test date
        observed: 806 rows, 1.2% empty, 475 distinct
        rule: Stored as text; about 1% empty, so parse as a date before ordering or filtering by time.
      - id (bigint) · patient identifier linking records
        observed: 806 rows, 4.5% empty, 763 distinct, range 14872 .. 9334040
        rule: About 4.5% empty and 763 distinct values across 806 rows, so one patient can have multiple examination rows.
        points to: many rows here → one patient row (join patient.id)
      - kct (text) · kaolin clotting time test result
        observed: 806 rows, 81.9% empty, 2 distinct
        rule: Two distinct text values; about 82% empty, so most rows lack this test result.
      - lac (text) · lupus anticoagulant test result
        observed: 806 rows, 72.5% empty, 2 distinct
        rule: Two distinct text values; about 72% empty, so filter on non-null rows before comparing outcomes.
      - rvvt (text) · Russell's viper venom time result
        observed: 806 rows, 81.9% empty, 2 distinct
        rule: Two distinct text values; about 82% empty, so most rows lack this test result.
      - symptoms (text) · reported clinical symptoms description
        observed: 806 rows, 90.1% empty, 39 distinct
        rule: Free text; about 90% of rows are empty, so empty means no symptoms recorded.
      - thrombosis (bigint) · coded thrombosis severity level
        observed: 806 rows, 0% empty, 4 distinct
        rule: Coded integer with 4 distinct levels; no documented scale direction, so treat as categorical unless otherwise confirmed.
    joins:
      - target_table: Patient
        condition: "LEFT JOIN patient ON examination.id = patient.id"
        cardinality: many_to_one
    measures:
      - id: aCL IgA
        expr: "AVG(\"aCL IgA\")"
        synonyms: [anticardiolipin IgA, IgA anticardiolipin level, aCL IgA titer]
        desc: "The measured level of anticardiolipin IgA antibodies in the patient's blood sample."
      - id: ana
        expr: "AVG(ana)"
        synonyms: [antinuclear antibody level, ANA titer, ANA value]
        desc: "The measured level of antinuclear antibodies in the patient's blood sample."
      - id: aCL IgM
        expr: "AVG(\"aCL IgM\")"
        synonyms: [anticardiolipin IgM, IgM anticardiolipin level, aCL IgM titer]
        desc: "The measured level of anticardiolipin IgM antibodies in the patient's blood sample."
      - id: aCL IgG
        expr: "AVG(\"aCL IgG\")"
        synonyms: [anticardiolipin IgG, IgG anticardiolipin level, aCL IgG titer]
        desc: "The measured level of anticardiolipin IgG antibodies in the patient's blood sample."
      - id: total_examinations
        expr: "COUNT(*)"
        synonyms: [examination count, number of examinations, exam volume, record count]
        desc: "Count of examination records in the table, one row per examination event."
      - id: distinct_patients
        expr: "COUNT(DISTINCT id)"
        synonyms: [unique patients, patient count, number of patients]
        desc: "Count of unique patient identifiers (id) with at least one examination record."
      - id: avg_acl_iga
        expr: "AVG(\"aCL IgA\")"
        synonyms: [mean aCL IgA, average anticardiolipin IgA, avg IgA level]
        desc: "Average measured level of anticardiolipin IgA antibodies across examinations."
      - id: avg_acl_igm
        expr: "AVG(\"aCL IgM\")"
        synonyms: [mean aCL IgM, average anticardiolipin IgM, avg IgM level]
        desc: "Average measured level of anticardiolipin IgM antibodies across examinations."
      - id: avg_acl_igg
        expr: "AVG(\"aCL IgG\")"
        synonyms: [mean aCL IgG, average anticardiolipin IgG, avg IgG level]
        desc: "Average measured level of anticardiolipin IgG antibodies across examinations."
      - id: avg_ana_level
        expr: "AVG(ana)"
        synonyms: [mean ANA, average antinuclear antibody level, avg ANA]
        desc: "Average measured level of antinuclear antibodies across examinations with a recorded value."
      - id: max_acl_igg
        expr: "MAX(\"aCL IgG\")"
        synonyms: [peak aCL IgG, highest aCL IgG, max IgG level]
        desc: "Highest measured anticardiolipin IgG level recorded in the selected examinations."
  - table_name: Laboratory
    name: "Patient Laboratory Test Results"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alb (double precision) · Serum albumin concentration [unit: g/dL]
        observed: 13,908 rows, 20.4% empty, 39 distinct, unit g/dL
      - alp (bigint) · Alkaline phosphatase activity [unit: U/L]
        observed: 13,908 rows, 19.8% empty, 532 distinct, unit U/L
      - aptt (bigint) · Activated partial thromboplastin time [unit: seconds]
        observed: 13,908 rows, 99.6% empty, 27 distinct, unit seconds
        rule: About 99.6% empty; very sparse coverage.
      - c3 (bigint) · Serum complement C3 level [unit: mg/dL]
        observed: 13,908 rows, 60.7% empty, 151 distinct, unit mg/dL
        rule: About 61% empty; blanks mean not measured, not zero.
      - c4 (bigint) · Serum complement C4 level [unit: mg/dL]
        observed: 13,908 rows, 60.7% empty, 62 distinct, unit mg/dL
        rule: About 61% empty; blanks mean not measured, not zero.
      - centromea (text) · Anti-centromere antibody result
        observed: 13,908 rows, 99.9% empty, 2 distinct
        rule: Mostly empty; only two distinct categorical values.
      - cpk (bigint) · Creatine phosphokinase level [unit: U/L]
        observed: 13,908 rows, 63.9% empty, 463 distinct, unit U/L
        rule: About 64% empty; blanks mean not measured, not zero.
      - cre (double precision) · Serum creatinine concentration [unit: mg/dL]
        observed: 13,908 rows, 19.1% empty, 65 distinct, unit mg/dL
      - crp (text) · C-reactive protein level [unit: mg/dL]
        observed: 13,908 rows, 17.6% empty, 211 distinct, unit mg/dL
        rule: Stored as text; cast to numeric before numeric comparisons.
      - date (text) · Lab test date
        observed: 13,908 rows, 0% empty, 3,723 distinct
        rule: Stored as text; parse as dates before ordering or date filtering.
      - dna (text) · DNA antibody test result
        observed: 13,908 rows, 99.5% empty, 66 distinct
        rule: Mostly empty; values are categorical text, not numeric.
      - DNA-II (bigint) · DNA-II immunology test result
        observed: 13,908 rows, 100% empty, 0 distinct
        rule: All values are empty (0 distinct), so the column has no usable data.
      - fg (double precision) · Fibrinogen concentration [unit: mg/dL]
        observed: 13,908 rows, 96.7% empty, 279 distinct, unit mg/dL
        rule: About 97% empty; blanks mean not measured, not zero.
      - glu (bigint) · Blood glucose concentration [unit: mg/dL]
        observed: 13,908 rows, 87.7% empty, 208 distinct, unit mg/dL
        rule: About 88% empty; blanks mean not measured, not zero.
      - got (bigint) · Aspartate aminotransferase activity [unit: U/L]
        observed: 13,908 rows, 18.9% empty, 218 distinct, unit U/L
      - gpt (bigint) · Alanine aminotransferase activity [unit: U/L]
        observed: 13,908 rows, 18.9% empty, 302 distinct, unit U/L
      - hct (double precision) · Hematocrit percentage [unit: %]
        observed: 13,908 rows, 13.1% empty, 363 distinct, unit %
      - hgb (double precision) · Hemoglobin concentration [unit: g/dL]
        observed: 13,908 rows, 13.1% empty, 138 distinct, unit g/dL
      - id (bigint) · Patient record identifier
        observed: 13,908 rows, 0% empty, 302 distinct
        rule: Only 302 distinct values across all rows, so it repeats and appears to identify patients, not single tests.
        points to: many rows here → one patient row (join patient.id)
      - iga (bigint) · Immunoglobulin A serum level [unit: mg/dL]
        observed: 13,908 rows, 80.7% empty, 682 distinct, unit mg/dL
        rule: About 81% empty; blanks mean not measured, not zero.
      - igg (bigint) · Immunoglobulin G serum level [unit: mg/dL]
        observed: 13,908 rows, 80.7% empty, 1,516 distinct, unit mg/dL
        rule: About 81% empty; blanks mean not measured, not zero.
      - igm (bigint) · Immunoglobulin M serum level [unit: mg/dL]
        observed: 13,908 rows, 80.7% empty, 487 distinct, unit mg/dL
        rule: About 81% empty; blanks mean not measured, not zero.
      - ldh (bigint) · Lactate dehydrogenase activity [unit: U/L]
        observed: 13,908 rows, 18.7% empty, 917 distinct, unit U/L
      - pic (bigint) · Plasmin-inhibitor complex result
        observed: 13,908 rows, 99.5% empty, 63 distinct
        rule: About 99.5% empty; very sparse coverage.
      - plt (bigint) · Platelet count [unit: 10^9/L]
        observed: 13,908 rows, 18.8% empty, 657 distinct, unit 10^9/L
      - pt (double precision) · Prothrombin time in seconds [unit: seconds]
        observed: 13,908 rows, 95.5% empty, 104 distinct, unit seconds
        rule: About 96% empty; blanks mean not measured, not zero.
      - ra (text) · RA-related immunology test result
        observed: 13,908 rows, 79.5% empty, 5 distinct
        rule: About 80% empty; categorical text values.
      - rbc (double precision) · Red blood cell count [unit: 10^12/L]
        observed: 13,908 rows, 13.1% empty, 56 distinct, unit 10^12/L
      - rf (text) · Rheumatoid factor test result [unit: IU/mL]
        observed: 13,908 rows, 76% empty, 903 distinct, unit IU/mL
        rule: Stored as text; cast to numeric before numeric comparisons.
      - rnp (text) · Anti-RNP antibody test result
        observed: 13,908 rows, 99% empty, 8 distinct
        rule: Mostly empty; categorical text values.
      - sc170 (text) · Scl-70 antibody test result
        observed: 13,908 rows, 99.8% empty, 5 distinct
        rule: Mostly empty; categorical text values.
      - sm (text) · Anti-Smith antibody test result
        observed: 13,908 rows, 99.1% empty, 5 distinct
        rule: Mostly empty; categorical text values.
      - ssa (text) · Anti-SSA (Ro) antibody result
        observed: 13,908 rows, 99.3% empty, 7 distinct
        rule: Mostly empty; categorical text values.
      - ssb (text) · Anti-SSB (Ro) antibody result
        observed: 13,908 rows, 99.3% empty, 6 distinct
        rule: Mostly empty; categorical text values.
      - T-BIL (double precision) · Total bilirubin concentration [unit: mg/dL]
        observed: 13,908 rows, 30.8% empty, 40 distinct, unit mg/dL
      - T-CHO (bigint) · Total cholesterol concentration [unit: mg/dL]
        observed: 13,908 rows, 23.3% empty, 325 distinct, unit mg/dL
      - tat (bigint) · TAT coagulation test result
        observed: 13,908 rows, 99% empty, 82 distinct
        rule: About 99% empty; very sparse coverage.
      - tat2 (bigint) · TAT2 coagulation test result
        observed: 13,908 rows, 99.1% empty, 60 distinct
        rule: About 99% empty; very sparse coverage.
      - tg (bigint) · Triglyceride concentration [unit: mg/dL]
        observed: 13,908 rows, 53.7% empty, 392 distinct, unit mg/dL
        rule: About 54% empty; blanks mean not measured, not zero.
      - tp (double precision) · Total serum protein concentration [unit: g/dL]
        observed: 13,908 rows, 20.1% empty, 62 distinct, unit g/dL
      - U-PRO (text) · Urine protein test result [unit: mg/dL]
        observed: 13,908 rows, 30.5% empty, 16 distinct, unit mg/dL
        rule: Stored as text; values are categorical, not numeric.
      - ua (double precision) · Serum uric acid concentration [unit: mg/dL]
        observed: 13,908 rows, 20.2% empty, 132 distinct, unit mg/dL
      - un (bigint) · Blood urea nitrogen level [unit: mg/dL]
        observed: 13,908 rows, 19.2% empty, 108 distinct, unit mg/dL
      - wbc (double precision) · White blood cell count [unit: 10^9/L]
        observed: 13,908 rows, 13.1% empty, 217 distinct, unit 10^9/L
    joins:
      - target_table: Patient
        condition: "LEFT JOIN patient ON laboratory.id = patient.id"
        cardinality: many_to_one
    measures:
      - id: DNA-II
        expr: "AVG(\"DNA-II\")"
        synonyms: [DNA-II test result, anti-DNA antibody level, DNA-II value]
        desc: "Numeric result of the DNA-II immunology test, used to assess autoimmune antibody activity."
      - id: c4
        expr: "AVG(c4)"
        synonyms: [C4 level, complement component 4, C4 concentration]
        desc: "Measured serum level of complement component C4, an indicator of immune system activity."
      - id: c3
        expr: "AVG(c3)"
        synonyms: [C3 level, complement component 3, C3 concentration]
        desc: "Measured serum level of complement component C3, an indicator of immune system activity."
      - id: igm
        expr: "AVG(igm)"
        synonyms: [IgM level, immunoglobulin M, IgM concentration]
        desc: "Measured serum level of immunoglobulin M, the first antibody class produced in an immune response."
      - id: iga
        expr: "AVG(iga)"
        synonyms: [IgA level, immunoglobulin A, IgA concentration]
        desc: "Measured serum level of immunoglobulin A, an antibody class associated with mucosal immunity."
      - id: igg
        expr: "AVG(igg)"
        synonyms: [IgG level, immunoglobulin G, IgG concentration]
        desc: "Measured serum level of immunoglobulin G, the most abundant circulating antibody class."
      - id: tat2
        expr: "AVG(tat2)"
        synonyms: [TAT2 level, TAT2 result, TAT2 value]
        desc: "Numeric result of the TAT2 coagulation-related laboratory test."
      - id: tat
        expr: "AVG(tat)"
        synonyms: [TAT level, TAT result, TAT value]
        desc: "Numeric result of the TAT coagulation-related laboratory test."
      - id: pic
        expr: "AVG(pic)"
        synonyms: [plasmin-inhibitor complex, PIC value, fibrinolysis marker]
        desc: "Numeric result of the plasmin-inhibitor complex (PIC) test, an indicator of fibrinolytic activity."
      - id: fg
        expr: "AVG(fg)"
        synonyms: [fibrinogen level, FIB, clotting factor I]
        desc: "Measured concentration of fibrinogen, a plasma protein essential for blood clot formation."
      - id: aptt
        expr: "AVG(aptt)"
        synonyms: [APTT, aPTT, partial thromboplastin time]
        desc: "Time in seconds for blood to clot in a test measuring the intrinsic and common coagulation pathways."
      - id: pt
        expr: "AVG(pt)"
        synonyms: [PT, clotting time, prothrombin test]
        desc: "Time in seconds for blood to clot in a test measuring the extrinsic and common coagulation pathways."
      - id: plt
        expr: "AVG(plt)"
        synonyms: [PLT, platelets, thrombocyte count]
        desc: "Number of platelets per unit volume of blood, used to assess clotting capacity."
      - id: hct
        expr: "AVG(hct)"
        synonyms: [HCT, packed cell volume, PCV]
        desc: "Percentage of blood volume occupied by red blood cells."
      - id: hgb
        expr: "AVG(hgb)"
        synonyms: [HGB, Hb, hemoglobin concentration]
        desc: "Concentration of hemoglobin, the oxygen-carrying protein in red blood cells."
      - id: rbc
        expr: "AVG(rbc)"
        synonyms: [RBC, erythrocyte count, red cell count]
        desc: "Number of red blood cells per unit volume of blood."
      - id: wbc
        expr: "AVG(wbc)"
        synonyms: [WBC, leukocyte count, white cell count]
        desc: "Number of white blood cells per unit volume of blood, an indicator of immune status."
      - id: glu
        expr: "AVG(glu)"
        synonyms: [blood glucose, GLU, fasting glucose]
        desc: "Measured blood glucose concentration, used to assess glycemic status."
      - id: cpk
        expr: "AVG(cpk)"
        synonyms: [CPK, creatine kinase, CK]
        desc: "Measured concentration of creatine phosphokinase, an enzyme indicating muscle or cardiac tissue damage."
      - id: tg
        expr: "AVG(tg)"
        synonyms: [TG, triglyceride level, serum triglycerides]
        desc: "Measured blood concentration of triglycerides, a lipid used to assess cardiovascular risk."
      - id: T-CHO
        expr: "AVG(\"T-CHO\")"
        synonyms: [TC, total cholesterol level, CHOL]
        desc: "Measured total cholesterol concentration in blood, used to assess cardiovascular risk."
      - id: T-BIL
        expr: "AVG(\"T-BIL\")"
        synonyms: [TBIL, total bilirubin level, bilirubin]
        desc: "Measured total bilirubin concentration in blood, used to evaluate liver and red blood cell function."
      - id: cre
        expr: "AVG(cre)"
        synonyms: [CRE, serum creatinine, Cr]
        desc: "Measured serum creatinine concentration, used to assess kidney filtration function."
      - id: un
        expr: "AVG(un)"
        synonyms: [BUN, blood urea nitrogen, urea level]
        desc: "Measured blood urea nitrogen level, used to assess kidney function and protein metabolism."
      - id: ua
        expr: "AVG(ua)"
        synonyms: [UA, serum urate, urate level]
        desc: "Measured serum uric acid concentration, used to assess purine metabolism and gout risk."
      - id: alb
        expr: "AVG(alb)"
        synonyms: [ALB, serum albumin, albumin level]
        desc: "Measured serum albumin concentration, reflecting liver synthetic function and nutritional status."
      - id: tp
        expr: "AVG(tp)"
        synonyms: [TP, serum total protein, total protein level]
        desc: "Measured total serum protein concentration, including albumin and globulins."
      - id: alp
        expr: "AVG(alp)"
        synonyms: [ALP, ALKP, alkaline phosphatase level]
        desc: "Measured alkaline phosphatase enzyme activity, used to evaluate liver and bone disorders."
      - id: ldh
        expr: "AVG(ldh)"
        synonyms: [LDH, lactic dehydrogenase, LD]
        desc: "Measured lactate dehydrogenase enzyme activity, a general marker of tissue damage."
      - id: gpt
        expr: "AVG(gpt)"
        synonyms: [ALT, GPT, alanine transaminase]
        desc: "Measured alanine aminotransferase enzyme activity, a primary marker of liver cell injury."
      - id: got
        expr: "AVG(got)"
        synonyms: [AST, GOT, aspartate transaminase]
        desc: "Measured aspartate aminotransferase enzyme activity, a marker of liver and muscle tissue injury."
      - id: lab_test_count
        expr: "COUNT(*)"
        synonyms: [number of tests, test records, lab record count]
        desc: "Total number of laboratory test records."
      - id: distinct_record_ids
        expr: "COUNT(DISTINCT id)"
        synonyms: [distinct IDs, unique IDs, distinct patients (if id is patient key)]
        desc: "Number of distinct values in the id column. The id is documented as a per-record key, but only 302 distinct values appear across 13,908 rows, so it may represent a patient-level identifier. Confirm be..."
      - id: avg_c4
        expr: "AVG(c4)"
        synonyms: [mean C4, average complement C4, C4 complement level]
        desc: "Average serum complement C4 level in mg/dL."
      - id: avg_c3
        expr: "AVG(c3)"
        synonyms: [mean C3, average complement C3, C3 complement level]
        desc: "Average serum complement C3 level in mg/dL."
      - id: avg_igm
        expr: "AVG(igm)"
        synonyms: [mean IgM, average immunoglobulin M]
        desc: "Average serum immunoglobulin M level in mg/dL."
      - id: avg_iga
        expr: "AVG(iga)"
        synonyms: [mean IgA, average immunoglobulin A]
        desc: "Average serum immunoglobulin A level in mg/dL."
      - id: avg_igg
        expr: "AVG(igg)"
        synonyms: [mean IgG, average immunoglobulin G]
        desc: "Average serum immunoglobulin G level in mg/dL."
      - id: avg_tat2
        expr: "AVG(tat2)"
        synonyms: [mean TAT2, average TAT2 result]
        desc: "Average result of the TAT2 coagulation-related test."
      - id: avg_tat
        expr: "AVG(tat)"
        synonyms: [mean TAT, average thrombin-antithrombin result]
        desc: "Average result of the TAT coagulation-related test."
      - id: avg_pic
        expr: "AVG(pic)"
        synonyms: [mean PIC, average fibrinolysis marker]
        desc: "Average plasmin-inhibitor complex (PIC) result, an indicator of fibrinolytic activity."
      - id: avg_fibrinogen
        expr: "AVG(fg)"
        synonyms: [mean fibrinogen, average FG]
        desc: "Average fibrinogen concentration in mg/dL."
      - id: avg_aptt
        expr: "AVG(aptt)"
        synonyms: [mean APTT, average clotting time (intrinsic pathway)]
        desc: "Average activated partial thromboplastin time in seconds."
      - id: avg_pt
        expr: "AVG(pt)"
        synonyms: [mean PT, average clotting time (extrinsic pathway)]
        desc: "Average prothrombin time in seconds."
      - id: avg_platelets
        expr: "AVG(plt)"
        synonyms: [mean platelets, average PLT]
        desc: "Average platelet count in 10^9/L."
      - id: avg_hematocrit
        expr: "AVG(hct)"
        synonyms: [mean hematocrit, average HCT, average packed cell volume]
        desc: "Average hematocrit, the percentage of blood volume occupied by red blood cells."
      - id: avg_hemoglobin
        expr: "AVG(hgb)"
        synonyms: [mean hemoglobin, average HGB]
        desc: "Average hemoglobin concentration in g/dL."
      - id: avg_rbc
        expr: "AVG(rbc)"
        synonyms: [mean RBC, average red cell count]
        desc: "Average red blood cell count in 10^12/L."
      - id: avg_wbc
        expr: "AVG(wbc)"
        synonyms: [mean WBC, average white cell count]
        desc: "Average white blood cell count in 10^9/L."
      - id: avg_glucose
        expr: "AVG(glu)"
        synonyms: [mean glucose, average blood sugar]
        desc: "Average blood glucose concentration in mg/dL."
      - id: avg_cpk
        expr: "AVG(cpk)"
        synonyms: [mean CPK, average CK, average creatine kinase]
        desc: "Average creatine phosphokinase (CPK) level in U/L."
      - id: avg_triglycerides
        expr: "AVG(tg)"
        synonyms: [mean triglycerides, average TG]
        desc: "Average blood triglyceride concentration in mg/dL."
      - id: avg_total_cholesterol
        expr: "AVG(\"T-CHO\")"
        synonyms: [mean total cholesterol, average TC]
        desc: "Average total cholesterol concentration in mg/dL."
      - id: avg_total_bilirubin
        expr: "AVG(\"T-BIL\")"
        synonyms: [mean total bilirubin, average TBIL]
        desc: "Average total bilirubin concentration in mg/dL."
      - id: avg_creatinine
        expr: "AVG(cre)"
        synonyms: [mean creatinine, average serum creatinine, average CRE]
        desc: "Average serum creatinine concentration in mg/dL, used to assess kidney filtration."
      - id: avg_urea_nitrogen
        expr: "AVG(un)"
        synonyms: [mean BUN, average urea nitrogen]
        desc: "Average blood urea nitrogen level in mg/dL."
      - id: avg_uric_acid
        expr: "AVG(ua)"
        synonyms: [mean uric acid, average UA]
        desc: "Average serum uric acid concentration in mg/dL."
      - id: avg_albumin
        expr: "AVG(alb)"
        synonyms: [mean albumin, average ALB]
        desc: "Average serum albumin concentration in g/dL."
      - id: avg_total_protein
        expr: "AVG(tp)"
        synonyms: [mean total protein, average TP]
        desc: "Average total serum protein concentration in g/dL."
      - id: avg_alkaline_phosphatase
        expr: "AVG(alp)"
        synonyms: [mean ALP, average alkaline phosphatase]
        desc: "Average alkaline phosphatase activity in U/L."
      - id: avg_ldh
        expr: "AVG(ldh)"
        synonyms: [mean LDH, average lactate dehydrogenase]
        desc: "Average lactate dehydrogenase activity in U/L, a general marker of tissue damage."
      - id: avg_gpt
        expr: "AVG(gpt)"
        synonyms: [mean GPT, average ALT]
        desc: "Average alanine aminotransferase activity in U/L, a marker of liver cell injury."
      - id: avg_got
        expr: "AVG(got)"
        synonyms: [mean GOT, average AST]
        desc: "Average aspartate aminotransferase activity in U/L, a marker of liver and muscle injury."
      - id: avg_crp
        expr: "AVG(CASE WHEN crp REGEXP '^[0-9]+(\\.[0-9]+)?$' THEN CAST(crp AS REAL) END)"
        synonyms: [mean CRP, average inflammation marker, average CRP level]
        desc: "Average C-reactive protein in mg/dL, an inflammation indicator. The source column is stored as text, so non-numeric entries are excluded by the cast-safe expression; validate the stored format before ..."
  - table_name: Patient
    name: "Patient Thrombosis Risk Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - admission (text) · hospital admission status
        observed: 1,238 rows, 0% empty, 4 distinct
      - birthday (text) · patient date of birth
        observed: 1,238 rows, 0.1% empty, 1,193 distinct
        rule: Can identify individuals when combined with other data; treat as sensitive.
      - description (text) · free-text record narrative
        observed: 1,238 rows, 17.4% empty, 97 distinct
      - diagnosis (text) · assigned medical diagnosis
        observed: 1,238 rows, 0% empty, 220 distinct
      - First Date (text) · first recorded event date
        observed: 1,238 rows, 20.3% empty, 797 distinct, range 1972-08-02 .. 1998-08-28, format YYYY-MM-DD
        rule: About 20% of rows are blank; filter out nulls before date-range analysis.
      - id (bigint) · unique system record identifier
        observed: 1,238 rows, 0% empty, 1,238 distinct, range 2110 .. 5845877
        rule: Unique on every row, so usable as a row key.
        points to: many rows here → one examination row (join examination.id); many rows here → one laboratory row (join laboratory.id)
      - sex (text) · biological sex recorded
        observed: 1,238 rows, 0% empty, 3 distinct
        values: 'F' (1,023) = Female patient; 'M' (202) = Male patient; '' (13)
        rule: Empty string (13 rows) means blank, not a third category; otherwise only F or M.
    joins:
      - target_table: Examination
        condition: "LEFT JOIN examination ON patient.id = examination.id"
        cardinality: many_to_one
      - target_table: Laboratory
        condition: "LEFT JOIN laboratory ON patient.id = laboratory.id"
        cardinality: many_to_one
    measures:
      - id: patient_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [total patients, cohort size, patient total, number of patients]
        desc: "Number of distinct patient records in the table."
      - id: female_patient_count
        expr: "COUNT(DISTINCT CASE WHEN sex = 'F' THEN id END)"
        synonyms: [female patients, women count, female cohort]
        desc: "Number of patients whose recorded sex is 'F' (Female patient)."
      - id: male_patient_count
        expr: "COUNT(DISTINCT CASE WHEN sex = 'M' THEN id END)"
        synonyms: [male patients, men count, male cohort]
        desc: "Number of patients whose recorded sex is 'M' (Male patient)."
      - id: female_patient_share
        expr: "COUNT(DISTINCT CASE WHEN sex = 'F' THEN id END) * 1.0 / NULLIF(COUNT(DISTINCT id), 0)"
        synonyms: [female percentage, female mix, percent female]
        desc: "Share of all patients whose recorded sex is 'F' (Female patient)."
      - id: unknown_sex_patient_count
        expr: "COUNT(DISTINCT CASE WHEN sex IS NULL OR sex = '' THEN id END)"
        synonyms: [missing sex count, blank sex records]
        desc: "Number of patients with an empty sex value."
      - id: distinct_diagnosis_count
        expr: "COUNT(DISTINCT diagnosis)"
        synonyms: [diagnosis variety, number of diagnoses, unique diagnoses]
        desc: "Number of distinct diagnosis values recorded across patients."
      - id: first_date_missing_count
        expr: "COUNT(DISTINCT CASE WHEN \"First Date\" IS NULL OR \"First Date\" = '' THEN id END)"
        synonyms: [blank first date count, records without first date]
        desc: "Number of records with no value in the First Date field."
      - id: first_date_missing_rate
        expr: "COUNT(DISTINCT CASE WHEN \"First Date\" IS NULL OR \"First Date\" = '' THEN id END) * 1.0 / NULLIF(COUNT(DISTINCT id), 0)"
        synonyms: [first date blank rate, first date completeness gap]
        desc: "Share of records with no value in the First Date field."
      - id: description_missing_rate
        expr: "COUNT(DISTINCT CASE WHEN description IS NULL OR description = '' THEN id END) * 1.0 / NULLIF(COUNT(DISTINCT id), 0)"
        synonyms: [blank description rate, description gap rate]
        desc: "Share of records with no free-text description."
