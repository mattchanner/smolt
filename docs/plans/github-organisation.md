# Move the repository to a GitHub organisation

Status: shelved; nothing done yet.

Smolt lives at `github.com/mattchanner/smolt`, so the language is tied to one person's account.
This plan moves it to an organisation (a name such as `smolt-lang`, to match smolt-lang.org, is
still to be picked) without breaking the website, the packages or anyone's clone.

The step that breaks something if it is skipped is step 4: nuget.org, the VS Code Marketplace
and Open VSX each trust release runs from `mattchanner/smolt` by name (see the comments at the
top of `.github/workflows/release.yml`). Until they are updated, the next `v*` tag fails at its
publishing steps. That is safe, as each step skips what is already published and the job can
be run again, but nothing is released.

## 1. Create the organisation

- github.com/organizations/plan, the free plan: public repositories get unlimited Actions
  minutes.
- Add a second owner, so the organisation doesn't depend on one account.
- Consider requiring two-factor sign-in for members.
- Check the organisation's Actions policy allows the third-party actions the workflows use
  (`NuGet/login` and the `actions/*` ones). The default allows all of them.

## 2. Transfer the repository

- Settings > General > Danger Zone > Transfer, to the organisation.
- Issues, pull requests, stars, releases, tags, the wiki, rulesets and Actions history move
  with it. GitHub redirects the old web and git URLs, until a new `mattchanner/smolt` is
  created, which must never happen.
- Afterwards check that the `NUGET_USER` secret and the `release` environment (and any approval
  rule on it) are still there; set them up again if not.

## 3. The website

- Settings > Pages: the source is still "GitHub Actions" and the custom domain is still
  smolt-lang.org.
- Verify the domain for the organisation (organisation settings > Pages, a DNS TXT record), so no
  one else can claim it.
- If the DNS has a CNAME to `mattchanner.github.io`, point it at `<org>.github.io`. A records
  pointing at GitHub need no change.

## 4. Package registries

- **nuget.org**: change the trusted publishing policy (or make a new one) to the organisation's
  repository, `release.yml` and the `release` environment. The packages stay owned by the
  nuget.org account `NUGET_USER` names; to take them out of a personal name too, make a nuget.org
  organisation, add it as an owner of each package, then remove the personal account.
- **VS Code Marketplace**: the `smolt` publisher's trusted publisher, on
  marketplace.visualstudio.com/manage.
- **Open VSX**: the `smolt` namespace's trusted publisher, on open-vsx.org.

## 5. References in the repository

One pull request. The redirects keep these working meanwhile, but they show the old owner:

- `dotnet/Directory.Build.props`: `RepositoryUrl`, and `Authors` (now `mattchanner`, shown on
  every NuGet package; "Smolt contributors", say).
- `editors/vscode/package.json`: `repository` and `bugs` (shown on the Marketplace page).
- `editors/vscode/README.md`: the issues and changelog links.
- `site/build.mjs`: `repo`, behind every "on GitHub" link on the site.
- `README.md`: the CI badge, and the GitHub API example (`/repos/mattchanner/smolt`).
- `docs/installation.md`: the clone URL.
- `site/examples/7-web.smolt`: the GitHub API example.
- `git grep -i mattchanner` should then find nothing. The LICENSE is plain Apache 2.0 with no
  name in it.

## 6. Clones

`git remote set-url origin https://github.com/<org>/smolt.git` in each clone. Forks and open
pull requests carry on.

## 7. Check

Cut a small release and watch every publishing step succeed, and check the website deployed
from `main`.
