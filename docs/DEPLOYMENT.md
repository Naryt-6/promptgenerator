# Going live on Firebase

> **No card? Use [DEPLOY-FREE.md](DEPLOY-FREE.md) instead.** It keeps Firebase on the free Spark plan and runs the server on Render's free plan. This guide needs Blaze.

This guide takes PromptForge from a fresh Google account to a public site, with the Android and iOS apps connected to it.

## What runs where

```mermaid
flowchart LR
    U[Browser] -->|https://PROJECT.web.app| H[Firebase Hosting<br/>redirect page]
    H -->|redirect| CR
    U -->|https://promptforge-xxxx.run.app| CR[Cloud Run<br/>ASP.NET Core: web app + API]
    M[Flutter app] -->|HTTPS + Firebase ID token| CR
    CR --> FS[(Firestore)]
    CR --> SM[Secret Manager<br/>Gemini key]
    CR --> GM[Gemini API<br/>free tier]
    U -. sign in .-> FA[Firebase Auth]
    M -. sign in .-> FA
```

**Why Cloud Run and not only Firebase Hosting:**
- Firebase Hosting serves static files. It cannot run the C# server.
- Google's supported way to run a container in a Firebase project is **Cloud Run**, in the same project. Firestore, Auth and Secret Manager therefore work without any extra keys.
- I did not route the site through a Hosting rewrite (`PROJECT.web.app` → Cloud Run). From my knowledge of the Firebase docs, which I could not re-check from this environment, Hosting rewrites:
  - time out after 60 seconds;
  - do not carry WebSockets;
  - remove every cookie except one named `__session`.
- The Blazor web app needs WebSockets and a long-lived connection, and its sign-in cookie has a different name. So the `web.app` address only redirects to the Cloud Run address.
- If you want one address, map a **custom domain** directly to Cloud Run (step 10).

## Costs

The goal is **$0**. How each piece gets there:

| Piece | Plan | Why it should cost nothing |
|---|---|---|
| Cloud Run, Cloud Build, Artifact Registry, Secret Manager | Blaze (card required) | ~11 users stay far inside the monthly free allowances. The deploy script keeps only the 2 newest server images and deletes uploaded sources after 7 days, so storage doesn't grow. |
| Firestore, Firebase Auth, Hosting | Blaze, same free quotas as Spark | Small text documents and a handful of sign-ins. |
| Gemini | Free tier, in a **separate project with no billing** | Over the limit Google refuses the call (the app falls back to rule-based); it cannot charge a project without billing. |

- Blaze has **no automatic spending cap**: budget alerts only warn. Set one anyway (step 11).
- Free allowances differ between regions and change over time. The scripts default to **`us-central1`**, because Google's free allowances are widest in its US regions. I could not check the current figures from the build environment, so **check current prices yourself**.
- You can move to the free Spark plan later (server hosted elsewhere) without losing data: sign-in and Firestore stay in this project.

## Before you start

