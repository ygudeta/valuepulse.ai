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
    measures:
      - id: atom_count
        expr: "COUNT(ATOM_ID)"
        synonyms: [number of atoms, total atoms, atom records]
        desc: "Total number of atom records in the table."
      - id: molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [distinct molecules, number of molecules, compound count]
        desc: "Number of distinct molecules that have at least one atom record."
      - id: element_type_count
        expr: "COUNT(DISTINCT ELEMENT)"
        synonyms: [distinct elements, number of element types, element variety]
        desc: "Number of distinct element symbols observed across the atom records."
      - id: avg_atoms_per_molecule
        expr: "CAST(COUNT(ATOM_ID) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [atoms per molecule, mean molecule size, average molecule size]
        desc: "Average number of atom records per molecule, calculated as total atoms divided by distinct molecules."
      - id: hydrogen_atom_count
        expr: "COUNT(CASE WHEN ELEMENT = 'h' THEN ATOM_ID END)"
        synonyms: [H atom count, hydrogen count]
        desc: "Number of atom records whose element is hydrogen (stored value 'h')."
      - id: hydrogen_atom_share
        expr: "CAST(COUNT(CASE WHEN ELEMENT = 'h' THEN ATOM_ID END) * 1.0 AS REAL) / NULLIF(COUNT(ATOM_ID), 0)"
        synonyms: [hydrogen percentage, hydrogen ratio, H share]
        desc: "Proportion of all atom records that are hydrogen (stored value 'h')."
      - id: heavy_atom_count
        expr: "COUNT(CASE WHEN ELEMENT <> 'h' THEN ATOM_ID END)"
        synonyms: [non-hydrogen atoms, heteroatom count, non-H atoms]
        desc: "Number of non-hydrogen atom records (all elements other than stored value 'h')."
      - id: halogen_atom_count
        expr: "COUNT(CASE WHEN ELEMENT IN ('f', 'cl', 'br', 'i') THEN ATOM_ID END)"
        synonyms: [halogen count, halogen atoms]
        desc: "Number of atom records whose element is a halogen: fluorine (f), chlorine (cl), bromine (br), or iodine (i)."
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
    joins:
      - target_table: molecule
        condition: "LEFT JOIN TOXICOLOGY.MOLECULE ON TOXICOLOGY.BOND.MOLECULE_ID = TOXICOLOGY.MOLECULE.MOLECULE_ID"
        cardinality: many_to_one
      - target_table: connected
        condition: "LEFT JOIN TOXICOLOGY.CONNECTED ON TOXICOLOGY.BOND.BOND_ID = TOXICOLOGY.CONNECTED.BOND_ID"
        cardinality: many_to_one
    measures:
      - id: bond_count
        expr: "COUNT(BOND_ID)"
        synonyms: [bond count, number of bonds, total bond records]
        desc: "Count of bond records in the table."
      - id: molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [distinct molecules, number of molecules, molecule total]
        desc: "Count of distinct molecules that have at least one bond record."
      - id: single_bond_count
        expr: "COUNT(CASE WHEN BOND_TYPE = '-' THEN BOND_ID END)"
        synonyms: [single bonds, count of single bonds]
        desc: "Count of bonds where BOND_TYPE is '-', meaning a single bond between two atoms."
      - id: double_bond_count
        expr: "COUNT(CASE WHEN BOND_TYPE = '=' THEN BOND_ID END)"
        synonyms: [double bonds, count of double bonds]
        desc: "Count of bonds where BOND_TYPE is '=', meaning a double bond between two atoms."
      - id: triple_bond_count
        expr: "COUNT(CASE WHEN BOND_TYPE = '#' THEN BOND_ID END)"
        synonyms: [triple bonds, count of triple bonds]
        desc: "Count of bonds where BOND_TYPE is '#', meaning a triple bond between two atoms."
      - id: multiple_bond_count
        expr: "COUNT(CASE WHEN BOND_TYPE IN ('=', '#') THEN BOND_ID END)"
        synonyms: [non-single bonds, multi-bond count]
        desc: "Count of bonds that are double or triple (BOND_TYPE '=' or '#')."
      - id: multiple_bond_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN BOND_TYPE IN ('=', '#') THEN BOND_ID END) AS REAL) / NULLIF(COUNT(BOND_ID), 0)"
        synonyms: [multiple bond rate, percent multiple bonds, unsaturation share]
        desc: "Share of all bonds that are double or triple, expressed as a percentage."
      - id: avg_bonds_per_molecule
        expr: "CAST(COUNT(BOND_ID) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [bonds per molecule, mean bonds per molecule]
        desc: "Average number of bond records per distinct molecule."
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
    measures:
      - id: total_bond_records
        expr: "COUNT(*)"
        synonyms: [row count, bond count, number of bonds, record volume]
        desc: "Count of all rows in the bond-connection table."
      - id: distinct_bond_ids
        expr: "COUNT(DISTINCT BOND_ID)"
        synonyms: [unique bonds, distinct bond count]
        desc: "Count of unique bond identifiers (BOND_ID)."
      - id: distinct_first_atoms
        expr: "COUNT(DISTINCT ATOM_ID)"
        synonyms: [unique first atoms, distinct ATOM_ID count]
        desc: "Count of unique first-atom identifiers (ATOM_ID) participating in bonds."
      - id: distinct_second_atoms
        expr: "COUNT(DISTINCT ATOM_ID2)"
        synonyms: [unique second atoms, distinct ATOM_ID2 count]
        desc: "Count of unique second-atom identifiers (ATOM_ID2) participating in bonds."
      - id: distinct_atom_pairs
        expr: "COUNT(DISTINCT ATOM_ID || '-' || ATOM_ID2)"
        synonyms: [unique atom pairs, distinct bonded atom pairs]
        desc: "Count of unique ordered pairs of first and second atom identifiers."
      - id: bond_id_completeness_pct
        expr: "CAST(100.0 * COUNT(BOND_ID) AS REAL) / COUNT(*)"
        synonyms: [bond ID fill rate, bond ID coverage]
        desc: "Percentage of rows where BOND_ID is populated."
      - id: atom_id_completeness_pct
        expr: "CAST(100.0 * SUM(CASE WHEN NOT ATOM_ID IS NULL AND NOT ATOM_ID2 IS NULL THEN 1 ELSE 0 END) AS REAL) / COUNT(*)"
        synonyms: [atom linkage completeness, atom fill rate]
        desc: "Percentage of rows where both ATOM_ID and ATOM_ID2 are populated."
  - table_name: molecule
    name: "Toxicology Molecule Reference Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - LABEL (CLOB): whether this molecule is carcinogenic or not (confirmed by a person)
        observed: 343 rows, 0% empty, 2 distinct, range + .. -
        values: '-' (191) = Negative label; compound not flagged for toxicity concern; '+' (152) = Positive label; compound flagged for toxicity concern
      - MOLECULE_ID (CLOB): molecule id; unique id of molecule. Values: "+" --> this molecule / compound is carcinogenic '-' this molecule is not / compound carcinogenic (confirmed by a person)
        observed: 343 rows, 0% empty, 343 distinct, range TR000 .. TR501
    joins:
      - target_table: bond
        condition: "LEFT JOIN TOXICOLOGY.BOND ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.BOND.MOLECULE_ID"
        cardinality: many_to_one
      - target_table: atom
        condition: "LEFT JOIN TOXICOLOGY.ATOM ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.ATOM.MOLECULE_ID"
        cardinality: many_to_one
    measures:
      - id: total_molecules
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [molecule count, compounds under review, total compounds, portfolio size]
        desc: "Count of distinct molecule records in the reference list."
      - id: flagged_molecule_count
        expr: "COUNT(DISTINCT CASE WHEN LABEL = '+' THEN MOLECULE_ID END)"
        synonyms: [positive molecules, toxicity-flagged compounds, molecules of concern, positive label count]
        desc: "Count of molecules with LABEL '+', meaning flagged for toxicity concern."
      - id: unflagged_molecule_count
        expr: "COUNT(DISTINCT CASE WHEN LABEL = '-' THEN MOLECULE_ID END)"
        synonyms: [negative molecules, non-flagged compounds, clear compounds, negative label count]
        desc: "Count of molecules with LABEL '-', meaning not flagged for toxicity concern."
      - id: flagged_molecule_rate
        expr: "CAST(COUNT(DISTINCT CASE WHEN LABEL = '+' THEN MOLECULE_ID END) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [toxicity flag rate, percent flagged, positive label rate, concern rate]
        desc: "Share of distinct molecules flagged for toxicity concern (LABEL '+') out of all molecules."
