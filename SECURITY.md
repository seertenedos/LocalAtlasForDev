# Security

LocalAtlasForDev is a development tool. Bind it to loopback (the default) and do not expose it to a network.

## Reporting a vulnerability

Please report security problems privately through GitHub's
[private vulnerability reporting](https://github.com/seertenedos/LocalAtlasForDev/security/advisories/new),
not in a public issue.

## Published images

Images at `ghcr.io/seertenedos/localatlasfordev` are built and pushed only by this repository's
`release` workflow:

- `:edge` and `:sha-<commit>` after CI passes on `main`. `main` only accepts pull requests whose CI is green.
- `:X.Y.Z`, `:X.Y` and `:latest` from a `vX.Y.Z` tag on `main`, after the maintainer approves the run.
  Only the maintainer can create release tags.

Each image has a signed build provenance attestation. Verify one before you trust it:

```sh
gh attestation verify oci://ghcr.io/seertenedos/localatlasfordev:edge --repo seertenedos/LocalAtlasForDev
```
