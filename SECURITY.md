# Security

DB Oversight is a development tool. Bind it to loopback (the default) and do not expose it to a network.

## Reporting a vulnerability

Please report security problems privately through GitHub's
[private vulnerability reporting](https://github.com/seertenedos/db-oversight/security/advisories/new),
not in a public issue.

## Published images

Images at `ghcr.io/seertenedos/db-oversight` are built and pushed only by this repository's
`release` workflow:

- `:edge` and `:sha-<commit>` after CI passes on `main`. `main` only accepts pull requests whose CI is green.
- `:X.Y.Z`, `:X.Y` and `:latest` from a `vX.Y.Z` tag on `main`, after the maintainer approves the run.
  Only the maintainer can create release tags.

Each image has a signed build provenance attestation. Verify one before you trust it:

```sh
gh attestation verify oci://ghcr.io/seertenedos/db-oversight:edge --repo seertenedos/db-oversight
```

## Updates and scans

- Dependabot opens weekly update pull requests for the app packages, test tools, GitHub Actions and base images.
- The `image-scan` workflow scans `:latest` and `:edge` every week. It keeps one issue open while there is something to
  do: a fix is out, MongoDB shipped new Database Tools, or `main` has fixes that no release has. Findings that
  nobody has fixed yet are listed in the run's log only.
