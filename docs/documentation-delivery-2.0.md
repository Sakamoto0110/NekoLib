# NekoLib 2.0 documentation delivery plan

**Kind:** roadmap/status

**Lifecycle:** current

**Subject:** delivery of the HTML API reference and the Markdown-authored PDF tutorial

**Reference date:** 2026-11-28

<img src="assets/neko-purple-light.png" alt="NekoLib Purple Light emblem" width="56">

## What readers will receive

The [GitHub README](../README.md) remains the front door. A developer integrating a package should be able to open the **HTML reference**, choose a framework, and find a member's signature, behavior, and limits. A developer learning the library should be able to download a **PDF tutorial**, run the same application on 1.x and 2.0, and verify the behavior described in each chapter. Both deliverables are written in English.

| Deliverable | Source of truth | First delivery |
|---|---|---|
| HTML API reference | Released or explicitly identified candidate assemblies with their matching XML, plus the [module references](modules/README.md) for behavior and examples | A searchable DocFX site, navigable by package, target, type, and member |
| Practical tutorial | Version-controlled Markdown chapters, examples from the two demo revisions, and captured results | A versioned PDF with bookmarks, selectable code, and links to the runnable examples |
| Optional web edition of the tutorial | The same Markdown chapters and assets used for the PDF | Revisit after readers have used the first edition and there is a reason to offer the chapters on the site |

The Data preview demonstrates the reference layout and the target selector. Its existing QueryBuilder migration article is a module guide. The planned book follows the demo application. The [release documentation worklist](../TODO.md) owns scheduling and the [release notes](release-notes-2.0.0.md) own release status and known limitations.

## Where the documentation lives

| When | What goes into Git | What readers receive |
|---|---|---|
| 2.0.0 release day (November 28, 2026) | The root `README.md`, `docs/release-notes-2.0.0.md`, module references and migration guides under `docs/modules/`, and `///` comments beside their declarations in `src/`. The release tag identifies this snapshot. | GitHub documentation and the XML beside each managed assembly in the NuGet package for its target framework. |
| HTML reference | Proposed home for maintained DocFX configuration, navigation, and templates is `docs/reference/`. Keep shared branding in `docs/assets/`. The current Data pilot lives locally under `artifacts/data-reference-preview/`. | Build the site under `artifacts/docs/reference/2.0.0/` from the matching package DLL and XML. GitHub Pages is the proposed public host, with a versioned address linked from the README once available. |
| Tutorial chapters during the week | Proposed home is `docs/tutorials/2.0/`, with chapter Markdown and a sibling `images/` directory for figures. Commit chapters as they are reviewed. Cite the exact 1.x and 2.0 demo revisions in each walkthrough. | Chapters can be read on GitHub as they land. Generate the reviewed PDF under `artifacts/docs/tutorials/` and attach it to the GitHub Release when ready. Give each published edition its own filename, for example `NekoLib-2.0-Tutorial-r1.pdf`. |

The release tag keeps the day-one sources reproducible. Later chapter commits can document the same package version. Record the tutorial source commit in the PDF so readers can identify the edition independently of the library version. Generated HTML and PDF builds stay under the Git-ignored `artifacts/` directory locally.

## HTML reference

1. **Start with Data.** Open the index, search for `QueryBuilder.WhereNotIn`, and follow the result to the overload. Its entry should explain what an empty exclusion list does to an UPDATE. Switch between .NET 9 and .NET Framework 4.8.1 and search for `StreamRaw`. Only the modern target should return that API. These two reader tasks check both editorial context and framework separation. [Data contract](modules/Data/REFERENCE.md)
2. **Build from the packages readers install.** Pair each assembly with its own XML file from the same archive and target directory. Record the package version, target and source revision used in the build. Give each target its own address and search entries. Show a candidate label when previewing unreleased bytes.
3. **Expand through the module index.** Follow Data with Navigation, Watchdog, Devices and Inspection, whose integration depends on lifecycle or timeout behavior. Then cover the remaining shipped packages listed in the module manifests. Group adapters and optional components under their owning module while preserving their distinct package names. Add links from generated members to maintained guides where a signature alone could mislead a caller.
4. **Check the reader's route before linking from the README.** Compare the index with the approved public surface for each target. Exercise symbol search, overload anchors, keyboard navigation, mobile layout, and links to applicable release notes. Spot-check the difference between stop acceptance and process exit in Watchdog and the lifetime of a prompt on sign-out in Navigation.

## PDF tutorial

**Work in progress.** Each chapter will follow a verified demo scenario. The [2.0.0 release notes](release-notes-2.0.0.md) cover the upgrade steps available now.

