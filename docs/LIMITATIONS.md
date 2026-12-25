# Limits and restrictions

Everything below is a real limit of the current build. Nothing here is assumed to be "obvious".

## Hard limits enforced in code

| Limit | Value | Where |
|---|---|---|
| Prompt length | 20,000 characters | server and on-device engine |
| HTTP request body | 256 KB | server (Kestrel) |
| Clarification rounds per session | 6 | server and on-device |
| Questions per round | 8 | server and on-device |
| Answer length | 4,000 characters | server and on-device |
| Default confidence threshold | 95% (adjustable 50 to 99 per session) | server and on-device |
| Model calls per user | 20 per minute (configurable) | server |
| Lint and sign-in per IP address | 60 per minute (configurable) | server |
| Web sign-in cookie lifetime | 12 hours, sliding | server |
| Sign-in token age accepted by the web login | 5 minutes | server |
| Sessions kept on the device (device-only mode) | newest 100 per account | mobile |
| Server sessions cached for offline viewing | newest 30 per account | mobile |
| Cloud Run instances | at most 3 (deploy script; raise if needed) | deployment |
| Cloud Run request timeout | 15 minutes | deployment |

## Online vs offline

| Feature | Web, online | Mobile, online | Mobile, no connection | Web, no connection |
|---|---|---|---|---|
| Instant lint | ✅ | ✅ (on device) | ✅ | ❌ |
| Analysis and questions | ✅ Gemini | ✅ Gemini | ✅ on-device rule-based engine | ❌ |
| Rewrite | ✅ Gemini | ✅ Gemini | ✅ on-device, template-based | ❌ |
| Web research (with permission) | Off by default (see below) | Off by default | ❌ shown as "not verified" | ❌ |
| History | ✅ | ✅ | ✅ saved copies (read-only) plus device sessions | ❌ |
| Sign-in | ✅ | ✅ | ✅ if already signed in; device-only mode needs no account | ❌ |

What the offline column means in practice:

- **The on-device engine is heuristic, not an AI model.**
  - It finds the same lint issues as the server and asks questions about missing dimensions: objective, audience, format, length, success criteria, and so on.
  - Its rewrite assembles your prompt and answers into a structured template.
  - It cannot reason about your topic the way Gemini does.
  - It produces identical scores to the server's offline engine; 15 shared test cases check this.
- **Sessions created offline stay on that device.** They are not uploaded when the connection returns, and they don't appear in the web app. They are tagged "On this device".
- **Server sessions are read-only offline.** To answer questions or rewrite, you need the connection back.
- **The mode is chosen in Settings → Connection:**
  - **Automatic**: use the server, and fall back to the device when the server can't be reached;
  - **Server only**: show an error instead of falling back;
  - **This device only**.
- **"Use offline on this device only"** on the sign-in screen needs no account and no internet connection, ever. Nothing is synced. Signing out deletes that data.
- **The web app (Blazor Server) needs a live connection to its server.** If the connection drops, the page shows a reconnect banner.
  - You *can* run the whole web app without internet on your own computer: developer mode with the offline engine, the file store and no sign-in, using `dotnet run`. But Firebase sign-in and Gemini both need internet.

## Account and data

- **Guest (anonymous) accounts are lost when you sign out** or uninstall. Firebase gives a new guest id the next time. Upgrading a guest to a Google or email account is not implemented.
- **Deleting a Firebase user does not delete their Firestore sessions automatically.** Remove `users/{uid}` in the console, or add a cleanup function.
- **There is no in-app account deletion.** The app stores can require it: Google Play requires an account-deletion path for apps with sign-in. Add it before publishing to the stores.
- **There is no data export.** Sessions can be copied from the rewrite view.
- **Disabling a user** stops new sign-ins at once, but a web cookie that was already issued keeps working for up to 12 hours.

## Security trade-offs (also in SECURITY.md)

- On-device data (cached server sessions, offline sessions) is stored in `shared_preferences`, which **is not encrypted**. Anyone with access to an unlocked, rooted or jailbroken device, or to an unencrypted backup, could read prompts.
- There is no Firebase App Check.
- CSP allows inline *styles*, because Blazor needs them. Inline *scripts* are blocked.

## Model and content

