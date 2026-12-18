# PromptForge

**Diagnose, clarify and rewrite prompts for LLMs and generative media models.**

PromptForge reviews a prompt you plan to give a text LLM, a code model, a multimodal model, or an image, audio or video generator. It finds ambiguity and missing constraints, asks only the questions whose answers would change the result, and rewrites the prompt once it understands your goal well enough. It never guesses silently: every gap and assumption is shown to you.

It has a **C# / ASP.NET Core** backend with a **Blazor** web app, a **Flutter** mobile app, **Firebase** Authentication and Firestore, and Google's **Gemini** (free tier) for the analysis, with a built-in rule-based engine as a fallback. The web and mobile apps share one API, one sign-in and one data store, so a session started on one continues on the other. The mobile app also works **offline** with an on-device engine.

Built by **Tyran Meyer**.

[![CI](../../actions/workflows/ci.yml/badge.svg)](../../actions/workflows/ci.yml)

| Web | Mobile |
|---|---|
| ![Clarifying questions on the web](docs/screenshots/web-questions.png) | ![Clarifying questions on mobile](docs/screenshots/mobile-questions.png) |

## How it works

```mermaid
flowchart LR
    A[Prompt] --> B[Instant lint<br/>rule-based, local]
    B --> C[Analyse<br/>Gemini, structured output]
    C --> D{Confidence ≥ threshold<br/>and no required<br/>questions open?}
    D -- no --> E[Clarifying questions]
    E -- answers --> C
    E -- skip / proceed --> G{Material<br/>assumptions?}
    G -- approved --> H
    D -- yes --> F{Needs current<br/>information?}
    F -- permission granted --> R[Web research] --> H[Rewrite]
    F -- not needed / declined --> H
    H --> I[Rewritten prompt + variants<br/>rationale · assumptions<br/>unresolved items · suggestions]
```

1. **Instant lint.** Twelve deterministic rules (vague quantities, subjective adjectives, missing format or length, dangling references, unfilled placeholders, conflicting length cues, time-sensitive wording…) run as you type, with no model call.
2. **Analysis.** Gemini scores the prompt on eight dimensions (objective, role, context, inputs, constraints, output format, success criteria, modality parameters), lists concrete issues with the exact excerpt, and asks consolidated, ranked clarifying questions with suggested answers.
3. **The confidence gate is enforced in code, not in the prompt.** The model's self-reported confidence is not trusted on its own. The *effective* confidence is the lower of the model's figure and a weighted coverage rubric, and it is capped below the threshold while any required question is open. A rewrite is refused (HTTP 409) until the gate passes.
4. **Strict mode.** Every question becomes required, blank or skipped answers are rejected, no assumptions are proposed, and you can never force a rewrite.
5. **Proceeding with gaps (non-strict).** You can skip questions or proceed early. Skipped items are recorded as *declined* and are never guessed. Any assumption that would materially change the result needs your explicit approval first.
6. **External information needs permission.** If the prompt depends on current facts (versions, prices, recent events), PromptForge asks before using web search, then lists the sources it used. If you decline, the result says that time-sensitive facts were not verified. Web research uses Gemini's Google Search grounding and is **off by default** (`Gemini:EnableResearch`); while it is off, the result always carries that note.
7. **Rewrite.** You get the rewritten prompt plus alternate versions optimised for text-only, multimodal and media-generation models (where relevant), a short rationale, the disclosed assumptions, the unresolved items, and specific suggestions for getting better results.

The full behavioural specification is in [docs/PROMPT-ENGINE.md](docs/PROMPT-ENGINE.md).

## Architecture

```mermaid
flowchart TB
    subgraph Clients
        W[Blazor web UI<br/>Interactive Server]
        M[Flutter app<br/>Android · iOS<br/>+ on-device engine for offline]
    end
    subgraph Server["ASP.NET Core (.NET 10)"]
        API[REST API /api/v1<br/>OpenAPI · ProblemDetails · rate limiting]
        SVC[RefinementService<br/>workflow rules · confidence gate]
        LINT[PromptLinter]
        ENG[IPromptIntelligence]
    end
    FA[(Firebase Auth)]
    FS[(Cloud Firestore)]
    CL[Gemini API<br/>free tier]

    M -- Firebase ID token --> API
    W -- session cookie --> SVC
    API --> SVC
    SVC --> LINT
    SVC --> ENG
    ENG -- structured outputs<br/>falls back to rule-based --> CL
    SVC --> FS
    M -. sign in .-> FA
    W -. sign in .-> FA
```

