# Bundled font inventory — 2026-12-02

Unmodified TTF files downloaded from the official Google Fonts repository at commit `3be84ecb1cb6f259e6766badc72d86fcb28f5232`:

| Family | Role | Original license |
| --- | --- | --- |
| Sarabun | Thai/Latin captions and general text; default for new text | https://raw.githubusercontent.com/google/fonts/3be84ecb1cb6f259e6766badc72d86fcb28f5232/ofl/sarabun/OFL.txt |
| Lato | Latin sans serif headings | https://raw.githubusercontent.com/google/fonts/3be84ecb1cb6f259e6766badc72d86fcb28f5232/ofl/lato/OFL.txt |
| Crimson Text | Latin serif/editorial headings | https://raw.githubusercontent.com/google/fonts/3be84ecb1cb6f259e6766badc72d86fcb28f5232/ofl/crimsontext/OFL.txt |

Each family includes Regular, Bold, Italic and BoldItalic; no modifications or renames. All three license files were read before bundling. OFL 1.1 permits embedding/redistribution with software when the copyright and license accompany the font. Fonts are not sold separately. Files are embedded as WPF resources; notices are human-readable files in app/Assets/Fonts. Hash inventory: src/Studio.Desktop/Assets/Fonts/inventory.json.

WPF tests resolve actual packaged glyph typefaces (including BoldItalic), verify the embedded resource URI, and confirm a Thai glyph in Sarabun. Project layers store family/style/size/alignment rather than duplicating font binaries in every archive. Missing script glyphs may still use Windows fallback; this is not a print/ICC color-management pipeline. Segoe UI is only a Windows-provided legacy option and is not bundled.
