// Safe recursive-descent mathematical expression parser & evaluator (zero eval / zero Function)

type Token =
  | { type: "num"; value: number }
  | { type: "ident"; value: string }
  | { type: "op"; value: string }
  | { type: "lparen" }
  | { type: "rparen" }
  | { type: "comma" };

const CONSTANTS: Record<string, number> = {
  pi: Math.PI,
  e: Math.E,
  tau: Math.PI * 2,
};

const FUNCTIONS: Record<string, (...args: number[]) => number> = {
  sin: (x) => Math.sin(x),
  cos: (x) => Math.cos(x),
  tan: (x) => Math.tan(x),
  asin: (x) => Math.asin(x),
  acos: (x) => Math.acos(x),
  atan: (x) => Math.atan(x),
  sinh: (x) => Math.sinh(x),
  cosh: (x) => Math.cosh(x),
  tanh: (x) => Math.tanh(x),
  sqrt: (x) => Math.sqrt(x),
  abs: (x) => Math.abs(x),
  ln: (x) => Math.log(x),
  log: (x, base) => (base !== undefined ? Math.log(x) / Math.log(base) : Math.log10(x)),
  log10: (x) => Math.log10(x),
  log2: (x) => Math.log2(x),
  exp: (x) => Math.exp(x),
  floor: (x) => Math.floor(x),
  ceil: (x) => Math.ceil(x),
  round: (x) => Math.round(x),
  sign: (x) => Math.sign(x),
  min: (...a) => Math.min(...a),
  max: (...a) => Math.max(...a),
};

function tokenize(input: string): Token[] {
  const s = input
    .replace(/×/g, "*")
    .replace(/÷/g, "/")
    .replace(/−/g, "-")
    .replace(/π/g, "pi")
    .trim();

  const raw: Token[] = [];
  let i = 0;

  while (i < s.length) {
    const ch = s[i];
    if (/\s/.test(ch)) {
      i++;
      continue;
    }
    if (/[0-9.]/.test(ch)) {
      let j = i;
      let dots = 0;
      while (j < s.length && (/[0-9]/.test(s[j]) || (s[j] === "." && dots === 0))) {
        if (s[j] === ".") dots++;
        j++;
      }
      const num = parseFloat(s.slice(i, j));
      if (!Number.isFinite(num)) throw new Error("Invalid number");
      raw.push({ type: "num", value: num });
      i = j;
      continue;
    }
    if (/[a-zA-Z_]/.test(ch)) {
      let j = i;
      while (j < s.length && /[a-zA-Z0-9_]/.test(s[j])) j++;
      raw.push({ type: "ident", value: s.slice(i, j).toLowerCase() });
      i = j;
      continue;
    }
    if ("+-*/^%".includes(ch)) {
      raw.push({ type: "op", value: ch });
      i++;
      continue;
    }
    if (ch === "(") {
      raw.push({ type: "lparen" });
      i++;
      continue;
    }
    if (ch === ")") {
      raw.push({ type: "rparen" });
      i++;
      continue;
    }
    if (ch === ",") {
      raw.push({ type: "comma" });
      i++;
      continue;
    }
    throw new Error(`Unexpected character: ${ch}`);
  }

  // Insert implicit multiplication: 2x, 2(x+1), (x)(y), x(2), 2sin(x)
  const out: Token[] = [];
  for (let k = 0; k < raw.length; k++) {
    const cur = raw[k];
    const prev = out[out.length - 1];
    if (prev) {
      const prevIsVal =
        prev.type === "num" ||
        prev.type === "rparen" ||
        (prev.type === "ident" && !(prev.value in FUNCTIONS));
      const curStartsVal = cur.type === "num" || cur.type === "ident" || cur.type === "lparen";
      if (prevIsVal && curStartsVal) {
        out.push({ type: "op", value: "*" });
      }
    }
    out.push(cur);
  }
  return out;
}

export type MathAst = (vars: Record<string, number>) => number;

export function compileMathExpression(expr: string): MathAst {
  const cleaned = expr.replace(/^\s*(y|f\s*\(\s*x\s*\))\s*=\s*/i, "").trim();
  if (!cleaned) throw new Error("Empty expression");
  const tokens = tokenize(cleaned);
  let pos = 0;

  const peek = (): Token | undefined => tokens[pos];
  const consume = (): Token => tokens[pos++];

  function parseExpr(): MathAst {
    let left = parseTerm();
    while (peek()?.type === "op" && (peek() as any).value in { "+": 1, "-": 1 }) {
      const op = (consume() as any).value;
      const right = parseTerm();
      const l = left;
      left = op === "+" ? (v) => l(v) + right(v) : (v) => l(v) - right(v);
    }
    return left;
  }

  function parseTerm(): MathAst {
    let left = parsePower();
    while (peek()?.type === "op" && (peek() as any).value in { "*": 1, "/": 1, "%": 1 }) {
      const op = (consume() as any).value;
      const right = parsePower();
      const l = left;
      if (op === "*") left = (v) => l(v) * right(v);
      else if (op === "/") left = (v) => l(v) / right(v);
      else left = (v) => l(v) % right(v);
    }
    return left;
  }

  function parsePower(): MathAst {
    const base = parseUnary();
    if (peek()?.type === "op" && (peek() as any).value === "^") {
      consume();
      const exp = parsePower(); // right-associative
      return (v) => Math.pow(base(v), exp(v));
    }
    return base;
  }

  function parseUnary(): MathAst {
    if (peek()?.type === "op" && ((peek() as any).value === "-" || (peek() as any).value === "+")) {
      const op = (consume() as any).value;
      const inner = parseUnary();
      return op === "-" ? (v) => -inner(v) : inner;
    }
    return parsePrimary();
  }

  function parsePrimary(): MathAst {
    const tok = peek();
    if (!tok) throw new Error("Unexpected end of expression");

    if (tok.type === "num") {
      consume();
      const val = tok.value;
      return () => val;
    }

    if (tok.type === "lparen") {
      consume();
      const inner = parseExpr();
      if (peek()?.type !== "rparen") throw new Error("Missing ')'");
      consume();
      return inner;
    }

    if (tok.type === "ident") {
      consume();
      const name = tok.value;
      if (peek()?.type === "lparen" && name in FUNCTIONS) {
        consume(); // (
        const args: MathAst[] = [];
        if (peek()?.type !== "rparen") {
          args.push(parseExpr());
          while (peek()?.type === "comma") {
            consume();
            args.push(parseExpr());
          }
        }
        if (peek()?.type !== "rparen") throw new Error(`Missing ')' after ${name}`);
        consume();
        const fn = FUNCTIONS[name];
        return (v) => fn(...args.map((a) => a(v)));
      }
      if (name in CONSTANTS) {
        const c = CONSTANTS[name];
        return () => c;
      }
      return (v) => {
        if (name in v) return v[name];
        return NaN;
      };
    }

    throw new Error("Invalid syntax");
  }

  const ast = parseExpr();
  if (pos < tokens.length) throw new Error("Unexpected trailing tokens");
  return ast;
}

export function evaluateMathExpression(expr: string, vars: Record<string, number> = {}): number {
  const fn = compileMathExpression(expr);
  return fn(vars);
}

export function numericalDerivative(fn: MathAst, x: number, vars: Record<string, number>): number {
  const h = 1e-4;
  const y1 = fn({ ...vars, x: x + h });
  const y0 = fn({ ...vars, x: x - h });
  return (y1 - y0) / (2 * h);
}
