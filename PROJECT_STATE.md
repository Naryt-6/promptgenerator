# Project state

The living status of PromptForge. Update it whenever something below changes. The machine-readable identity (name, developer, app id, repository) is in [`project.json`](project.json). Change it with `tool/rename.py`, not by hand.

| | |
|---|---|
| Developer and owner | Tyran Meyer |
| Status | **Live** at https://promptforge-04s8.onrender.com (Render free plan, Frankfurt; Firebase Spark). |
| Last updated | 2026-12-25 |

## Components

| Component | State | Tests |
|---|---|---|
| Server: domain, workflow, confidence gate (`server/src/PromptForge.Core`) | Done | xUnit |
| Server: Gemini engine with rule-based fallback, Firestore store (`PromptForge.Infrastructure`) | Done. Not yet run against the real Gemini API (needs a key). | Unit tests with a fake Gemini; end-to-end fallback test |
| Server: REST API, Blazor web app, auth, security headers (`PromptForge.Web`) | Done | End-to-end API and security tests |
| Mobile app (`mobile/`) | Done. Online, auto-fallback and device-only modes. | 34 Flutter tests, including engine parity |
| On-device engine (`mobile/lib/offline`) | Done. Identical scores to the server's offline engine. | 15 shared fixtures (`shared/engine-fixtures.json`) |
| Firebase rules and indexes (`firebase/`) | Done | Not tested with the emulator in CI |
| Deployment, free route (`render.yaml`, `docs/DEPLOY-FREE.md`) | **Deployed.** Health check reports engine `gemini-4-hydrogen`, store `firestore`, Firebase Auth on. | Checked live on 2026-12-25 |
| Deployment, Blaze route (`deploy/`, `.github/workflows/deploy.yml`) | Written and shellchecked | Not run against a real project; not the route in use |
| Docs | Done | — |

## How the pieces connect

- The **Blazor web app** and the **Flutter app** use the same server, the same Firebase Auth project and the same Firestore data. A session started on one appears on the other for the same account. This was checked locally: sessions created in the web app showed in the mobile app.
- The mobile app can open a server session in the web app ("Copy web app link").
- Offline, the mobile app runs a Dart port of the server's rule-based engine.

## Decisions

| Date | Decision | Why |
|---|---|---|
| 2026-12 | The confidence gate is enforced in code (lower of model and rubric; capped while required questions are open) | A model's self-reported confidence can't be trusted alone |
| 2026-12 | Blazor Interactive Server for the web app | One C# codebase; the server calls the domain service directly |
| 2026-12 | The server runs on **Cloud Run** in the Firebase project; Firebase Hosting only redirects | Hosting can't run C#. Hosting rewrites don't suit Blazor Server (timeouts, WebSockets, cookies). |
| 2026-12 | Offline mobile engine is a Dart port, kept in step by shared JSON fixtures | Works with no network; drift is caught by tests on both sides |
| 2026-12 | Device sessions are not synced to the server | Keeps offline simple and private; avoids merge conflicts |
| 2026-12 | Data-protection keys are stored in Firestore | Cookies stay valid across instances and restarts with no extra service |
| 2026-12 | Docs are required by the compilers (C# CS1591 as an error, Dart `public_member_api_docs`) | Comments can't silently fall behind on public code |
| 2026-12 | Gemini (free tier) replaces Claude; rule-based engine as automatic fallback | Zero running cost for the owner and users; over the free limit Google refuses calls instead of charging |
| 2026-12 | Blaze plan, region `us-central1`, image and source cleanup in the deploy script | Server code needs Blaze; staying inside free allowances keeps the cost at $0 |
| 2026-12 | Gemini web research off by default | Separate free allowance and display rules for Google Search results; not yet reviewed |
| 2026-12-18 | **Free route: Firebase Spark + Render free web service** replaces Blaze + Cloud Run | Blaze needs a card and a temporary $50 hold. Render's free plan needs no card and suspends instead of billing. Trade-offs: the server sleeps when idle, and Firestore is reached with a least-privilege service-account key. |
| 2026-12 | App id `com.tyranmeyer.promptforge` | Identifies the developer; changeable with `tool/rename.py` before the first store release |

## Known limits

See [docs/LIMITATIONS.md](docs/LIMITATIONS.md) for the full list. The most important:
- on-device data is not encrypted;
- offline sessions don't sync;
- there is no in-app account deletion (required by Google Play);
- there is no App Check.

## Next steps

1. ~~Push to GitHub under Tyran Meyer's account~~ Done: https://github.com/Naryt-6/promptgenerator.
2. ~~Go live~~ Done on 2026-12-25. Still to check: sign-in from the live site (Authorized domains), Google sign-in provider, one full refinement session.
3. Run on real Android and iOS devices with Firebase. Check Google sign-in (SHA-1 and the iOS URL scheme).
4. Run one live Gemini session and check structured output, the fallback message and refusal handling.
5. Before store release:
   - account deletion;
   - privacy policy page;
   - store listings;
   - App Check;
   - encrypted on-device storage (for example `flutter_secure_storage` for the cache key).
6. Optional:
   - sync device sessions to the account when back online;
   - upgrade guest accounts to Google or email accounts;
   - a Firestore emulator test in CI.
