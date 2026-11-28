# NekoLib HTML reference

**Kind:** guide

**Lifecycle:** current

**Subject:** maintained inputs, build, preview and verification of the DocFX HTML reference for the NekoLib 2.0.0 package family

This folder builds the HTML API reference from the packages readers install. Every API page comes from the DLL and XML in the same `.nupkg` and `lib/<TFM>` folder. Module landing pages reuse the Data pilot's markup. DocFX pages use the pilot's Midnight Purple theme. Generated output stays under the Git-ignored `artifacts/` directory.

## Build and preview

Requirements: Python 3.10 or later, DocFX **2.81.0**, and the package family in a folder. Pillow and Chrome or Edge are only needed for the verification step.

```powershell
python docs/reference/build.py
python docs/reference/serve.py --open
```

The build writes `artifacts/docs/reference/2.0.0/index.html`. The preview serves it at `http://127.0.0.1:8090/2.0.0/`. Every link is relative, so the site also works under a project subpath. Module landing pages search their embedded catalog when opened directly from disk. DocFX's own search needs HTTP.

The [public 2.0.0 reference](https://sakamoto0110.github.io/NekoLib/2.0.0/) is served from the root of the `gh-pages` branch. Each version has its own directory. To update it, build and verify the HTML, then copy that version's generated directory to the branch. The root `.nojekyll` file lets Pages serve the generated files directly. NuGet publication uses a separate release workflow.

| Option | Use |
|---|---|
| `--packages <folder>` | Build from another package folder. The default is set in [config/site.json](config/site.json). |
| `--only data navigation` | Rebuild selected modules. The family index lists the modules present in the output. |
| `--profile control` | Rebuild Data with the pilot's labels and layout under `artifacts/docs/reference/_control/`. |
| `--docfx <path>` | Use a specific `docfx.exe`. The build also checks `NEKOLIB_DOCFX`, `artifacts/docs/reference/_tools/` and `PATH`, and accepts only version 2.81.0. |

To install DocFX for this build:

```powershell
dotnet tool install docfx --version 2.81.0 --tool-path artifacts/docs/reference/_tools
```

## Package inputs

The default profile reads the local review packages from `artifacts/docs/reference/review-current/packages/`. On a fresh checkout, pass `--packages` with a folder containing the 16 coordinated 2.0.0 packages. For the publication review, use the exact archives built from the approved release commit. The build checks package versions and records the archive and file hashes, the source revision declared in each `.nuspec`, and the documentation revision in `provenance.json`. A candidate packed with working-tree XML changes can declare its base commit. The archive hashes identify the bytes used for the reference.

DocFX resolves references from the folder of the documented assembly. The build places the package's NekoLib dependencies for the same target, and their NuGet dependencies from the global packages folder, beside each input. When DocFX still reports a framework assembly it cannot resolve, the build copies the reference assembly from .NET Framework 4.8.1 or the .NET 9 Windows Desktop reference pack. Do not add a `references` list to the DocFX metadata configuration: it replaces DocFX's default framework set and the compilation loses `System.Object`.

The build also runs `src/Tools/NekoLib.PublicApiTool` against each packaged assembly and compares the result with `eng/public-api/`. Mismatches are printed and recorded. They do not stop the build.

## What lives here

| Path | Content |
|---|---|
| [build.py](build.py) | Extracts the packages, generates one DocFX project per module and target, applies the theme, and writes the landing pages and search catalogs |
| [config/modules.json](config/modules.json) | Modules, packages, targets, common types, guides, supplements and catalog checks |
| [config/topics.json](config/topics.json) | API topics by package, with UIDs drawn from the packaged types and members. Each framework index links only to declarations available in that view. |
| [config/site.json](config/site.json), [config/control.json](config/control.json) | Release profile and the Data control profile |
| [templates/module-home.html](templates/module-home.html) | Module landing page, parameterized from the pilot's `home-template.html` |
| [templates/symbols-section.html](templates/symbols-section.html), [templates/family-home.html](templates/family-home.html) | Searchable API index section and family index |
| [theme/docfx-overrides.css](theme/docfx-overrides.css) | DocFX overrides. The build prepends [the shared tokens](../assets/midnight-purple.css) to produce `theme/public/main.css` |
| `content/<module>/` | Getting-started article for each module. DocFX renders one copy per target |
| [serve.py](serve.py), [verify.py](verify.py), [tools/cdp.py](tools/cdp.py) | Local preview, browser checks and a minimal Chrome DevTools client |

Content articles carry the repository's classification lines. The build removes them before DocFX renders the page. In an article, `{{target}}` becomes the target's label, and a block between `<!-- targets: net481 net9-windows -->` and `<!-- /targets -->` appears only in the listed views. Repository-relative links point to the GitHub copy at the documented revision, except links to an article that the site renders itself, such as the Data migration guide.

## Verify

```powershell
python docs/reference/build.py --profile control
python docs/reference/verify.py
```

The verifier compares the Data landing page and `QueryModel` with the pilot at 1180 × 800 and 390 × 844. It records pixel, computed CSS and text differences. Browser checks cover overload search, framework-specific results, the mobile migration guide and keyboard focus. For the family build, it opens every subject index, follows the three Windows package links across framework changes, tries the Diagnostics search suggestion and navigates from Data and Navigation topics to a type and back. It also checks the WatchdogHost deployment guide and scans local links and anchors. Results and screenshots go to `artifacts/docs/reference/_qa/`. Use `--phase data` for the Data comparison or `--baseline <folder>` to select another rendered pilot.

## Differences from the pilot

The control profile keeps the pilot's labels, navigation and search configuration for visual comparison. The release uses the same Midnight Purple palette and type-page layout. The Data landing page adds links to the subject index and technical reference. On generated type pages, the namespace sidebar includes a link back to the subject index. The release enables DocFX search by leaving `_noindex` unset. The pilot and control use `_noindex`, which excludes pages from the DocFX search index.
