semantic_models:
  - table_name: atom
    name: "Toxicology Atom-Level Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ATOM_ID (CLOB) · atom identifier within molecule
        observed: 12,333 rows, 0% empty, 12,333 distinct, range TR000_1 .. TR502_9
        rule: Appears to combine MOLECULE_ID with an underscore and an atom number; unique per row.
        points to: many rows here → one CONNECTED row (join CONNECTED.ATOM_ID); many rows here → one CONNECTED row (join CONNECTED.ATOM_ID2)
      - ELEMENT (CLOB) · atomic element symbol
        observed: 12,333 rows, 0% empty, 21 distinct, range b .. zn
        values: 'h' (5,518) = Hydrogen (chemical symbol H); 'c' (4,605) = Carbon (chemical symbol C); 'o' (1,043) = Oxygen (chemical symbol O); 'n' (480) = Nitrogen (chemical symbol N); 'cl' (429) = Chlorine (chemical symbol Cl); 's' (113) = Sulfur (chemical symbol S); 'br' (47) = Bromine (chemical symbol Br); 'na' (35) = Sodium (chemical symbol Na); 'p' (31) = Phosphorus (chemical symbol P); 'f' (11) = Fluorine (chemical symbol F); 'i' (6) = Iodine (chemical symbol I); 'si' (4) = Silicon (chemical symbol Si); 'sn' (2) = Tin (chemical symbol Sn); 'cu' (2) = Copper (chemical symbol Cu); 'te' (1) = Tellurium (chemical symbol Te); 'pb' (1) = Lead (chemical symbol Pb); 'ca' (1) = Calcium (chemical symbol Ca); 'zn' (1) = Zinc (chemical symbol Zn); 'y' (1) = Yttrium (chemical symbol Y); 'b' (1) = Boron (chemical symbol B); 'k' (1) = Potassium (chemical symbol K)
        rule: Values are stored in lowercase (e.g. 'cl' for chlorine, 'h' for hydrogen); match filters in lowercase.
      - MOLECULE_ID (CLOB) · molecule identifier
        observed: 12,333 rows, 0% empty, 444 distinct, range TR000 .. TR502
        rule: Repeats across all atoms of the same molecule; count distinct values to count molecules rather than atoms.
        points to: many rows here → one MOLECULE row (join MOLECULE.MOLECULE_ID)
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
      - id: atom_record_count
        expr: "COUNT(*)"
        synonyms: [atom count, total atoms, record volume]
        desc: "Total number of atom records in the table."
      - id: distinct_molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [molecule count, unique molecules, number of compounds]
        desc: "Number of unique molecules that contain at least one atom in the table."
      - id: avg_atoms_per_molecule
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [mean atoms per molecule, atoms per compound, molecular size]
        desc: "Average number of atom records per molecule, calculated as total atom records divided by distinct molecules."
      - id: distinct_element_count
        expr: "COUNT(DISTINCT ELEMENT)"
        synonyms: [element variety, number of elements]
        desc: "Number of distinct chemical elements represented in the selected records."
      - id: hydrogen_atom_count
        expr: "COUNT(CASE WHEN ELEMENT = 'h' THEN ATOM_ID END)"
        synonyms: [H atoms, hydrogen count]
        desc: "Number of atoms whose element is Hydrogen (ELEMENT = 'h')."
      - id: carbon_atom_count
        expr: "COUNT(CASE WHEN ELEMENT = 'c' THEN ATOM_ID END)"
        synonyms: [C atoms, carbon count]
        desc: "Number of atoms whose element is Carbon (ELEMENT = 'c')."
      - id: heteroatom_count
        expr: "COUNT(CASE WHEN NOT ELEMENT IN ('h', 'c') THEN ATOM_ID END)"
        synonyms: [non-carbon non-hydrogen atoms, heteroatoms, other element atoms]
        desc: "Number of atoms that are neither Hydrogen nor Carbon."
      - id: halogen_atom_count
        expr: "COUNT(CASE WHEN ELEMENT IN ('f', 'cl', 'br', 'i') THEN ATOM_ID END)"
        synonyms: [halogen count, halogen atoms]
        desc: "Number of atoms whose element is Fluorine, Chlorine, Bromine, or Iodine."
      - id: hydrogen_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN ELEMENT = 'h' THEN ATOM_ID END) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [hydrogen percentage, percent hydrogen]
        desc: "Percentage of all atom records that are Hydrogen atoms."
  - table_name: bond
    name: "Toxicology Bond Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - BOND_ID (CLOB) · unique bond identifier
        observed: 12,379 rows, 0% empty, 12,379 distinct, range TR000_1_2 .. TR502_7_10
        rule: Appears to extend MOLECULE_ID with two atom position numbers, e.g. TR000_1_2.
        points to: many rows here → one CONNECTED row (join CONNECTED.BOND_ID)
      - BOND_TYPE (CLOB) · bond order code
        observed: 12,379 rows, 0% empty, 3 distinct, range # .. =
        values: '-' (10,528) = Single bond between two atoms; '=' (1,844) = Double bond between two atoms; '#' (6) = Triple bond between two atoms
        rule: Codes: '-' single, '=' double, '#' triple. Only these three values were observed; no aromatic code appears.
      - MOLECULE_ID (CLOB) · molecule identifier
        observed: 12,379 rows, 0% empty, 444 distinct, range TR000 .. TR502
        rule: Repeats across rows (444 distinct for 12,379 rows), so it does not uniquely identify a row.
        points to: many rows here → one MOLECULE row (join MOLECULE.MOLECULE_ID)
    joins:
      - target_table: molecule
        condition: "LEFT JOIN TOXICOLOGY.MOLECULE ON TOXICOLOGY.BOND.MOLECULE_ID = TOXICOLOGY.MOLECULE.MOLECULE_ID"
        cardinality: many_to_one
      - target_table: connected
        condition: "LEFT JOIN TOXICOLOGY.CONNECTED ON TOXICOLOGY.BOND.BOND_ID = TOXICOLOGY.CONNECTED.BOND_ID"
        cardinality: many_to_one
    measures:
      - id: bond_count
        expr: "COUNT(*)"
        synonyms: [total bonds, number of bonds, bond record count]
        desc: "Total number of bond records."
      - id: distinct_molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [molecule count, unique molecules, number of molecules]
        desc: "Number of distinct molecules that have at least one bond record."
      - id: distinct_bond_count
        expr: "COUNT(DISTINCT BOND_ID)"
        synonyms: [unique bonds, distinct bond IDs]
        desc: "Number of distinct bond identifiers across all records."
      - id: single_bond_count
        expr: "SUM(CASE WHEN BOND_TYPE = '-' THEN 1 ELSE 0 END)"
        synonyms: [single bonds, count of single bonds]
        desc: "Number of bond records classified as single bonds (BOND_TYPE = '-')."
      - id: double_bond_count
        expr: "SUM(CASE WHEN BOND_TYPE = '=' THEN 1 ELSE 0 END)"
        synonyms: [double bonds, count of double bonds]
        desc: "Number of bond records classified as double bonds (BOND_TYPE = '=')."
      - id: triple_bond_count
        expr: "SUM(CASE WHEN BOND_TYPE = '#' THEN 1 ELSE 0 END)"
        synonyms: [triple bonds, count of triple bonds]
        desc: "Number of bond records classified as triple bonds (BOND_TYPE = '#')."
      - id: double_bond_share
        expr: "CAST(SUM(CASE WHEN BOND_TYPE = '=' THEN 1 ELSE 0 END) * 1.0 AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [double bond percentage, double bond ratio]
        desc: "Proportion of bond records that are double bonds, as a fraction of all bond records."
      - id: avg_bonds_per_molecule
        expr: "CAST(COUNT(*) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [bonds per molecule, mean bond count per molecule]
        desc: "Average number of bond records per distinct molecule."
  - table_name: connected
    name: "Connected Toxicology Relationships"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - ATOM_ID (CLOB) · first bonded atom identifier
        observed: 24,758 rows, 0% empty, 12,284 distinct, range TR000_1 .. TR502_9
        rule: Appears to pair with ATOM_ID2; together they define the two atoms of one bond.
        points to: many rows here → one ATOM row (join ATOM.ATOM_ID)
      - ATOM_ID2 (CLOB) · second bonded atom identifier
        observed: 24,758 rows, 0% empty, 12,284 distinct, range TR000_1 .. TR502_9
        rule: Appears to pair with ATOM_ID; together they define the two atoms of one bond.
        points to: many rows here → one ATOM row (join ATOM.ATOM_ID)
      - BOND_ID (CLOB) · bond record identifier
        observed: 24,758 rows, 0% empty, 12,379 distinct, range TR000_1_2 .. TR502_7_10
        rule: Not unique per row: 24,758 rows share 12,379 distinct values, so each value appears on about two rows.
        points to: many rows here → one BOND row (join BOND.BOND_ID)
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
      - id: bond_record_count
        expr: "COUNT(*)"
        synonyms: [total bonds, bond rows, number of bonds, bond volume]
        desc: "Total number of bond records (rows) in the TOXICOLOGY.CONNECTED table."
      - id: distinct_bond_count
        expr: "COUNT(DISTINCT BOND_ID)"
        synonyms: [unique bonds, distinct bond IDs, bond identifiers count]
        desc: "Number of unique BOND_ID values, one per bond link."
      - id: distinct_first_atom_count
        expr: "COUNT(DISTINCT ATOM_ID)"
        synonyms: [unique first atoms, distinct ATOM_ID count, source atoms]
        desc: "Number of unique first-atom identifiers (ATOM_ID) that participate in at least one bond."
      - id: distinct_second_atom_count
        expr: "COUNT(DISTINCT ATOM_ID2)"
        synonyms: [unique second atoms, distinct ATOM_ID2 count, target atoms]
        desc: "Number of unique second-atom identifiers (ATOM_ID2) that participate in at least one bond."
      - id: bonds_per_first_atom
        expr: "ROUND(CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT ATOM_ID), 0), 2)"
        synonyms: [average bonds per atom, bond density, connectivity ratio]
        desc: "Average number of bond records per distinct first atom, calculated as bond rows divided by distinct ATOM_ID values."
      - id: missing_bond_id_count
        expr: "SUM(CASE WHEN BOND_ID IS NULL THEN 1 ELSE 0 END)"
        synonyms: [null bond IDs, bond ID gaps, incomplete bond records]
        desc: "Number of records with an empty BOND_ID, used as a data completeness check."
  - table_name: molecule
    name: "Toxicology Molecule Reference Data"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - LABEL (CLOB) · toxicity concern flag
        observed: 343 rows, 0% empty, 2 distinct, range + .. -
        values: '-' (191) = Negative label; compound not flagged for toxicity concern; '+' (152) = Positive label; compound flagged for toxicity concern
        rule: Values are '+' (flagged for toxicity concern) or '-' (not flagged); stored as text, not a numeric or boolean.
      - MOLECULE_ID (CLOB) · unique molecule identifier
        observed: 343 rows, 0% empty, 343 distinct, range TR000 .. TR501
        rule: Each row has a distinct ID; values follow a 'TR' prefix with digits, so IDs are not contiguous across the 343 rows.
        points to: many rows here → one BOND row (join BOND.MOLECULE_ID); many rows here → one ATOM row (join ATOM.MOLECULE_ID)
    joins:
      - target_table: bond
        condition: "LEFT JOIN TOXICOLOGY.BOND ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.BOND.MOLECULE_ID"
        cardinality: many_to_one
      - target_table: atom
        condition: "LEFT JOIN TOXICOLOGY.ATOM ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.ATOM.MOLECULE_ID"
        cardinality: many_to_one
    measures:
      - id: molecule_count
        expr: "COUNT(MOLECULE_ID)"
        synonyms: [compound count, number of molecules, molecules under review, total compounds assessed]
        desc: "Number of molecule records in the toxicology reference catalog."
      - id: flagged_molecule_count
        expr: "SUM(CASE WHEN LABEL = '+' THEN 1 ELSE 0 END)"
        synonyms: [toxicity-flagged compounds, positive label count, compounds flagged for toxicity concern]
        desc: "Number of molecules with the positive label '+', meaning flagged for toxicity concern."
      - id: unflagged_molecule_count
        expr: "SUM(CASE WHEN LABEL = '-' THEN 1 ELSE 0 END)"
        synonyms: [negative label count, compounds not flagged, clear compounds]
        desc: "Number of molecules with the negative label '-', meaning not flagged for toxicity concern."
      - id: flagged_molecule_rate
        expr: "CAST(COUNT(CASE WHEN LABEL = '+' THEN 1 END) AS REAL) / NULLIF(COUNT(MOLECULE_ID), 0)"
        synonyms: [toxicity flag rate, percent flagged, share of compounds flagged]
        desc: "Share of all molecules carrying the positive label '+' (flagged for toxicity concern)."
