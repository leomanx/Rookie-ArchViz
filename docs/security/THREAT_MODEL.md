# Security & Privacy Boundaries

## Local-First & Immutable Project Storage

- **Untrusted Manifest & Path Validation**: Project manifests (`manifest.json`), companion JSON files, `.avproject` archives, and `.arpreset` files are strictly schema- and bounds-checked. Relative paths are validated against directory traversal (`..`), absolute drives, UNC shares, Windows reserved device names, Alternate Data Streams (ADS), and reparse points (symlinks/junctions).
- **Non-Destructive Source Integrity**: Imported or captured source images (`source/input.png` or `input.jpg`) are hashed with SHA-256 on creation and verified on load/save. Image edits, markup layers, regional refinements, and AI runs write new immutable outputs or versioned JSON recipes without altering original pixels.
- **No Raw `.rvt` Modification on Capture**: `Send to Studio` runs inside a read-only Revit external command (`TransactionMode.ReadOnly`) using `Document.ExportImage`. It never modifies your `.rvt` model and never stores your raw `.rvt` file path in the portable manifest (only an anonymized SHA-256 fingerprint of `Document.CreationGUID` for safe return matching).
- **Controlled Return to Revit**: Importing an AI render or Presentation Board back into Revit (`Receive image`) always prompts for explicit user confirmation in Revit before running a bounded `Transaction` (`ImageView.Create` or `ImageType.ReloadFrom` on an unshared draft board).

## API Keys & Cloud AI Privacy (OpenRouter BYOK)

- **Zero Telemetry & Offline Operation**: Local features (Revit capture, image adjustments, presets, vector markup, presentation board, typography, `.avproject` archives, HTML review export, and return to Revit) make **zero network requests**.
- **Bring Your Own Key (BYOK)**: Cloud AI rendering is 100% opt-in via your own OpenRouter API key. No developer backend or proxy sits between your machine and OpenRouter (`https://openrouter.ai/api/v1/`).
- **Windows DPAPI Encryption**: Saved keys are encrypted with Windows Data Protection API (`CryptProtectData`, Current-User scope) at `%LOCALAPPDATA%\RookieArchViz\Secrets\openrouter.key`—outside project folders and `.avproject` archives—or entered temporarily for a single session.
- **Confidentiality Notice**: When you click **Preflight and render one image** (or **Create AI draft**) and confirm the prompt dialog, the selected input image (or cropped region) and prompt text are transmitted over HTTPS to OpenRouter and the pinned model provider (`seed`, `black-forest-labs`, `google-ai-studio`, or `openai`). Do not upload images subject to strict NDA or data-residency prohibitions unless approved for those cloud AI providers.

## Operational Scope Limits

- Packages and binaries built from this repository are **unsigned community builds** (not Authenticode code-signed installers) and are not hardened as a multi-tenant sandbox against malicious processes running under the same Windows user account.
- Keep projects on local NTFS/SSD drives (`%LOCALAPPDATA%` or a dedicated local folder such as `C:\ArchViz-Projects`). Avoid active cloud-sync folders (OneDrive/Dropbox) or network shares while editing to prevent file-locking conflicts or unintended cloud syncing of confidential drafts.
