semantic_models:
  - table_name: cards
    name: "Card Game Card Catalog"
    type: Physical Table
    measures:
      - id: faceConvertedManaCost
        expr: "SUM(faceConvertedManaCost)"
        synonyms: [face mana value, face CMC, face mana cost total]
        desc: "The total mana value of the cost for a specific face of a multi-faced card."
      - id: convertedManaCost
        expr: "SUM(convertedManaCost)"
        synonyms: [mana value, CMC, total mana cost]
        desc: "The total mana value of the card's mana cost, ignoring X values."
      - id: total_cards
        expr: "COUNT(*)"
        synonyms: [card count, record count, catalog size, number of cards]
        desc: "Count of all card records in the catalog, including every printing and face."
      - id: distinct_card_uuids
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique card records, distinct card ids]
        desc: "Count of unique MTGJSON card identifiers, representing distinct card records."
      - id: distinct_card_names
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique cards, unique card titles, distinct card titles]
        desc: "Count of unique official card names, representing the number of unique cards regardless of printing."
      - id: distinct_sets
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [set count, number of expansions, distinct expansions]
        desc: "Count of unique set codes represented in the catalog."
      - id: distinct_artists
        expr: "COUNT(DISTINCT artist)"
        synonyms: [illustrator count, unique artists]
        desc: "Count of unique illustrators credited across card artwork."
      - id: avg_mana_value
        expr: "AVG(convertedManaCost)"
        synonyms: [average CMC, avg converted mana cost, average mana cost]
        desc: "Average total mana value of the card's mana cost, ignoring X values."
      - id: avg_face_mana_value
        expr: "AVG(faceConvertedManaCost)"
        synonyms: [average face CMC, avg face mana cost]
        desc: "Average mana value of the specific face of a multi-faced card."
      - id: avg_power
        expr: "AVG(CAST(power AS REAL))"
        synonyms: [average attack, mean power]
        desc: "Average numeric power of creature cards, excluding non-numeric values such as '*'."
      - id: avg_toughness
        expr: "AVG(CAST(toughness AS REAL))"
        synonyms: [average defense, mean toughness]
        desc: "Average numeric toughness of creature cards, excluding non-numeric values such as '*'."
      - id: avg_loyalty
        expr: "AVG(CAST(loyalty AS REAL))"
        synonyms: [average starting loyalty, mean loyalty]
        desc: "Average starting loyalty of planeswalker cards."
      - id: avg_edhrec_rank
        expr: "AVG(CAST(edhrecRank AS REAL))"
        synonyms: [average commander popularity rank, mean EDHREC rank]
        desc: "Average popularity rank on EDHREC; lower values indicate higher Commander popularity."
      - id: creature_card_count
        expr: "SUM(CASE WHEN types LIKE '%Creature%' THEN 1 ELSE 0 END)"
        synonyms: [creatures, number of creatures]
        desc: "Count of card records whose type categories include Creature."
      - id: land_card_count
        expr: "SUM(CASE WHEN types LIKE '%Land%' THEN 1 ELSE 0 END)"
        synonyms: [lands, number of lands]
        desc: "Count of card records whose type categories include Land."
      - id: reserved_card_count
        expr: "SUM(isReserved)"
        synonyms: [reserved list cards, reserved cards]
        desc: "Count of card records on the Reserved List, which will never be reprinted."
      - id: reprint_card_count
        expr: "SUM(isReprint)"
        synonyms: [reprints, reprinted cards]
        desc: "Count of card printings that are reprints of previously released cards."
      - id: reprint_rate_pct
        expr: "SUM(CAST(isReprint AS REAL)) / NULLIF(COUNT(*), 0) * 100"
        synonyms: [reprint percentage, reprint share]
        desc: "Percentage of card records that are reprints of previously released cards."
      - id: promo_card_count
        expr: "SUM(isPromo)"
        synonyms: [promotional cards, promos]
        desc: "Count of card records that are promotional printings."
      - id: online_only_card_count
        expr: "SUM(isOnlineOnly)"
        synonyms: [digital only cards, online exclusive cards]
        desc: "Count of card records that exist only in digital game versions."
      - id: full_art_card_count
        expr: "SUM(isFullArt)"
        synonyms: [full art cards, full-art printings]
        desc: "Count of card records whose artwork covers the entire card frame."
      - id: foil_available_count
        expr: "SUM(hasFoil)"
        synonyms: [foil printings, foil cards]
        desc: "Count of card printings for which a foil version was printed."
      - id: timeshifted_card_count
        expr: "SUM(isTimeshifted)"
        synonyms: [timeshifted cards, special release cards]
        desc: "Count of card printings released in a timeshifted frame as part of a special release."
      - id: cards_with_variations
        expr: "SUM(CASE WHEN NOT variations IS NULL AND LTRIM(RTRIM(variations)) <> '' THEN 1 ELSE 0 END)"
        synonyms: [cards with alternate printings, variant count]
        desc: "Count of card records that list other printings differing in artwork or treatment."
    dimensions:
      - id: types
        type: physical
        column: "types"
        column_in_sql: "types"
        synonyms: [card types, type categories, card classes]
        role: SliceKey
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [type line, card type, full type]
        role: SliceKey
      - id: supertypes
        type: physical
        column: "supertypes"
        column_in_sql: "supertypes"
        synonyms: [card supertypes, type prefixes, super types]
        role: SliceKey
      - id: subtypes
        type: physical
        column: "subtypes"
        column_in_sql: "subtypes"
        synonyms: [card subtypes, creature types, sub-classifications]
        role: SliceKey
      - id: side
        type: physical
        column: "side"
        column_in_sql: "side"
        synonyms: [card side, face side, card face designation]
        role: SliceKey
      - id: setCode
        type: physical
        column: "setCode"
        column_in_sql: "setCode"
        synonyms: [set abbreviation, expansion code, edition code]
        role: SliceKey
      - id: rarity
        type: physical
        column: "rarity"
        column_in_sql: "rarity"
        synonyms: [card rarity, rarity tier, print rarity]
        role: SliceKey
      - id: promoTypes
        type: physical
        column: "promoTypes"
        column_in_sql: "promoTypes"
        synonyms: [promotion types, promo categories, promo classification]
        role: SliceKey
      - id: originalType
        type: physical
        column: "originalType"
        column_in_sql: "originalType"
        synonyms: [original type line, printed type, first-print type]
        role: SliceKey
      - id: name
        type: physical
        column: "name"
        column_in_sql: "name"
        synonyms: [card name, title, card title]
        role: SliceKey
      - id: layout
        type: physical
        column: "layout"
        column_in_sql: "layout"
        synonyms: [card layout, card format, card structure]
        role: SliceKey
      - id: keywords
        type: physical
        column: "keywords"
        column_in_sql: "keywords"
        synonyms: [keyword abilities, ability keywords, game keywords]
        role: SliceKey
      - id: frameVersion
        type: physical
        column: "frameVersion"
        column_in_sql: "frameVersion"
        synonyms: [frame design, frame era, card frame type]
        role: SliceKey
      - id: frameEffects
        type: physical
        column: "frameEffects"
        column_in_sql: "frameEffects"
        synonyms: [frame treatments, visual effects, frame styles]
        role: SliceKey
      - id: faceName
        type: physical
        column: "faceName"
        column_in_sql: "faceName"
        synonyms: [side name, card face name, face title]
        role: SliceKey
      - id: duelDeck
        type: physical
        column: "duelDeck"
        column_in_sql: "duelDeck"
        synonyms: [duel deck name, pre-built deck, duel product]
        role: SliceKey
      - id: colors
        type: physical
        column: "colors"
        column_in_sql: "colors"
        synonyms: [card colors, color identity of cost, mana colors]
        role: SliceKey
      - id: colorIndicator
        type: physical
        column: "colorIndicator"
        column_in_sql: "colorIndicator"
        synonyms: [color indicator dot, color marker, indicator colors]
        role: SliceKey
      - id: colorIdentity
        type: physical
        column: "colorIdentity"
        column_in_sql: "colorIdentity"
        synonyms: [commander color identity, color restriction, identity colors]
        role: SliceKey
      - id: borderColor
        type: physical
        column: "borderColor"
        column_in_sql: "borderColor"
        synonyms: [card border, frame border color, border style]
        role: SliceKey
      - id: availability
        type: physical
        column: "availability"
        column_in_sql: "availability"
        synonyms: [platform availability, distribution channels, where available]
        role: SliceKey
      - id: artist
        type: physical
        column: "artist"
        column_in_sql: "artist"
        synonyms: [illustrator, artwork creator, card artist]
        role: SliceKey
      - id: set_code
        type: derived
        logic: "setCode"
        synonyms: [set, expansion code, set id]
        role: SliceKey
      - id: card_name
        type: derived
        logic: "name"
        synonyms: [card title, card]
        role: SliceKey
      - id: face_name
        type: derived
        logic: "faceName"
        synonyms: [side name, face title]
        role: SliceKey
      - id: primary_card_type
        type: derived
        logic: "CASE WHEN types LIKE '%Creature%' THEN 'Creature' WHEN types LIKE '%Planeswalker%' THEN 'Planeswalker' WHEN types LIKE '%Instant%' THEN 'Instant' WHEN types LIKE '%Sorcery%' THEN 'Sorcery' WHEN types LIKE '%Enchantment%' THEN 'Enchantment' WHEN types LIKE '%Artifact%' THEN 'Artifact' WHEN types LIKE '%Land%' THEN 'Land' WHEN types LIKE '%Battle%' THEN 'Battle' WHEN types IS NULL OR LTRIM(RTRIM(types)) = '' THEN 'Unknown' ELSE 'Other' END"
        synonyms: [card category, main type, card type group]
        role: SliceKey
      - id: type_line
        type: derived
        logic: "type"
        synonyms: [full type, type line, card type line]
        role: SliceKey
      - id: supertype_group
        type: derived
        logic: "CASE WHEN supertypes IS NULL OR LTRIM(RTRIM(supertypes)) = '' THEN 'None' WHEN supertypes LIKE '%Legendary%' THEN 'Legendary' WHEN supertypes LIKE '%Basic%' THEN 'Basic' WHEN supertypes LIKE '%Snow%' THEN 'Snow' ELSE 'Other Supertype' END"
        synonyms: [supertype, legendary status]
        role: SliceKey
      - id: subtype
        type: derived
        logic: "subtypes"
        synonyms: [creature type, race, class, land type]
        role: SliceKey
      - id: color_group
        type: derived
        logic: "CASE WHEN colors IS NULL OR LTRIM(RTRIM(colors)) = '' THEN 'Colorless' WHEN LENGTH(CAST(REPLACE(REPLACE(colors, ',', ''), ' ', '') AS TEXT)) = 1 THEN 'Mono-Colored' ELSE 'Multicolored' END"
        synonyms: [color category, color count, mono or multicolor]
        role: SliceKey
      - id: color_identity
        type: derived
        logic: "colorIdentity"
        synonyms: [commander color identity, identity colors]
        role: SliceKey
      - id: mana_value_band
        type: derived
        logic: "CASE WHEN convertedManaCost IS NULL THEN 'Unknown' WHEN convertedManaCost = 0 THEN '0' WHEN convertedManaCost <= 2 THEN '1-2' WHEN convertedManaCost <= 4 THEN '3-4' WHEN convertedManaCost <= 6 THEN '5-6' ELSE '7+' END"
        synonyms: [CMC band, mana curve bucket, cost bucket]
        role: SliceKey
      - id: power_band
        type: derived
        logic: "CASE WHEN power IS NULL OR LTRIM(RTRIM(power)) = '' THEN 'Not Applicable' WHEN CAST(power AS REAL) IS NULL THEN 'Variable' WHEN CAST(power AS REAL) <= 1 THEN '0-1' WHEN CAST(power AS REAL) <= 3 THEN '2-3' WHEN CAST(power AS REAL) <= 5 THEN '4-5' ELSE '6+' END"
        synonyms: [attack band, power tier]
        role: SliceKey
      - id: toughness_band
        type: derived
        logic: "CASE WHEN toughness IS NULL OR LTRIM(RTRIM(toughness)) = '' THEN 'Not Applicable' WHEN CAST(toughness AS REAL) IS NULL THEN 'Variable' WHEN CAST(toughness AS REAL) <= 1 THEN '0-1' WHEN CAST(toughness AS REAL) <= 3 THEN '2-3' WHEN CAST(toughness AS REAL) <= 5 THEN '4-5' ELSE '6+' END"
        synonyms: [defense band, toughness tier]
        role: SliceKey
      - id: release_year
        type: derived
        logic: "YEAR(DATE(originalReleaseDate))"
        synonyms: [original release year, first release year, year released]
        role: MeasureCandidate
      - id: release_decade
        type: derived
        logic: "FLOOR(YEAR(DATE(originalReleaseDate)) / 10) * 10"
        synonyms: [release era, decade of release]
        role: MeasureCandidate
      - id: print_category
        type: derived
        logic: "CASE WHEN isReprint = 1 THEN 'Reprint' ELSE 'Original' END"
        synonyms: [reprint status, original or reprint]
        role: SliceKey
      - id: promo_status
        type: derived
        logic: "CASE WHEN isPromo = 1 THEN 'Promo' ELSE 'Non-Promo' END"
        synonyms: [promotional flag, is promo]
        role: SliceKey
      - id: promo_type
        type: derived
        logic: "promoTypes"
        synonyms: [promo category, promotional release type]
        role: SliceKey
      - id: reserved_status
        type: derived
        logic: "CASE WHEN isReserved = 1 THEN 'Reserved List' ELSE 'Not Reserved' END"
        synonyms: [reserved flag, reserved list]
        role: SliceKey
      - id: online_only_status
        type: derived
        logic: "CASE WHEN isOnlineOnly = 1 THEN 'Online Only' ELSE 'Paper' END"
        synonyms: [digital only, paper or online]
        role: SliceKey
      - id: foil_status
        type: derived
        logic: "CASE WHEN hasFoil = 1 AND hasNonFoil = 1 THEN 'Foil and Non-Foil' WHEN hasFoil = 1 THEN 'Foil Only' WHEN hasNonFoil = 1 THEN 'Non-Foil Only' ELSE 'Unknown' END"
        synonyms: [finish availability, foil availability]
        role: SliceKey
      - id: frame_art_treatment
        type: derived
        logic: "CASE WHEN isFullArt = 1 THEN 'Full Art' WHEN isTimeshifted = 1 THEN 'Timeshifted' ELSE 'Standard' END"
        synonyms: [art treatment, card treatment]
        role: SliceKey
      - id: frame_version
        type: derived
        logic: "frameVersion"
        synonyms: [frame design, frame era]
        role: SliceKey
      - id: frame_effects
        type: derived
        logic: "frameEffects"
        synonyms: [visual effects, showcase treatment, frame treatment]
        role: SliceKey
      - id: border_color
        type: derived
        logic: "borderColor"
        synonyms: [border, frame color]
        role: SliceKey
      - id: commander_eligibility
        type: derived
        logic: "CASE WHEN NOT leadershipSkills IS NULL AND LTRIM(RTRIM(leadershipSkills)) <> '' THEN 'Commander Eligible' ELSE 'Not Eligible' END"
        synonyms: [commander status, can be commander]
        role: SliceKey
      - id: edhrec_popularity_tier
        type: derived
        logic: "CASE WHEN edhrecRank IS NULL THEN 'Unranked' WHEN edhrecRank <= 500 THEN 'Top 500' WHEN edhrecRank <= 2000 THEN 'Top 2000' WHEN edhrecRank <= 10000 THEN 'Top 10000' ELSE 'Long Tail' END"
        synonyms: [commander popularity tier, EDHREC tier]
        role: SliceKey
      - id: keyword_presence
        type: derived
        logic: "CASE WHEN NOT keywords IS NULL AND LTRIM(RTRIM(keywords)) <> '' THEN 'Has Keywords' ELSE 'No Keywords' END"
        synonyms: [keyword flag, has abilities keyword]
        role: SliceKey
      - id: duel_deck
        type: derived
        logic: "duelDeck"
        synonyms: [duel deck product, duel deck name]
        role: SliceKey
      - id: variation_status
        type: derived
        logic: "CASE WHEN NOT variations IS NULL AND LTRIM(RTRIM(variations)) <> '' THEN 'Has Variations' ELSE 'No Variations' END"
        synonyms: [alternate printing status, has alternates]
        role: SliceKey
      - id: card_number
        type: derived
        logic: "number"
        synonyms: [collector number, set number, card number]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - artist (nvarchar): The name of the illustrator credited with creating the card's artwork.
      - asciiName (nvarchar): The card name converted to plain ASCII characters for compatibility with systems that do not support accented or special characters.
      - availability (nvarchar): The list of platforms or game formats where the card printing is available.
        values: 'mtgo,paper' (25,459) = Available on Magic Online and paper; 'paper' (21,531) = Paper printing only; 'arena,mtgo,paper' (4,609) = Available on Arena, Magic Online and paper; 'mtgo' (3,697) = Magic Online digital only; 'arena' (999) = MTG Arena digital only; 'arena,paper' (490) = Available on Arena and paper; 'arena,mtgo' (14) = Available on Arena and Magic Online, no paper; 'shandalar' (12) = Shandalar video game platform; 'dreamcast' (10) = Sega Dreamcast video game platform
      - borderColor (nvarchar): The color of the card's border, such as black, white, silver, or gold.
        values: 'black' (49,729) = Standard black border; 'white' (5,017) = White border printing; 'gold' (1,244) = Gold border; typically special or championship printing; 'silver' (591) = Silver border; typically joke or unsanctioned printing; 'borderless' (241) = No border; full-bleed artwork frame
      - cardKingdomFoilId (nvarchar): The identifier of the card's foil listing on the Card Kingdom marketplace.
      - cardKingdomId (nvarchar): The identifier of the card's non-foil listing on the Card Kingdom marketplace.
      - colorIdentity (nvarchar): The colors of all mana symbols appearing in the card's cost or rules text, used for Commander deck restrictions.
      - colorIndicator (nvarchar): The colors shown by a color indicator on the card when it has no mana cost.
        values: 'R' (41) = Red color indicator (R = red); 'G' (36) = Green color indicator (G = green); 'U' (34) = Blue color indicator (U = blue); 'B' (29) = Black color indicator (B = black); 'W' (14) = White color indicator (W = white); 'G,R' (7) = Green and red color indicator; 'B,R,U' (3) = Black, red and blue color indicator; 'B,G' (2) = Black and green color indicator; 'G,R,W' (1) = Green, red and white color indicator
      - colors (nvarchar): The colors of mana symbols in the card's mana cost.
      - convertedManaCost (float): The total mana value of the card's mana cost, ignoring X values.
      - duelDeck (nvarchar): The name of the Duel Deck product in which the card was included, if applicable.
        values: 'a' (804) = Included in Duel Deck variant a; 'b' (790) = Included in Duel Deck variant b
      - edhrecRank (bigint): The popularity rank of the card on EDHREC, where a lower number indicates higher popularity in Commander decks.
      - faceConvertedManaCost (float): The total mana value of the cost for a specific face of a multi-faced card.
      - faceName (nvarchar): The name printed on a specific face of a multi-faced card.
      - flavorName (nvarchar): An alternate display name used on the card for thematic or promotional purposes.
      - flavorText (nvarchar): The italic narrative text on the card that provides story or atmosphere without affecting gameplay.
      - frameEffects (nvarchar): The list of special visual effects applied to the card frame, such as extended art or showcase treatment.
      - frameVersion (nvarchar): The version of the card frame design used for the printing.
        values: '2015' (25,500) = Modern 2015 card frame design; '2003' (16,462) = Card frame design introduced in 2003; '1997' (9,257) = Card frame design introduced in 1997; '1993' (5,510) = Original 1993 card frame design; 'future' (93) = Future frame design, not yet released
      - hand (nvarchar): The hand modifier value of a card, used in Vanguard-style games, stored as text.
        values: '0' (45) = No hand size modifier; '1' (29) = Increases hand size by one; '-1' (23) = Decreases hand size by one; '-2' (8) = Decreases hand size by two; '2' (7) = Increases hand size by two; '3' (4) = Increases hand size by three; '-4' (1) = Decreases hand size by four; '-3' (1) = Decreases hand size by three
      - hasAlternativeDeckLimit (bigint): Flag indicating whether the card has a deck-building limit that differs from the standard limit of four copies.
        values: '0' (56,810) = Standard four-copy deck limit applies; '1' (12) = Has a different deck-building copy limit
      - hasContentWarning (bigint): Flag indicating whether the card carries a content warning due to sensitive imagery or text.
        values: '0' (56,793) = No content warning; '1' (29) = Content warning for sensitive imagery or text
      - hasFoil (bigint): Flag indicating whether a foil version of the card was printed.
        values: '1' (34,618) = Foil version was printed; '0' (22,204) = No foil version printed
      - hasNonFoil (bigint): Flag indicating whether a non-foil version of the card was printed.
        values: '1' (51,413) = Non-foil version was printed; '0' (5,409) = No non-foil version printed
      - id (bigint): The internal numeric primary key assigned to each card record in the dataset.
      - isAlternative (bigint): Flag indicating whether the card printing is an alternative version of a card, such as an alternate art variant.
        values: '0' (56,534) = Not an alternative art version; '1' (288) = Alternative version, such as alternate art
      - isFullArt (bigint): Flag indicating whether the card's artwork covers the entire card frame.
        values: '0' (56,336) = Artwork does not cover full frame; '1' (486) = Artwork covers entire card frame
      - isOnlineOnly (bigint): Flag indicating whether the card exists only in digital game versions and not in paper printings.
        values: '0' (52,089) = Has paper printings; '1' (4,733) = Digital-only; no paper printing
      - isOversized (bigint): Flag indicating whether the card is an oversized printing, not intended for standard play.
        values: '0' (56,420) = Standard-size card; '1' (402) = Oversized; not intended for standard play
      - isPromo (bigint): Flag indicating whether the card is a promotional printing.
        values: '0' (51,234) = Not a promotional printing; '1' (5,588) = Promotional printing
      - isReprint (bigint): Flag indicating whether the card printing is a reprint of a card previously released.
        values: '1' (33,657) = Reprint of a previously released card; '0' (23,165) = First printing of this card
      - isReserved (bigint): Flag indicating whether the card is on the Reserved List, meaning it will never be reprinted.
        values: '0' (55,489) = Not on Reserved List; may be reprinted; '1' (1,333) = On Reserved List; never reprinted
      - isStarter (bigint): Flag indicating whether the card is included in a starter or introductory product.
        values: '0' (40,865) = Not in a starter or introductory product; '1' (15,957) = Included in a starter or introductory product
      - isStorySpotlight (bigint): Flag indicating whether the card is a story spotlight card featured in set lore.
        values: '0' (56,718) = Not a story spotlight card; '1' (104) = Story spotlight card featured in set lore
      - isTextless (bigint): Flag indicating whether the card printing has no rules text box.
        values: '0' (56,707) = Has a rules text box; '1' (115) = No rules text box printed
      - isTimeshifted (bigint): Flag indicating whether the card was printed in a timeshifted frame as part of a special release.
        values: '0' (56,607) = Not a timeshifted special-release printing; '1' (215) = Printed in timeshifted frame special release
      - keywords (nvarchar): The list of keyword abilities that the card has, such as Flying or Trample.
      - layout (nvarchar): The structural layout of the card, such as normal, split, transform, or planar.
        values: 'normal' (54,906) = Standard single-face card layout; 'transform' (360) = Double-faced card that transforms between faces; 'modal_dfc' (322) = Modal double-faced card; player chooses face; 'adventure' (228) = Creature with separate adventure spell half; 'split' (221) = Two spell halves on one card; 'planar' (178) = Planechase plane card; 'aftermath' (146) = Two halves; second half cast from graveyard; 'vanguard' (118) = Vanguard avatar card with hand and life modifiers; 'saga' (92) = Saga enchantment with sequential chapter abilities; 'flip' (72) = Card flips to a second face when triggered; 'scheme' (70) = Archenemy scheme card; 'leveler' (47) = Level-up creature with level-based stats; 'host' (28) = Host creature that augment cards attach to; 'meld' (18) = Two cards combine into a third card; 'augment' (16) = Augment card attaches to a host creature
      - leadershipSkills (nvarchar): Indicates whether the card can serve as a commander in the Commander format, and in which roles.
        values: '{''brawl'': False, ''commander'': True, ''oathbreaker'': False}' (2,660) = Can be commander in Commander format only; '{''brawl'': False, ''commander'': False, ''oathbreaker'': True}' (724) = Can be commander in Oathbreaker format only; '{''brawl'': True, ''commander'': True, ''oathbreaker'': False}' (255) = Can be commander in Commander and Brawl; '{''brawl'': True, ''commander'': False, ''oathbreaker'': True}' (66) = Can be commander in Brawl and Oathbreaker; '{''brawl'': False, ''commander'': True, ''oathbreaker'': True}' (45) = Can be commander in Commander and Oathbreaker
      - life (nvarchar): The life total value associated with the card, stored as text, where applicable.
        values: '-2' (14) = Life loss of two points; '-3' (14) = Life loss of three points; '-5' (9) = Life loss of five points; '3' (8) = Life gain of three points; '-4' (8) = Life loss of four points; '4' (8) = Life gain of four points; '5' (7) = Life gain of five points; '2' (7) = Life gain of two points; '1' (6) = Life gain of one point; '0' (6) = No life change; '6' (5) = Life gain of six points; '-1' (5) = Life loss of one point; '7' (4) = Life gain of seven points; '12' (3) = Life gain of twelve points; '9' (3) = Life gain of nine points; '-6' (2) = Life loss of six points; '-8' (2) = Life loss of eight points; '8' (2) = Life gain of eight points; '-7' (1) = Life loss of seven points; '30' (1) = Life gain of thirty points; '18' (1) = Life gain of eighteen points; '15' (1) = Life gain of fifteen points; '10' (1) = Life gain of ten points
      - loyalty (nvarchar): The starting loyalty value of a planeswalker card, stored as text.
        values: '5' (265) = Starting loyalty of five; '4' (253) = Starting loyalty of four; '3' (205) = Starting loyalty of three; '7' (42) = Starting loyalty of seven; '6' (42) = Starting loyalty of six; '2' (12) = Starting loyalty of two; 'X' (5) = Loyalty set by variable X cost; '0' (2) = Starting loyalty of zero; '*' (2) = Loyalty depends on a game condition; '20' (1) = Starting loyalty of twenty; '1d4+1' (1) = Loyalty set by rolling one four-sided die plus one
      - manaCost (nvarchar): The mana symbols required to cast the card, shown in the card's cost box.
      - mcmId (nvarchar): The identifier of the card's product listing on the Cardmarket marketplace.
      - mcmMetaId (nvarchar): The metadata identifier linking the card to its Cardmarket product group.
      - mtgArenaId (nvarchar): The identifier of the card in the Magic: The Gathering Arena digital client.
      - mtgjsonV4Id (nvarchar): The legacy version 4 identifier assigned to the card by the MTGJSON project.
      - mtgoFoilId (nvarchar): The identifier of the foil version of the card in Magic: The Gathering Online.
      - mtgoId (nvarchar): The identifier of the card in Magic: The Gathering Online.
      - multiverseId (nvarchar): The legacy Gatherer identifier for a card printing.
      - name (nvarchar): The official name of the card as printed.
      - number (nvarchar): The collector number of the card within its set, used to distinguish printings.
      - originalReleaseDate (nvarchar): The date on which the card was first released, stored as text.
      - originalText (nvarchar): The rules text of the card as it was originally printed, before any errata or reprints changed it.
      - originalType (nvarchar): The type line of the card as it was originally printed, before any later changes.
      - otherFaceIds (nvarchar): The identifiers of the other face or faces of a multi-faced card.
      - power (nvarchar): The offensive strength value of a creature card, stored as text because it may contain non-numeric values such as '*'.
        values: '2' (7,815) = Creature power of two; '1' (5,579) = Creature power of one; '3' (4,414) = Creature power of three; '4' (2,855) = Creature power of four; '5' (1,744) = Creature power of five; '0' (1,442) = Creature power of zero; '6' (1,083) = Creature power of six; '*' (429) = Power depends on a game condition; '7' (384) = Creature power of seven; '8' (190) = Creature power of eight; '10' (77) = Creature power of ten; '9' (73) = Creature power of nine; '12' (26) = Creature power of twelve; '11' (20) = Creature power of eleven; '1+*' (16) = Base power one plus variable amount; '13' (12) = Creature power of thirteen; '15' (10) = Creature power of fifteen; '2+*' (8) = Base power two plus variable amount; '3.5' (4) = Fractional creature power of three and a half; '-1' (4) = Negative power value; '2.5' (3) = Fractional creature power of two and a half; '1.5' (2) = Fractional creature power of one and a half; '?' (2) = Power unknown or undefined; 'Γê₧' (2) = Infinite power; mojibake of the infinity symbol; '99' (1) = Creature power of ninety-nine; '16' (1) = Creature power of sixteen; '0.5' (1) = Fractional creature power of one half; '*┬▓' (1) = Power equals variable squared; mojibake of asterisk-superscript-two
      - printings (nvarchar): The list of set codes in which the card has been printed.
      - promoTypes (nvarchar): The categories of promotional release that the card printing belongs to, if any.
      - purchaseUrls (nvarchar): The set of web links where the card can be purchased from various retailers.
      - rarity (nvarchar): The rarity tier of the card within its set, such as common, uncommon, rare, or mythic.
        values: 'common' (20,745) = Most widely printed rarity tier; 'rare' (17,626) = Scarcer tier above uncommon; 'uncommon' (15,251) = Less common than common, more than rare; 'mythic' (3,200) = Highest rarity tier, scarcest printings
      - scryfallId (nvarchar): The unique Scryfall identifier for a specific card printing.
      - scryfallIllustrationId (nvarchar): The Scryfall identifier for the specific artwork used on a card printing.
      - scryfallOracleId (nvarchar): The Scryfall identifier shared by all printings of a card that have the same rules text.
      - setCode (nvarchar): The short code identifying the set or expansion in which the card was printed.
      - side (nvarchar): The side of a multi-faced card (such as 'a' or 'b') that this record represents.
        values: 'a' (683) = First face of a multi-faced card; 'b' (677) = Second face of a multi-faced card; 'c' (3) = Third face of a multi-faced card; 'e' (2) = Fifth face of a multi-faced card; 'd' (2) = Fourth face of a multi-faced card
      - subtypes (nvarchar): The subtype designations of a card, such as creature races, class names, or land types.
      - supertypes (nvarchar): The supertype designations of a card, such as Legendary, Basic, or Snow.
        values: 'Legendary' (4,286) = Legendary supertype; legend rule applies; 'Basic' (3,269) = Basic supertype; basic land, unlimited copies allowed; 'Snow' (142) = Snow supertype; relates to snow mana; 'World' (47) = World supertype; only one world enchantment in play; 'Basic,Snow' (35) = Basic and Snow supertypes combined; 'Host' (28) = Host supertype for Planechase host planes; 'Legendary,Snow' (21) = Legendary and Snow supertypes combined; 'Ongoing' (12) = Ongoing supertype for Archenemy ongoing schemes
      - tcgplayerProductId (nvarchar): The product identifier used to link the card to its listing on the TCGplayer marketplace.
      - text (nvarchar): The current rules text printed on the card that describes its abilities and effects.
      - toughness (nvarchar): The defensive strength value of a creature card, stored as text because it may contain non-numeric values such as '*'.
      - type (nvarchar): The full type line of the card, combining supertypes, types, and subtypes as printed.
      - types (nvarchar): The list of card type categories, such as Creature, Instant, or Land, that a card belongs to.
      - uuid (nvarchar): The universally unique identifier assigned to each card record in the MTGJSON dataset.
      - variations (nvarchar): A list of identifiers for other printings of the same card that differ in artwork or treatment.
      - watermark (nvarchar): The symbol or mark printed on a card's text box that indicates its affiliation or special status.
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
      - id: total_card_records
        expr: "COUNT(*)"
        synonyms: [record count, row count, total cards, card entries]
        desc: "Count of all rows in the foreign card dataset."
      - id: distinct_card_uuids
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique card uuids, unique cards, distinct cards]
        desc: "Count of unique card UUIDs, used for cross-system card identification."
      - id: distinct_card_names
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique card names, distinct titles, unique names]
        desc: "Count of unique printed card names across all languages and printings."
      - id: distinct_multiverse_ids
        expr: "COUNT(DISTINCT multiverseid)"
        synonyms: [unique printings, distinct printings, unique multiverse ids]
        desc: "Count of unique Gatherer multiverse identifiers, representing distinct card printings."
      - id: distinct_languages
        expr: "COUNT(DISTINCT language)"
        synonyms: [language count, number of languages, localization breadth]
        desc: "Count of distinct languages in which card records are printed, a measure of market and localization breadth."
      - id: distinct_card_types
        expr: "COUNT(DISTINCT type)"
        synonyms: [type line count, distinct types, unique card types]
        desc: "Count of distinct full card type lines as recorded in the type column."
      - id: records_with_flavor_text
        expr: "SUM(CASE WHEN NOT flavorText IS NULL AND LTRIM(RTRIM(flavorText)) <> '' THEN 1 ELSE 0 END)"
        synonyms: [flavor text count, cards with flavor text, flavor text records]
        desc: "Count of card records that contain non-blank flavor text."
      - id: flavor_text_coverage_pct
        expr: "CAST(100.0 * SUM(CASE WHEN NOT flavorText IS NULL AND LTRIM(RTRIM(flavorText)) <> '' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0) AS REAL(5, 2))"
        synonyms: [flavor text completeness, flavor text rate, flavor coverage]
        desc: "Percentage of card records that include non-blank flavor text, a localization completeness indicator."
      - id: rules_text_coverage_pct
        expr: "CAST(100.0 * SUM(CASE WHEN NOT text IS NULL AND LTRIM(RTRIM(text)) <> '' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0) AS REAL(5, 2))"
        synonyms: [rules text completeness, rules text rate, translation coverage]
        desc: "Percentage of card records that include non-blank rules text, a localization completeness indicator for gameplay text."
      - id: records_missing_multiverseid
        expr: "SUM(CASE WHEN multiverseid IS NULL THEN 1 ELSE 0 END)"
        synonyms: [unlinked records, missing multiverse ids, unmapped printings]
        desc: "Count of card records without a Gatherer multiverse identifier, indicating unlinked printings."
      - id: avg_card_name_length
        expr: "AVG(CAST(LENGTH(CAST(name AS TEXT)) AS REAL(10, 2)))"
        synonyms: [average name length, mean name length, avg title length]
        desc: "Average character length of printed card names, useful for localization and layout checks."
    dimensions:
      - id: language
        type: physical
        column: "language"
        column_in_sql: "language"
        synonyms: [card language, print language, locale]
        role: SliceKey
      - id: language_group
        type: derived
        logic: "COALESCE(NULLIF(LTRIM(RTRIM(language)), ''), 'Unknown')"
        synonyms: [card language, print language, locale, language code]
        role: SliceKey
      - id: primary_card_type
        type: derived
        logic: "CASE WHEN type IS NULL OR LTRIM(RTRIM(type)) = '' THEN 'Unknown' WHEN type LIKE '%Creature%' THEN 'Creature' WHEN type LIKE '%Instant%' THEN 'Instant' WHEN type LIKE '%Sorcery%' THEN 'Sorcery' WHEN type LIKE '%Land%' THEN 'Land' WHEN type LIKE '%Artifact%' THEN 'Artifact' WHEN type LIKE '%Enchantment%' THEN 'Enchantment' WHEN type LIKE '%Planeswalker%' THEN 'Planeswalker' WHEN type LIKE '%Battle%' THEN 'Battle' ELSE 'Other' END"
        synonyms: [card category, card type group, primary type]
        role: SliceKey
      - id: is_legendary
        type: derived
        logic: "CASE WHEN type LIKE '%Legendary%' THEN 'Legendary' ELSE 'Non-Legendary' END"
        synonyms: [legendary flag, legendary supertype, legendary status]
        role: SliceKey
      - id: has_flavor_text
        type: derived
        logic: "CASE WHEN NOT flavorText IS NULL AND LTRIM(RTRIM(flavorText)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [flavor text present, has narrative text, flavor flag]
        role: SliceKey
      - id: has_rules_text
        type: derived
        logic: "CASE WHEN NOT text IS NULL AND LTRIM(RTRIM(text)) <> '' THEN 'Yes' ELSE 'No' END"
        synonyms: [rules text present, has ability text, rules flag]
        role: SliceKey
      - id: has_multiverse_id
        type: derived
        logic: "CASE WHEN NOT multiverseid IS NULL THEN 'Linked' ELSE 'Unlinked' END"
        synonyms: [multiverse link status, gatherer linked, printing link status]
        role: SliceKey
      - id: card_name_length_band
        type: derived
        logic: "CASE WHEN name IS NULL THEN 'Unknown' WHEN LENGTH(CAST(name AS TEXT)) <= 10 THEN '01-10 chars' WHEN LENGTH(CAST(name AS TEXT)) <= 20 THEN '11-20 chars' WHEN LENGTH(CAST(name AS TEXT)) <= 30 THEN '21-30 chars' ELSE '31+ chars' END"
        synonyms: [name length bucket, title length band, name length group]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - flavorText (nvarchar): The narrative or thematic italicized text printed on the card that does not affect gameplay.
      - id (bigint): The internal unique record identifier for each card entry in the database.
      - language (nvarchar): The language in which the card's printed text and name are written.
        values: 'Japanese' (31,226) = Card text and name printed in Japanese.; 'French' (29,301) = Card text and name printed in French.; 'German' (28,891) = Card text and name printed in German.; 'Italian' (28,698) = Card text and name printed in Italian.; 'Spanish' (28,639) = Card text and name printed in Spanish.; 'Portuguese (Brazil)' (25,641) = Card text and name printed in Brazilian Portuguese.; 'Chinese Simplified' (20,106) = Card text and name printed in Simplified Chinese characters.; 'Russian' (15,878) = Card text and name printed in Russian.; 'Chinese Traditional' (11,106) = Card text and name printed in Traditional Chinese characters.; 'Korean' (9,692) = Card text and name printed in Korean.; 'Phyrexian' (3) = Card text in the fictional Phyrexian constructed language.; 'Sanskrit' (1) = Card text and name printed in Sanskrit.; 'Latin' (1) = Card text and name printed in Latin.; 'Hebrew' (1) = Card text and name printed in Hebrew.; 'Arabic' (1) = Card text and name printed in Arabic.; 'Ancient Greek' (1) = Card text and name printed in Ancient Greek.
      - multiverseid (bigint): The numeric identifier assigned to the card's printing in the Gatherer multiverse database.
      - name (nvarchar): The printed name of the card as it appears in the game.
      - text (nvarchar): The rules text describing the abilities and effects of the card.
      - type (nvarchar): The card type line describing the card's category, such as Creature, Instant, or Land.
      - uuid (nvarchar): A universally unique identifier assigned to each card record for cross-system referencing.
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
        synonyms: [total legality entries, record count, legality row count]
        desc: "Count of all card-format legality records in the table."
      - id: distinct_cards
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique cards, card catalog size, distinct card count]
        desc: "Count of unique card UUIDs with at least one legality record."
      - id: distinct_formats
        expr: "COUNT(DISTINCT format)"
        synonyms: [format count, number of formats, sanctioned formats]
        desc: "Count of unique sanctioned formats present in the table."
      - id: legal_record_count
        expr: "SUM(CASE WHEN status = 'Legal' THEN 1 ELSE 0 END)"
        synonyms: [legal count, legal cards in formats, legal entries]
        desc: "Number of card-format records with status Legal."
      - id: restricted_record_count
        expr: "SUM(CASE WHEN status = 'Restricted' THEN 1 ELSE 0 END)"
        synonyms: [restricted count, restricted cards, restricted entries]
        desc: "Number of card-format records with status Restricted."
      - id: banned_record_count
        expr: "SUM(CASE WHEN status = 'Banned' THEN 1 ELSE 0 END)"
        synonyms: [banned count, banned cards, banned entries]
        desc: "Number of card-format records with status Banned."
      - id: playable_record_count
        expr: "SUM(CASE WHEN status IN ('Legal', 'Restricted') THEN 1 ELSE 0 END)"
        synonyms: [playable cards, playable entries, usable in format count]
        desc: "Number of card-format records that are Legal or Restricted, meaning the card can be played in the format."
      - id: unknown_status_count
        expr: "SUM(CASE WHEN status IS NULL OR LTRIM(RTRIM(status)) = '' THEN 1 ELSE 0 END)"
        synonyms: [missing status count, null status count, data quality exceptions]
        desc: "Number of records with a missing or blank status, useful for data quality monitoring."
      - id: legal_share_pct
        expr: "100.0 * SUM(CASE WHEN status = 'Legal' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [percent legal, legal rate, share of legal cards]
        desc: "Percentage of legality records with status Legal."
      - id: restricted_share_pct
        expr: "100.0 * SUM(CASE WHEN status = 'Restricted' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [percent restricted, restricted rate]
        desc: "Percentage of legality records with status Restricted."
      - id: banned_share_pct
        expr: "100.0 * SUM(CASE WHEN status = 'Banned' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [percent banned, ban rate, banned rate]
        desc: "Percentage of legality records with status Banned."
      - id: playable_share_pct
        expr: "100.0 * SUM(CASE WHEN status IN ('Legal', 'Restricted') THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [percent playable, format health ratio, playable rate]
        desc: "Percentage of legality records that are Legal or Restricted."
      - id: distinct_legal_cards
        expr: "COUNT(DISTINCT CASE WHEN status = 'Legal' THEN uuid END)"
        synonyms: [legal card pool, unique legal cards, format card pool size]
        desc: "Count of unique cards with status Legal in at least one format. Use with format slicing to get card pool size per format."
      - id: distinct_banned_cards
        expr: "COUNT(DISTINCT CASE WHEN status = 'Banned' THEN uuid END)"
        synonyms: [unique banned cards, banned card count]
        desc: "Count of unique cards with status Banned in at least one format."
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, lifecycle stage, record condition]
        role: SliceKey
      - id: format_name
        type: derived
        logic: "COALESCE(NULLIF(LTRIM(RTRIM(format)), ''), 'Unknown')"
        synonyms: [format, play format, game format, sanctioned format]
        role: SliceKey
      - id: legality_status
        type: derived
        logic: "COALESCE(NULLIF(LTRIM(RTRIM(status)), ''), 'Unknown')"
        synonyms: [status, card status, legality, ban status]
        role: SliceKey
      - id: legality_status_group
        type: derived
        logic: "CASE WHEN status IN ('Legal', 'Restricted') THEN 'Playable' WHEN status = 'Banned' THEN 'Prohibited' ELSE 'Other' END"
        synonyms: [status category, playability group, legal vs banned]
        role: SliceKey
      - id: is_legal_flag
        type: derived
        logic: "CASE WHEN status = 'Legal' THEN 1 ELSE 0 END"
        synonyms: [legal indicator, legal flag, is legal]
        role: MeasureCandidate
      - id: is_playable_flag
        type: derived
        logic: "CASE WHEN status IN ('Legal', 'Restricted') THEN 1 ELSE 0 END"
        synonyms: [playable indicator, usable flag, can play flag]
        role: MeasureCandidate
      - id: format_status_key
        type: derived
        logic: "COALESCE(NULLIF(LTRIM(RTRIM(format)), ''), 'Unknown') + ' | ' + COALESCE(NULLIF(LTRIM(RTRIM(status)), ''), 'Unknown')"
        synonyms: [format status combo, format and status, legality by format]
        role: SliceKey
      - id: card_uuid
        type: derived
        logic: "uuid"
        synonyms: [card id, card key, card uuid]
        role: SliceKey
      - id: legality_record_id
        type: derived
        logic: "id"
        synonyms: [record id, primary key, legality id]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - format (nvarchar): The structural or file format in which the record or its content is stored or presented.
        values: 'vintage' (55,576) = Vintage: cube-like format allowing most cards, with restricted list.; 'legacy' (55,576) = Legacy: broad constructed format with nearly all cards legal.; 'commander' (55,576) = Commander: 100-card singleton multiplayer format led by a legendary creature.; 'duel' (55,544) = Duel Commander: two-player singleton format using Commander rules.; 'modern' (40,774) = Modern: constructed format using cards from 2003 onward.; 'penny' (38,159) = Penny Dreadful: constructed format limited to cards costing under one dollar.; 'pauper' (22,784) = Pauper: constructed format limited to cards printed at common rarity.; 'pioneer' (22,346) = Pioneer: constructed format using cards from 2012 onward.; 'premodern' (20,721) = Premodern: constructed format using cards from roughly 1995 to 2003.; 'historic' (16,568) = Historic: MTG Arena constructed format using Arena-available cards.; 'gladiator' (16,568) = Gladiator: MTG Arena singleton 100-card format with Arena cards.; 'brawl' (7,698) = Brawl: MTG Arena singleton 60-card format led by a legendary.; 'future' (7,698) = Future: MTG Arena format previewing upcoming sets' cards.; 'standard' (7,698) = Standard: constructed format using only the most recent sets.; 'oldschool' (4,621) = Old School: constructed format emulating 1993–1994 card pool and rules.
      - id (bigint): The numeric primary key that uniquely identifies each record in the table.
      - status (nvarchar): The current lifecycle or processing state of the record.
        values: 'Legal' (424,958) = Card may be played in this format without restriction.; 'Banned' (2,313) = Card may not be played in this format.; 'Restricted' (636) = Card may be played only as a single copy per deck.
      - uuid (nvarchar): A universally unique identifier (UUID) assigned to a record to distinguish it across systems.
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
      - id: total_rulings
        expr: "COUNT(*)"
        synonyms: [ruling count, number of rulings, total ruling records]
        desc: "Count of all ruling records in the table."
      - id: distinct_cards_with_rulings
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [cards with rulings, ruled card count, unique cards ruled]
        desc: "Count of unique card UUIDs that have at least one official ruling."
      - id: distinct_ruling_ids
        expr: "COUNT(DISTINCT id)"
        synonyms: [unique ruling keys, distinct record ids]
        desc: "Count of unique numeric primary keys in the rulings table."
      - id: rulings_with_text
        expr: "COUNT(text)"
        synonyms: [rulings with content, non-empty ruling text count]
        desc: "Count of rulings that have a non-null text value."
      - id: rulings_missing_text
        expr: "SUM(CASE WHEN text IS NULL OR LTRIM(RTRIM(text)) = '' THEN 1 ELSE 0 END)"
        synonyms: [empty rulings, blank ruling text, data quality gap count]
        desc: "Count of rulings where text is null, empty, or whitespace only."
      - id: rulings_missing_text_rate
        expr: "SUM(CASE WHEN text IS NULL OR LTRIM(RTRIM(text)) = '' THEN 1 ELSE 0 END) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [blank text percentage, missing text ratio]
        desc: "Share of rulings with null or blank text, as a ratio of total rulings."
      - id: avg_ruling_text_length
        expr: "AVG(CAST(LENGTH(CAST(text AS TEXT)) AS REAL(18, 2)))"
        synonyms: [average ruling length, mean text length, avg characters per ruling]
        desc: "Average number of characters in ruling text."
      - id: max_ruling_text_length
        expr: "MAX(LENGTH(CAST(text AS TEXT)))"
        synonyms: [longest ruling, max characters in ruling]
        desc: "Longest ruling text measured in characters."
      - id: rulings_with_valid_date
        expr: "SUM(CASE WHEN NOT STR_TO_DATE(date, '%Y-%m-%d') IS NULL THEN 1 ELSE 0 END)"
        synonyms: [valid ruling dates, parseable date count]
        desc: "Count of rulings whose text date value converts to a valid ISO (yyyy-MM-dd) date."
      - id: distinct_ruling_dates
        expr: "COUNT(DISTINCT STR_TO_DATE(date, '%Y-%m-%d'))"
        synonyms: [unique ruling days, active ruling dates]
        desc: "Count of unique valid calendar dates on which rulings were issued."
      - id: earliest_ruling_date
        expr: "MIN(STR_TO_DATE(date, '%Y-%m-%d'))"
        synonyms: [first ruling date, min ruling date]
        desc: "The oldest valid ruling date in the table."
      - id: latest_ruling_date
        expr: "MAX(STR_TO_DATE(date, '%Y-%m-%d'))"
        synonyms: [last ruling date, most recent ruling date, max ruling date]
        desc: "The most recent valid ruling date in the table."
      - id: rulings_last_365_days
        expr: "SUM(CASE WHEN STR_TO_DATE(date, '%Y-%m-%d') >= DATE(DATE(CURRENT_TIMESTAMP), '-365 DAY') THEN 1 ELSE 0 END)"
        synonyms: [recent rulings, trailing 12 month rulings, last year ruling volume]
        desc: "Count of rulings dated within the 365 days before the current date."
      - id: avg_rulings_per_card
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT uuid), 0)"
        synonyms: [rulings per card, ruling density, avg clarifications per card]
        desc: "Average number of rulings per distinct card UUID."
    dimensions:
      - id: card_uuid
        type: derived
        logic: "uuid"
        synonyms: [card id, card identifier, card uuid]
        role: SliceKey
      - id: ruling_date
        type: derived
        logic: "STR_TO_DATE(date, '%Y-%m-%d')"
        synonyms: [issue date, clarification date, ruling day]
        role: TimeIndex
      - id: date_quality_status
        type: derived
        logic: "CASE WHEN date IS NULL OR LTRIM(RTRIM(date)) = '' THEN 'Missing' WHEN STR_TO_DATE(date, '%Y-%m-%d') IS NULL THEN 'Invalid' ELSE 'Valid' END"
        synonyms: [date validity, date data quality]
        role: SliceKey
      - id: ruling_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(date, '%Y-%m-%d')))"
        synonyms: [year, ruling yr]
        role: MeasureCandidate
      - id: ruling_quarter
        type: derived
        logic: "CAST(YEAR(DATE(STR_TO_DATE(date, '%Y-%m-%d'))) AS TEXT(4)) + '-Q' + CAST(EXTRACT(quarter FROM STR_TO_DATE(date, '%Y-%m-%d')) AS TEXT(1))"
        synonyms: [quarter, ruling qtr, year quarter]
        role: SliceKey
      - id: ruling_year_month
        type: derived
        logic: "CAST(STRFTIME('%Y-%m-%dT%H:%M:%S.%f', STR_TO_DATE(date, '%Y-%m-%d')) AS TEXT(7))"
        synonyms: [month, ruling month, year-month]
        role: SliceKey
      - id: ruling_month_number
        type: derived
        logic: "MONTH(DATE(STR_TO_DATE(date, '%Y-%m-%d')))"
        synonyms: [month number, calendar month]
        role: MeasureCandidate
      - id: ruling_weekday
        type: derived
        logic: "STRFTIME('%A', CAST(STR_TO_DATE(date, '%Y-%m-%d') AS TIMESTAMP))"
        synonyms: [day of week, weekday]
        role: SliceKey
      - id: ruling_age_band
        type: derived
        logic: "CASE WHEN STR_TO_DATE(date, '%Y-%m-%d') IS NULL THEN 'Unknown' WHEN STR_TO_DATE(date, '%Y-%m-%d') >= DATE(DATE(CURRENT_TIMESTAMP), '-30 DAY') THEN 'Last 30 Days' WHEN STR_TO_DATE(date, '%Y-%m-%d') >= DATE(DATE(CURRENT_TIMESTAMP), '-90 DAY') THEN 'Last 90 Days' WHEN STR_TO_DATE(date, '%Y-%m-%d') >= DATE(DATE(CURRENT_TIMESTAMP), '-365 DAY') THEN 'Last 365 Days' ELSE 'Older' END"
        synonyms: [ruling recency, age bucket, recency band]
        role: SliceKey
      - id: has_ruling_text
        type: derived
        logic: "CASE WHEN text IS NULL OR LTRIM(RTRIM(text)) = '' THEN 'No' ELSE 'Yes' END"
        synonyms: [has content, text present flag]
        role: SliceKey
      - id: ruling_text_length_band
        type: derived
        logic: "CASE WHEN text IS NULL OR LTRIM(RTRIM(text)) = '' THEN 'Empty' WHEN LENGTH(CAST(text AS TEXT)) < 200 THEN 'Short' WHEN LENGTH(CAST(text AS TEXT)) < 500 THEN 'Medium' WHEN LENGTH(CAST(text AS TEXT)) < 1000 THEN 'Long' ELSE 'Very Long' END"
        synonyms: [ruling complexity band, text size category, explanation length]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - date (nvarchar): The calendar date associated with the record, stored as text rather than a native date type.
      - id (bigint): The numeric primary key that uniquely identifies each record in the table.
      - text (nvarchar): Free-form textual content stored with the record.
      - uuid (nvarchar): The universally unique identifier assigned to a record to distinguish it across systems.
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
      - id: translation_record_count
        expr: "COUNT(id)"
        synonyms: [number of translations, translation count, total translation records]
        desc: "Count of translation records (one row per set and language combination)."
      - id: distinct_set_count
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [number of sets, set count, unique sets, distinct editions]
        desc: "Count of distinct set codes that have at least one translation record."
      - id: distinct_language_count
        expr: "COUNT(DISTINCT language)"
        synonyms: [number of languages, language count, unique languages, markets covered]
        desc: "Count of distinct languages in which at least one translation exists."
      - id: translated_record_count
        expr: "COUNT(CASE WHEN LTRIM(RTRIM(translation)) <> '' THEN id END)"
        synonyms: [populated translations, non-empty translations, completed translations]
        desc: "Count of records that contain a non-empty localized translation text."
      - id: missing_translation_count
        expr: "SUM(CASE WHEN translation IS NULL OR LTRIM(RTRIM(translation)) = '' THEN 1 ELSE 0 END)"
        synonyms: [translation gaps, untranslated records, missing localizations, gap count]
        desc: "Count of records where the translation text is null or blank, indicating a localization gap."
      - id: translation_coverage_rate
        expr: "CAST(COUNT(CASE WHEN LTRIM(RTRIM(translation)) <> '' THEN id END) AS REAL(18, 4)) / NULLIF(COUNT(id), 0)"
        synonyms: [translation completion rate, localization coverage, percent translated]
        desc: "Share of translation records that have a non-empty localized text, expressed as a ratio between 0 and 1."
      - id: translation_gap_rate
        expr: "CAST(SUM(CASE WHEN translation IS NULL OR LTRIM(RTRIM(translation)) = '' THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(id), 0)"
        synonyms: [localization gap rate, untranslated rate, missing translation percentage]
        desc: "Share of translation records that are missing localized text, expressed as a ratio between 0 and 1."
      - id: avg_languages_per_set
        expr: "CAST(COUNT(id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT setCode), 0)"
        synonyms: [average translations per set, language depth per set, avg localization breadth]
        desc: "Average number of languages with a translation record per set code."
      - id: avg_translation_length
        expr: "AVG(CAST(LENGTH(CAST(LTRIM(RTRIM(translation)) AS TEXT)) AS REAL(18, 4)))"
        synonyms: [average name length, mean translation characters, avg text length]
        desc: "Average character length of non-empty translated text values."
    dimensions:
      - id: setCode
        type: physical
        column: "setCode"
        column_in_sql: "setCode"
        synonyms: [set abbreviation, edition code, set identifier]
        role: SliceKey
      - id: language
        type: physical
        column: "language"
        column_in_sql: "language"
        synonyms: [locale, language code, translation language]
        role: SliceKey
      - id: set_code
        type: derived
        logic: "setCode"
        synonyms: [set, edition code, set abbreviation, edition]
        role: SliceKey
      - id: language_code
        type: derived
        logic: "language"
        synonyms: [locale, translation language, market language, language]
        role: SliceKey
      - id: is_english_translation
        type: derived
        logic: "CASE WHEN language = 'en' THEN 'English' ELSE 'Non-English' END"
        synonyms: [english flag, base language group, english vs localized]
        role: SliceKey
      - id: translation_status
        type: derived
        logic: "CASE WHEN translation IS NULL OR LTRIM(RTRIM(translation)) = '' THEN 'Missing' ELSE 'Translated' END"
        synonyms: [localization status, completion status, gap status, translation flag]
        role: SliceKey
      - id: translation_length_band
        type: derived
        logic: "CASE WHEN translation IS NULL OR LTRIM(RTRIM(translation)) = '' THEN 'Missing' WHEN LENGTH(CAST(translation AS TEXT)) <= 15 THEN 'Short' WHEN LENGTH(CAST(translation AS TEXT)) <= 30 THEN 'Medium' ELSE 'Long' END"
        synonyms: [name length group, text length category, translation size band]
        role: SliceKey
      - id: set_language_coverage_flag
        type: derived
        logic: "CASE WHEN COUNT(language) OVER (PARTITION BY setCode) >= 5 THEN 'Broad Coverage' ELSE 'Limited Coverage' END"
        synonyms: [set coverage group, market breadth category, localization breadth]
        role: SliceKey
      - id: translation_id
        type: derived
        logic: "id"
        synonyms: [record id, translation key, surrogate key]
        role: MeasureCandidate
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - id (bigint): The unique system-generated identifier for each translation record.
      - language (nvarchar): The language in which the translation is written.
        values: 'Spanish' (121) = Spanish-language translation of the card set record; 'Russian' (121) = Russian-language translation of the card set record; 'Portuguese (Brazil)' (121) = Brazilian Portuguese translation of the card set record; 'Korean' (121) = Korean-language translation of the card set record; 'Japanese' (121) = Japanese-language translation of the card set record; 'Italian' (121) = Italian-language translation of the card set record; 'German' (121) = German-language translation of the card set record; 'French' (121) = French-language translation of the card set record; 'Chinese Traditional' (121) = Chinese translation using traditional characters; 'Chinese Simplified' (121) = Chinese translation using simplified characters
      - setCode (nvarchar): The short code that identifies the set or edition to which the item belongs.
      - translation (nvarchar): The localized text of the item's name in the language specified for this record.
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
        synonyms: [total card count, set size, number of cards]
        desc: "The total number of cards in the set, including bonus and extra cards."
      - id: baseSetSize
        expr: "SUM(baseSetSize)"
        synonyms: [base card count, core set size, main set count]
        desc: "The number of cards in the set excluding bonus, extra, or promotional cards."
      - id: set_count
        expr: "COUNT(DISTINCT code)"
        synonyms: [number of sets, catalog size, set total, product count]
        desc: "Number of distinct card sets in the catalog."
      - id: total_cards_in_sets
        expr: "SUM(totalSetSize)"
        synonyms: [total card count, total set size, catalog card volume, gross card count]
        desc: "Sum of total set size across all sets, including bonus and extra cards."
      - id: avg_total_set_size
        expr: "AVG(CAST(totalSetSize AS REAL(18, 2)))"
        synonyms: [average set size, mean cards per set, avg cards per set]
        desc: "Average number of cards per set, including bonus and extra cards."
      - id: median_total_set_size
        expr: "PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY totalSetSize) OVER ()"
        synonyms: [median set size, typical set size]
        desc: "Median number of cards per set, including bonus and extra cards. Use with caution in tools that do not support percentile functions in measures."
      - id: max_total_set_size
        expr: "MAX(totalSetSize)"
        synonyms: [maximum set size, biggest set]
        desc: "Largest total set size among sets in the current filter context."
      - id: min_total_set_size
        expr: "MIN(totalSetSize)"
        synonyms: [minimum set size, smallest set]
        desc: "Smallest total set size among sets in the current filter context."
      - id: total_base_cards
        expr: "SUM(baseSetSize)"
        synonyms: [base card count, core card volume, non-bonus cards]
        desc: "Sum of base set size across all sets, excluding bonus, extra, and promotional cards."
      - id: avg_base_set_size
        expr: "AVG(CAST(baseSetSize AS REAL(18, 2)))"
        synonyms: [average base cards, mean base set size]
        desc: "Average number of base cards per set, excluding bonus, extra, and promotional cards."
      - id: total_bonus_cards
        expr: "SUM(totalSetSize - baseSetSize)"
        synonyms: [extra cards, bonus card count, non-base cards]
        desc: "Total cards beyond the base set (extras, bonus, and promotional cards) across all sets."
      - id: bonus_card_ratio
        expr: "CAST(SUM(totalSetSize - baseSetSize) AS REAL(18, 4)) / NULLIF(SUM(totalSetSize), 0)"
        synonyms: [bonus share, extras percentage, bonus card percentage]
        desc: "Share of total set cards that are bonus or extra cards rather than base cards."
      - id: online_only_set_count
        expr: "SUM(CASE WHEN isOnlineOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [digital set count, online sets, digital-only sets]
        desc: "Number of sets flagged as available exclusively in digital or online formats."
      - id: foil_only_set_count
        expr: "SUM(CASE WHEN isFoilOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [foil sets, foil-only releases]
        desc: "Number of sets flagged as containing only foil card variants."
      - id: non_foil_only_set_count
        expr: "SUM(CASE WHEN isNonFoilOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [non-foil sets, nonfoil-only releases]
        desc: "Number of sets flagged as containing only non-foil card variants."
      - id: foreign_only_set_count
        expr: "SUM(CASE WHEN isForeignOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [foreign language sets, international-only sets]
        desc: "Number of sets released exclusively in foreign-language editions."
      - id: partial_preview_set_count
        expr: "SUM(CASE WHEN isPartialPreview = 1 THEN 1 ELSE 0 END)"
        synonyms: [preview sets, unrevealed sets, partially revealed sets]
        desc: "Number of sets that are only partially previewed and not yet fully revealed."
      - id: tcgplayer_mapped_set_count
        expr: "COUNT(DISTINCT CASE WHEN NOT tcgplayerGroupId IS NULL THEN code END)"
        synonyms: [tcgplayer coverage, sets with TCGplayer group, marketplace mapped sets]
        desc: "Number of sets linked to a TCGplayer product group."
      - id: cardmarket_mapped_set_count
        expr: "COUNT(DISTINCT CASE WHEN NOT mcmId IS NULL THEN code END)"
        synonyms: [cardmarket coverage, sets with Cardmarket ID, mcm mapped sets]
        desc: "Number of sets linked to a Cardmarket set identifier."
      - id: mtgo_mapped_set_count
        expr: "COUNT(DISTINCT CASE WHEN NOT mtgoCode IS NULL THEN code END)"
        synonyms: [MTGO coverage, digital platform codes]
        desc: "Number of sets that have a Magic: The Gathering Online code."
      - id: child_set_count
        expr: "COUNT(DISTINCT CASE WHEN NOT parentCode IS NULL THEN code END)"
        synonyms: [promo and token set count, sub-set count, linked set count]
        desc: "Number of sets linked to a parent set, such as promo or token sets."
      - id: distinct_block_count
        expr: "COUNT(DISTINCT block)"
        synonyms: [block count, story arc count]
        desc: "Number of distinct story arc blocks represented."
      - id: distinct_set_type_count
        expr: "COUNT(DISTINCT type)"
        synonyms: [set type count, product type count]
        desc: "Number of distinct set types represented."
      - id: earliest_release_date
        expr: "MIN(STR_TO_DATE(releaseDate, '%Y-%m-%d'))"
        synonyms: [first release date, launch date start, oldest set date]
        desc: "Earliest official set release date in the current filter context, assuming releaseDate is stored as YYYY-MM-DD text."
      - id: latest_release_date
        expr: "MAX(STR_TO_DATE(releaseDate, '%Y-%m-%d'))"
        synonyms: [most recent release date, latest launch date, newest set date]
        desc: "Most recent official set release date in the current filter context, assuming releaseDate is stored as YYYY-MM-DD text."
    dimensions:
      - id: type
        type: physical
        column: "type"
        column_in_sql: "type"
        synonyms: [set type, product type, release category]
        role: SliceKey
      - id: isPartialPreview
        type: physical
        column: "isPartialPreview"
        column_in_sql: "isPartialPreview"
        synonyms: [partial preview flag, incomplete preview, preview status]
        role: MeasureCandidate
      - id: isOnlineOnly
        type: physical
        column: "isOnlineOnly"
        column_in_sql: "isOnlineOnly"
        synonyms: [digital only flag, online exclusive, web-only indicator]
        role: MeasureCandidate
      - id: isNonFoilOnly
        type: physical
        column: "isNonFoilOnly"
        column_in_sql: "isNonFoilOnly"
        synonyms: [non-foil exclusive, no foil flag, standard finish only]
        role: MeasureCandidate
      - id: isForeignOnly
        type: physical
        column: "isForeignOnly"
        column_in_sql: "isForeignOnly"
        synonyms: [foreign exclusive, non-English only flag, international only]
        role: MeasureCandidate
      - id: isFoilOnly
        type: physical
        column: "isFoilOnly"
        column_in_sql: "isFoilOnly"
        synonyms: [foil exclusive, foil flag, foil-only indicator]
        role: MeasureCandidate
      - id: block
        type: physical
        column: "block"
        column_in_sql: "block"
        synonyms: [block name, set grouping, series]
        role: SliceKey
      - id: set_type
        type: derived
        logic: "type"
        synonyms: [product type, set category, set classification, release type]
        role: SliceKey
      - id: set_type_group
        type: derived
        logic: "CASE WHEN type IN ('core', 'expansion') THEN 'Main Releases' WHEN type IN ('masters', 'draft_innovation', 'commander', 'funny', 'starter', 'box', 'duel_deck', 'from_the_vault', 'spellbook', 'arsenal', 'premium_deck', 'deck_builders_toolkit') THEN 'Special Products' WHEN type IN ('promo', 'token', 'memorabilia', 'minigame', 'treasure_chest', 'alchemy') THEN 'Supplemental' ELSE 'Other' END"
        synonyms: [set family, product family, release category]
        role: SliceKey
      - id: set_name
        type: derived
        logic: "name"
        synonyms: [product name, set title, expansion name]
        role: SliceKey
      - id: set_code
        type: derived
        logic: "code"
        synonyms: [set abbreviation, set key, set ID code]
        role: SliceKey
      - id: release_date
        type: derived
        logic: "STR_TO_DATE(releaseDate, '%Y-%m-%d')"
        synonyms: [launch date, street date, set release date]
        role: TimeIndex
      - id: release_year
        type: derived
        logic: "YEAR(DATE(STR_TO_DATE(releaseDate, '%Y-%m-%d')))"
        synonyms: [year of release, launch year, release yr]
        role: MeasureCandidate
      - id: release_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(STR_TO_DATE(releaseDate, '%Y-%m-%d'))), '-Q', EXTRACT(quarter FROM STR_TO_DATE(releaseDate, '%Y-%m-%d')))"
        synonyms: [release qtr, quarterly launch period]
        role: SliceKey
      - id: release_month
        type: derived
        logic: "STRFTIME('%Y-%m', STR_TO_DATE(releaseDate, '%Y-%m-%d'))"
        synonyms: [release period, launch month, monthly release]
        role: SliceKey
      - id: release_decade
        type: derived
        logic: "CONCAT((YEAR(DATE(STR_TO_DATE(releaseDate, '%Y-%m-%d'))) / 10) * 10, 's')"
        synonyms: [release era, decade of launch]
        role: SliceKey
      - id: set_size_band
        type: derived
        logic: "CASE WHEN totalSetSize IS NULL THEN 'Unknown' WHEN totalSetSize < 100 THEN 'Small (<100)' WHEN totalSetSize < 250 THEN 'Medium (100-249)' WHEN totalSetSize < 400 THEN 'Large (250-399)' ELSE 'Very Large (400+)' END"
        synonyms: [set size category, card count band, size tier]
        role: SliceKey
      - id: has_bonus_cards
        type: derived
        logic: "CASE WHEN totalSetSize > baseSetSize THEN 'Yes' WHEN totalSetSize = baseSetSize THEN 'No' ELSE 'Unknown' END"
        synonyms: [includes extras, bonus card flag, has extras]
        role: SliceKey
      - id: is_child_set
        type: derived
        logic: "CASE WHEN NOT parentCode IS NULL THEN 'Child Set' ELSE 'Standalone Set' END"
        synonyms: [has parent set, linked set flag, subset indicator]
        role: SliceKey
      - id: is_online_only
        type: derived
        logic: "CASE WHEN isOnlineOnly = 1 THEN 'Online Only' ELSE 'Physical or Mixed' END"
        synonyms: [digital only flag, online availability]
        role: SliceKey
      - id: is_foil_only
        type: derived
        logic: "CASE WHEN isFoilOnly = 1 THEN 'Foil Only' ELSE 'Not Foil Only' END"
        synonyms: [foil flag, foil-only indicator]
        role: SliceKey
      - id: is_non_foil_only
        type: derived
        logic: "CASE WHEN isNonFoilOnly = 1 THEN 'Non-Foil Only' ELSE 'Not Non-Foil Only' END"
        synonyms: [nonfoil flag, non-foil indicator]
        role: SliceKey
      - id: is_foreign_only
        type: derived
        logic: "CASE WHEN isForeignOnly = 1 THEN 'Foreign Only' ELSE 'Standard Language' END"
        synonyms: [foreign language flag, international edition flag]
        role: SliceKey
      - id: is_partial_preview
        type: derived
        logic: "CASE WHEN isPartialPreview = 1 THEN 'Partial Preview' ELSE 'Fully Revealed or Not Previewed' END"
        synonyms: [preview status, reveal status, partially revealed flag]
        role: SliceKey
      - id: availability_profile
        type: derived
        logic: "CASE WHEN isOnlineOnly = 1 THEN 'Online Only' WHEN isFoilOnly = 1 THEN 'Foil Only' WHEN isNonFoilOnly = 1 THEN 'Non-Foil Only' WHEN isForeignOnly = 1 THEN 'Foreign Only' WHEN isPartialPreview = 1 THEN 'Partial Preview' ELSE 'Standard' END"
        synonyms: [availability category, release channel, distribution profile]
        role: SliceKey
      - id: marketplace_coverage
        type: derived
        logic: "CASE WHEN NOT tcgplayerGroupId IS NULL AND NOT mcmId IS NULL THEN 'Both' WHEN NOT tcgplayerGroupId IS NULL OR NOT mcmId IS NULL THEN 'One' ELSE 'None' END"
        synonyms: [marketplace mapping, external ID coverage, pricing data coverage]
        role: SliceKey
      - id: has_mtgo_code
        type: derived
        logic: "CASE WHEN NOT mtgoCode IS NULL THEN 'Yes' ELSE 'No' END"
        synonyms: [MTGO available, digital platform code flag]
        role: SliceKey
      - id: has_booster_config
        type: derived
        logic: "CASE WHEN NOT booster IS NULL AND booster <> '' THEN 'Documented' ELSE 'Not Documented' END"
        synonyms: [booster documented, pack config available]
        role: SliceKey
      - id: has_extras_mapping
        type: derived
        logic: "CASE WHEN NOT mcmIdExtras IS NULL THEN 'Mapped' ELSE 'Not Mapped' END"
        synonyms: [extras group mapped, bonus product mapping]
        role: SliceKey
      - id: keyrune_code
        type: derived
        logic: "keyruneCode"
        synonyms: [set icon code, set symbol code]
        role: SliceKey
      - id: parent_set_code
        type: derived
        logic: "parentCode"
        synonyms: [parent code, linked parent set]
        role: SliceKey
      - id: tcgplayer_group_id
        type: derived
        logic: "tcgplayerGroupId"
        synonyms: [TCGplayer ID, TCG group key]
        role: MeasureCandidate
      - id: cardmarket_set_id
        type: derived
        logic: "mcmId"
        synonyms: [Cardmarket ID, MCM set key]
        role: MeasureCandidate
      - id: cardmarket_set_name
        type: derived
        logic: "mcmName"
        synonyms: [Cardmarket name, MCM set name]
        role: SliceKey
    physical_columns: # STRICT ALLOW-LIST (meaning, unit and stored values per column)
      - baseSetSize (bigint): The number of cards in the set excluding bonus, extra, or promotional cards.
      - block (nvarchar): The larger story arc or grouping name to which the set belongs.
      - booster (nvarchar): The configuration of booster pack contents and structure for the set, typically stored as a descriptive or serialized value.
      - code (nvarchar): The unique three- to five-character code that identifies the set.
      - id (bigint): The internal unique identifier for the set record.
      - isFoilOnly (bigint): A flag indicating whether the set contains only foil card variants.
        values: '0' (384) = Set does not contain only foil card variants; '1' (167) = Set contains only foil card variants
      - isForeignOnly (bigint): A flag indicating whether the set is released exclusively in foreign-language editions.
        values: '0' (535) = Set is not released exclusively in foreign-language editions; '1' (16) = Set is released exclusively in foreign-language editions
      - isNonFoilOnly (bigint): A flag indicating whether the set contains only non-foil card variants.
        values: '0' (445) = Set includes foil card variants, not only non-foil; '1' (106) = Set contains only non-foil card variants
      - isOnlineOnly (bigint): A flag indicating whether the set is available exclusively in digital or online formats.
        values: '0' (525) = Set is available in physical formats, not exclusively online; '1' (26) = Set is available exclusively in digital or online formats
      - isPartialPreview (bigint): A flag indicating whether the set is only partially previewed and not yet fully revealed.
        values: '0' (550) = Set is fully revealed, not partially previewed; '1' (1) = Set is only partially previewed and not fully revealed
      - keyruneCode (nvarchar): The code that maps the set to its Keyrune icon used for set symbol display.
      - mcmId (bigint): The unique identifier of the set on the Cardmarket marketplace.
      - mcmIdExtras (bigint): The identifier of the Cardmarket product group for the set's extras or bonus cards.
      - mcmName (nvarchar): The name of the set as listed on the Cardmarket marketplace.
      - mtgoCode (nvarchar): The code used to identify the set on the Magic: The Gathering Online digital platform.
      - name (nvarchar): The full official name of the set.
      - parentCode (nvarchar): The code of the parent set that this set is associated with, such as a parent set for a promo or token set.
      - releaseDate (nvarchar): The date on which the set was officially released.
      - tcgplayerGroupId (bigint): The identifier of the corresponding product group on the TCGplayer marketplace.
      - totalSetSize (bigint): The total number of cards in the set, including bonus and extra cards.
      - type (nvarchar): The classification of the set, such as core, expansion, masters, or commander product.
        values: 'promo' (234) = Promotional set given away or sold as marketing material; 'expansion' (87) = Main expansion set adding new cards to the game; 'memorabilia' (34) = Collectible sets of special, non-standard display or novelty cards; 'duel_deck' (27) = Two-player preconstructed deck with two ready-to-play decks; 'box' (27) = Boxed set bundling multiple products or cards together; 'core' (24) = Core set, a foundational release for new and returning players; 'masters' (23) = Reprint set collecting popular cards from past releases; 'starter' (16) = Beginner product with simplified rules and ready-to-play decks; 'commander' (14) = Preconstructed deck for the multiplayer Commander format; 'funny' (11) = Joke or humorous set with unconventional, unbalanced card designs; 'from_the_vault' (11) = Special set of premium reprints in luxury or collector formats; 'token' (10) = Set containing token cards that represent game pieces; 'masterpiece' (6) = Premium set of high-value, collector-grade special printings; 'planechase' (6) = Supplement set for the Planechase multiplayer plane-exploration variant; 'draft_innovation' (6) = Set testing new draft formats or drafting mechanics; 'archenemy' (5) = Supplement set for the Archenemy multiplayer variant; 'spellbook' (3) = Set of cards designed for use with the Spellbook mechanic; 'premium_deck' (3) = Higher-priced preconstructed deck with enhanced components; 'vanguard' (2) = Set for the Vanguard variant with avatar cards; 'treasure_chest' (2) = Bundled product sold as a collectible chest of cards
    joins:
      - target_table: cards
        condition: "LEFT JOIN cards ON sets.code = cards.setCode"
        cardinality: many_to_one
      - target_table: set_translations
        condition: "LEFT JOIN set_translations ON sets.code = set_translations.setCode"
        cardinality: many_to_one
