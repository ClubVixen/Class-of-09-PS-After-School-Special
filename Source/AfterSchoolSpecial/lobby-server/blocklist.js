// Words that are never allowed in names, room titles or chat.
//
// Entries are lowercase letters only. Matching ignores case, spaces, symbols and common letter
// swaps (1 for i, @ for a...), and finds the word anywhere inside the text, so keep entries
// distinctive: a short entry like "ass" would also block "class" and "pass".
//
// This is a starter list of slurs. Add more as moderation needs them; redeploy to apply.
export const BLOCKED_WORDS = [
  "naughty stuff goes here",
];

// Short words that are also parts of normal words ("spicy", "raccoon"): blocked only when
// they stand alone as a word.
export const BLOCKED_WHOLE_WORDS = ["naughty stuff goes here"];
