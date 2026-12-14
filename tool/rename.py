#!/usr/bin/env python3
"""Renames the product and/or changes its app id everywhere that users or app stores see it.

Usage (from the repository root):
    python3 tool/rename.py --name "New Name"
    python3 tool/rename.py --app-id com.example.newname
    python3 tool/rename.py --developer "Jane Doe" --repository https://github.com/jane/newname

Current values are read from project.json and written back after a successful run, so the
script can be run again later. It changes:
  * the display name: web header and page titles (appsettings.json), mobile app bar and sign-in
    (config.dart), Android launcher label, iOS home-screen name, Flutter web manifest/title,
    Firebase Hosting page, deploy scripts;
  * the app id: Android applicationId/namespace and the MainActivity package folder, iOS bundle
    identifiers, and the iOS bundle id in firebase_options.dart;
  * the developer credit (web footer, mobile Settings, LICENSE, csproj metadata).

It deliberately does NOT rename code identifiers (C# namespaces such as PromptForge.Core, the Dart
package name) or the folder names. Those are invisible to users, and renaming them only churns
history; do it with your IDE's rename refactoring if you want to.

After changing the app id you must register the new id in Firebase (Project settings > Your apps)
and rebuild the mobile app. A published app's id cannot be changed in the stores.
"""
from __future__ import annotations

import argparse
import json
import re
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
STATE = ROOT / "project.json"


def sub(path: str, pattern: str, repl: str, count: int = 0, required: bool = True) -> None:
    """Regex-replace in a file; fails loudly when a required pattern is not found."""
    file = ROOT / path
    text = file.read_text(encoding="utf-8")
    new, n = re.subn(pattern, repl, text, count=count, flags=re.MULTILINE)
    if n == 0 and required:
        sys.exit(f"rename: pattern not found in {path}: {pattern}")
    file.write_text(new, encoding="utf-8")


def rename_display(old: str, new: str) -> None:
    e = re.escape
    sub("server/src/PromptForge.Web/appsettings.json", r'("AppName":\s*")[^"]*(")', rf"\g<1>{new}\g<2>")
    sub("server/src/PromptForge.Web/BrandingOptions.cs", r'(AppName \{ get; set; \} = ")[^"]*(")', rf"\g<1>{new}\g<2>")
    sub("mobile/lib/config.dart", r"('APP_NAME',\s*defaultValue: ')[^']*(')", rf"\g<1>{new}\g<2>")
    sub("mobile/android/app/src/main/AndroidManifest.xml", r'(android:label=")[^"]*(")', rf"\g<1>{new}\g<2>")
    sub("mobile/ios/Runner/Info.plist", r"(<key>CFBundleDisplayName</key>\s*<string>)[^<]*(</string>)", rf"\g<1>{new}\g<2>")
    sub("mobile/web/manifest.json", r'("name":\s*")[^"]*(")', rf"\g<1>{new}\g<2>", count=1)
    sub("mobile/web/manifest.json", r'("short_name":\s*")[^"]*(")', rf"\g<1>{new}\g<2>", count=1)
    sub("mobile/web/index.html", r"(<title>)[^<]*(</title>)", rf"\g<1>{new}\g<2>")
    sub("mobile/web/index.html", r'(apple-mobile-web-app-title" content=")[^"]*(")', rf"\g<1>{new}\g<2>")
    sub("deploy/deploy.sh", r'(APP_NAME="\$\{APP_NAME:-)[^}]*(\}")', rf"\g<1>{new}\g<2>")
    sub(".github/workflows/deploy.yml", r"(s#__APP_NAME__#)[^#]*(#g)", rf"\g<1>{new}\g<2>")
    print(f"display name: {old} -> {new}")


def rename_app_id(old: str, new: str) -> None:
    if not re.fullmatch(r"[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*){2,}", new):
        sys.exit("rename: the app id must look like com.example.app (lowercase, dot-separated, 3+ parts)")
    e = re.escape(old)
    sub("mobile/android/app/build.gradle.kts", rf'"{e}"', f'"{new}"')
    sub("mobile/ios/Runner.xcodeproj/project.pbxproj", rf"PRODUCT_BUNDLE_IDENTIFIER = {e}(\.RunnerTests)?;", rf"PRODUCT_BUNDLE_IDENTIFIER = {new}\1;")
    sub("mobile/lib/firebase_options.dart", rf"iosBundleId: '{e}'", f"iosBundleId: '{new}'")

    # Kotlin requires the source folder to match the package name.
    kotlin = ROOT / "mobile/android/app/src/main/kotlin"
    old_dir, new_dir = kotlin.joinpath(*old.split(".")), kotlin.joinpath(*new.split("."))
    activity = old_dir / "MainActivity.kt"
    text = activity.read_text(encoding="utf-8").replace(f"package {old}", f"package {new}")
    new_dir.mkdir(parents=True, exist_ok=True)
    (new_dir / "MainActivity.kt").write_text(text, encoding="utf-8")
    activity.unlink()
    # Remove the now-empty old package folders.
    for parent in [old_dir, *old_dir.parents]:
        if parent == kotlin:
            break
        if parent.exists() and not any(parent.iterdir()):
            shutil.rmtree(parent)
    print(f"app id: {old} -> {new}")


def rename_developer(old: str, new: str) -> None:
    sub("server/src/PromptForge.Web/appsettings.json", r'("Developer":\s*")[^"]*(")', rf"\g<1>{new}\g<2>")
    sub("server/src/PromptForge.Web/BrandingOptions.cs", r'(Developer \{ get; set; \} = ")[^"]*(")', rf"\g<1>{new}\g<2>")
    sub("mobile/lib/config.dart", r"('APP_DEVELOPER',\s*defaultValue: ')[^']*(')", rf"\g<1>{new}\g<2>")
    sub("LICENSE", r"(Copyright \(c\) \d{4} ).*", rf"\g<1>{new}")
    sub("server/Directory.Build.props", r"(<Authors>)[^<]*(</Authors>)", rf"\g<1>{new}\g<2>")
    sub("server/Directory.Build.props", r"(<Copyright>Copyright \(c\) \d{4} )[^<]*(</Copyright>)", rf"\g<1>{new}\g<2>")
    print(f"developer: {old} -> {new}")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--name", help="new display name, e.g. 'PromptForge'")
    parser.add_argument("--app-id", help="new Android/iOS app id, e.g. com.example.promptforge")
    parser.add_argument("--developer", help="developer / copyright holder")
    parser.add_argument("--repository", help="repository URL (recorded in project.json)")
    args = parser.parse_args()

    state = json.loads(STATE.read_text(encoding="utf-8"))
    if args.name and args.name != state["displayName"]:
        rename_display(state["displayName"], args.name)
        state["displayName"] = args.name
    if args.app_id and args.app_id != state["appId"]:
        rename_app_id(state["appId"], args.app_id)
        state["appId"] = args.app_id
    if args.developer and args.developer != state["developer"]:
        rename_developer(state["developer"], args.developer)
        state["developer"] = args.developer
    if args.repository is not None:
        state["repository"] = args.repository
    STATE.write_text(json.dumps(state, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
