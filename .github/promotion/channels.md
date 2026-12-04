# Channels

Submit in this order. Each item depends on the one above it: the landing page must be live before
anyone is sent to it, and the repository metadata must be set before a card is rendered from it.

Prerequisites shared by every item: the promotion pull request is merged, the Pages deployment is
green, the repository description, topics and homepage are set, and
`https://oasaph.github.io/device-companion/` returns 200.

## Status

| Channel | Status | Date |
| --- | --- | --- |
| git-hub.dev | Submitted, under review | 2026-12-03 |
| awesome-avalonia | Pull request [#317](https://github.com/AvaloniaCommunity/awesome-avalonia/pull/317) open | 2026-12-03 |
| WinGet | Pull request [#496955](https://github.com/microsoft/winget-pkgs/pull/496955) open: validation passed, awaiting moderator review | 2026-12-04 |
| Show HN | Drafted, not posted | — |
| r/opensource | Drafted, not posted | — |
| r/MouseReview | Drafted, not posted | — |
| dev.to | Outline only | — |
| LinkedIn | Copy drafted | — |
| Instagram | Caption drafted | — |

Record the date when a row changes; keep the status honest when a channel rejects or blocks the
submission.

## 1. git-hub.dev

- URL: https://www.git-hub.dev/#submit
- Artifact: repository URL, the two-paragraph description from [launch-copy](launch-copy.md),
  hashtags `#opensource #windows #linux #mouse #peripherals #hid`, and the maintainer's Instagram
  handle.
- The handle field is required by the live form and is displayed on the public card, so the
  maintainer must supply it; the description field caps at 500 characters and the hashtag field at
  10 tags.
- Prerequisite: the live landing page and the uploaded social preview, because the card renders
  from the repository metadata.
- If the form has no Instagram field at submission time, leave it empty and submit; it is optional
  profile data, never a blocker.

## 2. awesome-avalonia

- URL: https://github.com/AvaloniaCommunity/awesome-avalonia
- Artifact: one line in the `### Other` list, inserted at its alphabetical position:

  ```markdown
  - [Device Companion](https://github.com/oasaph/device-companion) - Open-source, local-first peripheral companion: built-in IF-603 and G535 profiles plus read-only JSON descriptors for other HID devices.
  ```

- Prerequisite: read the repository's `CONTRIBUTING.md` first; the branch is `add-device-companion`
  and the pull request title is `Add Device Companion`.
- One line, no badge, no second entry, no edit to another list.

## 3. WinGet

- URL: https://github.com/microsoft/winget-pkgs
- Artifact: `manifests/o/oasaph/DeviceCompanion/0.3.0` with installer, locale and version YAML;
  pull request title `New package: oasaph.DeviceCompanion version 0.3.0`.
- Prerequisite: `winget validate` passes locally against the release MSI, its SHA-256 and the
  AGPL-3.0-only license metadata.
- The 0.2.0 submission ([#496501](https://github.com/microsoft/winget-pkgs/pull/496501)) was
  closed on 2026-12-03 because the Microsoft CLA was unsigned; its three manifest files stay on
  branch `device-companion-0.2.0` of `oasaph/winget-pkgs` as the record.
- On 2026-12-04 the repository owner signed the individual Microsoft CLA by replying
  `@microsoft-github-policy-service agree` on the open pull request. The agreement is
  comment-based, with no PDF to sign or upload, and account-level; `license/cla` now passes.
- Validation on [#496955](https://github.com/microsoft/winget-pkgs/pull/496955) is complete and
  green: pull request, manifest, URL, URL domain, manifest policy, catalog content, installer
  scan, installation (29m29s in the pipeline's VM), installer metadata and validation completed
  all pass, with `license/cla` green. Labels `Azure-Pipeline-Passed`, `Validation-Completed` and
  `New-Package` are set; merge waits on a volunteer moderator's approval.
- Submission is repeatable: [`winget-submit.yml`](../workflows/winget-submit.yml) fires when a
  release is published and re-runs one version on demand; the release pipeline also dispatches it
  explicitly, because a release created with `GITHUB_TOKEN` raises no workflow-starting event. It
  regenerates and validates the manifests from
  [`packaging/windows/winget`](../../packaging/windows/winget), and opens the pull request; it
  needs the `WINGET_PKGS_TOKEN` secret and an existing fork of the upstream repository. A re-run for a
  version that was already submitted is skipped, and the CLA agreement stays a manual legal act.
- Do not advertise the `winget install` command in the README or the site until the package is
  merged and visible to clients.

## 4. Show HN

- URL: https://news.ycombinator.com/submit
- Artifact: the title and body from [launch-copy](launch-copy.md).
- Prerequisite: post from the maintainer account, mid-week, and stay available to answer protocol
  questions in the thread.
- One submission only. If it does not gain traction, do not repost the same link.

## 5. r/opensource

- URL: https://www.reddit.com/r/opensource/submit
- Artifact: the r/opensource variant from [launch-copy](launch-copy.md).
- Prerequisite: check the current subreddit rules for self-promotion flairs before posting.

## 6. r/MouseReview

- URL: https://www.reddit.com/r/MouseReview/submit
- Artifact: the r/MouseReview variant from [launch-copy](launch-copy.md).
- Prerequisite: the post must carry device facts, not a feature list; this subreddit reads vendor
  protocol claims closely. Answer Bluetooth questions with the capability ledger, not with a
  promise.

## 7. dev.to

- URL: https://dev.to/new
- Artifact: an article expanded from the 400-character outline in
  [launch-copy](launch-copy.md).
- Prerequisite: publish after the channel above so the article can link to a live thread.

## 8. LinkedIn

- Audience: the maintainer's professional network; a product-and-engineering story, not a device review.
- Artifact: the LinkedIn block from [launch-copy](launch-copy.md).
- Prerequisite: the repository and landing page are live; the post links the repository, not an installer.

## 9. Instagram

- Audience: desk-setup and open-source short-form.
- Artifact: the caption from [launch-copy](launch-copy.md) with the social card or an Overview screenshot.
- Prerequisite: "Link in bio" must point at the repository or landing page before posting.

## Fallback lines

Use these verbatim when a channel blocks or rejects the submission, and record the reason in the
status table instead of retrying silently.

- Rejected directory entry: `Submitted on <date> and rejected by the maintainers; the repository is unchanged and no re-submission is planned without a new request from them.`
- Blocked by a bot or a validation pipeline: `Submitted on <date>; the automated check blocked it with: <exact message>. Not advertised until it is accepted.`
- Form unreachable: `The submission form returned <status> on <date>; retried once, still unavailable. Nothing else changed.`
