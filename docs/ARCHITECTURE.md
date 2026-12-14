# Architecture

## Layers

```
PromptForge.Web  ──►  PromptForge.Infrastructure  ──►  PromptForge.Core
 (host, API, UI)       (Gemini, Firestore)              (domain, rules)
```

- **Core** depends only on `Microsoft.Extensions.Logging.Abstractions`. It defines the domain (`RefinementSession`, `PromptAnalysis`, `PromptRewrite`…), the two ports (`IPromptIntelligence`, `ISessionRepository`), the workflow orchestrator (`RefinementService`), the linter, the confidence calculator, the offline engine and an in-memory repository.
- **Infrastructure** implements the ports: `GeminiPromptIntelligence` (Gemini REST API over `HttpClient`), `FallbackPromptIntelligence` (tries Gemini, answers with the rule-based engine when Gemini is unavailable) and `FirestoreSessionRepository` (Google.Cloud.Firestore). `AddPromptForge()` picks the implementations from configuration: no key means the rule-based engine, and no project id means file or in-memory storage.
- **Web** is the ASP.NET Core host. The Blazor components call `RefinementService` directly in-process; the Flutter app uses the REST API. Both use `SessionActions.For(session)` to decide which actions to offer, so the two clients stay consistent.

## The session aggregate

A session holds the original prompt, options, lint findings, a list of **clarification rounds** (each with its analysis, confidence report and answers), the external-source permission state and, eventually, the rewrite. It is saved as one Firestore document at `users/{uid}/sessions/{id}`: summary fields (title, status, confidence, timestamps) for listing, plus a `payload` field holding the full aggregate as JSON. The `payload` field is excluded from indexing.

```mermaid
stateDiagram-v2
    [*] --> AwaitingClarification: analysis below threshold
    [*] --> ReadyToRewrite: analysis meets threshold
    AwaitingClarification --> AwaitingClarification: answers, still below
    AwaitingClarification --> ReadyToRewrite: answers, threshold met
    AwaitingClarification --> Completed: proceed with gaps (non-strict, assumptions approved)
    ReadyToRewrite --> Completed: rewrite
    Completed --> Completed: regenerate
```

The external-source permission (`NotRequired → Pending → Granted | Denied`) is tracked separately; while it is `Pending`, it blocks the rewrite from any state.

## Authentication

| Client | Mechanism |
|---|---|
| Mobile | Firebase Auth SDK → ID token → `Authorization: Bearer` → `JwtBearer` validates it against `securetoken.google.com/{projectId}` |
| Web | Firebase JS SDK on `/login` → ID token → `POST /auth/session` → validated with Google's signing keys → HttpOnly cookie |
| Development | With no `Firebase:ProjectId` configured, and only in the Development environment, a handler signs every request in as `local-dev-user` |

A policy scheme picks bearer or cookie per request. The Firebase uid (`sub`) is the owner key for every repository call, so one user cannot reach another's sessions; requests for them return 404.

## Error contract

Domain exceptions map to problem responses in `PromptForgeExceptionHandler`:

| Exception | Status | `code` |
|---|---|---|
| `PromptValidationException` | 400 | `validation_failed` |
| `ClarificationIncompleteException` | 400 | `clarification_incomplete` (+ `missingQuestionIds`) |
| `SessionNotFoundException` | 404 | `session_not_found` |
| `ClarificationRequiredException` | 409 | `clarification_required` (+ `unresolved`) |
| `AssumptionApprovalRequiredException` | 409 | `assumption_approval_required` (+ `assumptions`) |
| `ExternalPermissionRequiredException` | 409 | `external_permission_required` (+ `reason`) |
| `PromptRefusedException` | 422 | `prompt_refused` |
| `IntelligenceUnavailableException` | 503 | `intelligence_unavailable` |

## Mobile app

```
lib/
  config.dart               build-time settings (--dart-define): API URL, Firebase, name, developer
  firebase_options.dart     Firebase options from --dart-define
  models/models.dart        API data classes
  services/
    api_client.dart         REST client (https-only outside localhost)
    refinement_backend.dart RefinementBackend interface, SessionRouter, RemoteCache
    auth_service.dart       Firebase / guest / Google / device-only sign-in
    settings_service.dart   connection mode, debug-only server URL
  offline/
    prompt_linter.dart      Dart port of PromptLinter
    offline_engine.dart     Dart port of the offline engine and rubric
    local_refinement_service.dart  on-device workflow and storage
  state/                    SessionController, HistoryController (ChangeNotifier)
  screens/                  sign-in, home/history, compose, session, settings
  widgets/                  confidence ring, lint list, rewrite view, offline notice
```

State management uses `provider` with small `ChangeNotifier` controllers. The client holds no business rules of its own for server sessions: it renders the `actions` object the server computes.

### Online, offline and the SessionRouter

```mermaid
flowchart LR
    UI[Screens] --> R[SessionRouter]
    R -->|server session ids| API[ApiClient → server]
    R -->|local- ids| L[LocalRefinementService]
    API -. failure in Automatic mode .-> L
    API --> C[(RemoteCache<br/>last 30 sessions)]
    L --> P[(shared_preferences<br/>per account)]
```

- **Lint** always runs on the device, for instant feedback.
- **New session:**
  - *Automatic* mode tries the server and falls back to the device on a network error;
  - *Server only* shows the error;
  - *This device only* never calls the server.
- **Ids decide the owner:** ids starting with `local-` belong to the device and are never sent to the server.
- **History** merges device sessions with the server list, or with the cached list when the server can't be reached.
- **Storage:** every key includes the account id, and signing out clears that account's cache.

### Keeping the two engines in step

`shared/engine-fixtures.json` holds 15 prompts with the C# engine's results: lint rules, clarity, modality, questions, rubric and confidence. `SharedFixturesTests` (C#) and `test/offline/parity_test.dart` (Dart) both assert against it, so a change to one engine that isn't mirrored in the other fails CI. After an intentional C# change, regenerate with `PF_WRITE_FIXTURES=1 dotnet test`, then update the Dart port until its test passes.

## Storage choices on the server

| Configuration | Store |
|---|---|
| `Firebase:ProjectId` set and Firestore reachable | Firestore (`users/{uid}/sessions/{id}`) |
| No Firebase, `Storage:FilePath` set (Development default: `App_Data/sessions`) | JSON files, one folder per hashed user id |
| Neither | In memory (lost on restart) |
