// Text rules shared by names, room titles and (later) chat.
import { BLOCKED_WORDS, BLOCKED_WHOLE_WORDS } from "./blocklist.js";

const RESERVED_NAMES = ["host", "admin", "administrator", "moderator", "mod", "system", "staff", "server", "official"];

const LEET = { "0": "o", "1": "i", "3": "e", "4": "a", "5": "s", "7": "t", "8": "b", "@": "a", "$": "s", "!": "i", "|": "i" };

/**
 * Removes characters that hide or fake text: control characters, zero-width and
 * direction-flipping characters (Unicode "format" class), private-use and unassigned code
 * points, and stacked combining marks ("zalgo" text; one accent per letter is kept).
 * Collapses runs of spaces.
 */
export function cleanText(input) {
  if (typeof input !== "string") return "";
  return input
    .normalize("NFKD")
    .replace(/[\p{Cc}\p{Cf}\p{Co}\p{Cn}\p{Cs}]/gu, "")
    .replace(/^\p{M}+/u, "")
    .replace(/(\p{M})\p{M}+/gu, "$1")
    .normalize("NFC")
    .replace(/[\u2028\u2029]/g, " ")
    .replace(/\s+/g, " ")
    .trim();
}

/** Lowercase, undo common letter swaps (1 for i, @ for a...) and drop everything but letters. */
export function squash(text) {
  let out = "";
  for (const ch of text.toLowerCase()) {
    const c = LEET[ch] ?? ch;
    if (c >= "a" && c <= "z") out += c;
  }
  return out;
}

/** True when the text contains a blocked word, even with spaces, symbols or letter swaps in it. */
export function containsBlockedWord(text) {
  const s = squash(text);
  if (BLOCKED_WORDS.some((w) => s.includes(w))) return true;
  return text.split(/[^\p{L}\p{N}@$!|]+/u).some((word) => BLOCKED_WHOLE_WORDS.includes(squash(word)));
}

/**
 * Player names: 3 to 16 characters, letters, digits, spaces, _ and -, no reserved staff words,
 * no blocked words. Returns { ok, value, error }.
 */
export function checkName(input) {
  const value = cleanText(input);
  if (value.length < 3 || value.length > 16) return { ok: false, error: "Names must be 3 to 16 characters." };
  if (!/^[A-Za-z0-9 _-]+$/.test(value)) return { ok: false, error: "Names can use letters, numbers, spaces, _ and - only." };
  const plain = value.toLowerCase().replace(/[^a-z0-9]/g, "");
  if (RESERVED_NAMES.some((r) => plain === r || plain.startsWith(r))) return { ok: false, error: "That name is reserved." };
  if (containsBlockedWord(value)) return { ok: false, error: "Please choose a different name." };
  return { ok: true, value };
}

/** Room titles: 1 to 32 visible characters, no blocked words. */
export function checkTitle(input) {
  const value = cleanText(input);
  if (value.length < 1 || [...value].length > 32) return { ok: false, error: "Room titles must be 1 to 32 characters." };
  if (/[<>]/.test(value)) return { ok: false, error: "Room titles can't use < or >." };
  if (containsBlockedWord(value)) return { ok: false, error: "Please choose a different room title." };
  return { ok: true, value };
}

/** Relay join codes: 6 to 12 letters and digits. */
export function checkJoinCode(input) {
  return typeof input === "string" && /^[A-Za-z0-9]{6,12}$/.test(input);
}
