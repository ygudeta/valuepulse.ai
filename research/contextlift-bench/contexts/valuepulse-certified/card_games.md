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
      - variations (nvarchar): A list of identifiers for other printings of the same card that differ in artwork or treatment.
        observed: 56,822 rows, 84.8% empty, 8,256 distinct, range 000e097b-ff5f-5a34-b4fc-a1c76e899e4f .. fffa9242-6444-567c-a45b-da2b45249232
      - watermark (nvarchar): The name of the watermark on the card. (confirmed by a person)
        observed: 56,822 rows, 92.2% empty, 161 distinct, range abzan .. wpn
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
      - id: rarity_tier
        type: derived
        logic: "rarity"
        synonyms: [rarity, card rarity, print rarity]
        role: SliceKey
      - id: set_code
        type: derived
        logic: "setCode"
        synonyms: [set, expansion, set abbreviation, release code]
        role: SliceKey
      - id: layout_type
        type: derived
        logic: "layout"
        synonyms: [card layout, layout, card structure]
        role: SliceKey
      - id: face_structure_group
        type: derived
        logic: "CASE WHEN layout = 'normal' THEN 'Single-Faced' ELSE 'Multi-Faced or Special Layout' END"
        synonyms: [single vs multi-faced, face type, layout group]
        role: SliceKey
      - id: frame_era
        type: derived
        logic: "CASE frameVersion WHEN '1993' THEN 'Original 1993 Frame' WHEN '1997' THEN '1997 Frame' WHEN '2003' THEN '2003 Frame' WHEN '2015' THEN 'Modern 2015 Frame' WHEN 'future' THEN 'Future Frame' ELSE 'Unknown' END"
        synonyms: [frame version, card frame, frame design]
        role: SliceKey
      - id: release_year
        type: derived
        logic: "CASE WHEN originalReleaseDate IS NULL OR originalReleaseDate = '' THEN 'Unknown' ELSE LEFT(CAST(originalReleaseDate AS TEXT), 4) END"
        synonyms: [original release year, first release year, release year]
        role: SliceKey
      - id: release_era
        type: derived
        logic: "CASE WHEN originalReleaseDate IS NULL OR originalReleaseDate = '' THEN 'Unknown' WHEN CAST(LEFT(CAST(originalReleaseDate AS TEXT), 4) AS INTEGER) < 2000 THEN '1990s' WHEN CAST(LEFT(CAST(originalReleaseDate AS TEXT), 4) AS INTEGER) < 2010 THEN '2000s' WHEN CAST(LEFT(CAST(originalReleaseDate AS TEXT), 4) AS INTEGER) < 2020 THEN '2010s' ELSE '2020s' END"
        synonyms: [release decade, era, release period]
        role: SliceKey
      - id: card_type_group
        type: derived
        logic: "CASE WHEN types LIKE '%Creature%' THEN 'Creature' WHEN types LIKE '%Instant%' OR types LIKE '%Sorcery%' THEN 'Instant or Sorcery' WHEN types LIKE '%Land%' THEN 'Land' ELSE 'Other' END"
        synonyms: [card category, type group, card kind]
        role: SliceKey
      - id: legendary_status
        type: derived
        logic: "CASE WHEN supertypes LIKE '%Legendary%' THEN 'Legendary' ELSE 'Non-Legendary' END"
        synonyms: [legendary flag, legend status, is legendary]
        role: SliceKey
      - id: mana_value_band
        type: derived
        logic: "CASE WHEN convertedManaCost IS NULL THEN 'Unknown' WHEN convertedManaCost <= 2 THEN '0 to 2' WHEN convertedManaCost <= 4 THEN '3 to 4' WHEN convertedManaCost <= 6 THEN '5 to 6' ELSE '7 or more' END"
        synonyms: [mana value band, CMC band, mana cost range, cost bracket]
        role: SliceKey
      - id: color_identity_group
        type: derived
        logic: "CASE WHEN colorIdentity IS NULL OR colorIdentity = '' THEN 'Colorless' WHEN colorIdentity LIKE '%,%' THEN 'Multicolor' ELSE 'Mono-Color' END"
        synonyms: [color group, color count, color category, monocolor vs multicolor]
        role: SliceKey
      - id: commander_format_eligibility
        type: derived
        logic: "CASE WHEN leadershipSkills IS NULL OR leadershipSkills = '' THEN 'Not Eligible' WHEN leadershipSkills LIKE '%''commander'': True%' AND leadershipSkills LIKE '%''brawl'': True%' THEN 'Commander and Brawl' WHEN leadershipSkills LIKE '%''commander'': True%' AND leadershipSkills LIKE '%''oathbreaker'': True%' THEN 'Commander and Oathbreaker' WHEN leadershipSkills LIKE '%''commander'': True%' THEN 'Commander Only' WHEN leadershipSkills LIKE '%''oathbreaker'': True%' THEN 'Oathbreaker Only' ELSE 'Not Eligible' END"
        synonyms: [commander eligibility, commander legality, leadership format, commander format]
        role: SliceKey
      - id: availability_platform
        type: derived
        logic: "availability"
        synonyms: [platform, availability, game platform, format availability]
        role: SliceKey
      - id: border_color
        type: derived
        logic: "borderColor"
        synonyms: [border, frame border, border style]
        role: SliceKey
      - id: promo_status
        type: derived
        logic: "CASE WHEN isPromo = 1 THEN 'Promo' ELSE 'Non-Promo' END"
        synonyms: [is promo, promotional flag, promo printing]
        role: SliceKey
      - id: reserved_list_status
        type: derived
        logic: "CASE WHEN isReserved = 1 THEN 'Reserved List' ELSE 'Not Reserved' END"
        synonyms: [reserved flag, reserved status, never reprinted]
        role: SliceKey
      - id: paper_digital_status
        type: derived
        logic: "CASE WHEN isOnlineOnly = 1 THEN 'Digital Only' ELSE 'Has Paper Printing' END"
        synonyms: [digital only, paper status, online only flag]
        role: SliceKey
      - id: reprint_status
        type: derived
        logic: "CASE WHEN isReprint = 1 THEN 'Reprint' ELSE 'First Printing' END"
        synonyms: [reprint flag, first print vs reprint, original or reprint]
        role: SliceKey
      - id: keyword_presence
        type: derived
        logic: "CASE WHEN keywords IS NULL OR keywords = '' THEN 'No Keywords' ELSE 'Has Keywords' END"
        synonyms: [has keywords, keyword ability flag, keyword abilities]
        role: SliceKey
      - id: multi_faced_side
        type: derived
        logic: "CASE WHEN side IS NULL OR side = '' THEN 'Single Face or Not Specified' WHEN side = 'a' THEN 'Face A' WHEN side = 'b' THEN 'Face B' WHEN side = 'c' THEN 'Face C' WHEN side = 'd' THEN 'Face D' WHEN side = 'e' THEN 'Face E' ELSE 'Unknown' END"
        synonyms: [face, card side, face label]
        role: SliceKey
    measures:
      - id: faceConvertedManaCost
        expr: "SUM(faceConvertedManaCost)"
        synonyms: [face mana value, face CMC, face mana cost total]
        desc: "The total mana value of the cost for a specific face of a multi-faced card."
      - id: convertedManaCost
        expr: "SUM(convertedManaCost)"
        synonyms: [mana value, CMC, total mana cost]
        desc: "The total mana value of the card's mana cost, ignoring X values."
      - id: card_printing_count
        expr: "COUNT(*)"
        synonyms: [printing count, total cards, catalog size, number of card records]
        desc: "Total number of card printing records in the catalog, one row per uuid."
      - id: unique_card_concept_count
        expr: "COUNT(DISTINCT scryfallOracleId)"
        synonyms: [distinct oracle cards, unique cards, card concepts, distinct card designs]
        desc: "Number of distinct card concepts, counting all printings that share the same rules text via scryfallOracleId."
      - id: distinct_card_name_count
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique card names, distinct names, named cards]
        desc: "Number of distinct official card names in the catalog."
      - id: distinct_set_count
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [set count, number of sets, expansion count, release count]
        desc: "Number of distinct set codes (sets or expansions) represented in the catalog."
      - id: reprint_count
        expr: "SUM(isReprint)"
        synonyms: [reprints, reprinted cards, repeat printings]
        desc: "Number of card printings flagged as reprints of a previously released card."
      - id: reprint_rate
        expr: "CAST(SUM(isReprint) AS REAL) / NULLIF(COUNT(*), 0)"
        synonyms: [reprint share, percent reprints, reprint ratio]
        desc: "Share of card printings that are reprints of a previously released card."
      - id: reserved_list_count
        expr: "SUM(isReserved)"
        synonyms: [reserved cards, never reprinted cards, reserved list items]
        desc: "Number of card printings on the Reserved List, which will never be reprinted."
      - id: promo_printing_count
        expr: "SUM(isPromo)"
        synonyms: [promo cards, promotional printings, promos]
        desc: "Number of card printings flagged as promotional."
      - id: digital_only_count
        expr: "SUM(isOnlineOnly)"
        synonyms: [online only cards, digital cards, no paper printing count]
        desc: "Number of card printings that exist only in digital versions with no paper printing."
      - id: full_art_count
        expr: "SUM(isFullArt)"
        synonyms: [full art cards, full-bleed art count, full art printings]
        desc: "Number of card printings whose artwork covers the entire card frame."
      - id: starter_product_count
        expr: "SUM(isStarter)"
        synonyms: [starter cards, intro pack cards, starter deck count]
        desc: "Number of card printings included in a starter or introductory product."
      - id: mythic_card_count
        expr: "COUNT(CASE WHEN rarity = 'mythic' THEN 1 END)"
        synonyms: [mythic rares, mythic printings, mythics]
        desc: "Number of card printings with the mythic rarity tier, the scarcest printings."
      - id: commander_eligible_count
        expr: "COUNT(CASE WHEN leadershipSkills LIKE '%''commander'': True%' THEN 1 END)"
        synonyms: [commander cards, legal commanders, EDH commanders]
        desc: "Number of card printings that can serve as a commander in the Commander format."
      - id: average_converted_mana_cost
        expr: "AVG(convertedManaCost)"
        synonyms: [average mana value, avg CMC, average mana cost]
        desc: "Average total mana value of card costs, ignoring X values. Stored values include extreme outliers, so review results before relying on this average."
      - id: average_edhrec_rank
        expr: "AVG(CAST(edhrecRank AS REAL))"
        synonyms: [average popularity rank, avg EDHREC rank, commander popularity rank]
        desc: "Average popularity rank on EDHREC among ranked cards. A lower value indicates higher popularity in Commander decks."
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
      - uuid (nvarchar): A universally unique identifier assigned to each card record for cross-system referencing.
        observed: 229,186 rows, 0% empty, 34,056 distinct, range 0001e0d0-2dcd-5640-aadc-a84765cf5fc9 .. fffb659e-b3fa-5cd8-9423-fe5ac74248b5
    dimensions:
      - id: language
        type: physical
        column: "language"
        column_in_sql: "language"
        synonyms: [card language, print language, locale]
        role: SliceKey
      - id: language_script_group
        type: derived
        logic: "CASE WHEN language IN ('Chinese Simplified', 'Chinese Traditional', 'Japanese', 'Korean') THEN 'CJK' WHEN language = 'Russian' THEN 'Cyrillic' WHEN language IN ('French', 'German', 'Italian', 'Spanish', 'Portuguese (Brazil)', 'Latin') THEN 'Latin Script' WHEN language IN ('Hebrew', 'Arabic', 'Sanskrit', 'Ancient Greek') THEN 'Other Non-Latin' WHEN language = 'Phyrexian' THEN 'Constructed' ELSE 'Other' END"
        synonyms: [writing system, script family, alphabet group]
        role: SliceKey
      - id: primary_card_type
        type: derived
        logic: "CASE WHEN type IS NULL THEN 'Unspecified' WHEN type LIKE '%Creature%' THEN 'Creature' WHEN type LIKE '%Instant%' THEN 'Instant' WHEN type LIKE '%Land%' THEN 'Land' ELSE 'Other' END"
        synonyms: [card category, card type group, main type]
        role: SliceKey
      - id: type_line_status
        type: derived
        logic: "CASE WHEN type IS NULL THEN 'Missing' ELSE 'Present' END"
        synonyms: [type completeness flag, has type line]
        role: SliceKey
      - id: rules_text_status
        type: derived
        logic: "CASE WHEN text IS NULL THEN 'Missing' ELSE 'Present' END"
        synonyms: [oracle text status, has rules text, text completeness flag]
        role: SliceKey
      - id: flavor_text_status
        type: derived
        logic: "CASE WHEN flavorText IS NULL THEN 'Missing' ELSE 'Present' END"
        synonyms: [flavour text status, has flavor text, narrative text flag]
        role: SliceKey
      - id: multiverse_id_status
        type: derived
        logic: "CASE WHEN multiverseid IS NULL THEN 'Not Linked' ELSE 'Linked' END"
        synonyms: [gatherer link status, multiverse linkage]
        role: SliceKey
      - id: multiverse_id_band
        type: derived
        logic: "CASE WHEN multiverseid IS NULL THEN 'Not Linked' WHEN multiverseid < 100000 THEN '< 100000' WHEN multiverseid < 200000 THEN '100000-199999' WHEN multiverseid < 300000 THEN '200000-299999' WHEN multiverseid < 400000 THEN '300000-399999' WHEN multiverseid < 500000 THEN '400000-499999' ELSE '500000+' END"
        synonyms: [multiverse range, gatherer ID range, printing ID band]
        role: SliceKey
    measures:
      - id: total_card_records
        expr: "COUNT(*)"
        synonyms: [row count, record count, total localized records, number of entries]
        desc: "Count of all rows in the foreign card dataset, one per localized card entry."
      - id: distinct_card_uuids
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [unique cards, distinct cards, card count, card identities]
        desc: "Number of unique card UUIDs. Each UUID groups the localized printings of the same card, so this is the count of underlying cards."
      - id: distinct_card_names
        expr: "COUNT(DISTINCT name)"
        synonyms: [unique card names, distinct titles, name count]
        desc: "Number of unique printed card names across all languages."
      - id: distinct_multiverse_ids
        expr: "COUNT(DISTINCT multiverseid)"
        synonyms: [unique multiverse IDs, distinct printings, gatherer IDs]
        desc: "Number of unique Gatherer multiverse identifiers that are populated."
      - id: printings_per_card
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT uuid), 0)"
        synonyms: [average translations per card, localizations per card, records per card]
        desc: "Average number of localized records per underlying card UUID, computed as total records divided by distinct card UUIDs."
      - id: language_count
        expr: "COUNT(DISTINCT language)"
        synonyms: [number of languages, language coverage, languages covered]
        desc: "Number of distinct languages present in the dataset."
      - id: card_type_count
        expr: "COUNT(DISTINCT type)"
        synonyms: [distinct card types, type line variants]
        desc: "Number of distinct card type line values."
      - id: rows_with_multiverse_id
        expr: "COUNT(multiverseid)"
        synonyms: [rows with gatherer ID, linked printings]
        desc: "Count of rows where a multiverse ID is populated."
      - id: multiverse_id_coverage_pct
        expr: "COUNT(multiverseid) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [multiverse ID completeness, gatherer linkage rate]
        desc: "Share of rows with a populated multiverse ID. The observed empty rate is about 16.8 percent."
      - id: rule_text_coverage_pct
        expr: "COUNT(text) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [rules text completeness, oracle text coverage, text completeness]
        desc: "Share of rows with populated rules text. The observed empty rate is about 16 percent."
      - id: flavor_text_coverage_pct
        expr: "COUNT(flavorText) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [flavor text completeness, flavour text coverage, narrative text coverage]
        desc: "Share of rows with populated flavor text. The observed empty rate is about 44 percent."
      - id: type_line_coverage_pct
        expr: "COUNT(type) * 1.0 / NULLIF(COUNT(*), 0)"
        synonyms: [type completeness, card type coverage]
        desc: "Share of rows with a populated card type line. The observed empty rate is about 14.1 percent."
      - id: average_name_length
        expr: "AVG(LENGTH(CAST(name AS TEXT)))"
        synonyms: [mean name length, average title length]
        desc: "Average character length of the printed card name, useful for comparing localized name sizes."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - format (nvarchar): format of play. Values: each value refers to different rules to play (confirmed by a person)
        observed: 427,907 rows, 0% empty, 15 distinct, range brawl .. vintage
        values: 'vintage' (55,576) = Vintage: cube-like format allowing most cards, with restricted list.; 'legacy' (55,576) = Legacy: broad constructed format with nearly all cards legal.; 'commander' (55,576) = Commander: 100-card singleton multiplayer format led by a legendary creature.; 'duel' (55,544) = Duel Commander: two-player singleton format using Commander rules.; 'modern' (40,774) = Modern: constructed format using cards from 2003 onward.; 'penny' (38,159) = Penny Dreadful: constructed format limited to cards costing under one dollar.; 'pauper' (22,784) = Pauper: constructed format limited to cards printed at common rarity.; 'pioneer' (22,346) = Pioneer: constructed format using cards from 2012 onward.; 'premodern' (20,721) = Premodern: constructed format using cards from roughly 1995 to 2003.; 'historic' (16,568) = Historic: MTG Arena constructed format using Arena-available cards.; 'gladiator' (16,568) = Gladiator: MTG Arena singleton 100-card format with Arena cards.; 'brawl' (7,698) = Brawl: MTG Arena singleton 60-card format led by a legendary.; 'future' (7,698) = Future: MTG Arena format previewing upcoming sets' cards.; 'standard' (7,698) = Standard: constructed format using only the most recent sets.; 'oldschool' (4,621) = Old School: constructed format emulating 1993–1994 card pool and rules.
      - id (bigint): unique id identifying this legality (confirmed by a person)
        observed: 427,907 rows, 0% empty, 427,907 distinct, range 1 .. 427907
      - status (nvarchar): Values: • legal • banned • restricted (confirmed by a person)
        observed: 427,907 rows, 0% empty, 3 distinct, range Banned .. Restricted
        values: 'Legal' (424,958) = Card may be played in this format without restriction.; 'Banned' (2,313) = Card may not be played in this format.; 'Restricted' (636) = Card may be played only as a single copy per deck.
      - uuid (nvarchar): A universally unique identifier (UUID) assigned to a record to distinguish it across systems.
        observed: 427,907 rows, 0% empty, 55,608 distinct, range 00010d56-fe38-5e35-8aed-518019aa36a5 .. fffdd333-3789-5104-a8be-37be199a2cb1
    dimensions:
      - id: status
        type: physical
        column: "status"
        column_in_sql: "status"
        synonyms: [state, lifecycle stage, record condition]
        role: SliceKey
      - id: legality_status
        type: derived
        logic: "\"status\""
        synonyms: [card status, play status, legality]
        role: SliceKey
      - id: format_name
        type: derived
        logic: "\"format\""
        synonyms: [format, game format, format code]
        role: SliceKey
      - id: legality_restriction_level
        type: derived
        logic: "CASE WHEN \"status\" = 'Legal' THEN 'Unrestricted' ELSE 'Limited' END"
        synonyms: [restriction group, legal vs limited, play restriction flag]
        role: SliceKey
      - id: format_deck_rule_type
        type: derived
        logic: "CASE WHEN \"format\" IN ('commander', 'duel', 'brawl', 'gladiator') THEN 'Singleton Format' ELSE 'Multi-Copy Format' END"
        synonyms: [deck rule type, singleton vs constructed, format construction type]
        role: SliceKey
      - id: format_platform
        type: derived
        logic: "CASE WHEN \"format\" IN ('historic', 'gladiator', 'brawl', 'future') THEN 'MTG Arena' ELSE 'Non-Arena' END"
        synonyms: [platform, arena vs paper, game client]
        role: SliceKey
      - id: format_card_pool_basis
        type: derived
        logic: "CASE WHEN \"format\" IN ('modern', 'pioneer', 'premodern', 'oldschool', 'standard') THEN 'Printing Year or Recency' WHEN \"format\" = 'pauper' THEN 'Rarity' WHEN \"format\" = 'penny' THEN 'Price' ELSE 'Broad or List-Based Pool' END"
        synonyms: [card pool criterion, format eligibility basis, pool rule]
        role: SliceKey
    measures:
      - id: total_legality_records
        expr: "COUNT(*)"
        synonyms: [record count, legality entries, card-format pairs]
        desc: "Count of all card-format legality records in the table."
      - id: distinct_cards
        expr: "COUNT(DISTINCT uuid)"
        synonyms: [card catalog size, unique cards, card pool count]
        desc: "Count of unique card UUIDs covered by legality records."
      - id: legal_records
        expr: "SUM(CASE WHEN \"status\" = 'Legal' THEN 1 ELSE 0 END)"
        synonyms: [legal count, unrestricted cards, playable records]
        desc: "Count of card-format records with status Legal (playable without restriction)."
      - id: banned_records
        expr: "SUM(CASE WHEN \"status\" = 'Banned' THEN 1 ELSE 0 END)"
        synonyms: [ban count, banned cards, prohibited records]
        desc: "Count of card-format records with status Banned (may not be played in the format)."
      - id: restricted_records
        expr: "SUM(CASE WHEN \"status\" = 'Restricted' THEN 1 ELSE 0 END)"
        synonyms: [restricted count, single-copy cards, restricted list count]
        desc: "Count of card-format records with status Restricted (playable only as a single copy per deck)."
      - id: legal_share_pct
        expr: "SUM(CASE WHEN \"status\" = 'Legal' THEN 1.0 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [percent legal, legal rate, legal proportion]
        desc: "Share of legality records with status Legal, as a proportion of all records."
      - id: banned_share_pct
        expr: "SUM(CASE WHEN \"status\" = 'Banned' THEN 1.0 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [ban rate, percent banned, banned proportion]
        desc: "Share of legality records with status Banned, as a proportion of all records."
      - id: restricted_share_pct
        expr: "SUM(CASE WHEN \"status\" = 'Restricted' THEN 1.0 ELSE 0 END) / NULLIF(COUNT(*), 0)"
        synonyms: [restricted rate, percent restricted, single-copy share]
        desc: "Share of legality records with status Restricted, as a proportion of all records."
      - id: active_formats
        expr: "COUNT(DISTINCT \"format\")"
        synonyms: [format count, number of formats, sanctioned formats]
        desc: "Count of distinct sanctioned formats present in the legality data."
      - id: avg_legal_cards_per_format
        expr: "SUM(CASE WHEN \"status\" = 'Legal' THEN 1.0 ELSE 0 END) / NULLIF(COUNT(DISTINCT \"format\"), 0)"
        synonyms: [average legal pool size, legal pool per format, format pool size]
        desc: "Average number of Legal records per format, computed as legal records divided by distinct formats."
      - id: avg_records_per_format
        expr: "COUNT(*) * 1.0 / NULLIF(COUNT(DISTINCT \"format\"), 0)"
        synonyms: [average format size, records per format, average card pool per format]
        desc: "Average number of legality records (all statuses) per format."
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
    profile: # what each column holds (STRICT ALLOW-LIST of columns)
      - date (nvarchar): date (confirmed by a person)
        observed: 87,769 rows, 0% empty, 109 distinct, range 2004-10-04 .. 2021-02-05, format YYYY-MM-DD
      - id (bigint): unique id identifying this ruling (confirmed by a person)
        observed: 87,769 rows, 0% empty, 87,769 distinct, range 1 .. 87769
      - text (nvarchar): description about this ruling (confirmed by a person)
        observed: 87,769 rows, 0% empty, 19,590 distinct, range ---------- The following rulings focus on the phasing keywor... .. ΓÇ£YouΓÇ¥ refers to the controller of Curiosity, which may b...
      - uuid (nvarchar): The universally unique identifier assigned to a record to distinguish it across systems.
        observed: 87,769 rows, 0% empty, 26,141 distinct, range 00010d56-fe38-5e35-8aed-518019aa36a5 .. fffbc95a-c4d1-56aa-8653-8a7c71fe19ce
    dimensions:
      - id: card_uuid
        type: derived
        logic: "\"uuid\""
        synonyms: [card id, card identifier, card uuid]
        role: SliceKey
      - id: ruling_date
        type: derived
        logic: "DATE(\"date\")"
        synonyms: [issue date, ruling day, clarification date]
        role: TimeIndex
      - id: ruling_year
        type: derived
        logic: "YEAR(DATE(\"date\"))"
        synonyms: [year of ruling, ruling issue year, annual period]
        role: MeasureCandidate
      - id: ruling_quarter
        type: derived
        logic: "CONCAT(YEAR(DATE(\"date\")), '-Q', EXTRACT(QUARTER FROM DATE(\"date\")))"
        synonyms: [quarter, ruling quarter label, quarterly period]
        role: SliceKey
      - id: ruling_year_month
        type: derived
        logic: "LEFT(CAST(\"date\" AS TEXT), 7)"
        synonyms: [month, monthly period, year month]
        role: SliceKey
    measures:
      - id: ruling_count
        expr: "COUNT(id)"
        synonyms: [total rulings, number of rulings, ruling volume]
        desc: "Total number of official ruling records."
      - id: cards_with_rulings
        expr: "COUNT(DISTINCT \"uuid\")"
        synonyms: [ruled cards, distinct cards with rulings, ruling coverage count]
        desc: "Number of distinct card identifiers that have at least one ruling."
      - id: rulings_per_card
        expr: "CAST(COUNT(id) AS REAL(18, 2)) / NULLIF(COUNT(DISTINCT \"uuid\"), 0)"
        synonyms: [average rulings per card, ruling density, clarifications per card]
        desc: "Average number of rulings per card that has at least one ruling."
      - id: distinct_ruling_texts
        expr: "COUNT(DISTINCT \"text\")"
        synonyms: [unique rulings, unique ruling wording count]
        desc: "Number of unique ruling text values."
      - id: duplicate_ruling_texts
        expr: "COUNT(id) - COUNT(DISTINCT \"text\")"
        synonyms: [repeated rulings, redundant ruling text count]
        desc: "Number of ruling records whose text repeats an earlier identical text value, calculated as total rows minus distinct texts."
      - id: avg_ruling_text_length
        expr: "AVG(LENGTH(CAST(\"text\" AS TEXT)))"
        synonyms: [average ruling length, mean text length, avg ruling characters]
        desc: "Average character length of the ruling text."
      - id: active_ruling_days
        expr: "COUNT(DISTINCT \"date\")"
        synonyms: [days with rulings, distinct ruling dates]
        desc: "Number of distinct calendar dates on which at least one ruling was recorded."
      - id: earliest_ruling_date
        expr: "MIN(DATE(\"date\"))"
        synonyms: [first ruling date, min ruling date, start date]
        desc: "Earliest ruling date in the selected data."
      - id: latest_ruling_date
        expr: "MAX(DATE(\"date\"))"
        synonyms: [last ruling date, max ruling date, end date]
        desc: "Most recent ruling date in the selected data."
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
      - id: language_name
        type: derived
        logic: "language"
        synonyms: [translation language, locale, market language]
        role: SliceKey
      - id: set_code
        type: derived
        logic: "setCode"
        synonyms: [set, edition code, set identifier]
        role: SliceKey
      - id: translation_status
        type: derived
        logic: "CASE WHEN NULLIF(LTRIM(RTRIM(translation)), '') IS NULL THEN 'Missing' ELSE 'Translated' END"
        synonyms: [translation coverage status, localization status, gap flag]
        role: SliceKey
      - id: language_region_group
        type: derived
        logic: "CASE WHEN language IN ('Chinese Simplified', 'Chinese Traditional', 'Japanese', 'Korean') THEN 'East Asian' WHEN language IN ('French', 'German', 'Italian', 'Portuguese (Brazil)', 'Russian', 'Spanish') THEN 'European and Cyrillic' ELSE 'Other' END"
        synonyms: [language family, script group, regional language group]
        role: SliceKey
    measures:
      - id: translation_record_count
        expr: "COUNT(id)"
        synonyms: [record count, total translations, translation rows]
        desc: "Total number of set translation records, counted by the unique id."
      - id: translated_record_count
        expr: "COUNT(NULLIF(LTRIM(RTRIM(translation)), ''))"
        synonyms: [completed translations, translated rows, non-empty translations]
        desc: "Number of records that have a non-empty localized translation text."
      - id: missing_translation_count
        expr: "SUM(CASE WHEN NULLIF(LTRIM(RTRIM(translation)), '') IS NULL THEN 1 ELSE 0 END)"
        synonyms: [untranslated count, translation gaps, empty translations]
        desc: "Number of records where the localized translation text is null or empty."
      - id: translation_coverage_rate
        expr: "CAST(COUNT(NULLIF(LTRIM(RTRIM(translation)), '')) AS REAL) / NULLIF(COUNT(id), 0)"
        synonyms: [translation completion rate, localization coverage, percent translated]
        desc: "Share of translation records that have a non-empty localized text, as a ratio between 0 and 1."
      - id: distinct_set_count
        expr: "COUNT(DISTINCT setCode)"
        synonyms: [number of sets, set coverage, distinct editions]
        desc: "Number of distinct set or edition codes in the translation records."
      - id: translated_set_count
        expr: "COUNT(DISTINCT CASE WHEN NOT NULLIF(LTRIM(RTRIM(translation)), '') IS NULL THEN setCode END)"
        synonyms: [sets with translations, localized set count, sets covered]
        desc: "Number of distinct sets that have at least one non-empty translation in any language."
      - id: distinct_language_count
        expr: "COUNT(DISTINCT language)"
        synonyms: [number of languages, language coverage, markets covered]
        desc: "Number of distinct languages represented in the translation records."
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
        synonyms: [product type, set category, set classification]
        role: SliceKey
      - id: set_type_group
        type: derived
        logic: "CASE WHEN type IN ('expansion', 'core') THEN 'Main Release' WHEN type IN ('masters', 'commander', 'duel_deck', 'starter', 'box', 'premium_deck', 'treasure_chest', 'masterpiece', 'from_the_vault') THEN 'Constructed and Premium Product' WHEN type IN ('promo', 'token', 'memorabilia', 'funny') THEN 'Promotional and Novelty' WHEN type IN ('planechase', 'archenemy', 'vanguard', 'spellbook', 'draft_innovation') THEN 'Supplement and Variant' ELSE 'Other' END"
        synonyms: [product family, set category group, portfolio segment]
        role: SliceKey
      - id: release_year
        type: derived
        logic: "YEAR(DATE(releaseDate))"
        synonyms: [launch year, year released, release yr]
        role: MeasureCandidate
      - id: release_month
        type: derived
        logic: "MONTH(DATE(releaseDate))"
        synonyms: [launch month, release month number]
        role: MeasureCandidate
      - id: release_decade
        type: derived
        logic: "CASE WHEN YEAR(DATE(releaseDate)) < 2000 THEN '1990s' WHEN YEAR(DATE(releaseDate)) < 2010 THEN '2000s' WHEN YEAR(DATE(releaseDate)) < 2020 THEN '2010s' ELSE '2020s' END"
        synonyms: [release era, decade released]
        role: SliceKey
      - id: release_date
        type: derived
        logic: "DATE(releaseDate)"
        synonyms: [launch date, set release date]
        role: TimeIndex
      - id: set_size_band
        type: derived
        logic: "CASE WHEN totalSetSize IS NULL OR totalSetSize = 0 THEN 'No Cards' WHEN totalSetSize < 100 THEN '1 to 99' WHEN totalSetSize < 250 THEN '100 to 249' WHEN totalSetSize < 500 THEN '250 to 499' ELSE '500 and Above' END"
        synonyms: [set size tier, card count band, size category]
        role: SliceKey
      - id: has_bonus_cards
        type: derived
        logic: "CASE WHEN totalSetSize > baseSetSize THEN 'Has Bonus Cards' ELSE 'No Bonus Cards' END"
        synonyms: [bonus card flag, extras included]
        role: SliceKey
      - id: has_parent_set
        type: derived
        logic: "CASE WHEN parentCode IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [child set flag, linked to parent]
        role: SliceKey
      - id: has_tcgplayer_id
        type: derived
        logic: "CASE WHEN tcgplayerGroupId IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [TCGplayer mapped, TCGplayer coverage flag]
        role: SliceKey
      - id: has_cardmarket_id
        type: derived
        logic: "CASE WHEN mcmId IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [Cardmarket mapped, Cardmarket coverage flag]
        role: SliceKey
      - id: has_booster_config
        type: derived
        logic: "CASE WHEN booster IS NULL THEN 'No' ELSE 'Yes' END"
        synonyms: [booster data available, booster defined]
        role: SliceKey
      - id: availability_format
        type: derived
        logic: "CASE WHEN isOnlineOnly = 1 THEN 'Online Only' ELSE 'Physical' END"
        synonyms: [distribution channel, digital or physical, online flag]
        role: SliceKey
      - id: foil_availability
        type: derived
        logic: "CASE WHEN isFoilOnly = 1 THEN 'Foil Only' WHEN isNonFoilOnly = 1 THEN 'Non-Foil Only' ELSE 'Foil and Non-Foil Mix' END"
        synonyms: [finish type, foil status, card finish group]
        role: SliceKey
      - id: language_availability
        type: derived
        logic: "CASE WHEN isForeignOnly = 1 THEN 'Foreign Language Only' ELSE 'Standard Language' END"
        synonyms: [language edition, foreign only flag]
        role: SliceKey
      - id: preview_status
        type: derived
        logic: "CASE WHEN isPartialPreview = 1 THEN 'Partially Previewed' ELSE 'Fully Revealed' END"
        synonyms: [reveal status, preview flag]
        role: SliceKey
      - id: block_name
        type: derived
        logic: "COALESCE(block, 'Unassigned')"
        synonyms: [story arc, set block, grouping]
        role: SliceKey
      - id: set_code
        type: derived
        logic: "code"
        synonyms: [set abbreviation, set identifier code]
        role: SliceKey
      - id: set_name
        type: derived
        logic: "name"
        synonyms: [set title, expansion name, product name]
        role: SliceKey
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
        expr: "COUNT(*)"
        synonyms: [number of sets, total sets, catalog size, product count]
        desc: "Number of card game sets in the catalog."
      - id: total_cards_in_sets
        expr: "SUM(totalSetSize)"
        synonyms: [total card count, total set size, catalog card volume]
        desc: "Sum of total set size across all sets, including bonus and extra cards."
      - id: avg_total_set_size
        expr: "AVG(CAST(totalSetSize AS REAL(18, 2)))"
        synonyms: [average cards per set, mean set size, avg set size]
        desc: "Average number of cards per set, including bonus and extra cards."
      - id: max_total_set_size
        expr: "MAX(totalSetSize)"
        synonyms: [maximum set size, biggest set]
        desc: "Largest total set size observed in the catalog."
      - id: total_base_cards_in_sets
        expr: "SUM(baseSetSize)"
        synonyms: [base card count, core card volume, base set cards]
        desc: "Sum of base set size across all sets, excluding bonus, extra, and promotional cards."
      - id: avg_base_set_size
        expr: "AVG(CAST(baseSetSize AS REAL(18, 2)))"
        synonyms: [average base cards per set, mean base set size]
        desc: "Average number of base cards per set, excluding bonus, extra, and promotional cards."
      - id: bonus_cards_in_sets
        expr: "SUM(totalSetSize - baseSetSize)"
        synonyms: [extra cards, bonus card count, non-base cards]
        desc: "Total cards beyond the base set size, calculated as total set size minus base set size."
      - id: bonus_card_share_pct
        expr: "CAST(SUM(totalSetSize - baseSetSize) AS REAL(18, 4)) / NULLIF(SUM(totalSetSize), 0)"
        synonyms: [bonus card ratio, extra card percentage, non-base card share]
        desc: "Share of all cards in sets that are bonus or extra cards beyond the base set."
      - id: tcgplayer_mapped_set_count
        expr: "COUNT(tcgplayerGroupId)"
        synonyms: [sets with TCGplayer ID, TCGplayer coverage count]
        desc: "Number of sets with a TCGplayer product group identifier."
      - id: tcgplayer_coverage_pct
        expr: "CAST(COUNT(tcgplayerGroupId) AS REAL(18, 4)) / NULLIF(COUNT(*), 0)"
        synonyms: [TCGplayer mapping rate, TCGplayer match percentage]
        desc: "Share of sets mapped to a TCGplayer product group identifier."
      - id: cardmarket_mapped_set_count
        expr: "COUNT(mcmId)"
        synonyms: [sets with Cardmarket ID, Cardmarket coverage count]
        desc: "Number of sets with a Cardmarket set identifier."
      - id: mtgo_mapped_set_count
        expr: "COUNT(mtgoCode)"
        synonyms: [sets with MTGO code, Magic Online coverage]
        desc: "Number of sets with a Magic: The Gathering Online code."
      - id: online_only_set_count
        expr: "SUM(CASE WHEN isOnlineOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [digital only sets, online exclusive sets]
        desc: "Number of sets available exclusively in digital or online formats."
      - id: foil_only_set_count
        expr: "SUM(CASE WHEN isFoilOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [foil exclusive sets, all foil sets]
        desc: "Number of sets containing only foil card variants."
      - id: non_foil_only_set_count
        expr: "SUM(CASE WHEN isNonFoilOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [non-foil exclusive sets, no foil sets]
        desc: "Number of sets containing only non-foil card variants."
      - id: foreign_only_set_count
        expr: "SUM(CASE WHEN isForeignOnly = 1 THEN 1 ELSE 0 END)"
        synonyms: [foreign edition only sets, non-English exclusive sets]
        desc: "Number of sets released exclusively in foreign-language editions."
      - id: partial_preview_set_count
        expr: "SUM(CASE WHEN isPartialPreview = 1 THEN 1 ELSE 0 END)"
        synonyms: [partial preview sets, unrevealed sets]
        desc: "Number of sets that are only partially previewed and not yet fully revealed."
      - id: child_set_count
        expr: "COUNT(parentCode)"
        synonyms: [associated set count, sets linked to parent]
        desc: "Number of sets associated with a parent set code, such as promo or token sets."
      - id: promo_set_count
        expr: "SUM(CASE WHEN type = 'promo' THEN 1 ELSE 0 END)"
        synonyms: [promotional set count, marketing sets]
        desc: "Number of promotional sets given away or sold as marketing material."
      - id: expansion_set_count
        expr: "SUM(CASE WHEN type = 'expansion' THEN 1 ELSE 0 END)"
        synonyms: [main expansion count, expansion release count]
        desc: "Number of main expansion sets that add new cards to the game."
      - id: distinct_block_count
        expr: "COUNT(DISTINCT block)"
        synonyms: [block count, story arc count]
        desc: "Number of distinct story arc blocks represented in the catalog."
      - id: distinct_set_type_count
        expr: "COUNT(DISTINCT type)"
        synonyms: [set type count, product type count]
        desc: "Number of distinct set type categories in the catalog."
      - id: booster_config_set_count
        expr: "COUNT(booster)"
        synonyms: [sets with booster data, booster defined sets]
        desc: "Number of sets that have a booster pack configuration recorded."
    joins:
      - target_table: cards
        condition: "LEFT JOIN cards ON sets.code = cards.setCode"
        cardinality: many_to_one
      - target_table: set_translations
        condition: "LEFT JOIN set_translations ON sets.code = set_translations.setCode"
        cardinality: many_to_one
