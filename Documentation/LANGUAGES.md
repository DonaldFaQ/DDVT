# Language packages for DDVT-Toolset

## Add a language

1. Copy `de.localized_text` from the `languages` folder next to the executable. For Russian, name the copy `ru.localized_text`.
2. Keep the English keys on the left unchanged. Translate the values on the right and save as UTF-8.
3. Add a matching PNG flag, such as `ru.png`. The included flag measures 150 × 90 pixels.
4. Set `Language.Name` to the display name, such as `Русский`.
5. Restart DDVT-Toolset. The filename supplies the language code and the header supplies the display name.

Language packages require no installed Windows language or .NET culture. Without a header, the available culture name or filename is displayed. Packages with invalid JSON or no usable strings are skipped. If the flag is missing or unreadable, the language code is displayed. English and the US flag are built into the executable. The selector is hidden when no external packages are available.

## Selection at startup

The manual selection is stored in the `Language` field of the global `DDVT-Toolset.settings`. If available, that language remains selected after a restart. Otherwise, the application checks the exact Windows display language, its parent language and finally English. Automatic detection leaves the settings unchanged.

## Structure and maintenance

~~~json
{
  "Language": {
    "Name": "Deutsch"
  },
  "Strings": {
    "Cancel": "Abbrechen",
    "Save RPU": "RPU speichern",
    "{0} files saved": "{0} Dateien gespeichert"
  }
}
~~~

All translations belong under `Strings`. `Language` contains the display name. Each English key appears once per package and can be reused throughout the application.

- Preserve capitalization, punctuation, spaces and line breaks in keys. JSON uses `\n` for a line break.
- Placeholders such as `{0}` and `{1}` may change position. Preserve their count and numbering. Missing, empty or invalid entries fall back to English.
- Retrieve new WPF strings through calls such as `T("Save RPU")` or `T("{0} files saved", count)`. Add the English key and German value to `languages/de.localized_text` at the same time. This also applies to warnings and errors.
- Publishing copies .localized_text and PNG files to `dist/languages`. Maintain the bundled German package in the source project. A new build updates the distributed files.
- Technical logs, media metadata, original scripts and external tool output retain their original language.
