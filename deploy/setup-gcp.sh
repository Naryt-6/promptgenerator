#!/usr/bin/env bash
# One-time setup of the Google Cloud side of a Firebase project for PromptForge.
# Run it once per project, from the repository root, after `gcloud auth login`.
#
#   PROJECT_ID=my-project REGION=us-central1 ./deploy/setup-gcp.sh
#
# What it does (each step is safe to re-run):
#   1. enables the APIs PromptForge uses;
#   2. creates the Firestore database (Native mode) if there is none;
#   3. creates a dedicated runtime service account with only the roles it needs;
#   4. stores the Gemini API key in Secret Manager (asked for interactively, never echoed).
set -euo pipefail

: "${PROJECT_ID:?Set PROJECT_ID to your Firebase project id}"
# us-central1 by default: Google's free allowances are widest in its US regions.
REGION="${REGION:-us-central1}"
SA_NAME="promptforge-run"
SA="${SA_NAME}@${PROJECT_ID}.iam.gserviceaccount.com"
SECRET="gemini-api-key"

gcloud config set project "$PROJECT_ID" >/dev/null

echo "==> Enabling APIs"
gcloud services enable \
  run.googleapis.com \
  cloudbuild.googleapis.com \
  artifactregistry.googleapis.com \
  secretmanager.googleapis.com \
  firestore.googleapis.com \
  identitytoolkit.googleapis.com

echo "==> Firestore database"
if ! gcloud firestore databases describe --database="(default)" >/dev/null 2>&1; then
  gcloud firestore databases create --database="(default)" --location="$REGION" --type=firestore-native
else
  echo "    already exists"
fi

echo "==> Runtime service account"
if ! gcloud iam service-accounts describe "$SA" >/dev/null 2>&1; then
  gcloud iam service-accounts create "$SA_NAME" --display-name="PromptForge Cloud Run runtime"
fi
# Read/write Firestore documents. Nothing else: no admin roles, no project-wide editor.
gcloud projects add-iam-policy-binding "$PROJECT_ID" \
  --member="serviceAccount:${SA}" --role="roles/datastore.user" --condition=None >/dev/null

echo "==> Gemini API key in Secret Manager"
echo "    Use a key from Google AI Studio created in a project WITHOUT billing (not this project),"
echo "    so it stays on the free tier: Google then refuses calls over the limit instead of charging."
if ! gcloud secrets describe "$SECRET" >/dev/null 2>&1; then
  read -r -s -p "Paste the Gemini API key (input hidden; leave empty to skip and use the rule-based engine): " KEY
  echo
  if [[ -n "$KEY" ]]; then
    printf '%s' "$KEY" | gcloud secrets create "$SECRET" --replication-policy=automatic --data-file=-
  fi
  unset KEY
fi
if gcloud secrets describe "$SECRET" >/dev/null 2>&1; then
  # Only this service account may read this one secret.
  gcloud secrets add-iam-policy-binding "$SECRET" \
    --member="serviceAccount:${SA}" --role="roles/secretmanager.secretAccessor" >/dev/null
fi

echo "Done. Next: ./deploy/deploy.sh (see docs/DEPLOYMENT.md)."