| Project | Purpose |
|---|---|
| `server/src/PromptForge.Core` | Domain model, workflow rules, linter, confidence calculator, offline engine. No external dependencies. |
| `server/src/PromptForge.Infrastructure` | Gemini engine (REST `generateContent` with a JSON schema), automatic fallback to the rule-based engine, and the Firestore repository. |
| `server/src/PromptForge.Web` | ASP.NET Core host: REST API for the mobile app, Blazor web UI, Firebase auth (JWT bearer and cookie). |
| `server/tests/PromptForge.Tests` | xUnit tests: workflow rules, linter, confidence gate, prompt rendering, wire format, end-to-end API. |
| `mobile/` | Flutter client (Provider, `http`, Firebase Auth) with an offline Dart port of the engine. |
| `shared/` | Engine test fixtures that both the C# and Dart test suites must match. |
| `firebase/` | Firestore security rules, indexes, Hosting redirect. |
| `deploy/` | Scripts to set up Google Cloud and deploy to Cloud Run and Firebase (Blaze route). |
| `render.yaml` | Render Blueprint for the free route. |
| `tool/rename.py` | Renames the app, app id, developer or repository everywhere (reads `project.json`). |

More detail in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Current status and decisions: [PROJECT_STATE.md](PROJECT_STATE.md).

## Offline use

| | Online | No connection |
|---|---|---|
| Mobile | Gemini analysis via the server | On-device rule-based engine: lint, questions, confidence gate and rewrite. Saved copies of server sessions stay readable. |
| Web | Full app | Needs its server (Blazor Server). Self-hosted developer mode runs with no internet. |

