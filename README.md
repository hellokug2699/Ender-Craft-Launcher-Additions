# Ender Craft Launcher Additions

Official distribution repository for **Ender Craft Launcher (ECL)** optional Additions packages (`Feature` and `Data` additions).

## Repository Layout

- `catalog.json` — Signed official Additions catalog consumed by ECL (`https://raw.githubusercontent.com/hellokug2699/Ender-Craft-Launcher-Additions/main/catalog.json`).
- `catalog.json.sig` — Detached RSA-PSS-SHA256 signature envelope verified against `trust/additions-trust.json`.
- `trust/additions-trust.json` — Public trust anchor matching `build/additions-trust.json` in `hellokug2699/Ender-Craft-Launcher`.
- `scripts/publish-addition.ps1` — Helper script to upload release assets (`additions-<id>-<version>/<id>-<version>.zip`), update `catalog.json`, and sign `catalog.json.sig`.
- `.github/workflows/validate-catalog.yml` — Read-only verification workflow for pull requests and pushes (never publishes).
- `.github/workflows/publish-additions.yml` — Manual release workflow for publishing Additions assets and updating the signed catalog.

## Download Channels & Asset Convention

- Official catalog:
  - `https://raw.githubusercontent.com/hellokug2699/Ender-Craft-Launcher-Additions/main/catalog.json`
  - `https://raw.githubusercontent.com/hellokug2699/Ender-Craft-Launcher-Additions/main/catalog.json.sig`
- Release assets:
  - Tag format: `additions-<additionId>-<version>`
  - Asset filename: `<additionId>-<version>.zip`
  - Download URL: `https://github.com/hellokug2699/Ender-Craft-Launcher-Additions/releases/download/additions-<additionId>-<version>/<additionId>-<version>.zip`

## Security

Every catalog update is signed offline or in a protected release environment using RSA-PSS-SHA256. ECL verifies `catalog.json.sig` against the bundled `additions-trust.json` before displaying or downloading any package, and verifies both the archive SHA-256 and per-file hashes before installation.
