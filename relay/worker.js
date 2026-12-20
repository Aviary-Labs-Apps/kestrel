/**
 * Kestrel Feedback Relay — Cloudflare Worker (zero dependencies).
 *
 * Accepts sanitized bug reports / feature suggestions from the Kestrel desktop
 * app, mints a short-lived GitHub App installation token, and creates an issue
 * in danieledwardharrington/kestrel.
 *
 * Required Cloudflare Secrets (Settings -> Variables and Secrets):
 *   - GITHUB_APP_ID           Numeric GitHub App ID
 *   - GITHUB_INSTALLATION_ID  Numeric installation ID for this repository
 *   - GITHUB_PRIVATE_KEY      GitHub App private key PEM (PKCS#1 or PKCS#8)
 *
 * Optional plain-text Variables:
 *   - GITHUB_REPO_OWNER       Defaults to "danieledwardharrington"
 *   - GITHUB_REPO_NAME        Defaults to "kestrel"
 *
 * Optional binding (when deploying via wrangler.toml):
 *   - RATE_LIMITER            Cloudflare Rate Limiting binding
 */

const DEFAULT_OWNER = "danieledwardharrington";
const DEFAULT_REPO = "kestrel";
const GITHUB_API_BASE = "https://api.github.com";
const GITHUB_API_VERSION = "2022-11-28";
const USER_AGENT = "Kestrel-Feedback-Relay/1.0";

const MAX_REQUEST_BYTES = 16 * 1024;
const MAX_TITLE_LENGTH = 120;
const MAX_DESCRIPTION_LENGTH = 4000;
const MAX_REPRO_LENGTH = 2000;
const MAX_DIAGNOSTICS_LENGTH = 1000;

const RATE_LIMIT_WINDOW_MS = 10 * 60 * 1000; // 10 minutes
const RATE_LIMIT_MAX_REQUESTS = 5;
const RATE_LIMIT_MAX_TRACKED_IPS = 1000;

const TOKEN_REFRESH_SKEW_MS = 60 * 1000;

/** @type {Map<string, number[]>} */
const ipRequestLog = new Map();
/** @type {{ cacheKey: string, token: string, expiresAtMs: number } | null} */
let cachedToken = null;
/** @type {{ pem: string, key: CryptoKey } | null} */
let cachedSigningKey = null;

function jsonResponse(status, body, extraHeaders = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: {
      "Content-Type": "application/json; charset=utf-8",
      "Cache-Control": "no-store",
      ...extraHeaders,
    },
  });
}

function getClientIp(request) {
  return request.headers.get("CF-Connecting-IP") || "unknown";
}

function checkInIsolateRateLimit(ip, nowMs = Date.now()) {
  const cutoff = nowMs - RATE_LIMIT_WINDOW_MS;

  if (ipRequestLog.size >= RATE_LIMIT_MAX_TRACKED_IPS && !ipRequestLog.has(ip)) {
    for (const [trackedIp, timestamps] of ipRequestLog) {
      const recent = timestamps.filter((t) => t > cutoff);
      if (recent.length === 0) {
        ipRequestLog.delete(trackedIp);
      } else {
        ipRequestLog.set(trackedIp, recent);
      }
    }
    if (ipRequestLog.size >= RATE_LIMIT_MAX_TRACKED_IPS) {
      const oldestKey = ipRequestLog.keys().next().value;
      if (oldestKey !== undefined) {
        ipRequestLog.delete(oldestKey);
      }
    }
  }

  const timestamps = (ipRequestLog.get(ip) || []).filter((t) => t > cutoff);
  if (timestamps.length >= RATE_LIMIT_MAX_REQUESTS) {
    const retryAfterSec = Math.max(1, Math.ceil((timestamps[0] + RATE_LIMIT_WINDOW_MS - nowMs) / 1000));
    ipRequestLog.set(ip, timestamps);
    return { allowed: false, retryAfterSec };
  }

  timestamps.push(nowMs);
  ipRequestLog.set(ip, timestamps);
  return { allowed: true, retryAfterSec: 0 };
}

async function readJsonBodyWithLimit(request, maxBytes) {
  const contentLength = request.headers.get("Content-Length");
  if (contentLength !== null) {
    const parsedLength = Number(contentLength);
    if (Number.isFinite(parsedLength) && parsedLength > maxBytes) {
      return { error: "Payload too large.", status: 413 };
    }
  }

  if (!request.body) {
    return { error: "Request body is required.", status: 400 };
  }

  const reader = request.body.getReader();
  const chunks = [];
  let totalBytes = 0;

  try {
    while (true) {
      const { done, value } = await reader.read();
      if (done) {
        break;
      }
      totalBytes += value.byteLength;
      if (totalBytes > maxBytes) {
        await reader.cancel();
        return { error: "Payload too large.", status: 413 };
      }
      chunks.push(value);
    }
  } catch {
    return { error: "Failed to read request body.", status: 400 };
  }

  const combined = new Uint8Array(totalBytes);
  let offset = 0;
  for (const chunk of chunks) {
    combined.set(chunk, offset);
    offset += chunk.byteLength;
  }

  try {
    const text = new TextDecoder("utf-8", { fatal: true }).decode(combined);
    const data = JSON.parse(text);
    if (!data || typeof data !== "object" || Array.isArray(data)) {
      return { error: "Request body must be a JSON object.", status: 400 };
    }
    return { data };
  } catch {
    return { error: "Invalid JSON payload.", status: 400 };
  }
}