In **Settings → Connection** you choose Automatic (fall back to the device when the server can't be reached), Server only, or This device only. "Use offline on this device only" on the sign-in screen needs no account. Sessions made on the device stay on the device. Full details: [docs/LIMITATIONS.md](docs/LIMITATIONS.md).

## Run it locally in two minutes (no accounts needed)

Without a Gemini key or a Firebase project, the server starts in **developer mode**: a rule-based offline engine, in-memory storage and no sign-in. It runs the whole workflow, so you can try the app straight away.

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download), and [Flutter](https://docs.flutter.dev/get-started/install) (stable) for the mobile app.

```bash
cd server
dotnet run --project src/PromptForge.Web
```

Open http://localhost:5080. The API is described at http://localhost:5080/openapi/v1.json. In Development, sessions are saved to `server/src/PromptForge.Web/App_Data/sessions` (git-ignored), so they survive restarts.

Mobile app against the same server (Android emulator):

```bash
cd mobile
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5080
```

On the iOS simulator use `http://localhost:5080`; on a physical device use your computer's LAN address.

### Use Gemini for AI-quality analysis (free)

Create a free key in [Google AI Studio](https://aistudio.google.com/), in a Google Cloud project with **no billing attached**, so it stays on the free tier (see [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md), step 4). Store it with user secrets; it is never committed:

```bash
cd server/src/PromptForge.Web
dotnet user-secrets set "Gemini:ApiKey" "<your-key>"
```

Or set the `GEMINI_API_KEY` environment variable. The model and thinking levels are in `appsettings.json` under `Gemini` (default model: `gemini-4-hydrogen`). If Gemini is unreachable or the free allowance is used up, the server answers with the rule-based engine and labels the result.

## Firebase setup (authentication and storage)

1. Create a project in the [Firebase console](https://console.firebase.google.com/).
2. **Authentication → Sign-in method:** enable Google, Email/Password and Anonymous.
3. **Firestore Database:** create a database in production mode, then deploy the rules:
   ```bash
   cd firebase
   cp .firebaserc.example .firebaserc   # put your project id in it
   firebase deploy --only firestore
   ```
4. **Server credentials:** the server uses Google Application Default Credentials. Locally, run `gcloud auth application-default login`; on Cloud Run, the service account needs the *Cloud Datastore User* role. Outside Google Cloud (for example on Render), put a service-account key's JSON in the secret setting `Firebase__ServiceAccountJson`.
5. **Configure the server** (user secrets, environment variables or `appsettings.json`). These identifiers are public; they are not secrets:
   ```bash
   dotnet user-secrets set "Firebase:ProjectId" "<project-id>"
   dotnet user-secrets set "Firebase:WebApiKey" "<web-api-key>"
   dotnet user-secrets set "Firebase:AppId" "<web-app-id>"
   ```
6. **Configure the mobile app.** Register Android and iOS apps in the Firebase console, then pass the values at build time (see [mobile/README.md](mobile/README.md)):
   ```bash
   flutter run --dart-define=USE_FIREBASE=true \
     --dart-define=API_BASE_URL=https://your-server \
     --dart-define=FIREBASE_PROJECT_ID=... --dart-define=FIREBASE_API_KEY=... \
     --dart-define=FIREBASE_MESSAGING_SENDER_ID=... \
     --dart-define=FIREBASE_ANDROID_APP_ID=... --dart-define=FIREBASE_IOS_APP_ID=...
   ```

Once `Firebase:ProjectId` is set, every API call requires a valid Firebase ID token, and each user can only see their own sessions. Outside the Development environment the server refuses to start without it.

## Go live

There are two routes:

| Route | Guide | Plan | Card |
|---|---|---|---|
| **Free** (in use) | **[docs/DEPLOY-FREE.md](docs/DEPLOY-FREE.md)** | Firebase Spark + Render free web service (`render.yaml`) | None |
| Google Cloud | [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) | Firebase Blaze + Cloud Run | Required (Google places a temporary hold) |

The free route is done entirely in web consoles, so it works from a phone. The server sleeps after 15 minutes without visitors and takes about a minute to wake.

The Google Cloud route, in short:

```bash
PROJECT_ID=<id> ./deploy/setup-gcp.sh
```

```bash
PROJECT_ID=<id> FIREBASE_WEB_API_KEY=<key> FIREBASE_WEB_APP_ID=<app id> ./deploy/deploy.sh
```

- The server runs on **Cloud Run** in your Firebase project; Firebase Hosting can't run C#.
- Firestore, Auth and the Hosting page are deployed with the Firebase CLI.
- The Gemini key lives in Secret Manager.

## API

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/v1/health` | Liveness, plus which engine and store are in use |
| `POST` | `/api/v1/lint` | Instant rule-based checks (no model call) |
| `GET` | `/api/v1/sessions` | The caller's sessions, newest first |
| `POST` | `/api/v1/sessions` | Start: lint and analyse a prompt |
| `GET` | `/api/v1/sessions/{id}` | One session |
| `POST` | `/api/v1/sessions/{id}/answers` | Answer questions and/or grant or deny external sources; re-analyses |
| `POST` | `/api/v1/sessions/{id}/rewrite` | Generate the rewrite (`force`, `acceptAssumptions` for proceeding with gaps) |
| `DELETE` | `/api/v1/sessions/{id}` | Delete a session |

Errors are RFC 9457 problem responses with a stable `code`: for example, `clarification_required` (409) comes with the `unresolved` items, and `assumption_approval_required` (409) with the `assumptions` that need approval.

## Tests

```bash
cd server && dotnet test     # 87 tests: workflow, linter, gate, rendering, Gemini engine and fallback, API, security, file store, shared fixtures
cd mobile && flutter test    # 34 tests: models, API client, widgets, offline workflow, engine parity
```

CI runs both suites, the Dart formatter and analyzer, a vulnerable-package check and a container build on every push. Public code must be documented: the C# build fails on a missing XML doc comment, and the Dart analyzer flags any public member without a doc comment.

## Security

The Gemini key stays on the server, in Secret Manager. On top of that:
- Firebase-verified sign-in, and per-user data isolation in Firestore and its rules;
- an HttpOnly, SameSite=Strict `__Host-` cookie, with login CSRF and token-age checks;
- a strict Content-Security-Policy and security headers;
- rate limits and request-size caps;
- prompt-injection-safe model calls;
- HTTPS-only mobile release builds.

Details and known gaps: [docs/SECURITY.md](docs/SECURITY.md).

## Renaming

```bash
python3 tool/rename.py --name "New Name" --app-id com.example.newname --developer "Tyran Meyer" --repository https://github.com/owner/repo
```

Any flag can be left out. It updates the display name, bundle and package ids, branding and copyright lines across the server, web, mobile and deploy files, and records the values in `project.json`. C# namespaces, the Dart package name and folder names stay `PromptForge`/`promptforge`; they are internal and invisible to users. A GitHub repository is renamed in its settings; GitHub redirects the old address.

## License

[MIT](LICENSE) © 2026 Tyran Meyer
