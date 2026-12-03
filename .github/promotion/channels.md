# Channels

Submit in this order. Each item depends on the one above it: the landing page must be live before
anyone is sent to it, and the repository metadata must be set before a card is rendered from it.

Prerequisites shared by every item: the promotion pull request is merged, the Pages deployment is
green, the repository description, topics and homepage are set, and
`https://oasaph.github.io/device-companion/` returns 200.

## Status

| Channel | Status | Date |
| --- | --- | --- |
| git-hub.dev | Ready to submit | — |
| awesome-avalonia | Ready to submit | — |
| WinGet | Release 0.2.0 manifest prepared | — |
| Show HN | Drafted, not posted | — |
| r/opensource | Drafted, not posted | — |
| r/MouseReview | Drafted, not posted | — |
| dev.to | Outline only | — |

Record the date when an item moves out of `Ready to submit`; keep the status honest when a channel
rejects or blocks the submission.

## 1. git-hub.dev

- URL: https://www.git-hub.dev/#submit
- Artifact: repository URL, the two-paragraph description from [launch-copy](launch-copy.md),
  hashtags `#opensource #windows #linux #mouse #peripherals #hid`, and the Instagram handle only if
  one is supplied by the maintainer.
- Prerequisite: the live landing page and the uploaded social preview, because the card renders
  from the repository metadata.
- If the form has no Instagram field at submission time, leave it empty and submit; it is optional
  profile data, never a blocker.

## 2. awesome-avalonia

- URL: https://github.com/AvaloniaCommunity/awesome-avalonia
- Artifact: one line in the `### Other` list, inserted at its alphabetical position:

  ```markdown
  - [Device Companion](https://github.com/oasaph/device-companion) - Open-source desktop companion for the Hrebos Osiris IF-603 mouse: battery, DPI, polling rate, input testing and per-app mappings on Windows and Linux.
  ```

- Prerequisite: read the repository's `CONTRIBUTING.md` first; the branch is `add-device-companion`
  and the pull request title is `Add Device Companion`.
- One line, no badge, no second entry, no edit to another list.

## 3. WinGet

- URL: https://github.com/microsoft/winget-pkgs
- Artifact: `manifests/o/oasaph/DeviceCompanion/0.2.0` with installer, locale and version YAML;
  pull request title `New package: oasaph.DeviceCompanion version 0.2.0`.
- Prerequisite: `winget validate` passes locally against the release MSI, its SHA-256 and the
  AGPL-3.0-only license metadata.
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

## Fallback lines

Use these verbatim when a channel blocks or rejects the submission, and record the reason in the
status table instead of retrying silently.

- Rejected directory entry: `Submitted on <date> and rejected by the maintainers; the repository is unchanged and no re-submission is planned without a new request from them.`
- Blocked by a bot or a validation pipeline: `Submitted on <date>; the automated check blocked it with: <exact message>. Not advertised until it is accepted.`
- Form unreachable: `The submission form returned <status> on <date>; retried once, still unavailable. Nothing else changed.`
