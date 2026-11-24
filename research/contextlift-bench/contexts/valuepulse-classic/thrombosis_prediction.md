semantic_models:
  - table_name: Examination
    name: "Patient Clinical Examination Records"
    type: Physical Table
    measures:
      - id: aCL IgA
        expr: "AVG(\"aCL IgA\")"
        synonyms: [anticardiolipin IgA, anti-cardiolipin IgA level, aCL IgA antibody titer]
        desc: "The measured level of immunoglobulin A anticardiolipin antibodies in the patient's blood sample."
      - id: ana
        expr: "AVG(ana)"
        synonyms: [ANA titer, antinuclear antibody level, ANA value]
        desc: "The measured level or titer of antinuclear antibodies in the patient's blood sample."
      - id: aCL IgM
        expr: "AVG(\"aCL IgM\")"
        synonyms: [anticardiolipin IgM, anti-cardiolipin IgM level, aCL IgM antibody titer]
        desc: "The measured level of immunoglobulin M anticardiolipin antibodies in the patient's blood sample."
      - id: aCL IgG
        expr: "AVG(\"aCL IgG\")"
        synonyms: [anticardiolipin IgG, anti-cardiolipin IgG level, aCL IgG antibody titer]
        desc: "The measured level of immunoglobulin G anticardiolipin antibodies in the patient's blood sample."
      - id: examination_count
        expr: "COUNT(*)"
        synonyms: [number of examinations, exam volume, examination volume]
        desc: "Total number of examination records."
      - id: distinct_patient_records
        expr: "COUNT(DISTINCT id)"
        synonyms: [unique patients, distinct patient count, patient count]
        desc: "Number of distinct patient record identifiers with an examination."
      - id: avg_acl_iga_level
        expr: "AVG(\"aCL IgA\")"
        synonyms: [mean aCL IgA, average IgA anticardiolipin, avg aCL IgA]
        desc: "Average measured level of immunoglobulin A anticardiolipin antibodies."
      - id: avg_acl_igm_level
        expr: "AVG(\"aCL IgM\")"
        synonyms: [mean aCL IgM, average IgM anticardiolipin, avg aCL IgM]
        desc: "Average measured level of immunoglobulin M anticardiolipin antibodies."
      - id: avg_acl_igg_level
        expr: "AVG(\"aCL IgG\")"
        synonyms: [mean aCL IgG, average IgG anticardiolipin, avg aCL IgG]
        desc: "Average measured level of immunoglobulin G anticardiolipin antibodies."
      - id: avg_ana_level
        expr: "AVG(ana)"
        synonyms: [mean ANA, average antinuclear antibody level, avg ANA titer]
        desc: "Average measured level or titer of antinuclear antibodies, excluding empty results."
    dimensions:
      - id: thrombosis
        type: physical
        column: "thrombosis"
        column_in_sql: "thrombosis"
        synonyms: [thrombosis severity, thrombosis grade, clot severity level]
        role: MeasureCandidate
      - id: diagnosis
        type: physical
        column: "diagnosis"
        column_in_sql: "diagnosis"
        synonyms: [clinical diagnosis, condition, disease category]
        role: SliceKey
      - id: thrombosis_severity
        type: derived
        logic: "thrombosis"
        synonyms: [thrombosis grade, thrombosis severity grade, thrombosis category]
        role: MeasureCandidate
      - id: symptoms_reported_flag
        type: derived
        logic: "CASE WHEN symptoms IS NULL OR TRIM(symptoms) = '' THEN 'No' ELSE 'Yes' END"
        synonyms: [has symptoms, symptom presence, symptoms flag]
        role: SliceKey
      - id: lac_result
        type: derived
        logic: "CASE WHEN lac IS NULL OR TRIM(lac) = '' THEN 'Not Recorded' ELSE lac END"
        synonyms: [lupus anticoagulant result, LAC test, lupus anticoagulant]
        role: SliceKey
      - id: rvvt_result
        type: derived
        logic: "CASE WHEN rvvt IS NULL OR TRIM(rvvt) = '' THEN 'Not Recorded' ELSE rvvt END"
        synonyms: [Russell viper venom time, RVVT test, dRVVT result]
        role: SliceKey
      - id: kct_result
        type: derived
        logic: "CASE WHEN kct IS NULL OR TRIM(kct) = '' THEN 'Not Recorded' ELSE kct END"
        synonyms: [kaolin clotting time, KCT test, intrinsic pathway test result]
        role: SliceKey
      - id: diagnosis_name
        type: derived
        logic: "CASE WHEN diagnosis IS NULL OR TRIM(diagnosis) = '' THEN 'Not Recorded' ELSE diagnosis END"
        synonyms: [primary diagnosis, condition, disease category]
        role: SliceKey
      - id: ana_pattern
        type: derived
        logic: "CASE WHEN \"ANA Pattern\" IS NULL OR TRIM(\"ANA Pattern\") = '' THEN 'Not Recorded' ELSE \"ANA Pattern\" END"
        synonyms: [ANA staining pattern, immunofluorescence pattern, antinuclear antibody pattern]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - aCL IgA (bigint): The measured level of immunoglobulin A anticardiolipin antibodies in the patient's blood sample.
        observed: 806 rows, 0% empty, 52 distinct
      - aCL IgG (double precision): The measured level of immunoglobulin G anticardiolipin antibodies in the patient's blood sample.
        observed: 806 rows, 0% empty, 115 distinct
      - aCL IgM (double precision): The measured level of immunoglobulin M anticardiolipin antibodies in the patient's blood sample.
        observed: 806 rows, 0% empty, 140 distinct
      - ana (bigint): The measured level or titer of antinuclear antibodies in the patient's blood sample.
        observed: 806 rows, 4.7% empty, 8 distinct
      - ANA Pattern (text): The staining pattern observed in the antinuclear antibody (ANA) immunofluorescence test.
        observed: 806 rows, 32.4% empty, 15 distinct
      - diagnosis (text): The clinical diagnosis assigned to the patient, identifying the primary condition or disease category.
        observed: 806 rows, 41.1% empty, 181 distinct
      - Examination Date (text): The date on which the patient's clinical examination or laboratory test was performed.
        observed: 806 rows, 1.2% empty, 475 distinct
      - id (bigint): The unique system identifier for each patient record in the dataset.
        observed: 806 rows, 4.5% empty, 763 distinct, range 14872 .. 9334040
      - kct (text): The result of the kaolin clotting time (KCT) coagulation test, used to evaluate intrinsic pathway clotting.
        observed: 806 rows, 81.9% empty, 2 distinct
      - lac (text): The result of the lupus anticoagulant (LAC) laboratory test used to assess clotting risk.
        observed: 806 rows, 72.5% empty, 2 distinct
      - rvvt (text): The result of the Russell's viper venom time (RVVT) coagulation test, used to detect lupus anticoagulant activity.
        observed: 806 rows, 81.9% empty, 2 distinct
      - symptoms (text): Free-text description of the clinical symptoms reported or observed for the patient.
        observed: 806 rows, 90.1% empty, 39 distinct
      - thrombosis (bigint): The severity grade of thrombosis observed in the patient, recorded as an ordinal category.
        observed: 806 rows, 0% empty, 4 distinct
    joins:
      - target_table: Patient
        condition: "LEFT JOIN patient ON examination.id = patient.id"
        cardinality: many_to_one
  - table_name: Laboratory
    name: "Patient Laboratory Test Results"
    type: Physical Table
    measures:
      - id: DNA-II
        expr: "AVG(\"DNA-II\")"
        synonyms: [anti-dsDNA II, dsDNA antibody level, anti-DNA titer]
        desc: "Numeric result of the second anti-double-stranded DNA (anti-dsDNA) antibody test, used in evaluating systemic lupus erythematosus."
      - id: c4
        expr: "AVG(c4)"
        synonyms: [complement C4, C4 level, C4 concentration]
        desc: "Serum level of complement component C4, used to assess complement system activation and immune-mediated disease activity."
      - id: c3
        expr: "AVG(c3)"
        synonyms: [complement C3, C3 level, C3 concentration]
        desc: "Serum level of complement component C3, used to assess complement system activation and immune-mediated disease activity."
      - id: crp
        expr: "AVG(crp)"
        synonyms: [C-reactive protein, inflammation marker, CRP level]
        desc: "Serum C-reactive protein level, a nonspecific marker of systemic inflammation and infection."
      - id: igm
        expr: "AVG(igm)"
        synonyms: [immunoglobulin M, IgM level, IgM concentration]
        desc: "Serum immunoglobulin M concentration, reflecting early-phase humoral immune response."
      - id: iga
        expr: "AVG(iga)"
        synonyms: [immunoglobulin A, IgA level, IgA concentration]
        desc: "Serum immunoglobulin A concentration, reflecting mucosal immune function."
      - id: igg
        expr: "AVG(igg)"
        synonyms: [immunoglobulin G, IgG level, IgG concentration]
        desc: "Serum immunoglobulin G concentration, reflecting long-term humoral immunity."
      - id: tat2
        expr: "AVG(tat2)"
        synonyms: [thrombin-antithrombin complex 2, TAT level, thrombin generation marker]
        desc: "Level of thrombin-antithrombin complex from a secondary coagulation assessment, indicating thrombin generation activity."
      - id: tat
        expr: "AVG(tat)"
        synonyms: [thrombin-antithrombin complex, TAT level, thrombin activity marker]
        desc: "Level of thrombin-antithrombin complex, a marker of in vivo thrombin generation and coagulation activation."
      - id: pic
        expr: "AVG(pic)"
        synonyms: [plasmin-alpha2 plasmin inhibitor complex, PIC level, fibrinolysis marker]
        desc: "Level of plasmin-alpha2-plasmin inhibitor complex, a marker of fibrinolytic system activation."
      - id: fg
        expr: "AVG(fg)"
        synonyms: [fibrinogen level, clotting factor I, FG]
        desc: "Plasma fibrinogen concentration, a clotting factor used to assess bleeding and thrombotic risk and inflammation."
      - id: aptt
        expr: "AVG(aptt)"
        synonyms: [activated partial thromboplastin time, aPTT, clotting time]
        desc: "Activated partial thromboplastin time, the time in seconds for blood to clot in an intrinsic pathway assay."
      - id: pt
        expr: "AVG(pt)"
        synonyms: [prothrombin time, PT-INR basis, clotting time]
        desc: "Prothrombin time, the time in seconds for blood to clot in an extrinsic pathway assay, used to monitor anticoagulation."
      - id: plt
        expr: "AVG(plt)"
        synonyms: [platelets, PLT count, thrombocyte count]
        desc: "Number of platelets in the blood, used to assess clotting capacity and bleeding risk."
      - id: hct
        expr: "AVG(hct)"
        synonyms: [HCT, packed cell volume, red cell volume percentage]
        desc: "Percentage of blood volume occupied by red blood cells, used to assess anemia and hydration status."
      - id: hgb
        expr: "AVG(hgb)"
        synonyms: [HGB, Hb level, blood hemoglobin]
        desc: "Concentration of hemoglobin in the blood, used to detect and monitor anemia."
      - id: rbc
        expr: "AVG(rbc)"
        synonyms: [red blood cell count, erythrocyte count, RBC]
        desc: "Number of red blood cells per unit volume of blood, used to evaluate oxygen-carrying capacity."
      - id: wbc
        expr: "AVG(wbc)"
        synonyms: [white blood cell count, leukocyte count, WBC]
        desc: "Number of white blood cells per unit volume of blood, used to assess immune status and infection or inflammation."
      - id: glu
        expr: "AVG(glu)"
        synonyms: [blood sugar, fasting glucose, GLU]
        desc: "Blood glucose concentration, used to screen for and monitor diabetes and glycemic control."
      - id: cpk
        expr: "AVG(cpk)"
        synonyms: [creatine kinase, CK level, creatine phosphokinase]
        desc: "Creatine phosphokinase level, an enzyme marker of muscle damage and myocardial injury."
      - id: tg
        expr: "AVG(tg)"
        synonyms: [TG, serum triglycerides, fasting triglycerides]
        desc: "Blood triglyceride concentration, a lipid measure used to assess cardiovascular risk."
      - id: T-CHO
        expr: "AVG(\"T-CHO\")"
        synonyms: [TC, total serum cholesterol, cholesterol level]
        desc: "Total serum cholesterol concentration, used to assess cardiovascular risk."
      - id: T-BIL
        expr: "AVG(\"T-BIL\")"
        synonyms: [TBIL, total bilirubin level, serum bilirubin]
        desc: "Total serum bilirubin concentration, used to evaluate liver function and hemolysis."
      - id: cre
        expr: "AVG(cre)"
        synonyms: [serum creatinine, CRE, creatinine level]
        desc: "Serum creatinine concentration, the primary marker used to estimate kidney filtration function."
      - id: un
        expr: "AVG(un)"
        synonyms: [BUN, blood urea nitrogen, urea level]
        desc: "Blood urea nitrogen concentration, used to assess kidney function and protein metabolism."
      - id: ua
        expr: "AVG(ua)"
        synonyms: [UA, serum urate, uric acid level]
        desc: "Serum uric acid concentration, used to evaluate gout risk and kidney function."
      - id: alb
        expr: "AVG(alb)"
        synonyms: [serum albumin, ALB, albumin level]
        desc: "Serum albumin concentration, reflecting nutritional status, liver synthetic function, and inflammation."
      - id: tp
        expr: "AVG(tp)"
        synonyms: [TP, serum total protein, total protein level]
        desc: "Total serum protein concentration, reflecting nutritional status and liver and kidney function."
      - id: alp
        expr: "AVG(alp)"
        synonyms: [alkaline phosphatase, ALKP, alkaline phosphatase level]
        desc: "Alkaline phosphatase enzyme level, used to evaluate liver and bone disorders."
      - id: ldh
        expr: "AVG(ldh)"
        synonyms: [lactate dehydrogenase, LD, LDH level]
        desc: "Lactate dehydrogenase enzyme level, a nonspecific marker of tissue damage and hemolysis."
      - id: gpt
        expr: "AVG(gpt)"
        synonyms: [ALT, alanine aminotransferase, SGPT]
        desc: "Alanine aminotransferase level, a liver enzyme used to detect hepatocellular injury."
      - id: got
        expr: "AVG(got)"
        synonyms: [AST, aspartate aminotransferase, SGOT]
        desc: "Aspartate aminotransferase level, a liver and muscle enzyme used to detect tissue injury."
      - id: record_count
        expr: "COUNT(*)"
        synonyms: [number of lab tests, test count, lab result rows]
        desc: "Total number of laboratory records (test events) in the table."
      - id: patient_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [unique patients, patient volume, distinct patients tested]
        desc: "Number of distinct patients, using the id column that links results to an individual patient."
      - id: avg_c4
        expr: "AVG(c4)"
        synonyms: [mean C4, average complement C4]
        desc: "Average serum complement component C4 level across records with a recorded value."
      - id: avg_c3
        expr: "AVG(c3)"
        synonyms: [mean C3, average complement C3]
        desc: "Average serum complement component C3 level across records with a recorded value."
      - id: avg_crp
        expr: "AVG(CAST(crp AS REAL))"
        synonyms: [mean CRP, average inflammation marker]
        desc: "Average C-reactive protein level; the source column is text, so it is cast to numeric and non-numeric entries will fail the cast."
      - id: avg_igm
        expr: "AVG(igm)"
        synonyms: [mean IgM, average immunoglobulin M]
        desc: "Average serum immunoglobulin M concentration."
      - id: avg_iga
        expr: "AVG(iga)"
        synonyms: [mean IgA, average immunoglobulin A]
        desc: "Average serum immunoglobulin A concentration."
      - id: avg_igg
        expr: "AVG(igg)"
        synonyms: [mean IgG, average immunoglobulin G]
        desc: "Average serum immunoglobulin G concentration."
      - id: avg_tat2
        expr: "AVG(tat2)"
        synonyms: [mean TAT2, secondary thrombin generation marker]
        desc: "Average thrombin-antithrombin complex level from the secondary coagulation assessment."
      - id: avg_tat
        expr: "AVG(tat)"
        synonyms: [mean TAT, thrombin generation level]
        desc: "Average thrombin-antithrombin complex level, a marker of in vivo thrombin generation."
      - id: avg_pic
        expr: "AVG(pic)"
        synonyms: [mean PIC, fibrinolysis marker]
        desc: "Average plasmin-alpha2-plasmin inhibitor complex level, a marker of fibrinolytic activation."
      - id: avg_fg
        expr: "AVG(fg)"
        synonyms: [mean fibrinogen, clotting factor level]
        desc: "Average plasma fibrinogen concentration."
      - id: avg_aptt
        expr: "AVG(aptt)"
        synonyms: [mean APTT, intrinsic pathway clotting time]
        desc: "Average activated partial thromboplastin time in seconds."
      - id: avg_pt
        expr: "AVG(pt)"
        synonyms: [mean PT, clotting time, INR-related clotting time]
        desc: "Average prothrombin time in seconds, used to monitor anticoagulation."
      - id: avg_plt
        expr: "AVG(plt)"
        synonyms: [mean platelets, average platelet count]
        desc: "Average number of platelets in the blood."
      - id: avg_hct
        expr: "AVG(hct)"
        synonyms: [mean hematocrit, average HCT percent]
        desc: "Average percentage of blood volume occupied by red blood cells."
      - id: avg_hgb
        expr: "AVG(hgb)"
        synonyms: [mean hemoglobin, average HGB]
        desc: "Average hemoglobin concentration in the blood."
      - id: avg_rbc
        expr: "AVG(rbc)"
        synonyms: [mean RBC, red cell count]
        desc: "Average number of red blood cells per unit volume of blood."
      - id: avg_wbc
        expr: "AVG(wbc)"
        synonyms: [mean WBC, white cell count]
        desc: "Average number of white blood cells per unit volume of blood."
      - id: avg_glu
        expr: "AVG(glu)"
        synonyms: [mean glucose, average blood sugar]
        desc: "Average blood glucose concentration."
      - id: avg_cpk
        expr: "AVG(cpk)"
        synonyms: [mean CPK, average creatine kinase]
        desc: "Average creatine phosphokinase (CPK) level, a marker of muscle damage."
      - id: avg_tg
        expr: "AVG(tg)"
        synonyms: [mean triglycerides, average TG]
        desc: "Average blood triglyceride concentration."
      - id: avg_total_cholesterol
        expr: "AVG(\"T-CHO\")"
        synonyms: [mean cholesterol, average T-CHO]
        desc: "Average total serum cholesterol concentration."
      - id: avg_total_bilirubin
        expr: "AVG(\"T-BIL\")"
        synonyms: [mean bilirubin, average T-BIL]
        desc: "Average total serum bilirubin concentration."
      - id: avg_creatinine
        expr: "AVG(cre)"
        synonyms: [mean creatinine, average CRE]
        desc: "Average serum creatinine concentration, a primary marker of kidney filtration."
      - id: avg_urea_nitrogen
        expr: "AVG(un)"
        synonyms: [mean BUN, average urea nitrogen]
        desc: "Average blood urea nitrogen concentration."
      - id: avg_uric_acid
        expr: "AVG(ua)"
        synonyms: [mean uric acid, average UA]
        desc: "Average serum uric acid concentration."
      - id: avg_albumin
        expr: "AVG(alb)"
        synonyms: [mean albumin, average ALB]
        desc: "Average serum albumin concentration."
      - id: avg_total_protein
        expr: "AVG(tp)"
        synonyms: [mean total protein, average TP]
        desc: "Average total serum protein concentration."
      - id: avg_alkaline_phosphatase
        expr: "AVG(alp)"
        synonyms: [mean ALP, average alkaline phosphatase]
        desc: "Average alkaline phosphatase enzyme level."
      - id: avg_ldh
        expr: "AVG(ldh)"
        synonyms: [mean LDH, average lactate dehydrogenase]
        desc: "Average lactate dehydrogenase enzyme level, a nonspecific marker of tissue damage and hemolysis."
      - id: avg_alt
        expr: "AVG(gpt)"
        synonyms: [mean ALT, average GPT, liver enzyme GPT]
        desc: "Average alanine aminotransferase (GPT) level in U/L, a liver enzyme."
      - id: avg_ast
        expr: "AVG(got)"
        synonyms: [mean AST, average GOT, liver enzyme GOT]
        desc: "Average aspartate aminotransferase (GOT) level in U/L, a liver and muscle enzyme."
      - id: avg_dna_ii
        expr: "AVG(\"DNA-II\")"
        synonyms: [mean anti-dsDNA, average DNA-II]
        desc: "Average result of the second anti-dsDNA antibody test. The source column is reported as 100% empty, so this measure will return NULL until the data is populated."
    dimensions:
      - id: dna
        type: physical
        column: "dna"
        column_in_sql: "dna"
        synonyms: [anti-DNA result, DNA antibody status, anti-DNA screen]
        role: SliceKey
      - id: centromea
        type: physical
        column: "centromea"
        column_in_sql: "centromea"
        synonyms: [anti-centromere antibody, ACA result, centromere autoantibody]
        role: SliceKey
      - id: ssb
        type: physical
        column: "ssb"
        column_in_sql: "ssb"
        synonyms: [anti-SSB, anti-La antibody, SSB autoantibody]
        role: SliceKey
      - id: ssa
        type: physical
        column: "ssa"
        column_in_sql: "ssa"
        synonyms: [anti-SSA, anti-Ro antibody, SSA autoantibody]
        role: SliceKey
      - id: sc170
        type: physical
        column: "sc170"
        column_in_sql: "sc170"
        synonyms: [anti-Scl-70, anti-topoisomerase I, Scl-70 antibody]
        role: SliceKey
      - id: sm
        type: physical
        column: "sm"
        column_in_sql: "sm"
        synonyms: [anti-Sm, anti-Smith antibody, Smith autoantibody]
        role: SliceKey
      - id: rnp
        type: physical
        column: "rnp"
        column_in_sql: "rnp"
        synonyms: [anti-RNP, anti-U1 RNP, ribonucleoprotein antibody]
        role: SliceKey
      - id: rf
        type: physical
        column: "rf"
        column_in_sql: "rf"
        synonyms: [rheumatoid factor, RF result, RF status]
        role: SliceKey
      - id: ra
        type: physical
        column: "ra"
        column_in_sql: "ra"
        synonyms: [RA antibody, rheumatoid arthritis marker, RA test result]
        role: SliceKey
      - id: U-PRO
        type: physical
        column: "U-PRO"
        column_in_sql: "U-PRO"
        synonyms: [urinary protein, urine protein result, proteinuria status]
        role: SliceKey
      - id: patient_id
        type: derived
        logic: "id"
        synonyms: [patient identifier, subject ID]
        role: MeasureCandidate
      - id: test_date
        type: derived
        logic: "\"date\""
        synonyms: [lab date, collection date, record date]
        role: SliceKey
      - id: anti_dna_result
        type: derived
        logic: "dna"
        synonyms: [anti-DNA result, DNA antibody result]
        role: SliceKey
      - id: anti_centromere_result
        type: derived
        logic: "centromea"
        synonyms: [centromere antibody, anti-centromere]
        role: SliceKey
      - id: anti_ssb_result
        type: derived
        logic: "ssb"
        synonyms: [anti-La result, SSB antibody]
        role: SliceKey
      - id: anti_ssa_result
        type: derived
        logic: "ssa"
        synonyms: [anti-Ro result, SSA antibody]
        role: SliceKey
      - id: anti_scl70_result
        type: derived
        logic: "sc170"
        synonyms: [anti-topoisomerase I, Scl-70 antibody]
        role: SliceKey
      - id: anti_smith_result
        type: derived
        logic: "sm"
        synonyms: [anti-Sm result, Smith antibody]
        role: SliceKey
      - id: anti_rnp_result
        type: derived
        logic: "rnp"
        synonyms: [anti-U1 RNP result, RNP antibody]
        role: SliceKey
      - id: rheumatoid_factor_result
        type: derived
        logic: "rf"
        synonyms: [RF result, rheumatoid factor]
        role: SliceKey
      - id: ra_antibody_result
        type: derived
        logic: "ra"
        synonyms: [RA antibody result, rheumatoid arthritis antibody]
        role: SliceKey
      - id: urine_protein_result
        type: derived
        logic: "\"U-PRO\""
        synonyms: [urine protein, U-PRO result, proteinuria screen]
        role: SliceKey
      - id: lupus_panel_tested
        type: derived
        logic: "CASE WHEN NULLIF(TRIM(sm), '') IS NOT NULL THEN 'Tested' ELSE 'Not Tested' END"
        synonyms: [SLE panel flag, lupus testing status]
        role: SliceKey
      - id: complement_tested
        type: derived
        logic: "CASE WHEN c3 IS NOT NULL THEN 'Tested' ELSE 'Not Tested' END"
        synonyms: [complement testing status, C3 tested flag]
        role: SliceKey
      - id: coagulation_tested
        type: derived
        logic: "CASE WHEN pt IS NOT NULL THEN 'Tested' ELSE 'Not Tested' END"
        synonyms: [coagulation testing status, PT tested flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - alb (double precision): Serum albumin concentration, reflecting nutritional status, liver synthetic function, and inflammation.
        observed: 13,908 rows, 20.4% empty, 39 distinct
      - alp (bigint): Alkaline phosphatase enzyme level, used to evaluate liver and bone disorders.
        observed: 13,908 rows, 19.8% empty, 532 distinct
      - aptt (bigint): Activated partial thromboplastin time, the time in seconds for blood to clot in an intrinsic pathway assay.
        observed: 13,908 rows, 99.6% empty, 27 distinct
      - c3 (bigint): Serum level of complement component C3, used to assess complement system activation and immune-mediated disease activity.
        observed: 13,908 rows, 60.7% empty, 151 distinct
      - c4 (bigint): Serum level of complement component C4, used to assess complement system activation and immune-mediated disease activity.
        observed: 13,908 rows, 60.7% empty, 62 distinct
      - centromea (text): Result of the anti-centromere antibody test, used to help identify limited systemic sclerosis.
        observed: 13,908 rows, 99.9% empty, 2 distinct
      - cpk (bigint): Creatine phosphokinase level, an enzyme marker of muscle damage and myocardial injury.
        observed: 13,908 rows, 63.9% empty, 463 distinct
      - cre (double precision): Serum creatinine concentration, the primary marker used to estimate kidney filtration function.
        observed: 13,908 rows, 19.1% empty, 65 distinct
      - crp (text): Serum C-reactive protein level, a nonspecific marker of systemic inflammation and infection.
        observed: 13,908 rows, 17.6% empty, 211 distinct
      - date (text): Date on which the laboratory test was performed or the record was collected.
        observed: 13,908 rows, 0% empty, 3,723 distinct
      - dna (text): Result of the anti-DNA antibody test, typically reported as a qualitative or titer value for autoimmune disease screening.
        observed: 13,908 rows, 99.5% empty, 66 distinct
      - DNA-II (bigint): Numeric result of the second anti-double-stranded DNA (anti-dsDNA) antibody test, used in evaluating systemic lupus erythematosus.
        observed: 13,908 rows, 100% empty, 0 distinct
      - fg (double precision): Plasma fibrinogen concentration, a clotting factor used to assess bleeding and thrombotic risk and inflammation.
        observed: 13,908 rows, 96.7% empty, 279 distinct
      - glu (bigint): Blood glucose concentration, used to screen for and monitor diabetes and glycemic control.
        observed: 13,908 rows, 87.7% empty, 208 distinct
      - got (bigint) [unit: U/L]: Aspartate aminotransferase level, a liver and muscle enzyme used to detect tissue injury.
        observed: 13,908 rows, 18.9% empty, 218 distinct, unit U/L
      - gpt (bigint) [unit: U/L]: Alanine aminotransferase level, a liver enzyme used to detect hepatocellular injury.
        observed: 13,908 rows, 18.9% empty, 302 distinct, unit U/L
      - hct (double precision) [unit: %]: Percentage of blood volume occupied by red blood cells, used to assess anemia and hydration status.
        observed: 13,908 rows, 13.1% empty, 363 distinct, unit %
      - hgb (double precision): Concentration of hemoglobin in the blood, used to detect and monitor anemia.
        observed: 13,908 rows, 13.1% empty, 138 distinct
      - id (bigint): Unique identifier for the laboratory record, linking test results to an individual patient.
        observed: 13,908 rows, 0% empty, 302 distinct
      - iga (bigint): Serum immunoglobulin A concentration, reflecting mucosal immune function.
        observed: 13,908 rows, 80.7% empty, 682 distinct
      - igg (bigint): Serum immunoglobulin G concentration, reflecting long-term humoral immunity.
        observed: 13,908 rows, 80.7% empty, 1,516 distinct
      - igm (bigint): Serum immunoglobulin M concentration, reflecting early-phase humoral immune response.
        observed: 13,908 rows, 80.7% empty, 487 distinct
      - ldh (bigint): Lactate dehydrogenase enzyme level, a nonspecific marker of tissue damage and hemolysis.
        observed: 13,908 rows, 18.7% empty, 917 distinct
      - pic (bigint): Level of plasmin-alpha2-plasmin inhibitor complex, a marker of fibrinolytic system activation.
        observed: 13,908 rows, 99.5% empty, 63 distinct
      - plt (bigint): Number of platelets in the blood, used to assess clotting capacity and bleeding risk.
        observed: 13,908 rows, 18.8% empty, 657 distinct
      - pt (double precision): Prothrombin time, the time in seconds for blood to clot in an extrinsic pathway assay, used to monitor anticoagulation.
        observed: 13,908 rows, 95.5% empty, 104 distinct
      - ra (text): Result of a rheumatoid arthritis-associated autoantibody test, used to support rheumatoid arthritis evaluation.
        observed: 13,908 rows, 79.5% empty, 5 distinct
      - rbc (double precision): Number of red blood cells per unit volume of blood, used to evaluate oxygen-carrying capacity.
        observed: 13,908 rows, 13.1% empty, 56 distinct
      - rf (text): Result of the rheumatoid factor test, an autoantibody used to support the diagnosis of rheumatoid arthritis and related conditions.
        observed: 13,908 rows, 76% empty, 903 distinct
      - rnp (text): Result of the anti-RNP (anti-U1 ribonucleoprotein) antibody test, used in evaluating mixed connective tissue disease and lupus.
        observed: 13,908 rows, 99% empty, 8 distinct
      - sc170 (text): Result of the anti-Scl-70 (anti-topoisomerase I) antibody test, used in evaluating diffuse systemic sclerosis.
        observed: 13,908 rows, 99.8% empty, 5 distinct
      - sm (text): Result of the anti-Smith (anti-Sm) antibody test, a highly specific marker for systemic lupus erythematosus.
        observed: 13,908 rows, 99.1% empty, 5 distinct
      - ssa (text): Result of the anti-SSA (anti-Ro) antibody test, used in evaluating Sjögren's syndrome and lupus.
        observed: 13,908 rows, 99.3% empty, 7 distinct
      - ssb (text): Result of the anti-SSB (anti-La) antibody test, used in evaluating Sjögren's syndrome and lupus.
        observed: 13,908 rows, 99.3% empty, 6 distinct
      - T-BIL (double precision): Total serum bilirubin concentration, used to evaluate liver function and hemolysis.
        observed: 13,908 rows, 30.8% empty, 40 distinct
      - T-CHO (bigint): Total serum cholesterol concentration, used to assess cardiovascular risk.
        observed: 13,908 rows, 23.3% empty, 325 distinct
      - tat (bigint): Level of thrombin-antithrombin complex, a marker of in vivo thrombin generation and coagulation activation.
        observed: 13,908 rows, 99% empty, 82 distinct
      - tat2 (bigint): Level of thrombin-antithrombin complex from a secondary coagulation assessment, indicating thrombin generation activity.
        observed: 13,908 rows, 99.1% empty, 60 distinct
      - tg (bigint): Blood triglyceride concentration, a lipid measure used to assess cardiovascular risk.
        observed: 13,908 rows, 53.7% empty, 392 distinct
      - tp (double precision): Total serum protein concentration, reflecting nutritional status and liver and kidney function.
        observed: 13,908 rows, 20.1% empty, 62 distinct
      - U-PRO (text): Qualitative result of the urine protein test, used to screen for proteinuria and kidney dysfunction.
        observed: 13,908 rows, 30.5% empty, 16 distinct
      - ua (double precision): Serum uric acid concentration, used to evaluate gout risk and kidney function.
        observed: 13,908 rows, 20.2% empty, 132 distinct
      - un (bigint): Blood urea nitrogen concentration, used to assess kidney function and protein metabolism.
        observed: 13,908 rows, 19.2% empty, 108 distinct
      - wbc (double precision): Number of white blood cells per unit volume of blood, used to assess immune status and infection or inflammation.
        observed: 13,908 rows, 13.1% empty, 217 distinct
    joins:
      - target_table: Patient
        condition: "LEFT JOIN patient ON laboratory.id = patient.id"
        cardinality: many_to_one
  - table_name: Patient
    name: "Patient Thrombosis Risk Records"
    type: Physical Table
    measures:
      - id: patient_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [cohort size, total patients, number of patients, patient total]
        desc: "Number of distinct patients in the registry."
      - id: female_patient_count
        expr: "COUNT(DISTINCT CASE WHEN sex = 'F' THEN id END)"
        synonyms: [female patients, number of women, female cohort count]
        desc: "Number of distinct patients recorded with sex 'F' (Female patient)."
      - id: male_patient_count
        expr: "COUNT(DISTINCT CASE WHEN sex = 'M' THEN id END)"
        synonyms: [male patients, number of men, male cohort count]
        desc: "Number of distinct patients recorded with sex 'M' (Male patient)."
      - id: female_share_pct
        expr: "100.0 * COUNT(DISTINCT CASE WHEN sex = 'F' THEN id END) / NULLIF(COUNT(DISTINCT id), 0)"
        synonyms: [female percentage, percent female, female proportion]
        desc: "Percentage of distinct patients recorded as female (sex 'F')."
      - id: unknown_sex_count
        expr: "COUNT(DISTINCT CASE WHEN sex IS NULL OR TRIM(sex) = '' OR NOT sex IN ('F', 'M') THEN id END)"
        synonyms: [missing sex count, unspecified sex, blank sex records]
        desc: "Number of distinct patients whose sex value is blank or null (not 'F' or 'M')."
      - id: distinct_diagnosis_count
        expr: "COUNT(DISTINCT diagnosis)"
        synonyms: [diagnosis variety, number of diagnoses, unique diagnoses]
        desc: "Number of distinct diagnosis values recorded in the registry."
      - id: first_date_recorded_count
        expr: "COUNT(NULLIF(TRIM(\"First Date\"), ''))"
        synonyms: [records with first date, first event recorded count]
        desc: "Number of records with a non-blank First Date value."
      - id: first_date_missing_count
        expr: "SUM(CASE WHEN NULLIF(TRIM(\"First Date\"), '') IS NULL THEN 1 ELSE 0 END)"
        synonyms: [missing first date, records without first date]
        desc: "Number of records where First Date is null or blank."
      - id: description_recorded_count
        expr: "COUNT(NULLIF(TRIM(description), ''))"
        synonyms: [records with notes, described records count]
        desc: "Number of records with a non-blank free-text description."
      - id: birthday_missing_count
        expr: "SUM(CASE WHEN NULLIF(TRIM(birthday), '') IS NULL THEN 1 ELSE 0 END)"
        synonyms: [missing date of birth, no birthday recorded]
        desc: "Number of records where birthday is null or blank."
      - id: admission_category_count
        expr: "COUNT(DISTINCT admission)"
        synonyms: [admission types, distinct admission values]
        desc: "Number of distinct admission values recorded in the registry."
    dimensions:
      - id: diagnosis
        type: physical
        column: "diagnosis"
        column_in_sql: "diagnosis"
        synonyms: [medical condition, clinical diagnosis, condition code]
        role: SliceKey
      - id: sex
        type: physical
        column: "sex"
        column_in_sql: "sex"
        synonyms: [gender, sex at birth, biological sex]
        role: SliceKey
      - id: sex_group
        type: derived
        logic: "CASE WHEN sex = 'F' THEN 'Female' WHEN sex = 'M' THEN 'Male' ELSE 'Unknown' END"
        synonyms: [gender, sex category, patient sex]
        role: SliceKey
      - id: admission_type
        type: derived
        logic: "admission"
        synonyms: [admission status, admission category, encounter admission]
        role: SliceKey
      - id: first_date_recorded_flag
        type: derived
        logic: "CASE WHEN NULLIF(TRIM(\"First Date\"), '') IS NULL THEN 'Missing' ELSE 'Recorded' END"
        synonyms: [first event date status, first date completeness]
        role: SliceKey
      - id: description_recorded_flag
        type: derived
        logic: "CASE WHEN NULLIF(TRIM(description), '') IS NULL THEN 'Missing' ELSE 'Recorded' END"
        synonyms: [notes status, description completeness]
        role: SliceKey
      - id: birthday_recorded_flag
        type: derived
        logic: "CASE WHEN NULLIF(TRIM(birthday), '') IS NULL THEN 'Missing' ELSE 'Recorded' END"
        synonyms: [date of birth status, birthday completeness]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - admission (text): Information about the patient's admission event, such as admission type or status, recorded for the encounter.
        observed: 1,238 rows, 0% empty, 4 distinct
      - birthday (text): The date of birth of the individual, used to derive age and demographic information.
        observed: 1,238 rows, 0.1% empty, 1,193 distinct
      - description (text): Free-text narrative providing additional detail about the record.
        observed: 1,238 rows, 17.4% empty, 97 distinct
      - diagnosis (text): The clinical diagnosis or condition assigned to the patient during an encounter.
        observed: 1,238 rows, 0% empty, 220 distinct
      - First Date (text): The date of the first recorded event or occurrence for the associated record.
        observed: 1,238 rows, 20.3% empty, 797 distinct
      - id (bigint): The unique identifier for each record in the dataset.
        observed: 1,238 rows, 0% empty, 1,238 distinct, range 2110 .. 5845877
      - sex (text): The biological sex of the individual as recorded in the source system.
        observed: 1,238 rows, 0% empty, 3 distinct
        values: 'F' (1,023) = Female patient; 'M' (202) = Male patient; '' (13)
    joins:
      - target_table: Examination
        condition: "LEFT JOIN examination ON patient.id = examination.id"
        cardinality: many_to_one
      - target_table: Laboratory
        condition: "LEFT JOIN laboratory ON patient.id = laboratory.id"
        cardinality: many_to_one
