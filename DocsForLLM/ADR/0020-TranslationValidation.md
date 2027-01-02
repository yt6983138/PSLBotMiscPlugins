# ADR 0020: Translation validation

- **Status:** Accepted
- **Tracking:** none
- **Recorded:** 2026-12-31
- **Source:** Owner decisions on 2026-12-31.
- **Related:** [ADR 0017](0017-TranslationPlatform.md) (translation platform and pipeline). This record supersedes it on the points listed below, only.

This record does not authorize implementation, deployment, or live data changes. Apply [RepositoryGuide.md](../RepositoryGuide.md) and [PlanningGuidelines.md](../PlanningGuidelines.md).

## Context

ADR 0017 keeps validation in the local tool, with Weblate flags as the check translators see. A broken translation must not hold up a production update, and findings must be visible on the Weblate website, so that translators without Discord contact see them.

## Decision

This applies to UX strings only. Weblate stays hosted.

- **Rule set:** the tool's validator is the only one. No Weblate flags, enforced checks or bulk-edit rules are configured for validation.
- **CI check:** a job in the translations repository, run when Weblate pushes changes to the UX strings, validates the pushed translations and comments on failing ones, but only where Weblate still has the same text. `build-csv` stays local and owner-run.
- **Broken translations:** `build-csv` leaves their cells blank, so the import removes their text and the bot falls back.
- **Broken English:** `build-csv` writes no CSV.
- **Names:** command, subcommand and option names (key role `Name`) stay in English in every language, English variants included. A differing name is an error, and the fix is to clear it. Messages, help and documentation refer to commands by their English names.
- **Copied English:** a translation equal to the English text (line endings aside) gets a warning, whatever its length and role, command and option names included (a copied name is to be cleared, not translated). Only English variants such as `en-GB` are exempt. `build-csv` keeps the text. This is the only warning that the CI check comments on; errors come first within the comment limit. A resolved comment means the text must stay as it is, and the same text is not commented on again.
- **Cleared translations:** `/csv-to-localization` removes a language's text from a string when its cell is blank. It never removes `en-US`, and leaves languages without a column and keys without a row alone. `build-csv` gives a language without a readable file no column.
- **Manual skip:** `build-csv` also leaves blank, with the same effect, translations with an unresolved `!skip` comment from a listed Weblate user. On a source string, the comment skips every language except English. The list is configurable and initially holds only the owner.

## Superseded points of ADR 0017

Everything else in ADR 0017 stands.

| ADR 0017 | Replaced by |
| --- | --- |
| "Merge and validation run locally (owner-run only). No CI for this step." | For validation only, the CI check also runs. The merge stays local and owner-run. |
| "Weblate flags (`max-length`, `regex`, `placeholders`) provide translator-time checks using the same rules." | The CI check's comments are the translator-facing check. The tool also validates names and copied English (see [Decision](#decision)). |
| "Weblate bulk-edit rules mirror the same suffixes." | No such rules. Key roles still come from key-name suffixes and the override list. |
| "The tool writes a validated CSV, including the English column" | Broken and skipped translations are blank in that CSV. Deployment stays through `/csv-to-localization`. |
| `LocalizationTool` has the verbs `export`, `import-csv`, `build-csv` | It also has `weblate-check`, which the CI check runs. |

## Rejected alternatives

- Weblate flags and checks as the translator-facing validation: a second rule set besides the tool's validator.
- Failing the whole build for one broken translation.
- Running the Weblate check on a schedule.

## Consequences

- The translations repository runs a workflow and needs a Weblate API token as a secret.
- A string whose new translation is broken or skipped also loses its older good text in production, and falls back until a valid text is imported.

## Open questions

None.

## Revisions

- 2027-01-02: added the error for translated command, subcommand and option names; the rule was decided on 2026-11-15 but not validated. Consequence: the next import removes existing name translations. Owner decision.
- 2027-01-02: the CI check validates the pushed files instead of the text read from Weblate, because downloading every string was too slow. Owner decision.
- 2027-01-02: added the copied-English warning, because a copy of the English looks translated, bypasses the fallback language and keeps the old text when the English changes. It covers every length and role, names included, since any copy stays on the old text while a cleared translation follows the English. Owner decision.
- 2027-01-02: a blank cell now removes the text on import, and `build-csv` leaves out the column of a language without a readable file, because a translation cleared in Weblate must reach production. Consequence: a broken or skipped string also loses its older good text. Owner decision.
