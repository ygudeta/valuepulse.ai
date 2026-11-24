semantic_models:
  - table_name: atom
    name: "Toxicology Atom-Level Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ATOM_ID (CLOB): atom id; the unique id of atoms (confirmed by a person)
        observed: 12,333 rows, 0% empty, 12,333 distinct, range TR000_1 .. TR502_9
      - ELEMENT (CLOB): the element of the toxicology. Values:  cl: chlorine  c: carbon  h: hydrogen  o: oxygen  s: sulfur  n: nitrogen  p: phosphorus  na: sodium  br: bromine  f: fluorine  i: iodine  sn: Tin  pb: lead  te: tellurium  ca: Calcium (confirmed by a person)
        observed: 12,333 rows, 0% empty, 21 distinct, range b .. zn
        values: 'h' (5,518) = Hydrogen (chemical symbol H); 'c' (4,605) = Carbon (chemical symbol C); 'o' (1,043) = Oxygen (chemical symbol O); 'n' (480) = Nitrogen (chemical symbol N); 'cl' (429) = Chlorine (chemical symbol Cl); 's' (113) = Sulfur (chemical symbol S); 'br' (47) = Bromine (chemical symbol Br); 'na' (35) = Sodium (chemical symbol Na); 'p' (31) = Phosphorus (chemical symbol P); 'f' (11) = Fluorine (chemical symbol F); 'i' (6) = Iodine (chemical symbol I); 'si' (4) = Silicon (chemical symbol Si); 'sn' (2) = Tin (chemical symbol Sn); 'cu' (2) = Copper (chemical symbol Cu); 'te' (1) = Tellurium (chemical symbol Te); 'pb' (1) = Lead (chemical symbol Pb); 'ca' (1) = Calcium (chemical symbol Ca); 'zn' (1) = Zinc (chemical symbol Zn); 'y' (1) = Yttrium (chemical symbol Y); 'b' (1) = Boron (chemical symbol B); 'k' (1) = Potassium (chemical symbol K)
      - MOLECULE_ID (CLOB): molecule id; identifying the molecule to which the atom belongs. Values: commonsense evidence: TRXXX_i represents ith atom of molecule TRXXX (confirmed by a person)
        observed: 12,333 rows, 0% empty, 444 distinct, range TR000 .. TR502
    dimensions:
      - id: ELEMENT
        type: physical
        column: "ELEMENT"
        column_in_sql: "ELEMENT"
        synonyms: [chemical element, element symbol, atom type]
        role: Dimension
      - id: element_name
        type: derived
        logic: "CASE ELEMENT WHEN 'h' THEN 'Hydrogen' WHEN 'c' THEN 'Carbon' WHEN 'o' THEN 'Oxygen' WHEN 'n' THEN 'Nitrogen' WHEN 'cl' THEN 'Chlorine' WHEN 's' THEN 'Sulfur' WHEN 'br' THEN 'Bromine' WHEN 'na' THEN 'Sodium' WHEN 'p' THEN 'Phosphorus' WHEN 'f' THEN 'Fluorine' WHEN 'i' THEN 'Iodine' WHEN 'si' THEN 'Silicon' WHEN 'sn' THEN 'Tin' WHEN 'cu' THEN 'Copper' WHEN 'te' THEN 'Tellurium' WHEN 'pb' THEN 'Lead' WHEN 'ca' THEN 'Calcium' WHEN 'zn' THEN 'Zinc' WHEN 'y' THEN 'Yttrium' WHEN 'b' THEN 'Boron' WHEN 'k' THEN 'Potassium' ELSE 'Unknown' END"
        synonyms: [element, element full name, chemical element]
        role: SliceKey
      - id: element_family
        type: derived
        logic: "CASE WHEN ELEMENT = 'h' THEN 'Hydrogen' WHEN ELEMENT IN ('c', 'n', 'o', 's', 'p') THEN 'Nonmetal' WHEN ELEMENT IN ('f', 'cl', 'br', 'i') THEN 'Halogen' WHEN ELEMENT IN ('na', 'k') THEN 'Alkali Metal' WHEN ELEMENT = 'ca' THEN 'Alkaline Earth Metal' WHEN ELEMENT IN ('b', 'si', 'te') THEN 'Metalloid' WHEN ELEMENT IN ('cu', 'zn', 'y') THEN 'Transition Metal' WHEN ELEMENT IN ('sn', 'pb') THEN 'Post-Transition Metal' ELSE 'Other' END"
        synonyms: [element group, element category, chemical family, element class]
        role: SliceKey
      - id: molecule_id
        type: physical
        column: "molecule_id"
        column_in_sql: "MOLECULE_ID"
        synonyms: [molecule, compound ID, molecule identifier]
        role: SliceKey
    measures:
      - id: atom_count
        expr: "COUNT(ATOM_ID)"
        synonyms: [number of atoms, total atoms, atom records]
        desc: "Total number of atom records in the table."
      - id: molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [distinct molecules, number of molecules, compound count]
        desc: "Number of distinct molecules that have at least one atom record."
      - id: avg_atoms_per_molecule
        expr: "CAST(COUNT(ATOM_ID) AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [mean atoms per molecule, atoms per compound, molecular size]
        desc: "Mean number of atoms per molecule, calculated as total atom records divided by distinct molecules."
      - id: hydrogen_atom_count
        expr: "COUNT(CASE WHEN ELEMENT = 'h' THEN ATOM_ID END)"
        synonyms: [H atom count, hydrogen atoms]
        desc: "Number of atoms whose element is hydrogen (ELEMENT = 'h')."
      - id: carbon_atom_count
        expr: "COUNT(CASE WHEN ELEMENT = 'c' THEN ATOM_ID END)"
        synonyms: [C atom count, carbon atoms]
        desc: "Number of atoms whose element is carbon (ELEMENT = 'c')."
      - id: heavy_atom_count
        expr: "COUNT(CASE WHEN ELEMENT <> 'h' THEN ATOM_ID END)"
        synonyms: [non-hydrogen atoms, non-H atom count, heavy atoms]
        desc: "Number of non-hydrogen atoms (ELEMENT is not 'h'), a common measure of molecular size in chemistry."
      - id: halogen_atom_count
        expr: "COUNT(CASE WHEN ELEMENT IN ('f', 'cl', 'br', 'i') THEN ATOM_ID END)"
        synonyms: [halogen count, halogen atoms, F Cl Br I atom count]
        desc: "Number of atoms that are halogens: fluorine (f), chlorine (cl), bromine (br), or iodine (i)."
      - id: hydrogen_atom_share
        expr: "CAST(COUNT(CASE WHEN ELEMENT = 'h' THEN ATOM_ID END) * 1.0 AS REAL) / NULLIF(COUNT(ATOM_ID), 0)"
        synonyms: [hydrogen percentage, hydrogen fraction, H atom ratio]
        desc: "Proportion of all atoms that are hydrogen, expressed as a fraction between 0 and 1."
    joins:
      - target_table: molecule
        condition: "LEFT JOIN TOXICOLOGY.MOLECULE ON TOXICOLOGY.ATOM.MOLECULE_ID = TOXICOLOGY.MOLECULE.MOLECULE_ID"
        cardinality: many_to_one
      - target_table: connected
        condition: "LEFT JOIN TOXICOLOGY.CONNECTED ON TOXICOLOGY.ATOM.ATOM_ID = TOXICOLOGY.CONNECTED.ATOM_ID"
        cardinality: many_to_one
      - target_table: connected
        condition: "LEFT JOIN TOXICOLOGY.CONNECTED ON TOXICOLOGY.ATOM.ATOM_ID = TOXICOLOGY.CONNECTED.ATOM_ID2"
        cardinality: many_to_one
  - table_name: bond
    name: "Toxicology Bond Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - BOND_ID (CLOB): unique id representing bonds. Values: TRxxx_A1_A2: TRXXX refers to which molecule A1 and A2 refers to which atom (confirmed by a person)
        observed: 12,379 rows, 0% empty, 12,379 distinct, range TR000_1_2 .. TR502_7_10
      - BOND_TYPE (CLOB): type of the bond. Values: commonsense evidence: -: single bond '=': double bond '#': triple bond (confirmed by a person)
        observed: 12,379 rows, 0% empty, 3 distinct, range # .. =
        values: '-' (10,528) = Single bond between two atoms; '=' (1,844) = Double bond between two atoms; '#' (6) = Triple bond between two atoms
      - MOLECULE_ID (CLOB): identifying the molecule in which the bond appears (confirmed by a person)
        observed: 12,379 rows, 0% empty, 444 distinct, range TR000 .. TR502
    dimensions:
      - id: BOND_TYPE
        type: physical
        column: "BOND_TYPE"
        column_in_sql: "BOND_TYPE"
        synonyms: [bond category, bond kind, linkage type]
        role: Dimension
      - id: bond_type_label
        type: derived
        logic: "CASE WHEN BOND_TYPE = '-' THEN 'Single' WHEN BOND_TYPE = '=' THEN 'Double' WHEN BOND_TYPE = '#' THEN 'Triple' ELSE 'Other' END"
        synonyms: [bond type name, bond order, bond type description]
        role: SliceKey
      - id: molecule_id
        type: physical
        column: "molecule_id"
        column_in_sql: "MOLECULE_ID"
        synonyms: [molecule code, compound ID, molecule key]
        role: SliceKey
      - id: bond_id
        type: physical
        column: "bond_id"
        column_in_sql: "BOND_ID"
        synonyms: [bond key, bond code]
        role: SliceKey
    measures:
      - id: bond_count
        expr: "COUNT(BOND_ID)"
        synonyms: [number of bonds, total bonds, bond volume]
        desc: "Total number of chemical bond records."
      - id: molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [distinct molecules, number of molecules]
        desc: "Number of distinct molecules that have at least one bond record."
      - id: avg_bonds_per_molecule
        expr: "CAST(COUNT(BOND_ID) AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [bonds per molecule, mean bonds per molecule, average bond density]
        desc: "Average number of bond records per distinct molecule."
      - id: multiple_bond_count
        expr: "COUNT(CASE WHEN BOND_TYPE IN ('=', '#') THEN BOND_ID END)"
        synonyms: [double and triple bonds, non-single bond count, multi-bond count]
        desc: "Number of bonds that are double ('=') or triple ('#') bonds."
    joins:
      - target_table: molecule
        condition: "LEFT JOIN TOXICOLOGY.MOLECULE ON TOXICOLOGY.BOND.MOLECULE_ID = TOXICOLOGY.MOLECULE.MOLECULE_ID"
        cardinality: many_to_one
      - target_table: connected
        condition: "LEFT JOIN TOXICOLOGY.CONNECTED ON TOXICOLOGY.BOND.BOND_ID = TOXICOLOGY.CONNECTED.BOND_ID"
        cardinality: many_to_one
  - table_name: connected
    name: "Connected Toxicology Relationships"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ATOM_ID (CLOB): atom id; id of the first atom (confirmed by a person)
        observed: 24,758 rows, 0% empty, 12,284 distinct, range TR000_1 .. TR502_9
      - ATOM_ID2 (CLOB): atom id 2; id of the second atom (confirmed by a person)
        observed: 24,758 rows, 0% empty, 12,284 distinct, range TR000_1 .. TR502_9
      - BOND_ID (CLOB): bond id; bond id representing bond between two atoms (confirmed by a person)
        observed: 24,758 rows, 0% empty, 12,379 distinct, range TR000_1_2 .. TR502_7_10
    dimensions:
      - id: bond_id
        type: physical
        column: "bond_id"
        column_in_sql: "BOND_ID"
        synonyms: [bond identifier, bond key, bond code]
        role: SliceKey
      - id: primary_atom_id
        type: derived
        logic: "ATOM_ID"
        synonyms: [atom id, first atom id, atom 1 id]
        role: SliceKey
      - id: second_atom_id
        type: derived
        logic: "ATOM_ID2"
        synonyms: [atom 2 id, secondary atom id, partner atom id]
        role: SliceKey
    measures:
      - id: bond_record_count
        expr: "COUNT(*)"
        synonyms: [bond count, number of bonds, total bond records, row count]
        desc: "Total number of bond records (rows) in the table."
      - id: distinct_bond_count
        expr: "COUNT(DISTINCT BOND_ID)"
        synonyms: [unique bonds, distinct bonds, bond identifiers count]
        desc: "Number of unique BOND_ID values, i.e., distinct bonds recorded in the table."
      - id: distinct_primary_atom_count
        expr: "COUNT(DISTINCT ATOM_ID)"
        synonyms: [unique primary atoms, distinct first atoms, primary atom count]
        desc: "Number of unique ATOM_ID values (primary atom participating in a bond)."
      - id: distinct_second_atom_count
        expr: "COUNT(DISTINCT ATOM_ID2)"
        synonyms: [unique second atoms, distinct atom 2 count, secondary atom count]
        desc: "Number of unique ATOM_ID2 values (second atom participating in a bond)."
    joins:
      - target_table: bond
        condition: "LEFT JOIN TOXICOLOGY.BOND ON TOXICOLOGY.CONNECTED.BOND_ID = TOXICOLOGY.BOND.BOND_ID"
        cardinality: many_to_one
      - target_table: atom
        condition: "LEFT JOIN TOXICOLOGY.ATOM ON TOXICOLOGY.CONNECTED.ATOM_ID = TOXICOLOGY.ATOM.ATOM_ID"
        cardinality: many_to_one
      - target_table: atom
        condition: "LEFT JOIN TOXICOLOGY.ATOM ON TOXICOLOGY.CONNECTED.ATOM_ID2 = TOXICOLOGY.ATOM.ATOM_ID"
        cardinality: many_to_one
  - table_name: molecule
    name: "Toxicology Molecule Reference Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - LABEL (CLOB): whether this molecule is carcinogenic or not (confirmed by a person)
        observed: 343 rows, 0% empty, 2 distinct, range + .. -
        values: '-' (191) = Negative label; compound not flagged for toxicity concern; '+' (152) = Positive label; compound flagged for toxicity concern
      - MOLECULE_ID (CLOB): molecule id; unique id of molecule. Values: "+" --> this molecule / compound is carcinogenic '-' this molecule is not / compound carcinogenic (confirmed by a person)
        observed: 343 rows, 0% empty, 343 distinct, range TR000 .. TR501
    dimensions:
      - id: toxicity_flag_status
        type: derived
        logic: "CASE WHEN LABEL = '+' THEN 'Flagged' WHEN LABEL = '-' THEN 'Not Flagged' ELSE 'Unknown' END"
        synonyms: [toxicity concern status, safety flag, concern category, flag status]
        role: SliceKey
      - id: molecule_id
        type: physical
        column: "molecule_id"
        column_in_sql: "MOLECULE_ID"
        synonyms: [compound ID, molecule key, molecule code, record identifier]
        role: SliceKey
      - id: molecule_label
        type: derived
        logic: "LABEL"
        synonyms: [label code, raw label, toxicity label, flag code]
        role: SliceKey
    measures:
      - id: total_molecules
        expr: "COUNT(MOLECULE_ID)"
        synonyms: [compounds under review, molecule count, number of compounds, total compounds]
        desc: "Count of molecule records under review in the toxicology table."
      - id: flagged_molecules
        expr: "COUNT(CASE WHEN LABEL = '+' THEN MOLECULE_ID END)"
        synonyms: [toxicity-flagged compounds, positive molecules, molecules of concern, flagged compounds]
        desc: "Count of molecules flagged for toxicity concern (LABEL = '+')."
      - id: unflagged_molecules
        expr: "COUNT(CASE WHEN LABEL = '-' THEN MOLECULE_ID END)"
        synonyms: [negative molecules, non-flagged compounds, compounds without toxicity concern, cleared compounds]
        desc: "Count of molecules not flagged for toxicity concern (LABEL = '-')."
      - id: flagged_molecule_share
        expr: "CAST(COUNT(CASE WHEN LABEL = '+' THEN MOLECULE_ID END) * 1.0 AS REAL) / NULLIF(COUNT(MOLECULE_ID), 0)"
        synonyms: [toxicity flag rate, percent flagged, proportion of compounds flagged, toxicity concern rate]
        desc: "Share of molecules flagged for toxicity concern, as a fraction of all molecule records."
      - id: screening_coverage_rate
        expr: "CAST(COUNT(LABEL) * 1.0 AS REAL) / NULLIF(COUNT(MOLECULE_ID), 0)"
        synonyms: [safety screening coverage, label completeness, percent screened, screening completion rate]
        desc: "Share of molecule records that have a populated toxicity screening label (LABEL is not null)."
    joins:
      - target_table: bond
        condition: "LEFT JOIN TOXICOLOGY.BOND ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.BOND.MOLECULE_ID"
        cardinality: many_to_one
      - target_table: atom
        condition: "LEFT JOIN TOXICOLOGY.ATOM ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.ATOM.MOLECULE_ID"
        cardinality: many_to_one
