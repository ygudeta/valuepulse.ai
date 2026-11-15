semantic_models:
  - table_name: Examination
    name: "Patient Clinical Examination Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - aCL IgA (bigint): anti-Cardiolipin antibody (IgA) concentration (confirmed by a person)
        observed: 806 rows, 0% empty, 52 distinct
      - aCL IgG (double precision): anti-Cardiolipin antibody (IgG); anti-Cardiolipin antibody (IgG) concentration (confirmed by a person)
        observed: 806 rows, 0% empty, 115 distinct
      - aCL IgM (double precision): anti-Cardiolipin antibody (IgM); anti-Cardiolipin antibody (IgM) concentration (confirmed by a person)
        observed: 806 rows, 0% empty, 140 distinct
      - ana (bigint): anti-nucleus antibody; anti-nucleus antibody concentration (confirmed by a person)
        observed: 806 rows, 4.7% empty, 8 distinct
      - ANA Pattern (text): pattern observed in the sheet of ANA examination (confirmed by a person)
        observed: 806 rows, 32.4% empty, 15 distinct
      - diagnosis (text): disease names (confirmed by a person)
        observed: 806 rows, 41.1% empty, 181 distinct
      - Examination Date (text): Examination Date (confirmed by a person)
        observed: 806 rows, 1.2% empty, 475 distinct
      - id (bigint): identification of the patient (confirmed by a person)
        observed: 806 rows, 4.5% empty, 763 distinct, range 14872 .. 9334040
      - kct (text): measure of degree of coagulation. Values: +: positive -: negative (confirmed by a person)
        observed: 806 rows, 81.9% empty, 2 distinct
      - lac (text): measure of degree of coagulation. Values: +: positive -: negative (confirmed by a person)
        observed: 806 rows, 72.5% empty, 2 distinct
      - rvvt (text): measure of degree of coagulation. Values: +: positive -: negative (confirmed by a person)
        observed: 806 rows, 81.9% empty, 2 distinct
      - symptoms (text): other symptoms observed (confirmed by a person)
        observed: 806 rows, 90.1% empty, 39 distinct
      - thrombosis (bigint): degree of thrombosis. Values: 0: negative (no thrombosis) 1: positive (the most serious) 2: positive (severe)3: positive (mild) (confirmed by a person)
        observed: 806 rows, 0% empty, 4 distinct
    joins:
      - target_table: Patient
        condition: "LEFT JOIN patient ON examination.id = patient.id"
        cardinality: many_to_one
    measures:
      - id: aCL IgA
        expr: "AVG(\"aCL IgA\")"
        synonyms: [anticardiolipin IgA, IgA anticardiolipin level, aCL IgA titer]
        desc: "The measured level of anticardiolipin IgA antibodies in the patient's blood, used in autoimmune assessment."
      - id: ana
        expr: "AVG(ana)"
        synonyms: [antinuclear antibody, ANA titer, ANA test value]
        desc: "The antinuclear antibody (ANA) test result level for the patient, used to screen for autoimmune conditions."
      - id: aCL IgM
        expr: "AVG(\"aCL IgM\")"
        synonyms: [anticardiolipin IgM, IgM anticardiolipin level, aCL IgM titer]
        desc: "The measured level of anticardiolipin IgM antibodies in the patient's blood, used in autoimmune assessment."
      - id: aCL IgG
        expr: "AVG(\"aCL IgG\")"
        synonyms: [anticardiolipin IgG, IgG anticardiolipin level, aCL IgG titer]
        desc: "The measured level of anticardiolipin IgG antibodies in the patient's blood, used in autoimmune and thrombosis risk assessment."
      - id: examination_count
        expr: "COUNT(*)"
        synonyms: [number of examinations, record count, total examinations]
        desc: "Total number of patient examination records."
      - id: distinct_patient_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [unique patients, patient count, number of patients]
        desc: "Number of unique patients with at least one examination record, based on the id column."
      - id: avg_acl_iga
        expr: "AVG(\"aCL IgA\")"
        synonyms: [mean aCL IgA, average anticardiolipin IgA, avg IgA level]
        desc: "Average measured anticardiolipin IgA antibody level across examinations."
      - id: avg_acl_igm
        expr: "AVG(\"aCL IgM\")"
        synonyms: [mean aCL IgM, average anticardiolipin IgM, avg IgM level]
        desc: "Average measured anticardiolipin IgM antibody level across examinations."
      - id: avg_acl_igg
        expr: "AVG(\"aCL IgG\")"
        synonyms: [mean aCL IgG, average anticardiolipin IgG, avg IgG level]
        desc: "Average measured anticardiolipin IgG antibody level across examinations, used in autoimmune and thrombosis risk assessment."
      - id: max_acl_igg
        expr: "MAX(\"aCL IgG\")"
        synonyms: [peak aCL IgG, highest IgG level]
        desc: "Highest measured anticardiolipin IgG antibody level recorded."
      - id: avg_ana_level
        expr: "AVG(ana)"
        synonyms: [mean ANA level, average ANA result, avg antinuclear antibody level]
        desc: "Average antinuclear antibody (ANA) test result level, ignoring missing values."
  - table_name: Laboratory
    name: "Patient Laboratory Test Results"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - alb (double precision) [unit: g/dL]: albumin. Values: Commonsense evidence: Normal range: 3.5 < N < 5.5 (confirmed by a person)
        observed: 13,908 rows, 20.4% empty, 39 distinct, unit g/dL
      - alp (bigint) [unit: U/L]: alkaliphophatase. Values: Commonsense evidence: Normal range: N < 300 (confirmed by a person)
        observed: 13,908 rows, 19.8% empty, 532 distinct, unit U/L
      - aptt (bigint) [unit: s]: activated partial prothrombin time. Values: Commonsense evidence: Normal range: N < 45 (confirmed by a person)
        observed: 13,908 rows, 99.6% empty, 27 distinct, unit s
      - c3 (bigint) [unit: mg/dL]: complement 3. Values: Commonsense evidence: Normal range: N > 35 (confirmed by a person)
        observed: 13,908 rows, 60.7% empty, 151 distinct, unit mg/dL
      - c4 (bigint) [unit: mg/dL]: complement 4. Values: Commonsense evidence: Normal range: N > 10 (confirmed by a person)
        observed: 13,908 rows, 60.7% empty, 62 distinct, unit mg/dL
      - centromea (text): anti-centromere. Values: Commonsense evidence: Normal range: N= -, +- (confirmed by a person)
        observed: 13,908 rows, 99.9% empty, 2 distinct
      - cpk (bigint) [unit: U/L]: creatinine phosphokinase. Values: Commonsense evidence: Normal range: N < 250 (confirmed by a person)
        observed: 13,908 rows, 63.9% empty, 463 distinct, unit U/L
      - cre (double precision) [unit: mg/dL]: creatinine. Values: Commonsense evidence: Normal range: N < 1.5 (confirmed by a person)
        observed: 13,908 rows, 19.1% empty, 65 distinct, unit mg/dL
      - crp (text) [unit: mg/dL]: C-reactive protein. Values: Commonsense evidence: Normal range: N= -, +-, or N < 1.0 (confirmed by a person)
        observed: 13,908 rows, 17.6% empty, 211 distinct, unit mg/dL
      - date (text): Date of the laboratory tests (YYMMDD) (confirmed by a person)
        observed: 13,908 rows, 0% empty, 3,723 distinct
      - dna (text): anti-DNA. Values: Commonsense evidence: Normal range: N < 8 (confirmed by a person)
        observed: 13,908 rows, 99.5% empty, 66 distinct
      - DNA-II (bigint): anti-DNA. Values: Commonsense evidence: Normal range: N < 8 (confirmed by a person)
        observed: 13,908 rows, 100% empty, 0 distinct
      - fg (double precision) [unit: mg/dL]: fibrinogen. Values: Commonsense evidence: Normal range: 150 < N < 450 (confirmed by a person)
        observed: 13,908 rows, 96.7% empty, 279 distinct, unit mg/dL
      - glu (bigint) [unit: mg/dL]: blood glucose. Values: Commonsense evidence: Normal range: N < 180 (confirmed by a person)
        observed: 13,908 rows, 87.7% empty, 208 distinct, unit mg/dL
      - got (bigint) [unit: U/L]: AST glutamic oxaloacetic transaminase. Values: Commonsense evidence: Normal range: N < 60 (confirmed by a person)
        observed: 13,908 rows, 18.9% empty, 218 distinct, unit U/L
      - gpt (bigint) [unit: U/L]: ALT glutamic pyruvic transaminase. Values: Commonsense evidence: Normal range: N < 60 (confirmed by a person)
        observed: 13,908 rows, 18.9% empty, 302 distinct, unit U/L
      - hct (double precision) [unit: %]: Hematoclit. Values: Commonsense evidence: Normal range: 29 < N < 52 (confirmed by a person)
        observed: 13,908 rows, 13.1% empty, 363 distinct, unit %
      - hgb (double precision) [unit: g/dL]: Hemoglobin. Values: Commonsense evidence: Normal range: 10 < N < 17 (confirmed by a person)
        observed: 13,908 rows, 13.1% empty, 138 distinct, unit g/dL
      - id (bigint): identification of the patient (confirmed by a person)
        observed: 13,908 rows, 0% empty, 302 distinct
      - iga (bigint) [unit: mg/dL]: Ig A. Values: Commonsense evidence: Normal range: 80 < N < 500 (confirmed by a person)
        observed: 13,908 rows, 80.7% empty, 682 distinct, unit mg/dL
      - igg (bigint) [unit: mg/dL]: Ig G. Values: Commonsense evidence: Normal range: 900 < N < 2000 (confirmed by a person)
        observed: 13,908 rows, 80.7% empty, 1,516 distinct, unit mg/dL
      - igm (bigint) [unit: mg/dL]: Ig M. Values: Commonsense evidence: Normal range: 40 < N < 400 (confirmed by a person)
        observed: 13,908 rows, 80.7% empty, 487 distinct, unit mg/dL
      - ldh (bigint) [unit: U/L]: lactate dehydrogenase. Values: Commonsense evidence: Normal range: N < 500 (confirmed by a person)
        observed: 13,908 rows, 18.7% empty, 917 distinct, unit U/L
      - pic (bigint): Measured value of the plasmin-alpha2-plasmin inhibitor complex (PIC), a marker of fibrinolytic activity.
        observed: 13,908 rows, 99.5% empty, 63 distinct
      - plt (bigint) [unit: x10^3/µL]: platelet. Values: Commonsense evidence: Normal range: 100 < N < 400 (confirmed by a person)
        observed: 13,908 rows, 18.8% empty, 657 distinct, unit x10^3/µL
      - pt (double precision) [unit: s]: prothrombin time. Values: Commonsense evidence: Normal range: N < 14 (confirmed by a person)
        observed: 13,908 rows, 95.5% empty, 104 distinct, unit s
      - ra (text): Rhuematoid Factor. Values: Commonsense evidence: Normal range: N= -, +- (confirmed by a person)
        observed: 13,908 rows, 79.5% empty, 5 distinct
      - rbc (double precision) [unit: x10^6/µL]: Red blood cell. Values: Commonsense evidence: Normal range: 3.5 < N < 6.0 (confirmed by a person)
        observed: 13,908 rows, 13.1% empty, 56 distinct, unit x10^6/µL
      - rf (text): RAHA. Values: Commonsense evidence: Normal range: N < 20 (confirmed by a person)
        observed: 13,908 rows, 76% empty, 903 distinct
      - rnp (text): anti-ribonuclear protein. Values: Commonsense evidence: Normal range: N= -, +- (confirmed by a person)
        observed: 13,908 rows, 99% empty, 8 distinct
      - sc170 (text): anti-scl70. Values: Commonsense evidence: Normal range: N= -, +- (confirmed by a person)
        observed: 13,908 rows, 99.8% empty, 5 distinct
      - sm (text): anti-SM. Values: Commonsense evidence: Normal range: N= -, +- (confirmed by a person)
        observed: 13,908 rows, 99.1% empty, 5 distinct
      - ssa (text): anti-SSA. Values: Commonsense evidence: Normal range: N= -, +- (confirmed by a person)
        observed: 13,908 rows, 99.3% empty, 7 distinct
      - ssb (text): anti-SSB. Values: Commonsense evidence: Normal range: N= -, +- (confirmed by a person)
        observed: 13,908 rows, 99.3% empty, 6 distinct
      - T-BIL (double precision) [unit: mg/dL]: total bilirubin. Values: Commonsense evidence: Normal range: N < 2.0 (confirmed by a person)
        observed: 13,908 rows, 30.8% empty, 40 distinct, unit mg/dL
      - T-CHO (bigint) [unit: mg/dL]: total cholesterol. Values: Commonsense evidence: Normal range: N < 250 (confirmed by a person)
        observed: 13,908 rows, 23.3% empty, 325 distinct, unit mg/dL
      - tat (bigint): Measured value of the thrombin-antithrombin complex (TAT) coagulation marker, indicating thrombin activity.
        observed: 13,908 rows, 99% empty, 82 distinct
      - tat2 (bigint): Measured value of the second thrombin-antithrombin complex (TAT) coagulation marker, indicating thrombin generation.
        observed: 13,908 rows, 99.1% empty, 60 distinct
      - tg (bigint) [unit: mg/dL]: triglyceride. Values: Commonsense evidence: Normal range: N < 200 (confirmed by a person)
        observed: 13,908 rows, 53.7% empty, 392 distinct, unit mg/dL
      - tp (double precision) [unit: g/dL]: total protein. Values: Commonsense evidence: Normal range: 6.0 < N < 8.5 (confirmed by a person)
        observed: 13,908 rows, 20.1% empty, 62 distinct, unit g/dL
      - U-PRO (text): proteinuria. Values: Commonsense evidence: Normal range: 0 < N < 30 (confirmed by a person)
        observed: 13,908 rows, 30.5% empty, 16 distinct
      - ua (double precision) [unit: mg/dL]: uric acid. Values: Commonsense evidence: Normal range: N > 8.0 (Male)N > 6.5 (Female) (confirmed by a person)
        observed: 13,908 rows, 20.2% empty, 132 distinct, unit mg/dL
      - un (bigint) [unit: mg/dL]: urea nitrogen. Values: Commonsense evidence: Normal range: N < 30 (confirmed by a person)
        observed: 13,908 rows, 19.2% empty, 108 distinct, unit mg/dL
      - wbc (double precision) [unit: x10^3/µL]: White blood cell. Values: Commonsense evidence: Normal range: 3.5 < N < 9.0 (confirmed by a person)
        observed: 13,908 rows, 13.1% empty, 217 distinct, unit x10^3/µL
    joins:
      - target_table: Patient
        condition: "LEFT JOIN patient ON laboratory.id = patient.id"
        cardinality: many_to_one
    measures:
      - id: DNA-II
        expr: "AVG(\"DNA-II\")"
        synonyms: [anti-dsDNA II, DNA antibody level, double-stranded DNA antibody]
        desc: "Quantitative result of the second anti-double-stranded DNA antibody test, used to assess systemic autoimmune activity."
      - id: c4
        expr: "AVG(c4)"
        synonyms: [C4 level, complement 4, C4 concentration]
        desc: "Measured serum level of complement component C4, used to assess complement system activation."
      - id: c3
        expr: "AVG(c3)"
        synonyms: [C3 level, complement 3, C3 concentration]
        desc: "Measured serum level of complement component C3, used to assess complement consumption and immune activity."
      - id: igm
        expr: "AVG(igm)"
        synonyms: [IgM level, IgM concentration, immunoglobulin M]
        desc: "Measured serum level of immunoglobulin M (IgM), the first antibody produced in an immune response."
      - id: iga
        expr: "AVG(iga)"
        synonyms: [IgA level, IgA concentration, immunoglobulin A]
        desc: "Measured serum level of immunoglobulin A (IgA), an antibody important for mucosal immunity."
      - id: igg
        expr: "AVG(igg)"
        synonyms: [IgG level, IgG concentration, immunoglobulin G]
        desc: "Measured serum level of immunoglobulin G (IgG), the most abundant antibody in circulation."
      - id: tat2
        expr: "AVG(tat2)"
        synonyms: [TAT II, thrombin-antithrombin complex 2, coagulation marker 2]
        desc: "Measured value of the second thrombin-antithrombin complex (TAT) coagulation marker, indicating thrombin generation."
      - id: tat
        expr: "AVG(tat)"
        synonyms: [thrombin-antithrombin complex, TAT level, coagulation activation marker]
        desc: "Measured value of the thrombin-antithrombin complex (TAT) coagulation marker, indicating thrombin activity."
      - id: pic
        expr: "AVG(pic)"
        synonyms: [plasmin-inhibitor complex, PIC level, fibrinolysis marker]
        desc: "Measured value of the plasmin-alpha2-plasmin inhibitor complex (PIC), a marker of fibrinolytic activity."
      - id: fg
        expr: "AVG(fg)"
        synonyms: [FG, fibrinogen level, clotting factor I]
        desc: "Measured plasma concentration of fibrinogen, a clotting protein used to assess coagulation status."
      - id: aptt
        expr: "AVG(aptt)"
        synonyms: [activated partial thromboplastin time, PTT, clotting time]
        desc: "Measured activated partial thromboplastin time, the time for blood to clot via the intrinsic pathway."
      - id: pt
        expr: "AVG(pt)"
        synonyms: [PT, prothrombin time in seconds, clotting time]
        desc: "Measured time for blood plasma to clot, used to assess extrinsic coagulation and anticoagulant therapy."
      - id: plt
        expr: "AVG(plt)"
        synonyms: [PLT, platelets, thrombocyte count]
        desc: "Measured number of platelets in the blood, used to evaluate clotting capacity and bleeding risk."
      - id: hct
        expr: "AVG(hct)"
        synonyms: [HCT, packed cell volume, red cell volume percentage]
        desc: "Measured percentage of blood volume occupied by red blood cells, used to assess anemia and hydration."
      - id: hgb
        expr: "AVG(hgb)"
        synonyms: [HGB, Hb, blood hemoglobin level]
        desc: "Measured concentration of hemoglobin in blood, used to assess oxygen-carrying capacity and anemia."
      - id: rbc
        expr: "AVG(rbc)"
        synonyms: [RBC, erythrocyte count, red cell count]
        desc: "Measured number of red blood cells in a blood sample, used to evaluate anemia and polycythemia."
      - id: wbc
        expr: "AVG(wbc)"
        synonyms: [WBC, leukocyte count, white cell count]
        desc: "Measured number of white blood cells in a blood sample, used to assess infection, inflammation, and immune function."
      - id: glu
        expr: "AVG(glu)"
        synonyms: [blood sugar, GLU, fasting glucose]
        desc: "Measured blood glucose concentration, used to screen for and monitor diabetes and glycemic control."
      - id: cpk
        expr: "AVG(cpk)"
        synonyms: [creatine kinase, CK, CPK enzyme level]
        desc: "Measured creatine phosphokinase level, an enzyme indicating muscle damage or cardiac injury."
      - id: tg
        expr: "AVG(tg)"
        synonyms: [TG, triglyceride level, blood fats]
        desc: "Measured blood triglyceride concentration, used to assess cardiovascular risk and lipid metabolism."
      - id: T-CHO
        expr: "AVG(\"T-CHO\")"
        synonyms: [TC, total CHO, serum cholesterol]
        desc: "Measured total blood cholesterol concentration, used to assess cardiovascular risk."
      - id: T-BIL
        expr: "AVG(\"T-BIL\")"
        synonyms: [TBIL, total bilirubin level, bilirubin]
        desc: "Measured total bilirubin concentration in blood, used to evaluate liver function and hemolysis."
      - id: cre
        expr: "AVG(cre)"
        synonyms: [CREA, serum creatinine, kidney function marker]
        desc: "Measured serum creatinine concentration, used to assess kidney filtration function."
      - id: un
        expr: "AVG(un)"
        synonyms: [BUN, blood urea nitrogen, urea level]
        desc: "Measured blood urea nitrogen (BUN) level, used to evaluate kidney function and hydration status."
      - id: ua
        expr: "AVG(ua)"
        synonyms: [UA, serum urate, uric acid level]
        desc: "Measured serum uric acid concentration, used to assess gout risk and purine metabolism."
      - id: alb
        expr: "AVG(alb)"
        synonyms: [ALB, serum albumin, albumin level]
        desc: "Measured serum albumin concentration, a protein used to assess nutritional status and liver or kidney function."
      - id: tp
        expr: "AVG(tp)"
        synonyms: [TP, serum total protein, total protein level]
        desc: "Measured total serum protein concentration, used to assess nutritional status and liver or immune function."
      - id: alp
        expr: "AVG(alp)"
        synonyms: [ALP, alkaline phosphatase level, ALKP]
        desc: "Measured alkaline phosphatase enzyme level, used to evaluate liver and bone disorders."
      - id: ldh
        expr: "AVG(ldh)"
        synonyms: [LDH, LD enzyme, lactic dehydrogenase]
        desc: "Measured lactate dehydrogenase (LDH) enzyme level, a general marker of tissue damage and cell turnover."
      - id: gpt
        expr: "AVG(gpt)"
        synonyms: [ALT, alanine aminotransferase, GPT enzyme]
        desc: "Measured alanine aminotransferase (ALT, also called GPT) enzyme level, a sensitive marker of liver cell injury."
      - id: got
        expr: "AVG(got)"
        synonyms: [AST, aspartate aminotransferase, GOT enzyme]
        desc: "Measured aspartate aminotransferase (AST, also called GOT) enzyme level, a marker of liver and muscle tissue damage."
      - id: lab_record_count
        expr: "COUNT(*)"
        synonyms: [number of lab tests, lab row count, test count]
        desc: "Total number of laboratory result rows."
      - id: distinct_patient_count
        expr: "COUNT(DISTINCT id)"
        synonyms: [unique patients, patient count, distinct patients with labs]
        desc: "Number of distinct patients with at least one laboratory record, based on the id column."
      - id: avg_c4
        expr: "AVG(c4)"
        synonyms: [mean C4, average complement C4, C4 complement average]
        desc: "Average serum complement C4 level in mg/dL."
      - id: avg_c3
        expr: "AVG(c3)"
        synonyms: [mean C3, average complement C3, C3 complement average]
        desc: "Average serum complement C3 level in mg/dL."
      - id: avg_igm
        expr: "AVG(igm)"
        synonyms: [mean IgM, average immunoglobulin M, IgM level]
        desc: "Average serum immunoglobulin M level in mg/dL."
      - id: avg_iga
        expr: "AVG(iga)"
        synonyms: [mean IgA, average immunoglobulin A, IgA level]
        desc: "Average serum immunoglobulin A level in mg/dL."
      - id: avg_igg
        expr: "AVG(igg)"
        synonyms: [mean IgG, average immunoglobulin G, IgG level]
        desc: "Average serum immunoglobulin G level in mg/dL."
      - id: avg_tat2
        expr: "AVG(tat2)"
        synonyms: [mean TAT2, average thrombin-antithrombin 2, TAT2 marker]
        desc: "Average value of the second thrombin-antithrombin complex (TAT) coagulation marker."
      - id: avg_tat
        expr: "AVG(tat)"
        synonyms: [mean TAT, average thrombin-antithrombin, TAT marker]
        desc: "Average value of the thrombin-antithrombin complex (TAT) coagulation marker."
      - id: avg_pic
        expr: "AVG(pic)"
        synonyms: [mean PIC, average plasmin inhibitor complex, fibrinolytic marker]
        desc: "Average value of the plasmin-alpha2-plasmin inhibitor complex (PIC), a fibrinolysis marker."
      - id: avg_fibrinogen
        expr: "AVG(fg)"
        synonyms: [mean fibrinogen, average FG, fibrinogen level]
        desc: "Average plasma fibrinogen concentration in mg/dL."
      - id: avg_aptt
        expr: "AVG(aptt)"
        synonyms: [mean aPTT, average activated partial thromboplastin time, intrinsic clotting time]
        desc: "Average activated partial thromboplastin time in seconds."
      - id: avg_pt
        expr: "AVG(pt)"
        synonyms: [mean PT, average prothrombin time, clotting time]
        desc: "Average prothrombin time (clotting time) in seconds."
      - id: avg_platelet_count
        expr: "AVG(plt)"
        synonyms: [mean platelets, average PLT, platelet level]
        desc: "Average platelet count in x10^3/µL."
      - id: avg_hematocrit
        expr: "AVG(hct)"
        synonyms: [mean hematocrit, average HCT, packed cell volume]
        desc: "Average hematocrit, the percentage of blood volume occupied by red blood cells."
      - id: avg_hemoglobin
        expr: "AVG(hgb)"
        synonyms: [mean hemoglobin, average HGB, Hb level]
        desc: "Average hemoglobin concentration in g/dL."
      - id: avg_red_blood_cell_count
        expr: "AVG(rbc)"
        synonyms: [mean RBC, average red cells, erythrocyte count]
        desc: "Average red blood cell count in x10^6/µL."
      - id: avg_white_blood_cell_count
        expr: "AVG(wbc)"
        synonyms: [mean WBC, average white cells, leukocyte count]
        desc: "Average white blood cell count in x10^3/µL."
      - id: avg_glucose
        expr: "AVG(glu)"
        synonyms: [mean glucose, average blood sugar, GLU level]
        desc: "Average blood glucose concentration in mg/dL."
      - id: avg_cpk
        expr: "AVG(cpk)"
        synonyms: [mean CPK, average creatine kinase, muscle enzyme level]
        desc: "Average creatine phosphokinase level in U/L."
      - id: avg_triglycerides
        expr: "AVG(tg)"
        synonyms: [mean triglycerides, average TG, triglyceride level]
        desc: "Average blood triglyceride concentration in mg/dL."
      - id: avg_total_cholesterol
        expr: "AVG(\"T-CHO\")"
        synonyms: [mean total cholesterol, average T-CHO, cholesterol level]
        desc: "Average total blood cholesterol concentration in mg/dL."
      - id: avg_total_bilirubin
        expr: "AVG(\"T-BIL\")"
        synonyms: [mean total bilirubin, average T-BIL, bilirubin level]
        desc: "Average total bilirubin concentration in mg/dL."
      - id: avg_creatinine
        expr: "AVG(cre)"
        synonyms: [mean creatinine, average CRE, serum creatinine]
        desc: "Average serum creatinine concentration in mg/dL."
      - id: avg_blood_urea_nitrogen
        expr: "AVG(un)"
        synonyms: [mean BUN, average urea nitrogen, UN level]
        desc: "Average blood urea nitrogen (BUN) level in mg/dL."
      - id: avg_uric_acid
        expr: "AVG(ua)"
        synonyms: [mean uric acid, average UA, urate level]
        desc: "Average serum uric acid concentration in mg/dL."
      - id: avg_albumin
        expr: "AVG(alb)"
        synonyms: [mean albumin, average ALB, serum albumin]
        desc: "Average serum albumin concentration in g/dL."
      - id: avg_total_protein
        expr: "AVG(tp)"
        synonyms: [mean total protein, average TP, serum total protein]
        desc: "Average total serum protein concentration in g/dL."
      - id: avg_alkaline_phosphatase
        expr: "AVG(alp)"
        synonyms: [mean ALP, average alkaline phosphatase, ALP level]
        desc: "Average alkaline phosphatase enzyme level in U/L."
      - id: avg_ldh
        expr: "AVG(ldh)"
        synonyms: [mean LDH, average lactate dehydrogenase, LDH level]
        desc: "Average lactate dehydrogenase enzyme level in U/L."
      - id: avg_alt_gpt
        expr: "AVG(gpt)"
        synonyms: [mean ALT, average GPT, alanine aminotransferase]
        desc: "Average alanine aminotransferase (ALT, also called GPT) enzyme level in U/L."
      - id: avg_ast_got
        expr: "AVG(got)"
        synonyms: [mean AST, average GOT, aspartate aminotransferase]
        desc: "Average aspartate aminotransferase (AST, also called GOT) enzyme level in U/L."
  - table_name: Patient
    name: "Patient Thrombosis Risk Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - admission (text): patient was admitted to the hospital (+) or followed at the outpatient clinic (-). Values: patient was admitted to the hospital (+) or followed at the outpatient clinic (-) (confirmed by a person)
        observed: 1,238 rows, 0% empty, 4 distinct
      - birthday (text): Birthday (confirmed by a person)
        observed: 1,238 rows, 0.1% empty, 1,193 distinct
      - description (text): the first date when a patient data was recorded. Values: null or empty: not recorded (confirmed by a person)
        observed: 1,238 rows, 17.4% empty, 97 distinct
      - diagnosis (text): disease names (confirmed by a person)
        observed: 1,238 rows, 0% empty, 220 distinct
      - First Date (text): the date when a patient came to the hospital (confirmed by a person)
        observed: 1,238 rows, 20.3% empty, 797 distinct
      - id (bigint): identification of the patient (confirmed by a person)
        observed: 1,238 rows, 0% empty, 1,238 distinct, range 2110 .. 5845877
      - sex (text): Sex. Values: F: female; M: male (confirmed by a person)
        observed: 1,238 rows, 0% empty, 3 distinct
        values: 'F' (1,023) = Female patient; 'M' (202) = Male patient; '' (13)
    joins:
      - target_table: Examination
        condition: "LEFT JOIN examination ON patient.id = examination.id"
        cardinality: many_to_one
      - target_table: Laboratory
        condition: "LEFT JOIN laboratory ON patient.id = laboratory.id"
        cardinality: many_to_one
    measures:
      - id: total_patient_records
        expr: "COUNT(*)"
        synonyms: [cohort size, patient count, record count, total patients]
        desc: "Count of all rows in the patient table, representing the patient-level record count for the cohort."
      - id: female_patient_count
        expr: "COUNT(CASE WHEN sex = 'F' THEN 1 END)"
        synonyms: [female patients, number of female patients, women count]
        desc: "Count of records where sex is 'F' (Female patient)."
      - id: male_patient_count
        expr: "COUNT(CASE WHEN sex = 'M' THEN 1 END)"
        synonyms: [male patients, number of male patients, men count]
        desc: "Count of records where sex is 'M' (Male patient)."
      - id: female_share_pct
        expr: "100.0 * COUNT(CASE WHEN sex = 'F' THEN 1 END) / NULLIF(COUNT(*), 0)"
        synonyms: [percent female, female percentage, female proportion]
        desc: "Percentage of all patient records where sex is 'F'."
      - id: distinct_diagnosis_count
        expr: "COUNT(DISTINCT diagnosis)"
        synonyms: [unique diagnoses, diagnosis variety, number of diagnoses]
        desc: "Number of unique diagnosis values in the cohort."
      - id: distinct_admission_count
        expr: "COUNT(DISTINCT admission)"
        synonyms: [unique admissions, admission categories count]
        desc: "Number of unique admission values recorded in the table."
      - id: missing_sex_count
        expr: "COUNT(CASE WHEN TRIM(sex) = '' THEN 1 END)"
        synonyms: [unknown sex count, sex not recorded, blank sex records]
        desc: "Count of records where sex is blank (empty string), indicating sex was not recorded."
      - id: missing_first_date_count
        expr: "COUNT(CASE WHEN \"First Date\" IS NULL OR TRIM(\"First Date\") = '' THEN 1 END)"
        synonyms: [no first date count, missing first event date]
        desc: "Count of records where the First Date value is null or blank."
      - id: missing_description_count
        expr: "COUNT(CASE WHEN description IS NULL OR TRIM(description) = '' THEN 1 END)"
        synonyms: [blank description count, no narrative count]
        desc: "Count of records where the free-text description is null or blank."
      - id: missing_birthday_count
        expr: "COUNT(CASE WHEN birthday IS NULL OR TRIM(birthday) = '' THEN 1 END)"
        synonyms: [no birthday count, missing date of birth]
        desc: "Count of records where the birthday value is null or blank."
