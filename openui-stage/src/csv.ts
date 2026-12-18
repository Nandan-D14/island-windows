// Read Excel-style CSV/TSV with quoted delimiters, escaped quotes and multiline fields.
export function parseCsvText(input: string) {
  const text = input.replace(/^\uFEFF/, "");
  const records: string[][] = [];
  let row: string[] = [], value = "", quoted = false, sep = "";
  for (let i = 0; i <= text.length; i++) {
    const ch = text[i];
    if (quoted) {
      if (ch === '"' && text[i + 1] === '"') { value += '"'; i++; }
      else if (ch === '"') quoted = false;
      else if (ch === undefined) throw Error("An opening quote has no closing quote.");
      else value += ch;
      continue;
    }
    if (!sep && (ch === "," || ch === "\t")) sep = ch;
    if (ch === '"' && !value) quoted = true;
    else if (ch === sep || ch === "\n" || ch === "\r" || ch === undefined) {
      row.push(value);
      value = "";
      if (row.length > 128) throw Error("Choose up to 128 columns.");
      if (ch !== sep) {
        if (row.some(cell => cell.trim())) records.push(row);
        if (records.length > 5001) throw Error("Choose up to 5,000 rows.");
        row = [];
      }
    } else value += ch;
  }
  if (records.length < 2) throw Error("Include a header and at least one data row.");
  const used = new Set<string>();
  const headers = records[0].map((cell, i) => {
    const base = cell.trim() || "Column " + (i + 1);
    let name = base;
    for (let n = 2; used.has(name); n++) name = base + " (" + n + ")";
    used.add(name);
    return name;
  });
  const rows = records.slice(1).map((cells, idx) => {
    if (cells.length > headers.length) throw Error("Too many columns at row " + (idx + 2));
    return Object.fromEntries(headers.map((h, i) => {
      const raw = cells[i] ?? "";
      const s = raw.trim();
      const n = Number(s.replace(/[$,%]/g, ""));
      const numeric = /^[-+]?\$?(?:0|[1-9]\d*|[1-9]\d{0,2}(?:,\d{3})+)(?:\.\d+)?%?$/.test(s);
      return [h, numeric && Number.isFinite(n) && Math.abs(n) <= Number.MAX_SAFE_INTEGER ? n : raw];
    }));
  });
  return { headers, rows };
}

export function csvField(value: unknown) {
  let text = String(value ?? "");
  if (typeof value === "string" && /^\s*[=+@-]/.test(text)) text = "'" + text;
  return '"' + text.replace(/"/g, '""') + '"';
}
