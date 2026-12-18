# Security

This page lists what PromptForge does to protect users and the operator, and what it does **not** do. The gaps are in [LIMITATIONS.md](LIMITATIONS.md) as well.

## Reporting a vulnerability

Please don't open a public issue. Contact the maintainer, Tyran Meyer, through the contact details on their GitHub profile.

## Secrets

- The **Gemini API key** is the only real secret.
  - It is sent to Google in a request header, never in the URL, so it cannot appear in request logs.
  - In production it lives in Google Secret Manager. Only the Cloud Run runtime service account can read it.
  - Locally it lives in `dotnet user-secrets` or an environment variable.
  - It is never sent to a client, and never logged.
- On the **free route (Render)**, the server needs a **service-account key** to reach Firestore:
  - it is a dedicated account with only the *Cloud Datastore User* role;
  - it is stored only as a secret environment variable in Render (`Firebase__ServiceAccountJson`), never in the repo or a file in the image;
  - it can be revoked at any time in Google Cloud console (IAM & Admin → Service Accounts → Keys);
  - the Gemini key is likewise a Render secret (`GEMINI_API_KEY`).
  Keys are a weaker pattern than Cloud Run's keyless identity. Rotate the key if it may have leaked, and delete downloaded copies.
- Firebase web/app identifiers (`apiKey`, `appId`, project id) are public by design. Security comes from sign-in, server checks and Firestore rules.
- `.gitignore` excludes `.env` files, service-account JSON, `google-services.json`, `GoogleService-Info.plist`, `.firebaserc` and dart-define files.
- CI and deploy use **Workload Identity Federation**: no Google key is stored in GitHub. Checkout runs with `persist-credentials: false`.

## Authentication and sessions

| | Mechanism |
|---|---|
| Mobile → API | Firebase ID token as a Bearer token. Signature, issuer `securetoken.google.com/<project>`, audience and expiry are validated with Google's signing keys. |
| Web | Firebase JS SDK signs in → `POST /auth/session` with the ID token → server validates it and issues its own cookie. |

The web cookie:
- is called `__Host-pf_session`: the `__Host-` prefix forces Secure, path `/` and no Domain attribute;
- is **HttpOnly** and **SameSite=Strict**;
- expires after 12 hours (sliding);
- is encrypted with ASP.NET Core Data Protection. The keys are stored in Firestore, so all instances and restarts share them.

`/auth/session` also:
- accepts only ID tokens from a sign-in in the **last 5 minutes** (the `auth_time` claim), so a stolen old token cannot be turned into a 12-hour cookie;
- rejects requests whose `Origin` (or `Referer`) is another site (403), which blocks login CSRF;
- is rate-limited per IP.

`/auth/logout` is a POST with the same origin check.

The development sign-in (everyone is `local-dev-user`) works **only** when the environment is `Development` **and** no Firebase project is configured. In production the server refuses to start without Firebase settings.

## Authorization

- Every session is stored under the signed-in user's uid (`users/{uid}/sessions/{id}`), and every repository call takes the uid from the validated token.
- Asking for another user's session returns 404, not 403, so ids can't be probed.
- Firestore rules:
  - deny all client writes;
  - allow reads only of `users/{uid}/...` by that uid;
  - deny everything else, including the `_system` collection that holds data-protection keys.
- The server writes with its service account, which has only `roles/datastore.user`.

## Web hardening

These headers are set on every response (see `Security/SecurityHeaders.cs`):

- **Content-Security-Policy:**
  - `default-src 'self'`;
  - scripts only from the app, `www.gstatic.com` and `apis.google.com` (the Firebase SDK). There are **no inline scripts**; `ImportMap` was removed for this reason.
  - `connect-src` only to the app and Google's identity endpoints;
  - `frame-src` only to the Firebase auth domain and accounts.google.com;
  - `frame-ancestors 'none'`, `object-src 'none'`, `base-uri 'self'`, `form-action 'self'`.
  - Styles allow `'unsafe-inline'`, because Blazor sets inline styles.
- `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`.
- `Permissions-Policy` denies camera, microphone, geolocation and payment.
- `Cross-Origin-Opener-Policy: same-origin-allow-popups`, needed for the Google sign-in popup.
- `Cache-Control: no-store` on `/api` and `/auth`.
- HSTS and HTTPS redirection outside Development.
- Blazor antiforgery is on for forms.
- After sign-in, redirects go only to local paths (no open redirect).

## API hardening

- Request bodies are capped at 256 KB, and prompts at 20,000 characters.
- There are caps on question count, answer length and rounds (see LIMITATIONS).
- Rate limits:
  - model calls per user: `RateLimits:ModelCallsPerMinute`, default 20;
  - unauthenticated endpoints (lint, sign-in) per IP: `RateLimits:AnonymousPerMinute`, default 60.
- CORS is off unless `Cors:Origins` is set. When set, it allows only the listed origins, the `GET/POST/DELETE` methods and the `Authorization/Content-Type/Accept` headers.
- The OpenAPI document is published only in Development, unless `OpenApi:Enabled=true`.
- Errors are RFC 9457 problem responses with no stack traces outside Development.
- `ForwardedHeaders` trusts one proxy hop (Cloud Run's front end).
- The file store (self-hosted only) hashes owner ids into folder names and accepts only `[A-Za-z0-9_-]` session ids, so path traversal is impossible. The tests cover this.

## Prompt-injection resistance

- The prompt being analysed is XML-escaped, wrapped in tags, and described to the model as data.
- The model's output is parsed with structured outputs (a JSON schema), never executed.
- Web search runs only after the user grants permission for that session.

## Mobile

- Release builds:
  - ignore any saved server address and use only the build-time `API_BASE_URL`;
  - refuse non-HTTPS addresses before sending anything, so a token is never sent in clear text.
  - Plain `http` is allowed only for localhost and emulator addresses in debug builds.
- Firebase Auth stores its tokens in the platform's secure storage (that is the SDK's behaviour).
- **The app's own cached sessions are in `shared_preferences`, which is not encrypted.** Each account's data is keyed separately and wiped on sign-out. See LIMITATIONS.

## Supply chain

- CI fails if `dotnet list package --vulnerable --include-transitive` finds anything.
- Packages are pinned by version. GitHub Actions are pinned to major versions.
- Recommended: turn on GitHub **Dependabot alerts** and **secret scanning** in the repository settings.

## Not done (consider before a large launch)

- **Firebase App Check.** It would prove that requests come from your real app or site.
- **Immediate session revocation.** A web cookie stays valid until it expires (at most 12 hours) after the account is disabled in Firebase. Mobile ID tokens expire within an hour.
- **Encryption of the data-protection keys with Cloud KMS.** Firestore encrypts them at rest, and only the server can read them.
- **Encrypting on-device data.**
- **An external penetration test.**
