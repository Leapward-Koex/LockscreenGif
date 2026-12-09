# App localization

On first launch, Lockscreen Gif selects the best available match for the
user's Windows language preferences and saves it. Users can change it instantly
in **Settings → Language** without losing their work. All app-owned UI text,
including text added in future changes, must be translatable.

## Launch languages

The first localized release supports 22 language choices, including both
Chinese scripts and right-to-left Arabic. English (US) is the source and
fallback language.

The app bundles its [language list](../LockScreenGif/Strings/languages.json)
and [translated catalogs](../LockScreenGif/Strings/Translations) in the application
assembly. Both distributions use this same assembly. Language changes use these
local resources and never invoke a translation service.

| Language in the picker | Saved tag | Language in the picker | Saved tag |
| --- | --- | --- | --- |
| English (United States) | `en-US` | Polski | `pl-PL` |
| Deutsch | `de-DE` | Русский | `ru-RU` |
| Español (España) | `es-ES` | Українська | `uk-UA` |
| Français | `fr-FR` | Türkçe | `tr-TR` |
| Italiano | `it-IT` | 日本語 | `ja-JP` |
| Nederlands | `nl-NL` | 한국어 | `ko-KR` |
| Português (Brasil) | `pt-BR` | 简体中文 | `zh-Hans` |
| العربية | `ar` | 繁體中文 | `zh-Hant` |
| Čeština | `cs-CZ` | ไทย | `th-TH` |
| Magyar | `hu-HU` | Tiếng Việt | `vi-VN` |
| Svenska | `sv-SE` | Bahasa Indonesia | `id-ID` |

