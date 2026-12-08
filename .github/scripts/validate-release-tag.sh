#!/usr/bin/env bash
# Run after checkout with ref: github.ref and fetch-depth: 0 (including tag objects).
set -euo pipefail

: "${GITHUB_REF:?}" "${GITHUB_REF_NAME:?}" "${GITHUB_SHA:?}" "${RUNNER_TEMP:?}" "${GITHUB_OUTPUT:?}"
if [[ "$GITHUB_REF" != "refs/tags/$GITHUB_REF_NAME" || "$GITHUB_REF_NAME" != v* ]]; then
  echo 'Expected an XrmSync release tag with prefix v.' >&2
  exit 1
fi
version=${GITHUB_REF_NAME#v}
# FlightControl version syntax: SemVer without +build metadata.
number='(0|[1-9][0-9]*)'
identifier='(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)'
if [[ ! "$version" =~ ^$number\.$number\.$number(-$identifier(\.$identifier)*)?$ ]]; then
  echo 'Expected vMAJOR.MINOR.PATCH, optionally followed by a SemVer prerelease.' >&2
  exit 1
fi
if [[ $(git cat-file -t "$GITHUB_REF") != tag ]]; then
  echo 'Expected an annotated release tag; lightweight tags are not supported.' >&2
  exit 1
fi
commit=$(git rev-parse --verify "${GITHUB_REF}^{commit}")
expected=$(git rev-parse --verify "${GITHUB_SHA}^{commit}")
if [[ "$commit" != "$expected" || "$commit" != "$(git rev-parse HEAD)" ]]; then
  echo 'The checked-out commit does not match the annotated tag and tag push event.' >&2
  exit 1
fi

# Strip only the tag-object headers. Never evaluate the annotation as shell input.
notes="$RUNNER_TEMP/flightcontrol-release-notes.md"
git cat-file tag "$GITHUB_REF" | sed '1,/^$/d' > "$notes"
# A signature alone is not a release annotation. Preserve it in the notes file.
if ! sed '/^-----BEGIN PGP SIGNATURE-----$/,$d' "$notes" | grep '[^[:space:]]' > /dev/null; then
  echo 'The annotated tag has no release notes.' >&2
  exit 1
fi
printf 'version=%s\n' "$version" >> "$GITHUB_OUTPUT"
