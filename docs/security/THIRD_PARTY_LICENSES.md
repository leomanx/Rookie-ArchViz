# Third-Party Licenses & Dependency Inventory

## Runtime & Build Dependencies

- **Zero Third-Party NuGet Packages**: `Rookie-ArchViz` ships without external NuGet dependencies, bundled AI model weights, Blender/FFmpeg binaries, textures, or scraped artwork.
- **.NET / WPF**: Framework prerequisites supplied by Microsoft (`.NET 8 Windows Desktop Runtime` for Standalone Studio and Revit 2026.4; `.NET 10` when compiling the bridge against Revit 2026.5+).
- **Autodesk Revit API**: `RevitAPI.dll` and `RevitAPIUI.dll` are compile-time local references only (`Private=false`) inside `src/RevitBridge.2026`. **No Autodesk binaries are copied or redistributed** in this repository or in release packages. Autodesk and Revit are registered trademarks or trademarks of Autodesk, Inc. Users must supply their own licensed Autodesk Revit installation to use the optional Revit Add-in.

## Bundled Open-Source Fonts (SIL Open Font License 1.1)

Three unmodified font families under the **SIL Open Font License 1.1 (OFL-1.1)** are embedded for offline Presentation Board and Markup typography:

1. **Sarabun** (Thai & Latin — Regular, Bold, Italic, BoldItalic)
2. **Lato** (Latin Sans-Serif — Regular, Bold, Italic, BoldItalic)
3. **Crimson Text** (Latin Serif — Regular, Bold, Italic, BoldItalic)

Their original unmodified copyright notices and `OFL.txt` licenses live alongside the font files under `src/Studio.Desktop/Assets/Fonts/` and are copied into packaged builds under `app/Assets/Fonts/`. Provenance commit and SHA-256 hashes are recorded in [FONTS.md](FONTS.md) and `src/Studio.Desktop/Assets/Fonts/inventory.json`. Under OFL-1.1, the fonts themselves may never be sold by themselves. `Segoe UI` remains an optional Windows-provided system fallback and is not redistributed.

## Test Fixtures & Documentation Assets

- `tools/test_fixtures/view.png` is an original geometric test illustration generated specifically for automated verification in this repository.
- Project-wide usage, modification, and strict non-commercial distribution terms for `Rookie-ArchViz` are governed by the root [LICENSE](../../LICENSE) file.
