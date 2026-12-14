#!/usr/bin/env bash
# Builds and deploys PromptForge to Cloud Run (web app + API) and deploys the Firebase pieces
# (Firestore rules and indexes, and a Firebase Hosting redirect to the app).
# Run from the repository root after ./deploy/setup-gcp.sh.
#
#   PROJECT_ID=my-project REGION=us-central1 \
#   FIREBASE_WEB_API_KEY=AIza... FIREBASE_WEB_APP_ID=1:123:web:abc \
#   ./deploy/deploy.sh
#
# FIREBASE_WEB_API_KEY and FIREBASE_WEB_APP_ID come from Firebase console > Project settings >
# Your apps > Web app. They identify the project to the browser and are not secrets; access is
# controlled by Firebase Auth, the server and the Firestore rules.
set -euo pipefail

: "${PROJECT_ID:?Set PROJECT_ID}"
: "${FIREBASE_WEB_API_KEY:?Set FIREBASE_WEB_API_KEY (Firebase web app config)}"
: "${FIREBASE_WEB_APP_ID:?Set FIREBASE_WEB_APP_ID (Firebase web app config)}"
REGION="${REGION:-us-central1}"
SERVICE="${SERVICE:-promptforge}"
APP_NAME="${APP_NAME:-PromptForge}"
AUTH_DOMAIN="${AUTH_DOMAIN:-${PROJECT_ID}.firebaseapp.com}"
SA="promptforge-run@${PROJECT_ID}.iam.gserviceaccount.com"

SECRETS_FLAG=()
if gcloud secrets describe gemini-api-key --project "$PROJECT_ID" >/dev/null 2>&1; then
  SECRETS_FLAG=(--set-secrets "GEMINI_API_KEY=gemini-api-key:latest")
else
  echo "No gemini-api-key secret: the app will run with the rule-based engine."
fi

echo "==> Deploying ${SERVICE} to Cloud Run (${REGION})"
# --session-affinity keeps a browser on the same instance, which Blazor Server needs for its
#   live connection. --timeout 900 allows long model calls and long-lived connections.
# --allow-unauthenticated makes the site reachable; the app itself requires Firebase sign-in.
gcloud run deploy "$SERVICE" \
  --project "$PROJECT_ID" \
  --region "$REGION" \
  --source server \
  --service-account "$SA" \
  --allow-unauthenticated \
  --session-affinity \
  --timeout 900 \
  --concurrency 80 \
  --min-instances 0 \
  --max-instances 3 \
  --memory 512Mi \
  --cpu 1 \
  "${SECRETS_FLAG[@]}" \
  --set-env-vars "^@^ASPNETCORE_ENVIRONMENT=Production@Firebase__ProjectId=${PROJECT_ID}@Firebase__WebApiKey=${FIREBASE_WEB_API_KEY}@Firebase__AppId=${FIREBASE_WEB_APP_ID}@Firebase__AuthDomain=${AUTH_DOMAIN}@Branding__AppName=${APP_NAME}" \
  --quiet

URL="$(gcloud run services describe "$SERVICE" --project "$PROJECT_ID" --region "$REGION" --format='value(status.url)')"
echo "    Cloud Run URL: ${URL}"

echo "==> Keeping storage inside the free allowance"
# Every deploy stores a new container image and a copy of the source. Keep only the 2 newest images
# (enough to roll back) and delete uploaded sources after 7 days, so storage never grows past the free tier.
POLICY_FILE="$(mktemp)"
LIFECYCLE_FILE="$(mktemp)"
trap 'rm -f "$POLICY_FILE" "$LIFECYCLE_FILE"' EXIT
cat > "$POLICY_FILE" <<'JSON'
[
  {"name": "keep-two-newest", "action": {"type": "Keep"}, "mostRecentVersions": {"keepCount": 2}},
  {"name": "delete-older", "action": {"type": "Delete"}, "condition": {"tagState": "any", "olderThan": "1d"}}
]
JSON
cat > "$LIFECYCLE_FILE" <<'JSON'
{"rule": [{"action": {"type": "Delete"}, "condition": {"age": 7}}]}
JSON
gcloud artifacts repositories set-cleanup-policies cloud-run-source-deploy \
  --project "$PROJECT_ID" --location "$REGION" --policy "$POLICY_FILE" --no-dry-run --quiet >/dev/null \
  || echo "    Could not set the image cleanup policy; delete old images in Artifact Registry by hand."
for BUCKET in $(gcloud storage buckets list --project "$PROJECT_ID" --format='value(name)' | grep -E 'run-sources|_cloudbuild' || true); do
  gcloud storage buckets update "gs://${BUCKET}" --lifecycle-file="$LIFECYCLE_FILE" --quiet >/dev/null \
    || echo "    Could not set a cleanup rule on gs://${BUCKET}."
done

echo "==> Firebase Hosting redirect page and Firestore rules"
# The generated page sends visitors of https://${PROJECT_ID}.web.app to the Cloud Run app.
sed "s#__APP_URL__#${URL}#g; s#__APP_NAME__#${APP_NAME}#g" firebase/hosting/index.template.html > firebase/hosting/index.html
(cd firebase && firebase deploy --project "$PROJECT_ID" --only hosting,firestore:rules,firestore:indexes --non-interactive)

cat <<MSG

Deployed.
  Web app:       ${URL}
  Firebase URL:  https://${PROJECT_ID}.web.app  (redirects to the web app)

One-time manual step: Firebase console > Authentication > Settings > Authorized domains:
add  ${URL#https://}  so Google sign-in works on the Cloud Run address.

Mobile release builds: --dart-define=API_BASE_URL=${URL}
MSG
