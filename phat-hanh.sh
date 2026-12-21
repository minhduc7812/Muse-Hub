#!/usr/bin/env bash
set -e
VERSION="${1:?Dung: ./phat-hanh.sh 10.1.0}"
git add -A
git commit -m "Muse Hub $VERSION" || true
git tag "v$VERSION"
git push origin HEAD --tags
echo "Da day tag v$VERSION. GitHub Actions se build exe + latest.json + Release."