export function validatePayload(data) {
  if (!data || typeof data !== "object" || Array.isArray(data)) {
    return { error: "Request body must be a JSON object." };
  }

  const type = data.type;
  if (type !== "bug" && type !== "enhancement") {
    return { error: "Field 'type' must be 'bug' or 'enhancement'." };
  }

  if (typeof data.title !== "string") {
    return { error: "Field 'title' is required." };
  }
  const title = data.title.replace(/[\r\n]+/g, " ").trim();
  if (title.length === 0) {
    return { error: "Field 'title' is required." };
  }
  if (title.length > MAX_TITLE_LENGTH) {
    return { error: `Field 'title' must be ${MAX_TITLE_LENGTH} characters or fewer.` };
  }

  if (typeof data.description !== "string") {
    return { error: "Field 'description' is required." };
  }
  const description = data.description.trim();
  if (description.length === 0) {
    return { error: "Field 'description' is required." };
  }
  if (description.length > MAX_DESCRIPTION_LENGTH) {
    return { error: `Field 'description' must be ${MAX_DESCRIPTION_LENGTH} characters or fewer.` };
  }

  let reproductionSteps = null;
  if (type === "bug" && data.reproductionSteps !== undefined && data.reproductionSteps !== null) {
    if (typeof data.reproductionSteps !== "string") {
      return { error: "Field 'reproductionSteps' must be a string." };
    }
    const trimmed = data.reproductionSteps.trim();
    if (trimmed.length > MAX_REPRO_LENGTH) {
      return { error: `Field 'reproductionSteps' must be ${MAX_REPRO_LENGTH} characters or fewer.` };
    }
    reproductionSteps = trimmed.length > 0 ? trimmed : null;
  }

  const includeDiagnostics = data.includeDiagnostics === true;
  let diagnosticsText = null;
  if (includeDiagnostics && data.diagnosticsText !== undefined && data.diagnosticsText !== null) {
    if (typeof data.diagnosticsText !== "string") {
      return { error: "Field 'diagnosticsText' must be a string." };
    }
    const trimmed = data.diagnosticsText.trim();
    if (trimmed.length > MAX_DIAGNOSTICS_LENGTH) {
      return { error: `Field 'diagnosticsText' must be ${MAX_DIAGNOSTICS_LENGTH} characters or fewer.` };
    }
    diagnosticsText = trimmed.length > 0 ? trimmed : null;
  }

  return {
    submission: {
      type,
      title,
      description,
      reproductionSteps,
      includeDiagnostics,
      diagnosticsText,
    },
  };
}

