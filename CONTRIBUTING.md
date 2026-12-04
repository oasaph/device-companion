# Contributing to Device Companion

Contributions are accepted under **AGPL-3.0-only** on an inbound=outbound basis: what you send is
licensed to everyone under the same terms as the project. Read [LICENSE](LICENSE) first.

## Community conduct

Participation in this project requires adherence to the [Code of Conduct](CODE_OF_CONDUCT.md)
(Contributor Covenant 2.1). Report concerns privately to <contato@asaph.dev.br>; conduct reports are
never handled in public issues or pull requests.

## Sign off every commit

This project uses the [Developer Certificate of Origin 1.1](DCO), not a Contributor License
Agreement. Contributors retain copyright; there is no copyright assignment and no CLA.

Every commit must end with a line naming you as the author and certifying the DCO:

```console
Signed-off-by: Real Name <your.email@example.com>
```

Use `git commit -s` (or `git commit --signoff`) so Git appends it from your configured
`user.name` and `user.email`. Use a real name and a working address; the identity must match the
commit author. Fix a missing sign-off on your own unpublished commits with `git commit -s --amend`;
for older commits in your branch use an interactive rebase and re-sign each one.

CI enforces this for pull requests and for pushes that are not the initial branch creation.
Merge commits are exempt; their content is already signed. Commits authored by `dependabot[bot]`
are exempt too: the bot cannot certify, and its dependency pull requests are reviewed like any other
change (see [`.github/dependabot.yml`](.github/dependabot.yml)).

## License headers

Every first-party `.cs` file under `src/`, `tests/` and `tools/capture/` starts with:

```csharp
// SPDX-License-Identifier: AGPL-3.0-only
```

Do not add that header to generated files, JSON data, research evidence, captures or third-party
code. Keep [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) current when dependencies change.

## Before you send a change

1. Read [development](docs/development.md) for build, verification and artifact commands.
2. Run the applicable wrapper from the repository root: `./verify.ps1` on Windows,
   `bash verify-linux.sh` on Linux. Hardware modes are separate and supervised; never enable them
   in automated runs.
3. Keep each commit coherent and signed off. Describe behavior and verification in the message, not
   only the files touched.
4. Use [architecture](docs/architecture.md) for platform and driver boundaries, and
   [documentation conventions](docs/documentation-style.md) for guide changes.

## Branch and pull request flow

`main` is the trunk and accepts no direct pushes. Branch from `main` as `<type>/<slug>`, keep the
branch short-lived, and open a pull request titled `type(scope): summary`; see
[development](docs/development.md#software-development-lifecycle). The pull request squash-merges
into one commit once the Windows, Linux and title checks pass. Releases are cut from trunk tags, not
from branches.

## Reporting instead of contributing

Bug reports and device evidence are useful without a pull request. Remove personal paths, device
serials and unrelated application names from logs and screenshots. Do not publish firmware images or
vendor binaries you are not allowed to redistribute.
