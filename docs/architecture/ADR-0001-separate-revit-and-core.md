# ADR 0001 — Separate capture adapter and standalone runtime

Status: implemented for Gate 0.

`RevitBridge.2026` alone references RevitAPI/RevitAPIUI. Contracts, Core, CLI, Desktop, Worker and Mock contain no Autodesk types/references. Revit uses a synchronous read-only external command, which is a valid API context. Snapshot/export can still briefly block Revit; mock execution runs only after the command hands off to the detached Studio process. No modeless API calls are made, so no ExternalEvent scaffolding is necessary yet.

Handoff is one versioned on-disk project directory, passed as a single ProcessStartInfo.ArgumentList argument to a fixed adjacent Studio executable. No shell expansion, network listener, pipe or manifest-selected executable. Missing Studio is a recoverable manual-open path. A failed launch after export can leave a valid saved project; inspect Documents/Studio Projects before recapturing.

Use WPF alone now. Named Pipes (ACL, framing, protocol version/correlation/cancel/disconnect tests) and a measured WebView2/canvas spike are future decisions, not dependencies of this slice. Revit 2026.5/2027 require separate net10 adapters and install-location checks. The exact installed 26.4.0.32 runtime config justifies net8.0 here.

Core orchestrates a fixed worker process; adapters own rendering. The identity provider declares runtime capabilities, returned by the worker over bounded stdout. Cancellation kills the process tree; a 30-second timeout bounds execution. Stdout/stderr are each limited to 4096 characters and never logged verbatim. Audit records contain fixed job/status/error codes only.
