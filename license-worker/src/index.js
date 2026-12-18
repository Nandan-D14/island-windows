// Island License Proxy Worker for Dodo Payments
// Enforces strict single-device binding in Cloudflare KV and returns ECDSA P-256 signed license tokens.

const TOKEN_TTL_SECONDS = 7 * 24 * 60 * 60; // 7-day offline grace window

function json(data, status = 200) {
  return new Response(JSON.stringify(data), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function base64UrlEncode(bytes) {
  let binary = "";
  const arr = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
  for (let i = 0; i < arr.length; i++) binary += String.fromCharCode(arr[i]);
  return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

async function signLicensePayload(payloadObj, env) {
  if (!env.SIGNING_PRIVATE_JWK) {
    throw new Error("SIGNING_PRIVATE_JWK secret is not configured.");
  }
  const jwk = JSON.parse(env.SIGNING_PRIVATE_JWK);
  const key = await crypto.subtle.importKey(
    "jwk",
    jwk,
    { name: "ECDSA", namedCurve: "P-256" },
    false,
    ["sign"]
  );

  const payloadJson = JSON.stringify(payloadObj);
  const payloadBytes = new TextEncoder().encode(payloadJson);
  const sigBuf = await crypto.subtle.sign(
    { name: "ECDSA", hash: "SHA-256" },
    key,
    payloadBytes
  );

  return {
    payload: base64UrlEncode(payloadBytes),
    sig: base64UrlEncode(new Uint8Array(sigBuf)),
  };
}

async function dodoPost(env, path, body) {
  const base = (env.DODO_API_BASE || "https://live.dodopayments.com").replace(/\/+$/, "");
  const res = await fetch(`${base}${path}`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  let data = null;
  try {
    data = text ? JSON.parse(text) : null;
  } catch {
    data = { raw: text };
  }
  return { ok: res.ok, status: res.status, data };
}

function bindingKey(licenseKey) {
  return `lic:${licenseKey.trim()}`;
}

async function handleActivate(req, env) {
  const body = await req.json().catch(() => null);
  const licenseKey = body?.license_key?.trim();
  const deviceId = body?.device_id?.trim();
  const deviceLabel = (body?.device_label || deviceId || "Windows PC").toString().slice(0, 80);

  if (!licenseKey || !deviceId || deviceId.length !== 64) {
    return json({ error: "Invalid license_key or device_id." }, 400);
  }

  const kvKey = bindingKey(licenseKey);
  const existing = await env.LICENSES.get(kvKey, { type: "json" });

  // 1. Already bound to a DIFFERENT PC -> hard block
  if (existing && existing.device_id !== deviceId) {
    return json(
      { error: "This license is already active on another PC. Deactivate it there first." },
      422
    );
  }

  let instanceId = existing?.instance_id || "";

  // 2. Re-activating on the SAME PC (e.g., after reinstall) -> validate existing instance
  if (existing && existing.device_id === deviceId && instanceId) {
    const val = await dodoPost(env, "/licenses/validate", {
      license_key: licenseKey,
      license_key_instance_id: instanceId,
    });
    if (!val.ok || val.data?.valid !== true) {
      return json({ error: "License is no longer active or has expired." }, 403);
    }
  } else {
    // 3. Fresh activation with Dodo Payments
    const act = await dodoPost(env, "/licenses/activate", {
      license_key: licenseKey,
      name: `${deviceLabel}:${deviceId.slice(0, 12)}`,
    });

    if (!act.ok || !act.data?.id) {
      if (act.status === 422) {
        return json({ error: "Activation limit reached. Deactivate this key on your other PC first." }, 422);
      }
      if (act.status === 404) {
        return json({ error: "License key not found." }, 404);
      }
      if (act.status === 403) {
        return json({ error: "License key is disabled or expired." }, 403);
      }
      return json({ error: act.data?.message || `Activation failed (${act.status}).` }, act.status || 502);
    }

    // Verify this key actually belongs to YOUR Dodo business & product
    if (env.DODO_BUSINESS_ID && act.data.business_id !== env.DODO_BUSINESS_ID) {
      await dodoPost(env, "/licenses/deactivate", {
        license_key: licenseKey,
        license_key_instance_id: act.data.id,
      });
      return json({ error: "License key does not belong to Island." }, 403);
    }
    const productId = act.data.product?.product_id || act.data.product?.id;
    if (env.DODO_PRODUCT_ID && productId && productId !== env.DODO_PRODUCT_ID) {
      await dodoPost(env, "/licenses/deactivate", {
        license_key: licenseKey,
        license_key_instance_id: act.data.id,
      });
      return json({ error: "License key is not valid for Island Pro." }, 403);
    }

    instanceId = act.data.id;
    await env.LICENSES.put(
      kvKey,
      JSON.stringify({
        device_id: deviceId,
        instance_id: instanceId,
        activated_at: new Date().toISOString(),
      })
    );
  }

  const now = Math.floor(Date.now() / 1000);
  const token = await signLicensePayload(
    {
      device_id: deviceId,
      instance_id: instanceId,
      plan: "Pro",
      iat: now,
      exp: now + TOKEN_TTL_SECONDS,
    },
    env
  );

  return json({
    activated: true,
    instance_id: instanceId,
    token,
  });
}

async function handleValidate(req, env) {
  const body = await req.json().catch(() => null);
  const licenseKey = body?.license_key?.trim();
  const deviceId = body?.device_id?.trim();
  const instanceId = body?.instance_id?.trim();

  if (!licenseKey || !deviceId || !instanceId) {
    return json({ valid: false, error: "Missing required fields." }, 400);
  }

  const kvKey = bindingKey(licenseKey);
  const existing = await env.LICENSES.get(kvKey, { type: "json" });
  if (!existing || existing.device_id !== deviceId || existing.instance_id !== instanceId) {
    return json({ valid: false, error: "License is not bound to this device." }, 200);
  }

  const val = await dodoPost(env, "/licenses/validate", {
    license_key: licenseKey,
    license_key_instance_id: instanceId,
  });

  if (!val.ok || val.data?.valid !== true) {
    return json({ valid: false, error: "License inactive or expired." }, 200);
  }

  const now = Math.floor(Date.now() / 1000);
  const token = await signLicensePayload(
    {
      device_id: deviceId,
      instance_id: instanceId,
      plan: "Pro",
      iat: now,
      exp: now + TOKEN_TTL_SECONDS,
    },
    env
  );

  return json({ valid: true, token });
}

async function handleDeactivate(req, env) {
  const body = await req.json().catch(() => null);
  const licenseKey = body?.license_key?.trim();
  const deviceId = body?.device_id?.trim();
  const instanceId = body?.instance_id?.trim();

  if (!licenseKey || !deviceId || !instanceId) {
    return json({ error: "Missing required fields." }, 400);
  }

  const kvKey = bindingKey(licenseKey);
  const existing = await env.LICENSES.get(kvKey, { type: "json" });
  if (existing && existing.device_id !== deviceId) {
    return json({ error: "Only the bound device can deactivate this license." }, 403);
  }

  await dodoPost(env, "/licenses/deactivate", {
    license_key: licenseKey,
    license_key_instance_id: instanceId,
  });
  await env.LICENSES.delete(kvKey);

  return json({ deactivated: true });
}

export default {
  async fetch(req, env) {
    if (req.method !== "POST") {
      return json({ error: "Method not allowed" }, 405);
    }
    const path = new URL(req.url).pathname;
    try {
      if (path === "/activate") return await handleActivate(req, env);
      if (path === "/validate") return await handleValidate(req, env);
      if (path === "/deactivate") return await handleDeactivate(req, env);
      return json({ error: "Not found" }, 404);
    } catch (err) {
      return json({ error: err?.message || "Internal server error" }, 500);
    }
  },
};
