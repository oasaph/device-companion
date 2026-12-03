# Documentation conventions

[Documentation](README.md)

Write for the reader's task, not the order in which features were implemented. Keep the root README useful to someone deciding whether to use Device Companion; put procedures, implementation details and investigation records in their respective guides.

## Choose the right page

| Content | Home |
| --- | --- |
| Purpose, main features, compatibility and first steps | Root [README](../README.md) |
| Installation and first connection | [Get started](getting-started.md) |
| Everyday actions and troubleshooting | [User guide](user-guide.md) |
| Build, test and capture commands | [Development](development.md) |
| Platform/driver design and contribution boundaries | [Architecture](architecture.md) |
| Test results, environments and remaining limits | [Verification](verification.md) |
| Byte-level facts and candidate protocol behavior | [Capability ledger](CAPABILITIES.md) and linked evidence |

Do not append development-session notes to the root README. Update the relevant guide when behavior changes, and record verification separately. Keep raw captures at their existing paths; link to them rather than duplicating their payloads across user documentation.

## Write scannable Markdown

- Use one descriptive H1 per page and sentence-case headings without skipped levels.
- Use action headings for procedures, such as “Grant device access,” and noun headings for explanations.
- Use numbered steps for ordered work; bullets for unordered features or caveats.
- State prerequisites and the working directory before commands. Use fenced code blocks with a language.
- Put a safety warning before the action it affects, not after the command.
- Use **bold** for control labels and backticks for paths, commands, settings keys and protocol values.
- Prefer short paragraphs and descriptive relative links. Avoid “click here” and manually duplicated tables of contents. The root README may open with one compact fact row of at most four status badges (release, license, CI), each linking to its real target; do not add shields for static attributes.
- Use tables for real comparisons, not page layout. A screenshot needs useful alt text and a caption identifying platform/language when that matters.
- Store public images under `docs/images/`, never link README screenshots to ignored `artifacts/` outputs. Remove identifying paths, unrelated windows or sensitive information before publishing an image.

## Keep claims verifiable

- Separate **implemented**, **build-tested**, **runtime-tested** and **hardware-verified**. A cross-build is not a Linux device test.
- Name the model and transport for hardware claims. Shared USB IDs do not establish compatibility with other products.
- Distinguish configuration writes from firmware programming. Keep limitations visible where users may act on them.
- Do not invent public release links, badges, license terms, maintainers, support channels or test results.
- Label historical reviews and snapshots explicitly. Do not turn a past “not yet tested” statement into a present claim without checking newer evidence.
- Keep serialized keys, report fields and device IDs invariant; translate prose and UI labels, not wire/schema contracts.

## Research behind this structure

These guidelines apply the following primary references without requiring a documentation website or a new toolchain:

- [GitHub: About READMEs](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/about-readmes) — explain purpose, usefulness, getting started and help; use repository-relative links.
- [Diátaxis: Start here](https://diataxis.fr/start-here/) — separate practical tasks, reference facts and explanatory context. Use only the document types the project actually needs.
- [Google: Headings and titles](https://developers.google.com/style/headings) — sentence case, descriptive titles and logical heading hierarchy.
- [Google: Procedures](https://developers.google.com/style/procedures) — prerequisites, clear ordered actions and commands in context.
- [Google: Cross-references](https://developers.google.com/style/cross-references) — descriptive links rather than duplicated instructions.

## Review a documentation change

Check local links, heading fragments, image paths and command locations. Compare platform claims with the current implementation and verification record. Documentation-only changes need no hardware writes or application rebuild. Read the rendered page when layout or imagery changes; report any preview limitation rather than claiming visual verification.