On the computer you deploy from, install:
- the [Google Cloud CLI](https://cloud.google.com/sdk/docs/install) (`gcloud`);
- [Node.js](https://nodejs.org) LTS, plus the Firebase CLI: `npm install -g firebase-tools`;
- [Flutter](https://docs.flutter.dev/get-started/install), for the mobile builds.

Then sign in. Use the Google account that should own the project (Tyran Meyer's):

```bash
gcloud auth login
```

```bash
firebase login
```

## 1. Create the Firebase project

1. Open https://console.firebase.google.com, choose **Create a project**, and name it (for example `promptforge-tm`). The **project id** shown under the name is what the scripts call `PROJECT_ID`.
2. Google Analytics is optional; PromptForge does not use it.
3. Open **⚙ Project settings → Usage and billing** and switch to **Blaze**. Link a billing account.

## 2. Turn on sign-in methods

Open **Build → Authentication → Get started → Sign-in method**, and enable:
- **Google**: choose a support email.
- **Email/Password**.
- **Anonymous**: this is the "Continue as guest" option. If you don't want guests, leave it off; the button will then show an error.

## 3. Register the apps

In **Project settings → General → Your apps**:

| App | Value to enter | Values you need later |
|---|---|---|
| **Web** (`</>`) | Nickname `PromptForge web`. Don't tick Firebase Hosting setup. | `apiKey` → `FIREBASE_WEB_API_KEY`, `appId` → `FIREBASE_WEB_APP_ID`, `messagingSenderId` |
| **Android** | Package name `com.tyranmeyer.promptforge` | `mobilesdk_app_id` from `google-services.json` → `FIREBASE_ANDROID_APP_ID` |
| **iOS** | Bundle id `com.tyranmeyer.promptforge` | `GOOGLE_APP_ID` from `GoogleService-Info.plist` → `FIREBASE_IOS_APP_ID` |

- These values identify the project to clients and **are not secrets**. Access is enforced by sign-in, the server and the Firestore rules.
- The app's configuration does not read the downloaded `google-services.json` / `GoogleService-Info.plist`. You don't need to commit them, and they are git-ignored.
- **Android Google sign-in:** add your signing key's SHA-1 under the Android app (**Add fingerprint**).
  - For debug builds: `cd mobile/android && ./gradlew signingReport`.
  - For Play Store builds: also add the SHA-1 from Play Console → App integrity.

## 4. Get a free Gemini API key

1. Open https://aistudio.google.com and sign in with the Google account that owns the project.
2. Choose **Get API key → Create API key**. When asked for a project, choose to create it in a **new project**. Do **not** pick your Firebase project: it has billing, which would put the key on the paid tier. The exact button names may differ slightly from these.
3. Copy the key. You'll paste it into the next step's hidden prompt. Never put it in a file, a chat or the repository.
4. In AI Studio you can see the key's tier and its rate limits. It should say **Free**.

If you skip this step, the site runs the built-in rule-based engine.

## 5. One-time Google Cloud setup

From the repository root:

```bash
PROJECT_ID=promptforge-tm ./deploy/setup-gcp.sh
```

- The region defaults to `us-central1` for the widest free allowances. To use another, add `REGION=...` in front of the command, and use the same value in the deploy step. **Firestore's location cannot be changed later.**
- The script:
  - enables the APIs;
  - creates Firestore (Native mode);
  - creates a runtime service account `promptforge-run` that can only read and write Firestore documents;
  - asks for your **Gemini API key** (from step 4) with hidden input and stores it in Secret Manager. Only that service account can read it.
- If you leave the key empty, the site runs the built-in rule-based engine. It works, but its analysis is much less capable. You can add the key later by running the script again.

## 6. Deploy

```bash
PROJECT_ID=promptforge-tm \
FIREBASE_WEB_API_KEY=<web apiKey> FIREBASE_WEB_APP_ID=<web appId> \
./deploy/deploy.sh
```

This does four things:
1. Builds the server from `server/Dockerfile` with Cloud Build.
2. Deploys it to Cloud Run with:
   - session affinity and a 15-minute request timeout;
   - at most 3 instances, which caps cost (raise `--max-instances` in the script if needed);
   - the Gemini key from Secret Manager, and Production settings;
   - storage cleanup rules that keep image and source storage inside the free allowance.
3. Deploys the Firestore security rules and indexes.
4. Deploys the Firebase Hosting redirect page.

At the end it prints the Cloud Run URL, for example `https://promptforge-abc123-ew.a.run.app`.

## 7. Authorise the domain for sign-in

In **Authentication → Settings → Authorized domains → Add domain**, add the Cloud Run host without `https://` (for example `promptforge-abc123-ew.a.run.app`), plus any custom domain from step 10. Without this step, Google sign-in on the web shows an "unauthorized domain" error.

## 8. Check it

1. Open `https://PROJECT_ID.web.app`. It should forward you to the Cloud Run URL.
2. Sign in with Google, write a prompt, answer the questions, and generate a rewrite.
3. Open `<cloud-run-url>/api/v1/health`. It should report `"store":"firestore"`, and `"engine":"gemini-4-hydrogen"` if you stored a key. Every web page should show a small notice that prompts are analysed by Google Gemini.
4. In the Firestore console you should see `users/<your uid>/sessions/...`.

## 9. Build the mobile apps against the live server

Put the values in a file that git ignores, for example `mobile/firebase.prod.json`:

```json
{
  "API_BASE_URL": "https://promptforge-abc123-ew.a.run.app",
  "USE_FIREBASE": "true",
  "FIREBASE_PROJECT_ID": "promptforge-tm",
  "FIREBASE_API_KEY": "<web or platform apiKey>",
  "FIREBASE_MESSAGING_SENDER_ID": "<messagingSenderId>",
  "FIREBASE_ANDROID_APP_ID": "<android app id>",
  "FIREBASE_IOS_APP_ID": "<ios app id>",
  "FIREBASE_WEB_APP_ID": "<web app id>"
}
```

Run it on a device:

```bash
cd mobile && flutter run --release --dart-define-from-file=firebase.prod.json
```

Build for the Play Store:

```bash
cd mobile && flutter build appbundle --dart-define-from-file=firebase.prod.json
```

Build for the App Store (needs a Mac with Xcode):

```bash
cd mobile && flutter build ipa --dart-define-from-file=firebase.prod.json
```

- Release builds use only `API_BASE_URL`. The server address field in Settings appears in debug builds only.
- Release builds refuse any address that is not `https://`.
- **Store publishing** needs a Google Play developer account and an Apple Developer Program membership. Both are paid, and both are in Tyran Meyer's name. Store listings, privacy labels and release signing keys are set up in those consoles, not in this repository.
- **iOS Google sign-in** may also need the reversed client id URL scheme in `ios/Runner/Info.plist`. Check the current FlutterFire docs when you first build for iOS; I could not test an iOS build here.

## 10. Optional: custom domain

1. In the Cloud Run console, open the service → **Manage custom domains** → add `app.yourdomain.com`.
2. Follow the DNS instructions.
3. Add the domain to Firebase Auth's authorised domains (step 7).
4. Set `AUTH_DOMAIN` when you deploy only if you also move Firebase Auth's handler domain. Otherwise leave the default.

Domain mapping availability differs by region. If your region doesn't offer it, Google documents putting a load balancer in front instead.

## 11. Protect yourself

1. **Budget alert:** in Google Cloud console, open **Billing → Budgets & alerts**, and create a budget of $1/month with email alerts at 1%, 50% and 100%, so any charge at all emails you.
2. **Gemini stays free:** in AI Studio, check that the key's project still shows the **Free** tier. Never enable billing on that project.
3. **Per-user rate limits:**
   - `RateLimits__ModelCallsPerMinute` (default 10 per user, to share the free Gemini allowance fairly);
   - `RateLimits__AnonymousPerMinute` (default 60 per IP, for lint and sign-in).
   - Change them with `gcloud run services update promptforge --update-env-vars ...`.
4. To stop using Gemini at once, disable the secret's version, or delete the key in AI Studio. The site keeps working with the rule-based engine.

## Updating the site

Run `./deploy/deploy.sh` again with the same variables. Cloud Run keeps the earlier revisions; to roll back, open the service → **Revisions** → route traffic to an older one.

## Deploying from GitHub Actions (optional)

`.github/workflows/deploy.yml` deploys when you start it by hand (**Actions → Deploy → Run workflow**). It uses **Workload Identity Federation**, so no Google key is stored in GitHub. Set it up once:

```bash
PROJECT_ID=promptforge-tm
REPO=<github-owner>/<repo>
PROJECT_NUMBER=$(gcloud projects describe $PROJECT_ID --format='value(projectNumber)')
```

```bash
gcloud iam service-accounts create github-deployer --project $PROJECT_ID
```

```bash
for ROLE in roles/run.admin roles/cloudbuild.builds.editor roles/artifactregistry.admin \
            roles/storage.admin roles/iam.serviceAccountUser roles/firebasehosting.admin \
            roles/firebaserules.admin roles/datastore.indexAdmin roles/serviceusage.serviceUsageConsumer; do
  gcloud projects add-iam-policy-binding $PROJECT_ID \
    --member="serviceAccount:github-deployer@$PROJECT_ID.iam.gserviceaccount.com" --role=$ROLE --condition=None
done
```

```bash
gcloud iam workload-identity-pools create github --project $PROJECT_ID --location global
```

```bash
gcloud iam workload-identity-pools providers create-oidc github --project $PROJECT_ID \
  --location global --workload-identity-pool github \
  --issuer-uri https://token.actions.githubusercontent.com \
  --attribute-mapping "google.subject=assertion.sub,attribute.repository=assertion.repository" \
  --attribute-condition "assertion.repository=='$REPO'"
```

```bash
gcloud iam service-accounts add-iam-policy-binding \
  github-deployer@$PROJECT_ID.iam.gserviceaccount.com --project $PROJECT_ID \
  --role roles/iam.workloadIdentityUser \
  --member "principalSet://iam.googleapis.com/projects/$PROJECT_NUMBER/locations/global/workloadIdentityPools/github/attribute.repository/$REPO"
```

Then go to GitHub → **Settings → Secrets and variables → Actions → Variables**, and add these as repository variables, not secrets:

| Variable | Value |
|---|---|
| `GCP_PROJECT_ID` | `promptforge-tm` |
| `GCP_REGION` | `us-central1` |
| `GCP_WORKLOAD_IDENTITY_PROVIDER` | `projects/<PROJECT_NUMBER>/locations/global/workloadIdentityPools/github/providers/github` |
| `GCP_DEPLOY_SERVICE_ACCOUNT` | `github-deployer@promptforge-tm.iam.gserviceaccount.com` |
| `FIREBASE_WEB_API_KEY` | web `apiKey` |
| `FIREBASE_WEB_APP_ID` | web `appId` |

In **Settings → Environments**, create `production`. Add yourself as a required reviewer, so that every deploy needs your approval.

The role list above is my best judgement of the minimum. It is **not tested** against a real project from here. If a step fails with a permission error, the message names the missing permission.
