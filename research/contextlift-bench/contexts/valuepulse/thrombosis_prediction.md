semantic_models:
  - table_name: Examination
    name: "Patient Clinical Examination Records"
    type: Physical Table
    measures:
      - id: aCL IgA
        expr: "AVG(\"aCL IgA\")"
        synonyms: [anticardiolipin IgA, aCL IgA level, IgA anticardiolipin antibody]
        desc: "The measured level of immunoglobulin A anticardiolipin antib..."
      - id: ana
        expr: "AVG(ana)"
        synonyms: [antinuclear antibody level, ANA titer, ANA test value]
        desc: "The antinuclear antibody (ANA) test value, indicating the le..."
      - id: aCL IgM
        expr: "AVG(\"aCL IgM\")"
        synonyms: [anticardiolipin IgM, aCL IgM level, IgM anticardiolipin antibody]
        desc: "The measured level of immunoglobulin M anticardiolipin antib..."
      - id: aCL IgG
        expr: "AVG(\"aCL IgG\")"
        synonyms: [anticardiolipin IgG, aCL IgG level, IgG anticardiolipin antibody]
        desc: "The measured level of immunoglobulin G anticardiolipin antib..."
      - id: examination_record_count
        expr: "COUNT(id)"
        synonyms: [number of examinations, exam count, total examinations]
        desc: "Total number of patient examination records."
      - id: unique_patient_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [distinct patients, unique examinations]
        desc: "Number of distinct examination identifiers, used as a proxy ..."
      - id: avg_acl_igg_level
        expr: "AVG(\"aCL IgG\")"
        synonyms: [mean aCL IgG, average anticardiolipin IgG, avg IgG antibody level]
        desc: "Average measured level of immunoglobulin G anticardiolipin a..."
      - id: avg_acl_igm_level
        expr: "AVG(\"aCL IgM\")"
        synonyms: [mean aCL IgM, average anticardiolipin IgM, avg IgM antibody level]
        desc: "Average measured level of immunoglobulin M anticardiolipin a..."
      - id: avg_acl_iga_level
        expr: "AVG(\"aCL IgA\")"
        synonyms: [mean aCL IgA, average anticardiolipin IgA, avg IgA antibody level]
        desc: "Average measured level of immunoglobulin A anticardiolipin a..."
      - id: avg_ana_value
        expr: "AVG(ana)"
        synonyms: [mean ANA, average antinuclear antibody, avg ANA level]
        desc: "Average antinuclear antibody (ANA) test value indicating aut..."
      - id: max_acl_igg_level
        expr: "MAX(\"aCL IgG\")"
        synonyms: [peak aCL IgG, highest IgG level]
        desc: "Highest recorded aCL IgG level across examinations."
      - id: thrombosis_positive_count
        expr: "COUNT(CASE WHEN thrombosis > 0 THEN id END)"
        synonyms: [thrombosis cases, positive thrombosis records, clotting cases]
        desc: "Number of examination records with a thrombosis severity gra..."
      - id: thrombosis_positive_rate
        expr: "COUNT(CASE WHEN thrombosis > 0 THEN id END) * 1.0 / NULLIF(COUNT(id), 0)"
        synonyms: [thrombosis prevalence, thrombosis rate, percent thrombosis positive]
        desc: "Share of examination records with a thrombosis severity grad..."
    dimensions:
      - id: thrombosis
        type: physical
        column: "thrombosis"
        column_in_sql: "thrombosis"
        synonyms: [thrombosis severity, clotting grade, thrombosis level]
        role: MeasureCandidate
      - id: diagnosis
        type: physical
        column: "diagnosis"
        column_in_sql: "diagnosis"
        synonyms: [clinical diagnosis, medical condition, disease classification]
        role: SliceKey
      - id: ANA Pattern
        type: physical
        column: "ANA Pattern"
        column_in_sql: "ANA Pattern"
        synonyms: [antinuclear antibody pattern, ANA staining pattern, immunofluorescence pattern]
        role: SliceKey
      - id: thrombosis_severity_grade
        type: derived
        logic: "thrombosis"
        synonyms: [thrombosis grade, clotting severity, thrombosis level]
        role: MeasureCandidate
      - id: thrombosis_status_group
        type: derived
        logic: "CASE WHEN thrombosis = 0 THEN 'No Thrombosis' ELSE 'Thrombosis Present' END"
        synonyms: [thrombosis flag, thrombosis category, clotting status]
        role: SliceKey
      - id: ana_pattern
        type: derived
        logic: "\"ANA Pattern\""
        synonyms: [ANA staining pattern, antinuclear pattern, autoantibody pattern]
        role: SliceKey
      - id: lupus_anticoagulant_result
        type: derived
        logic: "lac"
        synonyms: [LAC result, lupus anticoagulant, LAC test outcome]
        role: SliceKey
      - id: rvvt_result
        type: derived
        logic: "rvvt"
        synonyms: [Russell viper venom time, RVVT test outcome, viper venom result]
        role: SliceKey
      - id: kct_result
        type: derived
        logic: "kct"
        synonyms: [kaolin clotting time, KCT test outcome, intrinsic pathway result]
        role: SliceKey
      - id: symptoms
        type: physical
        column: "symptoms"
        column_in_sql: "symptoms"
        synonyms: [clinical symptoms, reported symptoms, symptom notes]
        role: SliceKey
      - id: examination_year
        type: derived
        logic: "SUBSTRING(\"Examination Date\", 1, 4)"
        synonyms: [exam year, year of examination, examination yr]
        role: SliceKey
      - id: examination_month
        type: derived
        logic: "SUBSTRING(\"Examination Date\", 1, 7)"
        synonyms: [exam month, examination period, monthly cohort]
        role: SliceKey
      - id: examination_record_id
        type: derived
        logic: "id"
        synonyms: [record ID, exam ID, examination key]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - aCL IgA (bigint)
      - aCL IgG (double precision)
      - aCL IgM (double precision)
      - ana (bigint)
      - ANA Pattern (text)
      - diagnosis (text)
      - Examination Date (text)
      - id (bigint)
      - kct (text)
      - lac (text)
      - rvvt (text)
      - symptoms (text)
      - thrombosis (bigint)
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
        synonyms: [anti-dsDNA antibody, anti-dsDNA II, dsDNA antibody level]
        desc: "Result of the second-generation anti-double-stranded DNA (an..."
      - id: c4
        expr: "AVG(c4)"
        synonyms: [complement C4, C4 level, complement component 4]
        desc: "Serum level of complement component C4, used to evaluate com..."
      - id: c3
        expr: "AVG(c3)"
        synonyms: [complement C3, C3 level, complement component 3]
        desc: "Serum level of complement component C3, used to evaluate com..."
      - id: igm
        expr: "AVG(igm)"
        synonyms: [immunoglobulin M, IgM level, serum IgM]
        desc: "Serum level of immunoglobulin M, the first antibody produced..."
      - id: iga
        expr: "AVG(iga)"
        synonyms: [immunoglobulin A, IgA level, serum IgA]
        desc: "Serum level of immunoglobulin A, an antibody important for m..."
      - id: igg
        expr: "AVG(igg)"
        synonyms: [immunoglobulin G, IgG level, serum IgG]
        desc: "Serum level of immunoglobulin G, the most abundant antibody ..."
      - id: tat2
        expr: "AVG(tat2)"
        synonyms: [thrombin-antithrombin complex 2, TAT level (repeat), coagulation activation marker]
        desc: "Secondary measurement of thrombin-antithrombin complex (TAT)..."
      - id: tat
        expr: "AVG(tat)"
        synonyms: [thrombin-antithrombin complex, TAT level, thrombin generation marker]
        desc: "Level of thrombin-antithrombin complex (TAT), a marker of th..."
      - id: pic
        expr: "AVG(pic)"
        synonyms: [plasmin-alpha2-plasmin inhibitor complex, PIC level, fibrinolysis marker]
        desc: "Level of plasmin-alpha2-plasmin inhibitor complex (PIC), a m..."
      - id: fg
        expr: "AVG(fg)"
        synonyms: [fibrinogen level, factor I, clotting factor]
        desc: "Blood concentration of fibrinogen, a clotting protein used t..."
      - id: aptt
        expr: "AVG(aptt)"
        synonyms: [aPTT, partial thromboplastin time, clotting time]
        desc: "Activated partial thromboplastin time, the time in seconds f..."
      - id: pt
        expr: "AVG(pt)"
        synonyms: [prothrombin time, PT/INR, clotting time]
        desc: "Prothrombin time, the time in seconds for blood to clot via ..."
      - id: plt
        expr: "AVG(plt)"
        synonyms: [PLT, platelets, thrombocyte count]
        desc: "Number of platelets in the blood, used to assess clotting ca..."
      - id: hct
        expr: "AVG(hct)"
        synonyms: [HCT, packed cell volume, red cell volume percentage]
        desc: "Percentage of blood volume occupied by red blood cells, used..."
      - id: hgb
        expr: "AVG(hgb)"
        synonyms: [HGB, Hb, blood hemoglobin]
        desc: "Concentration of hemoglobin in the blood, the protein that c..."
      - id: rbc
        expr: "AVG(rbc)"
        synonyms: [RBC, erythrocyte count, red cell count]
        desc: "Number of red blood cells per unit volume of blood, used to ..."
      - id: wbc
        expr: "AVG(wbc)"
        synonyms: [WBC, leukocyte count, white cell count]
        desc: "Number of white blood cells per unit volume of blood, used t..."
      - id: glu
        expr: "AVG(glu)"
        synonyms: [blood sugar, GLU, fasting glucose]
        desc: "Blood glucose concentration, used to screen for and monitor ..."
      - id: cpk
        expr: "AVG(cpk)"
        synonyms: [creatine kinase, CK, creatine phosphokinase]
        desc: "Concentration of creatine phosphokinase, an enzyme released ..."
      - id: tg
        expr: "AVG(tg)"
        synonyms: [TG, serum triglycerides, blood fats]
        desc: "Blood concentration of triglycerides, a lipid measured to as..."
      - id: T-CHO
        expr: "AVG(\"T-CHO\")"
        synonyms: [TC, serum cholesterol, total CHO]
        desc: "Total cholesterol concentration in the blood, used to assess..."
      - id: T-BIL
        expr: "AVG(\"T-BIL\")"
        synonyms: [TBIL, serum bilirubin, total bile pigment]
        desc: "Total bilirubin concentration in the blood, used to evaluate..."
      - id: cre
        expr: "AVG(cre)"
        synonyms: [CRE, serum creatinine, Cr]
        desc: "Blood creatinine concentration, a waste product used to esti..."
      - id: un
        expr: "AVG(un)"
        synonyms: [BUN, blood urea nitrogen, urea]
        desc: "Blood urea nitrogen (BUN) concentration, used to assess kidn..."
      - id: ua
        expr: "AVG(ua)"
        synonyms: [UA, serum urate, blood uric acid]
        desc: "Blood uric acid concentration, used to evaluate conditions s..."
      - id: alb
        expr: "AVG(alb)"
        synonyms: [ALB, serum albumin, plasma albumin]
        desc: "Blood concentration of albumin, the main plasma protein refl..."
      - id: tp
        expr: "AVG(tp)"
        synonyms: [TP, serum total protein, total plasma protein]
        desc: "Total protein concentration in the blood, reflecting nutriti..."
      - id: alp
        expr: "AVG(alp)"
        synonyms: [alkaline phosphatase, ALKP, alk phos]
        desc: "Alkaline phosphatase enzyme level in the blood, used to eval..."
      - id: ldh
        expr: "AVG(ldh)"
        synonyms: [lactate dehydrogenase, LD, LDH level]
        desc: "Lactate dehydrogenase enzyme level in the blood, a general m..."
      - id: gpt
        expr: "AVG(gpt)"
        synonyms: [ALT, alanine aminotransferase, SGPT]
        desc: "Alanine aminotransferase (ALT/GPT) enzyme level in the blood..."
      - id: got
        expr: "AVG(got)"
        synonyms: [AST, aspartate aminotransferase, SGOT]
        desc: "Aspartate aminotransferase (AST/GOT) enzyme level in the blo..."
      - id: lab_test_count
        expr: "COUNT(\"id\")"
        synonyms: [number of lab tests, test volume, lab record count]
        desc: "Number of laboratory test records."
      - id: distinct_lab_dates
        expr: "COUNT(DISTINCT \"date\")"
        synonyms: [unique test dates, lab days]
        desc: "Number of distinct dates on which laboratory tests were reco..."
      - id: avg_anti_dsdna_ii
        expr: "AVG(\"DNA-II\")"
        synonyms: [average anti-dsDNA, avg DNA-II, mean anti-dsDNA level]
        desc: "Average result of the second-generation anti-double-stranded..."
      - id: avg_c4
        expr: "AVG(\"c4\")"
        synonyms: [mean C4, average C4 level]
        desc: "Average serum level of complement component C4."
      - id: avg_c3
        expr: "AVG(\"c3\")"
        synonyms: [mean C3, average C3 level]
        desc: "Average serum level of complement component C3."
      - id: avg_igm
        expr: "AVG(\"igm\")"
        synonyms: [mean IgM, average IgM level]
        desc: "Average serum level of immunoglobulin M."
      - id: avg_iga
        expr: "AVG(\"iga\")"
        synonyms: [mean IgA, average IgA level]
        desc: "Average serum level of immunoglobulin A."
      - id: avg_igg
        expr: "AVG(\"igg\")"
        synonyms: [mean IgG, average IgG level]
        desc: "Average serum level of immunoglobulin G."
      - id: avg_tat
        expr: "AVG(\"tat\")"
        synonyms: [average TAT, mean thrombin-antithrombin complex, thrombin generation marker]
        desc: "Average level of thrombin-antithrombin complex (TAT), a mark..."
      - id: avg_tat2
        expr: "AVG(\"tat2\")"
        synonyms: [average TAT2, secondary TAT]
        desc: "Average of the secondary thrombin-antithrombin complex (TAT)..."
      - id: avg_pic
        expr: "AVG(\"pic\")"
        synonyms: [average PIC, fibrinolytic activity marker]
        desc: "Average level of plasmin-alpha2-plasmin inhibitor complex (P..."
      - id: avg_fibrinogen
        expr: "AVG(\"fg\")"
        synonyms: [mean fibrinogen, average FG]
        desc: "Average blood concentration of fibrinogen."
      - id: avg_aptt
        expr: "AVG(\"aptt\")"
        synonyms: [average aPTT, mean APTT, intrinsic pathway clotting time]
        desc: "Average activated partial thromboplastin time (aPTT) in seco..."
      - id: avg_prothrombin_time
        expr: "AVG(\"pt\")"
        synonyms: [average PT, mean prothrombin time, anticoagulation monitor]
        desc: "Average prothrombin time (PT) in seconds, used to monitor an..."
      - id: avg_platelets
        expr: "AVG(\"plt\")"
        synonyms: [mean platelets, average PLT]
        desc: "Average number of platelets in the blood."
      - id: avg_hematocrit
        expr: "AVG(\"hct\")"
        synonyms: [mean hematocrit, average HCT, packed cell volume]
        desc: "Average percentage of blood volume occupied by red blood cel..."
      - id: avg_hemoglobin
        expr: "AVG(\"hgb\")"
        synonyms: [mean hemoglobin, average HGB]
        desc: "Average concentration of hemoglobin in the blood."
      - id: avg_rbc
        expr: "AVG(\"rbc\")"
        synonyms: [mean RBC, average red cell count]
        desc: "Average number of red blood cells per unit volume of blood."
      - id: avg_wbc
        expr: "AVG(\"wbc\")"
        synonyms: [mean WBC, average white cell count]
        desc: "Average number of white blood cells per unit volume of blood..."
      - id: avg_glucose
        expr: "AVG(\"glu\")"
        synonyms: [mean glucose, average blood sugar, average GLU]
        desc: "Average blood glucose concentration."
      - id: avg_cpk
        expr: "AVG(\"cpk\")"
        synonyms: [mean CPK, average creatine kinase]
        desc: "Average concentration of creatine phosphokinase (CPK)."
      - id: avg_triglycerides
        expr: "AVG(\"tg\")"
        synonyms: [mean triglycerides, average TG]
        desc: "Average blood concentration of triglycerides."
      - id: avg_total_cholesterol
        expr: "AVG(\"T-CHO\")"
        synonyms: [mean total cholesterol, average TC]
        desc: "Average total cholesterol concentration in the blood."
      - id: avg_total_bilirubin
        expr: "AVG(\"T-BIL\")"
        synonyms: [mean bilirubin, average T-BIL]
        desc: "Average total bilirubin concentration, used to evaluate live..."
      - id: avg_creatinine
        expr: "AVG(\"cre\")"
        synonyms: [mean creatinine, average CRE, kidney function marker]
        desc: "Average blood creatinine concentration, used to estimate kid..."
      - id: avg_urea_nitrogen
        expr: "AVG(\"un\")"
        synonyms: [mean BUN, average urea nitrogen]
        desc: "Average blood urea nitrogen (BUN) concentration."
      - id: avg_uric_acid
        expr: "AVG(\"ua\")"
        synonyms: [mean uric acid, average UA]
        desc: "Average blood uric acid concentration."
      - id: avg_albumin
        expr: "AVG(\"alb\")"
        synonyms: [mean albumin, average ALB]
        desc: "Average blood concentration of albumin."
      - id: avg_total_protein
        expr: "AVG(\"tp\")"
        synonyms: [mean total protein, average TP]
        desc: "Average total protein concentration in the blood."
      - id: avg_alkaline_phosphatase
        expr: "AVG(\"alp\")"
        synonyms: [mean ALP, average alkaline phosphatase]
        desc: "Average alkaline phosphatase (ALP) enzyme level."
      - id: avg_ldh
        expr: "AVG(\"ldh\")"
        synonyms: [mean LDH, average lactate dehydrogenase]
        desc: "Average lactate dehydrogenase (LDH) enzyme level, a general ..."
      - id: avg_alt
        expr: "AVG(\"gpt\")"
        synonyms: [mean ALT, average GPT, liver enzyme ALT]
        desc: "Average alanine aminotransferase (ALT/GPT) enzyme level, a m..."
      - id: avg_ast
        expr: "AVG(\"got\")"
        synonyms: [mean AST, average GOT, liver enzyme AST]
        desc: "Average aspartate aminotransferase (AST/GOT) enzyme level, a..."
      - id: elevated_alt_count
        expr: "SUM(CASE WHEN \"gpt\" > 40 THEN 1 ELSE 0 END)"
        synonyms: [abnormal ALT count, high GPT count]
        desc: "Number of tests with ALT (GPT) above 40 U/L, a common upper ..."
      - id: low_platelet_count
        expr: "SUM(CASE WHEN \"plt\" < 100 THEN 1 ELSE 0 END)"
        synonyms: [thrombocytopenia count, low PLT count]
        desc: "Number of tests with platelet count below 100, indicating th..."
      - id: abnormal_result_rate
        expr: "SUM(CASE WHEN \"gpt\" > 40 THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(\"id\"), 0)"
        synonyms: [abnormal test rate, elevated ALT percentage]
        desc: "Share of tests with ALT (GPT) above 40 U/L, as a proportion ..."
    dimensions:
      - id: dna
        type: physical
        column: "dna"
        column_in_sql: "dna"
        synonyms: [anti-DNA antibody, DNA antibody result, anti-DNA status]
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
        synonyms: [anti-SSB antibody, anti-La antibody, SSB autoantibody]
        role: SliceKey
      - id: ssa
        type: physical
        column: "ssa"
        column_in_sql: "ssa"
        synonyms: [anti-SSA antibody, anti-Ro antibody, SSA autoantibody]
        role: SliceKey
      - id: sc170
        type: physical
        column: "sc170"
        column_in_sql: "sc170"
        synonyms: [anti-Scl-70 antibody, anti-topoisomerase I antibody, SC-170 status]
        role: SliceKey
      - id: sm
        type: physical
        column: "sm"
        column_in_sql: "sm"
        synonyms: [anti-Sm antibody, anti-Smith antibody, Sm autoantibody]
        role: SliceKey
      - id: rnp
        type: physical
        column: "rnp"
        column_in_sql: "rnp"
        synonyms: [anti-RNP antibody, anti-U1-RNP antibody, RNP autoantibody]
        role: SliceKey
      - id: rf
        type: physical
        column: "rf"
        column_in_sql: "rf"
        synonyms: [RF test, RF result, rheumatoid factor status]
        role: SliceKey
      - id: ra
        type: physical
        column: "ra"
        column_in_sql: "ra"
        synonyms: [RA test result, rheumatoid arthritis antibody, RA status]
        role: SliceKey
      - id: crp
        type: physical
        column: "crp"
        column_in_sql: "crp"
        synonyms: [C-reactive protein, CRP result, inflammation marker]
        role: SliceKey
      - id: U-PRO
        type: physical
        column: "U-PRO"
        column_in_sql: "U-PRO"
        synonyms: [urinary protein, U-PRO result, proteinuria status]
        role: SliceKey
      - id: anti_dna_result
        type: derived
        logic: "\"dna\""
        synonyms: [anti-DNA status, DNA antibody result]
        role: SliceKey
      - id: anti_centromere_result
        type: derived
        logic: "\"centromea\""
        synonyms: [ACA result, centromere antibody status]
        role: SliceKey
      - id: anti_ssb_result
        type: derived
        logic: "\"ssb\""
        synonyms: [anti-La result, SSB status]
        role: SliceKey
      - id: anti_ssa_result
        type: derived
        logic: "\"ssa\""
        synonyms: [anti-Ro result, SSA status]
        role: SliceKey
      - id: anti_scl70_result
        type: derived
        logic: "\"sc170\""
        synonyms: [anti-topoisomerase I result, Scl-70 status]
        role: SliceKey
      - id: anti_smith_result
        type: derived
        logic: "\"sm\""
        synonyms: [anti-Sm result, Smith antibody status]
        role: SliceKey
      - id: anti_u1rnp_result
        type: derived
        logic: "\"rnp\""
        synonyms: [RNP antibody result, U1-RNP status]
        role: SliceKey
      - id: rheumatoid_factor_result
        type: derived
        logic: "\"rf\""
        synonyms: [RF result, rheumatoid factor status]
        role: SliceKey
      - id: ra_antibody_result
        type: derived
        logic: "\"ra\""
        synonyms: [rheumatoid arthritis antibody, RA status]
        role: SliceKey
      - id: crp_result
        type: derived
        logic: "\"crp\""
        synonyms: [CRP result, inflammation marker]
        role: SliceKey
      - id: urine_protein_result
        type: derived
        logic: "\"U-PRO\""
        synonyms: [urine protein grade, proteinuria result]
        role: SliceKey
      - id: lab_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(\"date\"))"
        synonyms: [test year, year of test]
        role: MeasureCandidate
      - id: lab_month
        type: derived
        logic: "EXTRACT(MONTH FROM DATE(\"date\"))"
        synonyms: [test month, month of test]
        role: MeasureCandidate
      - id: lab_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', DATE(\"date\"))"
        synonyms: [test period, monthly period]
        role: SliceKey
      - id: platelet_status
        type: derived
        logic: "CASE WHEN \"plt\" < 100 THEN 'Low' WHEN \"plt\" <= 400 THEN 'Normal' ELSE 'High' END"
        synonyms: [platelet category, PLT band]
        role: SliceKey
      - id: c3_status
        type: derived
        logic: "CASE WHEN \"c3\" < 90 THEN 'Low' WHEN \"c3\" <= 180 THEN 'Normal' ELSE 'High' END"
        synonyms: [C3 category, complement C3 band]
        role: SliceKey
      - id: c4_status
        type: derived
        logic: "CASE WHEN \"c4\" < 10 THEN 'Low' WHEN \"c4\" <= 40 THEN 'Normal' ELSE 'High' END"
        synonyms: [C4 category, complement C4 band]
        role: SliceKey
      - id: glucose_status
        type: derived
        logic: "CASE WHEN \"glu\" < 100 THEN 'Normal' WHEN \"glu\" < 126 THEN 'Prediabetic Range' ELSE 'Diabetic Range' END"
        synonyms: [glucose band, diabetes screening category]
        role: SliceKey
      - id: fibrinogen_status
        type: derived
        logic: "CASE WHEN \"fg\" < 200 THEN 'Low' WHEN \"fg\" <= 400 THEN 'Normal' ELSE 'High' END"
        synonyms: [fibrinogen category, clotting protein band]
        role: SliceKey
      - id: alt_status
        type: derived
        logic: "CASE WHEN \"gpt\" > 40 THEN 'Elevated' ELSE 'Normal' END"
        synonyms: [liver enzyme status, GPT flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - alb (double precision)
      - alp (bigint)
      - aptt (bigint)
      - c3 (bigint)
      - c4 (bigint)
      - centromea (text)
      - cpk (bigint)
      - cre (double precision)
      - crp (text)
      - date (text)
      - dna (text)
      - DNA-II (bigint)
      - fg (double precision)
      - glu (bigint)
      - got (bigint)
      - gpt (bigint)
      - hct (double precision)
      - hgb (double precision)
      - id (bigint)
      - iga (bigint)
      - igg (bigint)
      - igm (bigint)
      - ldh (bigint)
      - pic (bigint)
      - plt (bigint)
      - pt (double precision)
      - ra (text)
      - rbc (double precision)
      - rf (text)
      - rnp (text)
      - sc170 (text)
      - sm (text)
      - ssa (text)
      - ssb (text)
      - T-BIL (double precision)
      - T-CHO (bigint)
      - tat (bigint)
      - tat2 (bigint)
      - tg (bigint)
      - tp (double precision)
      - U-PRO (text)
      - ua (double precision)
      - un (bigint)
      - wbc (double precision)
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
        synonyms: [unique patients, cohort size, number of patients]
        desc: "Number of distinct patients in the cohort."
      - id: record_count
        expr: "COUNT(id)"
        synonyms: [row count, total records, encounter record count]
        desc: "Total number of patient records, including any repeat record..."
      - id: diagnosed_patient_count
        expr: "COUNT(DISTINCT CASE WHEN diagnosis IS NOT NULL AND TRIM(diagnosis) <> '' THEN id END)"
        synonyms: [patients with diagnosis, diagnosed cohort size]
        desc: "Number of distinct patients with a non-empty diagnosis recor..."
      - id: distinct_diagnosis_count
        expr: "COUNT(DISTINCT diagnosis)"
        synonyms: [diagnosis variety, unique diagnoses]
        desc: "Number of distinct diagnosis values in the cohort."
      - id: female_patient_count
        expr: "COUNT(DISTINCT CASE WHEN UPPER(TRIM(sex)) IN ('F', 'FEMALE') THEN id END)"
        synonyms: [female patients, women count]
        desc: "Number of distinct patients recorded as female."
      - id: male_patient_count
        expr: "COUNT(DISTINCT CASE WHEN UPPER(TRIM(sex)) IN ('M', 'MALE') THEN id END)"
        synonyms: [male patients, men count]
        desc: "Number of distinct patients recorded as male."
      - id: average_patient_age
        expr: "AVG(EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))))"
        synonyms: [mean age, avg age, age at first event]
        desc: "Average age in years of patients at their first recorded eve..."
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
        synonyms: [gender, biological sex, sex at birth]
        role: SliceKey
      - id: diagnosis_status
        type: derived
        logic: "CASE WHEN diagnosis IS NULL OR TRIM(diagnosis) = '' THEN 'Undiagnosed' ELSE 'Diagnosed' END"
        synonyms: [diagnosis flag, has diagnosis]
        role: SliceKey
      - id: sex_group
        type: derived
        logic: "CASE WHEN UPPER(TRIM(sex)) IN ('F', 'FEMALE') THEN 'Female' WHEN UPPER(TRIM(sex)) IN ('M', 'MALE') THEN 'Male' ELSE 'Unknown' END"
        synonyms: [gender group, sex category, biological sex]
        role: SliceKey
      - id: age_group
        type: derived
        logic: "CASE WHEN birthday IS NULL OR \"First Date\" IS NULL THEN 'Unknown' WHEN EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))) < 18 THEN '0-17' WHEN EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))) < 35 THEN '18-34' WHEN EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))) < 50 THEN '35-49' WHEN EXTRACT(YEAR FROM AGE(DATE(\"First Date\"), DATE(birthday))) < 65 THEN '50-64' ELSE '65+' END"
        synonyms: [age band, age bracket, age range]
        role: SliceKey
      - id: birth_decade
        type: derived
        logic: "CONCAT(FLOOR(EXTRACT(YEAR FROM DATE(birthday)) / 10) * 10, 's')"
        synonyms: [birth cohort, generation decade]
        role: SliceKey
      - id: admission_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(admission))"
        synonyms: [year admitted, admit year]
        role: MeasureCandidate
      - id: first_date_year
        type: derived
        logic: "EXTRACT(YEAR FROM DATE(\"First Date\"))"
        synonyms: [first encounter year, initial event year]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST
      - admission (text)
      - birthday (text)
      - description (text)
      - diagnosis (text)
      - First Date (text)
      - id (bigint)
      - sex (text)
    joins:
      - target_table: Examination
        condition: "LEFT JOIN examination ON patient.id = examination.id"
        cardinality: many_to_one
      - target_table: Laboratory
        condition: "LEFT JOIN laboratory ON patient.id = laboratory.id"
        cardinality: many_to_one
