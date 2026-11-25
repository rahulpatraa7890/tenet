// T0.9: turn a real Claude Code transcript into a committed test fixture (R-TEST-5: fixtures are redacted).
// Usage: node redact-transcript.js <transcript.jsonl> <project-dir-as-in-transcript> <out.jsonl>
//
// - user and assistant lines are kept whole (they are what the parser reads), with every string scrubbed;
// - every other line keeps only its skeleton (type, ids, timestamp), so the fixture still exercises
//   "skip unknown line types" without carrying system prompts, account ids, settings or memory;
// - the one attachment Tenet may use, attachment.type == "model", keeps its model id.
"use strict";
const fs = require("fs");

const [input, projectDir, output] = process.argv.slice(2);
const FIXTURE_DIR = "C:\\work\\demo";
const EMAIL = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g;
const SKELETON_KEYS = ["type", "uuid", "parentUuid", "sessionId", "timestamp"];

function scrubString(s) {
  return s
    .split(projectDir).join(FIXTURE_DIR)
    .split(projectDir.replace(/\\/g, "/")).join(FIXTURE_DIR.replace(/\\/g, "/"))
    .replace(/Rahul/gi, "user")
    .replace(EMAIL, "user@example.invalid");
}

function scrub(value) {
  if (typeof value === "string") return scrubString(value);
  if (Array.isArray(value)) return value.map(scrub);
  if (value && typeof value === "object") {
    const out = {};
    for (const [key, inner] of Object.entries(value)) {
      out[key] = key === "signature" ? "<signature removed>" : scrub(inner);
    }
    return out;
  }
  return value;
}

function skeleton(line) {
  const out = {};
  for (const key of SKELETON_KEYS) if (key in line) out[key] = line[key];
  if (line.type === "attachment" && line.attachment) {
    out.attachment = { type: line.attachment.type };
    if (line.attachment.type === "model" && line.attachment.identity) {
      out.attachment.identity = { modelId: line.attachment.identity.modelId };
    }
  }
  out._fixture = "other fields removed (T0.9 redaction)";
  return out;
}

const lines = fs.readFileSync(input, "utf8").split("\n").filter(Boolean).map(JSON.parse);
const result = lines.map(l => (l.type === "user" || l.type === "assistant" ? scrub(l) : skeleton(l)));
fs.writeFileSync(output, result.map(l => JSON.stringify(l)).join("\n") + "\n");
console.log(`${lines.length} lines -> ${output}`);
