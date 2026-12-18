# Going live for free (Firebase Spark + Render)

This is the **$0, no card** route. Use it instead of [DEPLOYMENT.md](DEPLOYMENT.md), which needs the Blaze plan (and Google's temporary $50 hold).

The steps start **after** the Firebase project exists, and are written for a **phone browser**.

## What runs where

| Piece | Where | Plan | Card needed? |
|---|---|---|---|
| Sign-in (Google, email, guest) | Firebase Authentication | Spark (free) | No |
| Saved sessions | Cloud Firestore | Spark (free) | No |
| Web app + API (the C# server) | Render web service, from this repo's `render.yaml` | Free instance | No |
| AI engine | Gemini API free tier, in a project with no billing | Free tier | No |

**Why the server isn't on Firebase:**
- Firebase Hosting only serves static files, so it can't run the C# server.
- Running a container on Google (Cloud Run) needs Blaze.
- Render runs it for free from the `Dockerfile` already in `server/`.

The server reaches Firestore with a **service-account key**: a small JSON file that acts as the server's password to the database. It is stored only as a secret setting in Render.

## What the free plans mean in practice

These are from Render's own docs (render.com/docs/free), checked on 2026-12-18:

- **It falls asleep.** After 15 minutes with no visitors, Render spins the server down. The next visit wakes it, which takes about one minute; Render shows a loading page meanwhile.
- **Nothing is lost when it sleeps.** Sessions live in Firestore, not on the server.
- **Restarts.** Render may restart a free server at any time. An open page then loses its live connection; reload it.
- **750 free hours a month** per Render account. One service running non-stop uses at most 744, so it fits. A sleeping service uses none.
- **Over a limit, it stops; it doesn't bill.** If the free bandwidth or build minutes run out and **no payment method is on file**, Render suspends free services until next month instead of charging. So **don't add a card to Render**.
- **Gemini over its free limit** refuses calls. The app then falls back to the rule-based engine.

## Tip before you start (phone)

The Firebase and Google Cloud consoles hide a lot on narrow screens:
- **Chrome (Android):** tap **⋮** (top right) and tick **Desktop site**. Turn the phone sideways if text is tiny; pinch to zoom.
- **Safari (iPhone):** tap **aA** in the address bar → **Request Desktop Website**.
- The left-hand menu in every console is behind **☰** (three lines, top left) when it isn't showing.

**Never paste a key into a chat, email or message.** That includes the JSON file and the Gemini key. They go only into Render (step 9).

---

## Step 1. Stay on Spark and note your project ID

1. Open **console.firebase.google.com** and tap your project.
2. Don't upgrade. If a banner offers Blaze, ignore it. Everything below works on Spark.
3. Tap the **⚙ gear** next to **Project Overview** (top of the left menu; open **☰** first if needed) → **Project settings**.
4. On the **General** tab, find **Project ID** (for example `promptforge-tm`). Write it down: you need it in step 9. It is not a secret.

## Step 2. Turn on sign-in methods

1. **☰** → **Build** (or **All products**) → **Authentication**. Tap **Get started** if shown.
2. Open the **Sign-in method** tab. On a phone, the tabs (Users, Sign-in method, Templates, Usage, **Settings**) may scroll sideways: swipe them.
3. Tap **Google**:
   - turn on **Enable**;
   - pick your email under **Project support email**;
   - tap **Save**.
4. Tap **Add new provider** → **Email/Password**:
   - turn on the **first** switch (Email/Password);
   - leave **Email link (passwordless sign-in)** off;
   - tap **Save**.
5. Optional: **Add new provider** → **Anonymous** → **Enable** → **Save**. This is the "Continue as guest" button. Skip it if you don't want guests.

## Step 3. Register the web app

1. Tap **Project Overview** (top of the left menu).
2. Under the project name, tap **+ Add app** and choose the **`</>`** (Web) icon.
   - If you don't see it: **⚙** → **Project settings** → **General**, scroll to **Your apps**, and tap the **`</>`** icon.
3. **App nickname:** `PromptForge web`.
4. **Don't** tick "Also set up Firebase Hosting".
5. Tap **Register app**. A code box appears containing `const firebaseConfig = { ... }`. You need two values from it:

   | In the code box | Looks like | Goes in Render as |
   |---|---|---|
   | `apiKey` | `AIza...` (39 characters) | `Firebase__WebApiKey` |
   | `appId` | `1:1234567890:web:abc123...` | `Firebase__AppId` |

   These are public identifiers (every browser that loads the site sees them), not secrets.
6. Tap **Continue to console**.

To find them again later: **⚙** → **Project settings** → **General**, scroll to **Your apps**, tap **PromptForge web**, then under **SDK setup and configuration** choose **Config**.

## Step 4. Create the Firestore database

1. **☰** → **Build** → **Firestore Database** → **Create database**.
2. If asked for an **edition**, choose **Standard**.
3. Leave **Database ID** as `(default)`.
4. **Location** can't be changed later. Pick the one that matches the Render region you'll use:

   | Firestore location | Render region |
   |---|---|
   | `nam5 (United States)` or `us-west1 (Oregon)` | `oregon` |
   | `eur3 (Europe)` or any `europe-...` location | `frankfurt` (set in `render.yaml`) |
   | `asia-southeast1 (Singapore)` | `singapore` |

   `render.yaml` is set to `frankfurt` to match the Europe location chosen for this project. If you ever recreate the database elsewhere, change the region there **before** step 9: Render's region can't be changed after creation either.
5. Choose **Start in production mode** (everything locked) → **Create**.

## Step 5 (optional). Paste the security rules

"Production mode" already blocks every browser and app from Firestore. That is enough: the PromptForge web app and mobile app never read Firestore directly (everything goes through the server, whose key bypasses the rules). The rules below are the same lockdown, written out explicitly and kept in the repo; pasting them is tidy but not required.

There is no file to open: the rules are edited in the browser. The **Publish** button only appears (top right of the editor) after you change the text.

1. In **Firestore Database**, open the **Rules** tab (swipe the tabs if needed).
2. Select everything in the editor and delete it. Press and hold → **Select all** → delete.
3. Paste this (the same text as `firebase/firestore.rules` in the repo):

```
rules_version = '2';

// The PromptForge server writes sessions with service-account credentials, which bypass
// these rules. Clients may only read their own sessions; all writes go through the API,
// which enforces the refinement workflow.
service cloud.firestore {
  match /databases/{database}/documents {
    match /users/{uid}/sessions/{sessionId} {
      allow read: if request.auth != null && request.auth.uid == uid;
      allow write: if false;
    }

    match /{document=**} {
      allow read, write: if false;
    }
  }
}
```

4. Tap **Publish**.

## Step 6 (optional). Stop indexing the big `payload` field

This saves index space. It is safe to skip, and you can do it later.

1. **Firestore Database** → **Indexes** tab → **Single field** (or **Exemptions**) → **Add exemption**.
2. **Collection ID:** `sessions`. **Field path:** `payload`. Tick **Collection group** if offered.
3. Turn **off** every index type (Ascending, Descending, Arrays) → **Save**.

## Step 7. Create the server's key to Firestore (service account)

This makes an account that can **only** use Firestore. That limits the damage if the key ever leaks.

1. Open **console.cloud.google.com**, signed in with the same Google account.
2. At the top, tap the **project picker** (it shows a project name or "Select a project"). Choose your Firebase project; its ID matches step 1.
3. **☰** → **IAM & Admin** → **Service Accounts**. If you can't see it, type **Service Accounts** into the search bar at the top.
4. Tap **+ Create service account**:
   - **Service account name:** `promptforge-render`;
   - tap **Create and continue**;
   - under **Role**, type `Cloud Datastore User` and pick it. (Firestore uses Datastore's permission names.)
   - tap **Continue**, then **Done**.
5. Tap the new account's email (`promptforge-render@...`) → **Keys** tab → **Add key** → **Create new key** → **JSON** → **Create**.
6. A `.json` file downloads to your phone. **Treat it like a password.**

**Simpler but broader fallback:** if step 7 won't work on the phone, use Firebase instead: **⚙** → **Project settings** → **Service accounts** → **Generate new private key** → **Generate key**. That key can do much more than Firestore, so guard it even more carefully.

**Copying the file's text (needed in step 9):**
- **Android:** open **Files** → **Downloads**, tap the `.json` file, and open it with a text editor app (any free one). Then **Select all** → **Copy**.
- **iPhone:** **Files** → **Downloads** → tap the file to preview it, then press and hold the text → **Select All** → **Copy**.
- You need **all** of it: from the first `{` to the last `}`.
- If this is too fiddly on the phone, move the file to your PC by USB cable (not email, chat or cloud drive) and do step 9 there.

## Step 8. Get a free Gemini API key

1. Open **aistudio.google.com** and sign in.
2. Tap **Get API key** (in the left menu; open **☰** if it's hidden) → **Create API key**.
3. When asked for a project, choose **Create API key in new project** (or create a new project). A new project has **no billing**, so Google can't charge it.
   - Your Spark Firebase project has no billing either, so it would also be free. But a separate project keeps the AI quota and the database apart.
4. Copy the key. It also starts with `AIza...`: don't mix it up with the Firebase `apiKey` from step 3.

## Step 9. Put the server on Render

1. Open **render.com** → **Get Started** (or **Sign up**) → **GitHub**. Sign in to GitHub as Naryt-6 and approve.
   - Render doesn't ask for a card on the free plan. **Don't add one**: without a card, going over a free limit pauses the service instead of billing you.
2. In the Render dashboard, tap **+ New** (top right; on a phone it may be inside **☰**) → **Blueprint**.
3. Under the repository list, connect GitHub if asked:
   - choose **Only select repositories** → **promptgenerator** → **Install** (or **Save**).
4. Tap **Connect** next to **Naryt-6/promptgenerator**.
5. **Blueprint name:** `promptforge`. **Branch:** `main`. Leave **Blueprint Path** empty (it uses `render.yaml`).
6. Render lists the service to create (`promptforge`, Free, Docker) and asks for five values:

   | Name | Value |
   |---|---|
   | `Firebase__ProjectId` | project ID from step 1 |
   | `Firebase__WebApiKey` | `apiKey` from step 3 |
   | `Firebase__AppId` | `appId` from step 3 |
   | `Firebase__ServiceAccountJson` | the **whole** JSON file text from step 7 (paste) |
   | `GEMINI_API_KEY` | the key from step 8 |

7. Tap **Deploy Blueprint** (or **Apply**).
8. The first build takes several minutes. Follow it under **Dashboard** → **promptforge** → **Events** / **Logs**. It's done when it says **Live** or **Deploy succeeded**.

From now on, every push to `main` redeploys automatically.

To change a value later: **promptforge** → **Environment** → edit → **Save changes**. Render redeploys.

## Step 10. Check it's running

1. In Render, open **promptforge**. The address is at the top, for example `https://promptforge-abcd.onrender.com`.
2. Open that address followed by `/api/v1/health`. You should see:

```
{"status":"ok","engine":"gemini-4-hydrogen","store":"firestore","firebaseAuth":true}
```

   If any part differs:
   - `engine` is `offline-heuristic`: the Gemini key is missing.
   - `store` is `in-memory`: the project ID is missing.
   - The page never loads: open **Logs** in Render and look for the first red error. Don't post keys when sharing it.

## Step 11. Allow sign-in from the Render address

Firebase only lets sign-in run from addresses you approve.

1. Firebase console → **Authentication** → **Settings** tab (swipe the tabs) → **Authorized domains** → **Add domain**.
2. Enter the Render address **without** `https://` and without a slash, for example `promptforge-abcd.onrender.com` → **Add**.

## Step 12. Try it

Open the Render address, sign in (Google, email, or guest), and refine a prompt. The first visit after a quiet spell takes about a minute while the server wakes.

## Step 13. Clean up the key file

1. Delete the `.json` file from **Downloads**.
2. Empty the Files app's **Trash / Recently deleted**.
3. If you copied it to a PC, delete it there too and empty the Recycle Bin.

Render keeps its own copy. If you ever think the key leaked:
- Google Cloud console → **IAM & Admin** → **Service Accounts** → **promptforge-render** → **Keys** → delete the key;
- make a new key, and paste it into Render (**Environment**).

For Gemini, delete the key in AI Studio and create a new one.

## Not covered here (optional, later)

- **The `PROJECT.web.app` redirect page** (DEPLOYMENT.md step 9) needs the Firebase CLI. It's optional; the Render address works on its own.
- **Mobile apps:** build them with the Render address as `API_BASE_URL` (see `mobile/README.md`). The Firebase mobile app registration is the same as DEPLOYMENT.md step 3.
- **Custom domain:** a free Render account includes 2 (**promptforge** → **Settings** → **Custom Domains**). The domain name itself costs money to buy, so this is only if you already own one. Add it to Firebase's authorized domains too.
