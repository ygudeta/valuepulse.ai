semantic_models:
  - table_name: atom
    name: "Toxicology Atom-Level Records"
    type: Physical Table
    measures:
      - id: atom_count
        expr: "COUNT(*)"
        synonyms: [number of atoms, total atoms, atom records]
        desc: "Total number of atom records in the table."
      - id: distinct_atom_count
        expr: "COUNT(DISTINCT ATOM_ID)"
        synonyms: [unique atoms, unique atom IDs]
        desc: "Number of unique atom identifiers recorded in the table."
      - id: molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [distinct molecules, number of molecules, unique molecules]
        desc: "Number of unique molecules that contain at least one recorde..."
      - id: element_type_count
        expr: "COUNT(DISTINCT ELEMENT)"
        synonyms: [distinct elements, number of element types, unique elements]
        desc: "Number of distinct chemical element types observed across at..."
      - id: avg_atoms_per_molecule
        expr: "CAST(COUNT(ATOM_ID) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [atoms per molecule, mean atoms per molecule, molecular atom density]
        desc: "Average number of atom records per molecule, calculated as a..."
    dimensions:
      - id: ELEMENT
        type: physical
        column: "ELEMENT"
        column_in_sql: "ELEMENT"
        synonyms: [element symbol, chemical element, atom type]
        role: Dimension
      - id: element_normalized
        type: derived
        logic: "UPPER(TRIM(ELEMENT))"
        synonyms: [standardized element, clean element type]
        role: SliceKey
      - id: molecule_id
        type: physical
        column: "molecule_id"
        column_in_sql: "MOLECULE_ID"
        synonyms: [molecule identifier, compound ID, molecule key]
        role: SliceKey
      - id: atom_id
        type: physical
        column: "atom_id"
        column_in_sql: "ATOM_ID"
        synonyms: [atom identifier, atom key]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - ATOM_ID (CLOB)
      - ELEMENT (CLOB)
      - MOLECULE_ID (CLOB)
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
    measures:
      - id: bond_count
        expr: "COUNT(DISTINCT BOND_ID)"
        synonyms: [number of bonds, total bonds, bond total]
        desc: "Number of distinct chemical bond records, counted by BOND_ID..."
      - id: molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [number of molecules, distinct molecules, molecule total]
        desc: "Number of distinct molecules that have at least one associat..."
      - id: bond_type_count
        expr: "COUNT(DISTINCT BOND_TYPE)"
        synonyms: [distinct bond types, bond type variety]
        desc: "Number of distinct bond type classifications present in the ..."
      - id: avg_bonds_per_molecule
        expr: "CAST(COUNT(DISTINCT BOND_ID) * 1.0 AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [bonds per molecule, mean bonds per molecule, bond density]
        desc: "Average number of bond records per molecule, calculated as b..."
      - id: missing_bond_type_count
        expr: "SUM(CASE WHEN BOND_TYPE IS NULL OR TRIM(BOND_TYPE) = '' THEN 1 ELSE 0 END)"
        synonyms: [bonds without type, untyped bond count, incomplete bond type records]
        desc: "Number of bond records with no BOND_TYPE value, used to moni..."
    dimensions:
      - id: BOND_TYPE
        type: physical
        column: "BOND_TYPE"
        column_in_sql: "BOND_TYPE"
        synonyms: [bond category, bond kind, bond classification]
        role: Dimension
      - id: bond_order_group
        type: derived
        logic: "CASE WHEN UPPER(TRIM(BOND_TYPE)) = 'SINGLE' THEN 'Single' WHEN UPPER(TRIM(BOND_TYPE)) IN ('DOUBLE', 'TRIPLE', 'AROMATIC') THEN 'Multiple' ELSE 'Unknown' END"
        synonyms: [bond multiplicity, bond order category, single vs multiple bond]
        role: SliceKey
      - id: molecule_id
        type: physical
        column: "molecule_id"
        column_in_sql: "MOLECULE_ID"
        synonyms: [molecule key, compound ID, molecule identifier]
        role: SliceKey
      - id: bond_id
        type: physical
        column: "bond_id"
        column_in_sql: "BOND_ID"
        synonyms: [bond key, bond identifier]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - BOND_ID (CLOB)
      - BOND_TYPE (CLOB)
      - MOLECULE_ID (CLOB)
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
    measures:
      - id: bond_record_count
        expr: "COUNT(BOND_ID)"
        synonyms: [linked record count, number of bonds, connection count]
        desc: "Count of non-null bond identifiers in the linked records tab..."
      - id: distinct_first_atom_count
        expr: "COUNT(DISTINCT ATOM_ID)"
        synonyms: [unique first entities, distinct ATOM_ID count]
        desc: "Count of unique first-side entity identifiers (ATOM_ID) acro..."
      - id: distinct_second_atom_count
        expr: "COUNT(DISTINCT ATOM_ID2)"
        synonyms: [unique second entities, distinct ATOM_ID2 count]
        desc: "Count of unique second-side entity identifiers (ATOM_ID2) ac..."
      - id: unresolved_bond_count
        expr: "SUM(CASE WHEN BOND_ID IS NULL OR ATOM_ID IS NULL OR ATOM_ID2 IS NULL THEN 1 ELSE 0 END)"
        synonyms: [unlinked record count, incomplete link count, open connections]
        desc: "Number of records where the bond or either linked identifier..."
      - id: unresolved_bond_rate
        expr: "CAST(SUM(CASE WHEN BOND_ID IS NULL OR ATOM_ID IS NULL OR ATOM_ID2 IS NULL THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(*), 0)"
        synonyms: [unresolved connection rate, incomplete link rate, link gap percentage]
        desc: "Share of all records that have a missing bond or linked iden..."
      - id: self_link_count
        expr: "SUM(CASE WHEN NOT ATOM_ID IS NULL AND ATOM_ID = ATOM_ID2 THEN 1 ELSE 0 END)"
        synonyms: [self-referencing links, same-entity connections]
        desc: "Number of records where both linked identifiers are the same..."
    dimensions:
      - id: bond_id
        type: physical
        column: "bond_id"
        column_in_sql: "BOND_ID"
        synonyms: [link ID, connection ID, record identifier]
        role: SliceKey
      - id: atom_id
        type: physical
        column: "atom_id"
        column_in_sql: "ATOM_ID"
        synonyms: [first entity ID, source ID]
        role: SliceKey
      - id: atom_id2
        type: physical
        column: "atom_id2"
        column_in_sql: "ATOM_ID2"
        synonyms: [second entity ID, target ID]
        role: SliceKey
      - id: link_resolution_status
        type: derived
        logic: "CASE WHEN BOND_ID IS NULL OR ATOM_ID IS NULL OR ATOM_ID2 IS NULL THEN 'Unresolved' ELSE 'Resolved' END"
        synonyms: [connection status, link completeness status, resolution status]
        role: SliceKey
      - id: link_type
        type: derived
        logic: "CASE WHEN ATOM_ID IS NULL OR ATOM_ID2 IS NULL THEN 'Incomplete' WHEN ATOM_ID = ATOM_ID2 THEN 'Self-Link' ELSE 'Pair' END"
        synonyms: [connection type, relationship type, pairing category]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - ATOM_ID (CLOB)
      - ATOM_ID2 (CLOB)
      - BOND_ID (CLOB)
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
    measures:
      - id: molecule_count
        expr: "COUNT(*)"
        synonyms: [number of molecules, compounds assessed, total compounds]
        desc: "Total number of molecule records in the table."
      - id: distinct_molecule_id_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [unique molecules, distinct compounds, unique molecule IDs]
        desc: "Number of unique non-null molecule identifiers."
      - id: labeled_molecule_count
        expr: "COUNT(LABEL)"
        synonyms: [named molecules, molecules with labels]
        desc: "Number of molecule records that have a non-null descriptive ..."
      - id: unlabeled_molecule_count
        expr: "SUM(CASE WHEN LABEL IS NULL THEN 1 ELSE 0 END)"
        synonyms: [molecules missing labels, unnamed molecules]
        desc: "Number of molecule records with no descriptive label."
      - id: duplicate_molecule_id_count
        expr: "COUNT(MOLECULE_ID) - COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [duplicate molecules, repeated molecule IDs]
        desc: "Number of molecule records beyond the first occurrence of ea..."
      - id: labeled_molecule_share
        expr: "CAST(COUNT(LABEL) * 1.0 AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [label coverage, percent labeled molecules]
        desc: "Proportion of molecule records that have a descriptive label..."
    dimensions:
      - id: molecule_id
        type: physical
        column: "molecule_id"
        column_in_sql: "MOLECULE_ID"
        synonyms: [compound ID, molecule key, chemical ID]
        role: SliceKey
      - id: molecule_label
        type: derived
        logic: "LABEL"
        synonyms: [molecule name, compound name, molecule description]
        role: SliceKey
      - id: molecule_id_status
        type: derived
        logic: "CASE WHEN MOLECULE_ID IS NULL THEN 'Missing ID' ELSE 'Has ID' END"
        synonyms: [ID completeness, identifier status]
        role: SliceKey
      - id: molecule_label_status
        type: derived
        logic: "CASE WHEN LABEL IS NULL THEN 'Unlabeled' ELSE 'Labeled' END"
        synonyms: [label completeness, naming status]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - LABEL (CLOB)
      - MOLECULE_ID (CLOB)
    joins:
      - target_table: bond
        condition: "LEFT JOIN TOXICOLOGY.BOND ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.BOND.MOLECULE_ID"
        cardinality: many_to_one
      - target_table: atom
        condition: "LEFT JOIN TOXICOLOGY.ATOM ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.ATOM.MOLECULE_ID"
        cardinality: many_to_one