- **Free Gemini allowance.** Google's free tier has per-minute and per-day request limits. When they run out, the server answers with the rule-based engine and labels the rewrite `fallback: AI engine unavailable`; the AI-quality answers return when the allowance resets. Google sets and changes the limits; check them in Google AI Studio.
- **Privacy on the free tier.** Prompts and answers are sent to Google. On the free tier Google may use them to improve its products, and the app says so on every web page and in mobile Settings. Don't enter confidential information. "Device" mode on mobile sends nothing.
- **The key must stay free.** Create it in a Google project with **no billing**. A key from a billing-enabled project, such as the Firebase project itself, would be on the paid tier.
- **Busy free models.** Google's free models are sometimes overloaded (HTTP 503 "high demand") or slow. The server then tries the next model in `Gemini:FallbackModels` (default `gemini-helium`, also free) and only falls back to the rule-based engine when all of them fail. Each try waits at most `Gemini:TimeoutSeconds` (90), so a fully failed request can take up to about 3 minutes. The rewrite's engine label shows which model answered.
- **Model names change.** Google retires models. If the configured model disappears, calls fail (and fall back to the rule-based engine) until `Gemini:Model` is updated.
- Gemini can **block** a prompt it judges unsafe. The app shows "prompt refused"; this is not passed to the rule-based engine.
- Model output can be wrong. The confidence gate and disclosed assumptions reduce silent guessing but do not guarantee correctness.
- **Web research is off by default** (`Gemini:EnableResearch`). Google Search grounding has its own free allowance and rules on how search results must be shown, which I have not reviewed. With it off, prompts that depend on current facts are rewritten with a note that time-sensitive facts were not verified.
- Without a Gemini key, the *server* also uses the rule-based engine (health shows `"engine":"offline-heuristic"`).

## Platforms

- **Tested here:**
  - .NET tests (87), Flutter tests (34), the analyzers, and the Flutter **web** build;
  - the Blazor web app in Chromium.
- **Not tested here:**
  - native Android and iOS builds;
  - real Firebase sign-in, and the live Gemini API;
  - the deploy scripts against a real Google Cloud project.
  - These need a device, accounts and keys. Do them during go-live; see DEPLOYMENT.md.
- The Flutter app can be built for the web, but the deploy scripts do not publish it; the Blazor app is the web client. If you host the Flutter web build too, add its origin to `Cors:Origins`.
- iOS builds need a Mac with Xcode, and store publishing needs paid developer accounts.

## Hosting

### Free route (Spark + Render), in use

- **The server sleeps** after 15 minutes without traffic and takes about a minute to wake. Render shows a loading page meanwhile.
- **Render may restart a free server at any time.** Open web pages lose their live connection and must be reloaded; saved sessions are kept in Firestore.
- **750 free instance hours a month** per Render account; enough for this one service. A second always-busy free service would exhaust them.
- **Monthly free bandwidth and build minutes.** Without a payment method on Render, going over suspends free services until the next month instead of billing. Every push to `main` triggers a build.
- **Firestore is reached with a service-account key** (a long-lived secret) instead of Google's keyless identity, because the server isn't on Google Cloud. It is limited to the *Cloud Datastore User* role. See SECURITY.md.
- **Spark quotas** (Firestore reads, writes and storage per day; Auth sign-ups) are small but far above what ~11 users need. Over a quota, Firestore refuses requests until the daily reset; it can't bill.
- **Per-IP rate limiting behind Render** uses the last `X-Forwarded-For` entry. If Render's front end adds more than one hop, all users may appear to share one address and share the per-IP limit. Per-user limits are unaffected. Check the logs after going live.
- These Render limits come from render.com/docs/free, checked on 2026-12-18. Render can change them.

### Google Cloud route (Blaze + Cloud Run)

- **Firebase Hosting can't run the C# server.** The server runs on Cloud Run in the same Firebase project, and `PROJECT.web.app` redirects to it. See DEPLOYMENT.md for the reasons.
  - The specific Hosting-rewrite limits named there (60-second timeout, no WebSockets, only the `__session` cookie passed through) are from my knowledge. I could not re-check them against firebase.google.com from the build environment, so verify them if you plan to change this design.
- **Behind Cloud Run, the per-IP rate limit** relies on the `X-Forwarded-For` header from Google's front end. Check in production logs that client IPs appear as expected.
- Cloud Run with `min-instances 0` starts **cold** after idle periods: the first request can take a few seconds. Set `--min-instances 1` to avoid that (this costs money).
- Session affinity is "best effort". If an instance is replaced, open web pages reconnect, and unsaved typing in a form can be lost. Saved sessions are never lost.
