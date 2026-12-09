# Localization regression checks

From the repository root, run `dotnet run --project Tests/Localization.Tests -c Release`. The release workflow runs this command before publishing. The checks use the repository's .NET SDK, read local files and use temporary directories for simulated preferences. They do not change the Windows language, lock the workstation or send analytics.

## What runs

- The production selection, formatting and resource loader run against the same embedded resource names used by the app. Tests exercise preference order, Chinese scripts and regions, invalid inputs, first launch, restart, unreadable files, atomic save failure and retry, right-to-left isolation, toast escaping and English fallback with the original arguments.
- Every catalog is checked against English and the advertised language list. Validation reports the language and message key for missing, duplicate, stale or empty translations, invalid placeholders, changed paragraph breaks and missing plural forms. A fingerprint covers both the English message and its translator comment. Each English placeholder must appear in its comment. Tests include deliberately broken source and translation fixtures.
- The production Diagnostics view models run with a controllable dispatcher, simulated session and fake analytics and export services. The suite switches languages while a refresh is queued and an export is pending. It checks label updates, action counts, retained expansion state, cached notices and the availability of **Lock now**.
- XAML checks cover captions, tooltips, accessibility labels, inline text, style setters and references to English keys. Roslyn checks C# assignments to visible control properties, public string properties on view models, picker descriptions, accessibility setters, notification keys and the app's status helpers. It follows local initializers, conditionals, interpolated strings, switch arms and status callbacks. The checker also detects misspelled deferred keys in existing resource namespaces.

## Published resources

The release packaging test opens the published `LockscreenGif.dll` and checks
the embedded language list, English source and every translated catalog against
the files validated in the checkout. To check a specific build, run
`dotnet run --project Tests/Localization.Tests -c Release -- --published-app artifacts/app/LockscreenGif.dll`.

## Invariant values

Log and report wording, analytics values, executable names, paths, native names in the language picker, control IDs and editable numeric/timecode formats keep their defined representations. In the video resolution picker, the standard mode names `480p`, `720p`, `1080p` and `1440p` are invariant. A middle dot separates two already-localized output settings. The literal exemptions in the source checker are confined to those editor locations. Changes to other displayed words still require an English entry, translator context and translations.

The C# check operates on syntax. When adding a UI helper that receives text through another API, extend the checked sinks and add a failing fixture. The checks cannot judge translation quality or detect rendered clipping. For those, review the translations in context and run the [Windows Sandbox UI scenarios](../../scripts/Test-LocalizationUI.ps1).