function buildCodeFence(text) {
  let maxRun = 2;
  const matches = text.match(/`+/g);
  if (matches) {
    for (const run of matches) {
      if (run.length > maxRun) {
        maxRun = run.length;
      }
    }
  }
  return "`".repeat(maxRun + 1);
}

export function formatIssueBody(submission) {
  const sections = ["### Description", submission.description];

  if (submission.type === "bug" && submission.reproductionSteps) {
    sections.push("", "### Steps to Reproduce", submission.reproductionSteps);
  }

  if (submission.includeDiagnostics) {
    sections.push("", "### Diagnostics");
    if (submission.diagnosticsText) {
      const fence = buildCodeFence(submission.diagnosticsText);
      sections.push(fence, submission.diagnosticsText, fence);
    } else {
      sections.push("(none)");
    }
  }

  sections.push("", "---", "_Submitted via Kestrel in-app feedback._");
  return sections.join("\n");
}

function base64ToBytes(b64) {
  const binary = atob(b64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) {
    bytes[i] = binary.charCodeAt(i);
  }
  return bytes;
}

function bytesToBase64Url(bytes) {
  let binary = "";
  for (let i = 0; i < bytes.length; i++) {
    binary += String.fromCharCode(bytes[i]);
  }
  return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

function derLength(length) {
  if (length < 0x80) {
    return Uint8Array.of(length);
  }
  const bytes = [];
  let remaining = length;
  while (remaining > 0) {
    bytes.unshift(remaining & 0xff);
    remaining >>= 8;
  }
  return Uint8Array.of(0x80 | bytes.length, ...bytes);
}

function derWrap(tag, content) {
  const len = derLength(content.length);
  const out = new Uint8Array(1 + len.length + content.length);
  out[0] = tag;
  out.set(len, 1);
  out.set(content, 1 + len.length);
  return out;
}

function concatBytes(...arrays) {
  const total = arrays.reduce((sum, a) => sum + a.length, 0);
  const out = new Uint8Array(total);
  let offset = 0;
  for (const arr of arrays) {
    out.set(arr, offset);
    offset += arr.length;
  }
  return out;
}

/**
 * Converts a PEM-encoded RSA private key (PKCS#1 from GitHub OR PKCS#8) into
 * PKCS#8 DER bytes suitable for Web Crypto importKey("pkcs8", ...).
 */
export function pemToPkcs8Bytes(rawPem) {
  const normalized = rawPem.replace(/\\n/g, "\n").trim();

  if (normalized.includes("-----BEGIN PRIVATE KEY-----")) {
    const b64 = normalized
      .replace(/-----BEGIN PRIVATE KEY-----/, "")
      .replace(/-----END PRIVATE KEY-----/, "")
      .replace(/\s+/g, "");
    return base64ToBytes(b64);
  }

  if (normalized.includes("-----BEGIN RSA PRIVATE KEY-----")) {
    const b64 = normalized
      .replace(/-----BEGIN RSA PRIVATE KEY-----/, "")
      .replace(/-----END RSA PRIVATE KEY-----/, "")
      .replace(/\s+/g, "");
    const pkcs1Bytes = base64ToBytes(b64);

    // PKCS#8 PrivateKeyInfo ::= SEQUENCE {
    //   version INTEGER (0),
    //   algorithm AlgorithmIdentifier (rsaEncryption 1.2.840.113549.1.1.1, NULL),
    //   privateKey OCTET STRING (pkcs1Bytes)
    // }
    const version = Uint8Array.of(0x02, 0x01, 0x00);
    const rsaAlgorithmId = Uint8Array.of(
      0x30, 0x0d,
      0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x01,
      0x05, 0x00
    );
    const privateKeyOctetString = derWrap(0x04, pkcs1Bytes);
    return derWrap(0x30, concatBytes(version, rsaAlgorithmId, privateKeyOctetString));
  }

  throw new Error("Unsupported private key format. Expected a PKCS#1 or PKCS#8 PEM key.");
}

async function getSigningKey(privateKeyPem) {
  if (cachedSigningKey && cachedSigningKey.pem === privateKeyPem) {
    return cachedSigningKey.key;
  }

  const pkcs8 = pemToPkcs8Bytes(privateKeyPem);
  const key = await crypto.subtle.importKey(
    "pkcs8",
    pkcs8,
    { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" },
    false,
    ["sign"]
  );
  cachedSigningKey = { pem: privateKeyPem, key };
  return key;
}

export async function createAppJwt(appId, privateKeyPem, nowSec = Math.floor(Date.now() / 1000)) {
  const encoder = new TextEncoder();
  const header = bytesToBase64Url(encoder.encode(JSON.stringify({ alg: "RS256", typ: "JWT" })));
  const payload = bytesToBase64Url(
    encoder.encode(JSON.stringify({ iat: nowSec - 60, exp: nowSec + 540, iss: appId }))
  );
  const signingInput = `${header}.${payload}`;
  const key = await getSigningKey(privateKeyPem);
  const signature = new Uint8Array(
    await crypto.subtle.sign("RSASSA-PKCS1-v1_5", key, encoder.encode(signingInput))
  );
  return `${signingInput}.${bytesToBase64Url(signature)}`;
}

async function getInstallationToken(env, appId, installationId, privateKeyPem) {
  const cacheKey = `${appId}:${installationId}`;
  if (cachedToken && cachedToken.cacheKey === cacheKey && Date.now() < cachedToken.expiresAtMs - TOKEN_REFRESH_SKEW_MS) {
    return cachedToken.token;
  }

  const jwt = await createAppJwt(appId, privateKeyPem);
  const response = await fetch(`${GITHUB_API_BASE}/app/installations/${installationId}/access_tokens`, {
    method: "POST",
    headers: {
      Authorization: `Bearer ${jwt}`,
      Accept: "application/vnd.github+json",
      "X-GitHub-Api-Version": GITHUB_API_VERSION,
      "User-Agent": USER_AGENT,
    },
  });

  if (!response.ok) {
    console.error(`GitHub token exchange failed with status ${response.status}`);
    throw new Error("GitHub authentication failed.");
  }

  const data = await response.json();
  if (!data?.token || typeof data.token !== "string") {
    throw new Error("GitHub token response was missing a token.");
  }

  const expiresAtMs = data.expires_at ? Date.parse(data.expires_at) : Date.now() + 50 * 60 * 1000;
  cachedToken = {
    cacheKey,
    token: data.token,
    expiresAtMs: Number.isFinite(expiresAtMs) ? expiresAtMs : Date.now() + 50 * 60 * 1000,
  };
  return data.token;
}

async function createGitHubIssue(token, owner, repo, submission) {
  return fetch(`${GITHUB_API_BASE}/repos/${owner}/${repo}/issues`, {
    method: "POST",
    headers: {
      Authorization: `Bearer ${token}`,
      Accept: "application/vnd.github+json",
      "Content-Type": "application/json",
      "X-GitHub-Api-Version": GITHUB_API_VERSION,
      "User-Agent": USER_AGENT,
    },
    body: JSON.stringify({
      title: submission.title,
      body: formatIssueBody(submission),
      labels: [submission.type],
    }),
  });
}

export function resetCaches() {
  ipRequestLog.clear();
  cachedToken = null;
  cachedSigningKey = null;
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    if (request.method === "GET" && url.pathname === "/health") {
      return jsonResponse(200, { ok: true });
    }

    if (url.pathname !== "/" && url.pathname !== "/issues") {
      return jsonResponse(404, { error: "Not found." });
    }

    if (request.method !== "POST") {
      return jsonResponse(405, { error: "Method not allowed." }, { Allow: "POST" });
    }

    const appId = typeof env.GITHUB_APP_ID === "string" ? env.GITHUB_APP_ID.trim() : "";
    const installationId = typeof env.GITHUB_INSTALLATION_ID === "string" ? env.GITHUB_INSTALLATION_ID.trim() : "";
    const privateKeyPem = typeof env.GITHUB_PRIVATE_KEY === "string" ? env.GITHUB_PRIVATE_KEY.trim() : "";
    const owner = typeof env.GITHUB_REPO_OWNER === "string" && env.GITHUB_REPO_OWNER.trim()
      ? env.GITHUB_REPO_OWNER.trim()
      : DEFAULT_OWNER;
    const repo = typeof env.GITHUB_REPO_NAME === "string" && env.GITHUB_REPO_NAME.trim()
      ? env.GITHUB_REPO_NAME.trim()
      : DEFAULT_REPO;

    if (!/^\d+$/.test(appId) || !/^\d+$/.test(installationId) || !privateKeyPem) {
      return jsonResponse(503, { error: "Feedback relay is not configured yet." });
    }

    const clientIp = getClientIp(request);

    if (env.RATE_LIMITER && typeof env.RATE_LIMITER.limit === "function") {
      const { success } = await env.RATE_LIMITER.limit({ key: clientIp });
      if (!success) {
        return jsonResponse(429, { error: "Too many feedback submissions. Please try again later." });
      }
    }

    const rate = checkInIsolateRateLimit(clientIp);
    if (!rate.allowed) {
      return jsonResponse(
        429,
        { error: "Too many feedback submissions. Please try again later." },
        { "Retry-After": String(rate.retryAfterSec) }
      );
    }

    const contentType = (request.headers.get("Content-Type") || "").toLowerCase();
    if (!contentType.startsWith("application/json")) {
      return jsonResponse(415, { error: "Content-Type must be application/json." });
    }

    const bodyResult = await readJsonBodyWithLimit(request, MAX_REQUEST_BYTES);
    if (bodyResult.error) {
      return jsonResponse(bodyResult.status, { error: bodyResult.error });
    }

    const validation = validatePayload(bodyResult.data);
    if (validation.error) {
      return jsonResponse(400, { error: validation.error });
    }

    const { submission } = validation;

    try {
      let token = await getInstallationToken(env, appId, installationId, privateKeyPem);
      let ghResponse = await createGitHubIssue(token, owner, repo, submission);

      if (ghResponse.status === 401) {
        cachedToken = null;
        token = await getInstallationToken(env, appId, installationId, privateKeyPem);
        ghResponse = await createGitHubIssue(token, owner, repo, submission);
      }

      if (ghResponse.status === 429) {
        return jsonResponse(429, { error: "Feedback service is temporarily busy. Please try again later." });
      }

      if (!ghResponse.ok) {
        console.error(`GitHub issue creation failed with status ${ghResponse.status}`);
        return jsonResponse(502, { error: "Could not create the GitHub issue right now." });
      }

      const created = await ghResponse.json();
      if (!created?.html_url || typeof created.html_url !== "string") {
        return jsonResponse(502, { error: "GitHub returned an unexpected response." });
      }

      return jsonResponse(201, { url: created.html_url, number: created.number });
    } catch (err) {
      console.error("Feedback relay error:", err instanceof Error ? err.message : "unknown");
      return jsonResponse(502, { error: "Could not submit feedback right now." });
    }
  },
};
