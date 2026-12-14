// Browser sign-in with Firebase Authentication. After sign-in the ID token is exchanged
// for an HttpOnly session cookie (POST /auth/session); the token itself is not stored by the app.
import { initializeApp } from "https://www.gstatic.com/firebasejs/12.0.0/firebase-app.js";
import {
  getAuth,
  GoogleAuthProvider,
  signInWithPopup,
  signInWithEmailAndPassword,
  createUserWithEmailAndPassword,
  signInAnonymously,
  signOut,
} from "https://www.gstatic.com/firebasejs/12.0.0/firebase-auth.js";

const root = document.getElementById("auth");
const cfg = root.dataset;
const auth = getAuth(initializeApp({
  apiKey: cfg.apiKey,
  authDomain: cfg.authDomain,
  projectId: cfg.projectId,
  appId: cfg.appId,
}));

const errorBox = document.getElementById("auth-error");
const showError = (message) => {
  errorBox.textContent = message;
  errorBox.hidden = false;
};

const friendly = (err) => ({
  "auth/invalid-credential": "The email or password is incorrect.",
  "auth/email-already-in-use": "An account with this email already exists. Sign in instead.",
  "auth/weak-password": "Use a password of at least 6 characters.",
  "auth/popup-closed-by-user": "The sign-in window was closed before finishing.",
  "auth/operation-not-allowed": "This sign-in method is not enabled in the Firebase project.",
}[err?.code] ?? err?.message ?? "Sign-in failed.");

async function complete(credential) {
  const idToken = await credential.user.getIdToken();
  const response = await fetch("/auth/session", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    credentials: "same-origin",
    body: JSON.stringify({ idToken }),
  });
  if (!response.ok) {
    throw new Error("The server rejected the sign-in. Check that Firebase:ProjectId matches this Firebase project.");
  }
  window.location.assign(cfg.returnUrl || "/");
}

const run = (fn) => async (event) => {
  event?.preventDefault();
  errorBox.hidden = true;
  try {
    await complete(await fn());
  } catch (err) {
    showError(friendly(err));
  }
};

const email = () => document.getElementById("email").value.trim();
const password = () => document.getElementById("password").value;

document.getElementById("google").addEventListener("click", run(() => signInWithPopup(auth, new GoogleAuthProvider())));
document.getElementById("email-form").addEventListener("submit", run(() => signInWithEmailAndPassword(auth, email(), password())));
document.getElementById("email-signup").addEventListener("click", run(() => createUserWithEmailAndPassword(auth, email(), password())));
document.getElementById("guest").addEventListener("click", run(() => signInAnonymously(auth)));

if (cfg.signedOut === "true") {
  signOut(auth);
}
