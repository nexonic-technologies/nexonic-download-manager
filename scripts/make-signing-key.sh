#!/usr/bin/env bash
# Makes the key that signs app updates and the ad-block / dangerous-sites lists (ECDSA P-256, which every platform
# can check without extra libraries). Run once, on your own computer:
#   bash scripts/make-signing-key.sh [FOLDER]      (default: ~/Documents/NDM-signing)
# The private key is saved only in FOLDER (readable by you only) and stored as the GitHub Actions secret
# NDM_SIGNING_KEY; it is never printed. Keep a copy of the .pem file somewhere safe and offline: a lost key means
# the apps need an update with a new public key. The public key is printed and saved next to it; it goes into the apps.
set -euo pipefail
DIR="${1:-$HOME/Documents/NDM-signing}"
REPO=nexonic-technologies/nexonic-download-manager
umask 077
mkdir -p "$DIR"
KEY="$DIR/ndm-signing-key.pem"
PUB="$DIR/ndm-signing-public.txt"
if [ -e "$KEY" ]; then echo "$KEY already exists; not replacing it." >&2; exit 1; fi
openssl ecparam -name prime256v1 -genkey -noout -out "$KEY" 2>/dev/null
openssl ec -in "$KEY" -pubout -outform DER 2>/dev/null | base64 | tr -d '\n' > "$PUB"
echo >> "$PUB"
if command -v gh >/dev/null && gh auth status >/dev/null 2>&1; then
  gh secret set NDM_SIGNING_KEY --repo "$REPO" < "$KEY"
  echo "Saved the private key as the NDM_SIGNING_KEY secret of $REPO."
else
  echo "gh is not signed in: add $KEY as the secret NDM_SIGNING_KEY in the repository settings yourself."
fi
echo "Private key: $KEY (back it up offline)"
echo "Public key (safe to share):"
cat "$PUB"
