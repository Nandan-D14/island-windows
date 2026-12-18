import { Unzip, UnzipInflate } from "fflate";
import { parseCsvText } from "./csv";

// Only read cell data. Never open external relationships or evaluate formulas.
export async function readTable(file: File) {
  if (file.size > 512 * 1024) throw Error("Choose a CSV, TSV or XLSX under 512 KB.");
  if (!file.name.toLowerCase().endsWith(".xlsx")) return parseCsvText(await file.text());
  const bytes = new Uint8Array(await file.arrayBuffer());
  const xml = new Map<string, Document>();
  let remaining = 4 * 1024 * 1024;
  const zip = new Unzip(entry => {
    if (!/^xl\/(sharedStrings|worksheets\/sheet1)\.xml$/.test(entry.name)) return;
    if (xml.has(entry.name) || (entry.originalSize ?? 0) > remaining) throw Error("Workbook exceeds the import limit.");
    const decoder = new TextDecoder();
    let text = "";
    entry.ondata = (err, chunk, final) => {
      if (err) throw Error("Invalid spreadsheet data.");
      remaining -= chunk.length;
      if (remaining < 0) throw Error("Workbook exceeds the import limit.");
      text += decoder.decode(chunk, {stream: !final});
      if (final) {
        if (/<!DOCTYPE|<!ENTITY/i.test(text)) throw Error("Unsupported worksheet XML.");
        const doc = new DOMParser().parseFromString(text, "application/xml");
        if (doc.querySelector("parsererror")) throw Error("Could not parse the worksheet.");
        xml.set(entry.name, doc);
      }
    };
    entry.start();
  });
  zip.register(UnzipInflate);
  for (let i=0; i<bytes.length; i+=1024) zip.push(bytes.subarray(i,i+1024), i+1024 >= bytes.length);
  const sheet = xml.get("xl/worksheets/sheet1.xml");
  if (!sheet) throw Error("Choose a workbook containing sheet1 or export it as CSV.");
  const strings = Array.from(xml.get("xl/sharedStrings.xml")?.getElementsByTagNameNS("*","si") ?? [],
    entry => entry.textContent ?? "");
  const rows: string[] = [];
  let used = 0;
  for (const row of Array.from(sheet.getElementsByTagNameNS("*","row"))) {
    const fields: string[] = [];
    for (const cell of Array.from(row.getElementsByTagNameNS("*","c"))) {
      const column = cell.getAttribute("r")?.match(/^[A-Z]+/)?.[0];
      const index = column ? Array.from(column).reduce((n,c)=>n*26+c.charCodeAt(0)-64,0)-1 : fields.length;
      if (index >= 128) throw Error("Choose up to 128 columns.");
      const type = cell.getAttribute("t");
      const raw = cell.getElementsByTagNameNS("*","v")[0]?.textContent ?? "";
      const value = type === "s" ? strings[Number(raw)] ?? "" :
        type === "inlineStr" ? cell.getElementsByTagNameNS("*","is")[0]?.textContent ?? "" :
        type === "b" ? String(raw === "1") : raw;
      used += value.length + 3;
      if (used > 524288) throw Error("Choose a sheet with less than 512 KB of cell data.");
      fields[index] = '"' + value.replace(/"/g,'""') + '"';
    }
    if (fields.length) rows.push(fields.join(","));
    if (rows.length > 5001) throw Error("Choose up to 5,000 rows.");
  }
  return parseCsvText(rows.join("\n"));
}
