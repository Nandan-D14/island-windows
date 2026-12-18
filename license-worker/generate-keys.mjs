// Generates an ECDSA P-256 signing keypair for Island's license proxy.
// Run once: node generate-keys.mjs

const { privateKey, publicKey } = await crypto.subtle.generateKey(
  { name: "ECDSA", namedCurve: "P-256" },
  true,
  ["sign", "verify"]
);

const privateJwk = await crypto.subtle.exportKey("jwk", privateKey);
const spki = await crypto.subtle.exportKey("spki", publicKey);
const b64 = Buffer.from(spki).toString("base64");
const pemLines = b64.match(/.{1,64}/g).join("\n");
const publicPem = `-----BEGIN PUBLIC KEY-----\n${pemLines}\n-----END PUBLIC KEY-----`;

console.log("=== 1. RUN THIS COMMAND AND PASTE THE JSON BELOW ===");
console.log("npx wrangler secret put SIGNING_PRIVATE_JWK\n");
console.log(JSON.stringify(privateJwk));
console.log("\n=== 2. PASTE THIS PUBLIC KEY INTO License.cs (SigningPublicKeyPem) ===\n");
console.log(publicPem);
