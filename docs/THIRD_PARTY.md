# Third-party inventory

The package manifests and lockfiles record the exact dependency closure. Preserve package copyright, license and notices when redistributing. Check upstream license and authorship for each new import.

| Source | Origin and license | Use and changes |
|---|---|---|
| Collection illustrations | Generated for this project with OpenAI image generation | Prepared as the sprite in web/public/collection-icons.png. No collection photos used in the repository. |
| [Coverlet](https://github.com/coverlet-coverage/coverlet) | Coverlet contributors, MIT. Collector version in tests/RetroCollection.Tests.csproj | Unmodified test collector, tests/coverage.runsettings |
| [Istanbul](https://github.com/istanbuljs/istanbuljs) | Istanbul contributors, BSD-3-Clause. Exact library versions in web/package-lock.json | Unmodified instrumentation and coverage libraries in web/coverage.config.mjs and web/report.cjs |
| [Playwright](https://github.com/microsoft/playwright) | Microsoft and contributors, Apache-2.0. Version in web/package-lock.json | Unmodified browser interface used by web/*.cjs |
| CI actions and disposable containers | Actions maintained by GitHub and Microsoft, SQL Server Developer under Microsoft licensing and [Azurite](https://github.com/Azure/Azurite) under MIT. Full release commits and image digests in the workflow | Hosted build and test tools. No image vendoring. |

Existing runtime packages are tracked by server/packages.lock.json and web/package-lock.json. Aspire and test dependencies have their own NuGet locks. Review applicable notices before external distribution.
