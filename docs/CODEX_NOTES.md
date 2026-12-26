# Development rules for RetroCollectionNext

## Before changing code

- Start with the issue, the [README](../README.md), the affected code and its callers. Search for reusable contracts and tests. Preserve other work in the checkout. Use a short branch and a focused pull request.
- Keep one source of truth for each decision. README owns local setup and operations. This file owns contributor rules. GitHub issues own pending work. Link the PR, CI run and release evidence instead of duplicating progress logs.
- Favor small, readable C# and strict TypeScript changes. Put business invariants in the API, use EF parameterization and enforce persistent invariants in SQL. Share implementations when the contracts agree. Keep independent expected results in tests. Remove obsolete code and explain unusual constraints or security decisions.
- Document third-party code, assets, behavioral references and data when introducing them. Record author, upstream URL, precise version or revision, license, retained notices, local modifications and affected paths in [THIRD_PARTY.md](THIRD_PARTY.md). Verify rights before importing. Commit lock changes with their manifests. Keep generated files, logs, coverage and fixtures under ignored work/ unless a versioned artifact is intentional.

## Preserve the collection

- Each physical item keeps its identifier and originals. Preserve existing IDs, assembly history, nested installations, concurrency checks, retry behavior and storage boundaries. Test removing a board with components still attached. Test empty, sparse and overflowing collections.
- Exercise add, cancel, edit, delete and photos at phone, tablet and desktop widths. Keep camera and library accessible. Check actual iOS device capture separately when camera behavior changes. Include keyboard, labels, focus, legibility and contrast in review.
- Treat photos, EXIF, private notes, serials, locations, exports, screenshots, logs, authentication state and identifiers as private. Use generated fixtures. Never commit live records, tool credentials, publish profiles or diagnostic dumps. Inspect staged paths and content before pushing. Keep development SQL and Azurite separate from personal and cloud stores.
- Preserve owner-only tenant and object checks, TLS, anti-forgery controls, private blobs, restrictive browser headers, size/type limits and safe errors. Validate at the server boundary. Only the explicitly enabled Development trial on a trusted PC or private LAN opens without credentials. Cloud deployments must fail closed and enforce owner sign-in. Restrict original access to referenced images. Cover negative authorization, resource ownership, stale writes, partial failure, idempotency and recovery.
- Research defaults off. Require explicit selection, a local estimate, separate approval and review before applying suggestions. Treat model output and URLs as untrusted. Limit inputs, account for failure and enforce the daily cap. Mock providers in tests. Discuss cost and consent before enabling paid services.
- Give the owner a heads-up before installing tools or packages, especially anything that can trigger UAC. Check ongoing Azure and CI costs before adding services. The owner's subscription limit is USD 150 monthly across resources. Keep the catalog well below it and preserve the USD 30 group alert.

## Definition of done

- Add regression tests for behavior changes and fixes. Start small, then run the full release checks for integration, infrastructure, security or release changes. Record exact scope, failures and remaining manual verification. Keep credentials and private data out of evidence.
- Require **at least 80% line coverage independently** for the production API and for React/TypeScript. Include startup, provisioner, upgrade code and all runtime browser modules. Infrastructure, orchestration, tests and generated artifacts have separate verification requirements. Never omit a difficult production path, lower thresholds, mix stale reports or equate coverage with assertion quality. Exercise branches, untrusted input, real persistence and failure cases even when the percentage already passes.
- Run the same dependency, build, test and packaging checks as [Catalog CI](../.github/workflows/catalog.yml). Fail on missing results, vulnerable dependencies or a failed gate. Prefer small targeted checks while iterating. Verify the actual release layout and document untested behavior.
- Protect main, require the Verify check, review workflow/permissions changes closely and keep deploy access main-only. Use immutable action references, limited job permissions, short-lived OIDC and a site-scoped identity. Pull requests cannot deploy. Never pass production credentials to test code.
- Verify deploy status, health and anonymous access denial on both hosts. Ship application code only through the workflow. Plan and rehearse compatible schema changes, backups, data recovery, credential rotations and infrastructure changes separately with explicit owner authorization. Keep a known working release for rollback. If deployment fails, stop the rollout, investigate and restore a compatible version through the tested path.

## Public repository rules

Review every public pull request and workflow change as untrusted. Keep credentials, self-hosted runners and cloud identities out of fork checks. Approve external workflows only after inspecting source, dependencies and job permissions. Never run pull_request_target on contributor code. Retain the protected production environment and the main-only release check. Never print tokens or upload raw workflow logs, browser traces, subject claims or local catalogs.

Use the [security checks](../.github/workflows/security.yml) on pull requests, main and the daily schedule. Resolve advisory findings through focused package and lockfile updates. Both low-severity advisories and unavailable feeds block validation. For a real credential incident, revoke or rotate first, then use private reporting and follow GitHub's history-removal guidance. Include evidence of remediation without copying the credential.
