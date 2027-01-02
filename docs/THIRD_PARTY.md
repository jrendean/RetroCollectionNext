# Third-party inventory

The package manifests and lockfiles record the exact dependency closure. Preserve package copyright, license and notices when redistributing. Check upstream license and authorship for each new import.

| Source | Origin and license | Use and changes |
|---|---|---|
| `license.md` | Free Software Foundation, Inc., © 2007. [GNU GPL version 3, 29 June 2007](https://www.gnu.org/licenses/gpl-3.0.txt) | Unmodified license text, original notice retained. |
| Collection and item illustrations | Generated for this project with OpenAI image generation | Packed as the 6 × 6 sprite in web/public/collection-icons.png. The first row contains the original collection covers. The other rows use new hardware and media illustrations generated with the original sprite as the style reference. No collection photos used in the repository. |
| [Magick.NET Q8 AnyCPU](https://github.com/dlemstra/Magick.NET) | Dirk Lemstra and contributors, 15.1.2, Apache-2.0. Native library and codec notices are in the [NuGet distribution](https://www.nuget.org/packages/Magick.NET-Q8-AnyCPU/15.1.2) `Notice.txt`. | Unmodified private API dependency. Generates reduced, oriented, metadata-stripped JPEG thumbnails and a full-dimension JPEG display for HEIC and HEIF. See `server/Thumbnails.cs`. |
| [Coverlet](https://github.com/coverlet-coverage/coverlet) | Coverlet contributors, MIT. Collector version in tests/RetroCollection.Tests.csproj | Unmodified test collector, tests/coverage.runsettings |
| [Istanbul](https://github.com/istanbuljs/istanbuljs) | Istanbul contributors, BSD-3-Clause. Exact library versions in web/package-lock.json | Unmodified instrumentation and coverage libraries in web/coverage.config.mjs and web/report.cjs |
| [Playwright](https://github.com/microsoft/playwright) | Microsoft and contributors, Apache-2.0. Version in web/package-lock.json | Unmodified browser interface used by web/*.cjs |
| CI actions and disposable containers | Actions maintained by GitHub and Microsoft, SQL Server Developer under Microsoft licensing and [Azurite](https://github.com/Azure/Azurite) under MIT. Full release commits and image digests in the workflow | Hosted build and test tools. No image vendoring. |

Existing runtime packages are tracked by server/packages.lock.json and web/package-lock.json. Aspire and test dependencies have their own NuGet locks. Review applicable notices before external distribution.

## Public sample hardware

The twelve demo JPEGs in `web/demo/public/hardware/` are fictional illustrations generated for this project with OpenAI image generation. The generated sheet was split into separate photos, cropped, resized and encoded as JPEG. The sample catalog is hand-authored for the demo. The demo also reuses the existing collection icon sheet. No owner photos or catalog exports are used.

## Public welcome artwork

The four illustrations in `server/Welcome/` were generated for RetroCollection with OpenAI image generation. The original workbench scene was encoded as JPEG. A matching three-panel illustration was cropped and resized for the three feature images. All objects are fictional.
## Motherboard reference lookup

The owner app uses AngleSharp (MIT, https://github.com/AngleSharp/AngleSharp) to read a single public board page on request. Technical facts come from The Retro Web contributors (https://theretroweb.com/info/legal, CC BY-SA 4.0). Keep the source link with derived specifications and credit the contributors when sharing them. Counts and labels are reformatted. No site artwork, downloads or scripts are imported. The public demo uses synthetic values.
