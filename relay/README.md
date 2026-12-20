# Kestrel Feedback Relay (Cloudflare Worker)

A zero-dependency Cloudflare Worker that accepts bug reports and feature suggestions from Kestrel and opens GitHub issues in `danieledwardharrington/kestrel` using a repo-scoped GitHub App.

No secrets live in this repository or in the Kestrel binary.

## Dashboard Setup (No CLI Required)

### 1. Create and install the GitHub App

1. On GitHub, go to **Settings → Developer settings → GitHub Apps → New GitHub App**.
2. Fill in:
   - **GitHub App name:** globally unique, e.g. `kestrel-feedback-bot` (issues will be authored by `<name>[bot]`).
   - **Homepage URL:** `https://github.com/danieledwardharrington/kestrel`
   - **Webhook:** uncheck **Active**.
3. Under **Permissions → Repository permissions**:
   - **Issues:** **Read and write**
   - Leave all other permissions at **No access**.
4. Under **Where can this GitHub App be installed?**: select **Only on this account**.
5. Click **Create GitHub App**.
6. Copy the **App ID** (numeric).
7. Under **Private keys**, click **Generate a private key** to download the `.pem` file.
   *(Do not commit this file or share it in chat — `worker.js` accepts GitHub's `.pem` directly without needing `openssl`.)*
8. Click **Install App** in the left sidebar → **Install** next to your account → **Only select repositories** → select `danieledwardharrington/kestrel` → **Install**.
9. Copy the numeric **Installation ID** from the browser URL:
   `https://github.com/settings/installations/<INSTALLATION_ID>`

### 2. Create the Cloudflare Worker in the dashboard

1. Sign in to the [Cloudflare dashboard](https://dash.cloudflare.com/).
2. In the left sidebar, go to **Workers & Pages** → **Create**.
3. Choose **Start with Hello World!** (under Workers), name it `kestrel-feedback-relay`, and click **Deploy**.
4. Click **Edit code**.
5. Replace the entire default code with the contents of [`worker.js`](./worker.js) and click **Deploy**.

### 3. Add the encrypted Secrets in the dashboard

1. Exit the code editor back to the Worker page.
2. Go to **Settings → Variables and Secrets**.
3. Click **Add**, set **Type** to **Secret**, and add these three secrets one by one:
   - `GITHUB_APP_ID` → your numeric App ID
   - `GITHUB_INSTALLATION_ID` → your numeric Installation ID
   - `GITHUB_PRIVATE_KEY` → the full contents of the downloaded `.pem` file (including the `-----BEGIN ...-----` and `-----END ...-----` lines)
4. Click **Deploy** to apply the secrets.
5. Delete the downloaded `.pem` file from your computer if you don't need a backup (you can always generate a new key in GitHub App settings).

### 4. Test it and wire up Kestrel

1. Open `https://<your-worker-url>/health` in your browser — you should see `{"ok":true}`.
2. Copy your Worker base URL (e.g. `https://kestrel-feedback-relay.<subdomain>.workers.dev`) and set `GitHubIssueService.DefaultRelayEndpoint` in `Services/GitHubIssueService.cs` (or share the URL so it can be wired in).

## Endpoints

- `GET /health` → `200 {"ok":true}`
- `POST /` or `POST /issues` (`Content-Type: application/json`, max 16 KB):
  - Request body:
    ```json
    {
      "type": "bug",
      "title": "Short summary",
      "description": "What happened",
      "reproductionSteps": "Optional (bug only)",
      "includeDiagnostics": true,
      "diagnosticsText": "Optional diagnostic text"
    }
    ```
  - Valid `type` values: `"bug"` or `"enhancement"`. Any caller-supplied `owner`, `repo`, or `labels` fields are ignored.
  - Success: `201 {"url":"https://github.com/danieledwardharrington/kestrel/issues/123","number":123}`
  - Errors: `400`, `404`, `405`, `413`, `415`, `429`, `502`, `503` with `{"error":"..."}`

## Notes on Rate Limiting

- `worker.js` enforces a best-effort in-isolate limit of **5 requests per IP per 10 minutes** plus strict payload size/length limits.
- Because Cloudflare isolates are ephemeral and per-edge-location, if you ever see abuse and want stronger global limits, deploy with `wrangler` using the commented `[[ratelimits]]` binding in [`wrangler.toml`](./wrangler.toml) or front the Worker with a custom domain and Cloudflare WAF / Turnstile.
