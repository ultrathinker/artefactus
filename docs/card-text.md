# The text of a card

A card of the feed shows two texts that the author of the artifact writes. `create_artifact` and `import_path` require
both, `update_artifact` changes them; the server refuses a text outside the limits and says how to write it
(`CardCopy` in Artefactus.Core).

| Field | Rule | Where it shows |
|---|---|---|
| `title` | 1-200 characters | The full name: above the page, in tooltips, in lists and in the search. |
| `headline` | 1-2 words, 2-16 characters | The big word of the card: one line of capitals. |
| `description` | 2 or 3 sentences, 90-160 characters | The short text under the big word: up to three lines. |

## How to write them

- **headline** names the subject, the word a reader would look for: `Payments` for "How to connect payments on
  example.org", `Logo`, `Crypto prices`. Not the first word of the title, no question words, no punctuation.
- **description** says what is inside, in 2 or 3 short sentences, without repeating the title. End each sentence with
  a full stop.
- Both in the language of the page.

An artifact without a headline (dropped onto the window by the owner, made before 0.1.39) still gets a word taken from
its title: the part before a colon or a dash when that is one or two words, else the first word.

## Where the limits come from

Measured with the fonts of the window (Manrope): the big word is SemiBold 22 px in capitals with 1.2 px between the
letters (19 px on a narrow card), the short text is Medium 11.5 px, about 5.9 px per character. The left pane can be
300 to 640 px wide; the face of a card is the pane less 48 px.

| Left pane | Lines of text | Capitals in the big word | Characters of text that fit |
|---|---|---|---|
| 300 px (narrowest) | 2 | 17 | about 60 |
| 323 px | 3 | 17 | about 100 |
| 360 px | 3 | 19 | about 125 |
| 400 px | 3 | 22 | about 145 |
| 440 px | 3 | 25 | about 165 |
| 500 px and wider | 3 | 29 and more | 190 and more |

The capitals are letters of average width; wide ones (W, M, and in Cyrillic the letters sha, zhe, yu) take about 1.4
times the room.

- A headline of up to 16 characters fits every card.
- A description of up to 160 characters fits the three lines from a pane of about 440 px; at least 90 characters fill
  two lines of the widest card, so a card never looks half empty. On a narrower pane the card ends the text with an
  ellipsis.
- A sentence ends with a full stop, a question or an exclamation mark or an ellipsis at the end of the text or before a
  space and a capital letter, a digit or an opening quote. "$1.20", "27.11.2026" and "v1.2" do not end one.
