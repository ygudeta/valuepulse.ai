semantic_models:
  - table_name: atom
    name: "Toxicology Atom-Level Records"
    type: Physical Table
    measures:
      - id: atom_count
        expr: "COUNT(ATOM_ID)"
        synonyms: [number of atoms, atom records, total atoms]
        desc: "Count of atom records (rows with a non-null ATOM_ID)."
      - id: distinct_atom_count
        expr: "COUNT(DISTINCT ATOM_ID)"
        synonyms: [unique atoms, distinct atoms]
        desc: "Count of unique atom identifiers."
      - id: molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [number of molecules, distinct molecules, unique molecules]
        desc: "Count of unique molecules that have at least one atom record."
      - id: distinct_element_count
        expr: "COUNT(DISTINCT ELEMENT)"
        synonyms: [element variety, number of elements, unique elements]
        desc: "Count of unique chemical element symbols present in the data."
      - id: avg_atoms_per_molecule
        expr: "CAST(COUNT(ATOM_ID) AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [atoms per molecule, mean atoms per molecule, molecular atom density]
        desc: "Average number of atom records per molecule, calculated as atom count divided by distinct molecule count."
    dimensions:
      - id: ELEMENT
        type: physical
        column: "ELEMENT"
        column_in_sql: "ELEMENT"
        synonyms: [chemical element, element symbol, atom type]
        role: Dimension
      - id: molecule_id
        type: physical
        column: "molecule_id"
        column_in_sql: "MOLECULE_ID"
        synonyms: [molecule, compound ID, molecule identifier]
        role: SliceKey
      - id: atom_id
        type: physical
        column: "atom_id"
        column_in_sql: "ATOM_ID"
        synonyms: [atom identifier, atom key]
        role: SliceKey
      - id: element_group
        type: derived
        logic: "CASE WHEN ELEMENT IS NULL THEN 'Unknown' WHEN UPPER(TRIM(ELEMENT)) IN ('C', 'H', 'N', 'O', 'P', 'S') THEN 'CHNOPS (Organogenic)' ELSE 'Other Element' END"
        synonyms: [element category, CHNOPS group, element class]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - ATOM_ID (CLOB): The unique identifier for an individual atom within a molecular structure.
      - ELEMENT (CLOB): The chemical element of an atom, typically represented by its standard periodic table symbol (e.g., C, H, O).
      - MOLECULE_ID (CLOB): The unique identifier for a molecule to which one or more atoms belong.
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
        expr: "COUNT(BOND_ID)"
        synonyms: [total bonds, number of bonds, bond volume]
        desc: "Total number of chemical bond records in the table. Counts non-null BOND_ID values. Definition is provisional because the table is currently empty and undocumented."
      - id: molecule_count
        expr: "COUNT(DISTINCT MOLECULE_ID)"
        synonyms: [distinct molecules, molecules with bonds, molecule volume]
        desc: "Number of distinct molecules that have at least one bond record. Definition is provisional because the table is currently empty and undocumented."
      - id: average_bonds_per_molecule
        expr: "CAST(COUNT(BOND_ID) AS REAL) / NULLIF(COUNT(DISTINCT MOLECULE_ID), 0)"
        synonyms: [bonds per molecule, mean bond density, average bond count]
        desc: "Average number of bond records per molecule. Calculated as total bond records divided by distinct molecules. Returns NULL when no molecules are present."
    dimensions:
      - id: BOND_TYPE
        type: physical
        column: "BOND_TYPE"
        column_in_sql: "BOND_TYPE"
        synonyms: [bond category, bond kind, linkage type]
        role: Dimension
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
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - BOND_ID (CLOB): The unique identifier for an individual chemical bond within a molecule.
      - BOND_TYPE (CLOB): The category of chemical bond connecting two atoms, such as single, double, triple, or aromatic.
      - MOLECULE_ID (CLOB): The unique identifier for a molecule to which the bond belongs.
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
      - id: total_bond_records
        expr: "COUNT(*)"
        synonyms: [bond count, number of bonds, row count]
        desc: "Count of all rows in the bond table, including rows with missing atom identifiers."
      - id: bonds_with_identifier
        expr: "COUNT(BOND_ID)"
        synonyms: [identified bonds, bonds with bond ID]
        desc: "Count of bond records where the BOND_ID is populated."
      - id: complete_bond_records
        expr: "COUNT(CASE WHEN NOT ATOM_ID IS NULL AND NOT ATOM_ID2 IS NULL THEN 1 END)"
        synonyms: [fully linked bonds, valid bond pairs]
        desc: "Count of bond records where both ATOM_ID and ATOM_ID2 are populated, so the bond connects two known atoms."
      - id: incomplete_bond_records
        expr: "COUNT(CASE WHEN ATOM_ID IS NULL OR ATOM_ID2 IS NULL THEN 1 END)"
        synonyms: [unlinked bonds, orphan bond records, bonds missing an atom]
        desc: "Count of bond records where either ATOM_ID or ATOM_ID2 is missing, so the bond cannot be fully resolved to two atoms."
    dimensions:
      - id: bond_id
        type: physical
        column: "bond_id"
        column_in_sql: "BOND_ID"
        synonyms: [bond identifier, bond key]
        role: SliceKey
      - id: atom_id
        type: physical
        column: "atom_id"
        column_in_sql: "ATOM_ID"
        synonyms: [primary atom ID, first atom identifier]
        role: SliceKey
      - id: atom_id2
        type: physical
        column: "atom_id2"
        column_in_sql: "ATOM_ID2"
        synonyms: [secondary atom ID, second atom identifier]
        role: SliceKey
      - id: atom_pair
        type: derived
        logic: "ATOM_ID || '-' || ATOM_ID2"
        synonyms: [atom connection, bond atom pair, atom link key]
        role: SliceKey
      - id: bond_completeness
        type: derived
        logic: "CASE WHEN NOT ATOM_ID IS NULL AND NOT ATOM_ID2 IS NULL THEN 'Complete' ELSE 'Incomplete' END"
        synonyms: [record completeness, bond linkage status, data completeness flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - ATOM_ID (CLOB): The unique identifier of the primary atom participating in a bond.
      - ATOM_ID2 (CLOB): The identifier of the second atom participating in a bond.
      - BOND_ID (CLOB): The unique identifier for a bond record connecting two atoms.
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
      - id: total_molecules
        expr: "COUNT(*)"
        synonyms: [molecule count, number of compounds, compounds under review, total compounds]
        desc: "Count of all molecule records in the table, regardless of label or identifier completeness."
      - id: identified_molecule_count
        expr: "COUNT(MOLECULE_ID)"
        synonyms: [molecules with ID, identified compounds, registered molecules]
        desc: "Count of molecule records that have a non-null MOLECULE_ID."
      - id: labeled_molecule_count
        expr: "COUNT(LABEL)"
        synonyms: [molecules with name, named compounds, labeled compounds]
        desc: "Count of molecule records that have a non-null LABEL value."
      - id: unlabeled_molecule_count
        expr: "COUNT(CASE WHEN TRIM(LABEL) IS NULL THEN 1 END)"
        synonyms: [missing label count, unnamed molecules, label gaps]
        desc: "Count of molecule records with a null or blank LABEL value, useful for data quality monitoring."
      - id: label_completeness_pct
        expr: "CAST(COUNT(CASE WHEN NOT TRIM(LABEL) IS NULL THEN 1 END) * 100.0 AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [label coverage, percent labeled, label fill rate]
        desc: "Percentage of molecule records that have a non-blank LABEL value."
      - id: id_completeness_pct
        expr: "CAST(COUNT(MOLECULE_ID) * 100.0 AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [ID coverage, percent with identifier, identifier fill rate]
        desc: "Percentage of molecule records that have a non-null MOLECULE_ID value."
    dimensions:
      - id: molecule_label
        type: derived
        logic: "LABEL"
        synonyms: [molecule name, compound name, chemical name, display name]
        role: SliceKey
      - id: molecule_id
        type: physical
        column: "molecule_id"
        column_in_sql: "MOLECULE_ID"
        synonyms: [compound ID, molecule key, chemical identifier]
        role: SliceKey
      - id: label_status
        type: derived
        logic: "CASE WHEN TRIM(LABEL) IS NULL THEN 'Unlabeled' ELSE 'Labeled' END"
        synonyms: [label completeness, naming status, label presence]
        role: SliceKey
      - id: identifier_status
        type: derived
        logic: "CASE WHEN MOLECULE_ID IS NULL THEN 'Missing ID' ELSE 'Identified' END"
        synonyms: [ID status, identifier presence, key completeness]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - LABEL (CLOB): The descriptive text label or name associated with the molecule record.
      - MOLECULE_ID (CLOB): The unique identifier assigned to a molecule record in the database.
    joins:
      - target_table: bond
        condition: "LEFT JOIN TOXICOLOGY.BOND ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.BOND.MOLECULE_ID"
        cardinality: many_to_one
      - target_table: atom
        condition: "LEFT JOIN TOXICOLOGY.ATOM ON TOXICOLOGY.MOLECULE.MOLECULE_ID = TOXICOLOGY.ATOM.MOLECULE_ID"
        cardinality: many_to_one
