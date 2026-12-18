# Island License Proxy (Dodo Payments + Cloudflare Workers)

Enforces strict single-device licensing for Island by combining Dodo Payments' License Key API with a Cloudflare KV device lock and ECDSA P-256 signed offline tokens.

## Setup (5 minutes)

### 1. Configure Dodo Payments
1. In the Dodo Payments dashboard, create a **License Key** entitlement:
   - **Fulfillment Mode:** Automatic
   - **Activations Limit:** `1`
   - **License Length:** `No expiration` (for subscriptions or lifetime) or `1 Year`
2. Attach the entitlement to your **Island Pro** product.
3. Copy your **Business ID**, **Product ID**, and **Checkout Link** (`https://checkout.dodopayments.com/buy/<product_id>`).

### 2. Generate Signing Keys
```bash
cd license-worker
node generate-keys.mjs
```
Keep the private JWK secret (never commit it). Paste the printed **Public Key PEM** into `SigningPublicKeyPem` in `License.cs`.

### 3. Deploy the Cloudflare Worker
```bash
npx wrangler login
npx wrangler kv namespace create LICENSES
```
1. Paste the KV `id`, `DODO_BUSINESS_ID`, and `DODO_PRODUCT_ID` into `wrangler.toml`.
2. Store the private signing key as a Worker secret:
   ```bash
   npx wrangler secret put SIGNING_PRIVATE_JWK
   ```
3. Deploy:
   ```bash
   npx wrangler deploy
   ```
4. Copy the deployed Worker URL (e.g. `https://island-license.<subdomain>.workers.dev`) into `LicenseServerUrl` in `License.cs`, and paste your Dodo checkout link into `CheckoutUrl`.

### 4. Go Live
When ready for real payments, change `DODO_API_BASE` in `wrangler.toml` from `https://test.dodopayments.com` to `https://live.dodopayments.com` and run `npx wrangler deploy` again.
