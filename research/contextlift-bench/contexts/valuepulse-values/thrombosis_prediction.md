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
        expr: "COUNT(id)"
        synonyms: [number of examinations, exam volume, total examinations]
        desc: "Total number of examination records in the table, one per examination event."
      - id: patient_record_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [distinct records, unique record count]
        desc: "Number of distinct record identifiers in the examination table."
      - id: thrombosis_positive_rate
        expr: "AVG(CASE WHEN thrombosis > 0 THEN 1.0 ELSE 0.0 END)"
        synonyms: [thrombosis rate, thrombosis prevalence, abnormal thrombosis rate]
        desc: "Share of examinations where the thrombosis severity grade is greater than zero."
      - id: avg_acl_igg
        expr: "AVG(\"aCL IgG\")"
        synonyms: [mean aCL IgG, average IgG anticardiolipin]
        desc: "Average measured level of IgG anticardiolipin antibodies across examinations."
      - id: avg_acl_igm
        expr: "AVG(\"aCL IgM\")"
        synonyms: [mean aCL IgM, average IgM anticardiolipin]
        desc: "Average measured level of IgM anticardiolipin antibodies across examinations."
      - id: avg_acl_iga
        expr: "AVG(\"aCL IgA\")"
        synonyms: [mean aCL IgA, average IgA anticardiolipin]
        desc: "Average measured level of IgA anticardiolipin antibodies across examinations."
      - id: avg_ana_level
        expr: "AVG(ana)"
        synonyms: [mean ANA titer, average antinuclear antibody level]
        desc: "Average measured level or titer of antinuclear antibodies across examinations."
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
        synonyms: [thrombosis grade, thrombosis level, severity grade]
        role: MeasureCandidate
      - id: thrombosis_status_group
        type: derived
        logic: "CASE WHEN thrombosis = 0 THEN 'No Thrombosis' ELSE 'Thrombosis Present' END"
        synonyms: [thrombosis yes/no, thrombosis category, thrombosis flag]
        role: SliceKey
      - id: ana_pattern
        type: derived
        logic: "\"ANA Pattern\""
        synonyms: [ANA staining pattern, immunofluorescence pattern]
        role: SliceKey
      - id: lac_result
        type: derived
        logic: "lac"
        synonyms: [lupus anticoagulant result, LAC test]
        role: SliceKey
      - id: rvvt_result
        type: derived
        logic: "rvvt"
        synonyms: [Russell viper venom time, RVVT test]
        role: SliceKey
      - id: kct_result
        type: derived
        logic: "kct"
        synonyms: [kaolin clotting time, KCT test]
        role: SliceKey
      - id: examination_date
        type: derived
        logic: "STR_TO_DATE(\"Examination Date\", '%y%m%d')"
        synonyms: [exam date, test date, examination day]
        role: TimeIndex
      - id: examination_year
        type: derived
        logic: "EXTRACT(YEAR FROM STR_TO_DATE(\"Examination Date\", '%y%m%d'))"
        synonyms: [exam year, year of examination]
        role: MeasureCandidate
      - id: examination_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(\"Examination Date\", '%y%m%d'))"
        synonyms: [exam month, examination year-month]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - aCL IgA (bigint): The measured level of immunoglobulin A anticardiolipin antibodies in the patient's blood sample.
      - aCL IgG (double precision): The measured level of immunoglobulin G anticardiolipin antibodies in the patient's blood sample.
      - aCL IgM (double precision): The measured level of immunoglobulin M anticardiolipin antibodies in the patient's blood sample.
      - ana (bigint): The measured level or titer of antinuclear antibodies in the patient's blood sample.
      - ANA Pattern (text): The staining pattern observed in the antinuclear antibody (ANA) immunofluorescence test.
      - diagnosis (text): The clinical diagnosis assigned to the patient, identifying the primary condition or disease category.
      - Examination Date (text): The date on which the patient's clinical examination or laboratory test was performed.
      - id (bigint): The unique system identifier for each patient record in the dataset.
      - kct (text): The result of the kaolin clotting time (KCT) coagulation test, used to evaluate intrinsic pathway clotting.
      - lac (text): The result of the lupus anticoagulant (LAC) laboratory test used to assess clotting risk.
      - rvvt (text): The result of the Russell's viper venom time (RVVT) coagulation test, used to detect lupus anticoagulant activity.
      - symptoms (text): Free-text description of the clinical symptoms reported or observed for the patient.
      - thrombosis (bigint): The severity grade of thrombosis observed in the patient, recorded as an ordinal category.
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
      - id: lab_record_count
        expr: "COUNT(*)"
        synonyms: [number of lab tests, test count, lab results volume]
        desc: "Total number of laboratory result records."
      - id: distinct_patient_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [unique patients, patients tested, patient count]
        desc: "Number of distinct patients with at least one laboratory record."
      - id: avg_anti_dsdna_ii
        expr: "AVG(\"DNA-II\")"
        synonyms: [average anti-dsDNA, mean DNA-II, avg anti-dsDNA II]
        desc: "Average numeric result of the second anti-double-stranded DNA antibody test."
      - id: avg_c4
        expr: "AVG(c4)"
        synonyms: [mean C4, avg complement C4, C4 level]
        desc: "Average serum level of complement component C4."
      - id: avg_c3
        expr: "AVG(c3)"
        synonyms: [mean C3, avg complement C3, C3 level]
        desc: "Average serum level of complement component C3."
      - id: avg_crp
        expr: "AVG(CASE WHEN crp REGEXP '^[0-9]+(\\.[0-9]+)?$' THEN CAST(crp AS REAL) END)"
        synonyms: [mean CRP, avg CRP, inflammation marker average]
        desc: "Average serum C-reactive protein level, computed only over records where the stored text is a valid number."
      - id: avg_igm
        expr: "AVG(igm)"
        synonyms: [mean IgM, avg IgM, IgM level]
        desc: "Average serum immunoglobulin M concentration."
      - id: avg_iga
        expr: "AVG(iga)"
        synonyms: [mean IgA, avg IgA, IgA level]
        desc: "Average serum immunoglobulin A concentration."
      - id: avg_igg
        expr: "AVG(igg)"
        synonyms: [mean IgG, avg IgG, IgG level]
        desc: "Average serum immunoglobulin G concentration."
      - id: avg_tat
        expr: "AVG(tat)"
        synonyms: [mean TAT, avg thrombin-antithrombin, thrombin generation average]
        desc: "Average level of thrombin-antithrombin complex, a marker of thrombin generation."
      - id: avg_tat2
        expr: "AVG(tat2)"
        synonyms: [mean TAT2, secondary TAT average, avg thrombin complex 2]
        desc: "Average thrombin-antithrombin complex level from the secondary coagulation assessment."
      - id: avg_pic
        expr: "AVG(pic)"
        synonyms: [mean PIC, avg plasmin complex, fibrinolysis marker average]
        desc: "Average level of plasmin-alpha2-plasmin inhibitor complex, a marker of fibrinolytic activation."
      - id: avg_fibrinogen
        expr: "AVG(fg)"
        synonyms: [mean fibrinogen, avg FG, fibrinogen level]
        desc: "Average plasma fibrinogen concentration."
      - id: avg_aptt
        expr: "AVG(aptt)"
        synonyms: [mean aPTT, avg APTT, intrinsic pathway clotting time]
        desc: "Average activated partial thromboplastin time in seconds."
      - id: avg_prothrombin_time
        expr: "AVG(pt)"
        synonyms: [mean PT, avg prothrombin time, anticoagulation time]
        desc: "Average prothrombin time in seconds, used to monitor anticoagulation."
      - id: avg_platelets
        expr: "AVG(plt)"
        synonyms: [mean platelets, avg PLT, platelet count average]
        desc: "Average number of platelets in the blood."
      - id: low_platelet_count
        expr: "SUM(CASE WHEN plt < 100 THEN 1 ELSE 0 END)"
        synonyms: [thrombocytopenia count, low PLT records, low platelets]
        desc: "Number of records with platelet count below 100, indicating possible bleeding risk."
      - id: avg_hematocrit
        expr: "AVG(hct)"
        synonyms: [mean HCT, avg hematocrit, packed cell volume]
        desc: "Average percentage of blood volume occupied by red blood cells."
      - id: avg_hemoglobin
        expr: "AVG(hgb)"
        synonyms: [mean HGB, avg hemoglobin, hemoglobin level]
        desc: "Average hemoglobin concentration in the blood."
      - id: avg_rbc
        expr: "AVG(rbc)"
        synonyms: [mean RBC, avg red cells, erythrocyte count]
        desc: "Average number of red blood cells per unit volume of blood."
      - id: avg_wbc
        expr: "AVG(wbc)"
        synonyms: [mean WBC, avg white cells, leukocyte count]
        desc: "Average number of white blood cells per unit volume of blood."
      - id: avg_glucose
        expr: "AVG(glu)"
        synonyms: [mean glucose, avg GLU, blood sugar average]
        desc: "Average blood glucose concentration."
      - id: high_glucose_count
        expr: "SUM(CASE WHEN glu >= 200 THEN 1 ELSE 0 END)"
        synonyms: [hyperglycemia count, elevated glucose records, high blood sugar]
        desc: "Number of records with blood glucose at or above 200, a screening threshold for hyperglycemia."
      - id: avg_cpk
        expr: "AVG(cpk)"
        synonyms: [mean CPK, avg creatine kinase, muscle damage marker]
        desc: "Average creatine phosphokinase level, a marker of muscle and myocardial injury."
      - id: avg_triglycerides
        expr: "AVG(tg)"
        synonyms: [mean triglycerides, avg TG, lipid level]
        desc: "Average blood triglyceride concentration."
      - id: avg_total_cholesterol
        expr: "AVG(\"T-CHO\")"
        synonyms: [mean cholesterol, avg T-CHO, cardiovascular lipid average]
        desc: "Average total serum cholesterol concentration."
      - id: avg_total_bilirubin
        expr: "AVG(\"T-BIL\")"
        synonyms: [mean bilirubin, avg T-BIL, liver bilirubin]
        desc: "Average total serum bilirubin concentration, used to evaluate liver function and hemolysis."
      - id: avg_creatinine
        expr: "AVG(cre)"
        synonyms: [mean creatinine, avg CRE, kidney function marker]
        desc: "Average serum creatinine concentration, a primary marker of kidney filtration."
      - id: avg_blood_urea_nitrogen
        expr: "AVG(un)"
        synonyms: [mean BUN, avg urea nitrogen, kidney urea average]
        desc: "Average blood urea nitrogen concentration."
      - id: avg_uric_acid
        expr: "AVG(ua)"
        synonyms: [mean uric acid, avg UA, gout risk marker]
        desc: "Average serum uric acid concentration."
      - id: avg_albumin
        expr: "AVG(alb)"
        synonyms: [mean albumin, avg ALB, nutritional status marker]
        desc: "Average serum albumin concentration."
      - id: avg_total_protein
        expr: "AVG(tp)"
        synonyms: [mean total protein, avg TP, serum protein average]
        desc: "Average total serum protein concentration."
      - id: avg_alkaline_phosphatase
        expr: "AVG(alp)"
        synonyms: [mean ALP, avg alkaline phosphatase, liver bone enzyme]
        desc: "Average alkaline phosphatase enzyme level."
      - id: avg_ldh
        expr: "AVG(ldh)"
        synonyms: [mean LDH, avg lactate dehydrogenase, tissue damage marker]
        desc: "Average lactate dehydrogenase enzyme level, a nonspecific marker of tissue damage and hemolysis."
      - id: avg_alt
        expr: "AVG(gpt)"
        synonyms: [mean ALT, avg GPT, liver enzyme ALT]
        desc: "Average alanine aminotransferase (GPT) level, a liver enzyme."
      - id: avg_ast
        expr: "AVG(got)"
        synonyms: [mean AST, avg GOT, liver muscle enzyme AST]
        desc: "Average aspartate aminotransferase (GOT) level, a liver and muscle enzyme."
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
      - id: anti_dna_result
        type: derived
        logic: "dna"
        synonyms: [anti-DNA, DNA antibody result, dsDNA screen]
        role: SliceKey
      - id: anti_centromere_result
        type: derived
        logic: "centromea"
        synonyms: [centromere antibody, ACA result, limited scleroderma marker]
        role: SliceKey
      - id: anti_ssb_result
        type: derived
        logic: "ssb"
        synonyms: [anti-La result, SSB antibody, Sjogren SSB]
        role: SliceKey
      - id: anti_ssa_result
        type: derived
        logic: "ssa"
        synonyms: [anti-Ro result, SSA antibody, Sjogren SSA]
        role: SliceKey
      - id: anti_scl70_result
        type: derived
        logic: "sc170"
        synonyms: [anti-topoisomerase I, Scl-70 result, diffuse scleroderma marker]
        role: SliceKey
      - id: anti_smith_result
        type: derived
        logic: "sm"
        synonyms: [anti-Sm result, Smith antibody, lupus specific marker]
        role: SliceKey
      - id: anti_rnp_result
        type: derived
        logic: "rnp"
        synonyms: [U1 RNP result, RNP antibody, mixed connective tissue marker]
        role: SliceKey
      - id: rheumatoid_factor_result
        type: derived
        logic: "rf"
        synonyms: [RF result, rheumatoid factor, RA factor]
        role: SliceKey
      - id: ra_antibody_result
        type: derived
        logic: "ra"
        synonyms: [RA autoantibody, rheumatoid arthritis antibody, RA test result]
        role: SliceKey
      - id: urine_protein_result
        type: derived
        logic: "\"U-PRO\""
        synonyms: [urine protein, proteinuria result, U-PRO]
        role: SliceKey
      - id: platelet_band
        type: derived
        logic: "CASE WHEN plt IS NULL THEN 'Unknown' WHEN plt < 100 THEN 'Low' WHEN plt <= 400 THEN 'Normal' ELSE 'High' END"
        synonyms: [platelet category, PLT band, platelet status group]
        role: SliceKey
      - id: glucose_band
        type: derived
        logic: "CASE WHEN glu IS NULL THEN 'Unknown' WHEN glu < 100 THEN 'Normal' WHEN glu < 200 THEN 'Elevated' ELSE 'High' END"
        synonyms: [glucose category, blood sugar band, glycemic status group]
        role: SliceKey
      - id: test_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(date))"
        synonyms: [lab year, year of test, test date year]
        role: MeasureCandidate
      - id: test_month
        type: derived
        logic: "EXTRACT(MONTH FROM DATE(date))"
        synonyms: [lab month, month of test, test date month]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - alb (double precision): Serum albumin concentration, reflecting nutritional status, liver synthetic function, and inflammation.
      - alp (bigint): Alkaline phosphatase enzyme level, used to evaluate liver and bone disorders.
      - aptt (bigint): Activated partial thromboplastin time, the time in seconds for blood to clot in an intrinsic pathway assay.
      - c3 (bigint): Serum level of complement component C3, used to assess complement system activation and immune-mediated disease activity.
      - c4 (bigint): Serum level of complement component C4, used to assess complement system activation and immune-mediated disease activity.
      - centromea (text): Result of the anti-centromere antibody test, used to help identify limited systemic sclerosis.
      - cpk (bigint): Creatine phosphokinase level, an enzyme marker of muscle damage and myocardial injury.
      - cre (double precision): Serum creatinine concentration, the primary marker used to estimate kidney filtration function.
      - crp (text): Serum C-reactive protein level, a nonspecific marker of systemic inflammation and infection.
      - date (text): Date on which the laboratory test was performed or the record was collected.
      - dna (text): Result of the anti-DNA antibody test, typically reported as a qualitative or titer value for autoimmune disease screening.
      - DNA-II (bigint): Numeric result of the second anti-double-stranded DNA (anti-dsDNA) antibody test, used in evaluating systemic lupus erythematosus.
      - fg (double precision): Plasma fibrinogen concentration, a clotting factor used to assess bleeding and thrombotic risk and inflammation.
      - glu (bigint): Blood glucose concentration, used to screen for and monitor diabetes and glycemic control.
      - got (bigint) [unit: U/L]: Aspartate aminotransferase level, a liver and muscle enzyme used to detect tissue injury.
      - gpt (bigint) [unit: U/L]: Alanine aminotransferase level, a liver enzyme used to detect hepatocellular injury.
      - hct (double precision) [unit: %]: Percentage of blood volume occupied by red blood cells, used to assess anemia and hydration status.
      - hgb (double precision): Concentration of hemoglobin in the blood, used to detect and monitor anemia.
      - id (bigint): Unique identifier for the laboratory record, linking test results to an individual patient.
      - iga (bigint): Serum immunoglobulin A concentration, reflecting mucosal immune function.
      - igg (bigint): Serum immunoglobulin G concentration, reflecting long-term humoral immunity.
      - igm (bigint): Serum immunoglobulin M concentration, reflecting early-phase humoral immune response.
      - ldh (bigint): Lactate dehydrogenase enzyme level, a nonspecific marker of tissue damage and hemolysis.
      - pic (bigint): Level of plasmin-alpha2-plasmin inhibitor complex, a marker of fibrinolytic system activation.
      - plt (bigint): Number of platelets in the blood, used to assess clotting capacity and bleeding risk.
      - pt (double precision): Prothrombin time, the time in seconds for blood to clot in an extrinsic pathway assay, used to monitor anticoagulation.
      - ra (text): Result of a rheumatoid arthritis-associated autoantibody test, used to support rheumatoid arthritis evaluation.
      - rbc (double precision): Number of red blood cells per unit volume of blood, used to evaluate oxygen-carrying capacity.
      - rf (text): Result of the rheumatoid factor test, an autoantibody used to support the diagnosis of rheumatoid arthritis and related conditions.
      - rnp (text): Result of the anti-RNP (anti-U1 ribonucleoprotein) antibody test, used in evaluating mixed connective tissue disease and lupus.
      - sc170 (text): Result of the anti-Scl-70 (anti-topoisomerase I) antibody test, used in evaluating diffuse systemic sclerosis.
      - sm (text): Result of the anti-Smith (anti-Sm) antibody test, a highly specific marker for systemic lupus erythematosus.
      - ssa (text): Result of the anti-SSA (anti-Ro) antibody test, used in evaluating Sjögren's syndrome and lupus.
      - ssb (text): Result of the anti-SSB (anti-La) antibody test, used in evaluating Sjögren's syndrome and lupus.
      - T-BIL (double precision): Total serum bilirubin concentration, used to evaluate liver function and hemolysis.
      - T-CHO (bigint): Total serum cholesterol concentration, used to assess cardiovascular risk.
      - tat (bigint): Level of thrombin-antithrombin complex, a marker of in vivo thrombin generation and coagulation activation.
      - tat2 (bigint): Level of thrombin-antithrombin complex from a secondary coagulation assessment, indicating thrombin generation activity.
      - tg (bigint): Blood triglyceride concentration, a lipid measure used to assess cardiovascular risk.
      - tp (double precision): Total serum protein concentration, reflecting nutritional status and liver and kidney function.
      - U-PRO (text): Qualitative result of the urine protein test, used to screen for proteinuria and kidney dysfunction.
      - ua (double precision): Serum uric acid concentration, used to evaluate gout risk and kidney function.
      - un (bigint): Blood urea nitrogen concentration, used to assess kidney function and protein metabolism.
      - wbc (double precision): Number of white blood cells per unit volume of blood, used to assess immune status and infection or inflammation.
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
        synonyms: [number of patients, cohort size, total patients, patient total]
        desc: "Count of distinct patient records in the registry."
      - id: female_patient_count
        expr: "COUNT(DISTINCT CASE WHEN sex = 'F' THEN id END)"
        synonyms: [female patients, number of women, female cohort count]
        desc: "Count of patients whose recorded sex is F."
      - id: male_patient_count
        expr: "COUNT(DISTINCT CASE WHEN sex = 'M' THEN id END)"
        synonyms: [male patients, number of men, male cohort count]
        desc: "Count of patients whose recorded sex is M."
      - id: female_patient_pct
        expr: "COUNT(DISTINCT CASE WHEN sex = 'F' THEN id END) * 1.0 / NULLIF(COUNT(DISTINCT id), 0)"
        synonyms: [percent female, female share, female ratio]
        desc: "Share of patients recorded as female, as a fraction of all patients."
      - id: admitted_patient_count
        expr: "COUNT(DISTINCT CASE WHEN admission = '+' THEN id END)"
        synonyms: [hospitalized patients, admitted count, inpatients]
        desc: "Count of distinct patients with an admission flag indicating admission (assumed '+' value)."
      - id: admission_rate
        expr: "COUNT(DISTINCT CASE WHEN admission = '+' THEN id END) * 1.0 / NULLIF(COUNT(DISTINCT id), 0)"
        synonyms: [admission percentage, hospitalization rate, percent admitted]
        desc: "Proportion of distinct patients flagged as admitted (assumed '+' value) out of all patients."
      - id: distinct_diagnosis_count
        expr: "COUNT(DISTINCT diagnosis)"
        synonyms: [unique diagnoses, diagnosis variety, number of conditions]
        desc: "Number of unique diagnosis codes or conditions recorded in the registry."
      - id: average_age_at_first_event
        expr: "AVG(EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))))"
        synonyms: [mean age, average patient age, avg age at first date]
        desc: "Mean age in years of patients on their first recorded event date, derived from birthday and First Date (expects ISO-format dates)."
      - id: patients_first_event_per_year
        expr: "COUNT(DISTINCT id)"
        synonyms: [new patients by year, yearly enrollments, intake count]
        desc: "Distinct patient count with a first event date, intended for use with the First Event Year dimension."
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
      - id: patient_id
        type: derived
        logic: "id"
        synonyms: [record id, patient key, surrogate key]
        role: MeasureCandidate
      - id: sex_category
        type: derived
        logic: "CASE WHEN sex = 'F' THEN 'Female' WHEN sex = 'M' THEN 'Male' ELSE 'Unknown' END"
        synonyms: [gender, biological sex, patient sex]
        role: SliceKey
      - id: diagnosis_name
        type: derived
        logic: "diagnosis"
        synonyms: [condition, diagnosis code, clinical diagnosis, disease]
        role: SliceKey
      - id: admission_status
        type: derived
        logic: "CASE WHEN admission = '+' THEN 'Admitted' WHEN admission = '-' THEN 'Not Admitted' ELSE 'Unknown' END"
        synonyms: [admitted flag, hospitalization status, inpatient status]
        role: SliceKey
      - id: first_event_date
        type: derived
        logic: "DATE(\"First Date\")"
        synonyms: [first visit date, index date, first recorded date]
        role: TimeIndex
      - id: first_event_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(\"First Date\"))"
        synonyms: [enrollment year, intake year, index year]
        role: MeasureCandidate
      - id: first_event_quarter
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(\"First Date\")) || '-Q' || EXTRACT(QUARTER FROM DATE(\"First Date\"))"
        synonyms: [enrollment quarter, intake quarter]
        role: SliceKey
      - id: birth_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(birthday))"
        synonyms: [year of birth, birth cohort year]
        role: MeasureCandidate
      - id: age_at_first_event
        type: derived
        logic: "EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday)))"
        synonyms: [age, patient age, age in years]
        role: MeasureCandidate
      - id: age_band
        type: derived
        logic: "CASE WHEN EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))) < 18 THEN '0-17' WHEN EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))) BETWEEN 18 AND 39 THEN '18-39' WHEN EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))) BETWEEN 40 AND 59 THEN '40-59' WHEN EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))) BETWEEN 60 AND 74 THEN '60-74' ELSE '75+' END"
        synonyms: [age group, age range, age category]
        role: SliceKey
      - id: age_group_pediatric_adult
        type: derived
        logic: "CASE WHEN EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))) < 18 THEN 'Pediatric' ELSE 'Adult' END"
        synonyms: [child or adult, pediatric flag, patient population group]
        role: SliceKey
      - id: description_text
        type: derived
        logic: "description"
        synonyms: [notes, record notes, narrative]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - admission (text): Information about the patient's admission event, such as admission type or status, recorded for the encounter.
      - birthday (text): The date of birth of the individual, used to derive age and demographic information.
      - description (text): Free-text narrative providing additional detail about the record.
      - diagnosis (text): The clinical diagnosis or condition assigned to the patient during an encounter.
      - First Date (text): The date of the first recorded event or occurrence for the associated record.
      - id (bigint): The unique identifier for each record in the dataset.
      - sex (text): The biological sex of the individual as recorded in the source system.
        values: 'F' (1,023) = Female patient; 'M' (202) = Male patient; '' (13)
    joins:
      - target_table: Examination
        condition: "LEFT JOIN examination ON patient.id = examination.id"
        cardinality: many_to_one
      - target_table: Laboratory
        condition: "LEFT JOIN laboratory ON patient.id = laboratory.id"
        cardinality: many_to_one
