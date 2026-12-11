semantic_models:
  - table_name: cards
    name: "Card Game Card Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - artist (nvarchar): The name of the artist that illustrated the card art. (confirmed by a person)
        observed: 56,822 rows, 0% empty, 991 distinct
      - asciiName (nvarchar): ascii Name; The ASCII(opens new window) (Basic/128) code formatted card name with no special unicode characters. (confirmed by a person)
        observed: 56,822 rows, 99.9% empty, 26 distinct, range Bosium Strip .. The Ultimate Nightmare of Wizards of the Coast Customer Serv...
      - availability (nvarchar): A list of the card's available printing types.. Values: "arena", "dreamcast", "mtgo", "paper", "shandalar" (confirmed by a person)
        observed: 56,822 rows, 0% empty, 9 distinct, range arena .. shandalar
        values: 'mtgo,paper' (25,459) = Available on Magic Online and paper; 'paper' (21,531) = Paper printing only; 'arena,mtgo,paper' (4,609) = Available on Arena, Magic Online and paper; 'mtgo' (3,697) = Magic Online digital only; 'arena' (999) = MTG Arena digital only; 'arena,paper' (490) = Available on Arena and paper; 'arena,mtgo' (14) = Available on Arena and Magic Online, no paper; 'shandalar' (12) = Shandalar video game platform; 'dreamcast' (10) = Sega Dreamcast video game platform
      - borderColor (nvarchar): border Color; The color of the card border.. Values: "black", "borderless", "gold", "silver", "white" (confirmed by a person)
        observed: 56,822 rows, 0% empty, 5 distinct, range black .. white
        values: 'black' (49,729) = Standard black border; 'white' (5,017) = White border printing; 'gold' (1,244) = Gold border; typically special or championship printing; 'silver' (591) = Silver border; typically joke or unsanctioned printing; 'borderless' (241) = No border; full-bleed artwork frame
      - cardKingdomFoilId (nvarchar): card Kingdom Foil Id. Values: commonsense evidence: cardKingdomFoilId, when paired with cardKingdomId that is not Null, is incredibly powerful. (confirmed by a person)
        observed: 56,822 rows, 49.1% empty, 28,912 distinct, range 110299 .. 73290
      - cardKingdomId (nvarchar): card Kingdom Id. Values: A list of all the colors in the color indicator (confirmed by a person)
        observed: 56,822 rows, 24% empty, 43,200 distinct, range 10000 .. 72285
      - colorIdentity (nvarchar): color Identity; A list of all the colors found in manaCost, colorIndicator, and text (confirmed by a person)
        observed: 56,822 rows, 11% empty, 31 distinct, range B .. W
      - colorIndicator (nvarchar): color Indicator; A list of all the colors in the color indicator (The symbol prefixed to a card's types). (confirmed by a person)
        observed: 56,822 rows, 99.7% empty, 9 distinct, range B .. W
        values: 'R' (41) = Red color indicator (R = red); 'G' (36) = Green color indicator (G = green); 'U' (34) = Blue color indicator (U = blue); 'B' (29) = Black color indicator (B = black); 'W' (14) = White color indicator (W = white); 'G,R' (7) = Green and red color indicator; 'B,R,U' (3) = Black, red and blue color indicator; 'B,G' (2) = Black and green color indicator; 'G,R,W' (1) = Green, red and white color indicator
      - colors (nvarchar): A list of all the colors in manaCost and colorIndicator.. Values: Some cards may not have values, such as cards with "Devoid" in its text. (confirmed by a person)
        observed: 56,822 rows, 22.1% empty, 39 distinct, range B .. W,U
      - convertedManaCost (float): converted Mana Cost; The converted mana cost of the card. Use the manaValue property.. Values: if value is higher, it means that this card cost more converted mana (confirmed by a person)
        observed: 56,822 rows, 0% empty, 19 distinct, range 0 .. 1000000
      - duelDeck (nvarchar): duel Deck; The indicator for which duel deck the card is in. (confirmed by a person)
        observed: 56,822 rows, 97.2% empty, 2 distinct, range a .. b
        values: 'a' (804) = Included in Duel Deck variant a; 'b' (790) = Included in Duel Deck variant b
      - edhrecRank (bigint): rec Rank in edh; The card rank on EDHRec (confirmed by a person)
        observed: 56,822 rows, 8.4% empty, 20,660 distinct, range 1 .. 20900
      - faceConvertedManaCost (float): face Converted Mana Cost; The converted mana cost or mana value for the face for either half or part of the card.. Values: if value is higher, it means that this card cost more converted mana for the face (confirmed by a person)
        observed: 56,822 rows, 98.3% empty, 8 distinct, range 0 .. 7
      - faceName (nvarchar): face Name; The name on the face of the card. (confirmed by a person)
        observed: 56,822 rows, 97.6% empty, 607 distinct, range Aberrant Researcher .. Zof Consumption
      - flavorName (nvarchar): flavor Name; The promotional card name printed above the true card name on special cards that has no game function.. Values: The promotional card name printed above the true card name on special cards that has no game function. (confirmed by a person)
        observed: 56,822 rows, 100% empty, 21 distinct, range Anguirus, Armored Killer .. Spacegodzilla, Void Invader
      - flavorText (nvarchar): flavor Text; The italicized text found below the rules text that has no game function.. Values: The italicized text found below the rules text that has no game function. (confirmed by a person)
        observed: 56,822 rows, 45.8% empty, 17,065 distinct, range " . . . And the third little boar built his house out of roo... .. σÿÿπü¿Θ£ºπüïπéëτöƒπü┐σç║πüòπéîπüƒπééπü«πü½πééΘûóπéÅπéëπüÜπÇü...
      - frameEffects (nvarchar): frame Effects; The visual frame effects.. Values: "colorshifted", "companion", "compasslanddfc", "devoid", "draft", "etched", "extendedart", "fullart", "inverted", "legendary", "lesson", "miracle", "mooneldrazidfc", "nyxtouched", "originpwdfc", "showcase", "snow", "sunmoondfc", "textless", "tombstone", "waxingandwaningmoondfc" (confirmed by a person)
        observed: 56,822 rows, 94.8% empty, 36 distinct, range colorshifted .. tombstone
      - frameVersion (nvarchar): frame Version; The version of the card frame style.. Values: "1993", "1997", "2003", "2015", "future" (confirmed by a person)
        observed: 56,822 rows, 0% empty, 5 distinct, range 1993 .. future
        values: '2015' (25,500) = Modern 2015 card frame design; '2003' (16,462) = Card frame design introduced in 2003; '1997' (9,257) = Card frame design introduced in 1997; '1993' (5,510) = Original 1993 card frame design; 'future' (93) = Future frame design, not yet released
      - hand (nvarchar): The starting maximum hand size total modifier.. Values: A + or - character precedes an integer. commonsense evidence: positive maximum hand size: +1, +2, .... negative maximum hand size: -1, .... neural maximum hand size: 0.... (confirmed by a person)
        observed: 56,822 rows, 99.8% empty, 8 distinct, range 0 .. -4
        values: '0' (45) = No hand size modifier; '1' (29) = Increases hand size by one; '-1' (23) = Decreases hand size by one; '-2' (8) = Decreases hand size by two; '2' (7) = Increases hand size by two; '3' (4) = Increases hand size by three; '-4' (1) = Decreases hand size by four; '-3' (1) = Decreases hand size by three
      - hasAlternativeDeckLimit (bigint): has Alternative Deck Limit; If the card allows a value other than 4 copies in a deck.. Values: 0: disallow 1: allow (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,810) = Standard four-copy deck limit applies; '1' (12) = Has a different deck-building copy limit
      - hasContentWarning (bigint): has Content Warning; If the card marked by Wizards of the Coast (opens new window) for having sensitive content. See this official article (opens new window) for more information.. Values: 0: doesn't have 1: has sensitve content or Wizards of the Coast commonsense evidence: Cards with this property may have missing or degraded properties and values. (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,793) = No content warning; '1' (29) = Content warning for sensitive imagery or text
      - hasFoil (bigint): has Foil; If the card can be found in foil. Values: 0: cannot be found 1: can be found (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '1' (34,618) = Foil version was printed; '0' (22,204) = No foil version printed
      - hasNonFoil (bigint): has Non Foil; If the card can be found in non-foil. Values: 0: cannot be found 1: can be found (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '1' (51,413) = Non-foil version was printed; '0' (5,409) = No non-foil version printed
      - id (bigint): unique id number identifying the cards (confirmed by a person)
        observed: 56,822 rows, 0% empty, 56,822 distinct, range 1 .. 56832
      - isAlternative (bigint): is Alternative; If the card is an alternate variation to an original printing. Values: 0: is not 1: is (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,534) = Not an alternative art version; '1' (288) = Alternative version, such as alternate art
      - isFullArt (bigint): is Full Art; If the card has full artwork.. Values: 0: doesn't have, 1: has full artwork (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,336) = Artwork does not cover full frame; '1' (486) = Artwork covers entire card frame
      - isOnlineOnly (bigint): is Online Only; If the card is only available in online game variations.. Values: 0: is not 1: is (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (52,089) = Has paper printings; '1' (4,733) = Digital-only; no paper printing
      - isOversized (bigint): is Oversized; If the card is oversized.. Values: 0: is not 1: is (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,420) = Standard-size card; '1' (402) = Oversized; not intended for standard play
      - isPromo (bigint): is Promotion; If the card is a promotional printing.. Values: 0: is not 1: is (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (51,234) = Not a promotional printing; '1' (5,588) = Promotional printing
      - isReprint (bigint): is Reprint; If the card has been reprinted.. Values: 0: has not 1: has not been (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '1' (33,657) = Reprint of a previously released card; '0' (23,165) = First printing of this card
      - isReserved (bigint): is Reserved; If the card is on the Magic: The Gathering Reserved List (opens new window). Values: If the card is on the Magic, it will appear in The Gathering Reserved List (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (55,489) = Not on Reserved List; may be reprinted; '1' (1,333) = On Reserved List; never reprinted
      - isStarter (bigint): is Starter; If the card is found in a starter deck such as Planeswalker/Brawl decks.. Values: 0: is not 1: is (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (40,865) = Not in a starter or introductory product; '1' (15,957) = Included in a starter or introductory product
      - isStorySpotlight (bigint): is Story Spotlight; If the card is a Story Spotlight card.. Values: 0: is not 1: is (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,718) = Not a story spotlight card; '1' (104) = Story spotlight card featured in set lore
      - isTextless (bigint): is Text less; If the card does not have a text box.. Values: commonsense evidence: 0: has a text box; 1: doesn't have a text box; (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,707) = Has a rules text box; '1' (115) = No rules text box printed
      - isTimeshifted (bigint): is Time shifted; If the card is time shifted. Values: commonsense evidence: If the card is "timeshifted", a feature of certain sets where a card will have a different frameVersion. (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (56,607) = Not a timeshifted special-release printing; '1' (215) = Printed in timeshifted frame special release
      - keywords (nvarchar): A list of keywords found on the card. (confirmed by a person)
        observed: 56,822 rows, 63.7% empty, 1,157 distinct, range Adamant .. Wither
      - layout (nvarchar): The type of card layout. For a token card, this will be "token" (confirmed by a person)
        observed: 56,822 rows, 0% empty, 15 distinct, range adventure .. vanguard
        values: 'normal' (54,906) = Standard single-face card layout; 'transform' (360) = Double-faced card that transforms between faces; 'modal_dfc' (322) = Modal double-faced card; player chooses face; 'adventure' (228) = Creature with separate adventure spell half; 'split' (221) = Two spell halves on one card; 'planar' (178) = Planechase plane card; 'aftermath' (146) = Two halves; second half cast from graveyard; 'vanguard' (118) = Vanguard avatar card with hand and life modifiers; 'saga' (92) = Saga enchantment with sequential chapter abilities; 'flip' (72) = Card flips to a second face when triggered; 'scheme' (70) = Archenemy scheme card; 'leveler' (47) = Level-up creature with level-based stats; 'host' (28) = Host creature that augment cards attach to; 'meld' (18) = Two cards combine into a third card; 'augment' (16) = Augment card attaches to a host creature
      - leadershipSkills (nvarchar): leadership Skills; A list of formats the card is legal to be a commander in (confirmed by a person)
        observed: 56,822 rows, 93.4% empty, 5 distinct, range {'brawl': False, 'commander': False, 'oathbreaker': True} .. {'brawl': True, 'commander': True, 'oathbreaker': False}
        values: '{''brawl'': False, ''commander'': True, ''oathbreaker'': False}' (2,660) = Can be commander in Commander format only; '{''brawl'': False, ''commander'': False, ''oathbreaker'': True}' (724) = Can be commander in Oathbreaker format only; '{''brawl'': True, ''commander'': True, ''oathbreaker'': False}' (255) = Can be commander in Commander and Brawl; '{''brawl'': True, ''commander'': False, ''oathbreaker'': True}' (66) = Can be commander in Brawl and Oathbreaker; '{''brawl'': False, ''commander'': True, ''oathbreaker'': True}' (45) = Can be commander in Commander and Oathbreaker
      - life (nvarchar): The starting life total modifier. A plus or minus character precedes an integer. (confirmed by a person)
        observed: 56,822 rows, 99.8% empty, 23 distinct, range 0 .. 9
        values: '-2' (14) = Life loss of two points; '-3' (14) = Life loss of three points; '-5' (9) = Life loss of five points; '3' (8) = Life gain of three points; '-4' (8) = Life loss of four points; '4' (8) = Life gain of four points; '5' (7) = Life gain of five points; '2' (7) = Life gain of two points; '1' (6) = Life gain of one point; '0' (6) = No life change; '6' (5) = Life gain of six points; '-1' (5) = Life loss of one point; '7' (4) = Life gain of seven points; '12' (3) = Life gain of twelve points; '9' (3) = Life gain of nine points; '-6' (2) = Life loss of six points; '-8' (2) = Life loss of eight points; '8' (2) = Life gain of eight points; '-7' (1) = Life loss of seven points; '30' (1) = Life gain of thirty points; '18' (1) = Life gain of eighteen points; '15' (1) = Life gain of fifteen points; '10' (1) = Life gain of ten points
      - loyalty (nvarchar): The starting loyalty value of the card.. Values: Used only on cards with "Planeswalker" in its types. empty means unkown (confirmed by a person)
        observed: 56,822 rows, 98.5% empty, 11 distinct, range * .. X
        values: '5' (265) = Starting loyalty of five; '4' (253) = Starting loyalty of four; '3' (205) = Starting loyalty of three; '7' (42) = Starting loyalty of seven; '6' (42) = Starting loyalty of six; '2' (12) = Starting loyalty of two; 'X' (5) = Loyalty set by variable X cost; '0' (2) = Starting loyalty of zero; '*' (2) = Loyalty depends on a game condition; '20' (1) = Starting loyalty of twenty; '1d4+1' (1) = Loyalty set by rolling one four-sided die plus one
      - manaCost (nvarchar): mana Cost; The mana cost of the card wrapped in brackets for each value.. Values: commonsense evidence: manaCost is unconverted mana cost (confirmed by a person)
        observed: 56,822 rows, 12.9% empty, 696 distinct, range {0} .. {X}{Y}{Z}{R}{R}
      - mcmId (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 14.1% empty, 47,971 distinct, range 1 .. 9999
      - mcmMetaId (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 31.5% empty, 20,902 distinct, range 1 .. 9999
      - mtgArenaId (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 89.7% empty, 5,654 distinct, range 13491 .. 9135
      - mtgjsonV4Id (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 0% empty, 56,822 distinct, range 000031ff-f095-52c5-98a1-35bdb5e18a5b .. fffcc2f5-28c7-5ba2-bb78-a4c4d3adc9f9
      - mtgoFoilId (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 57.1% empty, 24,242 distinct, range 10000 .. 9998
      - mtgoId (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 43.4% empty, 31,811 distinct, range 10 .. 9999
      - multiverseId (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 26% empty, 41,871 distinct, range 1 .. 999
      - name (nvarchar): The name of the card.. Values: Cards with multiple faces, like "Split" and "Meld" cards are given a delimiter. (confirmed by a person)
        observed: 56,822 rows, 0% empty, 21,738 distinct, range "Ach! Hans, Run!" .. Zzzyxas's Abyss
      - number (nvarchar): The number of the card (confirmed by a person)
        observed: 56,822 rows, 0% empty, 6,620 distinct, range *112 .. WS8
      - originalReleaseDate (nvarchar): original Release Date. Values: The original release date in ISO 8601(opens new window) format for a promotional card printed outside of a cycle window, such as Secret Lair Drop promotions. (confirmed by a person)
        observed: 56,822 rows, 96.4% empty, 383 distinct, range 1993/11/1 .. 2021/3/5
      - originalText (nvarchar): original Text. Values: The text on the card as originally printed. (confirmed by a person)
        observed: 56,822 rows, 27.5% empty, 27,578 distinct, range "Until end of turn" and "this turn" effects don't end. .. ΓêÆ1: Up to two target creatures you control each get +2/+1 ...
      - originalType (nvarchar): original Type. Values: The type of the card as originally printed. Includes any supertypes and subtypes. (confirmed by a person)
        observed: 56,822 rows, 26% empty, 2,991 distinct, range (none) .. σƒ║µ£¼ σ£ƒσ£░ ΓÇö σ▒▒
      - otherFaceIds (nvarchar): other Face Ids. Values: A list of card UUID's to this card's counterparts, such as transformed or melded faces. (confirmed by a person)
        observed: 56,822 rows, 97.6% empty, 1,361 distinct, range 000a85b2-d96c-5a74-81de-5d0a3a0357b3 .. ff9c45c0-c955-50f0-bfbe-ab4164676c37
      - power (nvarchar): The power of the card.. Values: commonsense evidence: ∞ means infinite power null or * refers to unknown power (confirmed by a person)
        observed: 56,822 rows, 53.9% empty, 28 distinct, range * .. Γê₧
        values: '2' (7,815) = Creature power of two; '1' (5,579) = Creature power of one; '3' (4,414) = Creature power of three; '4' (2,855) = Creature power of four; '5' (1,744) = Creature power of five; '0' (1,442) = Creature power of zero; '6' (1,083) = Creature power of six; '*' (429) = Power depends on a game condition; '7' (384) = Creature power of seven; '8' (190) = Creature power of eight; '10' (77) = Creature power of ten; '9' (73) = Creature power of nine; '12' (26) = Creature power of twelve; '11' (20) = Creature power of eleven; '1+*' (16) = Base power one plus variable amount; '13' (12) = Creature power of thirteen; '15' (10) = Creature power of fifteen; '2+*' (8) = Base power two plus variable amount; '3.5' (4) = Fractional creature power of three and a half; '-1' (4) = Negative power value; '2.5' (3) = Fractional creature power of two and a half; '1.5' (2) = Fractional creature power of one and a half; '?' (2) = Power unknown or undefined; 'Γê₧' (2) = Infinite power; mojibake of the infinity symbol; '99' (1) = Creature power of ninety-nine; '16' (1) = Creature power of sixteen; '0.5' (1) = Fractional creature power of one half; '*┬▓' (1) = Power equals variable squared; mojibake of asterisk-superscript-two
      - printings (nvarchar): A list of set printing codes the card was printed in, formatted in uppercase. (confirmed by a person)
        observed: 56,822 rows, 0% empty, 6,231 distinct, range 10E,2ED,2XM,3ED,4BB,4ED,5ED,6ED,7ED,8ED,9ED,AKH,AKR,ALA,ANA,... .. ZNR
      - promoTypes (nvarchar): promo Types; A list of promotional types for a card.. Values: "arenaleague", "boosterfun", "boxtopper", "brawldeck", "bundle", "buyabox", "convention", "datestamped", "draculaseries", "draftweekend", "duels", "event", "fnm", "gameday", "gateway", "giftbox", "gilded", "godzillaseries", "instore", "intropack", "jpwalker", "judgegift", "league", "mediainsert", "neonink", "openhouse", "planeswalkerstamped", "playerrewards", "playpromo", "premiereshop", "prerelease", "promopack", "release", "setpromo... (confirmed by a person)
        observed: 56,822 rows, 89.2% empty, 64 distinct, range arenaleague .. wizardsplaynetwork
      - purchaseUrls (nvarchar): purchase Urls; Links that navigate to websites where the card can be purchased. (confirmed by a person)
        observed: 56,822 rows, 11.2% empty, 50,451 distinct, range {'cardKingdom': 'https://mtgjson.com/links/000088042e46f4b8'... .. {'tcgplayer': 'https://mtgjson.com/links/fff8c4b4a52dab67'}
      - rarity (nvarchar): The card printing rarity. (confirmed by a person)
        observed: 56,822 rows, 0% empty, 4 distinct, range common .. uncommon
        values: 'common' (20,745) = Most widely printed rarity tier; 'rare' (17,626) = Scarcer tier above uncommon; 'uncommon' (15,251) = Less common than common, more than rare; 'mythic' (3,200) = Highest rarity tier, scarcest printings
      - scryfallId (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 0% empty, 56,144 distinct, range 0000579f-7b35-4ed3-b44c-db2a538066fe .. fffe7b2b-22c3-4e6a-9b1b-c6d7b29b9f86
      - scryfallIllustrationId (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 0% empty, 27,250 distinct, range 000098db-2a02-4926-b0af-d76d12167e2a .. ffff24c5-05b4-48e7-88d9-534efede500f
      - scryfallOracleId (nvarchar): Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 0% empty, 21,769 distinct, range 0004ebd0-dfd6-4276-b4a6-de0003e94237 .. ffff90c3-63c4-4dee-a21d-6b2b113f4f80
      - setCode (nvarchar): Set Code; The set printing code that the card is from. (confirmed by a person)
        observed: 56,822 rows, 0% empty, 536 distinct, range 10E .. ZNR
      - side (nvarchar): The identifier of the card side.. Values: Used on cards with multiple faces on the same card. commonsense evidence: if this value is empty, then it means this card doesn't have multiple faces on the same card. (confirmed by a person)
        observed: 56,822 rows, 97.6% empty, 5 distinct, range a .. e
        values: 'a' (683) = First face of a multi-faced card; 'b' (677) = Second face of a multi-faced card; 'c' (3) = Third face of a multi-faced card; 'e' (2) = Fifth face of a multi-faced card; 'd' (2) = Fourth face of a multi-faced card
      - subtypes (nvarchar): A list of card subtypes found after em-dash. (confirmed by a person)
        observed: 56,822 rows, 39.1% empty, 1,505 distinct, range Abian .. Zubera,Spirit
      - supertypes (nvarchar): super types; A list of card supertypes found before em-dash.. Values: commonsense evidence: list of all types should be the union of subtypes and supertypes (confirmed by a person)
        observed: 56,822 rows, 86.2% empty, 8 distinct, range Basic .. World
        values: 'Legendary' (4,286) = Legendary supertype; legend rule applies; 'Basic' (3,269) = Basic supertype; basic land, unlimited copies allowed; 'Snow' (142) = Snow supertype; relates to snow mana; 'World' (47) = World supertype; only one world enchantment in play; 'Basic,Snow' (35) = Basic and Snow supertypes combined; 'Host' (28) = Host supertype for Planechase host planes; 'Legendary,Snow' (21) = Legendary and Snow supertypes combined; 'Ongoing' (12) = Ongoing supertype for Archenemy ongoing schemes
      - tcgplayerProductId (nvarchar): tcg player ProductId (confirmed by a person)
        observed: 56,822 rows, 11.6% empty, 49,470 distinct, range 100 .. 99958
      - text (nvarchar): The rules text of the card. (confirmed by a person)
        observed: 56,822 rows, 1.7% empty, 20,592 distinct, range "Until end of turn" and "this turn" effects don't end. .. Zurgo Bellstriker can't block creatures with power 2 or grea...
      - toughness (nvarchar): The toughness of the card. (confirmed by a person)
        observed: 56,822 rows, 53.9% empty, 32 distinct, range * .. 99
      - type (nvarchar): The type of the card as visible, including any supertypes and subtypes.. Values: "Artifact", "Card", "Conspiracy", "Creature", "Dragon", "Dungeon", "Eaturecray", "Elemental", "Elite", "Emblem", "Enchantment", "Ever", "Goblin", "Hero", "Instant", "Jaguar", "Knights", "Land", "Phenomenon", "Plane", "Planeswalker", "Scariest", "Scheme", "See", "Sorcery", "Sticker", "Summon", "Token", "Tribal", "Vanguard", "Wolf", "You’ll", "instant" (confirmed by a person)
        observed: 56,822 rows, 0% empty, 2,021 distinct, range Artifact .. World Enchantment
      - types (nvarchar): A list of all card types of the card, including Un‑sets and gameplay variants. (confirmed by a person)
        observed: 56,822 rows, 0% empty, 36 distinct, range Artifact .. Vanguard
      - uuid (nvarchar): The universal unique identifier (v5) generated by MTGJSON. Each entry is unique.. Values: NOT USEFUL (confirmed by a person)
        observed: 56,822 rows, 0% empty, 56,822 distinct, range 00010d56-fe38-5e35-8aed-518019aa36a5 .. fffdd333-3789-5104-a8be-37be199a2cb1
      - variations (nvarchar): A list of identifiers for other printings of the same card that differ in art or frame.
        observed: 56,822 rows, 84.8% empty, 8,256 distinct, range 000e097b-ff5f-5a34-b4fc-a1c76e899e4f .. fffa9242-6444-567c-a45b-da2b45249232
      - watermark (nvarchar): The name of the watermark on the card. (confirmed by a person)
        observed: 56,822 rows, 92.2% empty, 161 distinct, range abzan .. wpn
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
        synonyms: [face mana value, face CMC, side mana cost]
        desc: "The mana value of an individual face of a multi-faced card, calculated from its mana cost."
      - id: edhrecRank
        expr: "MIN(edhrecRank)"
        synonyms: [popularity rank, Commander popularity, EDHREC position]
        desc: "The popularity rank of the card on EDHREC, where a lower number indicates greater popularity in Commander decks."
      - id: convertedManaCost
        expr: "AVG(convertedManaCost)"
        synonyms: [mana value, CMC, total mana cost]
        desc: "The total mana value of the card's mana cost, ignoring X values."
      - id: total_cards
        expr: "COUNT(uuid)"
        synonyms: [catalog size, card count, total printings, number of cards]
        desc: "Count of individual card printing records in the catalog."
      - id: distinct_card_names
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique card names, distinct titles, unique cards]
        desc: "Number of unique official card names in the catalog, counting each name once regardless of printings."
      - id: distinct_oracle_ids
        expr: "COUNT(DISTINCT scryfallOracleId)"
        synonyms: [unique rules texts, distinct card concepts, unique oracle cards]
        desc: "Number of unique card concepts, where each Oracle ID groups printings that share the same rules text."
      - id: distinct_set_codes
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [set count, number of sets, expansions count, product count]
        desc: "Number of distinct expansion sets or products represented in the catalog."
      - id: reprint_cards
        expr: "SUM(CASE WHEN isReprint = 1 THEN 1 ELSE 0 END)"
        synonyms: [reprints, reprinted printings, reissued cards]
        desc: "Number of printings that reproduce a previously released card."
      - id: reprint_rate
        expr: "SUM(CASE WHEN isReprint = 1 THEN 1 ELSE 0 END) * 1.0 / COUNT(uuid)"
        synonyms: [reprint share, percent reprinted, reprint percentage]
        desc: "Share of catalog printings that are reprints of previously released cards."
      - id: reserved_list_cards
        expr: "SUM(isReserved)"
        synonyms: [reserved cards, never reprinted cards, reserved list count]
        desc: "Number of printings on the Reserved List, which will never be reprinted."
      - id: promo_cards
        expr: "SUM(isPromo)"
        synonyms: [promotional cards, promos, promo printings]
        desc: "Number of printings released as promotional items rather than in a standard set."
      - id: digital_only_cards
        expr: "SUM(isOnlineOnly)"
        synonyms: [online only cards, digital cards, no paper printings]
        desc: "Number of printings that exist only in digital game formats with no paper printing."
      - id: starter_product_cards
        expr: "SUM(isStarter)"
        synonyms: [starter cards, intro pack cards, starter deck cards]
        desc: "Number of printings included in a starter or introductory product."
      - id: full_art_cards
        expr: "SUM(isFullArt)"
        synonyms: [full art printings, full bleed art cards]
        desc: "Number of printings where the artwork covers the entire card frame."
      - id: oversized_cards
        expr: "SUM(isOversized)"
        synonyms: [oversized printings, large format cards]
        desc: "Number of oversized promotional or special-product printings not intended for standard play."
      - id: foil_available_cards
        expr: "SUM(hasFoil)"
        synonyms: [foil cards, foil printings, foil count]
        desc: "Number of printings for which a foil version exists."
      - id: legendary_cards
        expr: "SUM(CASE WHEN supertypes LIKE '%Legendary%' THEN 1 ELSE 0 END)"
        synonyms: [legendary count, legend cards, legendary printings]
        desc: "Number of printings carrying the Legendary supertype, alone or combined with Snow."
      - id: commander_eligible_cards
        expr: "SUM(CASE WHEN leadershipSkills LIKE '%''commander'': True%' THEN 1 ELSE 0 END)"
        synonyms: [commander cards, legal commanders, commander-capable cards]
        desc: "Number of printings that can be used as a commander in the Commander format."
      - id: average_converted_mana_cost
        expr: "AVG(convertedManaCost)"
        synonyms: [average mana value, avg CMC, average mana cost]
        desc: "Average total mana value of the card's mana cost, ignoring X values. Includes rare extreme outliers, so median or banded views may be more representative."
      - id: average_edhrec_rank
        expr: "AVG(CAST(edhrecRank AS REAL))"
        synonyms: [average commander popularity rank, avg EDHREC rank]
        desc: "Average EDHREC popularity rank across ranked cards. Lower values indicate greater popularity in Commander decks."
      - id: cards_missing_mana_cost
        expr: "SUM(CASE WHEN manaCost IS NULL THEN 1 ELSE 0 END)"
        synonyms: [no mana cost count, costless cards]
        desc: "Number of printings with no mana cost recorded, typically lands or cards without a cost."
  - table_name: foreign_data
    name: "Localized Card Game Records"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - flavorText (nvarchar): flavor Text; The foreign flavor text of the card. (confirmed by a person)
        observed: 229,186 rows, 44% empty, 111,125 distinct, range " . . . e voc├¬ tamb├⌐m precisa solicitar uma licen├ºa, pree... .. Ω░üΩ░ü∞¥ÿ ∞ïáδ╣ä∞ä¥∞¥Ç ∞░¿∞¢É∞¥ÿ δºêδéÿδÑ╝ δÆñφïÇ∞û┤ Ω╕░Ω┤┤φ...
      - id (bigint): unique id number identifying this row of data (confirmed by a person)
        observed: 229,186 rows, 0% empty, 229,186 distinct, range 1 .. 229205
      - language (nvarchar): The foreign language of card. (confirmed by a person)
        observed: 229,186 rows, 0% empty, 16 distinct, range Ancient Greek .. Spanish
        values: 'Japanese' (31,226) = Card text and name printed in Japanese.; 'French' (29,301) = Card text and name printed in French.; 'German' (28,891) = Card text and name printed in German.; 'Italian' (28,698) = Card text and name printed in Italian.; 'Spanish' (28,639) = Card text and name printed in Spanish.; 'Portuguese (Brazil)' (25,641) = Card text and name printed in Brazilian Portuguese.; 'Chinese Simplified' (20,106) = Card text and name printed in Simplified Chinese characters.; 'Russian' (15,878) = Card text and name printed in Russian.; 'Chinese Traditional' (11,106) = Card text and name printed in Traditional Chinese characters.; 'Korean' (9,692) = Card text and name printed in Korean.; 'Phyrexian' (3) = Card text in the fictional Phyrexian constructed language.; 'Sanskrit' (1) = Card text and name printed in Sanskrit.; 'Latin' (1) = Card text and name printed in Latin.; 'Hebrew' (1) = Card text and name printed in Hebrew.; 'Arabic' (1) = Card text and name printed in Arabic.; 'Ancient Greek' (1) = Card text and name printed in Ancient Greek.
      - multiverseid (bigint): The foreign multiverse identifier of the card. (confirmed by a person)
        observed: 229,186 rows, 16.8% empty, 188,464 distinct, range 73246 .. 507640
      - name (nvarchar): The foreign name of the card. (confirmed by a person)
        observed: 229,186 rows, 0% empty, 159,731 distinct, range |Ceghm. .. Ω░üΩ┤æ∞¥ä δ╣ä∞╢öδèö δºêΩ╖Ç
      - text (nvarchar): The foreign text ruling of the card. (confirmed by a person)
        observed: 229,186 rows, 16% empty, 161,099 distinct, range - .. Ω░üΩ┤æ∞¥ä δ╣ä∞╢öδèö δºêΩ╖ÇΩ░Ç ∞ú╜∞¥ä δòî, ∞¢Éφòÿδèö δ¬⌐φæ£δÑ...
      - type (nvarchar): The foreign type of the card. Includes any supertypes and subtypes. (confirmed by a person)
        observed: 229,186 rows, 14.1% empty, 16,508 distinct, range (none) .. Ω╕░δ│╕ δîÇ∞ºÇ ΓÇö δôñ
      - uuid (nvarchar): A universally unique identifier assigned to each card record.
        observed: 229,186 rows, 0% empty, 34,056 distinct, range 0001e0d0-2dcd-5640-aadc-a84765cf5fc9 .. fffb659e-b3fa-5cd8-9423-fe5ac74248b5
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
      - id: total_card_printings
        expr: "COUNT(*)"
        synonyms: [printing count, localized card count, total rows, number of printings]
        desc: "Count of all card printing records in the foreign_data table, one row per localized printing."
      - id: distinct_card_uuids
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique cards, distinct card count, unique card identifiers]
        desc: "Count of unique card identifiers (uuid). Each uuid groups the printings of the same underlying card across languages."
      - id: distinct_multiverse_ids
        expr: "COUNT(DISTINCT multiverseid)"
        synonyms: [unique multiverse ids, gatherer id count, distinct gatherer printings]
        desc: "Count of unique Gatherer multiverse identifiers. NULL values are excluded automatically."
      - id: distinct_card_names
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique card names, distinct names]
        desc: "Count of unique printed card names across all languages."
      - id: distinct_languages
        expr: "COUNT(DISTINCT language)"
        synonyms: [language count, number of languages, languages covered]
        desc: "Count of distinct printing languages present in the data."
      - id: average_printings_per_card
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT uuid), 0)"
        synonyms: [printings per card, localization depth, average editions per card]
        desc: "Average number of localized printings per unique card uuid. Computed as total printing rows divided by distinct uuids."
      - id: rows_missing_type
        expr: "SUM(CASE WHEN type IS NULL OR LTRIM(RTRIM(type)) = '' THEN 1 ELSE 0 END)"
        synonyms: [missing type count, blank type lines, type gaps]
        desc: "Count of printings where the type line is NULL or blank after trimming spaces."
      - id: type_completeness_pct
        expr: "100.0 * COUNT(NULLIF(LTRIM(RTRIM(type)), '')) / COUNT(*)"
        synonyms: [type coverage, type fill rate, type populated rate]
        desc: "Percentage of printings that have a non-blank type line."
      - id: rules_text_coverage_pct
        expr: "100.0 * COUNT(NULLIF(LTRIM(RTRIM(text)), '')) / COUNT(*)"
        synonyms: [text completeness, rules text fill rate, oracle text coverage]
        desc: "Percentage of printings with a non-blank rules text value."
      - id: flavor_text_coverage_pct
        expr: "100.0 * COUNT(NULLIF(LTRIM(RTRIM(flavorText)), '')) / COUNT(*)"
        synonyms: [flavor text completeness, flavour text coverage, narrative text coverage]
        desc: "Percentage of printings with a non-blank flavor text value. Reflects the 44% empty rate observed in the source."
      - id: multiverse_id_coverage_pct
        expr: "100.0 * COUNT(multiverseid) / COUNT(*)"
        synonyms: [gatherer id coverage, multiverse linkage rate]
        desc: "Percentage of printings that carry a Gatherer multiverse identifier."
      - id: cjk_printings
        expr: "SUM(CASE WHEN language IN ('Japanese', 'Chinese Simplified', 'Chinese Traditional', 'Korean') THEN 1 ELSE 0 END)"
        synonyms: [east asian printings, asian language printings, cjk editions]
        desc: "Count of printings in Japanese, Chinese Simplified, Chinese Traditional, or Korean."
      - id: european_language_printings
        expr: "SUM(CASE WHEN language IN ('French', 'German', 'Italian', 'Spanish', 'Portuguese (Brazil)', 'Latin') THEN 1 ELSE 0 END)"
        synonyms: [western european printings, latin script printings, romance and germanic printings]
        desc: "Count of printings in French, German, Italian, Spanish, Portuguese (Brazil), or Latin."
  - table_name: legalities
    name: "Card Format Legality Status"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - format (nvarchar): format of play. Values: each value refers to different rules to play (confirmed by a person)
        observed: 427,907 rows, 0% empty, 15 distinct, range brawl .. vintage
        values: 'vintage' (55,576) = Vintage: cube-like format allowing most cards, with restricted list.; 'legacy' (55,576) = Legacy: broad constructed format with nearly all cards legal.; 'commander' (55,576) = Commander: 100-card singleton multiplayer format led by a legendary creature.; 'duel' (55,544) = Duel Commander: two-player singleton format using Commander rules.; 'modern' (40,774) = Modern: constructed format using cards from 2003 onward.; 'penny' (38,159) = Penny Dreadful: constructed format limited to cards costing under one dollar.; 'pauper' (22,784) = Pauper: constructed format limited to cards printed at common rarity.; 'pioneer' (22,346) = Pioneer: constructed format using cards from 2012 onward.; 'premodern' (20,721) = Premodern: constructed format using cards from roughly 1995 to 2003.; 'historic' (16,568) = Historic: MTG Arena constructed format using Arena-available cards.; 'gladiator' (16,568) = Gladiator: MTG Arena singleton 100-card format with Arena cards.; 'brawl' (7,698) = Brawl: MTG Arena singleton 60-card format led by a legendary.; 'future' (7,698) = Future: MTG Arena format previewing upcoming sets' cards.; 'standard' (7,698) = Standard: constructed format using only the most recent sets.; 'oldschool' (4,621) = Old School: constructed format emulating 1993–1994 card pool and rules.
      - id (bigint): unique id identifying this legality (confirmed by a person)
        observed: 427,907 rows, 0% empty, 427,907 distinct, range 1 .. 427907
      - status (nvarchar): Values: • legal • banned • restricted (confirmed by a person)
        observed: 427,907 rows, 0% empty, 3 distinct, range Banned .. Restricted
        values: 'Legal' (424,958) = Card may be played in this format without restriction.; 'Banned' (2,313) = Card may not be played in this format.; 'Restricted' (636) = Card may be played only as a single copy per deck.
      - uuid (nvarchar): A universally unique identifier assigned to a record to distinguish it across systems.
        observed: 427,907 rows, 0% empty, 55,608 distinct, range 00010d56-fe38-5e35-8aed-518019aa36a5 .. fffdd333-3789-5104-a8be-37be199a2cb1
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
      - date (nvarchar): date (confirmed by a person)
        observed: 87,769 rows, 0% empty, 109 distinct, range 2004-10-04 .. 2021-02-05, format YYYY-MM-DD
      - id (bigint): unique id identifying this ruling (confirmed by a person)
        observed: 87,769 rows, 0% empty, 87,769 distinct, range 1 .. 87769
      - text (nvarchar): description about this ruling (confirmed by a person)
        observed: 87,769 rows, 0% empty, 19,590 distinct, range ---------- The following rulings focus on the phasing keywor... .. ΓÇ£YouΓÇ¥ refers to the controller of Curiosity, which may b...
      - uuid (nvarchar): A universally unique identifier, stored as text, used to distinguish this record across systems.
        observed: 87,769 rows, 0% empty, 26,141 distinct, range 00010d56-fe38-5e35-8aed-518019aa36a5 .. fffbc95a-c4d1-56aa-8653-8a7c71fe19ce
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
      - id: total_rulings
        expr: "COUNT(id)"
        synonyms: [ruling count, number of clarifications, total clarifications, rules entries]
        desc: "Count of ruling records in the table."
      - id: distinct_cards
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique cards, cards with rulings, card count, distinct card uuids]
        desc: "Count of unique uuid values, treated as the number of distinct cards with at least one ruling."
      - id: avg_rulings_per_card
        expr: "CAST(COUNT(id) AS REAL) / NULLIF(COUNT(DISTINCT uuid), 0)"
        synonyms: [rulings per card, clarification density, average clarifications per card, ruling depth]
        desc: "Average number of ruling records per distinct card uuid."
      - id: distinct_ruling_dates
        expr: "COUNT(DISTINCT date)"
        synonyms: [unique ruling dates, publication days, active ruling days]
        desc: "Count of unique ruling date values."
      - id: distinct_ruling_texts
        expr: "COUNT(DISTINCT text)"
        synonyms: [unique ruling texts, unique clarification texts, distinct rulings content]
        desc: "Count of unique ruling text values."
      - id: earliest_ruling_date
        expr: "MIN(DATE(date))"
        synonyms: [first ruling date, oldest ruling, start date of rulings]
        desc: "Earliest ruling date, converted from text to a date value."
      - id: latest_ruling_date
        expr: "MAX(DATE(date))"
        synonyms: [most recent ruling, last ruling date, newest ruling date]
        desc: "Most recent ruling date, converted from text to a date value."
      - id: avg_ruling_text_length
        expr: "AVG(CAST(LENGTH(CAST(text AS TEXT)) AS REAL))"
        synonyms: [average text length, average ruling length, avg clarification length]
        desc: "Average character length of ruling text."
  - table_name: set_translations
    name: "Card Set Translations by Language"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - id (bigint): unique id identifying this set (confirmed by a person)
        observed: 1,210 rows, 0% empty, 1,210 distinct, range 1 .. 1210
      - language (nvarchar): language of this card set (confirmed by a person)
        observed: 1,210 rows, 0% empty, 10 distinct, range Chinese Simplified .. Spanish
        values: 'Spanish' (121) = Spanish-language translation of the card set record; 'Russian' (121) = Russian-language translation of the card set record; 'Portuguese (Brazil)' (121) = Brazilian Portuguese translation of the card set record; 'Korean' (121) = Korean-language translation of the card set record; 'Japanese' (121) = Japanese-language translation of the card set record; 'Italian' (121) = Italian-language translation of the card set record; 'German' (121) = German-language translation of the card set record; 'French' (121) = French-language translation of the card set record; 'Chinese Traditional' (121) = Chinese translation using traditional characters; 'Chinese Simplified' (121) = Chinese translation using simplified characters
      - setCode (nvarchar): set code; the set code for this set (confirmed by a person)
        observed: 1,210 rows, 0% empty, 121 distinct, range 10E .. WTH
      - translation (nvarchar): translation of this card set (confirmed by a person)
        observed: 1,210 rows, 19.1% empty, 504 distinct, range ├äther-Rebellion .. Ω░êδô▒
    joins:
      - target_table: cards
        condition: "LEFT JOIN cards ON set_translations.setCode = cards.setCode"
        cardinality: many_to_one
      - target_table: sets
        condition: "LEFT JOIN sets ON set_translations.setCode = sets.code"
        cardinality: many_to_one
    measures:
      - id: total_translation_rows
        expr: "COUNT(*)"
        synonyms: [translation count, total translations, row count]
        desc: "Count of all translation records, one per set and language combination."
      - id: non_empty_translation_count
        expr: "COUNT(NULLIF(LTRIM(RTRIM(translation)), ''))"
        synonyms: [translated names, filled translations, completed translations]
        desc: "Count of translation records that contain a non-blank localized name."
      - id: empty_translation_count
        expr: "SUM(CASE WHEN translation IS NULL OR LTRIM(RTRIM(translation)) = '' THEN 1 ELSE 0 END)"
        synonyms: [missing translations, untranslated rows, translation gaps]
        desc: "Count of translation records where the localized name is null or blank, meaning the translation is missing."
      - id: translation_fill_rate
        expr: "CAST(COUNT(NULLIF(LTRIM(RTRIM(translation)), '')) AS REAL(18, 4)) / NULLIF(COUNT(*), 0)"
        synonyms: [translation completeness, translation rate, row-level localization coverage]
        desc: "Share of translation records that have a non-blank localized name. Computed over the rows in the current grouping."
      - id: distinct_set_count
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [set count, number of sets, distinct sets]
        desc: "Number of distinct set codes present in the translation data."
      - id: distinct_language_count
        expr: "COUNT(DISTINCT language)"
        synonyms: [language count, number of languages, locale count]
        desc: "Number of distinct languages or locales with translation records."
      - id: distinct_translated_name_count
        expr: "COUNT(DISTINCT NULLIF(LTRIM(RTRIM(translation)), ''))"
        synonyms: [unique translations, distinct localized names, unique names]
        desc: "Number of unique non-blank localized names. Repeated names across sets or languages count once."
      - id: translated_set_count
        expr: "COUNT(DISTINCT CASE WHEN LTRIM(RTRIM(translation)) <> '' THEN setCode END)"
        synonyms: [sets translated, localized set count, sets with translations]
        desc: "Number of distinct sets that have at least one non-blank translation in the current grouping. When grouped by language, this counts sets translated into that language."
      - id: set_language_coverage_pct
        expr: "CAST(COUNT(DISTINCT CASE WHEN LTRIM(RTRIM(translation)) <> '' THEN setCode END) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT setCode), 0)"
        synonyms: [localization coverage, translation coverage, catalog translation percentage, set coverage rate]
        desc: "Share of distinct sets that have a non-blank translation in the current grouping. When grouped by language, this gives localization coverage for each language."
      - id: translations_per_set
        expr: "CAST(COUNT(*) AS REAL(18, 4)) / NULLIF(COUNT(DISTINCT setCode), 0)"
        synonyms: [average languages per set, translation depth, languages per set]
        desc: "Average number of translation records per distinct set. The full catalog has 10 languages per set."
  - table_name: sets
    name: "Card Game Set Catalog"
    type: Physical Table
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - baseSetSize (bigint): base Set Size; The number of cards in the set. (confirmed by a person)
        observed: 551 rows, 0% empty, 166 distinct, range 0 .. 1694
      - block (nvarchar): The block name the set was in. (confirmed by a person)
        observed: 551 rows, 50.6% empty, 33 distinct, range Alara .. Zendikar
      - booster (nvarchar): A breakdown of possibilities and weights of cards in a booster pack. (confirmed by a person)
        observed: 551 rows, 75% empty, 85 distinct, range {'arena': {'boosters': [{'contents': {'basicOrCommonLand': 1... .. {'default': {'boosters': [{'contents': {'pcCommon': 8, 'pcCs...
      - code (nvarchar): The set code for the set. (confirmed by a person)
        observed: 551 rows, 0% empty, 551 distinct, range 10E .. ZNR
      - id (bigint): unique id identifying this set (confirmed by a person)
        observed: 551 rows, 0% empty, 551 distinct, range 1 .. 551
      - isFoilOnly (bigint): is Foil Only; If the set is only available in foil. (confirmed by a person)
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (384) = Set does not contain only foil card variants; '1' (167) = Set contains only foil card variants
      - isForeignOnly (bigint): is Foreign Only; If the set is available only outside the United States of America. (confirmed by a person)
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (535) = Set is not released exclusively in foreign-language editions; '1' (16) = Set is released exclusively in foreign-language editions
      - isNonFoilOnly (bigint): is Non Foil Only; If the set is only available in non-foil. (confirmed by a person)
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (445) = Set includes foil card variants, not only non-foil; '1' (106) = Set contains only non-foil card variants
      - isOnlineOnly (bigint): is Online Only; If the set is only available in online game variations. (confirmed by a person)
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (525) = Set is available in physical formats, not exclusively online; '1' (26) = Set is available exclusively in digital or online formats
      - isPartialPreview (bigint): is Partial Preview; If the set is still in preview (spoiled). Preview sets do not have complete data. (confirmed by a person)
        observed: 551 rows, 0% empty, 2 distinct, range 0 .. 1
        values: '0' (550) = Set is fully revealed, not partially previewed; '1' (1) = Set is only partially previewed and not fully revealed
      - keyruneCode (nvarchar): keyrune Code; The matching Keyrune code for set image icons. (confirmed by a person)
        observed: 551 rows, 0% empty, 249 distinct, range 10E .. ZNR
      - mcmId (bigint): magic card market id; The Magic Card Marketset identifier. (confirmed by a person)
        observed: 551 rows, 63.5% empty, 201 distinct, range 4 .. 3660
      - mcmIdExtras (bigint): magic card market ID Extras; The split Magic Card Market set identifier if a set is printed in two sets. This identifier represents the second set's identifier. (confirmed by a person)
        observed: 551 rows, 98.2% empty, 10 distinct, range 2371 .. 3680
      - mcmName (nvarchar): magic card market name (confirmed by a person)
        observed: 551 rows, 63.5% empty, 201 distinct, range Aether Revolt .. Zendikar Rising Expeditions
      - mtgoCode (nvarchar): magic the gathering online code; The set code for the set as it appears on Magic: The Gathering Online. Values: commonsense evidence: if the value is null or empty, then it doesn't appear on Magic: The Gathering Online (confirmed by a person)
        observed: 551 rows, 71% empty, 160 distinct, range 10E .. ZNR
      - name (nvarchar): The name of the set. (confirmed by a person)
        observed: 551 rows, 0% empty, 551 distinct, range 15th Anniversary Cards .. Zendikar Rising Substitute Cards
      - parentCode (nvarchar): parent Code; The parent set code for set variations like promotions, guild kits, etc. (confirmed by a person)
        observed: 551 rows, 72.1% empty, 117 distinct, range 10E .. ZNR
      - releaseDate (nvarchar): release Date; The release date in ISO 8601 format for the set. (confirmed by a person)
        observed: 551 rows, 0% empty, 342 distinct, range 1993-08-05 .. 2021-03-19, format YYYY-MM-DD
      - tcgplayerGroupId (bigint): tcg player Group Id; The group identifier of the set on TCGplayer (confirmed by a person)
        observed: 551 rows, 52.8% empty, 238 distinct, range 1 .. 2778
      - totalSetSize (bigint): total Set Size; The total number of cards in the set, including promotional and related supplemental products but excluding Alchemy modifications - however those cards are included in the set itself. (confirmed by a person)
        observed: 551 rows, 0% empty, 181 distinct, range 0 .. 1694
      - type (nvarchar): The expansion type of the set.. Values: "alchemy", "archenemy", "arsenal", "box", "commander", "core", "draft_innovation", "duel_deck", "expansion", "from_the_vault", "funny", "masterpiece", "masters", "memorabilia", "planechase", "premium_deck", "promo", "spellbook", "starter", "token", "treasure_chest", "vanguard" (confirmed by a person)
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
        synonyms: [total card count, total cards, full set size]
        desc: "The total number of cards in the set, including base cards, extras, and tokens."
      - id: baseSetSize
        expr: "SUM(baseSetSize)"
        synonyms: [base card count, main set size, core card count]
        desc: "The number of cards in the main set, excluding extras, tokens, and bonus cards."
      - id: total_sets
        expr: "COUNT(*)"
        synonyms: [set count, number of sets, catalog size]
        desc: "Count of card game set records in the catalog."
      - id: distinct_set_types
        expr: "COUNT(DISTINCT type)"
        synonyms: [number of set types, release category count]
        desc: "Count of distinct release categories used in the catalog."
      - id: distinct_blocks
        expr: "COUNT(DISTINCT block)"
        synonyms: [block count, number of blocks, grouping count]
        desc: "Count of distinct set blocks or groupings, excluding nulls."
      - id: total_cards_in_sets
        expr: "SUM(totalSetSize)"
        synonyms: [total card count, catalog card volume, total set size]
        desc: "Sum of total set size across all sets, including base cards, extras, and tokens."
      - id: avg_total_set_size
        expr: "AVG(CAST(totalSetSize AS REAL))"
        synonyms: [average set size, mean cards per set, avg cards per set]
        desc: "Average number of cards per set including extras and tokens."
      - id: max_total_set_size
        expr: "MAX(totalSetSize)"
        synonyms: [largest set, max cards in a set]
        desc: "Maximum total number of cards in any single set."
      - id: total_base_set_cards
        expr: "SUM(baseSetSize)"
        synonyms: [base card count, main set cards]
        desc: "Sum of main-set card counts, excluding extras, tokens, and bonus cards."
      - id: avg_base_set_size
        expr: "AVG(CAST(baseSetSize AS REAL))"
        synonyms: [average base cards per set, mean base set size]
        desc: "Average number of main-set cards per set, excluding extras, tokens, and bonus cards."
      - id: extras_and_token_cards
        expr: "SUM(totalSetSize - baseSetSize)"
        synonyms: [bonus card count, token and extra cards, non-base cards]
        desc: "Total cards beyond the main set across all sets, calculated as total set size minus base set size."
      - id: promo_set_count
        expr: "COUNT(CASE WHEN type = 'promo' THEN 1 END)"
        synonyms: [promotional sets, promo releases]
        desc: "Number of sets classified as promotional."
      - id: expansion_set_count
        expr: "COUNT(CASE WHEN type = 'expansion' THEN 1 END)"
        synonyms: [expansions, main expansion count]
        desc: "Number of main expansion sets that add new cards to the game."
      - id: core_set_count
        expr: "COUNT(CASE WHEN type = 'core' THEN 1 END)"
        synonyms: [core releases, foundational sets]
        desc: "Number of foundational core sets for new and returning players."
      - id: online_only_set_count
        expr: "SUM(isOnlineOnly)"
        synonyms: [digital only sets, online exclusive sets]
        desc: "Number of sets available exclusively in digital or online formats."
      - id: online_only_share
        expr: "SUM(isOnlineOnly) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [digital share, percent online only, online only rate]
        desc: "Proportion of sets that are available exclusively online."
      - id: foil_only_set_count
        expr: "SUM(isFoilOnly)"
        synonyms: [foil exclusive sets]
        desc: "Number of sets that contain only foil card variants."
      - id: non_foil_only_set_count
        expr: "SUM(isNonFoilOnly)"
        synonyms: [non foil exclusive sets, standard finish only sets]
        desc: "Number of sets that contain only non-foil card variants."
      - id: foreign_only_set_count
        expr: "SUM(isForeignOnly)"
        synonyms: [foreign language exclusive sets]
        desc: "Number of sets released only in foreign-language editions."
      - id: partial_preview_set_count
        expr: "SUM(isPartialPreview)"
        synonyms: [partially previewed sets, incomplete preview count]
        desc: "Number of sets that were only partially previewed before official release."
      - id: linked_parent_set_count
        expr: "COUNT(parentCode)"
        synonyms: [child set count, sets with parent]
        desc: "Number of sets linked to a parent set, such as promo or token sets tied to a main set."
      - id: tcgplayer_mapped_set_count
        expr: "COUNT(tcgplayerGroupId)"
        synonyms: [sets with TCGplayer ID, TCGplayer coverage]
        desc: "Number of sets mapped to a TCGplayer group."
      - id: cardmarket_mapped_set_count
        expr: "COUNT(mcmId)"
        synonyms: [sets with Cardmarket ID, MKM coverage]
        desc: "Number of sets mapped to a Cardmarket listing."
      - id: booster_configured_set_count
        expr: "COUNT(booster)"
        synonyms: [sets with booster config, booster documented sets]
        desc: "Number of sets with a documented booster pack configuration."
      - id: earliest_release_date
        expr: "MIN(DATE(releaseDate))"
        synonyms: [first release, catalog start date]
        desc: "Earliest official release date across all sets."
      - id: latest_release_date
        expr: "MAX(DATE(releaseDate))"
        synonyms: [most recent release, catalog end date]
        desc: "Most recent official release date across all sets."
      - id: release_span_years
        expr: "CAST((JULIANDAY(MAX(DATE(releaseDate))) - JULIANDAY(MIN(DATE(releaseDate)))) / 365.0 AS INTEGER)"
        synonyms: [catalog age in years, years covered]
        desc: "Number of calendar years between the earliest and latest set release dates."
