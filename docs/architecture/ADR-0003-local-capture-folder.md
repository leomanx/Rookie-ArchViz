# ADR 0003 — Local capture default and per-user folder selection

Status: implemented for Gate 0; host verification recorded separately.

Revit captures now default to `%LOCALAPPDATA%/RookieArchViz/Projects/Capture-<id>`. This avoids choosing Windows Documents, which is commonly redirected into cloud-synced folders such as OneDrive. There is no automatic migration or deletion of earlier projects.

The ribbon's Capture Folder command selects an existing directory for future captures. A small versioned per-user `capture-settings.json` under `%LOCALAPPDATA%/RookieArchViz` stores that preference. It is outside portable projects. No credentials, executables, provider URLs or scripts are accepted. Settings are bounded to 16 KiB, parsed with unknown fields rejected and atomically replaced. Invalid/corrupt/unsupported preferences fail explicitly on capture; Capture Folder can replace them. The command is available without an open document and does not use a transaction to modify a model.

UNC/device paths, mapped network drives and existing junction/symlink ancestors are rejected. Local drive paths are validated using the same segment rules as portable projects, including device names and ADS. This is a local filesystem destination policy, not an OS sandbox: an explicitly selected local folder could still be managed by another synchronization application.

Shared Core owns preference/path validation with no Autodesk/WPF dependency. The Revit adapter owns the native folder picker and API context. A directory selection never overwrites a project: every capture receives a new UUID folder. Output history remains non-destructive.

If launching Studio fails after a successful save, the adapter reports success with a command link to open the saved project directory and an expandable full path. This avoids relying on a long path that Revit abbreviates in its compact dialog. Opening the directory requires an explicit click; the allocated, validated folder is passed directly to the Windows shell, never interpreted as executable arguments. Failure to open the directory leaves the snapshot intact.

`tools/Update-RegisteredDevPackage.ps1` refreshes only the known per-user Gate 0 registration inside this workspace's `.artifacts` directory. It rejects foreign registration identities, linked package paths, Revit running and binary file locks; makes a full package/registration backup; preserves the manifest path. This is a development convenience, not a production installer/update system. No project or RVT is migrated or modified by it.
