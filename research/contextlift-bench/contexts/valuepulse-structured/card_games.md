semantic_models:
  - table_name: cards
    name: "Card Game Card Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - artist (nvarchar) · illustrator name
        observed: 56,822 rows, 0% empty, 991 distinct
      - asciiName (nvarchar) · ASCII-converted card name
        observed: 56,822 rows, 99.9% empty, 26 distinct, range Bosium Strip .. The Ultimate Nightmare of Wizards of the Coast Customer Serv...
        rule: Empty for 99.9% of rows; appears populated only for names with special characters.
      - availability (nvarchar) · platforms where available
        observed: 56,822 rows, 0% empty, 9 distinct, range arena .. shandalar
        values: 'mtgo,paper' (25,459) = Available on Magic Online and paper; 'paper' (21,531) = Paper printing only; 'arena,mtgo,paper' (4,609) = Available on Arena, Magic Online and paper; 'mtgo' (3,697) = Magic Online digital only; 'arena' (999) = MTG Arena digital only; 'arena,paper' (490) = Available on Arena and paper; 'arena,mtgo' (14) = Available on Arena and Magic Online, no paper; 'shandalar' (12) = Shandalar video game platform; 'dreamcast' (10) = Sega Dreamcast video game platform
        rule: Comma-separated platform list; match single platforms with string search.
      - borderColor (nvarchar) · card border color
        observed: 56,822 rows, 0% empty, 5 distinct, range black .. white
        values: 'black' (49,729) = Standard black border; 'white' (5,017) = White border printing; 'gold' (1,244) = Gold border; typically special or championship printing; 'silver' (591) = Silver border; typically joke or unsanctioned printing; 'borderless' (241) = No border; full-bleed artwork frame
      - cardKingdomFoilId (nvarchar) · Card Kingdom foil identifier
        observed: 56,822 rows, 49.1% empty, 28,912 distinct, range 110299 .. 73290
        rule: Stored as text; empty for 49.1% of rows.
      - cardKingdomId (nvarchar) · Card Kingdom product identifier
        observed: 56,822 rows, 24% empty, 43,200 distinct, range 10000 .. 72285
        rule: Stored as text; empty for 24% of rows.
      - colorIdentity (nvarchar) · commander color identity
        observed: 56,822 rows, 11% empty, 31 distinct, range B .. W
        rule: Empty for 11% of rows; used for Commander deck legality checks.
      - colorIndicator (nvarchar) · color indicator dot colors
        observed: 56,822 rows, 99.7% empty, 9 distinct, range B .. W
        values: 'R' (41) = Red color indicator (R = red); 'G' (36) = Green color indicator (G = green); 'U' (34) = Blue color indicator (U = blue); 'B' (29) = Black color indicator (B = black); 'W' (14) = White color indicator (W = white); 'G,R' (7) = Green and red color indicator; 'B,R,U' (3) = Black, red and blue color indicator; 'B,G' (2) = Black and green color indicator; 'G,R,W' (1) = Green, red and white color indicator
        rule: Empty for 99.7% of rows; used only when the mana cost does not show color.
      - colors (nvarchar) · card colors
        observed: 56,822 rows, 22.1% empty, 39 distinct, range B .. W,U
        rule: Empty for 22.1% of rows; empty appears to mean colorless.
      - convertedManaCost (float) · total mana value
        observed: 56,822 rows, 0% empty, 19 distinct, range 0 .. 1000000
        rule: X is counted as zero; values extend to 1000000, so treat extreme values as outliers.
      - duelDeck (nvarchar) · duel deck variant code
        observed: 56,822 rows, 97.2% empty, 2 distinct, range a .. b
        values: 'a' (804) = Included in Duel Deck variant a; 'b' (790) = Included in Duel Deck variant b
        rule: Empty for 97.2% of rows.
      - edhrecRank (bigint) · EDHREC popularity rank
        observed: 56,822 rows, 8.4% empty, 20,660 distinct, range 1 .. 20900
        rule: Lower numbers mean more popular; empty for 8.4% of rows.
      - faceConvertedManaCost (float) · face mana value
        observed: 56,822 rows, 98.3% empty, 8 distinct, range 0 .. 7
        rule: Empty for 98.3% of rows; per-face value, unlike the whole-card mana value.
      - faceName (nvarchar) · face name of multi-faced card
        observed: 56,822 rows, 97.6% empty, 607 distinct, range Aberrant Researcher .. Zof Consumption
        rule: Empty for 97.6% of rows; populated for individual faces of multi-faced cards.
      - flavorName (nvarchar) · alternate display name
        observed: 56,822 rows, 100% empty, 21 distinct, range Anguirus, Armored Killer .. Spacegodzilla, Void Invader
        rule: Empty for all rows.
      - flavorText (nvarchar) · italic flavor narrative text
        observed: 56,822 rows, 45.8% empty, 17,065 distinct, range " . . . And the third little boar built his house out of roo... .. σÿÿπü¿Θ£ºπüïπéëτöƒπü┐σç║πüòπéîπüƒπééπü«πü½πééΘûóπéÅπéëπüÜπÇü...
        rule: Empty for 45.8% of rows; some values show character encoding corruption.
      - frameEffects (nvarchar) · special frame effect list
        observed: 56,822 rows, 94.8% empty, 36 distinct, range colorshifted .. tombstone
        rule: Empty for 94.8% of rows.
      - frameVersion (nvarchar) · card frame design version
        observed: 56,822 rows, 0% empty, 5 distinct, range 1993 .. future
        values: '2015' (25,500) = Modern 2015 card frame design; '2003' (16,462) = Card frame design introduced in 2003; '1997' (9,257) = Card frame design introduced in 1997; '1993' (5,510) = Original 1993 card frame design; 'future' (93) = Future frame design, not yet released
        rule: Text values including 'future'; compare as text, not as numbers.
      - hand (nvarchar) · vanguard hand size modifier
        observed: 56,822 rows, 99.8% empty, 8 distinct, range 0 .. -4
        values: '0' (45) = No hand size modifier; '1' (29) = Increases hand size by one; '-1' (23) = Decreases hand size by one; '-2' (8) = Decreases hand size by two; '2' (7) = Increases hand size by two; '3' (4) = Increases hand size by three; '-4' (1) = Decreases hand size by four; '-3' (1) = Decreases hand size by three
        rule: Text with signs, such as '-1' or '2'; empty for 99.8% of rows.
      - hasAlternativeDeckLimit (bigint) · alternate deck copy limit flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,810) = Standard four-copy deck limit applies; '1' (12) = Has a different deck-building copy limit
      - hasContentWarning (bigint) · content advisory flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,793) = No content warning; '1' (29) = Content warning for sensitive imagery or text
      - hasFoil (bigint) · foil version exists flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '1' (34,618) = Foil version was printed; '0' (22,204) = No foil version printed
      - hasNonFoil (bigint) · non-foil version exists flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '1' (51,413) = Non-foil version was printed; '0' (5,409) = No non-foil version printed
      - id (bigint) · internal numeric primary key
        observed: 56,822 rows, 0% empty, 56,822 distinct, range 1 .. 56832
        rule: Unique per row; maximum value exceeds row count, so gaps exist.
      - isAlternative (bigint) · alternative treatment flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,534) = Not an alternative art version; '1' (288) = Alternative version, such as alternate art
      - isFullArt (bigint) · full-frame artwork flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,336) = Artwork does not cover full frame; '1' (486) = Artwork covers entire card frame
      - isOnlineOnly (bigint) · digital-only card flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (52,089) = Has paper printings; '1' (4,733) = Digital-only; no paper printing
      - isOversized (bigint) · oversized item flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,420) = Standard-size card; '1' (402) = Oversized; not intended for standard play
      - isPromo (bigint) · promotional printing flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (51,234) = Not a promotional printing; '1' (5,588) = Promotional printing
      - isReprint (bigint) · reprint status flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '1' (33,657) = Reprint of a previously released card; '0' (23,165) = First printing of this card
      - isReserved (bigint) · reserved list flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (55,489) = Not on Reserved List; may be reprinted; '1' (1,333) = On Reserved List; never reprinted
      - isStarter (bigint) · starter product inclusion flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (40,865) = Not in a starter or introductory product; '1' (15,957) = Included in a starter or introductory product
      - isStorySpotlight (bigint) · story spotlight card flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,718) = Not a story spotlight card; '1' (104) = Story spotlight card featured in set lore
      - isTextless (bigint) · no rules text box
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,707) = Has a rules text box; '1' (115) = No rules text box printed
      - isTimeshifted (bigint) · timeshifted frame flag
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,607) = Not a timeshifted special-release printing; '1' (215) = Printed in timeshifted frame special release
      - keywords (nvarchar) · keyword ability list
        observed: 56,822 rows, 63.7% empty, 1,157 distinct, range Adamant .. Wither
        rule: Multi-valued text; empty for 63.7% of rows, so match with pattern search.
      - layout (nvarchar) · physical card layout
        observed: 56,822 rows, 0% empty, 15 distinct, range adventure .. vanguard
        values: 'normal' (54,906) = Standard single-face card layout; 'transform' (360) = Double-faced card that transforms between faces; 'modal_dfc' (322) = Modal double-faced card; player chooses face; 'adventure' (228) = Creature with separate adventure spell half; 'split' (221) = Two spell halves on one card; 'planar' (178) = Planechase plane card; 'aftermath' (146) = Two halves; second half cast from graveyard; 'vanguard' (118) = Vanguard avatar card with hand and life modifiers; 'saga' (92) = Saga enchantment with sequential chapter abilities; 'flip' (72) = Card flips to a second face when triggered; 'scheme' (70) = Archenemy scheme card; 'leveler' (47) = Level-up creature with level-based stats; 'host' (28) = Host creature that augment cards attach to; 'meld' (18) = Two cards combine into a third card; 'augment' (16) = Augment card attaches to a host creature
      - leadershipSkills (nvarchar) · commander format eligibility
        observed: 56,822 rows, 93.4% empty, 5 distinct, range {'brawl': False, 'commander': False, 'oathbreaker': True} .. {'brawl': True, 'commander': True, 'oathbreaker': False}
        values: '{''brawl'': False, ''commander'': True, ''oathbreaker'': False}' (2,660) = Can be commander in Commander format only; '{''brawl'': False, ''commander'': False, ''oathbreaker'': True}' (724) = Can be commander in Oathbreaker format only; '{''brawl'': True, ''commander'': True, ''oathbreaker'': False}' (255) = Can be commander in Commander and Brawl; '{''brawl'': True, ''commander'': False, ''oathbreaker'': True}' (66) = Can be commander in Brawl and Oathbreaker; '{''brawl'': False, ''commander'': True, ''oathbreaker'': True}' (45) = Can be commander in Commander and Oathbreaker
        rule: Dictionary-style text of format flags; empty for 93.4% of rows.
      - life (nvarchar) · life total change
        observed: 56,822 rows, 99.8% empty, 23 distinct, range 0 .. 9
        values: '-2' (14) = Life loss of two points; '-3' (14) = Life loss of three points; '-5' (9) = Life loss of five points; '3' (8) = Life gain of three points; '-4' (8) = Life loss of four points; '4' (8) = Life gain of four points; '5' (7) = Life gain of five points; '2' (7) = Life gain of two points; '1' (6) = Life gain of one point; '0' (6) = No life change; '6' (5) = Life gain of six points; '-1' (5) = Life loss of one point; '7' (4) = Life gain of seven points; '12' (3) = Life gain of twelve points; '9' (3) = Life gain of nine points; '-6' (2) = Life loss of six points; '-8' (2) = Life loss of eight points; '8' (2) = Life gain of eight points; '-7' (1) = Life loss of seven points; '30' (1) = Life gain of thirty points; '18' (1) = Life gain of eighteen points; '15' (1) = Life gain of fifteen points; '10' (1) = Life gain of ten points
        rule: Text with signs; negative values mean life loss; empty for 99.8% of rows.
      - loyalty (nvarchar) · planeswalker starting loyalty
        observed: 56,822 rows, 98.5% empty, 11 distinct, range * .. X
        values: '5' (265) = Starting loyalty of five; '4' (253) = Starting loyalty of four; '3' (205) = Starting loyalty of three; '7' (42) = Starting loyalty of seven; '6' (42) = Starting loyalty of six; '2' (12) = Starting loyalty of two; 'X' (5) = Loyalty set by variable X cost; '0' (2) = Starting loyalty of zero; '*' (2) = Loyalty depends on a game condition; '20' (1) = Starting loyalty of twenty; '1d4+1' (1) = Loyalty set by rolling one four-sided die plus one
        rule: Text, not numeric; may be 'X' or '*'; empty for 98.5% of rows.
      - manaCost (nvarchar) · mana symbol cost
        observed: 56,822 rows, 12.9% empty, 696 distinct, range {0} .. {X}{Y}{Z}{R}{R}
        rule: Braced mana symbols as text; empty for 12.9% of rows.
      - mcmId (nvarchar) · Cardmarket product identifier
        observed: 56,822 rows, 14.1% empty, 47,971 distinct, range 1 .. 9999
        rule: Stored as text; empty for 14.1% of rows.
      - mcmMetaId (nvarchar) · Cardmarket metadata group identifier
        observed: 56,822 rows, 31.5% empty, 20,902 distinct, range 1 .. 9999
        rule: Groups related Cardmarket listings; not unique per card row.
      - mtgArenaId (nvarchar) · MTG Arena card identifier
        observed: 56,822 rows, 89.7% empty, 5,654 distinct, range 13491 .. 9135
        rule: Stored as text; empty for 89.7% of rows, so coverage is sparse.
      - mtgjsonV4Id (nvarchar) · legacy MTGJSON v4 identifier
        observed: 56,822 rows, 0% empty, 56,822 distinct, range 000031ff-f095-52c5-98a1-35bdb5e18a5b .. fffcc2f5-28c7-5ba2-bb78-a4c4d3adc9f9
        rule: Unique per row; legacy key from an earlier dataset version.
      - mtgoFoilId (nvarchar) · Magic Online foil identifier
        observed: 56,822 rows, 57.1% empty, 24,242 distinct, range 10000 .. 9998
        rule: Stored as text; empty for 57.1% of rows.
      - mtgoId (nvarchar) · Magic Online card identifier
        observed: 56,822 rows, 43.4% empty, 31,811 distinct, range 10 .. 9999
        rule: Stored as text; empty for 43.4% of rows.
      - multiverseId (nvarchar) · Gatherer printing identifier
        observed: 56,822 rows, 26% empty, 41,871 distinct, range 1 .. 999
        rule: Stored as text; empty for 26% of rows.
        points to: many rows here → one foreign_data row (join foreign_data.multiverseid)
      - name (nvarchar) · official English card name
        observed: 56,822 rows, 0% empty, 21,738 distinct, range "Ach! Hans, Run!" .. Zzzyxas's Abyss
        rule: Not unique across rows; the same name appears on multiple printings (21,738 distinct).
      - number (nvarchar) · collector number in set
        observed: 56,822 rows, 0% empty, 6,620 distinct, range *112 .. WS8
        rule: Text, not numeric; can include letters or symbols such as '*'.
      - originalReleaseDate (nvarchar) · original release date text
        observed: 56,822 rows, 96.4% empty, 383 distinct, range 1993/11/1 .. 2021/3/5
        rule: Text dates without zero-padding, such as 1993/11/1; convert before date comparisons or sorting.
      - originalText (nvarchar) · rules text as first printed
        observed: 56,822 rows, 27.5% empty, 27,578 distinct, range "Until end of turn" and "this turn" effects don't end. .. ΓêÆ1: Up to two target creatures you control each get +2/+1 ...
        rule: Pre-errata wording; compare with text to detect rules changes.
      - originalType (nvarchar) · type line as first printed
        observed: 56,822 rows, 26% empty, 2,991 distinct, range (none) .. σƒ║µ£¼ σ£ƒσ£░ ΓÇö σ▒▒
        rule: Pre-errata type line; the literal value '(none)' appears alongside empty values.
      - otherFaceIds (nvarchar) · linked face identifiers
        observed: 56,822 rows, 97.6% empty, 1,361 distinct, range 000a85b2-d96c-5a74-81de-5d0a3a0357b3 .. ff9c45c0-c955-50f0-bfbe-ab4164676c37
        rule: Empty for 97.6% of rows; links the sides of multi-faced cards.
      - power (nvarchar) · creature power stat
        observed: 56,822 rows, 53.9% empty, 28 distinct, range * .. Γê₧
        values: '2' (7,815) = Creature power of two; '1' (5,579) = Creature power of one; '3' (4,414) = Creature power of three; '4' (2,855) = Creature power of four; '5' (1,744) = Creature power of five; '0' (1,442) = Creature power of zero; '6' (1,083) = Creature power of six; '*' (429) = Power depends on a game condition; '7' (384) = Creature power of seven; '8' (190) = Creature power of eight; '10' (77) = Creature power of ten; '9' (73) = Creature power of nine; '12' (26) = Creature power of twelve; '11' (20) = Creature power of eleven; '1+*' (16) = Base power one plus variable amount; '13' (12) = Creature power of thirteen; '15' (10) = Creature power of fifteen; '2+*' (8) = Base power two plus variable amount; '3.5' (4) = Fractional creature power of three and a half; '-1' (4) = Negative power value; '2.5' (3) = Fractional creature power of two and a half; '1.5' (2) = Fractional creature power of one and a half; '?' (2) = Power unknown or undefined; 'Γê₧' (2) = Infinite power; mojibake of the infinity symbol; '99' (1) = Creature power of ninety-nine; '16' (1) = Creature power of sixteen; '0.5' (1) = Fractional creature power of one half; '*┬▓' (1) = Power equals variable squared; mojibake of asterisk-superscript-two
        rule: Text, not numeric; may contain '*' or other symbols; empty for 53.9% of rows.
      - printings (nvarchar) · set codes of printings
        observed: 56,822 rows, 0% empty, 6,231 distinct, range 10E,2ED,2XM,3ED,4BB,4ED,5ED,6ED,7ED,8ED,9ED,AKH,AKR,ALA,ANA,... .. ZNR
        rule: Denormalized list of set codes in one text field; needs string matching or splitting.
      - promoTypes (nvarchar) · promotional distribution categories
        observed: 56,822 rows, 89.2% empty, 64 distinct, range arenaleague .. wizardsplaynetwork
        rule: Empty for 89.2% of rows; an empty value means no promo category recorded.
      - purchaseUrls (nvarchar) · vendor purchase links
        observed: 56,822 rows, 11.2% empty, 50,451 distinct, range {'cardKingdom': 'https://mtgjson.com/links/000088042e46f4b8'... .. {'tcgplayer': 'https://mtgjson.com/links/fff8c4b4a52dab67'}
        rule: Dictionary-style text keyed by vendor name; empty for 11.2% of rows.
      - rarity (nvarchar) · print rarity tier
        observed: 56,822 rows, 0% empty, 4 distinct, range common .. uncommon
        values: 'common' (20,745) = Most widely printed rarity tier; 'rare' (17,626) = Scarcer tier above uncommon; 'uncommon' (15,251) = Less common than common, more than rare; 'mythic' (3,200) = Highest rarity tier, scarcest printings
        rule: Text tiers, not numeric; mythic is the highest tier.
      - scryfallId (nvarchar) · printing Scryfall identifier
        observed: 56,822 rows, 0% empty, 56,144 distinct, range 0000579f-7b35-4ed3-b44c-db2a538066fe .. fffe7b2b-22c3-4e6a-9b1b-c6d7b29b9f86
        rule: Not fully unique: 56,144 distinct values across 56,822 rows.
      - scryfallIllustrationId (nvarchar) · artwork identifier
        observed: 56,822 rows, 0% empty, 27,250 distinct, range 000098db-2a02-4926-b0af-d76d12167e2a .. ffff24c5-05b4-48e7-88d9-534efede500f
        rule: Same value across printings that use the same artwork.
      - scryfallOracleId (nvarchar) · shared rules-text identifier
        observed: 56,822 rows, 0% empty, 21,769 distinct, range 0004ebd0-dfd6-4276-b4a6-de0003e94237 .. ffff90c3-63c4-4dee-a21d-6b2b113f4f80
        rule: Same value across printings with identical rules text; groups duplicate cards.
      - setCode (nvarchar) · set or expansion code
        observed: 56,822 rows, 0% empty, 536 distinct, range 10E .. ZNR
        points to: many rows here → one set_translations row (join set_translations.setCode); many rows here → one sets row (join sets.code)
      - side (nvarchar) · multi-faced card side
        observed: 56,822 rows, 97.6% empty, 5 distinct, range a .. e
        values: 'a' (683) = First face of a multi-faced card; 'b' (677) = Second face of a multi-faced card; 'c' (3) = Third face of a multi-faced card; 'e' (2) = Fifth face of a multi-faced card; 'd' (2) = Fourth face of a multi-faced card
        rule: Empty for 97.6% of rows; populated only for multi-faced card faces.
      - subtypes (nvarchar) · subtype classification labels
        observed: 56,822 rows, 39.1% empty, 1,505 distinct, range Abian .. Zubera,Spirit
        rule: Empty for 39.1% of rows; multiple labels appear comma-separated.
      - supertypes (nvarchar) · supertype labels applied
        observed: 56,822 rows, 86.2% empty, 8 distinct, range Basic .. World
        values: 'Legendary' (4,286) = Legendary supertype; legend rule applies; 'Basic' (3,269) = Basic supertype; basic land, unlimited copies allowed; 'Snow' (142) = Snow supertype; relates to snow mana; 'World' (47) = World supertype; only one world enchantment in play; 'Basic,Snow' (35) = Basic and Snow supertypes combined; 'Host' (28) = Host supertype for Planechase host planes; 'Legendary,Snow' (21) = Legendary and Snow supertypes combined; 'Ongoing' (12) = Ongoing supertype for Archenemy ongoing schemes
        rule: Empty for 86.2% of rows; multiple labels appear comma-separated, such as 'Basic,Snow'.
      - tcgplayerProductId (nvarchar) · TCGplayer product identifier
        observed: 56,822 rows, 11.6% empty, 49,470 distinct, range 100 .. 99958
        rule: Stored as text; cast carefully when joining to numeric keys; empty for 11.6%.
      - text (nvarchar) · current rules text
        observed: 56,822 rows, 1.7% empty, 20,592 distinct, range "Until end of turn" and "this turn" effects don't end. .. Zurgo Bellstriker can't block creatures with power 2 or grea...
        rule: Reflects current wording; compare with originalText to see pre-errata differences.
      - toughness (nvarchar) · creature toughness stat
        observed: 56,822 rows, 53.9% empty, 32 distinct, range * .. 99
        rule: Text, not numeric; may contain '*' or 'X'; empty for 53.9% of rows.
      - type (nvarchar) · full type line text
        observed: 56,822 rows, 0% empty, 2,021 distinct, range Artifact .. World Enchantment
        rule: Single text string combining supertypes, types and subtypes; use text search to filter.
      - types (nvarchar) · broad card type categories
        observed: 56,822 rows, 0% empty, 36 distinct, range Artifact .. Vanguard
      - uuid (nvarchar) · card entry unique identifier
        observed: 56,822 rows, 0% empty, 56,822 distinct, range 00010d56-fe38-5e35-8aed-518019aa36a5 .. fffdd333-3789-5104-a8be-37be199a2cb1
        rule: Unique per row; usable as a row-level key.
        points to: many rows here → one foreign_data row (join foreign_data.uuid); many rows here → one rulings row (join rulings.uuid); many rows here → one legalities row (join legalities.uuid)
      - variations (nvarchar) · alternate printing identifiers
        observed: 56,822 rows, 84.8% empty, 8,256 distinct, range 000e097b-ff5f-5a34-b4fc-a1c76e899e4f .. fffa9242-6444-567c-a45b-da2b45249232
        rule: Empty for 84.8% of rows; values are UUID-style identifiers of other printings.
      - watermark (nvarchar) · card watermark symbol
        observed: 56,822 rows, 92.2% empty, 161 distinct, range abzan .. wpn
        rule: Empty for about 92% of rows; expect sparse values.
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
    measures:
      - id: faceConvertedManaCost
        expr: "AVG(faceConvertedManaCost)"
        synonyms: [face mana value, face CMC, face mana cost total]
        desc: "The total mana value of this specific face of a multi-faced card."
      - id: edhrecRank
        expr: "AVG(edhrecRank)"
        synonyms: [EDHREC popularity rank, Commander popularity rank, deck popularity rank]
        desc: "The popularity rank of the card on EDHREC, where lower numbers indicate more popular cards in Commander decks."
      - id: convertedManaCost
        expr: "AVG(convertedManaCost)"
        synonyms: [mana value, CMC, total mana cost]
        desc: "The total mana value of the card's mana cost, with X treated as zero."
      - id: card_entry_count
        expr: "COUNT(*)"
        synonyms: [total cards, card records, catalog size, number of card entries]
        desc: "Total number of card records (one per printing and face) in the catalog."
      - id: distinct_card_names
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique card names, unique cards by name, distinct titles]
        desc: "Number of unique official English card names."
      - id: distinct_oracle_cards
        expr: "COUNT(DISTINCT scryfallOracleId)"
        synonyms: [unique rules cards, distinct oracle ids, unique card concepts]
        desc: "Number of unique cards by Scryfall Oracle ID, counting printings with identical rules text once."
      - id: distinct_illustrations
        expr: "COUNT(DISTINCT scryfallIllustrationId)"
        synonyms: [unique artworks, distinct art count, unique illustrations]
        desc: "Number of unique artwork identifiers used across the catalog."
      - id: distinct_sets
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [set count, number of expansions, product count, distinct releases]
        desc: "Number of unique set codes in which cards were printed."
      - id: average_cards_per_set
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT setCode), 0)"
        synonyms: [cards per release, average set size, release depth]
        desc: "Average number of card records per set code."
      - id: distinct_card_types
        expr: "COUNT(DISTINCT types)"
        synonyms: [type count, number of card categories]
        desc: "Number of unique broad card type categories such as Creature, Instant or Land."
      - id: reserved_list_cards
        expr: "SUM(isReserved)"
        synonyms: [reserved cards, never reprinted cards, reserved list count]
        desc: "Number of card records on the Reserved List, which will never be reprinted."
      - id: reprint_cards
        expr: "SUM(isReprint)"
        synonyms: [reprints, reprinted cards, repeat printings]
        desc: "Number of card records that reproduce a previously printed card."
      - id: first_printing_cards
        expr: "SUM(CASE WHEN isReprint = 0 THEN 1 ELSE 0 END)"
        synonyms: [original printings, new cards, first releases]
        desc: "Number of card records that are the first printing of the card."
      - id: promo_cards
        expr: "SUM(isPromo)"
        synonyms: [promotional cards, promo printings, promos]
        desc: "Number of card records released as promotional items."
      - id: online_only_cards
        expr: "SUM(isOnlineOnly)"
        synonyms: [digital only cards, no paper printing cards, online exclusives]
        desc: "Number of card records that exist only in digital or online game formats."
      - id: starter_product_cards
        expr: "SUM(isStarter)"
        synonyms: [starter cards, intro pack cards, introductory product cards]
        desc: "Number of card records included in a starter or introductory product."
      - id: oversized_cards
        expr: "SUM(isOversized)"
        synonyms: [oversized items, large format cards]
        desc: "Number of oversized promotional or special item card records, not intended for standard play."
      - id: full_art_cards
        expr: "SUM(isFullArt)"
        synonyms: [full art count, full bleed art cards]
        desc: "Number of card records whose artwork covers the entire card frame."
      - id: alternative_art_cards
        expr: "SUM(isAlternative)"
        synonyms: [alternate art cards, variant cards, alt art count]
        desc: "Number of card records that are alternative treatments or variants of a standard printing."
      - id: timeshifted_cards
        expr: "SUM(isTimeshifted)"
        synonyms: [retro frame cards, timeshifted printings]
        desc: "Number of card records printed in the timeshifted retro frame special release."
      - id: textless_cards
        expr: "SUM(isTextless)"
        synonyms: [no text box cards, textless printings]
        desc: "Number of card records printed without a rules text box."
      - id: story_spotlight_cards
        expr: "SUM(isStorySpotlight)"
        synonyms: [story cards, spotlight cards]
        desc: "Number of card records featuring a narrative story spotlight character."
      - id: foil_available_cards
        expr: "SUM(hasFoil)"
        synonyms: [foil cards, foil printings count]
        desc: "Number of card records for which a foil version was printed."
      - id: non_foil_available_cards
        expr: "SUM(hasNonFoil)"
        synonyms: [non-foil cards, regular finish cards]
        desc: "Number of card records for which a non-foil version was printed."
      - id: content_warning_cards
        expr: "SUM(hasContentWarning)"
        synonyms: [sensitive content cards, advisory cards]
        desc: "Number of card records carrying a content advisory for sensitive imagery or themes."
      - id: mythic_cards
        expr: "COUNT(CASE WHEN rarity = 'mythic' THEN 1 END)"
        synonyms: [mythic rare count, mythic printings]
        desc: "Number of card records with mythic rarity, the highest rarity tier."
      - id: commander_eligible_cards
        expr: "COUNT(CASE WHEN leadershipSkills LIKE '%''commander'': True%' OR leadershipSkills LIKE '%''oathbreaker'': True%' OR leadershipSkills LIKE '%''brawl'': True%' THEN 1 END)"
        synonyms: [legendary commander count, commander-capable cards, commander pool size]
        desc: "Number of card records that can serve as a commander in at least one commander-style format."
      - id: multi_face_card_records
        expr: "COUNT(side)"
        synonyms: [double faced records, multi-sided card faces, face count]
        desc: "Number of records representing one face of a multi-faced card."
      - id: tcgplayer_listed_cards
        expr: "COUNT(tcgplayerProductId)"
        synonyms: [tcgplayer coverage, marketplace matched cards]
        desc: "Number of card records matched to a TCGplayer product, used for marketplace coverage."
      - id: mtg_arena_cards
        expr: "COUNT(mtgArenaId)"
        synonyms: [arena cards, arena coverage count]
        desc: "Number of card records that exist in the MTG Arena digital client."
      - id: average_converted_mana_cost
        expr: "AVG(convertedManaCost)"
        synonyms: [average cmc, mean mana value, average converted mana cost]
        desc: "Average total mana value of the card mana cost with X treated as zero. Extreme outliers exist (up to 1,000,000), so median-based views may be preferred."
      - id: average_face_mana_value
        expr: "AVG(faceConvertedManaCost)"
        synonyms: [average face cmc, per face mana value]
        desc: "Average mana value of individual faces of multi-faced cards."
      - id: average_edhrec_rank
        expr: "AVG(CAST(edhrecRank AS REAL(18, 2)))"
        synonyms: [average popularity rank, mean edhrec rank]
        desc: "Average popularity rank on EDHREC; lower values indicate more popular cards in Commander decks."
      - id: edhrec_ranked_cards
        expr: "COUNT(edhrecRank)"
        synonyms: [ranked cards, popularity ranked count]
        desc: "Number of card records that have an EDHREC popularity rank."
  - table_name: foreign_data
    name: "Localized Card Game Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - flavorText (nvarchar) · thematic flavor quote text
        observed: 229,186 rows, 44% empty, 111,125 distinct, range " . . . e voc├¬ tamb├⌐m precisa solicitar uma licen├ºa, pree... .. Ω░üΩ░ü∞¥ÿ ∞ïáδ╣ä∞ä¥∞¥Ç ∞░¿∞¢É∞¥ÿ δºêδéÿδÑ╝ δÆñφïÇ∞û┤ Ω╕░Ω┤┤φ...
        rule: 44% empty. Carries no gameplay effect. Some values show character-encoding corruption.
      - id (bigint) · internal numeric primary key
        observed: 229,186 rows, 0% empty, 229,186 distinct, range 1 .. 229205
        rule: Unique per row. Maximum 229205 exceeds the 229,186 rows, so gaps exist in the sequence.
      - language (nvarchar) · language of printed text
        observed: 229,186 rows, 0% empty, 16 distinct, range Ancient Greek .. Spanish
        values: 'Japanese' (31,226) = Card text and name printed in Japanese.; 'French' (29,301) = Card text and name printed in French.; 'German' (28,891) = Card text and name printed in German.; 'Italian' (28,698) = Card text and name printed in Italian.; 'Spanish' (28,639) = Card text and name printed in Spanish.; 'Portuguese (Brazil)' (25,641) = Card text and name printed in Brazilian Portuguese.; 'Chinese Simplified' (20,106) = Card text and name printed in Simplified Chinese characters.; 'Russian' (15,878) = Card text and name printed in Russian.; 'Chinese Traditional' (11,106) = Card text and name printed in Traditional Chinese characters.; 'Korean' (9,692) = Card text and name printed in Korean.; 'Phyrexian' (3) = Card text in the fictional Phyrexian constructed language.; 'Sanskrit' (1) = Card text and name printed in Sanskrit.; 'Latin' (1) = Card text and name printed in Latin.; 'Hebrew' (1) = Card text and name printed in Hebrew.; 'Arabic' (1) = Card text and name printed in Arabic.; 'Ancient Greek' (1) = Card text and name printed in Ancient Greek.
        rule: Sixteen distinct values. Observed values show the top ten by row count.
      - multiverseid (bigint) · gatherer printing identifier
        observed: 229,186 rows, 16.8% empty, 188,464 distinct, range 73246 .. 507640
        rule: 16.8% empty. Identifies a printing, not a card: 188,464 distinct values.
        points to: many rows here → one cards row (join cards.multiverseId)
      - name (nvarchar) · card name in printed language
        observed: 229,186 rows, 0% empty, 159,731 distinct, range |Ceghm. .. Ω░üΩ┤æ∞¥ä δ╣ä∞╢öδèö δºêΩ╖Ç
        rule: Some values show character-encoding corruption, so verify names before reporting.
      - text (nvarchar) · rules or oracle text
        observed: 229,186 rows, 16% empty, 161,099 distinct, range - .. Ω░üΩ┤æ∞¥ä δ╣ä∞╢öδèö δºêΩ╖ÇΩ░Ç ∞ú╜∞¥ä δòî, ∞¢Éφòÿδèö δ¬⌐φæ£δÑ...
        rule: 16% empty. Some values show character-encoding corruption.
      - type (nvarchar) · full card type line
        observed: 229,186 rows, 14.1% empty, 16,508 distinct, range (none) .. Ω╕░δ│╕ δîÇ∞ºÇ ΓÇö δôñ
        rule: 14.1% empty. Some values show character-encoding corruption, so verify text before reporting.
      - uuid (nvarchar) · card record universal identifier
        observed: 229,186 rows, 0% empty, 34,056 distinct, range 0001e0d0-2dcd-5640-aadc-a84765cf5fc9 .. fffb659e-b3fa-5cd8-9423-fe5ac74248b5
        rule: Not unique per row: 34,056 distinct values across 229,186 rows, so values repeat.
        points to: many rows here → one rulings row (join rulings.uuid); many rows here → one legalities row (join legalities.uuid); many rows here → one cards row (join cards.uuid)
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
    measures:
      - id: total_record_count
        expr: "COUNT(*)"
        synonyms: [record count, row count, localized card records, total localized entries]
        desc: "Total number of rows (localized card records) in the foreign_data table."
      - id: distinct_card_uuid_count
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique cards, distinct cards, card coverage, localized card count]
        desc: "Number of distinct card UUIDs, representing unique cards that have at least one localized record."
      - id: distinct_localized_printings
        expr: "COUNT(DISTINCT CONCAT(uuid, '|', language))"
        synonyms: [card language pairs, unique card-language combinations, localized printings]
        desc: "Number of distinct card and language combinations, counting each card once per language it appears in."
      - id: distinct_language_count
        expr: "COUNT(DISTINCT language)"
        synonyms: [language count, number of languages, languages covered]
        desc: "Number of distinct languages present in the data."
      - id: distinct_multiverse_id_count
        expr: "COUNT(DISTINCT multiverseid)"
        synonyms: [distinct printings, gatherer printing count, unique multiverse IDs]
        desc: "Number of distinct Gatherer multiverse IDs referenced by the records, ignoring nulls."
      - id: avg_localized_records_per_card
        expr: "CAST(COUNT(*) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT uuid), 0)"
        synonyms: [translation depth, average languages per card, avg translations per card]
        desc: "Average number of language records per distinct card UUID, indicating translation depth."
      - id: records_with_type_line
        expr: "COUNT(NULLIF(LTRIM(RTRIM(type)), ''))"
        synonyms: [typed records, records with type, populated type line count]
        desc: "Count of records where the full type line is populated (not null or blank)."
      - id: type_line_coverage_pct
        expr: "100.0 * COUNT(NULLIF(LTRIM(RTRIM(type)), '')) / NULLIF(COUNT(*), 0)"
        synonyms: [type completeness, type line completeness, type populated rate]
        desc: "Percentage of records with a populated type line."
      - id: records_with_rules_text
        expr: "COUNT(NULLIF(LTRIM(RTRIM(text)), ''))"
        synonyms: [records with oracle text, rules text count, translated rules text]
        desc: "Count of records where the rules (oracle) text is populated."
      - id: rules_text_coverage_pct
        expr: "100.0 * COUNT(NULLIF(LTRIM(RTRIM(text)), '')) / NULLIF(COUNT(*), 0)"
        synonyms: [rules translation completeness, oracle text coverage, text completeness rate]
        desc: "Percentage of records with populated rules text, a key translation completeness indicator."
      - id: records_with_flavor_text
        expr: "COUNT(NULLIF(LTRIM(RTRIM(flavorText)), ''))"
        synonyms: [flavor text count, records with flavour text, thematic text count]
        desc: "Count of records where flavor text is populated."
      - id: flavor_text_coverage_pct
        expr: "100.0 * COUNT(NULLIF(LTRIM(RTRIM(flavorText)), '')) / NULLIF(COUNT(*), 0)"
        synonyms: [flavour text coverage, flavor completeness, flavor text rate]
        desc: "Percentage of records with populated flavor text."
      - id: records_with_multiverse_id
        expr: "COUNT(multiverseid)"
        synonyms: [gatherer linked records, records with printing ID, multiverse linked count]
        desc: "Count of records linked to a Gatherer multiverse ID."
      - id: multiverse_id_coverage_pct
        expr: "100.0 * COUNT(multiverseid) / NULLIF(COUNT(*), 0)"
        synonyms: [gatherer linkage rate, multiverse ID completeness, printing ID coverage]
        desc: "Percentage of records that carry a Gatherer multiverse ID."
      - id: avg_rules_text_length
        expr: "AVG(CAST(LENGTH(CAST(NULLIF(LTRIM(RTRIM(text)), '') AS TEXT)) AS REAL(18, 2)))"
        synonyms: [average text length, avg oracle text length, rules text size]
        desc: "Average character length of populated rules text, useful for spotting truncated or unusually short translations."
  - table_name: legalities
    name: "Card Format Legality Status"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - format (nvarchar) · constructed play format name
        observed: 427,907 rows, 0% empty, 15 distinct, range brawl .. vintage
        values: 'vintage' (55,576) = Vintage: cube-like format allowing most cards, with restricted list.; 'legacy' (55,576) = Legacy: broad constructed format with nearly all cards legal.; 'commander' (55,576) = Commander: 100-card singleton multiplayer format led by a legendary creature.; 'duel' (55,544) = Duel Commander: two-player singleton format using Commander rules.; 'modern' (40,774) = Modern: constructed format using cards from 2003 onward.; 'penny' (38,159) = Penny Dreadful: constructed format limited to cards costing under one dollar.; 'pauper' (22,784) = Pauper: constructed format limited to cards printed at common rarity.; 'pioneer' (22,346) = Pioneer: constructed format using cards from 2012 onward.; 'premodern' (20,721) = Premodern: constructed format using cards from roughly 1995 to 2003.; 'historic' (16,568) = Historic: MTG Arena constructed format using Arena-available cards.; 'gladiator' (16,568) = Gladiator: MTG Arena singleton 100-card format with Arena cards.; 'brawl' (7,698) = Brawl: MTG Arena singleton 60-card format led by a legendary.; 'future' (7,698) = Future: MTG Arena format previewing upcoming sets' cards.; 'standard' (7,698) = Standard: constructed format using only the most recent sets.; 'oldschool' (4,621) = Old School: constructed format emulating 1993–1994 card pool and rules.
        rule: Lowercase codes; 15 distinct values, and only 10 are described here.
      - id (bigint) · row primary key number
        observed: 427,907 rows, 0% empty, 427,907 distinct, range 1 .. 427907
        rule: Contiguous from 1 to 427,907, matching the row count, so no gaps observed.
      - status (nvarchar) · play legality status
        observed: 427,907 rows, 0% empty, 3 distinct, range Banned .. Restricted
        values: 'Legal' (424,958) = Card may be played in this format without restriction.; 'Banned' (2,313) = Card may not be played in this format.; 'Restricted' (636) = Card may be played only as a single copy per deck.
        rule: Only three values: Legal, Banned, Restricted. Filter on these exact spellings.
      - uuid (nvarchar) · card unique identifier
        observed: 427,907 rows, 0% empty, 55,608 distinct, range 00010d56-fe38-5e35-8aed-518019aa36a5 .. fffdd333-3789-5104-a8be-37be199a2cb1
        rule: Same uuid recurs across formats; 55,608 distinct values over 427,907 rows, so count cards with distinct uuid.
        points to: many rows here → one foreign_data row (join foreign_data.uuid); many rows here → one rulings row (join rulings.uuid); many rows here → one cards row (join cards.uuid)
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
    measures:
      - id: total_legality_records
        expr: "COUNT(*)"
        synonyms: [total card format records, legality row count, card legality entries]
        desc: "Count of all card-format legality records in the table."
      - id: distinct_cards
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique cards, card catalog size, distinct card count]
        desc: "Count of unique cards (uuid) with at least one legality record."
      - id: legal_records
        expr: "COUNT(CASE WHEN status = 'Legal' THEN 1 END)"
        synonyms: [legal card count, unrestricted legal cards, legal listings]
        desc: "Count of card-format records with status Legal, meaning the card may be played in that format without restriction."
      - id: banned_records
        expr: "COUNT(CASE WHEN status = 'Banned' THEN 1 END)"
        synonyms: [banned card count, banned cards, banned listings]
        desc: "Count of card-format records with status Banned, meaning the card may not be played in that format."
      - id: restricted_records
        expr: "COUNT(CASE WHEN status = 'Restricted' THEN 1 END)"
        synonyms: [restricted card count, single-copy cards, restricted listings]
        desc: "Count of card-format records with status Restricted, meaning the card may be played only as a single copy per deck."
      - id: banned_or_restricted_records
        expr: "COUNT(CASE WHEN status IN ('Banned', 'Restricted') THEN 1 END)"
        synonyms: [non-legal cards, limited cards, not fully legal count]
        desc: "Count of card-format records that are either Banned or Restricted, i.e. not fully legal."
      - id: legal_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN status = 'Legal' THEN 1 END) / NULLIF(COUNT(*), 0) AS REAL(9, 4))"
        synonyms: [percent legal, legal rate, legal catalog share]
        desc: "Percentage of card-format records with status Legal."
      - id: banned_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN status = 'Banned' THEN 1 END) / NULLIF(COUNT(*), 0) AS REAL(9, 4))"
        synonyms: [percent banned, ban rate, banned catalog share]
        desc: "Percentage of card-format records with status Banned."
      - id: restricted_share_pct
        expr: "CAST(100.0 * COUNT(CASE WHEN status = 'Restricted' THEN 1 END) / NULLIF(COUNT(*), 0) AS REAL(9, 4))"
        synonyms: [percent restricted, restriction rate, restricted catalog share]
        desc: "Percentage of card-format records with status Restricted."
  - table_name: rulings
    name: "Card Game Rulings Reference"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - date (nvarchar) · ruling calendar date text
        observed: 87,769 rows, 0% empty, 109 distinct, range 2004-10-04 .. 2021-02-05, format YYYY-MM-DD
        rule: Text in YYYY-MM-DD form; lexical order matches date order, but cast to date for date arithmetic.
      - id (bigint) · surrogate record key
        observed: 87,769 rows, 0% empty, 87,769 distinct, range 1 .. 87769
        rule: Unique per row; values run 1 to 87,769 with no gaps shown, so it appears to be a sequential key.
      - text (nvarchar) · free-form ruling text
        observed: 87,769 rows, 0% empty, 19,590 distinct, range ---------- The following rulings focus on the phasing keywor... .. ΓÇ£YouΓÇ¥ refers to the controller of Curiosity, which may b...
        rule: Repeated values common: 19,590 distinct in 87,769 rows. Contains mojibake encoding artifacts such as ΓÇ£.
      - uuid (nvarchar) · record universal identifier
        observed: 87,769 rows, 0% empty, 26,141 distinct, range 00010d56-fe38-5e35-8aed-518019aa36a5 .. fffbc95a-c4d1-56aa-8653-8a7c71fe19ce
        rule: Not unique: 87,769 rows but only 26,141 distinct values; use id for row identity.
        points to: many rows here → one foreign_data row (join foreign_data.uuid); many rows here → one legalities row (join legalities.uuid); many rows here → one cards row (join cards.uuid)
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
    measures:
      - id: ruling_count
        expr: "COUNT(*)"
        synonyms: [ruling count, number of rulings, total entries]
        desc: "Count of all ruling records in the table."
      - id: distinct_uuid_count
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique uuids, distinct identifiers, unique ruling subjects]
        desc: "Count of distinct uuid values, the number of unique identified subjects that have at least one ruling."
      - id: avg_rulings_per_uuid
        expr: "CAST(COUNT(*) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT uuid), 0)"
        synonyms: [rulings per uuid, average ruling depth, ruling density]
        desc: "Average number of ruling records per distinct uuid."
      - id: distinct_ruling_date_count
        expr: "COUNT(DISTINCT date)"
        synonyms: [active ruling days, unique ruling dates, distinct dates]
        desc: "Count of distinct calendar dates on which rulings are recorded."
      - id: distinct_text_count
        expr: "COUNT(DISTINCT text)"
        synonyms: [unique ruling texts, distinct ruling statements]
        desc: "Count of distinct free-form text values across ruling records."
      - id: avg_text_length
        expr: "AVG(CAST(LENGTH(CAST(text AS TEXT)) AS REAL(18, 2)))"
        synonyms: [average text length, mean ruling length, average ruling size]
        desc: "Average character length of the free-form ruling text."
      - id: total_text_characters
        expr: "SUM(LENGTH(CAST(text AS TEXT)))"
        synonyms: [total characters, text volume, total ruling text size]
        desc: "Sum of character lengths of all free-form ruling text values."
      - id: earliest_ruling_date
        expr: "MIN(DATE(date))"
        synonyms: [first ruling date, oldest ruling, start date]
        desc: "Earliest ruling date, parsed from the text date field."
      - id: latest_ruling_date
        expr: "MAX(DATE(date))"
        synonyms: [most recent ruling date, last ruling date, end date]
        desc: "Most recent ruling date, parsed from the text date field."
  - table_name: set_translations
    name: "Card Set Translations by Language"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint) · unique record identifier
        observed: 1,210 rows, 0% empty, 1,210 distinct, range 1 .. 1210
      - language (nvarchar) · translation target language
        observed: 1,210 rows, 0% empty, 10 distinct, range Chinese Simplified .. Spanish
        values: 'Spanish' (121) = Spanish-language translation of the card set record; 'Russian' (121) = Russian-language translation of the card set record; 'Portuguese (Brazil)' (121) = Brazilian Portuguese translation of the card set record; 'Korean' (121) = Korean-language translation of the card set record; 'Japanese' (121) = Japanese-language translation of the card set record; 'Italian' (121) = Italian-language translation of the card set record; 'German' (121) = German-language translation of the card set record; 'French' (121) = French-language translation of the card set record; 'Chinese Traditional' (121) = Chinese translation using traditional characters; 'Chinese Simplified' (121) = Chinese translation using simplified characters
        rule: Chinese Simplified and Chinese Traditional are separate values; match exact names, as 'Portuguese (Brazil)' is specific.
      - setCode (nvarchar) · set or edition code
        observed: 1,210 rows, 0% empty, 121 distinct, range 10E .. WTH
        rule: Appears to repeat once per language (121 codes x 10 languages); use distinct counts for set totals.
        points to: many rows here → one cards row (join cards.setCode); many rows here → one sets row (join sets.code)
      - translation (nvarchar) · localized set name
        observed: 1,210 rows, 19.1% empty, 504 distinct, range ├äther-Rebellion .. Ω░êδô▒
        rule: 19.1% of rows are empty; exclude blanks when counting usable translations or measuring coverage.
    joins:
      - target_table: cards
        condition: "LEFT JOIN cards ON set_translations.setCode = cards.setCode"
        cardinality: many_to_one
      - target_table: sets
        condition: "LEFT JOIN sets ON set_translations.setCode = sets.code"
        cardinality: many_to_one
    measures:
      - id: translation_record_count
        expr: "COUNT(id)"
        synonyms: [total translations, number of translation records, translation rows]
        desc: "Total number of translation rows, one per set and language pair."
      - id: distinct_set_count
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [sets covered, number of sets, distinct sets]
        desc: "Number of distinct card set codes that have at least one translation record."
      - id: distinct_language_count
        expr: "COUNT(DISTINCT language)"
        synonyms: [languages covered, number of languages, market count]
        desc: "Number of distinct languages present in the translation data."
      - id: translated_record_count
        expr: "SUM(CASE WHEN NOT translation IS NULL AND LTRIM(RTRIM(translation)) <> '' THEN 1 ELSE 0 END)"
        synonyms: [completed translations, filled translations, non-empty translations]
        desc: "Number of translation records that contain a non-empty translated name."
      - id: missing_translation_count
        expr: "SUM(CASE WHEN translation IS NULL OR LTRIM(RTRIM(translation)) = '' THEN 1 ELSE 0 END)"
        synonyms: [translation gaps, untranslated records, empty translations]
        desc: "Number of translation records where the translated name is null or empty, representing localization gaps."
      - id: translation_coverage_pct
        expr: "CAST(SUM(CASE WHEN NOT translation IS NULL AND LTRIM(RTRIM(translation)) <> '' THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(id), 0)"
        synonyms: [translation completion rate, coverage rate, percent translated]
        desc: "Share of translation records that have a non-empty translated name."
      - id: translation_gap_pct
        expr: "CAST(SUM(CASE WHEN translation IS NULL OR LTRIM(RTRIM(translation)) = '' THEN 1 ELSE 0 END) AS REAL(18, 4)) / NULLIF(COUNT(id), 0)"
        synonyms: [missing translation rate, gap rate, percent untranslated]
        desc: "Share of translation records with a null or empty translated name."
      - id: avg_translations_per_set
        expr: "CAST(COUNT(id) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT setCode), 0)"
        synonyms: [translations per set, average language count per set, localization depth]
        desc: "Average number of translation records per distinct set code."
      - id: distinct_translated_name_count
        expr: "COUNT(DISTINCT translation)"
        synonyms: [unique translated names, distinct localized labels, unique translations]
        desc: "Number of distinct translated name strings across all records."
  - table_name: sets
    name: "Card Game Set Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - baseSetSize (bigint) · base card count only
        observed: 551 rows, 0% empty, 166 distinct, range 0 .. 1694
        rule: Excludes supplemental extras; appears to be at most totalSetSize.
      - block (nvarchar) · larger set block grouping
        observed: 551 rows, 50.6% empty, 33 distinct, range Alara .. Zendikar
        rule: Blank for 50.6% of rows; filter nulls before grouping by block.
      - booster (nvarchar) · booster pack composition configuration
        observed: 551 rows, 75% empty, 85 distinct, range {'arena': {'boosters': [{'contents': {'basicOrCommonLand': 1... .. {'default': {'boosters': [{'contents': {'pcCommon': 8, 'pcCs...
        rule: Blank for 75% of rows; non-blank values are nested structured text.
      - code (nvarchar) · unique set code
        observed: 551 rows, 0% empty, 551 distinct, range 10E .. ZNR
        rule: Unique across all 551 rows; suitable as a join key.
        points to: many rows here → one cards row (join cards.setCode); many rows here → one set_translations row (join set_translations.setCode)
      - id (bigint) · internal surrogate key
        observed: 551 rows, 0% empty, 551 distinct, range 1 .. 551
        rule: Unique per row; values appear to run sequentially from 1 to 551.
      - isFoilOnly (bigint) · foil only flag
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (384) = Set does not contain only foil card variants; '1' (167) = Set contains only foil card variants
      - isForeignOnly (bigint) · foreign-language only flag
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (535) = Set is not released exclusively in foreign-language editions; '1' (16) = Set is released exclusively in foreign-language editions
      - isNonFoilOnly (bigint) · non-foil only flag
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (445) = Set includes foil card variants, not only non-foil; '1' (106) = Set contains only non-foil card variants
      - isOnlineOnly (bigint) · online-only availability flag
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (525) = Set is available in physical formats, not exclusively online; '1' (26) = Set is available exclusively in digital or online formats
      - isPartialPreview (bigint) · partially previewed flag
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (550) = Set is fully revealed, not partially previewed; '1' (1) = Set is only partially previewed and not fully revealed
        rule: Only one row equals 1.
      - keyruneCode (nvarchar) · Keyrune icon code
        observed: 551 rows, 0% empty, 249 distinct, range 10E .. ZNR
        rule: Shared across sets (249 distinct for 551 rows), so not a unique key.
      - mcmId (bigint) · Cardmarket set identifier
        observed: 551 rows, 63.5% empty, 201 distinct, range 4 .. 3660
        rule: Blank share (63.5%) matches mcmName, appears to be a paired field.
      - mcmIdExtras (bigint) · Cardmarket extras product identifier
        observed: 551 rows, 98.2% empty, 10 distinct, range 2371 .. 3680
        rule: Blank for 98.2% of rows; only 10 distinct values exist.
      - mcmName (nvarchar) · Cardmarket listed set name
        observed: 551 rows, 63.5% empty, 201 distinct, range Aether Revolt .. Zendikar Rising Expeditions
        rule: Blank for 63.5% of rows; may differ from the official name.
      - mtgoCode (nvarchar) · MTG Online set code
        observed: 551 rows, 71% empty, 160 distinct, range 10E .. ZNR
        rule: Blank for 71% of rows; coalesce or filter before joining on it.
      - name (nvarchar) · official full set name
        observed: 551 rows, 0% empty, 551 distinct, range 15th Anniversary Cards .. Zendikar Rising Substitute Cards
      - parentCode (nvarchar) · parent set code
        observed: 551 rows, 72.1% empty, 117 distinct, range 10E .. ZNR
        rule: Blank for 72.1% of rows; blank means no parent set is listed.
      - releaseDate (nvarchar) · official release date
        observed: 551 rows, 0% empty, 342 distinct, range 1993-08-05 .. 2021-03-19, format YYYY-MM-DD
        rule: Stored as text in YYYY-MM-DD; compare as strings or cast to date.
      - tcgplayerGroupId (bigint) · TCGplayer product group identifier
        observed: 551 rows, 52.8% empty, 238 distinct, range 1 .. 2778
        rule: Blank for 52.8% of rows; filter out blanks before joining.
      - totalSetSize (bigint) · total cards in set
        observed: 551 rows, 0% empty, 181 distinct, range 0 .. 1694
        rule: Includes base and supplemental extras; appears to be at least baseSetSize.
      - type (nvarchar) · set classification category
        observed: 551 rows, 0% empty, 20 distinct, range archenemy .. vanguard
        values: 'promo' (234) = Promotional set given away or sold as marketing material; 'expansion' (87) = Main expansion set adding new cards to the game; 'memorabilia' (34) = Collectible sets of special, non-standard display or novelty cards; 'duel_deck' (27) = Two-player preconstructed deck with two ready-to-play decks; 'box' (27) = Boxed set bundling multiple products or cards together; 'core' (24) = Core set, a foundational release for new and returning players; 'masters' (23) = Reprint set collecting popular cards from past releases; 'starter' (16) = Beginner product with simplified rules and ready-to-play decks; 'commander' (14) = Preconstructed deck for the multiplayer Commander format; 'funny' (11) = Joke or humorous set with unconventional, unbalanced card designs; 'from_the_vault' (11) = Special set of premium reprints in luxury or collector formats; 'token' (10) = Set containing token cards that represent game pieces; 'masterpiece' (6) = Premium set of high-value, collector-grade special printings; 'planechase' (6) = Supplement set for the Planechase multiplayer plane-exploration variant; 'draft_innovation' (6) = Set testing new draft formats or drafting mechanics; 'archenemy' (5) = Supplement set for the Archenemy multiplayer variant; 'spellbook' (3) = Set of cards designed for use with the Spellbook mechanic; 'premium_deck' (3) = Higher-priced preconstructed deck with enhanced components; 'vanguard' (2) = Set for the Vanguard variant with avatar cards; 'treasure_chest' (2) = Bundled product sold as a collectible chest of cards
    joins:
      - target_table: cards
        condition: "LEFT JOIN cards ON sets.code = cards.setCode"
        cardinality: many_to_one
      - target_table: set_translations
        condition: "LEFT JOIN set_translations ON sets.code = set_translations.setCode"
        cardinality: many_to_one
    measures:
      - id: totalSetSize
        expr: "SUM(totalSetSize)"
        synonyms: [total card count, set card total, full set size]
        desc: "The total number of cards in the set, including base cards and supplemental extras."
      - id: baseSetSize
        expr: "SUM(baseSetSize)"
        synonyms: [base card count, core card count, main set size]
        desc: "The number of cards in the set's main base collection, excluding supplemental extras."
      - id: set_count
        expr: "COUNT(*)"
        synonyms: [number of sets, catalog size, total sets, set total]
        desc: "Number of card game sets in the catalog."
      - id: total_cards_all_sets
        expr: "SUM(totalSetSize)"
        synonyms: [total card count, total cards in catalog, sum of set sizes]
        desc: "Sum of totalSetSize across all sets, including base cards and supplemental extras."
      - id: avg_total_set_size
        expr: "AVG(CAST(totalSetSize AS REAL(18, 2)))"
        synonyms: [average set size, mean cards per set, avg cards per set]
        desc: "Average number of cards per set including extras."
      - id: max_total_set_size
        expr: "MAX(totalSetSize)"
        synonyms: [max set size, biggest set]
        desc: "Largest totalSetSize observed across sets."
      - id: total_base_cards
        expr: "SUM(baseSetSize)"
        synonyms: [base card count, core card count, main collection cards]
        desc: "Sum of baseSetSize, the main base collection excluding supplemental extras."
      - id: avg_base_set_size
        expr: "AVG(CAST(baseSetSize AS REAL(18, 2)))"
        synonyms: [average base cards, mean base set size]
        desc: "Average number of base cards per set, excluding supplemental extras."
      - id: total_extra_cards
        expr: "SUM(totalSetSize - baseSetSize)"
        synonyms: [supplemental cards, bonus cards, extras count]
        desc: "Total supplemental cards: sum of totalSetSize minus baseSetSize across sets."
      - id: extra_card_share_pct
        expr: "SUM(totalSetSize - baseSetSize) * 100.0 / NULLIF(SUM(totalSetSize), 0)"
        synonyms: [extras percentage, supplemental share]
        desc: "Share of all cards that are supplemental extras rather than base cards."
      - id: promo_set_count
        expr: "SUM(CASE WHEN type = 'promo' THEN 1 ELSE 0 END)"
        synonyms: [promotional sets, promo releases]
        desc: "Number of sets classified as promo."
      - id: expansion_set_count
        expr: "SUM(CASE WHEN type = 'expansion' THEN 1 ELSE 0 END)"
        synonyms: [main set count, expansions]
        desc: "Number of main expansion sets that add new cards to the game."
      - id: core_set_count
        expr: "SUM(CASE WHEN type = 'core' THEN 1 ELSE 0 END)"
        synonyms: [foundational sets, core releases]
        desc: "Number of foundational core sets."
      - id: online_only_set_count
        expr: "SUM(isOnlineOnly)"
        synonyms: [digital only sets, online exclusive sets]
        desc: "Number of sets available exclusively in digital or online formats."
      - id: online_only_share_pct
        expr: "SUM(isOnlineOnly) * 100.0 / NULLIF(COUNT(*), 0)"
        synonyms: [digital share, online set percentage]
        desc: "Percentage of sets that are online only."
      - id: partial_preview_set_count
        expr: "SUM(isPartialPreview)"
        synonyms: [partially previewed sets, unrevealed sets]
        desc: "Number of sets only partially previewed and not yet fully revealed."
      - id: non_foil_only_set_count
        expr: "SUM(isNonFoilOnly)"
        synonyms: [non-foil sets]
        desc: "Number of sets printed exclusively in non-foil variants."
      - id: foil_only_set_count
        expr: "SUM(isFoilOnly)"
        synonyms: [foil sets, foil exclusive sets]
        desc: "Number of sets printed exclusively in foil variants."
      - id: foreign_only_set_count
        expr: "SUM(isForeignOnly)"
        synonyms: [foreign language sets, international only sets]
        desc: "Number of sets released only in foreign-language editions."
      - id: tcgplayer_mapped_set_count
        expr: "COUNT(tcgplayerGroupId)"
        synonyms: [sets with TCGplayer ID, tcgplayer linked sets]
        desc: "Number of sets with a TCGplayer product group identifier."
      - id: tcgplayer_coverage_pct
        expr: "COUNT(tcgplayerGroupId) * 100.0 / NULLIF(COUNT(*), 0)"
        synonyms: [tcgplayer mapping rate]
        desc: "Percentage of sets linked to a TCGplayer product group."
      - id: cardmarket_mapped_set_count
        expr: "COUNT(mcmId)"
        synonyms: [sets with Cardmarket ID, cardmarket linked sets]
        desc: "Number of sets with a Cardmarket set identifier."
      - id: child_set_count
        expr: "COUNT(parentCode)"
        synonyms: [sets with parent, related sets]
        desc: "Number of sets related to a parent set through parentCode."
      - id: booster_configured_set_count
        expr: "COUNT(booster)"
        synonyms: [sets with booster config, booster documented sets]
        desc: "Number of sets with a documented booster pack structure."