Use one catalog of supported [BCP 47 tags](https://learn.microsoft.com/en-us/windows/apps/design/globalizing/manage-language-and-region),
native names, text directions and fallback variants for language matching,
Settings and release checks. Adding a language should require only catalog
data, translations and validation.

## Selection and persistence

1. Resolve the language before the first visible frame, including the window
   title, first-run analytics notice and launches from a notification. A valid
   saved tag takes precedence, even after Windows language changes or app updates.
2. On a new install or upgrade without a preference, read the user's
   [Windows preferred languages](https://learn.microsoft.com/en-us/uwp/api/windows.system.userprofile.globalizationpreferences.languages)
   in order. Keyboard layout, region and Windows install language do not decide
   the UI language. Skip invalid entries.
3. For each preference, try a case-insensitive exact match, then a compatible
   script and the catalog's default regional variant for that language before
   moving to the next preference. Respect explicit scripts. For Chinese without
   a script, use Traditional for TW, HK and MO, and Simplified otherwise.
   Never substitute one explicit script for another.
4. If no language matches or detection fails, use English. Save the resolved
   tag once, including an English fallback. On subsequent launches, use the
   saved language. If the saved tag is invalid, unsupported or unreadable,
   fall back to English and preserve the file until the user makes a selection.

| Saved tag | Windows preferences, in order | Result |
| --- | --- | --- |
| None | `fi-FI`, `fr-CA`, `de-DE` | `fr-FR` |
| None | `sv-FI`, `en-US` | `sv-SE` |
| None | `zh-HK`, `en-US` | `zh-Hant` |
| None | `zh-Hans-TW` | `zh-Hans` |
| None | `en-NZ` or no usable preferences | `en-US` |
| `ja-JP` | `de-DE` | `ja-JP` |
| Invalid or unsupported | `de-DE` | `en-US` |

Put a keyboard-accessible language picker near the top of Settings. Show the
active choice and list languages by their native names in a stable order.
Windows language detection runs only when there is no saved preference.
After that, users choose a language directly from the list. Changing the app
language never changes Windows settings.

Apply a selection immediately, without a Save button, confirmation or restart.
Merely opening or dismissing the list leaves the preference alone. Save the
tag per Windows user, independently of analytics and other preferences, using
the [existing atomic save pattern](../LockScreenGif/Services/LockscreenPreferences.cs).
If saving fails, keep the new language for this session, preserve the last
successful save and show a localized warning. Selecting the same language
again retries the save. When selections change rapidly, an older save must
never overwrite the latest choice.

## What changes immediately

- Refresh the shell, Settings, window title, open app-owned UI, accessibility
  text and reading direction in place. Refresh cached pages before they next
  appear. Avoid a flash of the old language. Preserve focus and scroll position
  where the new layout allows.
- Keep the current workflow step, selected media, trim points, uncommitted
  input, playhead, generated GIF, diagnostic session and expanded findings.
  Changing language must never repeat an action, invalidate output, restart
  a countdown, dismiss a warning or record a new page view.
- Keep message IDs and arguments for dynamic text. Render progress, validation,
  errors and asynchronous results in the active language, even if the operation
  started in another language. Use stable values for logic. For example,
  [Diagnostics](../LockScreenGif/ViewModels/DiagnosticsViewModel.cs) must use
  the underlying phase to decide when **Lock now** is available. Translating
  “Waiting for lock” must have no effect on that decision.

## Text coverage and boundaries

| Surface | Requirement |
| --- | --- |
| App UI | Cover XAML, C#, view models, custom controls and service-generated messages. Include navigation, prerequisites, editor summaries, Settings, privacy notices, dialog buttons, countdowns, tooltips, keyboard hints and any app-authored accessibility labels. |
| Errors and Diagnostics | Translate findings, severity labels, explanations and recovery actions. Map technical failures to useful localized messages. Keep raw OS errors, paths and codes separate as technical detail. |
| Windows integration | Translate app-supplied picker labels and new notification text. Keep toast XML, escaping and paths in code. Windows owns picker chrome, permission prompts and previously delivered notifications. |
| Stable data | Preserve user content, filenames, commands, IDs, log and report formats, analytics contracts and machine-readable values. The installer wizard and external documentation are separate translation projects. |

Ship every advertised language in both the MSI and ZIP. Selection and switching
must work offline without downloading a language pack. If a translation is
missing, empty or malformed at runtime, use the English message with the same
arguments. A failed lookup must never crash the app or leave a resource key,
raw placeholder or blank label on screen.

## Writing and translating strings

Use the [English resource file](../LockScreenGif/Strings/en-us/Resources.resw)
as the source of truth. Give every entry a stable, descriptive key and a
required translator comment. Include the screen, control, meaning, trigger,
and any tone or space constraints. Describe each placeholder's type, example
and meaning, plus terms that must remain unchanged. Reuse a key only where
the meaning and grammar match.

| Example key | English text | Context sent to the translator |
| --- | --- | --- |
| `Editor_SetStart` | Set start to current frame | Video editor button. Moves the start of the selected clip to the playhead. It does not apply the GIF. Use a short imperative. |
| `Apply_SetLockScreen` | Set lock screen | Preview button. Applies the prepared GIF as the Windows lock-screen image. It does not lock the computer. |
| `Diagnostics_LockCountdown` | Locking screen in {0}… | Dialog title updated every second before the PC locks. {0} is an integer from 5 to 1, for example 3. Preserve the placeholder. |

- Translate complete messages. Allow argument reordering and use the target
  language's [plural rules](https://cldr.unicode.org/index/cldr-spec/plural-rules)
  for counts. Avoid English word fragments and concatenated sentences.
- Maintain a glossary for Windows UI terms, product names, GIF, frame, trim,
  apply and lock. Preserve distinctions between success, partial failure,
  cancellation and unverified results. Updating cache files cannot establish
  that Windows displayed an animation.
- Run machine translation during development using source strings, comments,
  the glossary and synthetic examples only. Never submit runtime values or
  user data. Flag changes to source text or context for retranslation and
  preserve translations of unchanged entries.

### Updating a translation

1. Add the English message and its comment to the source file. For a count,
   provide both English forms, even when a translation can use the same wording.
   Consult the [glossary](../LockScreenGif/Strings/glossary.json) for product
   names, Windows terms and existing button labels in the target language.
2. Run `python scripts/Get-TranslationBatch.py de-DE` from the repository root,
   substituting the target tag. Each entry includes the English message, full
   translator note, existing translation and source fingerprint. Use `--limit`
   to work in small batches or `--all` to review unchanged entries. The command
   only reads local files.
3. Translate each requested key in the target catalog. Copy its fingerprint
   after reviewing both the wording and the context. Keep placeholders exactly
   as written, in the order the translation requires. Preserve unchanged entries.
4. Run `dotnet run --project Tests/Localization.Tests -c Release` to validate
   the catalogs and exercise language selection, switching and error recovery.

Ordinary WinUI labels bind to the shared `Strings` resource. Code-generated
text uses `Loc.Get` or `Loc.Plural` with stable keys. For an outcome that stays
visible, retain its key and arguments so the old outcome can be translated
again without repeating the operation. The selected tag is stored as a JSON
string in `%LOCALAPPDATA%\LockscreenGif\language.json`.

## Formatting, layout and accessibility

Use the selected language for wording and plurals. Respect Windows regional
formats for displayed dates, numbers and percentages. Keep [editable video
timecodes](video-editing.md#editing-and-playback) and their examples consistent
with the existing invariant parser, including the decimal point in `mm:ss.fff`.

Keep controls usable by keyboard, preserve visible focus and allow longer
labels to wrap or reflow at increased text sizes. Translate existing accessibility
text alongside visible labels. Adding screen-reader support or testing with a
screen reader is outside the scope of this feature.

Update [reading direction](https://learn.microsoft.com/en-us/windows/apps/design/globalizing/adjust-layout-and-fonts--and-support-rtl)
for right-to-left languages. Mirror navigation and directional icons while
keeping media, timeline chronology and timecodes in their original orientation.
Isolate filenames, paths and codes so mixed-direction text remains readable.

## Acceptance checks

1. **Every change.** Fail CI for hard-coded UI text in XAML and C#, missing
   context, duplicate keys, empty values, invalid format strings or changed
   arguments. Document exceptions for invariant values. Report missing or stale
   translations and missing plural forms by language and key, and block releases
   until resolved. Verify that the published app assembly contains the same
   English source, language list and translated catalogs that passed validation.
   Test the checks with deliberately broken resources.
2. **Startup and recovery.** Automate the selection table, first upgrade,
   invalid preferences, blocked reads and writes, retry, repeated switching
   and restart. Verify that changing Windows preferences after first launch
   leaves the saved app language unchanged. Test missing resources and offline
   startup with analytics off.
   Language selection needs no new analytics event.
3. **Live switching.** Switch languages in Settings with an editor draft and
   a cached Diagnostics page. Return to each and verify retained state and
   translated messages. Test a pending callback and the waiting-for-lock phase
   with fakes. Confirm the same actions remain available and run only once.
4. **Layout and accessibility.** Run GIF and video flows, Settings and
   Diagnostics at minimum window size and increased text scaling. Use
   [pseudo-localization](https://learn.microsoft.com/en-us/windows/apps/design/globalizing/prepare-your-app-for-localization#pseudo-localization)
   with marked, expanded strings to spot literals and clipping. Check keyboard
   navigation, visible focus, tooltips and reading direction in German, Japanese
   and Arabic, then switch back.
5. **Distribution.** On a clean Windows profile, verify every language loads
   offline from the [installed MSI and extracted ZIP](build.md#publish-and-validate).
   Check first paint, picker labels, a notification and restoration after restart.

### Running the checks

Run `dotnet run --project Tests/Localization.Tests -c Release` for catalog
validation and behavior tests. The [test guide](../Tests/Localization.Tests/README.md)
describes the literal checks, broken-resource fixtures and deliberately invariant
values. The CI workflow runs this suite on Windows.

On a Windows host with Windows Sandbox enabled, run
`./scripts/Test-LocalizationUI.ps1` from the repository root. The script
publishes an instrumented app and starts a fresh, network-disabled guest for
each text scale (100% and 125% by default). It exercises Settings, Diagnostics,
the GIF preview, the video editor and the completed workflow at the minimum
window size in every language and an expanded pseudo-language. It also starts
a second process to verify the saved language on the first shell frame. The
layout scenarios open and scroll the native language menu, then open and
cancel the Diagnostics countdown dialog. The notification check compares the
German text sent by the app with the entry Windows accepted into notification
history. Windows controls whether a banner is displayed.
Each run leaves its scale, layout measurements and result in
`out/localization-ui/`. The UI scenario uses synthetic media state and never
locks the workstation or applies an image.

To exercise the shipping packages, publish the release profile from the
[build guide](build.md), then follow the [offline distribution test](../Tests/Localization.Distribution/README.md).
It builds an MSI and ZIP, installs or extracts each in Windows Sandbox,
and uses Windows UI Automation to switch languages in the production app.
The production executable does not contain the UI test scenario.