The 1.x demo is still in development. Follow the “Runnable demos and migration” entry in the [release worklist](../TODO.md#parallel-documentation-work). When the first runnable revision using only 1.x packages is ready, add its repository and commit to that entry along with pinned dependency versions, the launch command, and a small synthetic dataset. Migrate that revision to 2.0 and repeat the same user action with the same data. The resulting diff and observations supply the examples for the book.

| Proposed chapter | Reader action | What the reader can check |
|---|---|---|
| Run the original app | Restore the pinned 1.x demo, launch it, and open the catalog | A fixture row and its visible state match the screenshot |
| Follow one operation | Walk one implemented flow, such as reserving an item and reconciling an uncertain withdrawal | The reader sees the starting state, the action taken, and the resulting reservation state |
| Migrate the same flow | Run the migrated app against the fixture and inspect the changed calls | Before-and-after snippets explain which change was required. If the app uses a left join, include an unmatched row so the reader can observe why the join type matters |
| Add a 2.0 capability, if the demo uses one | Configure a feature such as the absolute session lifetime | Show its observable effect independently of the changes required to compile the app |

Select chapters from flows the demos actually exercise. Keep the [four QueryBuilder replacements](modules/Data/migrations/querybuilder-structured-api.md) available as a reference for consumers whose code differs from the demo.

**Chapter pattern.** Open with the user's task and the expected result. Give the shortest runnable path, then explain the few lines that determine the behavior. End with a screenshot, selected rows, or a log excerpt the reader can reproduce. Anchor snippets to files or regions at the recorded demo revision. Include setup and reset steps where one run changes the next. Use synthetic records in screenshots and console output.

**Build and proof.** Keep chapters, figures and captions together using relative paths. Record chapter order and a repeatable PDF build command with the renderer version. Render one complete chapter first and inspect the actual pages for clipped code, missing glyphs, illegible screenshots and page breaks between figures and captions. Before distributing the book, run the documented commands from a fresh checkout and follow its links to the matching demo revisions. Include the NekoLib and demo versions on the title page.

## Visual identity

Use **Midnight Purple** as the reference's dark theme. Its lavender link has a contrast ratio of **5.67:1** against its standard surface. Purple Slate's proposed accent on its surface gives **4.56:1**. Both palettes suit the emblem. Midnight Purple gives links and API names more contrast during long reading sessions. The [Purple Light PNG](assets/neko-purple-light.png) is the original artwork for the masthead, favicon and book cover. Preserve its transparency and aspect ratio. The [shared color tokens](assets/midnight-purple.css) include a light screen variant and print overrides.

| Role | Midnight Purple | Use |
|---|---|---|
| Background / surface | `#151322` / `#211C33` | Page, sidebar, search input, and code panels |
| Raised / hover surface | `#302744` / `#392F50` | Menus, hovered results, selected navigation |
| Divider | `#453A5C` | Decorative separators. Give interactive controls a stronger boundary when needed |
| Accent / hover / pressed | `#A68AD8` / `#BAA0EB` / `#8B70BD` | Underlined body links, keyboard focus, and filled control states. Use dark ink on lavender fills |
| Primary / secondary text | `#E4DDF4` / `#9D94B2` | Body copy, signatures, captions, and framework labels |
| Disabled | `#69617D` | Inactive controls only |

For the PDF use white paper, dark body text and deep purple headings or links (`#453A5C` on white gives **10.43:1**). Keep code selectable and give status callouts a word such as **Warning** or **Success** so the meaning survives grayscale printing. Check text contrast and visible focus on the rendered pages, including controls on raised surfaces. [Text contrast](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html) · [Non-text contrast](https://www.w3.org/WAI/WCAG22/Understanding/non-text-contrast.html)

## Delivery checkpoints

| Order | Owner and handoff | Evidence for completion |
|---|---|---|
| 1. Reference pilot | Reference maintainer → module reviewer | Data symbol search and target switching work. The Purple Light emblem, links and code are legible on desktop and mobile |
| 2. Paired demo | Demo maintainer → tutorial author | Both revisions, dependency versions, matching fixture and reproduced outcomes are available |
| 3. First chapter | Tutorial author → a reader unfamiliar with the flow | The reader can run the example using the chapter alone and recognize the expected result in the app |
| 4. First delivery | Reference and tutorial maintainers → release owner | Versioned HTML and PDF pass their respective checks. The README can link to approved artifacts when their destinations exist |
| Later. Web tutorials | Documentation maintainer, when justified by reader feedback | Render one existing chapter on the site. Verify code, figures and links against the PDF before enabling further chapters |

The reference pilot and the 1.x demo can progress in parallel. The migration walkthrough depends on both demo revisions. Publishing the optional web tutorial is a separate decision from delivering the reference and the PDF.
