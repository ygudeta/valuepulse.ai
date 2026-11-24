semantic_models:
  - table_name: cards
    name: "Card Game Card Catalog"
    type: Physical Table
    measures:
      - id: total_cards
        expr: "COUNT(*)"
        synonyms: [card count, catalog size, number of cards, record count]
        desc: "Count of all card records in the catalog."
      - id: unique_card_uuids
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [distinct printings, unique card records, unique UUIDs]
        desc: "Count of distinct card UUIDs, one per individual card printi..."
      - id: unique_card_names
        expr: "COUNT(DISTINCT name)"
        synonyms: [distinct card names, unique titles, card titles count]
        desc: "Count of distinct card names, which collapses reprints and a..."
      - id: unique_oracle_cards
        expr: "COUNT(DISTINCT scryfallOracleId)"
        synonyms: [distinct oracle cards, unique rules cards]
        desc: "Count of distinct Scryfall Oracle IDs, representing unique g..."
      - id: unique_sets
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [set count, number of sets, distinct expansions]
        desc: "Count of distinct set codes in the catalog."
      - id: avg_cards_per_set
        expr: "CAST(COUNT(*) AS REAL) / NULLIF(COUNT(DISTINCT setCode), 0)"
        synonyms: [cards per set, set size average, average set size]
        desc: "Average number of card records per distinct set code."
      - id: unique_artists
        expr: "COUNT(DISTINCT artist)"
        synonyms: [artist count, number of illustrators, distinct illustrators]
        desc: "Count of distinct artists credited on cards."
      - id: promo_cards
        expr: "SUM(CASE WHEN isPromo = 1 THEN 1 ELSE 0 END)"
        synonyms: [promotional cards, promo count]
        desc: "Count of cards flagged as promotional."
      - id: promo_rate
        expr: "CAST(SUM(CASE WHEN isPromo = 1 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [promo share, percent promo, promotional percentage]
        desc: "Share of all cards that are flagged as promotional."
      - id: reprint_cards
        expr: "SUM(CASE WHEN isReprint = 1 THEN 1 ELSE 0 END)"
        synonyms: [reprints, reprinted cards]
        desc: "Count of cards flagged as reprints of an earlier printing."
      - id: reprint_rate
        expr: "CAST(SUM(CASE WHEN isReprint = 1 THEN 1 ELSE 0 END) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [reprint share, percent reprints]
        desc: "Share of all cards that are reprints."
      - id: reserved_cards
        expr: "SUM(CASE WHEN isReserved = 1 THEN 1 ELSE 0 END)"
        synonyms: [reserved cards, reserved list count]
        desc: "Count of cards on the reserved list."
      - id: online_only_cards
        expr: "SUM(CASE WHEN isOnlineOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [digital only cards, online exclusives]
        desc: "Count of cards available only in online or digital formats."
      - id: full_art_cards
        expr: "SUM(CASE WHEN isFullArt = 1 THEN 1 ELSE 0 END)"
        synonyms: [full art count, full illustration cards]
        desc: "Count of cards with full-art illustrations."
      - id: alternative_cards
        expr: "SUM(CASE WHEN isAlternative = 1 THEN 1 ELSE 0 END)"
        synonyms: [alt art cards, alternate versions]
        desc: "Count of cards flagged as alternative versions."
      - id: starter_cards
        expr: "SUM(CASE WHEN isStarter = 1 THEN 1 ELSE 0 END)"
        synonyms: [starter product cards, starter set cards]
        desc: "Count of cards included in starter products."
      - id: foil_available_cards
        expr: "SUM(CASE WHEN hasFoil = 1 THEN 1 ELSE 0 END)"
        synonyms: [foil cards, foil eligible count]
        desc: "Count of cards that exist in a foil version."
      - id: non_foil_available_cards
        expr: "SUM(CASE WHEN hasNonFoil = 1 THEN 1 ELSE 0 END)"
        synonyms: [non foil cards, regular finish cards]
        desc: "Count of cards that exist in a non-foil version."
      - id: multi_face_cards
        expr: "SUM(CASE WHEN NOT otherFaceIds IS NULL THEN 1 ELSE 0 END)"
        synonyms: [double faced cards, two-sided cards]
        desc: "Count of cards that have one or more additional faces, such ..."
      - id: avg_converted_mana_cost
        expr: "AVG(convertedManaCost)"
        synonyms: [average mana value, avg CMC, average mana cost]
        desc: "Average converted mana cost (mana value) across cards."
      - id: max_converted_mana_cost
        expr: "MAX(convertedManaCost)"
        synonyms: [max mana value, highest CMC]
        desc: "Highest converted mana cost among cards."
      - id: avg_edhrec_rank
        expr: "AVG(CAST(edhrecRank AS REAL))"
        synonyms: [average popularity rank, avg EDHREC]
        desc: "Average EDHREC popularity rank for cards that have a rank; l..."
      - id: cards_with_edhrec_rank
        expr: "COUNT(edhrecRank)"
        synonyms: [ranked cards, popular cards count]
        desc: "Count of cards that have an EDHREC popularity rank."
      - id: cards_with_tcgplayer_id
        expr: "COUNT(tcgplayerProductId)"
        synonyms: [tcgplayer linked cards, priced cards proxy]
        desc: "Count of cards linked to a TCGplayer product, a proxy for ma..."
      - id: missing_text_cards
        expr: "SUM(CASE WHEN text IS NULL OR LTRIM(RTRIM(text)) = '' THEN 1 ELSE 0 END)"
        synonyms: [textless cards, empty text count, data quality gap]
        desc: "Count of cards with no rules text, useful for data quality c..."
      - id: textless_cards
        expr: "SUM(CASE WHEN isTextless = 1 THEN 1 ELSE 0 END)"
        synonyms: [no text cards, textless count]
        desc: "Count of cards flagged as textless."
    dimensions:
      - id: set_code
        type: derived
        logic: "setCode"
        synonyms: [set, expansion, release code, set abbreviation]
        role: SliceKey
      - id: rarity
        type: physical
        column: "rarity"
        column_in_sql: "rarity"
        synonyms: [card rarity, rarity tier]
        role: SliceKey
      - id: card_type
        type: derived
        logic: "\"type\""
        synonyms: [type line, type]
        role: SliceKey
      - id: primary_card_type
        type: derived
        logic: "CASE WHEN types LIKE '%Creature%' THEN 'Creature' WHEN types LIKE '%Planeswalker%' THEN 'Planeswalker' WHEN types LIKE '%Instant%' THEN 'Instant' WHEN types LIKE '%Sorcery%' THEN 'Sorcery' WHEN types LIKE '%Enchantment%' THEN 'Enchantment' WHEN types LIKE '%Artifact%' THEN 'Artifact' WHEN types LIKE '%Land%' THEN 'Land' WHEN types IS NULL THEN 'Unknown' ELSE 'Other' END"
        synonyms: [main card category, card category, card kind]
        role: SliceKey
      - id: card_types
        type: derived
        logic: "types"
        synonyms: [types, type list]
        role: SliceKey
      - id: supertype
        type: derived
        logic: "supertypes"
        synonyms: [super type, legendary status]
        role: SliceKey
      - id: subtype
        type: derived
        logic: "subtypes"
        synonyms: [card subtype, creature type, tribe]
        role: SliceKey
      - id: layout
        type: physical
        column: "layout"
        column_in_sql: "layout"
        synonyms: [card layout, card format]
        role: SliceKey
      - id: face_structure
        type: derived
        logic: "CASE WHEN NOT otherFaceIds IS NULL THEN 'Multi-Face' ELSE 'Single-Face' END"
        synonyms: [double faced flag, face count group]
        role: SliceKey
      - id: border_color
        type: derived
        logic: "borderColor"
        synonyms: [border, frame border]
        role: SliceKey
      - id: frame_version
        type: derived
        logic: "frameVersion"
        synonyms: [frame, card frame, template version]
        role: SliceKey
      - id: availability
        type: physical
        column: "availability"
        column_in_sql: "availability"
        synonyms: [platform availability, format availability]
        role: SliceKey
      - id: color_identity
        type: derived
        logic: "colorIdentity"
        synonyms: [colour identity, identity colors]
        role: SliceKey
      - id: color_group
        type: derived
        logic: "CASE WHEN colorIdentity IS NULL OR LTRIM(RTRIM(colorIdentity)) IN ('', '[]') THEN 'Colorless' WHEN LENGTH(CAST(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(colorIdentity, ',', ''), ' ', ''), '[', ''), ']', ''), '''', '') AS TEXT)) = 1 THEN 'Monocolor' WHEN LENGTH(CAST(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(colorIdentity, ',', ''), ' ', ''), '[', ''), ']', ''), '''', '') AS TEXT)) > 1 THEN 'Multicolor' ELSE 'Colorless' END"
        synonyms: [color category, mono or multi color]
        role: SliceKey
      - id: mana_value_bucket
        type: derived
        logic: "CASE WHEN convertedManaCost IS NULL THEN 'Unknown' WHEN convertedManaCost = 0 THEN '0' WHEN convertedManaCost BETWEEN 1 AND 2 THEN '1-2' WHEN convertedManaCost BETWEEN 3 AND 4 THEN '3-4' WHEN convertedManaCost BETWEEN 5 AND 6 THEN '5-6' ELSE '7+' END"
        synonyms: [CMC bucket, mana cost band, mana curve bucket]
        role: SliceKey
      - id: is_promo
        type: derived
        logic: "CASE WHEN isPromo = 1 THEN 'Promo' ELSE 'Non-Promo' END"
        synonyms: [promotional status, promo indicator]
        role: SliceKey
      - id: is_reprint
        type: derived
        logic: "CASE WHEN isReprint = 1 THEN 'Reprint' ELSE 'Original' END"
        synonyms: [reprint status, original or reprint]
        role: SliceKey
      - id: is_reserved
        type: derived
        logic: "CASE WHEN isReserved = 1 THEN 'Reserved' ELSE 'Not Reserved' END"
        synonyms: [reserved status, reserved list]
        role: SliceKey
      - id: is_online_only
        type: derived
        logic: "CASE WHEN isOnlineOnly = 1 THEN 'Online Only' ELSE 'Paper Available' END"
        synonyms: [digital only, online status]
        role: SliceKey
      - id: finish_availability
        type: derived
        logic: "CASE WHEN hasFoil = 1 AND hasNonFoil = 1 THEN 'Foil and Non-Foil' WHEN hasFoil = 1 THEN 'Foil Only' WHEN hasNonFoil = 1 THEN 'Non-Foil Only' ELSE 'Unknown' END"
        synonyms: [foil status, finish type, foil availability]
        role: SliceKey
      - id: release_year
        type: derived
        logic: "YEAR(DATE(DATE(originalReleaseDate)))"
        synonyms: [original release year, year released, print year]
        role: MeasureCandidate
      - id: release_decade
        type: derived
        logic: "CASE WHEN DATE(originalReleaseDate) IS NULL THEN 'Unknown' ELSE CAST(YEAR(DATE(DATE(originalReleaseDate))) / 10 * 10 AS TEXT(4)) + 's' END"
        synonyms: [release era, decade]
        role: SliceKey
      - id: artist
        type: physical
        column: "artist"
        column_in_sql: "artist"
        synonyms: [illustrator, card artist, art credit]
        role: SliceKey
      - id: card_name
        type: derived
        logic: "name"
        synonyms: [title, card title, product name]
        role: SliceKey
      - id: name_first_letter
        type: derived
        logic: "UPPER(LEFT(CAST(name AS TEXT), 1))"
        synonyms: [alphabet group, initial letter]
        role: SliceKey
      - id: has_edhrec_rank
        type: derived
        logic: "CASE WHEN NOT edhrecRank IS NULL THEN 'Ranked' ELSE 'Not Ranked' END"
        synonyms: [popularity ranked, EDHREC coverage]
        role: SliceKey
      - id: has_arena_id
        type: derived
        logic: "CASE WHEN NOT mtgArenaId IS NULL THEN 'Arena Linked' ELSE 'Not Arena Linked' END"
        synonyms: [arena status, digital client availability]
        role: SliceKey
      - id: is_starter
        type: derived
        logic: "CASE WHEN isStarter = 1 THEN 'Starter' ELSE 'Non-Starter' END"
        synonyms: [starter product flag]
        role: SliceKey
      - id: is_full_art
        type: derived
        logic: "CASE WHEN isFullArt = 1 THEN 'Full Art' ELSE 'Standard Art' END"
        synonyms: [art style, full illustration flag]
        role: SliceKey
      - id: is_timeshifted
        type: derived
        logic: "CASE WHEN isTimeshifted = 1 THEN 'Timeshifted' ELSE 'Standard' END"
        synonyms: [timeshift status]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - artist (nvarchar)
      - asciiName (nvarchar)
      - availability (nvarchar)
      - borderColor (nvarchar)
      - cardKingdomFoilId (nvarchar)
      - cardKingdomId (nvarchar)
      - colorIdentity (nvarchar)
      - colorIndicator (nvarchar)
      - colors (nvarchar)
      - convertedManaCost (float)
      - duelDeck (nvarchar)
      - edhrecRank (bigint)
      - faceConvertedManaCost (float)
      - faceName (nvarchar)
      - flavorName (nvarchar)
      - flavorText (nvarchar)
      - frameEffects (nvarchar)
      - frameVersion (nvarchar)
      - hand (nvarchar)
      - hasAlternativeDeckLimit (bigint)
      - hasContentWarning (bigint)
      - hasFoil (bigint)
      - hasNonFoil (bigint)
      - id (bigint)
      - isAlternative (bigint)
      - isFullArt (bigint)
      - isOnlineOnly (bigint)
      - isOversized (bigint)
      - isPromo (bigint)
      - isReprint (bigint)
      - isReserved (bigint)
      - isStarter (bigint)
      - isStorySpotlight (bigint)
      - isTextless (bigint)
      - isTimeshifted (bigint)
      - keywords (nvarchar)
      - layout (nvarchar)
      - leadershipSkills (nvarchar)
      - life (nvarchar)
      - loyalty (nvarchar)
      - manaCost (nvarchar)
      - mcmId (nvarchar)
      - mcmMetaId (nvarchar)
      - mtgArenaId (nvarchar)
      - mtgjsonV4Id (nvarchar)
      - mtgoFoilId (nvarchar)
      - mtgoId (nvarchar)
      - multiverseId (nvarchar)
      - name (nvarchar)
      - number (nvarchar)
      - originalReleaseDate (nvarchar)
      - originalText (nvarchar)
      - originalType (nvarchar)
      - otherFaceIds (nvarchar)
      - power (nvarchar)
      - printings (nvarchar)
      - promoTypes (nvarchar)
      - purchaseUrls (nvarchar)
      - rarity (nvarchar)
      - scryfallId (nvarchar)
      - scryfallIllustrationId (nvarchar)
      - scryfallOracleId (nvarchar)
      - setCode (nvarchar)
      - side (nvarchar)
      - subtypes (nvarchar)
      - supertypes (nvarchar)
      - tcgplayerProductId (nvarchar)
      - text (nvarchar)
      - toughness (nvarchar)
      - type (nvarchar)
      - types (nvarchar)
      - uuid (nvarchar)
      - variations (nvarchar)
      - watermark (nvarchar)
    joins:
      - target_table: set_translations
        condition: "LEFT JOIN set_translations ON cards.setCode = set_translations.setCode"
        cardinality: many_to_one
      - target_table: foreign_data
        condition: "LEFT JOIN foreign_data ON cards.uuid = foreign_data.uuid"
        cardinality: many_to_one
      - target_table: rulings
        condition: "LEFT JOIN rulings ON cards.uuid = rulings.uuid"
        cardinality: many_to_one
      - target_table: legalities
        condition: "LEFT JOIN legalities ON cards.uuid = legalities.uuid"
        cardinality: many_to_one
      - target_table: sets
        condition: "LEFT JOIN sets ON cards.setCode = sets.code"
        cardinality: many_to_one
      - target_table: foreign_data
        condition: "LEFT JOIN foreign_data ON cards.multiverseId = foreign_data.multiverseid"
        cardinality: many_to_one
  - table_name: foreign_data
    name: "Localized Card Game Records"
    type: Physical Table
    measures:
      - id: total_foreign_records
        expr: "COUNT(*)"
        synonyms: [total translations, row count, foreign card records, localized card count]
        desc: "Count of all rows in the foreign card dataset, one row per c..."
      - id: distinct_cards
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique cards, cards with translations, distinct card UUIDs]
        desc: "Count of unique card UUIDs that have at least one foreign-la..."
      - id: distinct_printings
        expr: "COUNT(DISTINCT multiverseid)"
        synonyms: [unique printings, distinct multiverse IDs, printing count]
        desc: "Count of unique Gatherer multiverse IDs represented in the f..."
      - id: distinct_languages
        expr: "COUNT(DISTINCT language)"
        synonyms: [language count, number of languages, localized languages]
        desc: "Count of distinct languages with foreign card records."
      - id: distinct_card_names
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique names, distinct printed names]
        desc: "Count of unique printed card names across all foreign-langua..."
      - id: avg_records_per_card
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT uuid), 0)"
        synonyms: [average translations per card, translation depth, avg localizations per card]
        desc: "Average number of foreign-language records per distinct card..."
      - id: avg_records_per_language
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT language), 0)"
        synonyms: [average cards per language, language volume average]
        desc: "Average number of foreign card records per language."
      - id: records_with_rules_text
        expr: "SUM(CASE WHEN NOT text IS NULL AND LTRIM(RTRIM(text)) <> '' THEN 1 ELSE 0 END)"
        synonyms: [translated rules text count, records with ability text]
        desc: "Count of records that contain non-blank official rules text."
      - id: rules_text_coverage_pct
        expr: "100.0 * SUM(CASE WHEN NOT text IS NULL AND LTRIM(RTRIM(text)) <> '' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [rules text completeness, text translation completeness, ability text coverage]
        desc: "Percentage of foreign records that include non-blank rules t..."
      - id: records_with_flavor_text
        expr: "SUM(CASE WHEN NOT flavorText IS NULL AND LTRIM(RTRIM(flavorText)) <> '' THEN 1 ELSE 0 END)"
        synonyms: [flavor text count, records with narrative text]
        desc: "Count of records that contain non-blank flavor text."
      - id: flavor_text_coverage_pct
        expr: "100.0 * SUM(CASE WHEN NOT flavorText IS NULL AND LTRIM(RTRIM(flavorText)) <> '' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [flavor translation completeness, narrative text coverage]
        desc: "Percentage of foreign records that include non-blank flavor ..."
      - id: name_completeness_pct
        expr: "100.0 * SUM(CASE WHEN NOT name IS NULL AND LTRIM(RTRIM(name)) <> '' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [name translation coverage, translated name completeness]
        desc: "Percentage of foreign records with a non-blank printed card ..."
      - id: records_missing_name
        expr: "SUM(CASE WHEN name IS NULL OR LTRIM(RTRIM(name)) = '' THEN 1 ELSE 0 END)"
        synonyms: [missing translated names, name gaps]
        desc: "Count of records with a null or blank printed card name."
      - id: records_missing_type
        expr: "SUM(CASE WHEN type IS NULL OR LTRIM(RTRIM(type)) = '' THEN 1 ELSE 0 END)"
        synonyms: [missing type line, type translation gaps]
        desc: "Count of records with a null or blank type line."
      - id: records_missing_multiverseid
        expr: "SUM(CASE WHEN multiverseid IS NULL THEN 1 ELSE 0 END)"
        synonyms: [unlinked records, missing printing IDs]
        desc: "Count of records without a Gatherer multiverse ID, which lim..."
    dimensions:
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [card type, type line, card category]
        role: SliceKey
      - id: language
        type: physical
        column: "language"
        column_in_sql: "language"
        synonyms: [language code, print language, locale]
        role: SliceKey
      - id: card_type_line
        type: derived
        logic: "COALESCE(type, 'Unknown')"
        synonyms: [type line, full card type, subtype line]
        role: SliceKey
      - id: primary_card_type
        type: derived
        logic: "CASE WHEN type IS NULL OR LTRIM(RTRIM(type)) = '' THEN 'Unknown' WHEN type LIKE '%Creature%' THEN 'Creature' WHEN type LIKE '%Instant%' THEN 'Instant' WHEN type LIKE '%Sorcery%' THEN 'Sorcery' WHEN type LIKE '%Land%' THEN 'Land' WHEN type LIKE '%Enchantment%' THEN 'Enchantment' WHEN type LIKE '%Artifact%' THEN 'Artifact' WHEN type LIKE '%Planeswalker%' THEN 'Planeswalker' ELSE 'Other' END"
        synonyms: [card category, main card type, card class]
        role: SliceKey
      - id: card_name
        type: derived
        logic: "COALESCE(name, 'Unknown')"
        synonyms: [printed name, translated card name, card title]
        role: SliceKey
      - id: has_rules_text
        type: derived
        logic: "CASE WHEN NOT text IS NULL AND LTRIM(RTRIM(text)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [has ability text, rules text present, text translated flag]
        role: SliceKey
      - id: has_flavor_text
        type: derived
        logic: "CASE WHEN NOT flavorText IS NULL AND LTRIM(RTRIM(flavorText)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [has narrative text, flavor text present]
        role: SliceKey
      - id: translation_completeness_status
        type: derived
        logic: "CASE WHEN (NOT name IS NULL AND LTRIM(RTRIM(name)) <> '') AND (NOT text IS NULL AND LTRIM(RTRIM(text)) <> '') AND (NOT flavorText IS NULL AND LTRIM(RTRIM(flavorText)) <> '') THEN 'Complete' WHEN (name IS NULL OR LTRIM(RTRIM(name)) = '') AND (text IS NULL OR LTRIM(RTRIM(text)) = '') AND (flavorText IS NULL OR LTRIM(RTRIM(flavorText)) = '') THEN 'Missing' ELSE 'Partial' END"
        synonyms: [localization status, completeness band, translation quality flag]
        role: SliceKey
      - id: has_multiverse_id
        type: derived
        logic: "CASE WHEN NOT multiverseid IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [linked to printing, has Gatherer ID]
        role: SliceKey
      - id: card_uuid
        type: derived
        logic: "uuid"
        synonyms: [card key, cross-system card ID, global card identifier]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - flavorText (nvarchar)
      - id (bigint)
      - language (nvarchar)
      - multiverseid (bigint)
      - name (nvarchar)
      - text (nvarchar)
      - type (nvarchar)
      - uuid (nvarchar)
    joins:
      - target_table: rulings
        condition: "LEFT JOIN rulings ON foreign_data.uuid = rulings.uuid"
        cardinality: many_to_one
      - target_table: legalities
        condition: "LEFT JOIN legalities ON foreign_data.uuid = legalities.uuid"
        cardinality: many_to_one
      - target_table: cards
        condition: "LEFT JOIN cards ON foreign_data.uuid = cards.uuid"
        cardinality: many_to_one
      - target_table: cards
        condition: "LEFT JOIN cards ON foreign_data.multiverseid = cards.multiverseId"
        cardinality: many_to_one
  - table_name: legalities
    name: "Card Format Legality Status"
    type: Physical Table
    measures:
      - id: total_legality_records
        expr: "COUNT(*)"
        synonyms: [legality row count, total card format rulings, record count]
        desc: "Count of all card-format legality rows in the table, one row..."
      - id: distinct_cards
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique cards, card count, number of cards]
        desc: "Count of unique cards (uuid) that have at least one legality..."
      - id: distinct_formats
        expr: "COUNT(DISTINCT LOWER(TRIM(format)))"
        synonyms: [format count, number of formats, play format count]
        desc: "Count of unique play formats represented in the legality dat..."
      - id: legal_records
        expr: "COUNT(CASE WHEN LOWER(TRIM(status)) = 'legal' THEN 1 END)"
        synonyms: [legal count, legal card format entries, legal listings]
        desc: "Count of legality rows where the card is fully legal in the ..."
      - id: restricted_records
        expr: "COUNT(CASE WHEN LOWER(TRIM(status)) = 'restricted' THEN 1 END)"
        synonyms: [restricted count, restricted listings, limited to one copy count]
        desc: "Count of legality rows where the card is restricted (typical..."
      - id: banned_records
        expr: "COUNT(CASE WHEN LOWER(TRIM(status)) = 'banned' THEN 1 END)"
        synonyms: [ban count, banned listings, prohibited count]
        desc: "Count of legality rows where the card is banned in the forma..."
      - id: playable_records
        expr: "COUNT(CASE WHEN LOWER(TRIM(status)) IN ('legal', 'restricted') THEN 1 END)"
        synonyms: [playable count, eligible records, permitted records]
        desc: "Count of legality rows where the card can be played, meaning..."
      - id: legal_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN LOWER(TRIM(status)) = 'legal' THEN 1 END) / NULLIF(COUNT(*), 0) AS REAL(9, 2))"
        synonyms: [percent legal, legal rate, legal percentage]
        desc: "Percentage of legality rows that are fully legal. Share of t..."
      - id: restricted_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN LOWER(TRIM(status)) = 'restricted' THEN 1 END) / NULLIF(COUNT(*), 0) AS REAL(9, 2))"
        synonyms: [percent restricted, restriction rate, restricted percentage]
        desc: "Percentage of legality rows that are restricted."
      - id: banned_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN LOWER(TRIM(status)) = 'banned' THEN 1 END) / NULLIF(COUNT(*), 0) AS REAL(9, 2))"
        synonyms: [percent banned, ban rate, banned percentage]
        desc: "Percentage of legality rows that are banned. Measures ban in..."
      - id: playable_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN LOWER(TRIM(status)) IN ('legal', 'restricted') THEN 1 END) / NULLIF(COUNT(*), 0) AS REAL(9, 2))"
        synonyms: [playable rate, format eligibility rate, percent playable]
        desc: "Percentage of legality rows that are legal or restricted, me..."
      - id: cards_legal_in_any_format
        expr: "COUNT(DISTINCT CASE WHEN LOWER(TRIM(status)) = 'legal' THEN uuid END)"
        synonyms: [cards with any legal status, distinct legal cards]
        desc: "Count of distinct cards that are legal in at least one forma..."
      - id: cards_banned_in_any_format
        expr: "COUNT(DISTINCT CASE WHEN LOWER(TRIM(status)) = 'banned' THEN uuid END)"
        synonyms: [banned card count, distinct banned cards, cards with any ban]
        desc: "Count of distinct cards that are banned in at least one form..."
      - id: avg_formats_per_card
        expr: "CAST(1.0 * COUNT(*) / NULLIF(COUNT(DISTINCT uuid), 0) AS REAL(9, 2))"
        synonyms: [formats per card, legality rows per card, average format coverage]
        desc: "Average number of legality rows per card, approximating how ..."
    dimensions:
      - id: legality_status
        type: derived
        logic: "status"
        synonyms: [status, play status, legality]
        role: SliceKey
      - id: format_name
        type: derived
        logic: "LOWER(TRIM(format))"
        synonyms: [format, game format, play format]
        role: SliceKey
      - id: legality_status_group
        type: derived
        logic: "CASE WHEN LOWER(TRIM(status)) = 'legal' THEN 'Legal' WHEN LOWER(TRIM(status)) = 'restricted' THEN 'Restricted' WHEN LOWER(TRIM(status)) = 'banned' THEN 'Banned' WHEN LOWER(TRIM(status)) IN ('not legal', 'not_legal', 'notlegal') THEN 'Not Legal' ELSE 'Unknown' END"
        synonyms: [status category, legality category, legal group]
        role: SliceKey
      - id: playability_group
        type: derived
        logic: "CASE WHEN LOWER(TRIM(status)) IN ('legal', 'restricted') THEN 'Playable' ELSE 'Not Playable' END"
        synonyms: [eligibility group, playable flag, can play]
        role: SliceKey
      - id: format_category
        type: derived
        logic: "CASE WHEN LOWER(TRIM(format)) IN ('standard', 'pioneer', 'historic', 'alchemy', 'explorer', 'timeless') THEN 'Rotating Constructed' WHEN LOWER(TRIM(format)) IN ('modern', 'legacy', 'vintage', 'pauper') THEN 'Eternal Constructed' WHEN LOWER(TRIM(format)) IN ('commander', 'paupercommander', 'brawl', 'standardbrawl', 'oathbreaker', 'duel', 'premodern', 'oldschool') THEN 'Multiplayer and Casual' ELSE 'Other' END"
        synonyms: [format group, format type, play style category]
        role: SliceKey
      - id: is_constructed_format
        type: derived
        logic: "CASE WHEN LOWER(TRIM(format)) IN ('commander', 'paupercommander', 'brawl', 'standardbrawl', 'oathbreaker', 'duel', 'premodern', 'oldschool') THEN 'Casual' ELSE 'Constructed' END"
        synonyms: [constructed flag, competitive flag, sanctioned format]
        role: SliceKey
      - id: format_status_pair
        type: derived
        logic: "LOWER(TRIM(format)) + ' | ' + LOWER(TRIM(status))"
        synonyms: [format status key, format legality combo]
        role: SliceKey
      - id: card_uuid
        type: derived
        logic: "uuid"
        synonyms: [card id, card key, unique card identifier]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - format (nvarchar)
      - id (bigint)
      - status (nvarchar)
      - uuid (nvarchar)
    joins:
      - target_table: foreign_data
        condition: "LEFT JOIN foreign_data ON legalities.uuid = foreign_data.uuid"
        cardinality: many_to_one
      - target_table: rulings
        condition: "LEFT JOIN rulings ON legalities.uuid = rulings.uuid"
        cardinality: many_to_one
      - target_table: cards
        condition: "LEFT JOIN cards ON legalities.uuid = cards.uuid"
        cardinality: many_to_one
  - table_name: rulings
    name: "Card Game Rulings Reference"
    type: Physical Table
    measures:
      - id: ruling_count
        expr: "COUNT(*)"
        synonyms: [number of rulings, total rulings, ruling volume]
        desc: "Total number of official rulings in the table."
      - id: distinct_card_count
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [cards with rulings, unique cards ruled, ruled card count]
        desc: "Number of unique cards (by uuid) that have at least one ruli..."
      - id: avg_rulings_per_card
        expr: "CAST(COUNT(*) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT uuid), 0)"
        synonyms: [rulings per card, ruling density, clarifications per card]
        desc: "Average number of rulings per distinct card, indicating how ..."
      - id: rulings_with_text_count
        expr: "COUNT(text)"
        synonyms: [populated ruling text count, non-empty rulings]
        desc: "Number of rulings that have non-null text content."
      - id: text_completeness_pct
        expr: "CAST(COUNT(text) AS REAL(18, 4)) / NULLIF(COUNT(*), 0)"
        synonyms: [text fill rate, ruling text coverage, text completeness ratio]
        desc: "Share of rulings that include non-null text content, a data ..."
      - id: avg_ruling_text_length
        expr: "AVG(CAST(LENGTH(CAST(text AS TEXT)) AS REAL(18, 4)))"
        synonyms: [avg ruling length, mean text length, average explanation length]
        desc: "Average character length of ruling text, a proxy for explana..."
      - id: max_ruling_text_length
        expr: "MAX(LENGTH(CAST(text AS TEXT)))"
        synonyms: [longest ruling, max text length]
        desc: "Longest ruling text length in characters."
      - id: total_ruling_characters
        expr: "SUM(LENGTH(CAST(text AS TEXT)))"
        synonyms: [total text volume, content character count]
        desc: "Sum of character lengths across all ruling text, useful for ..."
      - id: long_ruling_count
        expr: "SUM(CASE WHEN LENGTH(CAST(text AS TEXT)) > 500 THEN 1 ELSE 0 END)"
        synonyms: [complex rulings, lengthy clarifications, high complexity rulings]
        desc: "Number of rulings longer than 500 characters, often indicati..."
      - id: dated_ruling_count
        expr: "COUNT(DATE(date))"
        synonyms: [valid dated rulings, parseable ruling dates]
        desc: "Number of rulings whose date value parses successfully as a ..."
      - id: date_parse_failure_count
        expr: "SUM(CASE WHEN DATE(date) IS NULL THEN 1 ELSE 0 END)"
        synonyms: [invalid ruling dates, unparseable dates, bad date count]
        desc: "Number of rulings whose date text cannot be converted to a v..."
      - id: earliest_ruling_date
        expr: "MIN(DATE(date))"
        synonyms: [first ruling date, oldest ruling, start date]
        desc: "Earliest valid ruling date in the selected context."
      - id: latest_ruling_date
        expr: "MAX(DATE(date))"
        synonyms: [last ruling date, newest ruling, end date]
        desc: "Most recent valid ruling date in the selected context."
      - id: ruling_id_max
        expr: "MAX(id)"
        synonyms: [latest ruling key, max record id, highest id]
        desc: "Highest surrogate key value, useful for detecting ingestion ..."
    dimensions:
      - id: card_uuid
        type: derived
        logic: "uuid"
        synonyms: [card id, card reference, card key]
        role: SliceKey
      - id: ruling_id
        type: derived
        logic: "id"
        synonyms: [ruling key, record id, surrogate key]
        role: MeasureCandidate
      - id: ruling_text
        type: derived
        logic: "text"
        synonyms: [ruling description, clarification text, ruling content]
        role: SliceKey
      - id: ruling_date
        type: derived
        logic: "DATE(date)"
        synonyms: [published date, issue date, clarification date]
        role: TimeIndex
      - id: ruling_year
        type: derived
        logic: "YEAR(DATE(DATE(date)))"
        synonyms: [year issued, ruling calendar year]
        role: MeasureCandidate
      - id: ruling_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(DATE(date))), '-Q', EXTRACT(quarter FROM DATE(date)))"
        synonyms: [quarter issued, ruling quarter label]
        role: SliceKey
      - id: ruling_year_month
        type: derived
        logic: "STRFTIME('%Y-%m', DATE(date))"
        synonyms: [month issued, monthly period, year-month]
        role: SliceKey
      - id: ruling_decade
        type: derived
        logic: "CONCAT(FLOOR(YEAR(DATE(DATE(date))) / 10) * 10, 's')"
        synonyms: [ruling era, decade issued]
        role: SliceKey
      - id: date_parse_status
        type: derived
        logic: "CASE WHEN DATE(date) IS NULL THEN 'Unparsed' ELSE 'Parsed' END"
        synonyms: [date quality status, date validity]
        role: SliceKey
      - id: has_ruling_text
        type: derived
        logic: "CASE WHEN text IS NULL OR LTRIM(RTRIM(text)) = '' THEN 'No' ELSE 'Yes' END"
        synonyms: [text present, has content, text populated flag]
        role: SliceKey
      - id: ruling_text_length_band
        type: derived
        logic: "CASE WHEN text IS NULL OR LTRIM(RTRIM(text)) = '' THEN 'Missing' WHEN LENGTH(CAST(text AS TEXT)) < 100 THEN 'Short' WHEN LENGTH(CAST(text AS TEXT)) < 300 THEN 'Medium' ELSE 'Long' END"
        synonyms: [ruling length category, explanation length group, text size band]
        role: SliceKey
      - id: ambiguity_language_flag
        type: derived
        logic: "CASE WHEN LOWER(text) LIKE '%unless%' OR LOWER(text) LIKE '%either%' OR LOWER(text) LIKE '%depends%' OR LOWER(text) LIKE '%may %' OR LOWER(text) LIKE '%if %' THEN 'Potentially Ambiguous' ELSE 'Clear' END"
        synonyms: [ambiguity indicator, conditional wording flag, unclear ruling flag]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - date (nvarchar)
      - id (bigint)
      - text (nvarchar)
      - uuid (nvarchar)
    joins:
      - target_table: foreign_data
        condition: "LEFT JOIN foreign_data ON rulings.uuid = foreign_data.uuid"
        cardinality: many_to_one
      - target_table: legalities
        condition: "LEFT JOIN legalities ON rulings.uuid = legalities.uuid"
        cardinality: many_to_one
      - target_table: cards
        condition: "LEFT JOIN cards ON rulings.uuid = cards.uuid"
        cardinality: many_to_one
  - table_name: set_translations
    name: "Card Set Translations by Language"
    type: Physical Table
    measures:
      - id: translation_count
        expr: "COUNT(id)"
        synonyms: [number of translations, translation records, total translations]
        desc: "Total number of translation records."
      - id: distinct_set_count
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [translated sets, unique sets, set coverage count]
        desc: "Number of unique sets that have at least one translation rec..."
      - id: distinct_language_count
        expr: "COUNT(DISTINCT language)"
        synonyms: [language coverage, number of languages, languages supported]
        desc: "Number of unique languages with translation coverage."
      - id: translations_per_set
        expr: "COUNT(id) * 1.0 / NULLIF(COUNT(DISTINCT setCode), 0)"
        synonyms: [average translations per set, localization depth, avg languages per set]
        desc: "Average number of translation records per set, indicating av..."
      - id: missing_translation_count
        expr: "SUM(CASE WHEN translation IS NULL OR LTRIM(RTRIM(translation)) = '' THEN 1 ELSE 0 END)"
        synonyms: [empty translations, untranslated records, blank translation count]
        desc: "Number of records where the translated text is null or blank..."
      - id: translation_completeness_rate
        expr: "SUM(CASE WHEN NOT translation IS NULL AND LTRIM(RTRIM(translation)) <> '' THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(id), 0)"
        synonyms: [localization completeness, translation coverage rate, percent translated]
        desc: "Share of translation records that contain non-blank localize..."
      - id: avg_translation_length
        expr: "AVG(CAST(LENGTH(CAST(translation AS TEXT)) AS REAL(18, 2)))"
        synonyms: [average name length, mean translation length, avg text length]
        desc: "Average character length of the localized text."
    dimensions:
      - id: language
        type: physical
        column: "language"
        column_in_sql: "language"
        synonyms: [locale, language code, language name]
        role: SliceKey
      - id: language_code_normalized
        type: derived
        logic: "UPPER(LTRIM(RTRIM(language)))"
        synonyms: [standardized language, clean language code]
        role: SliceKey
      - id: set_code
        type: derived
        logic: "setCode"
        synonyms: [set, edition code, set identifier]
        role: SliceKey
      - id: translation_status
        type: derived
        logic: "CASE WHEN translation IS NULL OR LTRIM(RTRIM(translation)) = '' THEN 'Missing' ELSE 'Translated' END"
        synonyms: [completeness status, translation flag, localization status]
        role: SliceKey
      - id: translation_length_band
        type: derived
        logic: "CASE WHEN translation IS NULL OR LENGTH(CAST(LTRIM(RTRIM(translation)) AS TEXT)) = 0 THEN 'Empty' WHEN LENGTH(CAST(translation AS TEXT)) <= 20 THEN 'Short' WHEN LENGTH(CAST(translation AS TEXT)) <= 50 THEN 'Medium' ELSE 'Long' END"
        synonyms: [text length category, name length group, translation size band]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - id (bigint)
      - language (nvarchar)
      - setCode (nvarchar)
      - translation (nvarchar)
    joins:
      - target_table: cards
        condition: "LEFT JOIN cards ON set_translations.setCode = cards.setCode"
        cardinality: many_to_one
      - target_table: sets
        condition: "LEFT JOIN sets ON set_translations.setCode = sets.code"
        cardinality: many_to_one
  - table_name: sets
    name: "Card Game Set Catalog"
    type: Physical Table
    measures:
      - id: totalSetSize
        expr: "SUM(totalSetSize)"
        synonyms: [total card count, full set size, total cards]
        desc: "The total number of cards in the set, including base, bonus,..."
      - id: baseSetSize
        expr: "SUM(baseSetSize)"
        synonyms: [base card count, core card count, main set size]
        desc: "The number of cards in the base set, excluding bonus, extra,..."
      - id: total_sets
        expr: "COUNT(*)"
        synonyms: [set count, number of sets, catalog size]
        desc: "Count of set records in the catalog."
      - id: total_set_size
        expr: "SUM(totalSetSize)"
        synonyms: [total cards, total card count, sum of set sizes]
        desc: "Sum of total cards across all sets, including base, bonus, a..."
      - id: avg_set_size
        expr: "AVG(CAST(totalSetSize AS REAL(18, 2)))"
        synonyms: [mean set size, average cards per set]
        desc: "Average total number of cards per set."
      - id: max_set_size
        expr: "MAX(totalSetSize)"
        synonyms: [max cards in set, biggest set]
        desc: "Maximum total number of cards in any single set."
      - id: min_set_size
        expr: "MIN(totalSetSize)"
        synonyms: [min cards in set, smallest set]
        desc: "Minimum total number of cards in any single set."
      - id: total_base_set_size
        expr: "SUM(baseSetSize)"
        synonyms: [base cards, core card count]
        desc: "Sum of base set card counts, excluding bonus, extra, or supp..."
      - id: avg_base_set_size
        expr: "AVG(CAST(baseSetSize AS REAL(18, 2)))"
        synonyms: [mean base set size, average core cards]
        desc: "Average number of base set cards per set."
      - id: total_bonus_cards
        expr: "SUM(COALESCE(totalSetSize, 0) - COALESCE(baseSetSize, 0))"
        synonyms: [extra cards, supplemental cards, bonus card count]
        desc: "Total number of bonus, extra, or supplemental cards across s..."
      - id: bonus_card_share_pct
        expr: "100.0 * SUM(COALESCE(totalSetSize, 0) - COALESCE(baseSetSize, 0)) / NULLIF(SUM(totalSetSize), 0)"
        synonyms: [bonus percentage, extras share]
        desc: "Percentage of all cards in sets that are bonus, extra, or su..."
      - id: online_only_set_count
        expr: "SUM(CASE WHEN isOnlineOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [digital set count, online sets]
        desc: "Number of sets available exclusively through online or digit..."
      - id: online_only_pct
        expr: "100.0 * SUM(CASE WHEN isOnlineOnly = 1 THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [digital share, online set percentage]
        desc: "Percentage of sets that are available exclusively online or ..."
      - id: foil_only_set_count
        expr: "SUM(CASE WHEN isFoilOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [foil sets]
        desc: "Number of sets printed only with foil cards."
      - id: non_foil_only_set_count
        expr: "SUM(CASE WHEN isNonFoilOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [non-foil sets, regular finish sets]
        desc: "Number of sets printed only with non-foil cards."
      - id: foreign_only_set_count
        expr: "SUM(CASE WHEN isForeignOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [non-English sets, foreign language sets]
        desc: "Number of sets released only in foreign languages and not in..."
      - id: partial_preview_set_count
        expr: "SUM(CASE WHEN isPartialPreview = 1 THEN 1 ELSE 0 END)"
        synonyms: [preview sets, partial release count]
        desc: "Number of sets released only as a partial preview of their f..."
      - id: child_set_count
        expr: "SUM(CASE WHEN NOT parentCode IS NULL AND LTRIM(RTRIM(parentCode)) <> '' THEN 1 ELSE 0 END)"
        synonyms: [related set count, promo and token set count, sub-set count]
        desc: "Number of sets linked to a parent set, such as promo or toke..."
      - id: sets_with_mcm_listing
        expr: "COUNT(mcmId)"
        synonyms: [cardmarket mapped sets]
        desc: "Number of sets mapped to a primary Cardmarket identifier."
      - id: sets_with_tcgplayer_group
        expr: "COUNT(tcgplayerGroupId)"
        synonyms: [tcgplayer mapped sets]
        desc: "Number of sets mapped to a TCGplayer group identifier."
      - id: distinct_block_count
        expr: "COUNT(DISTINCT block)"
        synonyms: [series count, number of blocks]
        desc: "Number of distinct blocks or series groupings represented in..."
      - id: distinct_set_type_count
        expr: "COUNT(DISTINCT type)"
        synonyms: [set category count, number of set types]
        desc: "Number of distinct set type classifications in the catalog."
    dimensions:
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [set type, product category, release category]
        role: SliceKey
      - id: parentCode
        type: physical
        column: "parentCode"
        column_in_sql: "parentCode"
        synonyms: [parent set code, parent set ID, associated base set code]
        role: SliceKey
      - id: name
        type: physical
        column: "name"
        column_in_sql: "name"
        synonyms: [set name, title, expansion name]
        role: SliceKey
      - id: block
        type: physical
        column: "block"
        column_in_sql: "block"
        synonyms: [set block, block name, set series]
        role: SliceKey
      - id: set_code
        type: derived
        logic: "code"
        synonyms: [set abbreviation, set key]
        role: SliceKey
      - id: set_name
        type: derived
        logic: "name"
        synonyms: [set title, product name]
        role: SliceKey
      - id: set_type
        type: derived
        logic: "COALESCE(type, 'Unknown')"
        synonyms: [set category, product type, set classification]
        role: SliceKey
      - id: block_name
        type: derived
        logic: "COALESCE(block, 'Unassigned')"
        synonyms: [series, block, set grouping]
        role: SliceKey
      - id: parent_set_code
        type: derived
        logic: "parentCode"
        synonyms: [parent code, main set code]
        role: SliceKey
      - id: is_child_set
        type: derived
        logic: "CASE WHEN NOT parentCode IS NULL AND LTRIM(RTRIM(parentCode)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [has parent set, related set flag, promo or token flag]
        role: SliceKey
      - id: release_date_value
        type: derived
        logic: "DATE(releaseDate)"
        synonyms: [launch date, official release date]
        role: TimeIndex
      - id: release_year
        type: derived
        logic: "YEAR(DATE(releaseDate))"
        synonyms: [year of release, release yr]
        role: MeasureCandidate
      - id: release_quarter
        type: derived
        logic: "CAST(YEAR(DATE(releaseDate)) AS TEXT(4)) + '-Q' + CAST(EXTRACT(QUARTER FROM DATE(releaseDate)) AS TEXT(1))"
        synonyms: [release qtr, quarterly release period]
        role: SliceKey
      - id: release_month_start
        type: derived
        logic: "DATE_FROM_PARTS(YEAR(DATE(releaseDate)), MONTH(DATE(releaseDate)), 1)"
        synonyms: [release month, monthly release period]
        role: TimeIndex
      - id: set_size_band
        type: derived
        logic: "CASE WHEN totalSetSize IS NULL THEN 'Unknown' WHEN totalSetSize < 100 THEN 'Small (<100)' WHEN totalSetSize < 250 THEN 'Medium (100-249)' WHEN totalSetSize < 400 THEN 'Large (250-399)' ELSE 'Very Large (400+)' END"
        synonyms: [set size category, size tier]
        role: SliceKey
      - id: set_availability_channel
        type: derived
        logic: "CASE WHEN isOnlineOnly = 1 THEN 'Online Only' WHEN isForeignOnly = 1 THEN 'Foreign Only' WHEN isFoilOnly = 1 THEN 'Foil Only' WHEN isNonFoilOnly = 1 THEN 'Non-Foil Only' ELSE 'Standard Paper' END"
        synonyms: [distribution channel, release format, availability type]
        role: SliceKey
      - id: is_online_only
        type: derived
        logic: "CASE WHEN isOnlineOnly = 1 THEN 'Yes' ELSE 'No' END"
        synonyms: [digital only flag, online exclusive]
        role: SliceKey
      - id: is_partial_preview
        type: derived
        logic: "CASE WHEN isPartialPreview = 1 THEN 'Yes' ELSE 'No' END"
        synonyms: [preview flag]
        role: SliceKey
      - id: has_cardmarket_listing
        type: derived
        logic: "CASE WHEN NOT mcmId IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [cardmarket mapped, mcm flag]
        role: SliceKey
      - id: has_tcgplayer_group
        type: derived
        logic: "CASE WHEN NOT tcgplayerGroupId IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [tcgplayer mapped, tcgplayer flag]
        role: SliceKey
      - id: booster_structure
        type: derived
        logic: "booster"
        synonyms: [pack composition, booster slots]
        role: SliceKey
      - id: keyrune_code
        type: derived
        logic: "keyruneCode"
        synonyms: [set icon code, symbol code]
        role: SliceKey
      - id: mtgo_code
        type: derived
        logic: "mtgoCode"
        synonyms: [online platform code, digital set code]
        role: SliceKey
      - id: cardmarket_set_name
        type: derived
        logic: "mcmName"
        synonyms: [cardmarket listing name, european marketplace name]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST
      - baseSetSize (bigint)
      - block (nvarchar)
      - booster (nvarchar)
      - code (nvarchar)
      - id (bigint)
      - isFoilOnly (bigint)
      - isForeignOnly (bigint)
      - isNonFoilOnly (bigint)
      - isOnlineOnly (bigint)
      - isPartialPreview (bigint)
      - keyruneCode (nvarchar)
      - mcmId (bigint)
      - mcmIdExtras (bigint)
      - mcmName (nvarchar)
      - mtgoCode (nvarchar)
      - name (nvarchar)
      - parentCode (nvarchar)
      - releaseDate (nvarchar)
      - tcgplayerGroupId (bigint)
      - totalSetSize (bigint)
      - type (nvarchar)
    joins:
      - target_table: cards
        condition: "LEFT JOIN cards ON sets.code = cards.setCode"
        cardinality: many_to_one
      - target_table: set_translations
        condition: "LEFT JOIN set_translations ON sets.code = set_translations.setCode"
        cardinality: many_to_one
